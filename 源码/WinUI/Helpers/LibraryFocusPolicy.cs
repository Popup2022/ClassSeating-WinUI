namespace ClassSeating.WinUI.Helpers
{
    /// <summary>班级库定位请求在一次筛选/扫描后的下一步动作。</summary>
    public enum LibraryFocusAction
    {
        None = 0,
        ClearAndSelect = 1,
        WaitForScan = 2,
        Refresh = 3,
        HintAndClear = 4
    }

    /// <summary>
    /// 班级库“定位文件”状态机：未命中时保留待定位路径与搜索词；
    /// 扫描尚未按当前搜索词进行时触发刷新，扫描完成后仍找不到才提示并结束定位。
    /// </summary>
    public static class LibraryFocusPolicy
    {
        public static LibraryFocusAction Resolve(bool hasPendingFocus, bool found, bool scanCompleted,
            bool refreshRunning, bool refreshUsesCurrentSearch)
        {
            if (!hasPendingFocus) return LibraryFocusAction.None;
            if (found) return LibraryFocusAction.ClearAndSelect;
            if (scanCompleted) return LibraryFocusAction.HintAndClear;
            if (refreshRunning && refreshUsesCurrentSearch) return LibraryFocusAction.WaitForScan;
            return LibraryFocusAction.Refresh;
        }
    }
}
