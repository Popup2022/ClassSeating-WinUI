using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 会话内排座结果历史（附带轻量班级快照）的保留条数策略。
    /// 小班级保持 20 条；大班级按学生/座位规模降低上限，避免完整布局快照占用过多内存。
    /// 结果历史只影响会话内可回看的次数，不改变排座算法、撤销栈或保存的班级快照。
    /// </summary>
    public static class ResultHistoryPolicy
    {
        public const int DefaultLimit = 20;
        public const int MinimumLimit = 3;
        // 以“学生数或座位数中的较大值 × 保留条数”控制在约 8000 个位置槽内；
        // 400 人/座以内的小班级仍可保留完整 20 条，3600 人满座则降到下限 3 条。
        private const int SlotBudget = 8000;

        /// <summary>按班级规模计算最多保留的排座结果条数（3～20）。</summary>
        public static int ComputeLimit(int studentCount, int seatCount)
        {
            int scale = Math.Max(Math.Max(1, studentCount), Math.Max(1, seatCount));
            int limit = SlotBudget / scale;
            if (limit < MinimumLimit) limit = MinimumLimit;
            if (limit > DefaultLimit) limit = DefaultLimit;
            return limit;
        }

        /// <summary>结果历史上限被下调时给用户的说明文本；小班级返回 null。</summary>
        public static string DescribeReducedLimit(int limit, int defaultLimit = DefaultLimit)
        {
            if (limit >= defaultLimit) return null;
            return "当前班级规模较大，本次会话最多保留最近 " + limit
                + " 条排座结果（小班级为 " + defaultLimit + " 条），以控制内存占用。";
        }

        /// <summary>会话内只要有一条排座结果就允许复制结果历史。</summary>
        public static bool CanCopyHistory(int count)
        {
            return count > 0;
        }

        /// <summary>结果历史达到当前班级保留上限时提示上限；未达上限返回 null。</summary>
        public static string DescribeRetentionNote(int count, int limit)
        {
            if (count <= 0 || limit <= 0 || count < limit) return null;
            int kept = Math.Min(count, limit);
            return "已保留最近 " + kept + " 条排座结果（上限 " + limit + " 条，更早的结果不再保留）。";
        }
    }
}
