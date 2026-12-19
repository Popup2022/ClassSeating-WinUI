using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 实时自动保存的调度口径（纯函数，可被回归测试直接链接）：
    /// 去抖秒数、无改动不写盘、排座中推迟、失败后静默补写与日志抑制。
    /// 只约束“什么时候写、失败后怎么重试”，不改自动保存文件的内容与格式。
    /// </summary>
    public static class AutoSaveSchedulePolicy
    {
        /// <summary>自动保存延迟的下限与上限（秒），与设置页范围一致。</summary>
        public const int MinIntervalSeconds = 1;
        public const int MaxIntervalSeconds = 300;

        /// <summary>
        /// 写失败后的补写最小间隔（秒）。设置里的延迟可能是 1 秒，
        /// 若按原延迟立即补写，目录长期不可写时会每秒尝试并刷满诊断日志。
        /// </summary>
        public const int MinRetrySeconds = 30;

        /// <summary>把设置里的自动保存延迟收敛到合法区间。</summary>
        public static int DebounceSeconds(int configuredSeconds)
        {
            if (configuredSeconds < MinIntervalSeconds) return MinIntervalSeconds;
            if (configuredSeconds > MaxIntervalSeconds) return MaxIntervalSeconds;
            return configuredSeconds;
        }

        /// <summary>失败后的补写间隔：不早于 <see cref="MinRetrySeconds"/>，也不短于用户设定的延迟。</summary>
        public static int RetrySeconds(int configuredSeconds)
        {
            int interval = DebounceSeconds(configuredSeconds);
            return interval < MinRetrySeconds ? MinRetrySeconds : interval;
        }

        /// <summary>没有班级内容时不写；非强制写入且没有待写改动时直接视为已完成（不产生磁盘写入）。</summary>
        public static bool CanAttemptWrite(bool hasClass, bool force, bool pendingWrite)
        {
            if (!hasClass) return false;
            if (!force && !pendingWrite) return false;
            return true;
        }

        /// <summary>排座过程中数据处于中间态，非强制写入应推迟到求解结束（由 ArrangeAsync 收尾再调度）。</summary>
        public static bool DeferWhileArranging(bool isArranging, bool force)
        {
            return isArranging && !force;
        }

        /// <summary>
        /// 写失败后是否重新排定一次静默补写：仅在自动保存仍开启、仍有待写内容且不在排座中时为 true。
        /// 补写沿用同一个一次性定时器，成功即停止，因此不会无限循环、也不会弹窗。
        /// </summary>
        public static bool ShouldRetryAfterFailure(bool enabled, bool stillPending, bool isArranging)
        {
            return enabled && stillPending && !isArranging;
        }

        /// <summary>同一句失败原因只记一次诊断日志，避免定时补写把 notes.log 刷满。</summary>
        public static bool ShouldLogFailure(string previousError, string newError)
        {
            if (string.IsNullOrEmpty(newError)) return false;
            return !string.Equals(previousError, newError, StringComparison.Ordinal);
        }
    }
}
