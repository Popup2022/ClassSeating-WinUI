using System;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 座位图网格几何（纯函数，不依赖 WinUI 控件）：
    /// 四种讲台方向下的“行列↔视觉位置”映射、画布留白、自动缩放后的座位尺寸与讲台长度/居中偏移。
    /// 座位图控件、教室布局预览与规则页“从座位图选择”共用同一套映射，避免某一端把第 1 排画到讲台对面；
    /// 横向/纵向留白直接由画布几何推导，避免自动缩放按错误留白算出座位宽度后多出一条本不该有的滚动条。
    /// </summary>
    public static class SeatChartGeometry
    {
        /// <summary>关闭自动缩放时使用的座位卡片尺寸。</summary>
        public const double DefaultSeatWidth = 84;
        public const double DefaultSeatHeight = 48;

        /// <summary>座位之间的水平/垂直间距（过道与排间距）。</summary>
        public const double Gap = 8;

        /// <summary>讲台厚度（北/南向为高度，东/西向为宽度）。</summary>
        public const double PodiumThickness = 34;

        /// <summary>
        /// 横向留白额外余量：竖向滚动条出现后视口会变窄，按一条滚动条的宽度预留。
        /// 四种方向共用同一余量，避免某一方向算出的座位过宽而必然出现横向滚动条。
        /// </summary>
        public const double ScrollBarAllowance = 28;

        /// <summary>自动缩放允许的座位宽度下限（设置项再小也不低于此值）。</summary>
        public const double MinSeatWidthFloor = 36;

        /// <summary>可用宽度下限：窗口极窄时也不把座位压到不可读。</summary>
        public const double MinAvailableWidth = 240;

        /// <summary>按 84:48 比例换算出的高度上下限。</summary>
        public const double SeatHeightCap = 80;
        public const double SeatHeightFloorAfterWidth = 38;
        public const double SeatHeightFloorAfterHeight = 30;

        /// <summary>东/西向把行列轴转置（排号在上方/列号在侧边）。</summary>
        public static bool IsTransposed(ClassroomDirection direction)
        {
            return direction == ClassroomDirection.East || direction == ClassroomDirection.West;
        }

        /// <summary>
        /// 四个方向的画布留白：(网格左边距, 网格顶边距, 网格右边距, 网格下边距)。
        /// 讲台占用的一侧把讲台厚度与间隙算进边距里，东向讲台在右、西向讲台在左。
        /// </summary>
        private static (double Left, double Top, double Right, double Bottom) Margins(ClassroomDirection direction)
        {
            switch (direction)
            {
                case ClassroomDirection.South:
                    // 顶部只留列号以外的空隙，底部要放下列号与讲台。
                    return (44, 8, 16, 60 + PodiumThickness + 16);
                case ClassroomDirection.East:
                    // 左侧留给列号，右侧是讲台间隙 + 讲台 + 边距。
                    return (34, 28, 14 + PodiumThickness + 16, 26);
                case ClassroomDirection.West:
                    // 讲台在左：先让出讲台厚度与间隙，列号放在网格右侧。
                    return (PodiumThickness + 26, 28, 36, 26);
                default:
                    // 北向：顶部要放下讲台与排号。
                    return (44, 68, 16, 20);
            }
        }

        /// <summary>座位网格左上角在画布内的坐标。</summary>
        public static double GridLeft(ClassroomDirection direction)
        {
            return Margins(direction).Left;
        }

        /// <summary>座位网格顶边在画布内的坐标（悬停详情卡不得越过）。</summary>
        public static double GridTop(ClassroomDirection direction)
        {
            return Margins(direction).Top;
        }

        /// <summary>横向需要扣除的留白（含一条竖向滚动条的余量）。</summary>
        public static double HorizontalChrome(ClassroomDirection direction)
        {
            (double left, double top, double right, double bottom) = Margins(direction);
            return left + right + ScrollBarAllowance;
        }

        /// <summary>纵向需要扣除的留白（排数收敛时按此计算可见高度）。</summary>
        public static double VerticalChrome(ClassroomDirection direction)
        {
            (double left, double top, double right, double bottom) = Margins(direction);
            return top + bottom;
        }

        /// <summary>由网格尺寸推导网格位置与画布尺寸。</summary>
        public static void GetGridBox(ClassroomDirection direction, double gridWidth, double gridHeight,
            out double gridLeft, out double gridTop, out double canvasWidth, out double canvasHeight)
        {
            (double left, double top, double right, double bottom) = Margins(direction);
            gridLeft = left;
            gridTop = top;
            canvasWidth = left + gridWidth + right;
            canvasHeight = top + gridHeight + bottom;
        }

        /// <summary>
        /// 座位数据坐标 (row, column) → 画布视觉位置 (vcol, vrow)。
        /// 第 1 排（row=0）始终紧邻讲台：北向在最上、南向在最下、东向在最右、西向在最左。
        /// </summary>
        public static void GetVisualPos(int row, int column, ClassroomDirection direction, int rows,
            out int vcol, out int vrow)
        {
            switch (direction)
            {
                case ClassroomDirection.South:
                    vcol = column;
                    vrow = rows - 1 - row;
                    break;
                case ClassroomDirection.East:
                    vcol = rows - 1 - row;
                    vrow = column;
                    break;
                case ClassroomDirection.West:
                    vcol = row;
                    vrow = column;
                    break;
                default:
                    vcol = column;
                    vrow = row;
                    break;
            }
        }

        /// <summary>视觉位置 → 座位数据坐标，与 GetVisualPos 互为逆运算。</summary>
        public static void VisualToSeat(ClassroomDirection direction, int rows, int vrow, int vcol,
            out int row, out int column)
        {
            switch (direction)
            {
                case ClassroomDirection.South:
                    row = rows - 1 - vrow;
                    column = vcol;
                    break;
                case ClassroomDirection.East:
                    row = rows - 1 - vcol;
                    column = vrow;
                    break;
                case ClassroomDirection.West:
                    row = vcol;
                    column = vrow;
                    break;
                default:
                    row = vrow;
                    column = vcol;
                    break;
            }
        }

        /// <summary>
        /// 方向键沿视觉方向找下一个可聚焦的格子：跳过中途不能聚焦的格子（如已停用的座位），
        /// 一路走到边界仍没有可聚焦格子时返回 false，调用方保持当前焦点不动。
        /// 座位图与教室布局预览共用此走位口径，避免某个方向上只要有一格停用了方向键就彻底卡住。
        /// </summary>
        public static bool NextFocusableVisualCell(int vrow, int vcol, int dRow, int dCol,
            int maxVRow, int maxVCol, Func<int, int, bool> isFocusable, out int targetRow, out int targetCol)
        {
            targetRow = vrow;
            targetCol = vcol;
            if (dRow == 0 && dCol == 0) return false;
            if (maxVRow < 0 || maxVCol < 0) return false;
            int row = vrow + dRow;
            int col = vcol + dCol;
            while (row >= 0 && row <= maxVRow && col >= 0 && col <= maxVCol)
            {
                bool focusable = true;
                if (isFocusable != null)
                {
                    try { focusable = isFocusable(row, col); }
                    catch { focusable = true; }
                }
                if (focusable)
                {
                    targetRow = row;
                    targetCol = col;
                    return true;
                }
                row += dRow;
                col += dCol;
            }
            return false;
        }

        /// <summary>座位网格总宽/总高（含间隙）。</summary>
        public static double GridExtent(int count, double cellSize, double gap)
        {
            if (count <= 0) return 0;
            return count * cellSize + (count - 1) * gap;
        }

        /// <summary>
        /// 讲台沿网格轴的跨度。与打印/可打印网页的竖向讲台共用同一公式：
        /// podiumCols 个格位（含 podiumCols-1 个间隙）。
        /// </summary>
        public static double PodiumLength(int podiumCols, double cellStep, double gap)
        {
            if (podiumCols <= 0) return 0;
            return podiumCols * cellStep - gap;
        }

        /// <summary>讲台在网格轴上的居中偏移（相对网格起点）。</summary>
        public static double PodiumAxisOffset(int axisCells, int podiumCols, double cellStep)
        {
            if (axisCells <= 0 || podiumCols <= 0) return 0;
            return (axisCells - podiumCols) / 2.0 * cellStep;
        }

        /// <summary>
        /// 按视口尺寸计算自动缩放后的座位卡片尺寸；关闭自动缩放或没有可排的列时返回默认尺寸。
        /// 宽度先按可用宽度收敛，再按可用高度收敛（默认窗口下尽量完整显示所有排）。
        /// </summary>
        public static void FitSeatSize(bool autoZoom, ClassroomDirection direction, int gridCols, int gridRows,
            double viewportWidth, double viewportHeight, int minSeatWidth, int maxSeatWidth,
            out double seatW, out double seatH)
        {
            seatW = DefaultSeatWidth;
            seatH = DefaultSeatHeight;
            if (!autoZoom || gridCols <= 0) return;

            double width = Sanitize(viewportWidth);
            if (width > 0)
            {
                double available = Math.Max(MinAvailableWidth, width - HorizontalChrome(direction));
                double fit = (available - (gridCols - 1) * Gap) / gridCols;
                double min = Math.Max(MinSeatWidthFloor, minSeatWidth);
                double max = Math.Max(min, maxSeatWidth);
                seatW = Math.Max(min, Math.Min(max, fit));
                seatH = Math.Max(SeatHeightFloorAfterWidth,
                    Math.Min(SeatHeightCap, seatW * DefaultSeatHeight / DefaultSeatWidth));
            }

            double height = Sanitize(viewportHeight);
            if (height > 0 && gridRows > 0)
            {
                double fitH = (height - VerticalChrome(direction) - (gridRows - 1) * Gap) / gridRows;
                if (fitH > 0)
                {
                    double fitWByHeight = fitH * DefaultSeatWidth / DefaultSeatHeight;
                    seatW = Math.Min(seatW, fitWByHeight);
                    seatW = Math.Max(Math.Max(MinSeatWidthFloor, minSeatWidth), seatW);
                    seatH = Math.Max(SeatHeightFloorAfterHeight,
                        Math.Min(SeatHeightCap, seatW * DefaultSeatHeight / DefaultSeatWidth));
                }
            }
        }

        private static double Sanitize(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value) ? 0 : value;
        }
    }
}
