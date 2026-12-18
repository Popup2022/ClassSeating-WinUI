using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 座位图 PNG 导出的像素预算：同时限制单边尺寸、倍率与总像素，
    /// 避免大教室在 4 倍导出时一次性分配数百 MB 像素/编码缓冲。
    /// </summary>
    public static class ExportBudget
    {
        public const int MaxEdge = 8192;
        public const long MaxPixels = 16_000_000;
        public const double MaxScale = 4.0;

        public static bool TryComputePixels(double logicalWidth, double logicalHeight,
            out int pixelWidth, out int pixelHeight, out string error)
        {
            return TryComputePixels(logicalWidth, logicalHeight,
                out pixelWidth, out pixelHeight, out _, out error);
        }

        /// <summary>
        /// 计算导出像素尺寸；当座位图自然尺寸超过像素预算而被缩小时，
        /// <paramref name="downsampled"/> 为 true，供界面明确提示“已降采样”。
        /// </summary>
        public static bool TryComputePixels(double logicalWidth, double logicalHeight,
            out int pixelWidth, out int pixelHeight, out bool downsampled, out string error)
        {
            pixelWidth = 0;
            pixelHeight = 0;
            downsampled = false;
            error = null;
            if (!double.IsFinite(logicalWidth) || !double.IsFinite(logicalHeight)
                || logicalWidth <= 0 || logicalHeight <= 0)
            {
                error = "座位图尺寸异常";
                return false;
            }
            double longest = Math.Max(logicalWidth, logicalHeight);
            double area = logicalWidth * logicalHeight;
            double scale = Math.Min(MaxScale,
                Math.Min(MaxEdge / longest, Math.Sqrt(MaxPixels / Math.Max(1.0, area))));
            if (!double.IsFinite(scale) || scale <= 0)
            {
                error = "座位图尺寸异常";
                return false;
            }
            pixelWidth = Math.Max(1, (int)Math.Ceiling(logicalWidth * scale));
            pixelHeight = Math.Max(1, (int)Math.Ceiling(logicalHeight * scale));
            if ((long)pixelWidth * pixelHeight > MaxPixels)
            {
                double adjust = Math.Sqrt((double)MaxPixels / ((long)pixelWidth * pixelHeight));
                pixelWidth = Math.Max(1, (int)Math.Floor(pixelWidth * adjust));
                pixelHeight = Math.Max(1, (int)Math.Floor(pixelHeight * adjust));
            }
            if ((long)pixelWidth * pixelHeight > MaxPixels)
            {
                error = "座位图过大，超过导出像素上限";
                return false;
            }
            downsampled = pixelWidth < logicalWidth || pixelHeight < logicalHeight;
            return true;
        }
    }
}
