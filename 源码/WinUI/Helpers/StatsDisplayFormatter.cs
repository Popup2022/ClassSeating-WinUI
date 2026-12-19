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

        /// <summary>
        /// 为一组快照生成互不重复的简称，供趋势图 X 轴标签、数据点悬停文案与“最近取值”共用：
        /// 默认沿用 <see cref="SnapshotShortName"/>；同一分钟内有多份快照时，这些条目补到秒，
        /// 仍重复（同一秒或时间完全相同）再追加 <c>#n</c> 兜底，避免出现两个无法区分、读屏也念成一样的标签。
        /// 返回顺序与入参一致；无创建时间的快照本就是唯一的 <c>#n</c>，不参与改名。
        /// </summary>
        public static List<string> SnapshotLabels(IReadOnlyList<SeatingSnapshot> snapshots,
            IReadOnlyList<int> zeroBasedIndexes)
        {
            List<string> labels = [];
            if (snapshots == null || snapshots.Count == 0) return labels;
            bool[] timed = new bool[snapshots.Count];
            string[] baseLabels = new string[snapshots.Count];
            Dictionary<string, int> baseCount = [];
            for (int i = 0; i < snapshots.Count; i++)
            {
                SeatingSnapshot snapshot = snapshots[i];
                timed[i] = snapshot != null && snapshot.CreateTime != DateTime.MinValue;
                baseLabels[i] = SnapshotShortName(snapshot, IndexAt(zeroBasedIndexes, i));
                labels.Add(baseLabels[i]);
                if (!timed[i]) continue;
                baseCount.TryGetValue(baseLabels[i], out int seen);
                baseCount[baseLabels[i]] = seen + 1;
            }
            Dictionary<string, int> secondCount = [];
            for (int i = 0; i < labels.Count; i++)
            {
                if (!timed[i] || baseCount[baseLabels[i]] <= 1) continue;
                labels[i] = snapshots[i].CreateTime.ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
                secondCount.TryGetValue(labels[i], out int seen);
                secondCount[labels[i]] = seen + 1;
            }
            for (int i = 0; i < labels.Count; i++)
            {
                if (!timed[i] || baseCount[baseLabels[i]] <= 1) continue;
                if (secondCount[labels[i]] <= 1) continue;
                labels[i] = labels[i] + " #"
                    + (IndexAt(zeroBasedIndexes, i) + 1).ToString(CultureInfo.InvariantCulture);
            }
            return labels;
        }

        private static int IndexAt(IReadOnlyList<int> indexes, int position)
        {
            if (indexes == null || position >= indexes.Count) return position;
            return Math.Max(0, indexes[position]);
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

        public static string RulePriorityShort(RulePriority priority)
        {
            return priority switch
            {
                RulePriority.Hard => "硬性",
                RulePriority.High => "高",
                RulePriority.Medium => "中",
                _ => "低",
            };
        }

        public static string RulePriorityName(RulePriority priority)
        {
            return priority switch
            {
                RulePriority.Hard => "硬性约束",
                RulePriority.High => "高优先级",
                RulePriority.Medium => "中优先级",
                _ => "低优先级",
            };
        }

        /// <summary>性别比例缺少有效性别数据时的占位说明，区分无人入座与已入座但未填写性别。</summary>
        public static string GenderEmptyMessage(int unknown)
        {
            return unknown > 0
                ? "暂无已填写性别的学生（" + unknown.ToString(CultureInfo.InvariantCulture) + " 人未填写）"
                : "暂无已入座学生";
        }

        /// <summary>性别比例脚注：未填写者不进入比例分母，区分“无人填写”与“部分填写”。</summary>
        public static string GenderScope(int unseated, int unknown, int total)
        {
            string scope = "按已入座学生统计"
                + (unseated > 0 ? "（未入座 " + unseated.ToString(CultureInfo.InvariantCulture) + " 人未计入）" : "");
            if (unknown > 0)
            {
                scope += total > 0
                    ? "；性别比例按已填写性别的 " + total.ToString(CultureInfo.InvariantCulture) + " 人计算"
                    : "；未填写性别 " + unknown.ToString(CultureInfo.InvariantCulture) + " 人未计入比例";
            }
            return scope;
        }

        /// <summary>视力/身高分布脚注：页面脚注与复制报告共用同一口径。</summary>
        public static string DistributionFooter(int unseated, int missing, string missingLabel)
        {
            StringBuilder sb = new();
            sb.Append("按已入座学生统计");
            if (missing > 0)
            {
                sb.Append("，未填写").Append(string.IsNullOrEmpty(missingLabel) ? "" : missingLabel)
                    .Append(' ').Append(missing.ToString(CultureInfo.InvariantCulture)).Append(" 人未计入");
            }
            if (unseated > 0)
                sb.Append("，未入座 ").Append(unseated.ToString(CultureInfo.InvariantCulture)).Append(" 人未计入");
            return sb.ToString();
        }

        /// <summary>跨快照指标单对象“最近取值”表头：未截断时不再显示“最多列出 N 份”。</summary>
        public static string MetricRecentHeader(int validCount, int shownCount)
        {
            int valid = Math.Max(0, validCount);
            int shown = Math.Min(valid, Math.Max(0, shownCount));
            string text = "最近取值（有效 " + valid.ToString(CultureInfo.InvariantCulture) + " 份";
            if (valid > shown)
            {
                text += "，仅列出最近 " + shown.ToString(CultureInfo.InvariantCulture) + " 份，另有 "
                    + (valid - shown).ToString(CultureInfo.InvariantCulture) + " 份更早记录未列出";
            }
            return text + "）：";
        }

        /// <summary>
        /// 跨快照指标对象/参照下拉选项签名：学生 Id/姓名或顺序变化时才重建下拉项，
        /// 避免每次座位变动刷新统计都清空并重建大班级的 ComboBox。
        /// </summary>
        public static string StudentOptionSignature(IReadOnlyList<Student> students)
        {
            if (students == null || students.Count == 0) return "";
            StringBuilder sb = new();
            foreach (Student s in students)
            {
                if (s == null) continue;
                AppendOptionToken(sb, s.Id);
                sb.Append('|');
                AppendOptionToken(sb, s.Name);
                sb.Append(';');
            }
            return sb.ToString();
        }

        private static void AppendOptionToken(StringBuilder sb, string value)
        {
            if (value == null)
            {
                sb.Append("-1");
                return;
            }
            sb.Append(value.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(value);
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
