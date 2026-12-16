using System;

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

        /// <summary>
        /// 旧搜索词的扫描结果返回时搜索词已被程序化/手动修改：若本次扫描仍有效（未取消且未被新刷新取代），
        /// 必须为当前搜索词再调度一次刷新，避免丢弃结果后提示永久停在“正在刷新…”。
        /// </summary>
        public static bool ShouldRescheduleStaleSearch(bool refreshActive, string scanSearch,
            string currentSearch)
        {
            if (!refreshActive) return false;
            return !string.Equals(scanSearch ?? "", currentSearch ?? "", StringComparison.Ordinal);
        }
    }
}
