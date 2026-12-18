using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 运行标记：正常退出时删除，重启后若发现残留标记即说明上次异常退出。
    /// 内容为 pid|进程启动时间|最后一次自动保存时间（均使用 Ticks）。
    /// </summary>
    public static class CrashGuard
    {
        private static readonly object Sync = new();
        private static string _lockPath;
        private static int _pid;
        private static long _startTicks;
        private static bool _ownsLock;

        /// <summary>上次运行是否异常结束（Start 之前始终为 false）。</summary>
        public static bool PreviousExitAbnormal { get; private set; }

        public static string LockPath
        {
            get
            {
                if (_lockPath != null) return _lockPath;
                string dir = Path.GetDirectoryName(AppSettings.GetDefaultConfigPath());
                return Path.Combine(dir ?? Path.GetTempPath(), "running.lock");
            }
        }

        /// <summary>启动早期调用：判定上次是否异常退出，并写入本次运行标记。</summary>
        public static void Start()
        {
            lock (Sync)
            {
                _lockPath = LockPath;
                Process current = Process.GetCurrentProcess();
                _pid = current.Id;
                try { _startTicks = current.StartTime.Ticks; }
                catch { _startTicks = 0; }

                PreviousExitAbnormal = CheckPrevious(_pid);
                // 多实例时不要覆盖另一个仍在运行的实例所持有的标记文件，
                // 否则对方的心跳/异常退出判定会被破坏，而且它正常退出时会误删本实例的标记。
                _ownsLock = !HasOtherLiveOwner(_lockPath);
                if (_ownsLock)
                {
                    TryDeleteBackupFile();
                    Write(DateTime.UtcNow.Ticks);
                }
            }
        }

        /// <summary>自动保存成功后刷新心跳，用于判断崩溃时数据是否已经落盘。</summary>
        public static void Touch()
        {
            lock (Sync)
            {
                if (_lockPath == null || !_ownsLock) return;
                Write(DateTime.UtcNow.Ticks);
            }
        }

        /// <summary>正常退出时调用。</summary>
        public static void MarkCleanExit()
        {
            lock (Sync)
            {
                if (_lockPath == null || !_ownsLock) return;
                try
                {
                    // 只删除确实属于本实例的标记，避免多实例互相误删。
                    string text = File.ReadAllText(_lockPath).Trim();
                    if (!BelongsToThisProcess(text, _pid, _startTicks))
                    {
                        _ownsLock = false;
                        return;
                    }
                    File.Delete(_lockPath);
                    TryDeleteBackupFile();
                }
                catch
                {
                }
                _ownsLock = false;
            }
        }

        /// <summary>旧版本心跳写入 running.lock 时可能遗留 .bak，清理本实例持有的锁时一并移除。</summary>
        private static void TryDeleteBackupFile()
        {
            if (string.IsNullOrEmpty(_lockPath)) return;
            try
            {
                string backup = _lockPath + ".bak";
                if (File.Exists(backup)) File.Delete(backup);
            }
            catch
            {
            }
        }

        private static bool BelongsToThisProcess(string text, int pid, long startTicks)
        {
            if (string.IsNullOrEmpty(text)) return false;
            string[] parts = text.Split('|');
            return parts.Length >= 3
                && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int filePid)
                && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long fileTicks)
                && filePid == pid && fileTicks == startTicks;
        }

        private static bool HasOtherLiveOwner(string path)
        {
            try
            {
                if (!File.Exists(path)) return false;
                string text = File.ReadAllText(path).Trim();
                string[] parts = text.Split('|');
                if (parts.Length < 3
                    || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)
                    || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long startTicks))
                    return false;
                if (pid == _pid) return false;
                using (Process other = Process.GetProcessById(pid))
                    return other.StartTime.Ticks == startTicks;
            }
            catch
            {
                return false;
            }
        }

        private static bool CheckPrevious(int currentPid)
        {
            try
            {
                if (!File.Exists(_lockPath)) return false;
                string text = File.ReadAllText(_lockPath).Trim();
                string[] parts = text.Split('|');
                if (parts.Length < 3
                    || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)
                    || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long startTicks)
                    || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long savedTicks))
                {
                    File.Delete(_lockPath);
                    return false;
                }
                if (pid == currentPid)
                {
                    File.Delete(_lockPath);
                    return false;
                }                // 标记超过 7 天，视为历史残留，不再打扰用户。
                if (DateTime.UtcNow.Ticks - savedTicks > TimeSpan.FromDays(7).Ticks)
                {
                    File.Delete(_lockPath);
                    return false;
                }
                try
                {
                    using (Process other = Process.GetProcessById(pid))
                    {
                        // 同一进程仍在运行：多实例场景，不提示，也不删除它的标记。
                        if (other.StartTime.Ticks == startTicks) return false;
                    }
                }
                catch (ArgumentException)
                {
                    // 进程已不存在，属于异常退出。
                }
                catch
                {
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void Write(long savedTicks)
        {
            try
            {
                // 心跳锁文件是临时状态，不应生成 running.lock.bak。
                AtomicFile.WriteAllText(_lockPath,
                    _pid.ToString(CultureInfo.InvariantCulture) + "|"
                    + _startTicks.ToString(CultureInfo.InvariantCulture) + "|"
                    + savedTicks.ToString(CultureInfo.InvariantCulture),
                    new UTF8Encoding(false), createBackup: false);
            }
            catch
            {
                // 标记文件写不了不影响正常使用。
            }
        }
    }
}
