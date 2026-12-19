namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 交互状态判定：把排座中、演示模式、无班级、快照预览与对话框打开时的命令可用性
    /// 收敛为纯函数，供全局快捷键、页面按钮/菜单/列表快捷键共用同一口径。
    /// </summary>
    public static class InteractionPolicy
    {
        /// <summary>当前是否允许修改文档（需要有班级、不在排座中、不在演示模式）。</summary>
        public static bool CanEditDocument(bool hasClass, bool isArranging, bool isPresentationMode)
        {
            return hasClass && !isArranging && !isPresentationMode;
        }

        /// <summary>是否允许保存当前布局为快照：还需不在快照预览中。</summary>
        public static bool CanSaveSnapshot(bool hasClass, bool isArranging, bool isPresentationMode, bool previewing)
        {
            return CanEditDocument(hasClass, isArranging, isPresentationMode) && !previewing;
        }

        /// <summary>是否允许清空快照：至少有一条且当前可修改文档。</summary>
        public static bool CanClearSnapshots(int snapshotCount, bool isArranging, bool isPresentationMode)
        {
            return snapshotCount > 0 && !isArranging && !isPresentationMode;
        }

        /// <summary>
        /// 全局快捷键是否应被拦截：模态对话框打开时所有全局快捷键让位给对话框（由对话框自己处理 Esc/Enter 等）；
        /// 演示模式下除 Esc 退出外，其余全局快捷键一律拦截，避免触发被隐藏的命令栏/标签页/页面命令。
        /// </summary>
        public static bool ShouldSuppressGlobalShortcut(bool isPresentationMode, bool isDialogOpen, bool isEscape)
        {
            if (isDialogOpen) return true;
            return isPresentationMode && !isEscape;
        }

        /// <summary>
        /// 规则列表“按优先级/按名称”只是视图排序，底层顺序与显示顺序不一致；
        /// 此时禁止上移/下移，避免点击后界面看似无变化或跨层级交换。
        /// <paramref name="neighbourVisible"/> 为“要交换的那条同级规则当前是否显示在列表里”：
        /// 搜索/筛选把相邻同级规则隐藏时，交换只会改到底层顺序，界面毫无变化，同样应当禁用。
        /// </summary>
        public static bool CanMoveRuleUp(int index, bool sortedView, bool neighbourVisible = true)
        {
            return !sortedView && index > 0 && neighbourVisible;
        }

        /// <summary>规则列表中下移可用性：仅在“按层级”视图、未处于末尾且要交换的同级规则可见时可下移。</summary>
        public static bool CanMoveRuleDown(int index, int totalCount, bool sortedView, bool neighbourVisible = true)
        {
            return !sortedView && index >= 0 && index < totalCount - 1 && neighbourVisible;
        }

        /// <summary>导入预览的主按钮门槛：没有任何新增或覆盖动作时不允许点击“导入”，避免确认后才提示无事可做。</summary>
        public static bool CanApplyImportPlan(int addedCount, int overwrittenCount)
        {
            return addedCount > 0 || overwrittenCount > 0;
        }

        /// <summary>座位图在预览/演示/排座中不可交换或打开菜单；拖拽起点还要求座位已启用。</summary>
        public static bool CanStartSeatDrag(bool isActive, bool isArranging, bool isPreviewing, bool isPresentationMode)
        {
            return isActive && !isArranging && !isPreviewing && !isPresentationMode;
        }

        /// <summary>座位图是否允许打开右键/菜单键菜单（停用座位也可启用或清空残留学生）。</summary>
        public static bool CanOpenSeatMenu(bool isArranging, bool isPreviewing, bool isPresentationMode)
        {
            return !isArranging && !isPreviewing && !isPresentationMode;
        }

        /// <summary>
        /// 座位图空白处（讲台、行列标号与网格外留白）左键按下是否取消当前选中：
        /// 仅在已有选中且不在只读状态（按住快照预览、演示模式、排座中）时取消，
        /// 与按 Esc、再次点击已选中座位的口径保持一致；只读状态下选中状态不归座位图改动。
        /// </summary>
        public static bool SeatChartBlankClickClearsSelection(bool hasSelection, bool isPreviewing,
            bool isPresentationMode, bool isArranging)
        {
            return hasSelection && !isPreviewing && !isPresentationMode && !isArranging;
        }

        /// <summary>撤销/重做按钮可用性：有对应历史且不在排座/其他忙碌操作中。</summary>
        public static bool CanUndoRedo(bool hasHistory, bool isBusy, bool isArranging)
        {
            return hasHistory && !isBusy && !isArranging;
        }

        /// <summary>上下文菜单键：菜单键（Application）或 Shift+F10；F10 单独按下不打开菜单。</summary>
        public static bool IsContextMenuKey(bool isApplicationKey, bool isF10Key, bool shiftDown)
        {
            return isApplicationKey || (isF10Key && shiftDown);
        }
    }
}
