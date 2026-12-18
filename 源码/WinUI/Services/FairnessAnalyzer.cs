using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Services
{
    /// <summary>
    /// 历史公平性统计与快照对比。口径：前排/后排各取约 1/3 排，
    /// 同桌判定与 RuleEngine 一致（每份快照使用其自身布局，旧快照缺字段时回退当前布局）。
    /// </summary>
    public static class FairnessAnalyzer
    {
        /// <summary>前/后排各取约 1/3 排，至少 1 排；仅 1 排时没有后排。</summary>
        public static int FrontRowCount(int rows)
        {
            rows = Math.Max(1, rows);
            return Math.Max(1, rows / 3);
        }

        /// <summary>后排起始行（0 基），保证与 FrontRowCount 不重叠；仅 1 排时没有后排。</summary>
        public static int BackRowStart(int rows)
        {
            rows = Math.Max(1, rows);
            int front = FrontRowCount(rows);
            return Math.Max(rows - front, front);
        }

        public static int BackRowCount(int rows)
        {
            rows = Math.Max(1, rows);
            return Math.Max(0, rows - BackRowStart(rows));
        }

        /// <summary>
        /// 统计页展示顺序：有历史样本的学生在前，按前后排次数差从大到小、平均排号靠前、姓名排序；
        /// 无历史样本但当前已入座的学生列在末尾并按当前排号、姓名排序，避免把“无累计”混入平衡样本。
        /// </summary>
        public static void SortForDisplay(List<StudentFairness> list)
        {
            if (list == null) return;
            list.Sort((StudentFairness a, StudentFairness b) =>
            {
                if (ReferenceEquals(a, b)) return 0;
                if (a == null) return 1;
                if (b == null) return -1;
                bool hasA = a.Samples > 0;
                bool hasB = b.Samples > 0;
                if (hasA != hasB) return hasA ? -1 : 1;
                if (hasA)
                {
                    int imbalance = b.Imbalance.CompareTo(a.Imbalance);
                    if (imbalance != 0) return imbalance;
                }
                int cmp = a.AvgRow.CompareTo(b.AvgRow);
                if (cmp != 0) return cmp;
                cmp = string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                return string.Compare(a.StudentId, b.StudentId, StringComparison.Ordinal);
            });
        }

        public static List<StudentFairness> Analyze(Classroom room, List<Student> students,
            List<SeatingSnapshot> history)
        {
            List<StudentFairness> result = [];
            if (room == null || students == null) return result;

            List<SnapshotFairnessView> views = BuildSnapshotViews(room, history);
            Dictionary<string, Seat> currentSeats = BuildCurrentSeatMap(room);
            foreach (Student student in students)
            {
                if (student == null) continue;
                StudentFairness fairness = new()
                {
                    StudentId = student.Id,
                    Name = student.Name
                };

                Seat current = currentSeats.TryGetValue(SeatKey(student.Id), out Seat found) ? found : null;
                // 当前同桌组与快照无关，按学生预计算一次；大班级/多快照下避免每份快照都扫描分组并分配集合。
                HashSet<string> currentMates = current != null ? GetCurrentDeskmates(room, current) : null;
                int rowSum = 0;

                // 与旧 Streak 的两个独立快照遍历合并到主循环：只统计从最新快照起连续保持在前/后排带内的轮数。
                int frontStreak = 0;
                int backStreak = 0;
                bool frontStreakActive = false;
                bool backStreakActive = false;
                if (current != null)
                {
                    if (current.Row < FrontRowCount(room.Rows))
                    {
                        frontStreakActive = true;
                        frontStreak = 1;
                    }
                    if (current.Row >= BackRowStart(room.Rows))
                    {
                        backStreakActive = true;
                        backStreak = 1;
                    }
                }

                foreach (SnapshotFairnessView view in views)
                {
                    SeatingSnapshot snap = view.Snapshot;
                    StudentSeatPair pair = snap.GetStudentSeat(student.Id);
                    if (pair == null)
                    {
                        frontStreakActive = false;
                        backStreakActive = false;
                        continue;
                    }
                    if (snap.IsSeatInactive(pair.Row, pair.Column, room.Columns))
                    {
                        frontStreakActive = false;
                        backStreakActive = false;
                        continue;
                    }

                    fairness.Samples++;
                    rowSum += pair.Row + 1;

                    if (pair.Row < view.FrontRowCount) fairness.FrontCount++;
                    if (pair.Row >= view.BackRowStart) fairness.BackCount++;

                    if (current != null && current.Row == pair.Row && current.Column == pair.Column)
                        fairness.SeatRepeatCount++;

                    if (currentMates != null && currentMates.Count > 0
                        && SameDeskmate(room, view, pair, currentMates))
                        fairness.DeskmateRepeatCount++;

                    if (frontStreakActive)
                    {
                        if (pair.Row < view.FrontRowCount) frontStreak++;
                        else frontStreakActive = false;
                    }
                    if (backStreakActive)
                    {
                        if (pair.Row >= view.BackRowStart) backStreak++;
                        else backStreakActive = false;
                    }
                }

                fairness.AvgRow = fairness.Samples > 0
                    ? (double)rowSum / fairness.Samples
                    : (current != null ? current.Row + 1 : 0);
                fairness.ConsecutiveFront = frontStreak;
                fairness.ConsecutiveBack = backStreak;

                result.Add(fairness);
            }

            return result;
        }

        /// <summary>每份快照只解析一次排带边界与同桌分组列索引，供全班学生复用，避免逐学生逐快照扫描分组。</summary>
        private sealed class SnapshotFairnessView
        {
            public SeatingSnapshot Snapshot;
            public int FrontRowCount;
            public int BackRowStart;
            public Dictionary<int, List<int>> GroupByColumn;
            public int GroupColumns;
        }

        private static List<SnapshotFairnessView> BuildSnapshotViews(Classroom room,
            List<SeatingSnapshot> history)
        {
            List<SnapshotFairnessView> views = [];
            if (room == null || history == null) return views;
            foreach (SeatingSnapshot snap in history)
            {
                if (snap == null) continue;
                int rows = snap.Rows > 0 ? snap.Rows : room.Rows;
                SnapshotFairnessView view = new()
                {
                    Snapshot = snap,
                    FrontRowCount = FrontRowCount(rows),
                    BackRowStart = BackRowStart(rows),
                    GroupColumns = snap.Columns > 0 ? snap.Columns : room.Columns
                };
                bool hasRecordedLayout = snap.Rows > 0 && snap.Columns > 0;
                bool hasDeskmates = hasRecordedLayout ? snap.HasDeskmates : room.HasDeskmates;
                if (hasDeskmates)
                {
                    List<List<int>> groups = snap.DeskmateGroups ?? room.DeskmateGroups;
                    if (groups != null)
                    {
                        Dictionary<int, List<int>> byColumn = [];
                        foreach (List<int> candidate in groups)
                        {
                            if (candidate == null) continue;
                            foreach (int col in candidate)
                            {
                                if (!byColumn.ContainsKey(col)) byColumn[col] = candidate;
                            }
                        }
                        view.GroupByColumn = byColumn;
                    }
                }
                views.Add(view);
            }
            return views;
        }

        public static SnapshotDiff Diff(Classroom room, List<Student> students, SeatingSnapshot prev)
        {
            SnapshotDiff diff = new();
            if (room == null || prev == null) return diff;

            diff.SnapshotName = prev.Name;
            diff.SnapshotTime = prev.CreateTime;

            Dictionary<string, Student> byId = [];
            if (students != null)
            {
                foreach (Student s in students)
                    if (s != null) byId[s.Id] = s;
            }

            double prevRowSum = 0;
            double currentRowSum = 0;
            int common = 0;
            HashSet<string> currentIds = [];

            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null || seat.Student == null || !seat.IsActive) continue;

                    Student student = seat.Student;
                    currentIds.Add(student.Id);
                    diff.CurrentSeated++;

                    StudentSeatPair before = prev.GetStudentSeat(student.Id);
                    // 历史快照中停在停用座位上的记录视为当时未入座，不能算作未变/调整，
                    // 也不能把停用座位排号计入平均排号变化。
                    if (before == null || prev.IsSeatInactive(before.Row, before.Column, room.Columns))
                    {
                        diff.Added++;
                        continue;
                    }

                    common++;
                    prevRowSum += before.Row + 1;
                    currentRowSum += seat.Row + 1;

                    if (before.Row == seat.Row && before.Column == seat.Column)
                    {
                        diff.Unchanged++;
                        // 位置没变但同桌被换掉（例如同桌的另一人被调走）同样属于换同桌。
                        if (DeskmateChanged(room, prev, seat, student.Id)) diff.DeskmateChanged++;
                        continue;
                    }

                    diff.Moved++;
                    if (seat.Row < before.Row) diff.Forward++;
                    else if (seat.Row > before.Row) diff.Backward++;

                    bool deskmateChanged = DeskmateChanged(room, prev, seat, student.Id);
                    if (deskmateChanged) diff.DeskmateChanged++;

                    StudentMove move = new()
                    {
                        Name = byId.ContainsKey(student.Id) ? byId[student.Id].Name : student.Name,
                        FromRow = before.Row + 1,
                        FromColumn = before.Column + 1,
                        ToRow = seat.Row + 1,
                        ToColumn = seat.Column + 1,
                        DeltaRow = seat.Row - before.Row,
                        DeskmateChanged = deskmateChanged
                    };
                    diff.Moves.Add(move);
                }
            }

            if (prev.Assignments != null)
            {
                foreach (StudentSeatPair pair in prev.Assignments)
                {
                    if (pair == null || string.IsNullOrEmpty(pair.StudentId)) continue;
                    if (prev.IsSeatInactive(pair.Row, pair.Column, room.Columns)) continue;
                    if (!currentIds.Contains(pair.StudentId)) diff.Removed++;
                }
            }

            diff.AvgRowDelta = common > 0 ? currentRowSum / common - prevRowSum / common : 0;
            diff.Moves.Sort((StudentMove a, StudentMove b) =>
            {
                if (ReferenceEquals(a, b)) return 0;
                if (a == null) return 1;
                if (b == null) return -1;
                int cmp = Math.Abs(b.DeltaRow).CompareTo(Math.Abs(a.DeltaRow));
                if (cmp != 0) return cmp;
                cmp = string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                if (cmp != 0) return cmp;
                cmp = a.FromRow.CompareTo(b.FromRow);
                if (cmp != 0) return cmp;
                cmp = a.FromColumn.CompareTo(b.FromColumn);
                if (cmp != 0) return cmp;
                return a.ToRow.CompareTo(b.ToRow);
            });
            return diff;
        }

        private static Dictionary<string, Seat> BuildCurrentSeatMap(Classroom room)
        {
            Dictionary<string, Seat> map = new(StringComparer.Ordinal);
            if (room == null || room.Seats == null) return map;
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null || !seat.IsActive || seat.Student == null) continue;
                    string key = SeatKey(seat.Student.Id);
                    if (!map.ContainsKey(key)) map[key] = seat;
                }
            }
            return map;
        }

        // 与旧 FindSeat 的 `student.Id == studentId` 语义一致：null 与空字符串是不同键。
        private static string SeatKey(string studentId)
        {
            return studentId == null ? "\0" : "v" + studentId;
        }

        private static bool SameDeskmate(Classroom room, SnapshotFairnessView view,
            StudentSeatPair before, HashSet<string> currentMates)
        {
            if (room == null || view == null || view.Snapshot == null
                || before == null || currentMates == null || currentMates.Count == 0)
                return false;
            if (view.GroupByColumn == null
                || !view.GroupByColumn.TryGetValue(before.Column, out List<int> group)
                || group == null || group.Count < 2)
                return false;

            SeatingSnapshot snap = view.Snapshot;
            int columns = view.GroupColumns;
            foreach (int col in group)
            {
                if (col == before.Column) continue;
                if (col < 0 || col >= columns) continue;
                if (snap.IsSeatInactive(before.Row, col, room.Columns)) continue;
                StudentSeatPair mate = snap.FindStudentSeatAt(before.Row, col);
                if (mate != null && !string.IsNullOrEmpty(mate.StudentId)
                    && currentMates.Contains(mate.StudentId))
                    return true;
            }
            return false;
        }

        private static bool DeskmateChanged(Classroom room, SeatingSnapshot snap, Seat currentSeat,
            string studentId)
        {
            StudentSeatPair before = snap.GetStudentSeat(studentId);
            if (before == null) return false;

            HashSet<string> prevMates = GetSnapshotDeskmates(room, snap, before);
            HashSet<string> currentMates = GetCurrentDeskmates(room, currentSeat);
            if (prevMates.Count == 0 && currentMates.Count == 0) return false;
            if (prevMates.Count != currentMates.Count) return true;
            foreach (string id in currentMates)
            {
                if (!prevMates.Contains(id)) return true;
            }
            return false;
        }

        private static HashSet<string> GetSnapshotDeskmates(Classroom room, SeatingSnapshot snap,
            StudentSeatPair pair)
        {
            HashSet<string> ids = [];
            if (room == null || snap == null || pair == null) return ids;

            bool hasRecordedLayout = snap.Rows > 0 && snap.Columns > 0;
            if (hasRecordedLayout && !snap.HasDeskmates) return ids;
            if (!hasRecordedLayout && !room.HasDeskmates) return ids;
            if (snap.IsSeatInactive(pair.Row, pair.Column, room.Columns)) return ids;

            List<List<int>> groups = snap.DeskmateGroups ?? room.DeskmateGroups;
            List<int> group = [];
            if (groups != null)
            {
                foreach (List<int> candidate in groups)
                {
                    if (candidate != null && candidate.Contains(pair.Column))
                    {
                        group = candidate;
                        break;
                    }
                }
            }
            if (group.Count < 2) return ids;

            int columns = snap.Columns > 0 ? snap.Columns : room.Columns;
            foreach (int col in group)
            {
                if (col == pair.Column) continue;
                if (col < 0 || col >= columns) continue;
                if (snap.IsSeatInactive(pair.Row, col, room.Columns)) continue;
                StudentSeatPair mate = FindSnapshotSeat(snap, pair.Row, col);
                if (mate != null && !string.IsNullOrEmpty(mate.StudentId))
                    ids.Add(mate.StudentId);
            }
            return ids;
        }

        private static HashSet<string> GetCurrentDeskmates(Classroom room, Seat seat)
        {
            HashSet<string> ids = [];
            if (room == null || seat == null || !seat.IsActive) return ids;
            List<int> group = room.GetDeskmateGroup(seat.Column);
            if (group.Count < 2) return ids;

            foreach (int col in group)
            {
                if (col == seat.Column) continue;
                if (col < 0 || col >= room.Columns) continue;
                if (seat.Row < 0 || seat.Row >= room.Rows) continue;
                Seat mate = room.Seats[seat.Row, col];
                if (mate != null && mate.IsActive && mate.Student != null)
                    ids.Add(mate.Student.Id);
            }
            return ids;
        }

        private static StudentSeatPair FindSnapshotSeat(SeatingSnapshot snap, int row, int column)
        {
            return snap?.FindStudentSeatAt(row, column);
        }
    }
}
