using System;
using System.Collections.Generic;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 排座结果呈现的同一口径（纯函数，不触碰任何控件）：完成对话框与屏上排座报告里
    /// “入座情况”“停止原因与种子”“预检提示”“违规截断去向”“定位不可用”这几行怎么写。
    /// 导出的 HTML 与纯文本报告本来就带停止原因、随机种子与完整预检提示，屏上却看不到，
    /// 会让人以为报告漏写；这里把屏上缺的几行补齐并复用同一批文本，
    /// 同时让“其余条数见排座报告”与报告里真正展开的条数一致。
    /// 本类只做展示，不改评分口径、违规判定、停止原因定义与任何数值。
    /// </summary>
    public static class ArrangeResultText
    {
        /// <summary>完成对话框展开的违规条数，其余按 <see cref="ViolationTailNote"/> 指向报告。</summary>
        public const int DialogViolationLimit = 6;

        /// <summary>排座报告对话框最多展开的违规卡片数，与截断说明同源，改一处即同步两处文案。</summary>
        public const int ReportViolationCardLimit = 80;

        /// <summary>
        /// 入座情况一行：已入座/未入座，并在停用座位上仍有学生时点明残留。
        /// 摘要里的满意度与约束计数都不反映“有人没坐上座位”，只有这一行能看出来。
        /// </summary>
        public static string OccupancyLine(SeatOccupancySummary usage)
        {
            StringBuilder sb = new();
            sb.Append("已入座 ").Append(usage.Seated).Append(" 人 · 未入座 ").Append(usage.Unseated)
                .Append(" 人");
            if (usage.InactiveOccupied > 0)
            {
                sb.Append("（停用座位上残留 ").Append(usage.InactiveOccupied).Append(" 人）");
            }
            return sb.ToString();
        }

        /// <summary>
        /// 停止原因与随机种子一行：沿用 <see cref="SeatingResult.GetStopReasonText"/> 的既有文案，
        /// 不在展示层重新定义或改写任何停止原因。
        /// </summary>
        public static string StopReasonLine(SeatingResult result)
        {
            if (result == null) return "";
            return "停止原因：" + result.GetStopReasonText()
                + " · 随机种子：" + ResultComparisonFormatter.FormatSeed(result.Seed);
        }

        /// <summary>
        /// 预检提示摘要（状态栏与完成对话框共用）：只展开第一条并按实际条数点明“等 N 条”，
        /// 完整清单在排座报告与导出报告里。没有预检提示时返回空串，不生成半截句子。
        /// </summary>
        public static string PreflightNote(IReadOnlyList<string> messages)
        {
            if (messages == null || messages.Count == 0) return "";
            string note = "预检提示：" + messages[0];
            if (messages.Count > 1) note += " 等 " + messages.Count + " 条";
            return note;
        }

        /// <summary>完成对话框里的预检提示行：多于一条时指明完整清单的位置（对话框空间有限，只展开第一条）。</summary>
        public static string PreflightDialogLine(IReadOnlyList<string> messages)
        {
            string note = PreflightNote(messages);
            if (note.Length == 0) return "";
            if (messages.Count > 1) note += "，完整清单见排座报告";
            return note;
        }

        /// <summary>
        /// 完成对话框只列前几条违规，剩余条数的去向要与报告里真正能看到的条数一致：
        /// 屏上报告最多展开 <see cref="ReportViolationCardLimit"/> 条，再往后只有导出报告才完整。
        /// </summary>
        public static string ViolationTailNote(int total, int shown)
        {
            int rest = total - shown;
            if (rest <= 0) return "";
            string tail = "· …… 其余 " + rest + " 条见排座报告";
            if (total > ReportViolationCardLimit)
            {
                tail += "（报告页面最多列出 " + ReportViolationCardLimit + " 条，完整清单请导出 HTML 报告）";
            }
            return tail;
        }

        /// <summary>历史结果的定位说明：座位图已随后续改动变化，报告里的位置不再对应当前布局。</summary>
        public const string HistoryLocateNote = "这是会话里的历史结果，当前座位图已经变化，"
            + "报告里的座位不对应当前布局，因此不能定位。";

        /// <summary>还没有排座结果时，“排座报告”按钮与“违规标注”开关共同的置灰原因。</summary>
        public const string NoResultNote = "还没有自动排座结果，先按 F5 排座后可查看";

        /// <summary>预览快照时标注开关的悬停说明：此刻角标来自快照重算，不再是最近一次排座结果。</summary>
        public const string PreviewSourceNote = "正在预览快照：标注来自这条快照的重算违规，不是最近一次排座结果";

        /// <summary>预览快照时“排座报告”按钮的悬停说明：报告不会跟着快照换内容，与图上标注可能不一致。</summary>
        public const string PreviewReportButtonNote = "正在预览快照：报告仍是最近一次排座结果，与图上的标注可能不一致";

        /// <summary>预览快照时报告正文里的范围说明，避免把报告违规与座位图标注的不一致当成漏写。</summary>
        public const string PreviewReportScopeNote = "正在预览快照：座位图上的标注来自这条快照的重算结果，"
            + "本报告列出的仍是最近一次排座结果，两者可能不一致。";

        /// <summary>
        /// 只读态下的定位说明：座位图的“定位”只作用于当前真实布局，
        /// 按住快照预览与演示模式都是只读展示，点了不会有任何反应，不如提前讲清。
        /// </summary>
        public static string LocateUnavailableNote(bool previewing, bool isPresentationMode)
        {
            if (isPresentationMode) return "演示模式为只读展示，不能定位座位；按 Esc 退出演示后可逐条定位。";
            if (previewing) return "正在预览快照，定位只作用于当前座位图；退出预览后可逐条定位。";
            return "";
        }

        /// <summary>
        /// 从统计页报告点“定位”时座位页正处于只读态：页面照样会跳过去，但座位不会高亮，
        /// 不说明就成了“点了没反应”。返回空串表示没有阻挡，按正常定位处理。
        /// </summary>
        public static string StatsLocateBlockedNote(bool previewing, bool isPresentationMode)
        {
            string reason = LocateUnavailableNote(previewing, isPresentationMode);
            if (reason.Length == 0) return "";
            return "已切到座位页，但这次定位没有生效：" + reason;
        }
    }
}
