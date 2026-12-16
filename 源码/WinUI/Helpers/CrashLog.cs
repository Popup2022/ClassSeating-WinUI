using System;
using System.IO;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>未处理异常日志：保留最近 10 份，方便用户反馈问题。</summary>
    public static class CrashLog
    {
        /// <summary>从程序集读取的单一版本来源，避免散落的硬编码回退。</summary>
        public static string Version =>
            typeof(CrashLog).Assembly.GetName().Version?.ToString(3) ?? "0.4.0";

        public static string DirectoryPath
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ClassSeating");
            }
        }

        /// <summary>记录非致命异常/诊断信息，便于 Release 下排查尽力而为操作的失败，不影响崩溃日志。</summary>
        public static void Note(string context, string message)
        {
            try
            {
                string dir = DirectoryPath;
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, "notes.log");
                string line = "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "] "
                    + (context ?? "") + " :: " + (message ?? "") + Environment.NewLine;
                // 单条追加，控制文件体积避免无限增长；超限时保留最近日志而不是整份清空。
                File.AppendAllText(path, line, Encoding.UTF8);
                if (File.Exists(path))
                {
                    var info = new FileInfo(path);
                    if (info.Length > 512 * 1024)
                    {
                        try
                        {
                            string content = File.ReadAllText(path, Encoding.UTF8);
                            string tail = TrimNotesTail(content, 256 * 1024);
                            if (tail.Length == 0) File.Delete(path);
                            else AtomicFile.WriteAllText(path, tail, new UTF8Encoding(false), createBackup: false);
                        }
                        catch
                        {
                        }
                    }
                }
            }
            catch
            {
            }
        }

        /// <summary>
        /// 日志超过上限时只保留末尾完整行：从截断位置之后的第一行开始，避免把半行日志或全部历史一起丢弃。
        /// </summary>
        public static string TrimNotesTail(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            if (maxChars < 1) maxChars = 1;
            if (text.Length <= maxChars) return text;
            int cut = text.Length - maxChars;
            int newline = text.IndexOf('\n', cut);
            if (newline >= 0 && newline + 1 <= text.Length) return text.Substring(newline + 1);
            return text.Substring(cut);
        }

        public static string Write(Exception ex, string context)
        {
            try
            {
                string dir = DirectoryPath;
                Directory.CreateDirectory(dir);
                string name = "crash-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-"
                    + System.Diagnostics.Process.GetCurrentProcess().Id + ".log";
                string path = Path.Combine(dir, name);

                StringBuilder sb = new();
                sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
                sb.AppendLine("场景：" + (context ?? ""));
                sb.AppendLine("版本：" + Version);
                sb.AppendLine();
                sb.AppendLine(ex == null ? "未知异常（Exception 为 null）" : ex.ToString());
                AtomicFile.WriteAllText(path, sb.ToString());
                TrimOldLogs(dir);
                return path;
            }
            catch
            {
                return null;
            }
        }

        private static void TrimOldLogs(string dir)
        {
            try
            {
                string[] files = Directory.GetFiles(dir, "crash-*.log");
                if (files.Length <= 10) return;
                Array.Sort(files, StringComparer.Ordinal);
                for (int i = 0; i < files.Length - 10; i++)
                {
                    try { File.Delete(files[i]); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
            catch
            {
            }
        }
    }
}
