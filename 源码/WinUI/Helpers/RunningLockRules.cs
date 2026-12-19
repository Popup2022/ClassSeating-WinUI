using System;
using System.Globalization;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>running.lock 的一次读取结果：是否存在、是否可解析、以及三个字段。</summary>
    public readonly struct RunningLockInfo
    {
        public RunningLockInfo(bool present, bool parsed, int pid, long startTicks, long savedTicks)
        {
            Present = present;
            Parsed = parsed;
            Pid = pid;
            StartTicks = startTicks;
            SavedTicks = savedTicks;
        }

        /// <summary>文件存在且成功读出文本（读取异常按“无标记”处理，与旧实现一致）。</summary>
        public readonly bool Present;

        /// <summary>文本是否满足 pid|startTicks|savedTicks 三段可解析格式。</summary>
        public readonly bool Parsed;

        public readonly int Pid;
        public readonly long StartTicks;
        public readonly long SavedTicks;

        public static RunningLockInfo Absent => new(false, false, 0, 0, 0);
    }

    /// <summary>
    /// 运行标记（running.lock）的纯判定规则：解析文本、判断上次是否异常退出、
    /// 是否需要清理文件、以及标记是否被另一个仍在运行的实例持有。
    /// 不做任何 IO 与进程探测，存活与否由调用方以回调给出，便于回归测试锁定口径。
    /// </summary>
    public static class RunningLockRules
    {
        /// <summary>超过该时长的心跳视为历史残留，不再提示用户（与旧实现相同的 7 天）。</summary>
        public static readonly long StaleTicks = TimeSpan.FromDays(7).Ticks;

        /// <summary>
        /// 解析锁文件文本。与原实现一致：去掉首尾空白后按 | 切分，
        /// 至少 3 段且第 1、2、3 段分别是 Int32、Int64、Int64（不变文化）才算可解析。
        /// </summary>
        public static RunningLockInfo Parse(string text)
        {
            string[] parts = (text ?? "").Trim().Split('|');
            if (parts.Length < 3
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid)
                || !long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out long startTicks)
                || !long.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out long savedTicks))
            {
                return new RunningLockInfo(true, false, 0, 0, 0);
            }
            return new RunningLockInfo(true, true, pid, startTicks, savedTicks);
        }

        /// <summary>
        /// 由一次读取结果给出全部判定：abnormal（上次是否异常退出）、otherOwns（标记是否被别的活跃实例持有）、
        /// deleteFile（本次启动是否应删除残留标记）。otherIsLive 只在需要时调用一次。
        /// 判定顺序与原 CheckPrevious + HasOtherLiveOwner 两次读取完全一致：
        /// 无标记/不可解析/属于本进程/超过 7 天都算正常启动并接管，只有“别的进程已消失”才算异常退出。
        /// </summary>
        public static void Evaluate(RunningLockInfo info, int currentPid, long nowTicks,
            Func<int, long, bool> otherIsLive, out bool abnormal, out bool otherOwns, out bool deleteFile)
        {
            abnormal = false;
            otherOwns = false;
            deleteFile = false;
            if (!info.Present) return;
            if (!info.Parsed)
            {
                deleteFile = true;
                return;
            }
            if (info.Pid == currentPid)
            {
                deleteFile = true;
                return;
            }
            if (nowTicks - info.SavedTicks > StaleTicks)
            {
                deleteFile = true;
                return;
            }
            if (otherIsLive != null && otherIsLive(info.Pid, info.StartTicks))
            {
                // 多实例场景：不提示，也不接管它的标记。
                otherOwns = true;
                return;
            }
            // 心跳未过期但进程已不存在（或启动时间对不上）：上次异常退出，标记由本次覆盖。
            abnormal = true;
        }

        /// <summary>标记文本是否确实属于给定的进程（用于退出时只删自己的标记）。</summary>
        public static bool BelongsTo(RunningLockInfo info, int pid, long startTicks)
        {
            return info.Parsed && info.Pid == pid && info.StartTicks == startTicks;
        }
    }
}
