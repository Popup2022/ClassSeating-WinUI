namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 主流程空状态与引导文案纯函数：供页面、对话框与回归测试共用，避免各页面提示口径漂移。
    /// </summary>
    public static class WorkflowText
    {
        public const string SeatingNoClassTitle = "还没有打开的班级";
        public const string SeatingNoClassHint = "请使用顶部“新建”或“打开”开始一个班级。";
        public const string RulesNoClassHint = "请先新建或打开一个班级，再配置排座规则。";
        public const string SeatingChartHint = "提示：左键点选座位，再点另一个座位即可交换，也可直接拖动到目标座位；右键座位可安排学生、编辑或停用座位；方向键可在座位间移动。";
        public const string SeatingPreviewHint = "正在预览快照：座位图仅供查看，点击“恢复此快照”后才会应用到当前座位。";
        public const string SeatingArrangingHint = "正在自动排座：座位图暂时只读，请稍候完成后再交换或修改座位。";
        public const string SeatingPresentationHint = "演示模式只读：按 Esc 退出演示后再修改座位。";
        public const string SeatStatusArranging = "正在自动排座，请稍候再修改座位";
        public const string SeatStatusPreview = "正在预览快照，请先退出预览再修改座位";
        public const string SeatDropOutsideStatus = "拖拽未落在座位上，座位未改动";
        public const string SeatDropInactiveStatus = "目标座位已停用，不能交换";
        public const string SeatDropEmptyStatus = "两个座位都是空座，无需交换";
        public const string SeatDragFixedStatus = "该座位已固定，请先取消固定位置再拖动交换";
        public const string SeatSwapFixedStatus = "该座位已固定，请先取消固定位置再交换";
        public const string SeatSwapFixedMenuStatus = "该座位已固定，请先在右键菜单中取消固定位置再交换";
        public const string SnapshotHint = "单击预览，双击或按 Enter 恢复；F2 重命名，Delete 删除，Ctrl+Z 撤销。";
        public const string SnapshotItemHelp = "单击预览，双击或按 Enter 恢复；F2 重命名，Delete 删除，右键打开更多操作";
        public const string SnapshotItemHelpArranging = "正在自动排座，请稍候再操作快照";

        public static string SeatingSelectedHint(int row, int column, string who)
        {
            return string.Format("已选中 第 {0} 排第 {1} 列（{2}），再点另一个座位即可交换。",
                row, column, who ?? "");
        }

        /// <summary>
        /// 座位操作提示（用于座位图提示文案与读屏帮助文本）：演示/预览/排座中只读，
        /// 正常编辑时区分启用/停用座位、空座与固定位置学生，避免读屏仍提示不可用的右键操作。
        /// </summary>
        public static string SeatInteractionHint(bool isActive, bool hasStudent, bool isFixed,
            bool isArranging, bool isPreviewing, bool isPresentationMode)
        {
            if (isPresentationMode) return SeatingPresentationHint;
            if (isPreviewing) return "正在预览快照：座位图只读，退出预览后可交换或右键操作。";
            if (isArranging) return "正在自动排座：座位图只读，请稍候再交换或右键修改座位。";
            if (!isActive)
            {
                return hasStudent
                    ? "该座位已停用：右键、Shift+F10 或菜单键可清空该座位或启用该座位。"
                    : "该座位已停用：右键、Shift+F10 或菜单键可启用该座位。";
            }
            if (isFixed)
                return "该学生已固定位置：取消固定前不能交换；右键、Shift+F10 或菜单键可安排学生、编辑信息或停用座位。";
            if (!hasStudent)
                return "左键选中后可与其他座位交换，也可直接拖动；右键、Shift+F10 或菜单键可安排学生或停用座位。";
            return "左键选中后可与其他座位交换，也可直接拖动；右键、Shift+F10 或菜单键可安排学生、编辑信息或停用座位。";
        }

        public static string SnapshotItemHelpText(bool canEdit)
        {
            return canEdit ? SnapshotItemHelp : SnapshotItemHelpArranging;
        }

        public static string SeatingEmptyTitle(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "还没有学生";
            if (activeSeats <= 0) return "教室里没有可用座位";
            return "";
        }

        public static string SeatingEmptyHint(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "先到“学生管理”添加或导入名单，再回来安排座位。";
            if (activeSeats <= 0) return "先到“教室布局”启用至少一个座位，再回来排座。";
            return "";
        }

        public static string SeatingEmptyActionLabel(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "去学生管理";
            if (activeSeats <= 0) return "去教室布局";
            return "";
        }

        public static string SeatingEmptyActionTag(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "students";
            if (activeSeats <= 0) return "classroom";
            return "";
        }

        public static string StudentsEmptyTitle(bool filtering)
        {
            return filtering ? "没有符合条件的学生" : "还没有学生";
        }

        public static string StudentsEmptyHint(bool filtering)
        {
            return filtering
                ? "调整或清除筛选条件后再试。"
                : "点击“添加学生”或“导入名单…”开始录入；也可以从“更多”中粘贴或导入。";
        }

        public static string RulesEmptyHint(bool filtering)
        {
            return filtering
                ? "调整关键词、类型或状态筛选后再试。"
                : "点击“新增规则”开始配置，或先新建规则组；规则架可在列表空白处右键新建。";
        }

        public static string LibraryEmptyTitle(bool hasAnyItems)
        {
            return hasAnyItems ? "没有符合条件的班级文件" : "还没有班级文件";
        }

        public static string LibraryEmptyHint(bool hasAnyItems)
        {
            return hasAnyItems
                ? "调整关键词或来源筛选后再试；也可以点“刷新”重新扫描。"
                : "新建或保存班级后会出现在这里；也可以添加自定义扫描目录，或从顶部“打开”选择文件。";
        }

        /// <summary>
        /// 排座完成对话框在无未满足规则时的说明：没有独立生效规则时不要误报“所有规则均已满足”。
        /// 存在未满足规则时返回空串，由调用方继续输出违规明细。
        /// </summary>
        public static string ArrangeCompletionMessage(int violationCount, int hardTotal, int softTotal)
        {
            if (violationCount > 0) return "";
            if (hardTotal + softTotal <= 0)
                return "当前没有独立生效的规则，本次排座未应用规则约束；可在“排座规则”添加规则后重新排座。";
            return "所有规则均已满足。";
        }
    }
}
