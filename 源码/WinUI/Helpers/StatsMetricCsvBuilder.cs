using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 跨快照指标 CSV 的一条样本：label 为趋势图/最近取值同一份去重标签，
    /// value 为 NaN（或无穷）表示这份快照对该对象没有有效取值。
    /// </summary>
    public readonly struct MetricCsvSample
    {
        public MetricCsvSample(string label, DateTime time, double value)
        {
            Label = label ?? "";
            Time = time;
            Value = value;
        }

        public string Label { get; }
        public DateTime Time { get; }
        public double Value { get; }

        /// <summary>有可复制的数值：与页面“有效样本”计数同一判定，非数值一律留空并标注原因。</summary>
        public bool HasValue => !double.IsNaN(Value) && !double.IsInfinity(Value);
    }

    /// <summary>
    /// 「复制指标数据」的 CSV 正文（纯拼接，不含剪贴板与界面）：口径行 + 每份快照一行。
    /// 快照列沿用趋势图 X 轴、悬停与“最近取值”的去重标签，另给一列序号保留样本顺序，
    /// 避免屏幕写「05-01 12:03:41」而 CSV 只有「#7」，两边对不上还要数圆点。
    /// </summary>
    public static class StatsMetricCsvBuilder
    {
        /// <summary>时间列格式：到分钟即可定位快照，同分钟的多份靠“快照/序号”两列区分。</summary>
        public const string TimeFormat = "yyyy-MM-dd HH:mm";

        public const string HeaderRow = "快照,序号,时间,数值,状态";
        public const string ValidStatus = "有效";
        public const string InvalidStatus = "未入座或停用";

        public static string Build(string metricName, string subjectName, bool needsAnchor,
            string anchorName, IReadOnlyList<MetricCsvSample> samples)
        {
            List<MetricCsvSample> rows = [];
            if (samples != null)
            {
                foreach (MetricCsvSample sample in samples) rows.Add(sample);
            }
            List<double> valid = [];
            foreach (MetricCsvSample row in rows)
            {
                if (row.HasValue) valid.Add(row.Value);
            }

            StringBuilder sb = new();
            sb.Append("指标,").Append(ClipboardText.CsvField(metricName)).Append('\n');
            if (needsAnchor) sb.Append("参照同学,").Append(ClipboardText.CsvField(anchorName)).Append('\n');
            sb.Append("统计对象,").Append(ClipboardText.CsvField(subjectName)).Append('\n');
            sb.Append("有效样本,").Append(valid.Count.ToString(CultureInfo.InvariantCulture))
                .Append(" / ").Append(rows.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
            if (valid.Count > 0)
            {
                double min = valid[0], max = valid[0];
                foreach (double value in valid)
                {
                    if (value < min) min = value;
                    if (value > max) max = value;
                }
                sb.Append("平均,").Append(StatsDisplayFormatter.MetricTwoDecimals(StatsSnapshotMetrics.Mean(valid))).Append('\n');
                sb.Append("中位数,").Append(StatsDisplayFormatter.MetricTwoDecimals(StatsSnapshotMetrics.Median(valid))).Append('\n');
                sb.Append("最低,").Append(StatsDisplayFormatter.MetricTwoDecimals(min)).Append('\n');
                sb.Append("最高,").Append(StatsDisplayFormatter.MetricTwoDecimals(max)).Append('\n');
                sb.Append("变化（最新−最早）,").Append(StatsDisplayFormatter.MetricChange(valid[valid.Count - 1] - valid[0])).Append('\n');
            }
            sb.Append(HeaderRow).Append('\n');
            for (int i = 0; i < rows.Count; i++)
            {
                MetricCsvSample row = rows[i];
                string time = row.Time == DateTime.MinValue ? "" : row.Time.ToString(TimeFormat, CultureInfo.InvariantCulture);
                sb.Append(ClipboardText.CsvField(row.Label)).Append(',')
                    .Append((i + 1).ToString(CultureInfo.InvariantCulture)).Append(',')
                    .Append(ClipboardText.CsvField(time)).Append(',')
                    .Append(StatsDisplayFormatter.MetricValue(row.HasValue ? row.Value : double.NaN)).Append(',')
                    .Append(row.HasValue ? ValidStatus : InvalidStatus)
                    .Append('\n');
            }
            return sb.ToString();
        }
    }
}
