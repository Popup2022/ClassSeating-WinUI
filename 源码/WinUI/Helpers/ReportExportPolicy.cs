using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>排座报告导出的默认文件名、对话框标题、目录与优先级文案策略（纯函数）。</summary>
    public static class ReportExportPolicy
    {
        public const string DefaultFileName = "排座报告.html";
        public const string DialogTitle = "保存排座报告";

        /// <summary>报告导出目录与其它导出保持一致：优先班级文件目录，其次文档目录，最后数据目录。</summary>
        public static string ResolveDirectory(string currentFilePath, string fallbackDirectory)
        {
            return DefaultUserDialogDirectory.ResolveForCurrentUser(currentFilePath, fallbackDirectory);
        }

        /// <summary>报告中的优先级文案与统计页共用同一中文口径。</summary>
        public static string PriorityLabel(RulePriority priority)
        {
            return StatsDisplayFormatter.RulePriorityName(priority);
        }
    }
}
