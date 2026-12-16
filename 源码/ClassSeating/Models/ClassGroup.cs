using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClassSeating.Models
{
    /// <summary>
    /// 座位快照 - 保存某一次排座结果的完整状态
    /// </summary>
    [Serializable]
    public class SeatingSnapshot
    {
        /// <summary>
        /// 快照唯一标识
        /// </summary>
        public string Id { get; set; }

        /// <summary>
        /// 快照名称（用户可自定义）
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 快照描述/备注
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// 排座结果数据（学生ID -> 座位位置）。
        /// 约定：修改列表内容（尤其原地同数量替换元素）后需调用 InvalidateLazyIndexes()，
        /// 或按现有写法替换为新列表/克隆副本，否则惰性索引可能读到旧内容。
        /// </summary>
        public List<StudentSeatPair> Assignments { get; set; }

        /// <summary>
        /// 排座得分（用于比较）
        /// </summary>
        public int TotalScore { get; set; }

        /// <summary>
        /// 硬约束满足数
        /// </summary>
        public int HardSatisfied { get; set; }

        /// <summary>
        /// 硬约束总数
        /// </summary>
        public int HardTotal { get; set; }

        /// <summary>
        /// 软约束满足数
        /// </summary>
        public int SoftSatisfied { get; set; }

        /// <summary>
        /// 软约束总数
        /// </summary>
        public int SoftTotal { get; set; }

        /// <summary>
        /// 快照类型（手动保存/自动保存/排座生成）
        /// </summary>
        public SnapshotType Type { get; set; }

        // ====== 快照对应的教室布局（0 表示旧文件未记录） ======
        public int Rows { get; set; }
        public int Columns { get; set; }
        public ClassroomDirection Direction { get; set; }
        public int PodiumWidth { get; set; }
        public bool HasDeskmates { get; set; }
        public int StudentsPerDesk { get; set; }

        /// <summary>
        /// 停用座位（编码为 Row * Columns + Column）。恢复快照时连同座位启停一起还原，
        /// 旧文件没有该字段时为空，表示未记录。
        /// </summary>
        public List<int> InactiveSeats { get; set; }

        /// <summary>
        /// 快照生成时的同桌分组（列分组）。null 表示旧文件未记录，评估时回退当前教室分组。
        /// </summary>
        public List<List<int>> DeskmateGroups { get; set; }

        // 惰性只读索引：历史规则、公平性统计和跨快照指标会按学生/座位高频查询同一快照，
        // 避免每次 O(N) 线性扫描。缓存只在集合引用或数量变化时重建，不参与序列化；
        // 原地同数量替换元素无法从引用/数量察觉，需显式调用 InvalidateLazyIndexes()。
        [NonSerialized] private Dictionary<string, StudentSeatPair> _assignmentByStudent;
        [NonSerialized] private StudentSeatPair _assignmentWithNullId;
        [NonSerialized] private Dictionary<long, StudentSeatPair> _assignmentByPosition;
        [NonSerialized] private HashSet<int> _inactiveSeatSet;
        [NonSerialized] private List<StudentSeatPair> _assignmentIndexSource;
        [NonSerialized] private int _assignmentIndexCount = -1;
        [NonSerialized] private List<int> _inactiveIndexSource;
        [NonSerialized] private int _inactiveIndexCount = -1;

        public SeatingSnapshot()
        {
            Id = Guid.NewGuid().ToString();
            CreateTime = DateTime.Now;
            Assignments = [];
            InactiveSeats = [];
            DeskmateGroups = null;
            Type = SnapshotType.Manual;
            Name = "";
            Description = "";
        }

        /// <summary>
        /// 从当前教室状态创建快照
        /// </summary>
        public static SeatingSnapshot FromClassroom(Classroom classroom, string name, SnapshotType type)
        {
            SeatingSnapshot snapshot = new()
            {
                Name = name,
                Type = type,
                Rows = classroom.Rows,
                Columns = classroom.Columns,
                Direction = classroom.Direction,
                PodiumWidth = classroom.PodiumWidth,
                HasDeskmates = classroom.HasDeskmates,
                StudentsPerDesk = classroom.StudentsPerDesk,
                DeskmateGroups = []
            };
            if (classroom.DeskmateGroups != null)
            {
                foreach (List<int> group in classroom.DeskmateGroups)
                    snapshot.DeskmateGroups.Add(group == null ? [] : [.. group]);
            }

            for (int r = 0; r < classroom.Rows; r++)
            {
                for (int c = 0; c < classroom.Columns; c++)
                {
                    Seat seat = classroom.Seats[r, c];
                    if (!seat.IsActive)
                        snapshot.InactiveSeats.Add(r * classroom.Columns + c);
                    if (seat.Student != null)
                    {
                        snapshot.Assignments.Add(new StudentSeatPair
                        {
                            StudentId = seat.Student.Id,
                            Row = r,
                            Column = c
                        });
                    }
                }
            }

            return snapshot;
        }

        private void EnsureAssignmentIndex()
        {
            int count = Assignments == null ? 0 : Assignments.Count;
            if (_assignmentByStudent != null
                && ReferenceEquals(_assignmentIndexSource, Assignments)
                && _assignmentIndexCount == count) return;
            Dictionary<string, StudentSeatPair> byStudent = new(StringComparer.Ordinal);
            StudentSeatPair nullIdPair = null;
            Dictionary<long, StudentSeatPair> byPosition = new();
            if (Assignments != null)
            {
                foreach (StudentSeatPair pair in Assignments)
                {
                    if (pair == null) continue;
                    if (pair.StudentId == null)
                    {
                        if (nullIdPair == null) nullIdPair = pair;
                    }
                    else if (!byStudent.ContainsKey(pair.StudentId)) byStudent[pair.StudentId] = pair;
                    long key = ((long)pair.Row << 32) | (uint)pair.Column;
                    if (!byPosition.ContainsKey(key)) byPosition[key] = pair;
                }
            }
            _assignmentByStudent = byStudent;
            _assignmentWithNullId = nullIdPair;
            _assignmentByPosition = byPosition;
            _assignmentIndexSource = Assignments;
            _assignmentIndexCount = count;
        }

        private void EnsureInactiveIndex()
        {
            int count = InactiveSeats == null ? 0 : InactiveSeats.Count;
            if (_inactiveSeatSet != null
                && ReferenceEquals(_inactiveIndexSource, InactiveSeats)
                && _inactiveIndexCount == count) return;
            HashSet<int> set = [];
            if (InactiveSeats != null)
                foreach (int index in InactiveSeats) set.Add(index);
            _inactiveSeatSet = set;
            _inactiveIndexSource = InactiveSeats;
            _inactiveIndexCount = count;
        }

        /// <summary>判断指定座位在快照中是否已停用（旧快照未记录 InactiveSeats 时视为未停用）。</summary>
        public bool IsSeatInactive(int row, int column, int fallbackColumns)
        {
            if (InactiveSeats == null || InactiveSeats.Count == 0) return false;
            int columns = Columns > 0 ? Columns : fallbackColumns;
            if (columns <= 0 || row < 0 || column < 0 || column >= columns) return false;
            EnsureInactiveIndex();
            return _inactiveSeatSet.Contains(row * columns + column);
        }

        /// <summary>
        /// 获取某个学生在快照中的座位位置（重复记录时与旧线性查找一致，返回第一条）。
        /// </summary>
        public StudentSeatPair GetStudentSeat(string studentId)
        {
            EnsureAssignmentIndex();
            if (studentId == null) return _assignmentWithNullId;
            return _assignmentByStudent.TryGetValue(studentId, out StudentSeatPair pair) ? pair : null;
        }

        /// <summary>按座位位置查找快照中的学生记录（重复记录时返回第一条）。</summary>
        public StudentSeatPair FindStudentSeatAt(int row, int column)
        {
            EnsureAssignmentIndex();
            return _assignmentByPosition.TryGetValue(((long)row << 32) | (uint)column, out StudentSeatPair pair)
                ? pair : null;
        }

        /// <summary>
        /// 显式使学生/座位及停用座位的惰性索引失效；原地修改 Assignments/InactiveSeats 内容后调用。
        /// 替换列表引用或增减元素数量仍会自动重建。
        /// </summary>
        public void InvalidateLazyIndexes()
        {
            _assignmentByStudent = null;
            _assignmentWithNullId = null;
            _assignmentByPosition = null;
            _assignmentIndexSource = null;
            _assignmentIndexCount = -1;
            _inactiveSeatSet = null;
            _inactiveIndexSource = null;
            _inactiveIndexCount = -1;
        }

        public override string ToString()
        {
            string typeText = "";
            switch (Type)
            {
                case SnapshotType.Manual: typeText = "手动"; break;
                case SnapshotType.Auto: typeText = "自动"; break;
                case SnapshotType.Generated: typeText = "排座"; break;
            }
            return string.Format("[{0}] {1} ({2})", typeText, Name, CreateTime.ToString("MM-dd HH:mm"));
        }
    }

    /// <summary>
    /// 快照类型
    /// </summary>
    public enum SnapshotType
    {
        Manual = 0,    // 手动保存
        Auto = 1,      // 自动保存
        Generated = 2  // 排座生成
    }

    /// <summary>
    /// 用户自建的规则架：可多层嵌套，规则可以放入任意一层。
    /// 与“规则组”不同，规则架只影响组织方式，不改变规则语义。
    /// </summary>
    [Serializable]
    public class RuleFolder
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ParentId { get; set; }

        public RuleFolder()
        {
            Id = Guid.NewGuid().ToString("N");
            Name = "新规则架";
            ParentId = "";
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// 班级 - 管理一个班级的学生、规则和座位快照历史
    /// </summary>
    [Serializable]
    public class ClassGroup
    {
        /// <summary>
        /// 班级级设置的键名。班级级设置覆盖全局设置，并随班级文件一起保存。
        /// </summary>
        public static class SettingKeys
        {
            public const string AutoSaveSnapshot = "AutoSaveSnapshot";
            public const string MaxSolveSeconds = "MaxSolveSeconds";
            public const string SolveStrength = "SolveStrength";
            public const string MaxSnapshots = "MaxSnapshots";
            public const string SolverSeed = "SolverSeed";
            public const string UseGeneticAlgorithm = "UseGeneticAlgorithm";
            public const string UseParetoPopulation = "UseParetoPopulation";
            public const string SearchRandomness = "SearchRandomness";
        }

        [NonSerialized]
        private List<string> _loadWarnings;

        /// <summary>读取时发现的可修复问题（不阻断打开文件）。</summary>
        public List<string> LoadWarnings
        {
            get { return _loadWarnings; }
            set { _loadWarnings = value; }
        }

        /// <summary>
        /// 班级唯一标识
        /// </summary>
        public string Id { get; set; }

        /// <summary>
        /// 班级名称
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 年级
        /// </summary>
        public string Grade { get; set; }

        /// <summary>
        /// 班级学生列表
        /// </summary>
        public List<Student> Students { get; set; }

        /// <summary>
        /// 教室布局
        /// </summary>
        public Classroom Classroom { get; set; }

        /// <summary>
        /// 排座规则列表
        /// </summary>
        public List<SeatingRule> Rules { get; set; }

        /// <summary>
        /// 用户自建的规则架（可嵌套）。SeatingRule.FolderId 指向这里的 Id。
        /// </summary>
        public List<RuleFolder> RuleFolders { get; set; }

        /// <summary>
        /// 座位快照历史（按时间倒序，最新的在前）
        /// </summary>
        public List<SeatingSnapshot> Snapshots { get; set; }

        /// <summary>
        /// 当前活动的快照索引（-1 表示当前编辑状态，未保存为快照）
        /// </summary>
        public int CurrentSnapshotIndex { get; set; }

        /// <summary>
        /// 创建时间
        /// </summary>
        public DateTime CreateTime { get; set; }

        /// <summary>
        /// 最后修改时间
        /// </summary>
        public DateTime LastModifyTime { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        public string Notes { get; set; }

        /// <summary>
        /// 班级级设置（覆盖全局设置）。只保存在本班级文件中，切换班级互不影响。
        /// </summary>
        public Dictionary<string, string> Settings { get; set; }

        public ClassGroup()
        {
            Id = Guid.NewGuid().ToString();
            Name = "新班级";
            Grade = "";
            Students = [];
            Classroom = new Classroom(6, 8);
            Rules = [];
            RuleFolders = [];
            Snapshots = [];
            Settings = [];
            CurrentSnapshotIndex = -1;
            CreateTime = DateTime.Now;
            LastModifyTime = DateTime.Now;
            Notes = "";
        }

        /// <summary>读取班级级设置；未设置时返回回退值。</summary>
        public string GetSetting(string key, string fallback)
        {
            if (Settings != null && !string.IsNullOrEmpty(key)
                && Settings.TryGetValue(key, out string value) && value != null)
                return value;
            return fallback;
        }

        public int GetSettingInt(string key, int fallback)
        {
            string text = GetSetting(key, null);
            return int.TryParse(text, out int value) ? value : fallback;
        }

        public bool GetSettingBool(string key, bool fallback)
        {
            string text = GetSetting(key, null);
            return bool.TryParse(text, out bool value) ? value : fallback;
        }

        /// <summary>写入班级级设置；value 为 null 时删除该键并回落到全局设置。</summary>
        public void SetSetting(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            Settings ??= [];
            if (value == null) Settings.Remove(key);
            else Settings[key] = value;
        }

        public void SetSetting(string key, int value)
        {
            SetSetting(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public void SetSetting(string key, bool value)
        {
            SetSetting(key, value ? "True" : "False");
        }

        /// <summary>
        /// 添加快照
        /// </summary>
        public void AddSnapshot(SeatingSnapshot snapshot, int maxSnapshots)
        {
            if (snapshot == null) return;
            if (maxSnapshots < 1) maxSnapshots = 1; // 0/负数不能把快照列表清空后留下非法索引
            Snapshots ??= [];

            Snapshots.Insert(0, snapshot);
            // 限制最大数量
            while (Snapshots.Count > maxSnapshots)
            {
                Snapshots.RemoveAt(Snapshots.Count - 1);
            }
            CurrentSnapshotIndex = 0;
            LastModifyTime = DateTime.Now;
        }

        /// <summary>
        /// 获取指定索引的快照（0 为最新）
        /// </summary>
        public SeatingSnapshot GetSnapshot(int index)
        {
            if (index >= 0 && index < Snapshots.Count)
                return Snapshots[index];
            return null;
        }

        /// <summary>
        /// 按 Id 查找快照索引；Id 为空或不存在时返回 -1。
        /// </summary>
        public int IndexOfSnapshot(string id)
        {
            if (string.IsNullOrEmpty(id) || Snapshots == null) return -1;
            for (int i = 0; i < Snapshots.Count; i++)
            {
                SeatingSnapshot snap = Snapshots[i];
                if (snap != null && string.Equals(snap.Id, id, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// 删除指定索引的快照
        /// </summary>
        public void RemoveSnapshot(int index)
        {
            if (index >= 0 && index < Snapshots.Count)
            {
                Snapshots.RemoveAt(index);
                if (CurrentSnapshotIndex == index)
                    CurrentSnapshotIndex = -1;
                else if (CurrentSnapshotIndex > index)
                    CurrentSnapshotIndex--;

                if (CurrentSnapshotIndex >= Snapshots.Count)
                    CurrentSnapshotIndex = Snapshots.Count - 1;
                LastModifyTime = DateTime.Now;
            }
        }

        public override string ToString()
        {
            return Name;
        }
    }
}
