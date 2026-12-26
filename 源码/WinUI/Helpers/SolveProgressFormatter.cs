using System;
using System.Globalization;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 排座进度状态栏文案（纯展示逻辑，不参与求解）：
    /// 状态栏只显示紧凑进度，完整 message 通过悬停文本保留。
    /// </summary>
    public static class SolveProgressFormatter
    {
        /// <summary>
        /// 紧凑状态栏文案：排座中 · 阶段 · 已用/上限秒 · 最高未满足层/未满足数；
        /// 仅当 GA 代数或 Pareto 种群大于 0 时追加 GA/Pareto 字段。
        /// </summary>
        public static string Format(SolveProgress progress, int maxSeconds)
        {
            if (progress == null) return "";
            string stage = string.IsNullOrWhiteSpace(progress.Stage) ? "求解中" : progress.Stage.Trim();
            long elapsedMs = Math.Max(0, progress.ElapsedMilliseconds);
            string elapsed = (elapsedMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture);
            string time = maxSeconds > 0
                ? elapsed + "/" + maxSeconds.ToString(CultureInfo.InvariantCulture) + "s"
                : elapsed + "s/不限";
            string text = "排座中 · " + stage + " · " + time + " · " + HighestUnmetText(progress);
            if (progress.GaGenerations > 0 || progress.ParetoSize > 0)
            {
                text += " · GA代数 " + progress.GaGenerations.ToString(CultureInfo.InvariantCulture)
                    + " · Pareto种群 " + progress.ParetoSize.ToString(CultureInfo.InvariantCulture);
            }
            return text;
        }

        /// <summary>完整悬停文本：在紧凑文案后保留非空 message，便于查看完整进度说明。</summary>
        public static string FormatTooltip(SolveProgress progress, int maxSeconds)
        {
            if (progress == null) return "";
            string text = Format(progress, maxSeconds);
            if (!string.IsNullOrWhiteSpace(progress.Message))
                text += " · " + progress.Message.Trim();
            return text;
        }

        private static string HighestUnmetText(SolveProgress progress)
        {
            // 层名沿用报告与统计页同一套中文口径（ReportExportPolicy.PriorityLabel）：
            // 状态栏写 Hard/High 时，用户对不上报告里“硬性约束/高优先级”的分层表。
            if (progress.HardUnmet > 0) return HighestUnmetLabel(RulePriority.Hard, progress.HardUnmet);
            if (progress.HighUnmet > 0) return HighestUnmetLabel(RulePriority.High, progress.HighUnmet);
            if (progress.MediumUnmet > 0) return HighestUnmetLabel(RulePriority.Medium, progress.MediumUnmet);
            if (progress.LowUnmet > 0) return HighestUnmetLabel(RulePriority.Low, progress.LowUnmet);
            return "最高未满足层：全部满足";
        }

        private static string HighestUnmetLabel(RulePriority priority, int unmetCount)
        {
            return "最高未满足层：" + ReportExportPolicy.PriorityLabel(priority) + "（" + unmetCount + "）";
        }
    }
}
