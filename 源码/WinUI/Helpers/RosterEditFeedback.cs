using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 学生名单与班级信息编辑的动作反馈口径（纯函数）：把“为什么不让改”“实际改了几个人”
    /// “删除会牵连到哪些座位/规则/快照”“复制出来的顺序按什么排”集中在一处，
    /// 供学生页、班级信息对话框、布局页与回归用例共用，避免状态栏提示、置灰原因和
    /// 确认框文案各说一套。本类只做判断与拼串，不改动数据、评分、规则语义与文件读写。
    /// </summary>
    public static class RosterEditFeedback
    {
        /// <summary>名单写操作的拦截主语：与状态栏守卫、按钮置灰提示共用同一说法（第 61 轮起取值来自 ClassActions 动作名表）。</summary>
        public static string EditSubject => ClassActions.Name(ClassAction.EditRoster);

        /// <summary>
        /// 名单文本框（姓名/学号/小组）统一的字数上限：输入框的 MaxLength 与场标签上的提示
        /// 都取自这里，改上限时提示会跟着走，不会出现“提示写 20 字、实际只能输 10 字”。
        /// </summary>
        public const int TextFieldLimit = 20;

        /// <summary>
        /// 名单类写操作（新增/编辑/删除/批量修改/导入/粘贴/设班干部/移组）被拦截的原因：
        /// 无班级、演示模式、排座中三种情况各有明确说法；允许修改时返回空串。
        /// 直接复用 <see cref="ShortcutConsistency.ReadOnlyNote"/>，保证状态栏提示与按钮置灰
        /// 原因同源，不会再出现“灰着但不知道为什么”或两处措辞不一致。
        /// </summary>
        public static string GuardReason(bool hasClass, bool isPresentationMode, bool isArranging)
        {
            return ShortcutConsistency.ReadOnlyNote(hasClass, isArranging, isPresentationMode,
                false, EditSubject);
        }

        /// <summary>
        /// 状态栏拦截语（第 60 轮）：判定顺序与 <see cref="GuardReason"/> 完全一致，只在排座中一档
        /// 额外说明「可按 Esc 取消排座」，让名单页点下去被拦时与工具栏、标签页说同一句话。
        /// 悬停与置灰仍用 <see cref="GuardReason"/>，避免拼接器再套一层括号。
        /// </summary>
        public static string StatusReason(bool hasClass, bool isPresentationMode, bool isArranging)
        {
            return ClassDocumentFeedback.StatusReason(hasClass, isArranging, isPresentationMode,
                EditSubject);
        }

        /// <summary>
        /// 把按钮原本的悬浮提示与置灰原因合成一条，可编辑时保持原文不变。
        /// 括号由 <see cref="ShortcutConsistency.ButtonTooltip"/> 统一加，这里不能再包一层。
        /// </summary>
        public static string TipWithReason(string baseTip, bool hasClass, bool isPresentationMode,
            bool isArranging)
        {
            return ShortcutConsistency.ButtonTooltip(baseTip ?? "",
                GuardReason(hasClass, isPresentationMode, isArranging));
        }

        /// <summary>
        /// 批量修改后的状态：只报“真的被改动”的人数，并说明选中但已不在名单、
        /// 以及原本已是目标值的人数，避免“已批量修改 N 名”与实际改动不符。
        /// </summary>
        public static string BulkEditStatus(int selectedCount, int liveCount, int changedCount)
        {
            return CountedStatus("已批量修改", "名学生", selectedCount, liveCount, changedCount,
                "人原本已是该值");
        }

        /// <summary>
        /// 设/取消班干部后的状态：与菜单项一样只在真的会改变时才执行，但反馈仍要说清
        /// 有多少人是本来就已经是这个状态。
        /// </summary>
        public static string LeaderStatus(bool leader, int selectedCount, int changedCount)
        {
            string action = leader ? "已设为班干部" : "已取消班干部";
            return CountedStatus(action, "人", selectedCount, selectedCount, changedCount,
                leader ? "人原本就是班干部" : "人原本就不是班干部");
        }

        /// <summary>移动到小组 / 清除小组归属后的状态，说明本来就在该组的人数。</summary>
        public static string GroupStatus(string group, int selectedCount, int changedCount)
        {
            string target = group ?? "";
            if (target.Length == 0)
            {
                return CountedStatus("已清除", "名学生的小组归属", selectedCount, selectedCount, changedCount,
                    "人原本就没有小组");
            }
            return CountedStatus("已移动", "名学生到小组：" + target, selectedCount, selectedCount, changedCount,
                "人原本就在该小组");
        }

        /// <summary>
        /// 批量写操作的通用反馈：先报动作与实际改动人数，再补“已不在名单/原本就是这个值”的差额说明。
        /// </summary>
        public static string CountedStatus(string action, string tail, int selectedCount, int liveCount,
            int changedCount, string unchangedNote)
        {
            int selected = selectedCount < 0 ? 0 : selectedCount;
            int live = liveCount < 0 ? 0 : liveCount;
            int changed = changedCount < 0 ? 0 : changedCount;
            List<string> notes = [];
            if (live < selected) notes.Add("选中 " + selected + " 人，" + (selected - live) + " 人已不在名单");
            if (live - changed > 0) notes.Add((live - changed) + " " + unchangedNote);
            string text = (action ?? "") + " " + changed + " " + (tail ?? "");
            return notes.Count == 0 ? text : text + "（" + string.Join("；", notes.ToArray()) + "）";
        }

        /// <summary>删除学生后的状态：按删除前统计的影响面回述清空了几个座位、修剪/删除了多少规则与快照。</summary>
        public static string DeletedStatus(string singleName, int count, RosterDeleteImpact impact)
        {
            string head = count == 1
                ? "已删除学生：" + (singleName ?? "")
                : "已删除 " + count + " 名学生";
            List<string> notes = [];
            if (impact != null)
            {
                if (impact.Seated > 0) notes.Add("清空 " + impact.Seated + " 个座位");
                if (impact.ReferencedRules > 0)
                {
                    string ruleNote = "修剪 " + impact.ReferencedRules + " 条规则的点名";
                    if (impact.RemovedRules > 0) ruleNote += "、删除其中 " + impact.RemovedRules + " 条";
                    notes.Add(ruleNote);
                }
                if (impact.AffectedSnapshots > 0)
                    notes.Add("清理 " + impact.AffectedSnapshots + " 条快照里的座位记录");
            }
            return notes.Count == 0 ? head + "（可用 Ctrl+Z 撤销）"
                : head + "（" + string.Join("、", notes.ToArray()) + "，可用 Ctrl+Z 撤销）";
        }

        /// <summary>
        /// 编辑单个学生的状态：多选时 Enter/F2/右键只编辑当前行，必须说明只改了其中一名，
        /// 否则用户会以为整批都被改过。
        /// </summary>
        public static string EditedSingleStatus(string name, int selectedCount)
        {
            string text = "已更新学生：" + (name ?? "");
            return selectedCount > 1
                ? text + "（当前选中 " + selectedCount + " 人，本次只编辑这一名；批量改字段请用“批量修改选中学生”）"
                : text;
        }

        /// <summary>
        /// 按名单显示顺序重排选中的学生：复制姓名/详细信息/跨班复制粘贴出去的行序
        /// 应与屏幕上看到的顺序一致，而不是鼠标点选的先后顺序。
        /// 显示顺序里找不到的（列表尚未刷新、撤销后对象已替换）保持原点选顺序补在末尾。
        /// </summary>
        public static List<Student> InDisplayOrder(IEnumerable<Student> selected,
            IEnumerable<Student> displayOrder)
        {
            List<Student> result = [];
            if (selected == null) return result;
            Dictionary<string, Student> pending = [];
            List<Student> fallback = [];
            foreach (Student student in selected)
            {
                if (student == null) continue;
                string id = student.Id ?? "";
                if (pending.ContainsKey(id)) continue;
                pending[id] = student;
                fallback.Add(student);
            }
            if (displayOrder != null)
            {
                foreach (Student shown in displayOrder)
                {
                    if (shown == null) continue;
                    if (pending.Remove(shown.Id ?? "", out Student hit)) result.Add(hit);
                }
            }
            // 剩余项按原来的点选顺序补上，保证一条都不会漏。
            foreach (Student student in fallback)
                if (student != null && pending.ContainsKey(student.Id ?? "")) result.Add(student);
            return result;
        }

        /// <summary>删除名单会牵连到的座位、规则与快照数量（只读统计，不改数据）。</summary>
        public static RosterDeleteImpact AnalyzeDelete(ClassGroup group, ICollection<string> ids)
        {
            RosterDeleteImpact impact = new();
            if (group == null || ids == null || ids.Count == 0) return impact;
            Classroom room = group.Classroom;
            if (room?.Seats != null)
            {
                for (int r = 0; r < room.Rows; r++)
                {
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Seat seat = room.Seats[r, c];
                        if (seat?.Student != null && ids.Contains(seat.Student.Id)) impact.Seated++;
                    }
                }
            }
            foreach (SeatingRule rule in group.Rules ?? [])
            {
                if (rule?.StudentIds == null) continue;
                bool touched = false;
                int remaining = 0;
                foreach (string id in rule.StudentIds)
                {
                    if (ids.Contains(id)) touched = true;
                    else remaining++;
                }
                if (!touched) continue;
                impact.ReferencedRules++;
                // 与删除流程同口径：只有“指定学生”的非组合规则被删空才会整条移除。
                if (!rule.IsComposite
                    && rule.StudentSelector == StudentSelectorType.Individual && remaining == 0)
                    impact.RemovedRules++;
            }
            foreach (SeatingSnapshot snapshot in group.Snapshots ?? [])
            {
                if (snapshot?.Assignments == null) continue;
                foreach (StudentSeatPair pair in snapshot.Assignments)
                {
                    if (pair != null && ids.Contains(pair.StudentId)) { impact.AffectedSnapshots++; break; }
                }
            }
            return impact;
        }

        /// <summary>删除确认正文：逐项说明会被牵连的对象，没有任何牵连时也写明白。</summary>
        public static string DeleteImpactNote(ClassGroup group, ICollection<string> ids, bool plural)
        {
            return Describe(AnalyzeDelete(group, ids), plural);
        }

        /// <summary>按已统计好的影响面生成说明文字。</summary>
        public static string Describe(RosterDeleteImpact impact, bool plural)
        {
            if (impact == null) return "";
            string who = plural ? "这些学生" : "该学生";
            List<string> notes = [];
            if (impact.Seated > 0)
            {
                // 单个学生要么入座要么没入座，写“该学生中有 1 人已入座”很别扭。
                notes.Add(plural
                    ? who + "中有 " + impact.Seated + " 人已入座，删除后这些座位会空出"
                    : "该学生已入座，删除后这个座位会空出");
            }
            if (impact.ReferencedRules > 0)
            {
                string ruleNote = impact.ReferencedRules + " 条规则点名引用了" + who + "，引用会一并修剪";
                if (impact.RemovedRules > 0)
                    ruleNote += "，其中 " + impact.RemovedRules + " 条“指定学生”规则会随之删除";
                notes.Add(ruleNote);
                notes.Add("按小组、成绩等条件生效的规则不用改，会自动覆盖剩下的学生");
            }
            if (impact.AffectedSnapshots > 0)
            {
                notes.Add(impact.AffectedSnapshots + " 条历史快照里的座位记录会同步清除，"
                    + (impact.AffectedSnapshots == 1 ? "恢复该快照" : "恢复这些快照") + "不会再出现" + who);
            }
            if (notes.Count == 0)
            {
                return plural
                    ? "这些学生目前都未入座，也没有被规则点名引用或出现在历史快照里。"
                    : "该学生目前未入座，也没有被规则点名引用或出现在历史快照里。";
            }
            return string.Join("；", notes.ToArray()) + "。";
        }

        /// <summary>
        /// 删除学生的确认框正文：先说要删谁，再写影响面，最后给可撤销口径，
        /// 与座位页停用/删除类确认框保持同一句式。
        /// </summary>
        public static string DeleteConfirm(ClassGroup group, IList<Student> victims)
        {
            int count = victims?.Count ?? 0;
            if (count == 0) return "";
            HashSet<string> ids = [];
            foreach (Student student in victims)
                if (student != null && !string.IsNullOrEmpty(student.Id)) ids.Add(student.Id);
            string head = count == 1
                ? "要删除学生“" + (victims[0]?.Name ?? "") + "”。"
                : "要删除选中的 " + count + " 名学生。";
            return head + DeleteImpactNote(group, ids, count > 1)
                + ConfirmDialogText.UndoableTail + "确定删除吗？";
        }

        /// <summary>
        /// 文本框字数上限提示：输入框用 MaxLength 截断，超出部分粘贴进去会直接消失，
        /// 必须把上限写在场标签上（学生编辑框与批量修改框共用同一说法）。
        /// 默认取 <see cref="TextFieldLimit"/>，与输入框的 MaxLength 同源。
        /// </summary>
        public static string FieldLimitNote(int maxLength = TextFieldLimit)
        {
            return maxLength > 0 ? "最多 " + maxLength + " 字" : "";
        }

        /// <summary>
        /// 班级信息对话框里的影响范围说明：让用户知道这里改的只是文档信息，
        /// 不会动座位、规则与快照，也不必为了保险重新排一次座。
        /// </summary>
        public static string ClassInfoScopeNote()
        {
            return "这里只改班级名称、年级与备注：座位安排、规则、历史快照和最近一次排座结果都不会被改动。";
        }

        /// <summary>
        /// 班级信息保存后的状态：名称/年级/备注不会动座位与规则，最近排座结果仍然有效；
        /// 名称被清空时还要交代标签页改用文件名显示。
        /// </summary>
        public static string ClassInfoSavedStatus(bool hasArrangeResult, bool nameCleared)
        {
            string text = hasArrangeResult
                ? "已更新班级信息（座位、规则与最近排座结果都不受影响）"
                : "已更新班级信息（座位与规则不受影响）";
            return nameCleared ? text + "；班级名称已清空，标签页改用文件名显示" : text;
        }

        /// <summary>
        /// 应用教室布局后的影响说明：改行列或讲台方向会让重叠区外的学生变成未入座、
        /// 最近排座结果失效，历史快照仍按当时布局记录（恢复时会按快照重建布局）。
        /// </summary>
        public static string LayoutImpactNote(bool movedOut, bool hadArrangeResult, int snapshotCount)
        {
            List<string> notes = [];
            if (movedOut) notes.Add("重叠区外的学生已变为未入座");
            if (hadArrangeResult) notes.Add("最近一次排座结果已清空，需重新排座");
            if (snapshotCount > 0)
                notes.Add(snapshotCount + " 条历史快照仍按当时的布局记录，恢复时会自动按快照重建布局");
            return notes.Count == 0 ? "" : "；" + string.Join("；", notes.ToArray());
        }
    }

    /// <summary>删除学生在名单牵连到的座位、规则与快照计数。</summary>
    public sealed class RosterDeleteImpact
    {
        /// <summary>这些学生当前占用的座位数。</summary>
        public int Seated;

        /// <summary>点名引用了这些学生的规则条数。</summary>
        public int ReferencedRules;

        /// <summary>删除这些学生后会被整条移除的“指定学生”规则条数。</summary>
        public int RemovedRules;

        /// <summary>包含这些学生座位记录的快照条数。</summary>
        public int AffectedSnapshots;
    }
}
