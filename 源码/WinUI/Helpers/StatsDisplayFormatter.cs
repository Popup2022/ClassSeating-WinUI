using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ClassSeating.Models;
using ClassSeating.WinUI.Services;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 统计页展示、复制文本与指标 CSV 共用的数值/文案格式化：
    /// 整数百分比采用四舍五入（远离零），平均值与差值保持固定小数位，缺少数据时返回空串/占位而非 NaN。
    /// </summary>
    public static class StatsDisplayFormatter
    {
        public static string Percent(int part, int total)
        {
            if (total <= 0) return "0%";
            double value = Math.Max(0, part) * 100.0 / total;
            return Math.Round(value, MidpointRounding.AwayFromZero)
                .ToString("0", CultureInfo.InvariantCulture) + "%";
        }

        /// <summary>硬/软约束计数口径：没有对应约束时显示“无”，避免出现 0/0 与“无”混用。</summary>
        public static string ConstraintCount(int satisfied, int total)
        {
            if (total <= 0) return "无";
            return Math.Max(0, satisfied).ToString(CultureInfo.InvariantCulture) + " / "
                + total.ToString(CultureInfo.InvariantCulture);
        }

        /// <summary>快照简称：有创建时间时显示 MM-dd HH:mm，否则按样本序号回退为 #1、#2…。</summary>
        public static string SnapshotShortName(SeatingSnapshot snapshot, int zeroBasedIndex)
        {
            if (snapshot == null || snapshot.CreateTime == DateTime.MinValue)
                return "#" + (Math.Max(0, zeroBasedIndex) + 1).ToString(CultureInfo.InvariantCulture);
            return snapshot.CreateTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        public static string AxisTick(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "";
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>跨快照指标原始取值（图表悬停/明细/CSV）统一保留最多两位小数。</summary>
        public static string MetricValue(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "";
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        public static string MetricTwoDecimals(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "";
            return value.ToString("0.00", CultureInfo.InvariantCulture);
        }

        /// <summary>带符号变化值；接近 0 时归一为 0.00，避免输出 -0.00。</summary>
        public static string MetricChange(double value)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return "";
            if (Math.Abs(value) < 0.005) value = 0;
            return value.ToString("+0.00;-0.00;0.00", CultureInfo.InvariantCulture);
        }

        public static string FairnessRow(double avgRow)
        {
            return avgRow.ToString("0.0", CultureInfo.InvariantCulture);
        }

        public static string FairnessValue(StudentFairness f)
        {
            if (f == null) return "";
            if (f.Samples == 0)
            {
                return f.AvgRow > 0
                    ? "无历史样本 · 当前第 " + FairnessRow(f.AvgRow) + " 排"
                    : "无历史样本";
            }
            string value = "前 " + f.FrontCount + " · 后 " + f.BackCount
                + " · 均第 " + FairnessRow(f.AvgRow) + " 排";
            if (f.DeskmateRepeatCount > 0) value += " · 同桌重复 " + f.DeskmateRepeatCount;
            if (f.SeatRepeatCount > 0) value += " · 同座重复 " + f.SeatRepeatCount;
            if (f.ConsecutiveFront > 0) value += " · 连续前排 " + f.ConsecutiveFront + " 轮（含当前）";
            if (f.ConsecutiveBack > 0) value += " · 连续后排 " + f.ConsecutiveBack + " 轮（含当前）";
            return value;
        }

        public static string FairnessTooltip(StudentFairness f)
        {
            if (f == null) return "";
            if (f.Samples == 0)
            {
                return f.AvgRow > 0
                    ? "无历史样本；当前第 " + FairnessRow(f.AvgRow) + " 排"
                    : "无历史样本";
            }
            StringBuilder sb = new();
            sb.Append("历史样本 ").Append(f.Samples).Append(" 份")
                .Append(" · 前 ").Append(f.FrontCount).Append(" 次")
                .Append(" · 后 ").Append(f.BackCount).Append(" 次")
                .Append(" · 平均第 ").Append(FairnessRow(f.AvgRow)).Append(" 排");
            if (f.DeskmateRepeatCount > 0) sb.Append(" · 同桌重复 ").Append(f.DeskmateRepeatCount).Append(" 次");
            if (f.SeatRepeatCount > 0) sb.Append(" · 同座重复 ").Append(f.SeatRepeatCount).Append(" 次");
            if (f.ConsecutiveFront > 0) sb.Append(" · 当前连续前排 ").Append(f.ConsecutiveFront).Append(" 轮（含当前）");
            if (f.ConsecutiveBack > 0) sb.Append(" · 当前连续后排 ").Append(f.ConsecutiveBack).Append(" 轮（含当前）");
            return sb.ToString();
        }

        public static string FairnessReportLine(StudentFairness f)
        {
            if (f == null) return "";
            if (f.Samples == 0)
            {
                return (f.Name ?? "") + "：无历史样本" + (f.AvgRow > 0
                    ? "，当前第 " + FairnessRow(f.AvgRow) + " 排"
                    : "");
            }
            StringBuilder sb = new();
            sb.Append(f.Name).Append("：前 ").Append(f.FrontCount).Append(" 次，后 ")
                .Append(f.BackCount).Append(" 次，平均第 ")
                .Append(FairnessRow(f.AvgRow)).Append(" 排");
            if (f.DeskmateRepeatCount > 0) sb.Append("，同桌重复 ").Append(f.DeskmateRepeatCount).Append(" 次");
            if (f.SeatRepeatCount > 0) sb.Append("，同座重复 ").Append(f.SeatRepeatCount).Append(" 次");
            if (f.ConsecutiveFront > 0) sb.Append("，当前连续前排 ").Append(f.ConsecutiveFront).Append(" 轮（含当前）");
            if (f.ConsecutiveBack > 0) sb.Append("，当前连续后排 ").Append(f.ConsecutiveBack).Append(" 轮（含当前）");
            return sb.ToString();
        }
    }
}
