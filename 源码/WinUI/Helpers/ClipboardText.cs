using System;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>剪贴板纯文本格式辅助：避免姓名/备注/属性中的制表符、换行或逗号破坏表格与 CSV。</summary>
    public static class ClipboardText
    {
        /// <summary>把任意字段压成单行，供 TSV 单元格或逐行文本使用。</summary>
        public static string SingleLine(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            StringBuilder sb = new(text.Length);
            foreach (char ch in text)
            {
                if (ch == '\t' || ch == '\r' || ch == '\n') sb.Append(' ');
                else sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>TSV 单元格文本：不允许内嵌制表符和换行。</summary>
        public static string TsvField(string text)
        {
            return SingleLine(text);
        }

        /// <summary>
        /// 统一 CSV 字段转义（RFC 4180 引号规则 + 表格公式防护）：
        /// 含逗号、引号或换行时加双引号并转义引号；以 = + - @ 制表符或单引号开头时先补单引号，
        /// 防止表格软件把内容当公式执行，也避免导入端把原值里的单引号当防护前缀吃掉。
        /// </summary>
        public static string CsvField(string text)
        {
            string value = text ?? "";
            if (value.Length > 0)
            {
                char first = value[0];
                if (first == '=' || first == '+' || first == '-' || first == '@' || first == '\t' || first == '\'')
                    value = "'" + value;
            }
            if (value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }
    }
}
