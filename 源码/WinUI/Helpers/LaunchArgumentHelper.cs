using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 启动/激活参数与拖放文件路径的容错解析：
    /// 支持带引号、含空格、多参数与异常字符路径，解析失败时返回 null，不让异常冒泡到启动流程。
    /// </summary>
    public static class LaunchArgumentHelper
    {
        /// <summary>从一段命令行/激活参数字符串中提取第一个 .seat 文件的完整路径。</summary>
        public static string FindSeatPath(string arguments)
        {
            if (string.IsNullOrWhiteSpace(arguments)) return null;
            // 整段就是带空格的单个路径（激活参数常见形式）时优先直接解析。
            string direct = NormalizeSeatPathToken(arguments);
            if (!string.IsNullOrEmpty(direct)) return direct;
            foreach (string token in SplitArguments(arguments))
            {
                string path = NormalizeSeatPathToken(token);
                if (!string.IsNullOrEmpty(path)) return path;
            }
            return null;
        }

        /// <summary>规范化单个参数为 .seat 完整路径；非 .seat、空白或非法路径返回 null。</summary>
        public static string NormalizeSeatPathToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            string value = raw.Trim();
            // 去掉成对或残留的包裹引号（损坏输入下也不能抛异常）。
            value = value.Trim('"').Trim();
            if (value.Length == 0) return null;
            if (!value.EndsWith(".seat", StringComparison.OrdinalIgnoreCase)) return null;
            try
            {
                return Path.GetFullPath(value);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>拆分带引号的参数串；引号不配对时按剩余内容继续，不抛异常。</summary>
        public static List<string> SplitArguments(string arguments)
        {
            List<string> tokens = [];
            if (string.IsNullOrEmpty(arguments)) return tokens;
            StringBuilder current = new();
            bool inQuotes = false;
            bool hasContent = false;
            foreach (char ch in arguments)
            {
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    hasContent = true;
                    continue;
                }
                if (char.IsWhiteSpace(ch) && !inQuotes)
                {
                    if (hasContent || current.Length > 0)
                    {
                        tokens.Add(current.ToString());
                        current.Clear();
                        hasContent = false;
                    }
                    continue;
                }
                current.Append(ch);
                hasContent = true;
            }
            if (hasContent || current.Length > 0) tokens.Add(current.ToString());
            return tokens;
        }
    }
}
