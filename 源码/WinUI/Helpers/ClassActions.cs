namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 页内可命名动作的枚举（第 61 轮）。
    /// 拦截语主语、撤销栈里的操作名（状态栏「已撤销：X」与工具栏悬停「撤销：X」都读它）、
    /// 代码里生成的右键菜单项与对话框标题，一律取本枚举，再由 <see cref="ClassActions.Name"/> 翻成中文。
    /// 这样新增入口只能从既有成员里挑一个，不能再就地手写一条句子。
    /// </summary>
    public enum ClassAction
    {
        // ── 座位图与教室布局 ──
        SwapSeat,
        /// <summary>单击座位：本轮还分不清是选中还是要交换，故保留两个方向的说法。</summary>
        TapOrSwapSeat,
        DragSwapSeat,
        OpenSeatMenu,
        AssignStudent,
        ClearSeat,
        ClearAllSeats,
        EnableSeat,
        DisableSeat,
        EnableAllSeats,
        DisableAllSeats,
        /// <summary>开关未落下、方向未知时的 toggle 说法（教室布局页点座位）。</summary>
        ToggleSeat,
        /// <summary>按坐标批量启停一片座位，与单座开关分开命名。</summary>
        AdjustSeatActivity,
        ApplyLayout,
        AdjustDeskmate,
        ResetDeskmateDefault,
        FixSeatPosition,
        UnfixSeatPosition,

        // ── 学生名单 ──
        AddStudent,
        EditStudent,
        DeleteStudent,
        ImportStudents,
        BulkEditStudents,
        SetClassLeader,
        UnsetClassLeader,
        MoveStudentToGroup,
        /// <summary>名单页写操作的统称（置灰与拦截主语，具体动作另有成员）。</summary>
        EditRoster,

        // ── 规则与规则架 ──
        EditRule,
        NewRule,
        SaveRule,
        DeleteRule,
        EnableRule,
        DisableRule,
        BatchEnableRules,
        BatchDisableRules,
        BatchDeleteRules,
        BatchMoveRules,
        DuplicateRule,
        PasteRule,
        MoveRuleUp,
        MoveRuleDown,
        MakeRuleStandalone,
        MoveRuleToFolder,
        NewFolder,
        RenameFolder,
        DeleteFolder,
        MoveFolder,
        ApplyRulePreset,
        PickSeatRange,
        OpenOwningFolder,

        // ── 快照 ──
        SaveSnapshot,
        RestoreSnapshot,
        DuplicateSnapshot,
        RenameSnapshot,
        DeleteSnapshot,
        ClearSnapshots,
        /// <summary>快照列表读屏说明用的统称（要在一句里覆盖全部按钮，不能点名某一个）。</summary>
        OperateSnapshot,
        /// <summary>按钮悬停用的短统称：<see cref="ShortcutConsistency.ButtonTooltip"/> 只允许再包一层括号，
        /// 悬停要比分句更短，所以与状态栏的逐条点名分开命名。</summary>
        EditSnapshotShort,

        // ── 班级文件、班级信息与标签页 ──
        RenameClass,
        EditClassInfo,
        EditClassSettings,
        SwitchClass,
        OpenFile,
        OpenOtherClass,
        /// <summary>打开班级文件这一入口在守卫标题与草稿确认通道里的既有说法；
        /// 拦截语用的是 <see cref="OpenFile"/>（「打开文件」），本轮保持两种说法原样、只把它们收进同一张表。</summary>
        OpenClass,
        /// <summary>退出应用前的草稿保护通道主语，只在「班级已切换/草稿未应用」一类提示里出现。</summary>
        ExitApp,
        NewClass,
        NewTab,
        SwitchTab,
        CloseTab,
        DuplicateTab,
        RenameTab,

        // ── 排座与历史 ──
        Arrange,
        Undo,
        Redo,
    }

    /// <summary>
    /// 复制动作的对象名（第 61 轮）：成功句「已复制&lt;对象&gt;：&lt;内容&gt;」与失败句
    /// 「复制&lt;对象&gt;失败：&lt;原因&gt;」共用同一个成员，避免成功时点名、失败时只剩一句泛泛的「复制失败」。
    /// </summary>
    public enum CopyObject
    {
        Path,
        RosterNames,
        RosterDetails,
        TransferRoster,
        SnapshotInfo,
        StatItem,
        StatPageResult,
        ResultHistory,
        MetricRows,
        SeatingReport,
        RuleGroupCopy,
        RuleCopy,
        CrossClassRules,
    }

    /// <summary>
    /// 动作名与复制对象名的唯一出处（第 61 轮）。
    /// 取值规则：本轮之前哪个通道在用哪句话，成员就取那句话，因此绝大多数用户可见文案逐字未变；
    /// 确需合并的重复说法已在第 61 轮更新日志条目里逐条写明旧句与新句。
    /// 同一概念的「不同 register」（悬停短句式 / 状态栏长句式 / 读屏统称）是刻意保留的两个成员，
    /// 各自在 XML 注释里写明用途，不再是散在各页的字面量。
    /// XAML 里直接写死的标签（如 <c>AutomationProperties.Name="上移规则"</c>）无法引用 C# 成员，
    /// 对应关系记在 <see cref="Name"/> 的注释里，收口方式见遗留决策清单。
    /// </summary>
    public static class ClassActions
    {
        /// <summary>复制失败的原因文字（第 61 轮前写死在 <see cref="WorkflowText.CopyFailedStatus"/> 里）。</summary>
        public const string CopyFailureReason = "无法访问剪贴板";

        /// <summary>整排/整列启停的动作名由「启用/停用 + 第 N 排/列 + 座位」运行时合成，三段各取其一。</summary>
        public const string EnableWord = "启用";
        public const string DisableWord = "停用";
        public const string SeatWord = "座位";

        /// <summary>无法从枚举取得动作名时的兜底主语（与 <see cref="ClassDocumentFeedback"/> 同一条）。</summary>
        public const string GenericFallback = "操作";

        /// <summary>
        /// XAML 侧同概念的既有标签本轮未动（收口方式见遗留决策清单）：座位页「清空座位」按钮、
        /// 教室布局页「应用布局」按钮与「编辑同桌关系」开关、快照区「保存当前布局／恢复此快照／
        /// 复制此快照（副本）／重命名…／删除此快照／清空全部」按钮、规则页「粘贴规则／保存规则」按钮
        /// 与「上移规则／下移规则」图标按钮的 AutomationProperties.Name。
        /// </summary>
        public static string Name(ClassAction action)
        {
            return action switch
            {
                ClassAction.SwapSeat => "交换座位",
                ClassAction.TapOrSwapSeat => "点选或交换座位",
                ClassAction.DragSwapSeat => "拖动座位交换",
                ClassAction.OpenSeatMenu => "打开座位菜单",
                ClassAction.AssignStudent => "安排学生",
                ClassAction.ClearSeat => "清空座位",
                ClassAction.ClearAllSeats => "清空所有座位",
                ClassAction.EnableSeat => "启用座位",
                ClassAction.DisableSeat => "停用座位",
                ClassAction.EnableAllSeats => "启用全部座位",
                ClassAction.DisableAllSeats => "停用全部座位",
                ClassAction.ToggleSeat => "启用或停用座位",
                ClassAction.AdjustSeatActivity => "调整座位启停",
                ClassAction.ApplyLayout => "应用教室布局",
                ClassAction.AdjustDeskmate => "调整同桌关系",
                ClassAction.ResetDeskmateDefault => "恢复默认同桌",
                ClassAction.FixSeatPosition => "固定位置",
                ClassAction.UnfixSeatPosition => "取消固定位置",

                ClassAction.AddStudent => "添加学生",
                ClassAction.EditStudent => "编辑学生",
                ClassAction.DeleteStudent => "删除学生",
                ClassAction.ImportStudents => "导入学生",
                ClassAction.BulkEditStudents => "批量修改学生",
                ClassAction.SetClassLeader => "设为班干部",
                ClassAction.UnsetClassLeader => "取消班干部",
                ClassAction.MoveStudentToGroup => "移动到小组",
                ClassAction.EditRoster => "修改学生",

                ClassAction.EditRule => "修改规则",
                ClassAction.NewRule => "新建规则",
                ClassAction.SaveRule => "保存规则",
                ClassAction.DeleteRule => "删除规则",
                ClassAction.EnableRule => "启用规则",
                ClassAction.DisableRule => "停用规则",
                ClassAction.BatchEnableRules => "批量启用规则",
                ClassAction.BatchDisableRules => "批量停用规则",
                ClassAction.BatchDeleteRules => "批量删除规则",
                ClassAction.BatchMoveRules => "批量移动规则",
                ClassAction.DuplicateRule => "复制规则",
                ClassAction.PasteRule => "粘贴规则",
                ClassAction.MoveRuleUp => "上移规则",
                ClassAction.MoveRuleDown => "下移规则",
                ClassAction.MakeRuleStandalone => "设为独立规则",
                ClassAction.MoveRuleToFolder => "移动规则到规则架",
                ClassAction.NewFolder => "新建规则架",
                ClassAction.RenameFolder => "重命名规则架",
                ClassAction.DeleteFolder => "删除规则架",
                ClassAction.MoveFolder => "移动规则架",
                ClassAction.ApplyRulePreset => "应用规则预设",
                ClassAction.PickSeatRange => "选择座位范围",
                ClassAction.OpenOwningFolder => "打开所属规则组",

                ClassAction.SaveSnapshot => "保存快照",
                ClassAction.RestoreSnapshot => "恢复快照",
                ClassAction.DuplicateSnapshot => "复制快照",
                ClassAction.RenameSnapshot => "重命名快照",
                ClassAction.DeleteSnapshot => "删除快照",
                ClassAction.ClearSnapshots => "清空快照",
                ClassAction.OperateSnapshot => "操作快照",
                ClassAction.EditSnapshotShort => "改快照",

                ClassAction.RenameClass => "修改班级名称",
                ClassAction.EditClassInfo => "修改班级信息",
                ClassAction.EditClassSettings => "修改班级设置",
                ClassAction.SwitchClass => "切换班级",
                ClassAction.OpenFile => "打开文件",
                ClassAction.OpenOtherClass => "打开其他班级",
                ClassAction.OpenClass => "打开班级",
                ClassAction.ExitApp => "退出",
                ClassAction.NewClass => "新建班级",
                ClassAction.NewTab => "新建标签页",
                ClassAction.SwitchTab => "切换标签页",
                ClassAction.CloseTab => "关闭标签页",
                ClassAction.DuplicateTab => "复制标签页",
                ClassAction.RenameTab => "重命名标签页",

                ClassAction.Arrange => "自动排座",
                ClassAction.Undo => "撤销",
                ClassAction.Redo => "重做",
                _ => GenericFallback,
            };
        }

        /// <summary>把复制对象枚举翻成「已复制X：…」与「复制X失败：…」里那个 X。</summary>
        public static string Object(CopyObject obj)
        {
            return obj switch
            {
                CopyObject.Path => "路径",
                CopyObject.RosterNames => "学生姓名",
                CopyObject.RosterDetails => "学生详细信息",
                CopyObject.TransferRoster => "转班用学生名单",
                CopyObject.SnapshotInfo => "快照信息",
                CopyObject.StatItem => "统计项",
                CopyObject.StatPageResult => "整页统计结果",
                CopyObject.ResultHistory => "排座结果历史",
                CopyObject.MetricRows => "跨快照指标数据",
                CopyObject.SeatingReport => "排座报告",
                CopyObject.RuleGroupCopy => "规则组副本",
                CopyObject.RuleCopy => "规则副本",
                CopyObject.CrossClassRules => "跨班粘贴用规则",
                _ => "内容",
            };
        }
    }
}
