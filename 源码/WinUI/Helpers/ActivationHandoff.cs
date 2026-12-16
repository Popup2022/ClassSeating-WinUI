using System;
using System.Collections.Generic;
using System.IO;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 未打包 WinUI 应用的单实例转发拿不到命令行参数（重定向后 Launch 参数为空），
    /// 因此第二个实例把要打开的 .seat 路径写入交接文件，第一个实例收到激活后再读取。
    /// 每个次实例写各自唯一文件，避免快速双击多个 .seat 时互相覆盖导致丢失。
    /// </summary>
    internal static class ActivationHandoff
    {
        private const int MaxAgeSeconds = 60;
        private const string FilePrefix = "activation-";

        private static string GetDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClassSeating");
        }

        public static void WriteSeatPath(string seatPath)
        {
            // 每个次实例写唯一文件：并发写不互相覆盖，主实例消费时逐个读取。
            // 无文件时仍写空内容占位，但消费端会过滤掉非 .seat 路径。
            string dir = GetDirectory();
            string file = FilePrefix + System.Diagnostics.Process.GetCurrentProcess().Id
                + "-" + DateTime.UtcNow.Ticks.ToString("x")
                + "-" + Guid.NewGuid().ToString("N") + ".txt";
            string dest = Path.Combine(dir, file);
            string temp = dest + ".tmp";
            try
            {
                Directory.CreateDirectory(dir);
                File.WriteAllText(temp, seatPath ?? "");
                File.Move(temp, dest, true);
            }
            catch
            {
                // 转发失败不影响主实例退出，激活参数为空时由 FindSeatArgument 兜底。
            }
            finally
            {
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch
                {
                }
            }
        }

        /// <summary>
        /// 读取并删除全部未过期的交接文件，返回其中有效的 .seat 完整路径（按写入时间升序）。
        /// </summary>
        public static List<string> TryConsumeAll()
        {
            List<string> result = [];
            string dir = GetDirectory();
            string[] files;
            try
            {
                if (!Directory.Exists(dir)) return result;
                files = Directory.GetFiles(dir, FilePrefix + "*.txt");
            }
            catch
            {
                return result;
            }

            // 按文件名中的 ticks 排序，保证先双击的先打开（文件名前缀含 PID，不能直接按整串排序）。
            Array.Sort(files, CompareByHandoffTicks);
            DateTime now = DateTime.UtcNow;
            foreach (string path in files)
            {
                try
                {
                    DateTime written = File.GetLastWriteTimeUtc(path);
                    string text = File.ReadAllText(path).Trim();
                    File.Delete(path);
                    if (now - written > TimeSpan.FromSeconds(MaxAgeSeconds)) continue;
                    string fullPath = LaunchArgumentHelper.NormalizeSeatPathToken(text);
                    if (string.IsNullOrEmpty(fullPath)) continue;
                    if (!File.Exists(fullPath)) continue;
                    result.Add(fullPath);
                }
                catch
                {
                    try { if (File.Exists(path)) File.Delete(path); } catch { }
                }
            }
            return result;
        }

        private static int CompareByHandoffTicks(string left, string right)
        {
            int compare = GetHandoffTicks(left).CompareTo(GetHandoffTicks(right));
            return compare != 0 ? compare : StringComparer.Ordinal.Compare(left, right);
        }

        private static long GetHandoffTicks(string path)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(path ?? "");
                string[] parts = name.Split('-');
                if (parts.Length >= 4
                    && long.TryParse(parts[2], System.Globalization.NumberStyles.HexNumber,
                        System.Globalization.CultureInfo.InvariantCulture, out long ticks))
                    return ticks;
                return File.GetLastWriteTimeUtc(path).Ticks;
            }
            catch
            {
                return long.MaxValue;
            }
        }
    }
}
