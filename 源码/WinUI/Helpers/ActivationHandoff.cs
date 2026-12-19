using System;
using System.Collections.Generic;
using System.Globalization;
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
        /// <summary>超过该时长的交接文件不再作为“要打开的文件”，同时也视为可清理残留。</summary>
        public const int HandoffMaxAgeSeconds = 60;

        private const int MaxAgeSeconds = HandoffMaxAgeSeconds;
        private const string FilePrefix = "activation-";
        private const string FileSuffix = ".txt";
        private const string TempSuffix = ".tmp";

        private static string GetDirectory()
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ClassSeating");
        }

        /// <summary>
        /// 判断某个交接文件是否已属于可清理残留（纯判定，便于回归锁定）：
        /// 文件名形如 activation-&lt;pid&gt;-&lt;utcTicks:x&gt;-&lt;guid&gt;.txt（写入过程中再追加 .tmp）。
        /// 写入进程已退出，或写入时间超过交接有效期，都视为残留；仍存活的写入进程在有效期内必须保留，
        /// 否则会丢掉用户刚双击的班级文件。解析不出进程号时只在超期后清理。
        /// 自己进程留下的交接文件按残留处理：本次启动已直接用命令行参数打开该文件，留着只会在下次激活时被重复打开。
        /// </summary>
        public static bool IsStaleHandoffFile(string fileName, DateTime writtenUtc, DateTime nowUtc,
            int currentPid, Func<int, bool> isProcessAlive)
        {
            if (string.IsNullOrEmpty(fileName)) return false;
            if (!fileName.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase)) return false;
            if (!fileName.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase)
                && !fileName.EndsWith(FileSuffix + TempSuffix, StringComparison.OrdinalIgnoreCase)) return false;
            int? pid = ParseHandoffPid(fileName);
            bool expired = nowUtc - writtenUtc > TimeSpan.FromSeconds(HandoffMaxAgeSeconds);
            if (pid == null) return expired;
            if (pid.Value == currentPid) return true;
            bool alive = true;
            if (isProcessAlive != null)
            {
                try { alive = isProcessAlive(pid.Value); }
                catch { alive = true; }
            }
            if (!alive) return true;
            return expired;
        }

        private static int? ParseHandoffPid(string fileName)
        {
            string stem = fileName;
            if (stem.EndsWith(TempSuffix, StringComparison.OrdinalIgnoreCase))
                stem = stem[..^TempSuffix.Length];
            if (stem.EndsWith(FileSuffix, StringComparison.OrdinalIgnoreCase))
                stem = stem[..^FileSuffix.Length];
            string body = stem[FilePrefix.Length..];
            int dash = body.IndexOf('-');
            if (dash <= 0) return null;
            return int.TryParse(body[..dash], NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int pid) && pid > 0 ? pid : (int?)null;
        }

        /// <summary>
        /// 启动时清理上次转发遗留的交接文件（含写入过程中被中断的 .txt.tmp）。
        /// 这些文件不带原子写入的 “.&lt;pid&gt;.&lt;guid&gt;.tmp” 结构，通用孤儿临时文件清理识别不了。
        /// </summary>
        public static int CleanupStaleHandoffFiles(Func<int, bool> isProcessAlive)
        {
            int removed = 0;
            string dir = GetDirectory();
            try
            {
                if (!Directory.Exists(dir)) return 0;
                string[] files = Directory.GetFiles(dir);
                DateTime now = DateTime.UtcNow;
                int currentPid = System.Environment.ProcessId;
                foreach (string path in files)
                {
                    try
                    {
                        if (!IsStaleHandoffFile(Path.GetFileName(path), File.GetLastWriteTimeUtc(path),
                                now, currentPid, isProcessAlive)) continue;
                        File.Delete(path);
                        removed++;
                    }
                    catch
                    {
                        // 删不掉就留着，下次启动再试；清理失败不能影响启动。
                    }
                }
            }
            catch
            {
            }
            return removed;
        }

        public static void WriteSeatPath(string seatPath)
        {
            // 每个次实例写唯一文件：并发写不互相覆盖，主实例消费时逐个读取。
            // 无文件时仍写空内容占位，但消费端会过滤掉非 .seat 路径。
            string dir = GetDirectory();
            string file = FilePrefix + System.Environment.ProcessId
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
