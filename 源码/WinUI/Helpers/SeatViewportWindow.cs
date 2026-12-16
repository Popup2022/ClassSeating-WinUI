using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 座位图大教室按视口裁剪时使用的纯计算辅助：
    /// 根据滚动偏移、视口尺寸、座位尺寸与额外缓冲，计算需要实际创建的座位视觉行/列范围。
    /// 不依赖 WinUI 控件，便于回归测试边界行为。
    /// </summary>
    public static class SeatViewportWindow
    {
        /// <summary>
        /// 计算一维可见项范围 [start, end)。项占用 [origin + i * (itemSize + gap), +itemSize]。
        /// 视口无效时返回完整范围（安全回退到全量渲染）。
        /// </summary>
        public static bool TryComputeRange(int total, double origin, double itemSize, double gap,
            double viewStart, double viewSize, double overscanPixels,
            out int start, out int end)
        {
            if (total <= 0)
            {
                start = 0;
                end = 0;
                return true;
            }
            if (itemSize <= 0 || double.IsNaN(itemSize) || double.IsInfinity(itemSize)
                || viewSize <= 0 || double.IsNaN(viewSize) || double.IsInfinity(viewSize)
                || double.IsNaN(viewStart) || double.IsInfinity(viewStart)
                || double.IsNaN(origin) || double.IsInfinity(origin)
                || double.IsNaN(gap) || double.IsInfinity(gap))
            {
                start = 0;
                end = total;
                return false;
            }
            if (overscanPixels < 0 || double.IsNaN(overscanPixels) || double.IsInfinity(overscanPixels))
                overscanPixels = 0;

            double step = itemSize + gap;
            double min = viewStart - overscanPixels;
            double max = viewStart + viewSize + overscanPixels;
            double relativeStart = (min - origin) / step;
            double relativeEnd = (max - origin) / step;
            if (double.IsNaN(relativeStart) || double.IsNaN(relativeEnd)) return Fallback(total, out start, out end);

            // floor 起点、ceil 终点后再按实际几何边界夹取一次，避免浮点误差漏掉半个可见座位。
            double startFloor = Math.Floor(relativeStart);
            double endCeil = Math.Ceiling(relativeEnd);
            int rawStart = startFloor <= 0 ? 0 : (startFloor >= total ? total : (int)startFloor);
            int rawEnd = endCeil <= 0 ? 0 : (endCeil >= total ? total : (int)endCeil);
            if (rawStart > total) rawStart = total;
            if (rawEnd > total) rawEnd = total;
            if (rawStart < 0) rawStart = 0;
            if (rawEnd > total) rawEnd = total;
            if (rawEnd < rawStart) rawEnd = rawStart;
            start = rawStart;
            end = rawEnd;
            return true;
        }

        private static bool Fallback(int total, out int start, out int end)
        {
            start = 0;
            end = total;
            return false;
        }
    }
}
