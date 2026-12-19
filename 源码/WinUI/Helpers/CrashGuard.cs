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
        private static bool _started;

        /// <summary>上次运行是否异常结束（Start 之前始终为 false）。</summary>
        public static bool PreviousExitAbnormal { get; private set; }

        /// <summary>
        /// 本次启动时是否有另一个仍然存活的实例持有运行标记。
        /// 未打包单实例转发失败时会走到这一步：两个窗口共用同一份自动保存与会话文件，
        /// 后写入的一方覆盖前者，必须让用户知道，而不是静默继续。
        /// </summary>
        public static bool HasOtherLiveInstance { get; private set; }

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
                // 同一进程内重复调用（例如窗口重建）不再读盘、不再探测进程，
                // 也不会因为“标记属于本进程”而删掉刚写好的标记、丢掉异常退出提示。
                if (_started) return;
                _started = true;
                _lockPath = LockPath;
                _pid = Environment.ProcessId;
                try { using Process self = Process.GetCurrentProcess(); _startTicks = self.StartTime.Ticks; }
                catch { _startTicks = 0; }

                // 原先“上次是否异常退出”和“标记是否被别的实例持有”各读一次文件、各探一次进程，
                // 现在合并为一次读取 + 一次解析 + 至多一次存活探测，判定口径由 RunningLockRules 给出。
                RunningLockInfo info = ReadLockInfo(_lockPath);
                RunningLockRules.Evaluate(info, _pid, DateTime.UtcNow.Ticks, OtherProcessIsLive,
                    out bool abnormal, out bool otherOwns, out bool deleteFile);
                PreviousExitAbnormal = abnormal;
                HasOtherLiveInstance = otherOwns;
                // 多实例时不要覆盖另一个仍在运行的实例所持有的标记文件，
                // 否则对方的心跳/异常退出判定会被破坏，而且它正常退出时会误删本实例的标记。
                if (deleteFile) { try { File.Delete(_lockPath); } catch { } }
                _ownsLock = !otherOwns;
                if (_ownsLock)
                {
                    TryDeleteBackupFile();
                    Write(DateTime.UtcNow.Ticks);
                }
            }
        }

        /// <summary>读取并解析标记文件；不存在或读不出来都按“无标记”处理。</summary>
        private static RunningLockInfo ReadLockInfo(string path)
        {
            try
            {
                if (!File.Exists(path)) return RunningLockInfo.Absent;
                return RunningLockRules.Parse(File.ReadAllText(path));
            }
            catch
            {
                return RunningLockInfo.Absent;
            }
        }

        /// <summary>进程仍在且启动时间对得上才算别的实例活着；探测失败按已退出处理。</summary>
        private static bool OtherProcessIsLive(int pid, long startTicks)
        {
            try
            {
                using Process other = Process.GetProcessById(pid);
                return other.StartTime.Ticks == startTicks;
            }
            catch
            {
                return false;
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
                    RunningLockInfo info = RunningLockRules.Parse(File.ReadAllText(_lockPath));
                    if (!RunningLockRules.BelongsTo(info, _pid, _startTicks))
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
