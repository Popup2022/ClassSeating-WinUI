using System;
using System.Collections.Generic;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 跨快照趋势图的纯布局计算（不依赖 WinUI）：纵轴上下界、X 轴时间标签的选点与摆放位置。
    /// 统计页按画布实际宽度决定标签条数并逐条校验占位间距，避免窄窗口或高 DPI 缩放时
    /// 固定 6 条标签互相压字、或被贴边钳制后挤在一起。
    /// </summary>
    public static class StatsChartLayout
    {
        /// <summary>单条 X 轴时间标签的占位宽度（“MM-dd HH:mm”约 60px，同一分钟补秒后约 78px，统一留到 80px）。</summary>
        public const double AxisLabelWidth = 80;

        /// <summary>X 轴时间标签条数上限（历史口径，画布够宽时仍不超过 6 条）。</summary>
        public const int MaxAxisLabels = 6;

        /// <summary>绘图区左右留白：左侧要放下纵轴刻度，右侧给折线末端留出圆点半径。</summary>
        public const double LeftGutter = 46;
        public const double RightGutter = 14;
        public const double TopGutter = 12;
        public const double BottomGutter = 24;

        /// <summary>标签贴边摆放时的内外边距。</summary>
        public const double EdgePadding = 4;

        /// <summary>
        /// 纵轴上下界：全部取值几乎相同（跨度不足 0.0001）时强制撑开 ±1，否则各留 12% 余量。
        /// 无有效取值时回退为 0..1，调用方不会因此出现除零。
        /// </summary>
        public static void AxisRange(IReadOnlyList<double> values, out double min, out double max)
        {
            min = 0;
            max = 1;
            if (values == null || values.Count == 0) return;
            bool seeded = false;
            foreach (double value in values)
            {
                if (double.IsNaN(value) || double.IsInfinity(value)) continue;
                if (!seeded)
                {
                    min = value;
                    max = value;
                    seeded = true;
                    continue;
                }
                if (value < min) min = value;
                if (value > max) max = value;
            }
            if (!seeded) return;
            if (max - min < 0.0001)
            {
                min -= 1;
                max += 1;
                return;
            }
            double pad = (max - min) * 0.12;
            min -= pad;
            max += pad;
        }

        /// <summary>
        /// 挑选互不重叠的 X 轴标签点：最多 <paramref name="maxLabels"/> 条、按索引均匀分布且含首尾两份快照；
        /// 逐条按实际摆放位置校验间距，画布放不下时逐级减少条数，仅剩一条时标注最新快照。
        /// </summary>
        public static List<int> PickLabelIndices(IReadOnlyList<double> centers, double canvasWidth,
            double labelWidth = AxisLabelWidth, int maxLabels = MaxAxisLabels)
        {
            List<int> result = [];
            if (centers == null || centers.Count == 0) return result;
            int count = centers.Count;
            if (count == 1)
            {
                result.Add(0);
                return result;
            }
            double width = labelWidth > 0 ? labelWidth : AxisLabelWidth;
            int wanted = Math.Min(Math.Max(1, maxLabels), count);
            while (wanted >= 2)
            {
                List<int> indices = SpreadIndices(count, wanted);
                if (FitsWithoutOverlap(indices, centers, canvasWidth, count, width)) return indices;
                wanted--;
            }
            result.Add(count - 1);
            return result;
        }

        /// <summary>均匀取点：始终含最后一个点，去掉取整造成的重复索引，结果严格递增。</summary>
        private static List<int> SpreadIndices(int count, int wanted)
        {
            int last = count - 1;
            List<int> indices = [];
            for (int t = 0; t < wanted; t++)
            {
                int index = wanted == 1
                    ? last
                    : (int)Math.Round(last * (double)t / (wanted - 1), MidpointRounding.AwayFromZero);
                index = Math.Clamp(index, 0, last);
                if (index == last) break;
                if (indices.Count > 0 && indices[^1] == index) continue;
                indices.Add(index);
            }
            indices.Add(last);
            return indices;
        }

        private static bool FitsWithoutOverlap(List<int> indices, IReadOnlyList<double> centers,
            double canvasWidth, int count, double labelWidth)
        {
            double previous = double.NegativeInfinity;
            for (int t = 0; t < indices.Count; t++)
            {
                double left = LabelLeft(indices[t], count, centers[indices[t]], canvasWidth, labelWidth);
                if (t > 0 && left - previous + 0.001 < labelWidth) return false;
                previous = left;
            }
            return true;
        }

        /// <summary>
        /// 标签左边界：首条贴左、末条贴右，其余按数据点横坐标居中，并始终钳制在画布内，
        /// 因此长姓名/补秒后的时间串也不会被裁掉。位置随数据点单调不减，便于逐条比较间距。
        /// </summary>
        public static double LabelLeft(int index, int count, double center, double canvasWidth,
            double labelWidth = AxisLabelWidth)
        {
            if (count <= 0) return EdgePadding;
            double width = labelWidth > 0 ? labelWidth : AxisLabelWidth;
            double upper = Math.Max(EdgePadding, canvasWidth - width - EdgePadding);
            if (index == 0) return EdgePadding;
            return Math.Min(Math.Max(center - width / 2, EdgePadding), upper);
        }
    }
}
