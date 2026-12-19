using System;
using System.Collections.Generic;
using System.Globalization;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>一次自动备份的执行结果（未执行/成功/失败与轮换清理情况）。</summary>
    public sealed class BackupOutcome
    {
        /// <summary>是否真正尝试写入备份（保留数为 0、同班级节流期内或“不保存”抑制时为 false）。</summary>
        public bool Attempted { get; set; }
        /// <summary>成功写入的备份文件路径；失败或未尝试时为 null。</summary>
        public string Path { get; set; }
        /// <summary>失败原因（已按中文口径给出，不含弹窗语义）。</summary>
        public string Error { get; set; }
        /// <summary>本次轮换未能删除的过期备份数量。</summary>
        public int TrimFailed { get; set; }
        /// <summary>备份目录（失败提示与状态说明需要给出实际位置）。</summary>
        public string Directory { get; set; }

        public bool Succeeded => Attempted && Error == null && Path != null;
    }

    /// <summary>
    /// 自动备份的纯判定与文案口径（可被回归测试直接链接）：
    /// 备份节流按班级计算、轮换删除集合确定可复现、失败提示带目录。
    /// 不改动“保留份数按备份目录内备份文件总数计算”的既有口径。
    /// </summary>
    public static class BackupPolicy
    {
        /// <summary>同一班级两次自动备份之间的最小间隔（秒）。</summary>
        public const int ThrottleSeconds = 60;

        /// <summary>节流记录超过该倍数即视为无价值，清理以避免长期会话累积。</summary>
        public const int ThrottleRecordWindows = 10;

        /// <summary>备份节流键：班级身份优先，缺失时退回班级名，两者都缺时退回固定键（等同旧的全体共用）。</summary>
        public static string ThrottleKey(string classId, string className)
        {
            if (!string.IsNullOrWhiteSpace(classId)) return "id:" + classId.Trim();
            if (!string.IsNullOrWhiteSpace(className)) return "name:" + className.Trim();
            return "name:";
        }

        /// <summary>
        /// 是否应为本班级写入一份切换前备份。保留数为 0 表示不备份；
        /// 节流只按同一班级上次备份时间计算，不同班级各自独立计时，
        /// 避免“刚备份完 A 班后 60 秒内切到 B 班时 B 班拿不到备份”。
        /// </summary>
        public static bool ShouldCreateBackup(IReadOnlyDictionary<string, DateTime> lastBackupUtc,
            string throttleKey, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(throttleKey)) return false;
            if (lastBackupUtc == null) return true;
            if (!lastBackupUtc.TryGetValue(throttleKey, out DateTime last)) return true;
            double elapsed = (nowUtc - last).TotalSeconds;
            // 时间回拨（系统改时钟）时按“可备份”处理，不让节流永久卡死。
            if (elapsed < 0) return true;
            return elapsed > ThrottleSeconds;
        }

        /// <summary>记录一次成功备份的时间，并顺带清掉远超节流窗口的旧记录。</summary>
        public static void Remember(IDictionary<string, DateTime> lastBackupUtc, string throttleKey,
            DateTime nowUtc)
        {
            if (lastBackupUtc == null || string.IsNullOrEmpty(throttleKey)) return;
            lastBackupUtc[throttleKey] = nowUtc;
            if (lastBackupUtc.Count <= 32) return;
            List<string> stale = [];
            foreach (KeyValuePair<string, DateTime> kv in lastBackupUtc)
            {
                if ((nowUtc - kv.Value).TotalSeconds
                    > (double)ThrottleSeconds * ThrottleRecordWindows) stale.Add(kv.Key);
            }
            foreach (string key in stale) lastBackupUtc.Remove(key);
        }

        /// <summary>
        /// 轮换删除集合：按“最近写入优先保留”排序，时间相同再按完整路径倒序，
        /// 保证同一目录里同秒写出的备份删除结果可复现（原实现交给不稳定排序）。
        /// </summary>
        public static List<string> SelectExpired(IReadOnlyList<string> files,
            Func<string, DateTime> lastWriteUtc, int keepCount)
        {
            List<string> result = [];
            if (files == null || files.Count == 0 || keepCount < 0) return result;
            if (files.Count <= keepCount) return result;
            List<string> sorted = [.. files];
            sorted.Sort((string a, string b) =>
            {
                DateTime ta = SafeUtc(lastWriteUtc, a);
                DateTime tb = SafeUtc(lastWriteUtc, b);
                int byTime = tb.CompareTo(ta);
                return byTime != 0 ? byTime : string.CompareOrdinal(b, a);
            });
            for (int i = keepCount; i < sorted.Count; i++) result.Add(sorted[i]);
            return result;
        }

        private static DateTime SafeUtc(Func<string, DateTime> selector, string path)
        {
            if (selector == null) return DateTime.MinValue;
            try { return selector(path); }
            catch { return DateTime.MinValue; }
        }

        /// <summary>切换班级前的自动备份失败说明（状态栏口径，带目录便于自查）。</summary>
        public static string BackupFailedStatus(BackupOutcome outcome)
        {
            string reason = outcome != null && !string.IsNullOrWhiteSpace(outcome.Error)
                ? outcome.Error : "无法写入备份文件";
            string dir = outcome?.Directory;
            return string.IsNullOrWhiteSpace(dir)
                ? "切换班级前的自动备份失败：" + reason
                : "切换班级前的自动备份失败：" + reason + "（备份目录：" + dir + "）";
        }

        /// <summary>过期备份未能全部删除时的状态说明（不弹窗，仅提示实际保留份数会超出设置）。</summary>
        public static string TrimFailedStatus(int failedCount, string backupDir)
        {
            string count = failedCount.ToString(CultureInfo.InvariantCulture);
            return string.IsNullOrWhiteSpace(backupDir)
                ? "有 " + count + " 个过期自动备份未能删除，实际保留份数可能多于设置"
                : "有 " + count + " 个过期自动备份未能删除（备份目录：" + backupDir
                    + "），实际保留份数可能多于设置";
        }
    }
}
