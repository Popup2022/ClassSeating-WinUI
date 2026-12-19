using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>一份文档的撤销/重做状态（紧凑布局 + 座位分配 + 快照引用 + 克隆的学生/规则/设置）。</summary>
    internal sealed class UiState
    {
        public RoomLayoutState Room;
        public Dictionary<string, SeatPosition> Assignments = [];
        public List<SeatingSnapshot> Snapshots = [];
        public int CurrentSnapshotIndex;
        public List<Student> Students = [];
        public List<SeatingRule> Rules = [];
        public List<RuleFolder> RuleFolders = [];
        public Dictionary<string, string> Settings = [];
        public string Name;
        public string Grade;
        public string Notes;
        /// <summary>产生这份状态的操作名，用于“撤销：xxx”。</summary>
        public string ActionName = null;
        /// <summary>0 表示非保存点；非 0 时若等于当前保存令牌则还原为已保存。</summary>
        public long SavedToken = 0;
    }

    internal readonly struct SeatPosition
    {
        public SeatPosition(int row, int column) { Row = row; Column = column; }
        public int Row { get; }
        public int Column { get; }
    }

    /// <summary>撤销状态里的紧凑教室布局：只保存尺寸/方向/停用与标签差异，不克隆整份座位对象数组。</summary>
    internal sealed class RoomLayoutState
    {
        public string Name;
        public int Rows;
        public int Columns;
        public ClassroomDirection Direction;
        public int PodiumWidth;
        public bool HasDeskmates;
        public int StudentsPerDesk;
        public bool[] Active;
        public Dictionary<int, string> Labels;
        public List<List<int>> DeskmateGroups;
    }

    /// <summary>
    /// 撤销状态内容比较（纯逻辑，可被回归测试直接链接）。
    /// 用于区分“仅班级名称/年级/备注变化”的撤销/重做：布局、学生、规则、快照、设置都未变时
    /// 可以保留最近排座结果与高亮；其余变化仍清空旧结果，避免违规标注与当前状态错位。
    /// </summary>
    internal static class UndoStateComparer
    {
        public static bool OnlyClassInfoChanged(UiState current, UiState target)
        {
            if (current == null || target == null) return false;
            return SameRoom(current.Room, target.Room)
                && SameAssignments(current.Assignments, target.Assignments)
                && SameSnapshots(current.Snapshots, target.Snapshots)
                && current.CurrentSnapshotIndex == target.CurrentSnapshotIndex
                && SameStudents(current.Students, target.Students)
                && SameRules(current.Rules, target.Rules)
                && SameFolders(current.RuleFolders, target.RuleFolders)
                && SameDictionary(current.Settings, target.Settings);
        }

        private static bool SameRoom(RoomLayoutState left, RoomLayoutState right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            if (!SameText(left.Name, right.Name)
                || left.Rows != right.Rows || left.Columns != right.Columns
                || left.Direction != right.Direction || left.PodiumWidth != right.PodiumWidth
                || left.HasDeskmates != right.HasDeskmates
                || left.StudentsPerDesk != right.StudentsPerDesk)
                return false;
            if (!SameBoolArray(left.Active, right.Active)) return false;
            return SameLabels(left.Labels, right.Labels)
                && SameNestedInts(left.DeskmateGroups, right.DeskmateGroups);
        }

        private static bool SameBoolArray(bool[] left, bool[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        private static bool SameLabels(Dictionary<int, string> left, Dictionary<int, string> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            if (leftCount == 0) return true;
            foreach (KeyValuePair<int, string> kv in left)
            {
                if (!right.TryGetValue(kv.Key, out string value)) return false;
                if (!SameText(kv.Value, value)) return false;
            }
            return true;
        }

        private static bool SameNestedInts(List<List<int>> left, List<List<int>> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            for (int i = 0; i < leftCount; i++)
            {
                List<int> a = left[i];
                List<int> b = right[i];
                int aCount = a == null ? 0 : a.Count;
                int bCount = b == null ? 0 : b.Count;
                if (aCount != bCount) return false;
                for (int j = 0; j < aCount; j++)
                    if (a[j] != b[j]) return false;
            }
            return true;
        }

        private static bool SameAssignments(Dictionary<string, SeatPosition> left,
            Dictionary<string, SeatPosition> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            if (leftCount == 0) return true;
            foreach (KeyValuePair<string, SeatPosition> kv in left)
            {
                if (!right.TryGetValue(kv.Key, out SeatPosition other)) return false;
                if (kv.Value.Row != other.Row || kv.Value.Column != other.Column) return false;
            }
            return true;
        }

        private static bool SameSnapshots(List<SeatingSnapshot> left, List<SeatingSnapshot> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            // 快照采用写时复制：未修改的快照共享引用；引用变化说明快照列表/内容发生过修改。
            for (int i = 0; i < leftCount; i++)
                if (!ReferenceEquals(left[i], right[i])) return false;
            return true;
        }

        private static bool SameStudents(List<Student> left, List<Student> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            for (int i = 0; i < leftCount; i++)
                if (!SameStudent(left[i], right[i])) return false;
            return true;
        }

        private static bool SameStudent(Student left, Student right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return SameText(left.Id, right.Id)
                && SameText(left.Name, right.Name)
                && left.Gender == right.Gender
                && left.Height == right.Height
                && SameDouble(left.Vision, right.Vision)
                && SameText(left.StudentNumber, right.StudentNumber)
                && SameText(left.Notes, right.Notes)
                && SameText(left.Group, right.Group)
                && left.IsLeader == right.IsLeader
                && left.Grade == right.Grade
                && SameDictionary(left.CustomProperties, right.CustomProperties);
        }

        private static bool SameRules(List<SeatingRule> left, List<SeatingRule> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            for (int i = 0; i < leftCount; i++)
                if (!SameRule(left[i], right[i])) return false;
            return true;
        }

        /// <summary>
        /// 规则编辑器草稿与当前活规则是否逐项一致（与撤销状态同一字段口径，含规则架归属）。
        /// 供“保存无变化则不压撤销栈”复用，避免两处比较标准漂移。
        /// </summary>
        public static bool SameRuleContent(SeatingRule left, SeatingRule right)
        {
            return SameRule(left, right);
        }

        private static bool SameRule(SeatingRule left, SeatingRule right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            return SameText(left.Id, right.Id)
                && left.RuleType == right.RuleType
                && SameText(left.Name, right.Name)
                && SameText(left.Description, right.Description)
                && left.Priority == right.Priority
                && SameTextList(left.StudentIds, right.StudentIds)
                && SameText(left.FolderId, right.FolderId)
                && left.IsEnabled == right.IsEnabled
                && left.StudentSelector == right.StudentSelector
                && SameText(left.StudentSelectorValue, right.StudentSelectorValue)
                && left.SeatRange == right.SeatRange
                && SameText(left.SeatRangeValue, right.SeatRangeValue)
                && left.IsComposite == right.IsComposite
                && SameTextList(left.ChildRuleIds, right.ChildRuleIds)
                && left.CompositeOp == right.CompositeOp
                && left.TypeUnknown == right.TypeUnknown
                && SameText(left.OriginalTypeName, right.OriginalTypeName)
                && left.HasInvalidStudentReferences == right.HasInvalidStudentReferences
                && left.HasInvalidCompositeReferences == right.HasInvalidCompositeReferences
                && SameDictionary(left.Parameters, right.Parameters)
                && left.Polarity == right.Polarity
                && left.Usage == right.Usage
                && left.PairAllRequired == right.PairAllRequired;
        }

        private static bool SameFolders(List<RuleFolder> left, List<RuleFolder> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            for (int i = 0; i < leftCount; i++)
            {
                RuleFolder a = left[i];
                RuleFolder b = right[i];
                if (ReferenceEquals(a, b)) continue;
                if (a == null || b == null) return false;
                if (!SameText(a.Id, b.Id) || !SameText(a.Name, b.Name)
                    || !SameText(a.ParentId, b.ParentId))
                    return false;
            }
            return true;
        }

        private static bool SameTextList(List<string> left, List<string> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            for (int i = 0; i < leftCount; i++)
                if (!SameText(left[i], right[i])) return false;
            return true;
        }

        private static bool SameDictionary(Dictionary<string, string> left, Dictionary<string, string> right)
        {
            if (ReferenceEquals(left, right)) return true;
            int leftCount = left == null ? 0 : left.Count;
            int rightCount = right == null ? 0 : right.Count;
            if (leftCount != rightCount) return false;
            if (leftCount == 0) return true;
            foreach (KeyValuePair<string, string> kv in left)
            {
                if (!right.TryGetValue(kv.Key, out string value)) return false;
                if (!SameText(kv.Value, value)) return false;
            }
            return true;
        }

        private static bool SameText(string left, string right)
        {
            return string.Equals(left ?? "", right ?? "", StringComparison.Ordinal);
        }

        private static bool SameDouble(double left, double right)
        {
            return left.Equals(right);
        }
    }
}
