using System;
using System.Globalization;
using System.IO;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 导出、另存与自动备份文件名的唯一口径（纯函数）：班级名清洗与固定 ASCII 时间戳。
    /// 时间戳一律走 InvariantCulture，避免非公历或带本地数字的区域设置把文件名写成
    /// 佛历年份、波斯数字，也保证导出文本里的时间列与文件名用的是同一份格式定义。
    /// </summary>
    public static class ExportFileNames
    {
        /// <summary>班级名为空或只含空白时的文件名前缀。</summary>
        public const string EmptyClassName = "班级";

        private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

        /// <summary>
        /// 清洗文件名主体：去首尾空白、非法字符替换为下划线；空白名回退为“班级”。
        /// 座位图 PNG/CSV、学生名单 CSV、可打印网页、另存 .seat 与自动备份共用，避免各页各写一份。
        /// </summary>
        public static string Sanitize(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return EmptyClassName;
            string trimmed = name.Trim();
            StringBuilder sb = new(trimmed.Length);
            foreach (char c in trimmed)
                sb.Append(Array.IndexOf(InvalidFileNameChars, c) >= 0 ? '_' : c);
            return sb.Length == 0 ? EmptyClassName : sb.ToString();
        }

        /// <summary>文件名用的分钟级时间戳：20261219-0930。</summary>
        public static string StampMinute(DateTime time)
        {
            return time.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture);
        }

        /// <summary>备份与损坏副本文件名用的秒级时间戳：20261219-093005。</summary>
        public static string StampSecond(DateTime time)
        {
            return time.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        }

        /// <summary>导出文本与配置注释用的完整时间：2026-12-19 09:30:05。</summary>
        public static string FullTimestamp(DateTime time)
        {
            return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        /// <summary>快照预览导出的文件名中段：“-快照名”，非空预览才追加。</summary>
        public static string SnapshotPart(string snapshotName)
        {
            return string.IsNullOrWhiteSpace(snapshotName) ? "" : "-" + Sanitize(snapshotName);
        }
    }
}
