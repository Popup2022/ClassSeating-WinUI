using System;
using System.Globalization;
using System.IO;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 可打印座位表网页生成（纯函数）：停用座位上若仍有学生必须显示“姓名（已停用）”，
    /// 入座/容量口径与统计页一致（占用停用座位也计入容量），导出时间固定使用 InvariantCulture。
    /// 分页与系统打印共用 SeatingPrintLayout：每页最多 10 个视觉行（东/西向为 10 列），
    /// 每页重复标题、副标题与页脚（含页码、导出时间），避免大教室在浏览器打印时被裁切或跨页错位。
    /// </summary>
    public static class SeatingPrintableHtml
    {
        public static string SanitizeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "班级";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name;
        }

        public static string Html(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        }

        public static string Build(Classroom room, string className, int studentCount, int ruleCount,
            DateTime exportTime)
        {
            if (room == null) return "";
            string titleText = SeatingPrintLayout.TitleText(className);
            bool vertical = SeatingPrintLayout.IsTransposed(room.Direction);
            int vCols = vertical ? room.Rows : room.Columns;
            int pageCount = SeatingPrintLayout.GetPageCount(room);

            // 讲台宽度与座位图保持一致（0 = 自动取 60%）；东/西向旋转后讲台长度沿垂直方向（列轴），上限同样是列数。
            int podiumCols = SeatingPrintLayout.GetPodiumColumns(room);
            string podiumH = "height:" + (podiumCols * 54).ToString(CultureInfo.InvariantCulture) + "px;";
            // 水平讲台宽度按列数占比随表格宽度伸缩：屏幕打印预览与 A4 横向打印都能贴合座位列宽。
            string podiumWidthPercent = room.Columns > 0 && podiumCols > 0
                ? CssNumber(podiumCols * 100.0 / room.Columns) + "%"
                : "100%";

            // 入座口径与统计页/状态栏共用 SeatOccupancySummary：已入座包含历史/异常残留在停用座位上的学生，
            // 可用容量把“停用但有人”的座位计入（有效座位 + 停用占用），保证 容量 - 已入座 = 空座。
            SeatOccupancySummary occupancy = SeatOccupancySummary.From(room, studentCount);
            string timeText = exportTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

            StringBuilder sb = new();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"zh-CN\"><head><meta charset=\"utf-8\" />");
            sb.AppendLine("<title>" + Html(titleText) + "</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{font-family:'Microsoft YaHei','Segoe UI',sans-serif;margin:24px;color:#222;"
                + "-webkit-print-color-adjust:exact;print-color-adjust:exact;}");
            sb.AppendLine("h1{font-size:20px;margin:0 0 4px 0;}");
            sb.AppendLine(".meta{color:#666;font-size:12px;margin:0 0 16px 0;}");
            sb.AppendLine(".page{margin:0 0 24px 0;padding:0 0 16px 0;border-bottom:1px dashed #d9dde2;}");
            sb.AppendLine(".page:last-child{border-bottom:0;margin-bottom:0;padding-bottom:0;}");
            sb.AppendLine(".stage{display:flex;gap:16px;align-items:flex-start;}");
            sb.AppendLine(".chart{flex:0 0 auto;width:max-content;}");
            sb.AppendLine(".podium{box-sizing:border-box;background:#3b6ea5;color:#fff;border-radius:6px;"
                + "padding:10px;font-size:13px;text-align:center;margin:0 auto 10px;}");
            sb.AppendLine(".podium.v{writing-mode:vertical-rl;letter-spacing:10px;padding:14px 8px;margin:0;flex:0 0 auto;}");
            sb.AppendLine("table{border-collapse:collapse;table-layout:fixed;}");
            sb.AppendLine("td{width:112px;height:54px;border:1px solid #b9c2cc;text-align:center;vertical-align:middle;"
                + "font-size:13px;overflow:hidden;}");
            sb.AppendLine("td.off{background:#eceff3;color:#9aa3ad;}");
            sb.AppendLine("td.empty{background:#fbfcfd;color:#9aa3ad;}");
            sb.AppendLine("td b{display:block;font-size:14px;white-space:nowrap;overflow:hidden;text-overflow:ellipsis;}");
            sb.AppendLine("td small{display:block;color:#7a828c;font-size:10px;margin-top:2px;white-space:nowrap;"
                + "overflow:hidden;text-overflow:ellipsis;}");
            sb.AppendLine("tr{page-break-inside:avoid;break-inside:avoid;}");
            sb.AppendLine(".footer{color:#666;font-size:11px;margin-top:12px;padding-top:6px;border-top:1px solid #d9dde2;}");
            sb.AppendLine("@media print{@page{size:A4 landscape;margin:12mm;}body{margin:0;}");
            sb.AppendLine(".page{margin:0;padding:0;border:0;page-break-after:always;break-after:page;}");
            sb.AppendLine(".page:last-child{page-break-after:auto;break-after:auto;}");
            sb.AppendLine(".stage{width:100%;}");
            sb.AppendLine(".chart{flex:1 1 auto;width:auto;min-width:0;}");
            sb.AppendLine("h1,.meta{page-break-after:avoid;break-after:avoid;}");
            sb.AppendLine("table{width:100%;table-layout:fixed;}");
            sb.AppendLine("td{width:auto;}}");
            sb.AppendLine("</style></head><body>");

            for (int pageIndex = 0; pageIndex < pageCount; pageIndex++)
            {
                SeatingPrintLayout.GetPageSlice(room, pageIndex, out int start, out int count);
                sb.AppendLine("<div class=\"page\">");
                sb.AppendLine("<h1>" + Html(titleText) + "</h1>");
                sb.AppendLine("<p class=\"meta\">" + room.Rows + " 排 × " + room.Columns + " 列 · 讲台在" +
                    DirectionName(room.Direction) + "</p>");
                sb.AppendLine("<div class=\"stage\">");

                if (room.Direction == ClassroomDirection.West)
                    AppendVerticalPodium(sb, room, start, count);

                sb.AppendLine("<div class=\"chart\">");
                if (room.Direction == ClassroomDirection.North && pageIndex == 0)
                {
                    sb.AppendLine("<div class=\"podium\" style=\"width:" + podiumWidthPercent
                        + ";\">讲 台</div>");
                }

                sb.AppendLine("<table>");
                for (int vr = start; vr < start + count; vr++)
                {
                    sb.Append("<tr>");
                    for (int vc = 0; vc < vCols; vc++)
                    {
                        int r;
                        int c;
                        switch (room.Direction)
                        {
                            case ClassroomDirection.South:
                                r = room.Rows - 1 - vr; c = vc; break;
                            case ClassroomDirection.West:
                                r = vc; c = vr; break;
                            case ClassroomDirection.East:
                                r = room.Rows - 1 - vc; c = vr; break;
                            default:
                                r = vr; c = vc; break;
                        }
                        Seat seat = room.Seats == null ? null : room.Seats[r, c];
                        if (seat == null)
                        {
                            sb.Append("<td class=\"off\">—<small>").Append(r + 1).Append("排").Append(c + 1).AppendLine("列</small></td>");
                        }
                        else if (!seat.IsActive)
                        {
                            // 停用座位上若有残留学生，与报告/CSV 一样保留姓名并明确标注“已停用”，不能静默吞掉。
                            if (seat.Student != null)
                            {
                                sb.Append("<td class=\"off\"><b>").Append(Html(seat.Student.Name + "（已停用）"))
                                  .Append("</b><small>").Append(r + 1).Append("排").Append(c + 1).AppendLine("列</small></td>");
                            }
                            else
                            {
                                sb.Append("<td class=\"off\">停用<small>").Append(r + 1).Append("排").Append(c + 1).AppendLine("列</small></td>");
                            }
                        }
                        else if (seat.Student == null)
                        {
                            sb.Append("<td class=\"empty\">空<small>").Append(r + 1).Append("排").Append(c + 1).AppendLine("列</small></td>");
                        }
                        else
                        {
                            sb.Append("<td><b>").Append(Html(seat.Student.Name)).Append("</b><small>")
                              .Append(r + 1).Append("排").Append(c + 1).AppendLine("列</small></td>");
                        }
                    }
                    sb.AppendLine("</tr>");
                }
                sb.AppendLine("</table>");

                if (room.Direction == ClassroomDirection.South && pageIndex == pageCount - 1)
                {
                    sb.AppendLine("<div class=\"podium\" style=\"margin:10px auto 0;width:"
                        + podiumWidthPercent + ";\">讲 台</div>");
                }
                sb.AppendLine("</div>");

                if (room.Direction == ClassroomDirection.East)
                    AppendVerticalPodium(sb, room, start, count);
                sb.AppendLine("</div>");

                string footer = SeatingPrintLayout.PageLabel(pageIndex, pageCount)
                    + " · 已入座 " + occupancy.Seated + "/" + occupancy.Capacity + " 人 · 学生 "
                    + occupancy.StudentCount + " 人 · 规则 " + ruleCount + " 条 · "
                    + SeatingPrintLayout.ExportTimeLabel + " " + timeText;
                sb.AppendLine("<div class=\"footer\">" + footer + "</div>");
                sb.AppendLine("</div>");
            }
            sb.AppendLine("</body></html>");
            return sb.ToString();
        }

        private static void AppendVerticalPodium(StringBuilder sb, Classroom room,
            int sliceStart, int sliceCount)
        {
            if (!SeatingPrintLayout.TryGetVerticalPodiumSegment(room, sliceStart, sliceCount,
                54, 0, out double localTop, out double localHeight))
                return;
            sb.AppendLine("<div class=\"podium v\" style=\"height:" + CssNumber(localHeight)
                + "px;margin-top:" + CssNumber(localTop) + "px;\">讲台</div>");
        }

        private static string CssNumber(double value)
        {
            return value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string DirectionName(ClassroomDirection dir)
        {
            return dir switch
            {
                ClassroomDirection.South => "下方",
                ClassroomDirection.East => "右方",
                ClassroomDirection.West => "左方",
                _ => "上方",
            };
        }
    }
}
