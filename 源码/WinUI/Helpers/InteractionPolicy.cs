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
    }
}
