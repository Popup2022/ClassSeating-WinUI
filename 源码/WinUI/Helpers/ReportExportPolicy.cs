using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>排座报告导出的默认文件名、对话框标题、目录与优先级文案策略（纯函数）。</summary>
    public static class ReportExportPolicy
    {
        /// <summary>报告文件名的固定后缀；完整默认名见 BuildFileName。</summary>
        public const string DefaultFileName = "排座报告.html";
        public const string DialogTitle = "保存排座报告";

        /// <summary>
        /// 导出报告的默认文件名：座位图 PNG/CSV、学生名单、可打印网页都带班级名前缀，
        /// 报告同样按班级命名，多班级导出时不会全部落到同一个“排座报告.html”互相覆盖。
        /// </summary>
        public static string BuildFileName(string className)
        {
            return ExportFileNames.Sanitize(className) + DefaultFileName;
        }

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
