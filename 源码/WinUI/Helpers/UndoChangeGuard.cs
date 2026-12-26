using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 数据操作“无实际变化”判定（纯函数）：避免确认/重复点击在撤销栈压入空步骤、
    /// 标记未保存或清空重做栈。判定偏保守，只有确认模型值前后完全一致时才返回 true。
    /// </summary>
    public static class UndoChangeGuard
    {
        public static bool SwapSeatsUnchanged(Seat a, Seat b)
        {
            if (a == null || b == null || ReferenceEquals(a, b)) return true;
            return ReferenceEquals(a.Student, b.Student);
        }

        /// <summary>
        /// 座位启停是否没有实际变化：状态相同即无变化（停用座位不会残留学生被反复清空）。
        /// 座位引用为空按“无法判定”处理，返回 false 交给调用方自行兜底。
        /// </summary>
        public static bool SeatToggleUnchanged(Seat seat, bool active)
        {
            if (seat == null) return false;
            return seat.IsActive == active;
        }

        public static bool AssignStudentUnchanged(Classroom room, Seat target, Student student)
        {
            if (room == null || target == null) return false;
            if (student == null) return target.Student == null;
            if (!ReferenceEquals(target.Student, student)) return false;
            // 若同一学生异常地还出现在其它座位，安排操作会顺带清理重复座位，属于实际变化。
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null) return false;
                    if (!ReferenceEquals(seat, target) && seat.Student != null
                        && seat.Student.Id == student.Id)
                        return false;
                }
            }
            return true;
        }

        public static bool HasAnySeatedStudent(Classroom room)
        {
            if (room == null) return false;
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                    if (room.Seats[r, c].Student != null) return true;
            return false;
        }

        public static bool AllSeatsAtActiveState(Classroom room, bool active)
        {
            if (room == null) return false;
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null) return false;
                    if (active)
                    {
                        if (!seat.IsActive) return false;
                    }
                    else if (seat.IsActive || seat.Student != null)
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        public static bool ClassroomLayoutUnchanged(Classroom room, int rows, int columns,
            ClassroomDirection direction, int podiumWidth, bool hasDeskmates, int studentsPerDesk)
        {
            if (room == null) return false;
            int normalizedPerDesk = Math.Max(1, Math.Min(6, studentsPerDesk));
            return room.Rows == rows
                && room.Columns == columns
                && room.Direction == direction
                && room.PodiumWidth == podiumWidth
                && room.HasDeskmates == hasDeskmates
                && room.StudentsPerDesk == normalizedPerDesk
                && DeskmateGroupsWellFormed(room.DeskmateGroups, columns);
        }

        public static bool DeskmateToggleUnchanged(Classroom room, int col)
        {
            if (room == null) return true;
            return !room.HasDeskmates || col < 0 || col >= room.Columns - 1;
        }

        public static bool DeskmateResetUnchanged(Classroom room, int? studentsPerDesk)
        {
            if (room == null) return false;
            int targetPerDesk = Math.Max(1, Math.Min(6, studentsPerDesk ?? room.StudentsPerDesk));
            if (room.StudentsPerDesk != targetPerDesk) return false;
            return HaveSameGroups(room.DeskmateGroups,
                Classroom.GenerateDefaultDeskmateGroups(room.Columns, targetPerDesk));
        }

        public static bool SnapshotRenameUnchanged(SeatingSnapshot snapshot, string name)
        {
            return snapshot != null && string.Equals(snapshot.Name, name, StringComparison.Ordinal);
        }

        public static bool ClassInfoUnchanged(ClassGroup group, string name, string grade, string notes)
        {
            if (group == null) return false;
            string nextName = NormalizeClassName(name);
            string nextGrade = NormalizeClassGrade(grade);
            string nextNotes = NormalizeClassNotes(notes);
            return string.Equals(group.Name, nextName, StringComparison.Ordinal)
                && string.Equals(group.Grade, nextGrade, StringComparison.Ordinal)
                && string.Equals(group.Notes, nextNotes, StringComparison.Ordinal);
        }

        /// <summary>班级信息名称/年级统一去首尾空白，备注保持原样（与班级信息对话框提交口径一致）。</summary>
        public static string NormalizeClassName(string name)
        {
            return name == null ? "" : name.Trim();
        }

        public static string NormalizeClassGrade(string grade)
        {
            return grade == null ? "" : grade.Trim();
        }

        public static string NormalizeClassNotes(string notes)
        {
            return notes ?? "";
        }

        /// <summary>
        /// 写回班级信息并刷新修改时间；不触碰座位布局、规则、快照或最近结果引用。
        /// </summary>
        public static void ApplyClassInfo(ClassGroup group, string name, string grade, string notes)
        {
            if (group == null) return;
            group.Name = NormalizeClassName(name);
            group.Grade = NormalizeClassGrade(grade);
            group.Notes = NormalizeClassNotes(notes);
            group.LastModifyTime = DateTime.Now;
        }

        /// <summary>把新的班级名同步到会话内结果历史所附带的轻量班级快照，保持历史报告标题一致。</summary>
        public static void SyncHistoricalClassName(IEnumerable<ClassGroup> historySnapshots, string className)
        {
            if (historySnapshots == null) return;
            string name = className ?? "";
            foreach (ClassGroup snapshot in historySnapshots)
            {
                if (snapshot != null) snapshot.Name = name;
            }
        }

        public static bool FixedPositionRuleAlreadyMatches(SeatingRule rule, Student student, Seat seat)
        {
            if (rule == null || student == null || seat == null) return false;
            if (rule.GetEffectiveType() != RuleType.FixedPosition || !rule.IsEnabled) return false;
            if (rule.StudentSelector != StudentSelectorType.Individual) return false;
            if (rule.StudentIds == null || rule.StudentIds.Count != 1
                || !string.Equals(rule.StudentIds[0], student.Id, StringComparison.Ordinal))
                return false;
            string row = (seat.Row + 1).ToString();
            string column = (seat.Column + 1).ToString();
            return string.Equals(rule.GetParamString(SeatingRule.ParamKeys.Row, ""), row, StringComparison.Ordinal)
                && string.Equals(rule.GetParamString(SeatingRule.ParamKeys.Column, ""), column, StringComparison.Ordinal);
        }

        public static bool RulesAlreadyAtEnabledState(IList<SeatingRule> rules, bool enabled)
        {
            if (rules == null || rules.Count == 0) return false;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || rule.IsEnabled != enabled) return false;
            }
            return true;
        }

        public static bool RuleAlreadyStandalone(ClassGroup group, SeatingRule rule)
        {
            if (group == null || rule == null) return false;
            if (rule.Usage != RuleUsage.Standalone) return false;
            return RuleTree.GetParentGroups(group.Rules, rule.Id).Count == 0;
        }

        /// <summary>
        /// 规则编辑器“保存”是否没有任何实际效果：草稿与当前活规则逐项一致，且不会产生副作用
        /// （“独立生效”不会把规则从上级规则组摘出、组合规则的子规则参与方式无需回改）。
        /// 命中时调用方应跳过压栈，否则会留下一个看不出效果的空撤销步骤并误清空重做栈。
        /// </summary>
        public static bool RuleSaveUnchanged(List<SeatingRule> rules, SeatingRule live,
            SeatingRule draft, List<SeatingRule> parentsBefore)
        {
            if (live == null || draft == null) return false;
            if (!UndoStateComparer.SameRuleContent(live, draft)) return false;
            if (draft.Usage == RuleUsage.Standalone && parentsBefore != null
                && parentsBefore.Count > 0) return false;
            if (!draft.IsComposite || draft.ChildRuleIds == null) return true;
            foreach (string id in draft.ChildRuleIds)
            {
                SeatingRule child = RuleTree.Find(rules, id);
                // 子规则缺失时保存会改写引用，属于实际变化；参与方式尚未标记为子规则也要改写。
                if (child == null) return false;
                if (child.Usage != RuleUsage.SubRuleOnly) return false;
            }
            return true;
        }

        public static bool AnyLeaderStateChange(IEnumerable<Student> students, bool leader)
        {
            if (students == null) return false;
            foreach (Student student in students)
            {
                if (student != null && student.IsLeader != leader) return true;
            }
            return false;
        }

        public static bool AnyGroupChange(IEnumerable<Student> students, string group)
        {
            if (students == null) return false;
            string target = group ?? "";
            foreach (Student student in students)
            {
                if (student != null
                    && !string.Equals(student.Group ?? "", target, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool DeskmateGroupsWellFormed(List<List<int>> groups, int columns)
        {
            if (groups == null || columns <= 0) return false;
            HashSet<int> claimed = [];
            foreach (List<int> group in groups)
            {
                if (group == null || group.Count == 0) return false;
                foreach (int col in group)
                {
                    if (col < 0 || col >= columns) return false;
                    if (!claimed.Add(col)) return false;
                }
            }
            return claimed.Count == columns;
        }

        private static bool HaveSameGroups(List<List<int>> left, List<List<int>> right)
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
    }
}
