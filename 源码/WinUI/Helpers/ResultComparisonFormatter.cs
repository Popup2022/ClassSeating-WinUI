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
            string scoreTrend = scoreDelta < 0
                ? "降低 " + (-scoreDelta) + "，改善"
                : scoreDelta > 0
                    ? "增加 " + scoreDelta + "，变差"
                    : "持平";
            string hardChange = previous.HardConstraintsSatisfied + "/" + previous.HardConstraintsTotal
                + " → " + current.HardConstraintsSatisfied + "/" + current.HardConstraintsTotal;
            string softChange = previous.SoftConstraintsSatisfied + "/" + previous.SoftConstraintsTotal
                + " → " + current.SoftConstraintsSatisfied + "/" + current.SoftConstraintsTotal;
            string text = "与上次结果对比（种子 " + previous.Seed + " → " + current.Seed + "）："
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
