using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>
    /// 教室模型
    /// </summary>
    [Serializable]
    public class Classroom
    {
        /// <summary>
        /// 教室名称
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 总行数
        /// </summary>
        public int Rows { get; set; }

        /// <summary>
        /// 总列数
        /// </summary>
        public int Columns { get; set; }

        /// <summary>
        /// 座位数组 [行, 列]
        /// </summary>
        public Seat[,] Seats { get; set; }

        /// <summary>
        /// 教室方向（讲台在哪面墙）
        /// </summary>
        public ClassroomDirection Direction { get; set; }

        /// <summary>
        /// 讲台宽度（占几列），默认为4
        /// </summary>
        public int PodiumWidth { get; set; }

        /// <summary>
        /// 同桌模式：true表示启用同桌，false表示单人桌
        /// </summary>
        public bool HasDeskmates
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                NotifyLayoutChanged();
            }
        }

        /// <summary>
        /// 每桌人数（默认为2）
        /// </summary>
        public int StudentsPerDesk
        {
            get;
            set
            {
                int normalized = Math.Max(1, Math.Min(6, value));
                if (field == normalized) return;
                field = normalized;
                NotifyLayoutChanged();
            }
        }

        /// <summary>
        /// 同桌对配置：每个元素是一组列号列表，表示这些列属于同一"桌"
        /// 例如：
        /// - 默认6列同桌模式：[[0,1], [2,3], [4,5]]
        /// - 左右单桌中间同桌：[[0], [1,2], [3,4], [5]]
        /// - 无同桌模式：[[0], [1], [2], [3], [4], [5]]
        /// </summary>
        public List<List<int>> DeskmateGroups
        {
            get;
            set
            {
                bool changed = !HaveSameDeskmateGroups(field, value);
                field = value;
                if (changed) NotifyDeskmateGroupsChanged();
            }
        }

        /// <summary>布局语义版本；规则缓存仅比较该标量即可判断同桌分组是否变化。</summary>
        internal long LayoutVersion { get; private set; }

        internal void NotifyDeskmateGroupsChanged()
        {
            NotifyLayoutChanged();
        }

        internal void NotifyLayoutChanged()
        {
            LayoutVersion++;
        }

        public Classroom()
        {
            Rows = 6;
            Columns = 8;
            Direction = ClassroomDirection.North;
            PodiumWidth = 4;
            HasDeskmates = true;
            StudentsPerDesk = 2;
            InitializeSeats();
            DeskmateGroups = GenerateDefaultDeskmateGroups(Columns);
        }

        public Classroom(int rows, int columns)
        {
            Rows = rows;
            Columns = columns;
            Direction = ClassroomDirection.North;
            PodiumWidth = 4;
            HasDeskmates = true;
            StudentsPerDesk = 2;
            InitializeSeats();
            DeskmateGroups = GenerateDefaultDeskmateGroups(columns);
        }

        /// <summary>
        /// 初始化座位数组
        /// </summary>
        public void InitializeSeats()
        {
            Seats = new Seat[Rows, Columns];
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    Seat seat = new Seat(r, c, true);
                    seat.Owner = this;
                    Seats[r, c] = seat;
                }
            }
            NotifyLayoutChanged();
        }

        /// <summary>
        /// 获取有效座位数量
        /// </summary>
        public int GetActiveSeatCount()
        {
            int count = 0;
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    if (Seats[r, c].IsActive)
                        count++;
                }
            }
            return count;
        }

        /// <summary>
        /// 单次全表扫描统计座位使用情况：有效座位数、已入座人数、有效座位上的已入座人数。
        /// 供状态栏/导航栏/统计/教室摘要共用，避免同一刷新流程重复扫描整张座位表。
        /// </summary>
        public void GetSeatUsage(out int activeSeats, out int seatedStudents, out int occupiedActiveSeats)
        {
            int active = 0;
            int seated = 0;
            int occupiedActive = 0;
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    Seat seat = Seats[r, c];
                    bool isActive = seat.IsActive;
                    if (isActive) active++;
                    if (seat.Student != null)
                    {
                        seated++;
                        if (isActive) occupiedActive++;
                    }
                }
            }
            activeSeats = active;
            seatedStudents = seated;
            occupiedActiveSeats = occupiedActive;
        }

        /// <summary>
        /// 获取所有有效座位列表
        /// </summary>
        public List<Seat> GetActiveSeats()
        {
            List<Seat> seats = [];
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    if (Seats[r, c].IsActive)
                        seats.Add(Seats[r, c]);
                }
            }
            return seats;
        }

        /// <summary>
        /// 获取某学生的座位
        /// </summary>
        public Seat GetStudentSeat(Student student)
        {
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    if (Seats[r, c].Student != null && Seats[r, c].Student.Id == student.Id)
                        return Seats[r, c];
                }
            }
            return null;
        }

        /// <summary>
        /// 清除所有学生座位分配
        /// </summary>
        public void ClearAllAssignments()
        {
            for (int r = 0; r < Rows; r++)
            {
                for (int c = 0; c < Columns; c++)
                {
                    Seats[r, c].Student = null;
                }
            }
        }

        /// <summary>
        /// 获取第一个可用的同桌座位（兼容旧调用；多人桌请使用 GetDeskmateSeats）。
        /// </summary>
        public Seat GetDeskmateSeat(Seat seat)
        {
            List<Seat> deskmates = GetDeskmateSeats(seat);
            return deskmates.Count > 0 ? deskmates[0] : null;
        }

        /// <summary>
        /// 获取同一排中与 seat 同桌的全部启用座位（一桌 3～6 人时返回组内所有其他成员）。
        /// </summary>
        public List<Seat> GetDeskmateSeats(Seat seat)
        {
            List<Seat> result = [];
            if (seat == null) return result;
            if (seat.Row < 0 || seat.Row >= Rows) return result;
            foreach (int col in GetDeskmateColumn(seat.Column))
            {
                if (col < 0 || col >= Columns) continue;
                Seat deskmate = Seats[seat.Row, col];
                if (deskmate != null && deskmate.IsActive) result.Add(deskmate);
            }
            return result;
        }

        /// <summary>
        /// 生成默认的同桌分组（连续两列一组）
        /// </summary>
        public static List<List<int>> GenerateDefaultDeskmateGroups(int columns)
        {
            return GenerateDefaultDeskmateGroups(columns, 2);
        }

        /// <summary>按“每桌人数”生成默认同桌分组（连续若干列为一桌）。</summary>
        public static List<List<int>> GenerateDefaultDeskmateGroups(int columns, int studentsPerDesk)
        {
            int size = Math.Max(1, Math.Min(6, studentsPerDesk));
            List<List<int>> groups = [];
            for (int c = 0; c < columns; c += size)
            {
                List<int> group = [];
                for (int k = 0; k < size && c + k < columns; k++)
                    group.Add(c + k);
                groups.Add(group);
            }
            return groups;
        }

        /// <summary>
        /// 检查某一列是否是同桌的左座（每桌的第一列）
        /// </summary>
        public bool IsDeskmateLeftSeat(int col)
        {
            if (!HasDeskmates || DeskmateGroups == null) return false;
            foreach (var group in DeskmateGroups)
            {
                if (group.Count >= 2 && group[0] == col)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 检查两列是否为同桌
        /// </summary>
        public bool AreDeskmates(int col1, int col2)
        {
            if (!HasDeskmates || DeskmateGroups == null) return false;
            if (col1 == col2) return false;
            if (col1 < 0 || col1 >= Columns || col2 < 0 || col2 >= Columns) return false;
            foreach (var group in DeskmateGroups)
            {
                if (group != null && group.Contains(col1) && group.Contains(col2))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 获取 col 所在同桌组中除自身外的全部同桌列号（升序、去重）；没有同桌时返回空列表。
        /// 两人桌返回 1 个，3～6 人桌返回组内全部其他成员，不再只返回某一个。
        /// </summary>
        public List<int> GetDeskmateColumn(int col)
        {
            List<int> result = [];
            if (!HasDeskmates || DeskmateGroups == null) return result;
            if (col < 0 || col >= Columns) return result;
            foreach (var group in DeskmateGroups)
            {
                if (group == null || group.Count < 2 || !group.Contains(col)) continue;
                foreach (int member in group)
                {
                    if (member == col || member < 0 || member >= Columns) continue;
                    if (!result.Contains(member)) result.Add(member);
                }
            }
            result.Sort();
            return result;
        }

        /// <summary>完整邻接映射别名：返回 col 的全部同桌列号（不含自身）。</summary>
        public List<int> GetDeskmateColumns(int col)
        {
            return GetDeskmateColumn(col);
        }

        /// <summary>
        /// 当列数变化时，重新生成默认同桌分组
        /// </summary>
        public void ResetDeskmateGroupsToDefault(int? studentsPerDesk = null)
        {
            if (studentsPerDesk.HasValue) StudentsPerDesk = studentsPerDesk.Value;
            DeskmateGroups = GenerateDefaultDeskmateGroups(Columns, StudentsPerDesk);
        }

        /// <summary>
        /// 切换第 col 列与第 col+1 列是否为同桌（合并 / 拆分相邻列）。
        /// 只调整这两列的分组关系，保留手工设置的非相邻同桌组。
        /// </summary>
        public void ToggleDeskmateAdjacent(int col)
        {
            if (!HasDeskmates || col < 0 || col >= Columns - 1) return;
            EnsureDeskmateGroups();

            int a = col;
            int b = col + 1;
            List<int> groupA = null;
            List<int> groupB = null;
            foreach (List<int> group in DeskmateGroups)
            {
                if (group.Contains(a)) groupA = group;
                if (group.Contains(b)) groupB = group;
            }

            if (groupA != null && ReferenceEquals(groupA, groupB))
            {
                // 拆开：按 a/b 的边界把同组列分成左右两半（保留非相邻的自定义成员）。
                List<int> left = [];
                List<int> right = [];
                foreach (int member in groupA)
                {
                    if (member <= a) left.Add(member);
                    else right.Add(member);
                }
                DeskmateGroups.Remove(groupA);
                if (left.Count > 0) DeskmateGroups.Add(left);
                if (right.Count > 0) DeskmateGroups.Add(right);
                NotifyLayoutChanged();
                return;
            }

            if (groupA == null && groupB == null)
            {
                DeskmateGroups.Add([a, b]);
                NotifyLayoutChanged();
                return;
            }
            if (groupA == null)
            {
                groupB.Add(a);
                groupB.Sort();
                NotifyLayoutChanged();
                return;
            }
            if (groupB == null)
            {
                groupA.Add(b);
                groupA.Sort();
                NotifyLayoutChanged();
                return;
            }
            // 两组都在：只把 a、b 抽出来组成新同桌，其余成员留在各自原组。
            // 不能整组合并，否则 0-1 与 2-3 会变成 0-1-2-3 的四人桌，
            // 让两个根本不相邻的学生成为“同桌”（表现为同桌关系错乱）。
            groupA.Remove(a);
            groupB.Remove(b);
            if (groupA.Count == 0) DeskmateGroups.Remove(groupA);
            if (groupB.Count == 0) DeskmateGroups.Remove(groupB);
            List<int> pair = [a, b];
            pair.Sort();
            DeskmateGroups.Add(pair);
            NotifyLayoutChanged();
        }

        /// <summary>
        /// 返回按列顺序去重的有效同桌组（仅含至少 2 列的组），供座位图整表/视口底板一次计算复用，
        /// 避免每行每列反复调用 GetDeskmateGroup 扫描分组并分配列表副本。
        /// </summary>
        public List<List<int>> GetDeskmateLayoutGroups()
        {
            List<List<int>> groups = [];
            if (!HasDeskmates || DeskmateGroups == null || DeskmateGroups.Count == 0) return groups;
            HashSet<int> seenStarts = [];
            for (int c = 0; c < Columns; c++)
            {
                List<int> group = GetDeskmateGroup(c);
                if (group.Count < 2) continue;
                int key = group[0];
                if (seenStarts.Add(key)) groups.Add(group);
            }
            return groups;
        }

        /// <summary>
        /// 返回 col 所在同桌组的全部列号（升序）；无同桌时返回仅含 col 的单元素列表。
        /// </summary>
        public List<int> GetDeskmateGroup(int col)
        {
            List<int> result = [col];
            if (!HasDeskmates || DeskmateGroups == null) return result;
            foreach (var group in DeskmateGroups)
            {
                if (group.Contains(col))
                {
                    result.Clear();
                    result.AddRange(group);
                    result.Sort();
                    return result;
                }
            }
            return result;
        }

        /// <summary>
        /// 确保同桌分组已初始化（用于向后兼容旧文件）
        /// </summary>
        public void EnsureDeskmateGroups()
        {
            if (DeskmateGroups == null)
            {
                DeskmateGroups = GenerateDefaultDeskmateGroups(Columns, StudentsPerDesk);
                return;
            }

            // 清理旧文件/手工编辑留下的越界/重复列号，避免绘制、同桌配对或规则计算异常。
            // 注意：单列组表示“该列没有同桌”，必须保留；若在此处删除单列组，
            // 每次切换同桌关系都会触发 Ensure 把拆开的组还原成默认分组（表现为“闪回”）。
            bool changed = false;
            HashSet<int> claimed = [];
            for (int i = 0; i < DeskmateGroups.Count; i++)
            {
                List<int> group = DeskmateGroups[i];
                if (group == null) continue;
                List<int> cleaned = [];
                foreach (int col in group)
                {
                    if (col < 0 || col >= Columns) continue;
                    if (claimed.Add(col)) cleaned.Add(col);
                }
                if (HaveSameColumns(group, cleaned)) continue;
                group.Clear();
                group.AddRange(cleaned);
                changed = true;
            }
            if (DeskmateGroups.RemoveAll(group => group == null || group.Count == 0) > 0)
                changed = true;
            if (DeskmateGroups.Count == 0)
            {
                List<List<int>> defaults = GenerateDefaultDeskmateGroups(Columns, StudentsPerDesk);
                if (HaveSameDeskmateGroups(DeskmateGroups, defaults))
                {
                    if (changed) NotifyLayoutChanged();
                }
                else
                {
                    DeskmateGroups = defaults;
                }
                return;
            }
            for (int col = 0; col < Columns; col++)
            {
                if (claimed.Contains(col)) continue;
                DeskmateGroups.Add([col]);
                changed = true;
            }
            if (changed) NotifyLayoutChanged();
        }

        private static bool HaveSameColumns(List<int> left, List<int> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        private static bool HaveSameDeskmateGroups(List<List<int>> left, List<List<int>> right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Count != right.Count) return false;
            for (int i = 0; i < left.Count; i++)
                if (!HaveSameColumns(left[i], right[i])) return false;
            return true;
        }
    }
}
