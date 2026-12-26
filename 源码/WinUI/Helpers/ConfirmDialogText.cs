using System;
using System.Globalization;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 确认框与操作反馈的文案口径：危险操作要说清“影响什么、能不能撤销”，无变化的提交要说明
    /// “没有改动”，取消/关闭必须等于“什么都不做”。集中在一个类里，页面与回归用例共用同一套判断，
    /// 避免同类操作在不同页面一处写“可撤销”、另一处什么都不说。
    /// 本类只生成字符串与计数判断，不改变任何撤销实现、评分口径或文件语义。
    /// </summary>
    public static class ConfirmDialogText
    {
        /// <summary>可撤销的破坏性操作统一后缀（与“撤销/重做”实际覆盖范围一致，不夸大）。</summary>
        public const string UndoableTail = "此操作可以用 Ctrl+Z 撤销。";

        /// <summary>
        /// 单个座位停用确认：点名被移出的学生，并说明可撤销。
        /// 该座位若被“固定位置”规则指向，停用不会改写规则，必须由 fixedNote 说明后果，
        /// 否则用户要到排座诊断里看到“固定座位已停用”才知道出了问题。
        /// </summary>
        public static string SeatDisableSingle(string studentName, string fixedNote = null)
        {
            string name = (studentName ?? "").Trim();
            string who = name.Length == 0 ? "该座位上有学生" : "该座位上有学生“" + name + "”";
            return who + "，停用后会被移出座位。" + Note(fixedNote)
                + UndoableTail + "确定停用吗？";
        }

        /// <summary>按排/列批量停用确认：给出会被移出的学生数量，并按需补充固定位置规则的后果。</summary>
        public static string SeatDisableRange(string label, int occupied, string fixedNote = null)
        {
            string head = (label ?? "").Trim();
            if (head.Length == 0) head = "所选座位";
            return head + "有 " + occupied + " 个座位上有学生，停用后学生会被移出座位。" + Note(fixedNote)
                + UndoableTail + "继续吗？";
        }

        /// <summary>可选补充说明：为空时不产生任何标点，保证老文案一字不变。</summary>
        private static string Note(string note)
        {
            string text = (note ?? "").Trim();
            return text.Length == 0 ? "" : text + " ";
        }

        /// <summary>全部停用确认：同时清空座位这一后果必须写出来。</summary>
        public static string SeatDisableAll()
        {
            return "停用全部座位会同时清空所有学生座位。" + UndoableTail + "确定继续吗？";
        }

        /// <summary>应用布局确认：说明会掉多少人，并说明可撤销。</summary>
        public static string LayoutApplyConfirm(int lost)
        {
            return "有 " + lost + " 名学生位于新布局范围之外，应用后他们会变为未入座。"
                + UndoableTail + "继续吗？";
        }

        /// <summary>
        /// 快照预览中触发打印：打印与可打印网页渲染的是当前布局，不是屏幕上的预览快照，
        /// 必须先说清输出对象与屏幕不一致；取消即什么都不做（不打开系统打印对话框）。
        /// </summary>
        public static string PrintWhilePreviewing(string snapshotName)
        {
            string name = (snapshotName ?? "").Trim();
            string head = name.Length == 0 ? "座位页正在预览快照" : "座位页正在预览快照“" + name + "”";
            return head + "。系统打印与“导出可打印网页”输出的是当前布局，不是预览中的快照，"
                + "打印结果会和屏幕上看到的座位不一致；需要打印该快照请先在座位页退出预览。继续打印当前布局吗？";
        }

        /// <summary>删除规则架确认：先说“不删规则”，再说清归属会怎么变、可撤销。</summary>
        public static string FolderDeleteConfirm(string folderName, int ruleCount, int childCount)
        {
            string message = "删除规则架“" + (folderName ?? "") + "”不会删除其中的规则。";
            if (ruleCount > 0)
                message += "\n其中的 " + ruleCount + " 条规则将移回上级规则架。";
            if (childCount > 0)
                message += "\n其中的 " + childCount + " 个子规则架也会移回上级。";
            return message + "\n" + UndoableTail;
        }

        /// <summary>
        /// 恢复默认设置确认：只有本班覆盖的班级设置会进撤销栈，全局设置直接写入配置文件，
        /// 文案必须区分两者，不能笼统说“可撤销”。
        /// </summary>
        public static string RestoreDefaultsConfirm(bool classSettingsWillChange)
        {
            string undoNote = classSettingsWillChange
                ? "本班改过的设置会先记入撤销历史，可用 Ctrl+Z 撤销；全局设置项直接写入配置文件，不能撤销。"
                : "设置项会直接写入配置文件，不能用 Ctrl+Z 撤销。";
            return "确定把所有设置恢复为默认值吗？修改会立即生效（自动保存目录不变）。\n"
                + undoNote;
        }

        /// <summary>关闭有未保存修改的未命名标签：三个按钮各自的后果都要写清。</summary>
        public static string CloseUnsavedTabConfirm(string displayName)
        {
            return "“" + (displayName ?? "") + "”还有未保存到文件的修改。关闭标签页前要保存吗？"
                + "\n选择“不保存”会丢弃这些修改，关闭该标签后无法用 Ctrl+Z 找回，也不会为它另存自动备份副本。";
        }

        /// <summary>
        /// 放弃规则编辑器草稿：草稿没有写入模型，也就没有进撤销栈，
        /// 必须说明“放弃后找不回”，否则用户会以为能像删除那样撤销回来。
        /// </summary>
        public static string RuleDraftDiscardConfirm()
        {
            return "当前规则还有未点击“应用”的修改。放弃后这些修改不会进入撤销记录，"
                + "无法用 Ctrl+Z 找回。确定放弃吗？";
        }

        /// <summary>
        /// 切换数据目录时旧数据是否复制：按钮改为“复制到新目录 / 只切换不复制 / 取消”，
        /// 取消必须真的是不切换，不能再把“取消”当成一种前进路径。
        /// </summary>
        public static string DataDirectoryMigrationConfirm(string oldDir)
        {
            return "旧目录中已有自动保存/备份文件：\n" + (oldDir ?? "")
                + "\n\n复制到新目录后两边都有一份；选择“只切换不复制”则旧文件保留在原处，"
                + "新目录从空开始。“取消”不切换目录，一切保持现状。";
        }

        /// <summary>迁移失败/冲突时的说明：保持原目录这一结果要写出来。</summary>
        public static string DataDirectoryBlockedNote(string reason)
        {
            string text = (reason ?? "").Trim();
            return text.Length == 0
                ? "未切换自动保存目录，已保持原目录。"
                : "未切换自动保存目录，已保持原目录：" + text;
        }

        /// <summary>提交内容与当前值相同：给出明确反馈，而不是点了确定却毫无反应。</summary>
        public static string UnchangedStatus(string subject)
        {
            string name = string.IsNullOrWhiteSpace(subject) ? "内容" : subject.Trim();
            return name + "没有变化，未做修改。";
        }

        /// <summary>本次保存被上限挤掉的快照条数（插入一条后按上限截断，旧口径完全无提示）。</summary>
        public static int CountEvicted(int countBefore, int countAfter)
        {
            if (countBefore < 0) countBefore = 0;
            if (countAfter < 0) countAfter = 0;
            int removed = countBefore + 1 - countAfter;
            return removed > 0 ? removed : 0;
        }

        /// <summary>保存快照后的状态：顺带说明被上限挤掉的旧快照，避免用户以为快照没丢。</summary>
        public static string SnapshotSavedStatus(string name, int evicted)
        {
            string text = "已保存快照：" + (name ?? "") + "（可重命名，可撤销）";
            if (evicted <= 0) return text;
            return text + "；快照数量已达上限，最早的 " + evicted + " 条已移除（可撤销）";
        }

        /// <summary>班级名称内联修改的状态反馈：清空时说明标签页改按文件名显示。</summary>
        public static string ClassNameStatus(string name)
        {
            string trimmed = (name ?? "").Trim();
            if (trimmed.Length == 0) return "班级名称已清空，标签页将改用文件名显示";
            return "班级名称已修改为：" + name;
        }

        /// <summary>把两条同类提示合成一条，避免后一条状态把前一条顶掉。</summary>
        public static string Combine(string first, string second)
        {
            string a = (first ?? "").Trim();
            string b = (second ?? "").Trim();
            if (a.Length == 0) return b;
            if (b.Length == 0) return a;
            return a + "；" + b;
        }

        /// <summary>数值转提示文本（与表单提示同口径，整数不带小数点）。</summary>
        public static string Number(int value)
        {
            return value.ToString(CultureInfo.InvariantCulture);
        }
    }
}
