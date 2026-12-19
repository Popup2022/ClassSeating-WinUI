using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 排座报告：HTML（可打印）与纯文本摘要。
    /// </summary>
    public static class SeatingReportHtml
    {
        /// <summary>导出报告与排座报告对话框共用的“字段缺失自动跳过”说明，避免 HTML/纯文本/对话框措辞不一致。</summary>
        public const string SkipStatsHint = "以下学生因关键字段未填或缺省值，已自动跳过对应规则约束，自由排座：";

        /// <summary>导出报告与排座报告对话框共用的历史快照使用说明。</summary>
        public static string HistoryUsageText(bool hasHistorySnapshots, bool usedHistory)
        {
            if (usedHistory) return "已参考历史快照";
            if (!hasHistorySnapshots) return "未使用（无可用历史快照）";
            return "未使用（没有启用历史对比类规则）";
        }

        /// <summary>违规座位列表最多展开的座位数，超出时汇总为“等 N 处”；对话框与导出报告共用同一数量。</summary>
        public const int SeatListLimit = 12;

        public static string BuildHtml(SeatingResult result, ClassGroup cls, List<string> diagnosis)
        {
            StringBuilder sb = new();
            sb.AppendLine("<!DOCTYPE html><html lang=\"zh-CN\"><head><meta charset=\"utf-8\">");
            sb.AppendLine("<title>排座报告</title><style>");
            sb.AppendLine("body{font-family:'Microsoft YaHei',sans-serif;margin:24px;color:#222;}");
            sb.AppendLine("h1{font-size:22px;margin:0 0 4px;}h2{font-size:16px;margin:22px 0 8px;}");
            sb.AppendLine(".muted{color:#666;font-size:12px;}");
            sb.AppendLine(".cards{display:flex;gap:10px;flex-wrap:wrap;margin-top:10px;}");
            sb.AppendLine(".card{border:1px solid #ddd;border-radius:8px;padding:8px 14px;min-width:110px;}");
            sb.AppendLine(".card b{display:block;font-size:20px;margin-top:2px;}");
            sb.AppendLine("table{border-collapse:collapse;width:100%;font-size:13px;}");
            sb.AppendLine("th,td{border:1px solid #ddd;padding:5px 8px;text-align:left;vertical-align:top;}");
            sb.AppendLine("th{background:#f5f5f5;}");
            sb.AppendLine(".hard{color:#b3261e;font-weight:bold;}.soft{color:#666;}");
            sb.AppendLine(".diag{background:#fff8e1;border:1px solid #f0d58c;border-radius:6px;padding:8px 12px;}");
            sb.AppendLine(".seat{border:1px solid #bbb;border-radius:6px;padding:6px;min-width:74px;text-align:center;font-size:12px;}");
            sb.AppendLine(".seat.red{border:2px solid #c62828;background:#fdecea;}");
            sb.AppendLine(".seat.empty{color:#999;}");
            sb.AppendLine(".seat.inactive{background:#eee;color:#aaa;}");
            sb.AppendLine(".podium{background:#3b6ea5;color:#fff;text-align:center;border-radius:6px;padding:6px;margin-bottom:8px;font-size:13px;}");
            sb.AppendLine(".podium.side{writing-mode:vertical-rl;height:100%;margin:0 8px;padding:12px 6px;}");
            sb.AppendLine(".map td{border:0;padding:3px;}");
            sb.AppendLine(".map{width:auto;}");
            sb.AppendLine("thead{display:table-header-group;}");
            sb.AppendLine("tr{page-break-inside:avoid;break-inside:avoid;}");
            sb.AppendLine("@media print{@page{margin:12mm;}body{margin:0;}");
            sb.AppendLine("h1{font-size:20px;}h2{font-size:14px;page-break-after:avoid;break-after:avoid;}");
            sb.AppendLine(".cards{gap:6px;}table{font-size:12px;}th,td{padding:4px 6px;}");
            sb.AppendLine(".seat{min-width:0;padding:4px;font-size:11px;}}");
            sb.AppendLine("</style></head><body>");

            string className = cls == null || string.IsNullOrEmpty(cls.Name) ? "未命名班级" : cls.Name;
            sb.AppendLine("<h1>排座报告 · " + Enc(className) + "</h1>");
            string statusText;
            if (result.HardConstraintsTotal <= 0) statusText = "当前没有配置硬约束";
            else statusText = result.IsSuccess ? "全部硬约束已满足" : "存在未满足的硬约束";
            sb.AppendLine("<div class=\"muted\">生成时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
                + " · " + Enc(statusText) + "</div>");
            if (!string.IsNullOrEmpty(result.Message))
                sb.AppendLine("<div class=\"muted\">" + Enc(result.Message) + "</div>");
            sb.AppendLine("<div class=\"muted\">历史对比：" + Enc(HistoryUsageText(result.HasHistorySnapshots, result.UsedHistory)) + "</div>");

            sb.AppendLine("<div class=\"cards\">");
            Card(sb, "满意度", result.GetSatisfactionPercentage().ToString("0.0", CultureInfo.InvariantCulture) + "%");
            Card(sb, "硬约束", StatsDisplayFormatter.ConstraintCount(result.HardConstraintsSatisfied, result.HardConstraintsTotal));
            Card(sb, "软约束", StatsDisplayFormatter.ConstraintCount(result.SoftConstraintsSatisfied, result.SoftConstraintsTotal));
            Card(sb, "总罚分", result.TotalScore.ToString(CultureInfo.InvariantCulture));
            Card(sb, "耗时", ResultComparisonFormatter.FormatElapsed(result.ElapsedMilliseconds));
            Card(sb, "迭代", result.Iterations.ToString(CultureInfo.InvariantCulture));
            Card(sb, "停止原因", result.GetStopReasonText());
            Card(sb, "随机种子", ResultComparisonFormatter.FormatSeed(result.Seed));
            sb.AppendLine("</div>");

            if (diagnosis != null && diagnosis.Count > 0)
            {
                sb.AppendLine("<h2>诊断</h2><div class=\"diag\"><ul>");
                foreach (string item in diagnosis) sb.AppendLine("<li>" + Enc(item) + "</li>");
                sb.AppendLine("</ul></div>");
            }

            List<RuleAnalysis> graded = [];
            if (result.RuleAnalyses != null)
                foreach (RuleAnalysis analysis in result.RuleAnalyses)
                    if (analysis != null && analysis.IsGraded) graded.Add(analysis);
            if (graded.Count > 0)
            {
                sb.AppendLine("<h2>宽泛规则满足程度</h2>");
                sb.AppendLine("<table><thead><tr><th>规则</th><th>满足程度</th><th>量化指标</th><th>分析</th></tr></thead><tbody>");
                foreach (RuleAnalysis analysis in graded)
                {
                    sb.AppendLine("<tr><td>" + Enc(analysis.Description) + "</td><td>"
                        + analysis.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%</td><td>"
                        + Enc(analysis.GetMetricText()) + "</td><td>"
                        + Enc(analysis.Explanation ?? "") + "</td></tr>");
                }
                sb.AppendLine("</tbody></table>");
            }

            List<RuleViolation> violations = OrderedViolations(result);
            sb.AppendLine("<h2>未满足的规则（" + violations.Count + "）</h2>");
            if (violations.Count == 0)
            {
                sb.AppendLine("<p class=\"muted\">没有未满足的规则。</p>");
            }
            else
            {
                sb.AppendLine("<table><thead><tr><th>级别</th><th>规则</th><th>罚分</th><th>满足程度</th><th>涉及座位</th><th>说明</th></tr></thead><tbody>");
                foreach (RuleViolation v in violations)
                {
                    sb.AppendLine("<tr><td class=\"" + (v.IsHard ? "hard" : "soft") + "\">"
                        + (v.IsHard ? "硬" : "软") + "</td><td>" + Enc(v.Description) + "</td><td>"
                        + v.Penalty.ToString("0", CultureInfo.InvariantCulture) + "</td><td>"
                        + v.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%</td><td>"
                        + Enc(DescribeSeats(v, cls)) + "</td><td>" + Enc(v.Reason ?? "") + "</td></tr>");
                }
                sb.AppendLine("</tbody></table>");
            }

            if (result.PreflightMessages != null && result.PreflightMessages.Count > 0)
            {
                sb.AppendLine("<h2>预检提示</h2><ul>");
                foreach (string item in result.PreflightMessages) sb.AppendLine("<li>" + Enc(item) + "</li>");
                sb.AppendLine("</ul>");
            }

            if (result.SkipStats != null && result.SkipStats.Count > 0)
            {
                sb.AppendLine("<h2>字段缺失（自动跳过）</h2><ul>");
                sb.AppendLine("<li class=\"hint\">" + Enc(SkipStatsHint) + "</li>");
                foreach (var kv in result.SkipStats)
                    sb.AppendLine("<li>" + Enc(kv.Key) + "：跳过 " + kv.Value + " 名学生</li>");
                sb.AppendLine("</ul>");
            }

            AppendSeatMap(sb, cls, violations);
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }

        public static string BuildPlainText(SeatingResult result, ClassGroup cls,
            List<string> diagnosis)
        {
            StringBuilder sb = new();
            sb.AppendLine("排座报告 · " + (cls == null || string.IsNullOrEmpty(cls.Name) ? "未命名班级" : cls.Name));
            sb.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            sb.AppendLine(result.GetSummary());
            sb.AppendLine(result.Message ?? "");
            sb.AppendLine("停止原因：" + result.GetStopReasonText());
            sb.AppendLine("随机种子：" + ResultComparisonFormatter.FormatSeed(result.Seed));
            sb.AppendLine("历史对比：" + HistoryUsageText(result.HasHistorySnapshots, result.UsedHistory));

            if (diagnosis != null && diagnosis.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【诊断】");
                foreach (string item in diagnosis) sb.AppendLine("· " + item);
            }

            if (result.RuleAnalyses != null)
            {
                List<RuleAnalysis> graded = [];
                foreach (RuleAnalysis analysis in result.RuleAnalyses)
                    if (analysis != null && analysis.IsGraded) graded.Add(analysis);
                if (graded.Count > 0)
                {
                    sb.AppendLine();
                    sb.AppendLine("【宽泛规则满足程度】");
                    foreach (RuleAnalysis analysis in graded)
                    {
                        sb.AppendLine("- " + analysis.Description + "：满足程度 "
                            + analysis.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%"
                            + (string.IsNullOrEmpty(analysis.GetMetricText())
                                ? "" : "（" + analysis.GetMetricText() + "）"));
                        if (!string.IsNullOrEmpty(analysis.Explanation))
                            sb.AppendLine("  分析：" + analysis.Explanation);
                    }
                }
            }

            List<RuleViolation> violations = OrderedViolations(result);
            sb.AppendLine();
            sb.AppendLine("【未满足的规则 " + violations.Count + " 条】");
            foreach (RuleViolation v in violations)
            {
                sb.AppendLine("- " + (v.IsHard ? "[硬] " : "[软] ") + v.Description
                    + "（罚分 " + v.Penalty.ToString("0", CultureInfo.InvariantCulture) + "，满足程度 "
                    + v.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%）");
                if (!string.IsNullOrEmpty(v.Reason)) sb.AppendLine("  原因：" + v.Reason);
                string seats = DescribeSeats(v, cls);
                if (!string.IsNullOrEmpty(seats)) sb.AppendLine("  座位：" + seats);
            }

            if (result.PreflightMessages != null && result.PreflightMessages.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【预检提示】");
                foreach (string item in result.PreflightMessages) sb.AppendLine("· " + item);
            }

            if (result.SkipStats != null && result.SkipStats.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("【字段缺失（自动跳过）】");
                sb.AppendLine(SkipStatsHint);
                foreach (var kv in result.SkipStats)
                    sb.AppendLine("· " + kv.Key + "：跳过 " + kv.Value + " 名学生");
            }
            return sb.ToString();
        }

        public static List<RuleViolation> OrderedViolations(SeatingResult result)
        {
            List<RuleViolation> list = [];
            if (result.Violations != null)
                foreach (RuleViolation v in result.Violations)
                    if (v != null) list.Add(v);
            list.Sort((RuleViolation a, RuleViolation b) =>
            {
                if (a.IsHard != b.IsHard) return a.IsHard ? -1 : 1;
                return b.Penalty.CompareTo(a.Penalty);
            });
            return list;
        }

        private static void Card(StringBuilder sb, string label, string value)
        {
            sb.AppendLine("<div class=\"card\">" + Enc(label) + "<b>" + Enc(value) + "</b></div>");
        }

        public static string DescribeSeats(RuleViolation v, ClassGroup cls)
        {
            return DescribeSeats(v, cls, SeatListLimit);
        }

        /// <summary>违规座位列表文案：最多展开 limit 个座位，其余以“等 N 处”保留总数（HTML、纯文本与报告对话框共用）。</summary>
        public static string DescribeSeats(RuleViolation v, ClassGroup cls, int limit)
        {
            if (v?.Seats == null || v.Seats.Count == 0) return "";
            int cap = Math.Max(1, limit);
            StringBuilder sb = new();
            int shown = 0;
            foreach (SeatRef seat in v.Seats)
            {
                if (shown > 0) sb.Append("、");
                sb.Append("第" + (seat.Row + 1) + "排第" + (seat.Column + 1) + "列");
                string name = FindName(cls, seat.StudentId);
                if (!string.IsNullOrEmpty(name)) sb.Append("(" + name + ")");
                if (++shown >= cap) break;
            }
            if (v.Seats.Count > shown) sb.Append(" 等 " + v.Seats.Count + " 处");
            return sb.ToString();
        }

        private static string FindName(ClassGroup cls, string id)
        {
            if (cls == null || string.IsNullOrEmpty(id)) return "";
            foreach (Student s in cls.Students)
                if (s != null && s.Id == id) return s.Name;
            return "";
        }

        private static void AppendSeatMap(StringBuilder sb, ClassGroup cls,
            List<RuleViolation> violations)
        {
            if (cls == null || cls.Classroom == null) return;
            Classroom room = cls.Classroom;
            HashSet<long> red = [];
            foreach (RuleViolation v in violations)
            {
                if (v.Seats == null) continue;
                foreach (SeatRef seat in v.Seats) red.Add((long)seat.Row * 1000 + seat.Column);
            }

            // 讲台方向必须与教室设置一致，不能四种方向都画在顶部；
            // 东/西向与座位图、可打印网页一样转置整张座位表（第 1 排仍紧邻讲台侧）。
            bool podiumTop = room.Direction == ClassroomDirection.North;
            bool podiumBottom = room.Direction == ClassroomDirection.South;
            bool podiumLeft = room.Direction == ClassroomDirection.West;
            bool podiumRight = room.Direction == ClassroomDirection.East;
            bool transposed = podiumLeft || podiumRight;
            int columns = Math.Max(1, room.Columns);
            int rows = Math.Max(1, room.Rows);
            int visualRows = transposed ? columns : rows;
            int visualCols = transposed ? rows : columns;
            int span = visualCols + (transposed ? 1 : 0);

            sb.AppendLine("<h2>座位图（红框为违规座位）</h2>");
            sb.AppendLine("<table class=\"map\">");
            if (podiumTop) AppendPodiumRow(sb, span);
            for (int vr = 0; vr < visualRows; vr++)
            {
                sb.AppendLine("<tr>");
                if (podiumLeft && vr == 0)
                    sb.AppendLine("<td rowspan=\"" + visualRows + "\"><div class=\"podium side\">讲 台</div></td>");
                for (int vc = 0; vc < visualCols; vc++)
                {
                    int r;
                    int c;
                    switch (room.Direction)
                    {
                        case ClassroomDirection.South:
                            r = rows - 1 - vr; c = vc; break;
                        case ClassroomDirection.East:
                            r = rows - 1 - vc; c = vr; break;
                        case ClassroomDirection.West:
                            r = vc; c = vr; break;
                        default:
                            r = vr; c = vc; break;
                    }
                    Seat seat = room.Seats != null && r >= 0 && r < room.Seats.GetLength(0)
                        && c >= 0 && c < room.Seats.GetLength(1) ? room.Seats[r, c] : null;
                    string css = "seat";
                    if (seat == null || !seat.IsActive) css += " inactive";
                    else if (seat.Student == null) css += " empty";
                    if (red.Contains((long)r * 1000 + c)) css += " red";
                    string text;
                    if (seat == null) text = "—";
                    else if (seat.Student != null)
                        // 停用座位上若仍留有学生（历史/异常数据），报告必须与 CSV/统计一样显示学生，不能吞掉。
                        text = seat.IsActive ? seat.Student.Name : seat.Student.Name + "（已停用）";
                    else
                        text = seat.IsActive ? "空" : "—";
                    sb.AppendLine("<td><div class=\"" + css + "\">"
                        + (r + 1) + "排" + (c + 1) + "列<br>" + Enc(text) + "</div></td>");
                }
                if (podiumRight && vr == 0)
                    sb.AppendLine("<td rowspan=\"" + visualRows + "\"><div class=\"podium side\">讲 台</div></td>");
                sb.AppendLine("</tr>");
            }
            if (podiumBottom) AppendPodiumRow(sb, span);
            sb.AppendLine("</table>");
        }

        private static void AppendPodiumRow(StringBuilder sb, int span)
        {
            sb.AppendLine("<tr><td colspan=\"" + span + "\"><div class=\"podium\">讲 台</div></td></tr>");
        }

        private static string Enc(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
                .Replace("\"", "&quot;");
        }
    }
}
