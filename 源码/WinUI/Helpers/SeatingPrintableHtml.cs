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
            bool vertical = room.Direction == ClassroomDirection.East || room.Direction == ClassroomDirection.West;
            int vRows = vertical ? room.Columns : room.Rows;
            int vCols = vertical ? room.Rows : room.Columns;

            // 讲台宽度与座位图保持一致（0 = 自动取 60%）；东/西向旋转后讲台长度沿垂直方向（列轴），上限同样是列数。
            int podiumAxis = room.Columns;
            int podiumCols = room.PodiumWidth;
            if (podiumCols <= 0) podiumCols = (int)Math.Ceiling(podiumAxis * 0.6);
            podiumCols = Math.Max(1, Math.Min(podiumCols, podiumAxis));
            string podiumH = "height:" + (podiumCols * 54) + "px;";
            string podiumW = "width:" + (podiumCols * 112) + "px;";

            // 入座口径与统计页/状态栏一致：所有座位上的学生都算已入座（含历史/异常残留在停用座位上的学生）；
            // 容量也把“停用但有人”的座位计入，避免出现已入座人数大于容量的显示。
            int seated = 0;
            int inactiveOccupied = 0;
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats == null ? null : room.Seats[r, c];
                    if (seat == null || seat.Student == null) continue;
                    seated++;
                    if (!seat.IsActive) inactiveOccupied++;
                }
            }
            int activeSeats = room.GetActiveSeatCount();
            int capacity = activeSeats + inactiveOccupied;

            StringBuilder sb = new();
            sb.AppendLine("<!DOCTYPE html>");
            sb.AppendLine("<html lang=\"zh-CN\"><head><meta charset=\"utf-8\" />");
            sb.AppendLine("<title>座位表</title>");
            sb.AppendLine("<style>");
            sb.AppendLine("body{font-family:'Microsoft YaHei','Segoe UI',sans-serif;margin:24px;color:#222;"
                + "-webkit-print-color-adjust:exact;print-color-adjust:exact;}");
            sb.AppendLine("h1{font-size:20px;margin:0 0 4px 0;}");
            sb.AppendLine(".meta{color:#666;font-size:12px;margin:0 0 16px 0;}");
            sb.AppendLine(".stage{display:flex;gap:16px;align-items:flex-start;}");
            sb.AppendLine(".podium{background:#3b6ea5;color:#fff;border-radius:6px;padding:10px;font-size:13px;text-align:center;margin:0 auto 10px;}");
            sb.AppendLine(".podium.v{writing-mode:vertical-rl;letter-spacing:10px;padding:14px 8px;}");
            sb.AppendLine("table{border-collapse:collapse;}");
            sb.AppendLine("td{width:112px;height:54px;border:1px solid #b9c2cc;text-align:center;vertical-align:middle;font-size:13px;}");
            sb.AppendLine("td.off{background:#eceff3;color:#9aa3ad;}");
            sb.AppendLine("td.empty{background:#fbfcfd;color:#9aa3ad;}");
            sb.AppendLine("td b{display:block;font-size:14px;}");
            sb.AppendLine("td small{display:block;color:#7a828c;font-size:10px;margin-top:2px;}");
            sb.AppendLine("tr{page-break-inside:avoid;}");
            sb.AppendLine(".footer{color:#666;font-size:11px;margin-top:12px;padding-top:6px;border-top:1px solid #d9dde2;}");
            sb.AppendLine("@media print{@page{size:A4 landscape;margin:12mm;}body{margin:0;}"
                + "h1,.meta{page-break-after:avoid;}table{page-break-inside:auto;}}");
            sb.AppendLine("</style></head><body>");
            sb.AppendLine("<h1>" + Html(className) + " · 座位表</h1>");
            sb.AppendLine("<p class=\"meta\">" + room.Rows + " 排 × " + room.Columns + " 列 · 讲台在" +
                DirectionName(room.Direction) + "</p>");
            sb.AppendLine("<div class=\"stage\">");

            if (room.Direction == ClassroomDirection.West)
                sb.AppendLine("<div class=\"podium v\" style=\"" + podiumH + "\">讲台</div>");

            sb.AppendLine("<div>");
            if (room.Direction == ClassroomDirection.North)
                sb.AppendLine("<div class=\"podium\" style=\"margin:0 auto 10px;" + podiumW + "\">讲 台</div>");

            sb.AppendLine("<table>");
            for (int vr = 0; vr < vRows; vr++)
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

            if (room.Direction == ClassroomDirection.South)
                sb.AppendLine("<div class=\"podium\" style=\"margin:10px auto 0;" + podiumW + "\">讲 台</div>");
            sb.AppendLine("</div>");

            if (room.Direction == ClassroomDirection.East)
                sb.AppendLine("<div class=\"podium v\" style=\"" + podiumH + "\">讲台</div>");
            sb.AppendLine("</div>");
            sb.AppendLine("<div class=\"footer\">已入座 " + seated + "/" + capacity + " 人 · 学生 "
                + studentCount + " 人 · 规则 " + ruleCount + " 条 · 导出时间 "
                + exportTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "</div>");
            sb.AppendLine("</body></html>");
            return sb.ToString();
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
