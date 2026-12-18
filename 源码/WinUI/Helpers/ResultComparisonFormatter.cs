using System;
using System.Globalization;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>排座结果与上次结果的对比文案（只读展示，不参与求解或历史记录规则）。</summary>
    public static class ResultComparisonFormatter
    {
        /// <summary>生成“与上次结果对比”说明；缺少任一次结果时返回空字符串。</summary>
        public static string Describe(SeatingResult previous, SeatingResult current)
        {
            if (previous == null || current == null) return "";
            int scoreDelta = current.TotalScore - previous.TotalScore;
            // 求解器按硬约束优先的字典序优化；硬约束总数相同的两次结果中，
            // 硬约束满足数变化优先于总罚分决定整体改善/变差，避免“罚分降但硬约束变少”被标为改善。
            int hardDelta = previous.HardConstraintsTotal == current.HardConstraintsTotal
                ? current.HardConstraintsSatisfied - previous.HardConstraintsSatisfied
                : 0;
            string scoreTrend;
            if (hardDelta < 0)
            {
                scoreTrend = scoreDelta > 0
                    ? "增加 " + scoreDelta + "，变差"
                    : (scoreDelta < 0 ? "降低 " + (-scoreDelta) : "持平")
                        + "，但硬约束满足减少，整体变差";
            }
            else if (hardDelta > 0)
            {
                scoreTrend = scoreDelta < 0
                    ? "降低 " + (-scoreDelta) + "，改善"
                    : (scoreDelta > 0 ? "增加 " + scoreDelta : "持平")
                        + "，但硬约束满足增加，整体改善";
            }
            else
            {
                scoreTrend = scoreDelta < 0
                    ? "降低 " + (-scoreDelta) + "，改善"
                    : scoreDelta > 0
                        ? "增加 " + scoreDelta + "，变差"
                        : "持平";
            }
            string hardChange = StatsDisplayFormatter.ConstraintCount(previous.HardConstraintsSatisfied,
                    previous.HardConstraintsTotal)
                + " → " + StatsDisplayFormatter.ConstraintCount(current.HardConstraintsSatisfied,
                    current.HardConstraintsTotal);
            string softChange = StatsDisplayFormatter.ConstraintCount(previous.SoftConstraintsSatisfied,
                    previous.SoftConstraintsTotal)
                + " → " + StatsDisplayFormatter.ConstraintCount(current.SoftConstraintsSatisfied,
                    current.SoftConstraintsTotal);
            string text = "与上次结果对比（种子 " + FormatSeed(previous.Seed) + " → " + FormatSeed(current.Seed) + "）："
                + "总罚分 " + previous.TotalScore + " → " + current.TotalScore + "（" + scoreTrend + "）"
                + "；硬约束满足 " + hardChange
                + "；软约束满足 " + softChange
                + "；耗时 " + FormatElapsed(previous.ElapsedMilliseconds)
                + " → " + FormatElapsed(current.ElapsedMilliseconds) + "。";
            if (previous.HardConstraintsTotal != current.HardConstraintsTotal
                || previous.SoftConstraintsTotal != current.SoftConstraintsTotal)
                text += "两次排座的规则数量不同，罚分对比仅供参考。";
            return text;
        }

        /// <summary>统一种子展示口径：非正数种子（随机）在报告和统计页中均显示“随机”。</summary>
        public static string FormatSeed(int seed)
        {
            return seed > 0 ? seed.ToString(CultureInfo.InvariantCulture) : "随机";
        }

        public static string FormatElapsed(long milliseconds)
        {
            return milliseconds >= 60000
                ? (milliseconds / 60000.0).ToString("0.0", CultureInfo.InvariantCulture) + "分"
                : milliseconds >= 1000
                    ? (milliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + "s"
                    : milliseconds + "ms";
        }
    }
}
