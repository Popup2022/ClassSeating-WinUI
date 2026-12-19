using System;
using System.Globalization;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 系统打印（预览与实际输出）和可打印座位表网页共用的分页规则：
    /// 按垂直方向的排（东/西向为列）每页最多 10 行切分，保证两端的页数、切片、
    /// 标题回退与页码文案一致，避免大教室在某一端漏座、重座或页数不同。
    /// </summary>
    public static class SeatingPrintLayout
    {
        public const int LinesPerPage = 10;
        public const string UntitledClassName = "未命名班级";
        public const string PrintTimeLabel = "打印时间";
        public const string ExportTimeLabel = "导出时间";

        public static string DisplayClassName(string name)
        {
            return string.IsNullOrEmpty(name) ? UntitledClassName : name;
        }

        public static string TitleText(string name)
        {
            return DisplayClassName(name) + " · 座位表";
        }

        public static bool IsTransposed(ClassroomDirection direction)
        {
            return direction == ClassroomDirection.East || direction == ClassroomDirection.West;
        }

        public static int GetOrthoTotal(Classroom room)
        {
            if (room == null) return 0;
            int total = IsTransposed(room.Direction) ? room.Columns : room.Rows;
            return Math.Max(0, total);
        }

        public static int GetPageCount(Classroom room)
        {
            int total = GetOrthoTotal(room);
            return Math.Max(1, (total + LinesPerPage - 1) / LinesPerPage);
        }

        public static void GetPageSlice(Classroom room, int pageIndex, out int start, out int count)
        {
            int total = GetOrthoTotal(room);
            int safePage = Math.Max(0, pageIndex);
            start = safePage * LinesPerPage;
            count = start >= total ? 0 : Math.Min(LinesPerPage, total - start);
        }

        public static string PageLabel(int pageIndex, int pageCount)
        {
            int safeCount = Math.Max(1, pageCount);
            int safePage = Math.Max(0, Math.Min(pageIndex, safeCount - 1));
            return "第 " + (safePage + 1).ToString(CultureInfo.InvariantCulture) + " / "
                + safeCount.ToString(CultureInfo.InvariantCulture) + " 页";
        }

        public static string FooterText(int pageIndex, int pageCount, string timeLabel, DateTime time)
        {
            return PageLabel(pageIndex, pageCount) + " · " + (timeLabel ?? "") + " "
                + time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        public static int GetPodiumColumns(Classroom room)
        {
            if (room == null || room.Columns <= 0) return 0;
            int axis = room.Columns;
            int podium = room.PodiumWidth;
            if (podium <= 0) podium = (int)Math.Ceiling(axis * 0.6);
            return Math.Max(1, Math.Min(podium, axis));
        }

        /// <summary>
        /// 东/西向旋转后讲台沿垂直方向（列轴）居中；分页只渲染与当前切片相交的部分。
        /// 返回相对本页座位网格顶部的偏移与高度（像素）。
        /// </summary>
        public static bool TryGetVerticalPodiumSegment(Classroom room, int sliceStart, int sliceCount,
            double cellStep, double gap, out double localTop, out double localHeight)
        {
            localTop = 0;
            localHeight = 0;
            if (room == null || !IsTransposed(room.Direction) || room.Columns <= 0
                || sliceCount <= 0 || !double.IsFinite(cellStep) || cellStep <= 0
                || !double.IsFinite(gap) || gap < 0)
                return false;
            int podiumCols = GetPodiumColumns(room);
            if (podiumCols <= 0) return false;
            // 与座位图横向讲台共用长度/居中公式，避免两端把讲台画成不同长度或不同起点。
            double fullTop = SeatChartGeometry.PodiumAxisOffset(room.Columns, podiumCols, cellStep);
            double podiumHeight = SeatChartGeometry.PodiumLength(podiumCols, cellStep, gap);
            double sliceTop = sliceStart * cellStep;
            double sliceHeight = sliceCount * cellStep - gap;
            if (podiumHeight <= 0 || sliceHeight <= 0) return false;
            double overlapTop = Math.Max(fullTop, sliceTop);
            double overlapBottom = Math.Min(fullTop + podiumHeight, sliceTop + sliceHeight);
            if (overlapBottom <= overlapTop) return false;
            localTop = overlapTop - sliceTop;
            localHeight = overlapBottom - overlapTop;
            return true;
        }
    }
}
