using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 启动/激活参数与拖放文件路径的容错解析：
    /// 支持带引号、含空格、多参数与异常字符路径，解析失败时返回 null，不让异常冒泡到启动流程。
    /// </summary>
    public static class LaunchArgumentHelper
    {
        /// <summary>一次启动/激活参数的分类结果：可打开的 .seat 与被忽略的文件样参数。</summary>
        public sealed class SeatArgumentScan
        {
            /// <summary>按出现顺序第一个 .seat 完整路径；没有则为 null。</summary>
            public string FirstSeatPath { get; set; }
            /// <summary>参数里 .seat 文件的个数，用于提示“启动只会打开第一个”。</summary>
            public int SeatCount { get; set; }
            /// <summary>看起来是想打开的文件但没能用作 .seat 的参数（保留用户写法）。</summary>
            public List<string> Ignored { get; } = [];

            /// <summary>并入另一个来源的扫描结果，先出现的路径优先，忽略项按顺序累加。</summary>
            public void Merge(SeatArgumentScan other)
            {
                if (other == null) return;
                if (string.IsNullOrEmpty(FirstSeatPath)) FirstSeatPath = other.FirstSeatPath;
                SeatCount += other.SeatCount;
                foreach (string token in other.Ignored)
                    if (!Ignored.Contains(token, StringComparer.OrdinalIgnoreCase)) Ignored.Add(token);
            }
        }

        /// <summary>从一段命令行/激活参数字符串中提取第一个 .seat 文件的完整路径。</summary>
        public static string FindSeatPath(string arguments)
        {
            if (string.IsNullOrWhiteSpace(arguments)) return null;
            // 整段就是带空格的单个路径（激活参数常见形式）时优先直接解析。
            string direct = LooksLikeSinglePath(arguments) ? NormalizeSeatPathToken(arguments) : null;
            if (!string.IsNullOrEmpty(direct)) return direct;
            foreach (string token in SplitArguments(arguments))
            {
                string path = NormalizeSeatPathToken(token);
                if (!string.IsNullOrEmpty(path)) return path;
            }
            return null;
        }

        /// <summary>
        /// 整段参数是否更像“一个带空格的路径”而非多个参数：整段被引号包住，或第一个空白之前的
        /// 片段已经含目录分隔符。否则必须按空白拆词，避免把 “b.txt C:\dir\a.seat” 当成一个文件名。
        /// </summary>
        private static bool LooksLikeSinglePath(string arguments)
        {
            string value = (arguments ?? "").Trim();
            if (value.Length == 0) return false;
            if (value.Length > 1 && value[0] == '"' && value[value.Length - 1] == '"') return true;
            int space = value.IndexOfAny(new[] { ' ', '\t' });
            if (space < 0) return true;
            string first = value.Substring(0, space);
            return first.IndexOf('\\') >= 0 || first.IndexOf('/') >= 0;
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
            // 去掉包裹引号后中间还残留引号，说明这是多个参数被误当成一段，不是合法路径。
            if (value.IndexOf('"') >= 0) return null;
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

        /// <summary>扫描一段命令行/激活参数字符串，区分可打开的 .seat 与需要向用户说明的忽略项。</summary>
        public static SeatArgumentScan ScanSeatArguments(string arguments)
        {
            SeatArgumentScan scan = new();
            if (string.IsNullOrWhiteSpace(arguments)) return scan;
            // 整段就是单个带空格的 .seat 路径时按一个文件处理，避免拆词后误报“多个参数”（与 FindSeatPath 同判据）。
            string direct = LooksLikeSinglePath(arguments) ? NormalizeSeatPathToken(arguments) : null;
            if (!string.IsNullOrEmpty(direct))
            {
                AddSeat(scan, direct);
                return scan;
            }
            foreach (string token in SplitArguments(arguments)) AddToken(scan, token);
            // 未加引号的“带空格单个路径”会被拆成碎片，只剩一个可疑文件片段时按整段回显，避免提示指向不存在的路径名。
            if (scan.SeatCount == 0 && scan.Ignored.Count == 1 && LooksLikeFilePath(arguments)
                && (arguments.IndexOf('\\') >= 0 || arguments.IndexOf('/') >= 0))
            {
                scan.Ignored.Clear();
                scan.Ignored.Add(arguments.Trim());
            }
            return scan;
        }

        /// <summary>扫描已经拆好的参数数组（进程命令行去掉可执行文件后的剩余部分）。</summary>
        public static SeatArgumentScan ScanSeatTokens(IEnumerable<string> tokens)
        {
            SeatArgumentScan scan = new();
            if (tokens == null) return scan;
            foreach (string token in tokens) AddToken(scan, token);
            return scan;
        }

        private static void AddToken(SeatArgumentScan scan, string token)
        {
            string seat = NormalizeSeatPathToken(token);
            if (!string.IsNullOrEmpty(seat))
            {
                AddSeat(scan, seat);
                return;
            }
            if (LooksLikeFilePath(token)) scan.Ignored.Add(token.Trim());
        }

        private static void AddSeat(SeatArgumentScan scan, string path)
        {
            if (string.IsNullOrEmpty(scan.FirstSeatPath)) scan.FirstSeatPath = path;
            scan.SeatCount++;
        }

        /// <summary>
        /// 是否“看起来是想打开的文件”：带常规扩展名且不是命令行开关。
        /// 无扩展名、以 -、/ 或 : 开头的参数一律不算，避免把内部开关说成打不开的文件。
        /// </summary>
        private static bool LooksLikeFilePath(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string value = raw.Trim().Trim('"').Trim();
            if (value.Length == 0) return false;
            if (value[0] == '-' || value[0] == '/' || value[0] == ':') return false;
            int cut = value.LastIndexOfAny(new[] { '\\', '/' });
            string name = cut >= 0 ? value.Substring(cut + 1) : value;
            int dot = name.LastIndexOf('.');
            if (dot <= 0 || dot == name.Length - 1) return false;
            string extension = name.Substring(dot + 1);
            if (extension.Length > 10) return false;
            foreach (char ch in extension)
                if (!char.IsLetterOrDigit(ch)) return false;
            return true;
        }

        /// <summary>
        /// 生成启动/激活参数的忽略提示，与拖放入口保持同一口径：被忽略的内容必须让用户看到，
        /// 不能静默丢弃。无需提示时返回 null。
        /// </summary>
        public static string BuildArgumentNotice(SeatArgumentScan scan)
        {
            if (scan == null) return null;
            List<string> parts = [];
            if (scan.Ignored.Count > 0)
            {
                StringBuilder sb = new();
                sb.Append("只支持 .seat 班级文件，已忽略 ").Append(scan.Ignored.Count).Append(" 个参数：");
                for (int i = 0; i < scan.Ignored.Count && i < 5; i++)
                    sb.Append(i == 0 ? "" : "、").Append(scan.Ignored[i]);
                if (scan.Ignored.Count > 5) sb.Append(" 等");
                parts.Add(sb.ToString());
            }
            if (scan.SeatCount > 1)
                parts.Add("参数中有 " + scan.SeatCount
                    + " 个班级文件，启动只会打开第一个：" + scan.FirstSeatPath);
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }
    }
}
