using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 快捷键、菜单项与按钮状态的同一口径（纯函数，不触碰任何控件）：
    /// 按钮置灰时对应快捷键必须同样不生效，且两者要说同一句话——否则出现“按钮灰着、Ctrl+Z 却真的撤销了”，
    /// 或“按了没反应却查不到原因”。本页把工具栏悬停、状态栏提示与只读说明集中维护，
    /// 避免同类判断在 MainWindow 与各页面各写一套。
    /// 本类只生成判定与字符串，不改变撤销实现、评分口径或文件语义。
    /// </summary>
    public static class ShortcutConsistency
    {
        /// <summary>撤销的快捷键文本（与帮助/教程一致）。</summary>
        public const string UndoShortcut = "Ctrl+Z";

        /// <summary>重做的快捷键文本。</summary>
        public const string RedoShortcut = "Ctrl+Y";

        /// <summary>还没有快照时的说明（“清空全部”与“恢复/重命名/删除”共用）。</summary>
        public const string NoSnapshotYetNote = "还没有快照可清空";

        /// <summary>需要先选中一条快照时的说明。</summary>
        public const string SnapshotSelectionNote = "先在快照列表里选中一条快照";

        /// <summary>正在预览快照时不能把当前布局存为快照的说明。</summary>
        public const string SnapshotPreviewNote = "正在预览快照，退出预览后才能把当前布局保存为快照";

        /// <summary>
        /// 撤销/重做是否真的可以执行：有对应历史，且不在排座中、不在其他忙碌操作、不在演示模式。
        /// 前三项沿用 <see cref="InteractionPolicy.CanUndoRedo"/>，这里只补上“演示模式只读”，
        /// 工具栏按钮的 IsEnabled 与 Ctrl+Z/Ctrl+Y 共用此判断，避免按钮灰着而快捷键照样改文档。
        /// </summary>
        public static bool CanRunHistory(bool hasHistory, bool isArranging, bool isBusy,
            bool isPresentationMode)
        {
            return InteractionPolicy.CanUndoRedo(hasHistory, isBusy, isArranging) && !isPresentationMode;
        }

        /// <summary>撤销/重做快捷键对应的快捷键文本。</summary>
        public static string HistoryShortcut(bool redo)
        {
            return redo ? RedoShortcut : UndoShortcut;
        }

        /// <summary>
        /// 撤销/重做被挡下的原因（可以执行时返回空串）：说清“为什么现在不行”与“下一步做什么”，
        /// 与按钮悬停同源，不再出现“点了没反应”或“按钮灰着但快捷键却生效”。
        /// 只读状态的判定顺序与 <see cref="CanRunHistory"/> 保持一致。
        /// </summary>
        public static string HistoryBlockedNote(bool redo, bool hasClass, bool isArranging, bool isBusy,
            bool isPresentationMode, bool hasHistory)
        {
            string act = ClassActions.Name(redo ? ClassAction.Redo : ClassAction.Undo);
            if (!hasClass) return "未打开班级，没有可" + act + "的内容";
            if (isArranging) return "正在自动排座，请稍候再" + act + "（可按 Esc 取消排座）";
            if (isBusy) return "当前操作尚未完成，请稍候再" + act;
            if (isPresentationMode) return "演示模式下不能" + act + "，请按 Esc 退出演示";
            if (!hasHistory) return "没有可" + act + "的操作";
            return "";
        }

        /// <summary>
        /// 撤销/重做按钮的悬停文案：可用时点名下一步操作，置灰时给出与快捷键相同的原因，
        /// 两种情况都带上快捷键，便于用户在灰按钮上找到“为什么不能点”。
        /// </summary>
        public static string HistoryTooltip(bool redo, bool hasClass, bool isArranging, bool isBusy,
            bool isPresentationMode, bool hasHistory, string nextName)
        {
            string act = ClassActions.Name(redo ? ClassAction.Redo : ClassAction.Undo);
            string blocked = HistoryBlockedNote(redo, hasClass, isArranging, isBusy, isPresentationMode,
                hasHistory);
            if (blocked.Length > 0) return blocked + " (" + HistoryShortcut(redo) + ")";
            string name = (nextName ?? "").Trim();
            string head = name.Length > 0 ? act + "：" + name : act;
            return head + " (" + HistoryShortcut(redo) + ")";
        }

        /// <summary>
        /// 全局快捷键是否应当吞下这次按键：动作真的会执行才吞。
        /// 帮助与教程把 F2 / Delete 写在“学生列表 / 快照列表”上，在不生效的页面把键吞掉却什么都不做，
        /// 既挡住页面自己的处理也让人以为程序失灵。
        /// </summary>
        public static bool ShouldClaimShortcut(bool actionWillRun)
        {
            return actionWillRun;
        }

        /// <summary>
        /// 只读状态下按钮的公共原因（无班级 / 排座中 / 演示模式 / 正在预览快照），
        /// 可执行时返回空串。措辞与页面状态栏守卫（如快照编辑守卫）保持一致。
        /// </summary>
        public static string ReadOnlyNote(bool hasClass, bool isArranging, bool isPresentationMode,
            bool blockedByPreview, string subject)
        {
            // 第 60 轮：判定与措辞移到 ClassDocumentFeedback.ReadOnlyReason 这一处根上，
            // 页面状态栏拦截语只是它的 forStatus 分支，悬停与置灰仍取这里的短句式。
            return ClassDocumentFeedback.ReadOnlyReason(hasClass, isArranging, isPresentationMode,
                blockedByPreview, subject, false);
        }

        /// <summary>
        /// 只读原因的动作名枚举版（第 61 轮）：置灰与悬停的主语同样只能取自 ClassActions 动作表，
        /// 字符串版只留给运行时合成的动作名。
        /// </summary>
        public static string ReadOnlyNote(bool hasClass, bool isArranging, bool isPresentationMode,
            bool blockedByPreview, ClassAction action)
        {
            return ClassDocumentFeedback.ReadOnlyReason(hasClass, isArranging, isPresentationMode,
                blockedByPreview, action, false);
        }

        /// <summary>
        /// 按钮/菜单项悬停文案：原说明在前，置灰原因追加在后。
        /// 只在真的不可用时追加，可用时保持原文案不动。
        /// </summary>
        public static string ButtonTooltip(string baseTip, params string[] notes)
        {
            string head = (baseTip ?? "").Trim();
            for (int i = 0; notes != null && i < notes.Length; i++)
            {
                string note = (notes[i] ?? "").Trim();
                if (note.Length == 0) continue;
                head = head.Length == 0 ? note : head + "（" + note + "）";
            }
            return head;
        }

        /// <summary>当前页没有搜索框时 Ctrl+F 的说明：指出哪些页面有搜索框，而不是无声失败。</summary>
        public static string SearchUnavailableNote(string pageTitle)
        {
            string name = (pageTitle ?? "").Trim();
            string head = name.Length == 0 ? "当前页面" : "「" + name + "」页面";
            return head + "没有搜索框；Ctrl+F 在学生、规则、座位图快照、设置与班级库有效";
        }

        /// <summary>只有一个标签页时 Ctrl+Tab / Ctrl+Shift+Tab 的说明。</summary>
        public static string TabCycleBlockedNote(int tabCount)
        {
            return tabCount <= 1
                ? "只有一个班级标签页，可按 Ctrl+T 新建标签页再切换"
                : "已在这个标签页上，无需切换";
        }

        /// <summary>标签页操作被其他切换/关闭占住时的说明（与关闭/打开标签页同一措辞口径）。</summary>
        /// <summary>标签页忙碌说明的动作名枚举版（第 61 轮）。</summary>
        public static string TabBusyNote(ClassAction action)
        {
            return TabBusyNote(ClassActions.Name(action));
        }

        public static string TabBusyNote(string action)
        {
            string act = (action ?? "").Trim();
            if (act.Length == 0) act = ClassActions.Name(ClassAction.SwitchTab);
            return "另一个标签页操作正在进行，请稍候再" + act;
        }

        /// <summary>班级库未选中文件时按菜单键 / Shift+F10 的说明。</summary>
        public static string LibraryMenuKeyNote()
        {
            return "先选中一个班级文件，再按菜单键或 Shift+F10 打开更多操作";
        }

        /// <summary>
        /// 学生页 F2 / Delete 是否真会执行动作：只在学生页且页面已建好时接管。
        /// 帮助与教程把这两个键写在“学生列表”上，其他页面接管后什么都不做会让页面自己的处理收不到键；
        /// 无班级 / 排座中 / 演示模式仍由页面守卫给出原因，因此这里不提前拦掉。
        /// </summary>
        public static bool StudentsPageKeyApplies(string currentPageTag, bool pageAvailable)
        {
            return pageAvailable && string.Equals(currentPageTag, "students", StringComparison.Ordinal);
        }
    }
}
