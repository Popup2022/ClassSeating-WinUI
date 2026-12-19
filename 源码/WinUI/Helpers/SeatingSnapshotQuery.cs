using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 快照历史列表的纯查询逻辑：关键词/硬约束筛选与时间/名称/质量排序。
    /// 抽离为纯函数便于回归测试，不依赖界面控件。
    /// </summary>
    public static class SeatingSnapshotQuery
    {
        public static List<int> DisplayIndices(IList<SeatingSnapshot> snapshots, string keyword,
            int filter, int sortMode, bool descending)
        {
            List<int> result = [];
            if (snapshots == null) return result;
            keyword = (keyword ?? "").Trim();
            Regex regex = null;
            if (keyword.Length > 0)
            {
                try
                {
                    regex = new Regex(keyword, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(50));
                }
                catch (ArgumentException)
                {
                    regex = null;
                }
            }

            for (int i = 0; i < snapshots.Count; i++)
            {
                SeatingSnapshot snap = snapshots[i];
                if (keyword.Length > 0 && !Matches(snap, keyword, regex)) continue;
                int unmet = HardUnmet(snap);
                if (filter == 1 && unmet <= 0) continue;
                if (filter == 2 && unmet > 0) continue;
                result.Add(i);
            }

            result.Sort((a, b) =>
            {
                SeatingSnapshot sa = snapshots[a];
                SeatingSnapshot sb = snapshots[b];
                if (sortMode == 0)
                {
                    // “按时间”按创建时间比较：快照列表通常已按新→旧存储，但旧文件或被外部改写的列表
                    // 未必如此（与 OrderNewestFirst 同一口径），只按列表下标排序会让标签与顺序矛盾。
                    int cmpTime = CompareByCreateTimeDesc(sa, sb, a, b);
                    return descending ? cmpTime : -cmpTime;
                }
                if (sortMode == 1)
                {
                    int cmpName = string.Compare(sa?.Name, sb?.Name, StringComparison.CurrentCultureIgnoreCase);
                    if (cmpName != 0) return descending ? -cmpName : cmpName;
                    return a.CompareTo(b);
                }
                // 缺少评价统计的快照始终排在最后（无论升序/降序）。
                bool hasA = HasStats(sa);
                bool hasB = HasStats(sb);
                if (hasA != hasB) return hasA ? -1 : 1;
                int qualityCmp = 0;
                if (hasA)
                {
                    // 定义“质量更高”为正：总罚分越低越好、未满足硬约束越少越好、软约束满足率越高越好。
                    if (sortMode == 2)
                        qualityCmp = ScoreRank(sb).CompareTo(ScoreRank(sa));
                    else if (sortMode == 3)
                        qualityCmp = HardUnmet(sb).CompareTo(HardUnmet(sa));
                    else if (sortMode == 4)
                    {
                        // 没有软约束统计的快照（例如只评价过硬约束）在满足率排序中始终置后，
                        // 不能把 SoftRateRank 的 int.MaxValue 当成“满足率最高”。
                        bool softA = sa != null && sa.SoftTotal > 0;
                        bool softB = sb != null && sb.SoftTotal > 0;
                        if (softA != softB) return softA ? -1 : 1;
                        if (softA)
                            qualityCmp = SoftRateRank(sa).CompareTo(SoftRateRank(sb));
                    }
                }
                // qualityCmp > 0 表示 a 的质量更高；降序时应让 a 排在前面（比较器返回负值）。
                if (qualityCmp != 0) return descending ? -qualityCmp : qualityCmp;
                return a.CompareTo(b);
            });
            return result;
        }

        /// <summary>
        /// 快照列表重建签名：仅当显示顺序或可见条目内容、当前快照标记、可编辑状态发生变化时才需要重建列表；
        /// 座位交换等只改当前布局的操作不重建快照列表，避免多快照时列表闪烁、滚动位置跳动。
        /// </summary>
        public static string ListSignature(IList<SeatingSnapshot> snapshots,
            IList<int> displayIndices, int currentIndex, bool canEdit)
        {
            StringBuilder sb = new();
            sb.Append(canEdit ? '1' : '0').Append('|').Append(currentIndex).Append('|');
            if (snapshots == null || displayIndices == null) return sb.ToString();
            foreach (int index in displayIndices)
            {
                sb.Append(index).Append('\u001f');
                if (index < 0 || index >= snapshots.Count)
                {
                    sb.Append("invalid\u001e");
                    continue;
                }
                SeatingSnapshot snap = snapshots[index];
                if (snap == null)
                {
                    sb.Append("null\u001e");
                    continue;
                }
                sb.Append(snap.Id ?? "").Append('\u001f')
                    .Append(snap.Name ?? "").Append('\u001f')
                    .Append((int)snap.Type).Append('\u001f')
                    .Append(snap.CreateTime.Ticks).Append('\u001f')
                    .Append(snap.Assignments == null ? -1 : snap.Assignments.Count).Append('\u001f')
                    .Append(snap.HardSatisfied).Append('\u001f')
                    .Append(snap.HardTotal).Append('\u001f')
                    .Append(snap.SoftSatisfied).Append('\u001f')
                    .Append(snap.SoftTotal).Append('\u001f')
                    .Append(snap.TotalScore).Append('\u001f')
                    .Append(snap.Description ?? "").Append('\u001e');
            }
            return sb.ToString();
        }

        /// <summary>
        /// 按“创建时间新→旧”比较两份快照：空快照或缺创建时间视为最旧，时间相同保持列表原有先后，
        /// 与 OrderNewestFirst 同口径，使“按时间”排序不再依赖“列表一定新在前”的存储假设。
        /// </summary>
        private static int CompareByCreateTimeDesc(SeatingSnapshot a, SeatingSnapshot b, int indexA, int indexB)
        {
            DateTime timeA = a?.CreateTime ?? DateTime.MinValue;
            DateTime timeB = b?.CreateTime ?? DateTime.MinValue;
            int cmp = timeB.CompareTo(timeA);
            return cmp != 0 ? cmp : indexA.CompareTo(indexB);
        }

        public static bool HasStats(SeatingSnapshot snap)
        {
            return snap != null && snap.HardTotal + snap.SoftTotal > 0;
        }

        public static bool Matches(SeatingSnapshot snap, string keyword, Regex regex)
        {
            string name = snap?.Name ?? "";
            string description = snap?.Description ?? "";
            if (regex != null)
            {
                try
                {
                    return regex.IsMatch(name) || regex.IsMatch(description);
                }
                catch (RegexMatchTimeoutException)
                {
                }
            }
            return name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0
                || description.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static int HardUnmet(SeatingSnapshot snap)
        {
            if (snap == null || snap.HardTotal <= 0) return 0;
            int unmet = snap.HardTotal - snap.HardSatisfied;
            return unmet < 0 ? 0 : unmet;
        }

        public static int ScoreRank(SeatingSnapshot snap)
        {
            return HasStats(snap) ? snap.TotalScore : int.MaxValue;
        }

        public static int SoftRateRank(SeatingSnapshot snap)
        {
            if (snap == null || snap.SoftTotal <= 0) return int.MaxValue;
            int satisfied = Math.Max(0, Math.Min(snap.SoftTotal, snap.SoftSatisfied));
            return (int)Math.Round(10000.0 * satisfied / snap.SoftTotal);
        }

        /// <summary>
        /// 为预览某个快照构建历史列表：只保留比预览快照更旧（或同时间但位于快照列表更后）且排除自身的快照，
        /// 并按预览布局对最近连续相同布局做前缀去重，避免把自身或更新快照当作“上一次”。
        /// </summary>
        public static List<SeatingSnapshot> BuildPreviewHistory(IList<SeatingSnapshot> snapshots, int previewIndex)
        {
            return BuildHistoryBefore(snapshots, previewIndex);
        }

        /// <summary>
        /// 判断快照记录的状态是否与当前教室完全一致：已记录的布局参数、座位启停、同桌分组，
        /// 以及全部学生座位逐项对应。旧快照未记录的字段（布局为 0、InactiveSeats/DeskmateGroups 为 null）不参与比较；
        /// 空快照也可以匹配当前无人就座的教室，不能因人数为 0 就判定不匹配。
        /// </summary>
        public static bool MatchesClassroom(SeatingSnapshot snap, Classroom room)
        {
            if (snap == null || snap.Assignments == null || room == null || room.Seats == null) return false;
            if (room.Rows <= 0 || room.Columns <= 0
                || room.Seats.GetLength(0) != room.Rows || room.Seats.GetLength(1) != room.Columns)
                return false;
            if (snap.Rows > 0 && snap.Columns > 0)
            {
                if (snap.Rows != room.Rows || snap.Columns != room.Columns
                    || snap.Direction != room.Direction || snap.PodiumWidth != room.PodiumWidth
                    || snap.HasDeskmates != room.HasDeskmates
                    || (snap.StudentsPerDesk > 0 && snap.StudentsPerDesk != room.StudentsPerDesk))
                    return false;
            }

            int snapshotColumns = snap.Columns > 0 ? snap.Columns : room.Columns;
            HashSet<int> inactivePositions = null;
            if (snap.InactiveSeats != null)
            {
                inactivePositions = new HashSet<int>(snap.InactiveSeats);
                for (int r = 0; r < room.Rows; r++)
                {
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Seat seat = room.Seats[r, c];
                        if (seat == null) return false;
                        bool expectedActive = !inactivePositions.Contains(r * snapshotColumns + c);
                        if (seat.IsActive != expectedActive) return false;
                    }
                }
            }
            if (snap.DeskmateGroups != null && snap.Columns == room.Columns
                && !SameGroupLists(room.DeskmateGroups, snap.DeskmateGroups))
                return false;

            HashSet<long> occupiedPositions = new();
            HashSet<string> assignedStudents = new(StringComparer.Ordinal);
            foreach (StudentSeatPair pair in snap.Assignments)
            {
                if (pair == null) return false;
                if (pair.Row < 0 || pair.Row >= room.Rows || pair.Column < 0 || pair.Column >= room.Columns)
                    return false;
                if (inactivePositions != null
                    && inactivePositions.Contains(pair.Row * snapshotColumns + pair.Column))
                    return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!occupiedPositions.Add(key)) return false;
                if (pair.StudentId == null || !assignedStudents.Add(pair.StudentId)) return false;
                Seat seat = room.Seats[pair.Row, pair.Column];
                if (seat == null || seat.Student == null
                    || !string.Equals(seat.Student.Id, pair.StudentId, StringComparison.Ordinal))
                    return false;
            }
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null) return false;
                    if (seat.Student == null) continue;
                    long key = ((long)r << 32) | (uint)c;
                    if (!occupiedPositions.Contains(key)) return false;
                }
            }
            return true;
        }

        private static bool SameGroupLists(List<List<int>> left, List<List<int>> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
            {
                List<int> a = left[i];
                List<int> b = right[i];
                if (ReferenceEquals(a, b)) continue;
                if (a == null || b == null || a.Count != b.Count) return false;
                for (int j = 0; j < a.Count; j++)
                    if (a[j] != b[j]) return false;
            }
            return true;
        }

        /// <summary>
        /// 恢复快照是否不会改变任何状态：必须是当前标记的快照且内容与当前教室完全一致。
        /// 用于避免重复恢复当前快照产生空撤销步骤、清空重做栈或误标已修改。
        /// </summary>
        public static bool SnapshotRestoreUnchanged(SeatingSnapshot snapshot, Classroom room,
            int currentIndex, int restoreIndex)
        {
            return snapshot != null && restoreIndex >= 0 && currentIndex == restoreIndex
                && MatchesClassroom(snapshot, room);
        }

        /// <summary>
        /// 构建当前编辑状态的历史快照列表：若 CurrentSnapshotIndex 指向的快照与当前教室一致，
        /// 使用与预览一致的“锚点之前”历史；否则按新→旧顺序排除开头连续与当前相同的快照。
        /// 注意非匹配的 CurrentSnapshotIndex 指向快照仍可能是一份有效历史，不能无条件跳过。
        /// </summary>
        public static List<SeatingSnapshot> BuildHistoryForCurrentState(IList<SeatingSnapshot> snapshots,
            int currentIndex, Classroom room)
        {
            List<SeatingSnapshot> history = [];
            if (snapshots == null || room == null) return history;
            if (currentIndex >= 0 && currentIndex < snapshots.Count)
            {
                SeatingSnapshot currentSnap = snapshots[currentIndex];
                if (currentSnap != null && MatchesClassroom(currentSnap, room))
                    return BuildHistoryBefore(snapshots, currentIndex);
            }

            bool contentPrefix = true;
            for (int i = 0; i < snapshots.Count; i++)
            {
                SeatingSnapshot snap = snapshots[i];
                if (snap == null) continue;
                if (contentPrefix)
                {
                    if (MatchesClassroom(snap, room)) continue;
                    contentPrefix = false;
                }
                history.Add(snap);
            }
            return history;
        }

        /// <summary>
        /// 按“创建时间新→旧”稳定归一快照顺序：快照列表通常按新→旧存储，但旧文件或被外部
        /// 改写的列表未必满足该假设。规则引擎内部已按同一口径排序，统计页的“上一快照对比”
        /// “连续坐前/后排”与趋势图也必须用真正的最近顺序，否则会与规则判定口径互相矛盾。
        /// 创建时间相同的快照保持原有先后，保证同一列表重复归一结果一致。
        /// </summary>
        public static List<SeatingSnapshot> OrderNewestFirst(IList<SeatingSnapshot> snapshots)
        {
            List<SeatingSnapshot> result = [];
            if (snapshots == null) return result;
            List<SeatingSnapshot> items = [];
            foreach (SeatingSnapshot snap in snapshots)
                if (snap != null) items.Add(snap);
            int[] order = new int[items.Count];
            for (int i = 0; i < order.Length; i++) order[i] = i;
            Array.Sort(order, (int a, int b) =>
            {
                int cmp = items[b].CreateTime.CompareTo(items[a].CreateTime);
                return cmp != 0 ? cmp : a.CompareTo(b);
            });
            foreach (int i in order) result.Add(items[i]);
            return result;
        }

        /// <summary>
        /// 构建某个锚点快照之前（更旧）的历史列表：排除锚点自身与更新快照，
        /// 以锚点布局为基准跳过最近连续相同布局的快照，保留输入列表的新→旧顺序。
        /// </summary>
        public static List<SeatingSnapshot> BuildHistoryBefore(IList<SeatingSnapshot> snapshots, int anchorIndex)
        {
            List<SeatingSnapshot> history = [];
            if (snapshots == null || anchorIndex < 0 || anchorIndex >= snapshots.Count) return history;
            SeatingSnapshot anchor = snapshots[anchorIndex];
            if (anchor == null) return history;

            DateTime anchorTime = anchor.CreateTime;
            bool contentPrefix = true;
            Dictionary<long, string> anchorPositions = null;
            HashSet<long> matchedPositions = null;
            bool anchorIndexBuilt = false;
            bool anchorIndexValid = false;
            int anchorCount = 0;
            for (int i = 0; i < snapshots.Count; i++)
            {
                if (i == anchorIndex) continue;
                SeatingSnapshot candidate = snapshots[i];
                if (candidate == null || ReferenceEquals(candidate, anchor)) continue;
                bool older = candidate.CreateTime < anchorTime
                    || (candidate.CreateTime == anchorTime && i > anchorIndex);
                if (!older) continue;
                if (contentPrefix)
                {
                    if (!anchorIndexBuilt)
                    {
                        anchorIndexBuilt = true;
                        anchorIndexValid = TryBuildPositionMap(anchor.Assignments, out anchorPositions);
                        if (anchorIndexValid)
                        {
                            anchorCount = anchor.Assignments?.Count ?? 0;
                            matchedPositions = anchorCount > 0 ? new HashSet<long>(anchorCount) : null;
                        }
                    }
                    if (anchorIndexValid
                        && SameLayoutWithPositionIndex(candidate.Assignments, anchorCount,
                            anchorPositions, matchedPositions))
                        continue;
                }
                contentPrefix = false;
                history.Add(candidate);
            }
            return history;
        }

        private static bool TryBuildPositionMap(List<StudentSeatPair> pairs,
            out Dictionary<long, string> positions)
        {
            positions = null;
            if (pairs == null)
            {
                positions = [];
                return true;
            }
            Dictionary<long, string> map = new(pairs.Count);
            foreach (StudentSeatPair pair in pairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!map.TryAdd(key, pair.StudentId)) return false;
            }
            positions = map;
            return true;
        }

        private static bool SameLayoutWithPositionIndex(List<StudentSeatPair> candidatePairs,
            int expectedCount, Dictionary<long, string> anchorPositions, HashSet<long> matchedPositions)
        {
            if ((candidatePairs?.Count ?? 0) != expectedCount) return false;
            if (expectedCount == 0) return true;
            matchedPositions.Clear();
            foreach (StudentSeatPair pair in candidatePairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!anchorPositions.TryGetValue(key, out string studentId)
                    || !string.Equals(studentId, pair.StudentId, StringComparison.Ordinal))
                    return false;
                if (!matchedPositions.Add(key)) return false;
            }
            return true;
        }

        /// <summary>
        /// 比较两个快照的座位布局是否相同（学生与位置逐项对应，忽略记录顺序）。
        /// 用于历史快照前缀去重；含空记录或重复位置时保守返回 false。
        /// </summary>
        public static bool SameLayout(SeatingSnapshot left, SeatingSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            List<StudentSeatPair> leftPairs = left.Assignments ?? [];
            List<StudentSeatPair> rightPairs = right.Assignments ?? [];
            if (leftPairs.Count != rightPairs.Count) return false;
            Dictionary<long, string> positions = new(leftPairs.Count);
            foreach (StudentSeatPair pair in leftPairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!positions.TryAdd(key, pair.StudentId)) return false;
            }
            foreach (StudentSeatPair pair in rightPairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!positions.TryGetValue(key, out string studentId)
                    || !string.Equals(studentId, pair.StudentId, StringComparison.Ordinal))
                    return false;
                positions.Remove(key);
            }
            return positions.Count == 0;
        }
    }
}
