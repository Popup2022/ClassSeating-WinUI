using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using ClassSeating.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 排座报告对话框：摘要、违规（可定位）、诊断、预检提示，支持导出 HTML 与复制。
    /// </summary>
    public static class SeatingReportDialog
    {
        public static async Task ShowAsync(XamlRoot root, IntPtr hwnd, SeatingResult result,
            ClassGroup cls, bool timedOut, Action<int, int> locate, Action<string> status,
            string initialDirectory = null, string locateNote = null, string scopeNote = null)
        {
            if (result == null) return;
            List<string> diagnosis = SeatingDiagnosis.Build(result, cls, timedOut);
            List<RuleViolation> violations = SeatingReportHtml.OrderedViolations(result);
            ContentDialog owner = null;
            FrameworkElement themeRoot = root == null ? null : root.Content as FrameworkElement;
            SolidColorBrush warningBrush = Visuals.CautionTextBrush(themeRoot);
            SolidColorBrush cardBorderBrush = Visuals.Brush(themeRoot, p => p.SeatBorder);

            StackPanel panel = new()
            {
                Spacing = 10,
                Width = 500
            };

            panel.Children.Add(MakeText(result.GetSummary(), 13, true));
            panel.Children.Add(MakeText((result.Message ?? "") + " · "
                + SeatingReportHtml.HistoryUsageText(result.HasHistorySnapshots,
                    result.UsedHistory)
                + " · 迭代 " + result.Iterations + " 次", 12, false));
            // 导出的 HTML 与纯文本报告都有“停止原因/随机种子”卡片，屏上缺这两项会让人以为报告多写了内容。
            string stopReasonLine = ArrangeResultText.StopReasonLine(result);
            if (stopReasonLine.Length > 0) panel.Children.Add(MakeText(stopReasonLine, 12, false));
            // 报告内容与座位图标注可能来自不同数据（例如正在预览快照），先把范围写在开头。
            if (!string.IsNullOrEmpty(scopeNote)) panel.Children.Add(MakeText(scopeNote, 11, false));
            panel.Children.Add(MakeSectionTitle("求解指标与目标分层"));
            panel.Children.Add(MakeText(GetSearchSettingsText(result), 12, false));
            panel.Children.Add(MakeText(GetSearchMetricsText(result), 12, false));
            panel.Children.Add(MakeText("评估次数：" + result.Evaluations
                + " · 全量评估：" + result.FullEvaluations
                + " · 增量评估：" + result.IncrementalEvaluations
                + " · 重启：" + result.RestartCount
                + " · 重热：" + result.ReheatingCount, 12, false));
            foreach (RulePriority priority in PriorityOrder)
            {
                ObjectiveLevelSummary level = FindObjectiveLevel(result, priority);
                panel.Children.Add(MakeBullet(PriorityLabel(priority) + "：未满足 " + level.UnmetCount
                    + " · 偏差总和 " + FormatMetric(level.DeviationSum)
                    + " · 最坏偏差 " + FormatMetric(level.WorstDeviation), false));
            }

            List<RuleAnalysis> graded = [];
            if (result.RuleAnalyses != null)
                foreach (RuleAnalysis analysis in result.RuleAnalyses)
                    if (analysis != null && analysis.IsGraded) graded.Add(analysis);
            if (graded.Count > 0)
            {
                panel.Children.Add(MakeSectionTitle("宽泛规则满足程度"));
                foreach (RuleAnalysis analysis in graded)
                {
                    string text = (analysis.Description ?? "") + "：满足程度 "
                        + analysis.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                    string metric = analysis.GetMetricText();
                    if (!string.IsNullOrEmpty(metric)) text += "（" + metric + "）";
                    if (!string.IsNullOrEmpty(analysis.Explanation)) text += " · " + analysis.Explanation;
                    panel.Children.Add(MakeBullet(text, false));
                }
            }

            if (diagnosis.Count > 0)
            {
                panel.Children.Add(MakeSectionTitle("诊断"));
                foreach (string item in diagnosis)
                    panel.Children.Add(MakeBullet(item, true, warningBrush));
            }

            panel.Children.Add(MakeSectionTitle("未满足的规则（" + violations.Count + "）"));
            if (violations.Count > 0 && locate == null && !string.IsNullOrEmpty(locateNote))
            {
                // 没有“定位”入口时要说清为什么点不到，否则用户会在卡片上找那个不存在的链接。
                panel.Children.Add(MakeText(locateNote, 11, false));
            }
            if (violations.Count == 0)
            {
                panel.Children.Add(MakeText("没有未满足的规则。", 12, false));
            }
            else
            {
                int shown = 0;
                foreach (RuleViolation v in violations)
                {
                    Border card = new()
                    {
                        CornerRadius = new CornerRadius(6),
                        BorderThickness = new Thickness(1),
                        BorderBrush = cardBorderBrush,
                        Padding = new Thickness(10, 8, 10, 8)
                    };
                    StackPanel stack = new()
                    {
                        Spacing = 3
                    };

                    Grid head = new() { ColumnSpacing = 6 };
                    head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    TextBlock title = MakeText((v.IsHard ? "【硬】" : "【软】") + (v.Description ?? ""),
                        13, true);
                    Grid.SetColumn(title, 0);
                    head.Children.Add(title);
                    if (v.Seats != null && v.Seats.Count > 0 && locate != null)
                    {
                        SeatRef first = v.Seats[0];
                        HyperlinkButton go = new()
                        {
                            Content = "定位",
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Top,
                            Padding = new Thickness(6, 0, 0, 0)
                        };
                        go.Click += (_, _) =>
                        {
                            owner?.Hide();
                            // 先关闭对话框再切换页面定位，避免对话框打开时同步导航导致重入。
                            Microsoft.UI.Dispatching.DispatcherQueue queue =
                                Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread();
                            if (queue != null) queue.TryEnqueue(() => { locate(first.Row, first.Column); });
                            else locate(first.Row, first.Column);
                        };
                        string seatText = "第 " + (first.Row + 1) + " 排第 " + (first.Column + 1) + " 列";
                        ToolTipService.SetToolTip(go, "关闭报告并定位到" + seatText);
                        AutomationProperties.SetName(go, "定位到" + seatText);
                        Grid.SetColumn(go, 1);
                        head.Children.Add(go);
                    }
                    stack.Children.Add(head);

                    string detail = "罚分 " + v.Penalty.ToString("0", CultureInfo.InvariantCulture) + " · 满足程度 "
                        + v.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                    if (!string.IsNullOrEmpty(v.Reason)) detail += " · " + v.Reason;
                    stack.Children.Add(MakeText(detail, 11, false));

                    string seats = SeatingReportHtml.DescribeSeats(v, cls);
                    if (!string.IsNullOrEmpty(seats))
                        stack.Children.Add(MakeText("座位：" + seats, 11, false));

                    card.Child = stack;
                    panel.Children.Add(card);
                    shown++;
                    if (shown >= ArrangeResultText.ReportViolationCardLimit)
                    {
                        // 报出剩余条数与上限，否则“其余”到底有多少、还要不要导出都看不出来。
                        panel.Children.Add(MakeText("… 报告页面最多列出 " + shown + " 条，其余 "
                            + (violations.Count - shown) + " 条请导出 HTML 报告查看。", 11, false));
                        break;
                    }
                }
            }

            if (result.PreflightMessages != null && result.PreflightMessages.Count > 0)
            {
                panel.Children.Add(MakeSectionTitle("预检提示"));
                foreach (string item in result.PreflightMessages)
                    panel.Children.Add(MakeBullet(item, false));
            }

            if (result.SkipStats != null && result.SkipStats.Count > 0)
            {
                panel.Children.Add(MakeSectionTitle("字段缺失（自动跳过）"));
                panel.Children.Add(MakeText(SeatingReportHtml.SkipStatsHint, 11, false));
                foreach (var kv in result.SkipStats)
                    panel.Children.Add(MakeBullet(kv.Key + "：跳过 " + kv.Value + " 名学生", false));
            }

            ScrollViewer scroll = new()
            {
                Content = panel,
                MaxHeight = 540,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            ContentDialog dialog = new()
            {
                XamlRoot = root,
                Title = "排座报告",
                Content = scroll,
                PrimaryButtonText = "导出 HTML",
                SecondaryButtonText = "复制报告",
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Close
            };
            owner = dialog;

            ContentDialogResult r = await DialogHelper.ShowAsync(dialog);
            if (r == ContentDialogResult.Primary)
            {
                string html = BuildHtml(result, cls, diagnosis);
                string exportDir = !string.IsNullOrEmpty(initialDirectory)
                    ? initialDirectory
                    : ReportExportPolicy.ResolveDirectory(null, AppSettings.GetDefaultDataDirectory());
                FileDialogResult picked = FileDialogHelper.SaveTextFile(hwnd,
                    exportDir, ReportExportPolicy.BuildFileName(cls?.Name),
                    "HTML 报告 (*.html)\0*.html\0所有文件 (*.*)\0*.*\0\0", "html",
                    ReportExportPolicy.DialogTitle);
                if (!picked.Ok)
                {
                    if (!picked.Canceled && status != null)
                        status("打开导出对话框失败：" + picked.Error);
                    return;
                }
                string path = picked.Path;
                if (!string.IsNullOrEmpty(path))
                {
                    try
                    {
                        // 报告导出目标由用户选择，不应在用户目录留下 .bak 旧版本副本。
                        AtomicFile.WriteAllText(path, html, new UTF8Encoding(true), createBackup: false);
                        status?.Invoke("排座报告已导出：" + path);
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("SeatingReportExport", ex.ToString());
                        status?.Invoke("导出报告失败：" + UserErrorText.Describe(ex, "导出排座报告", path));
                    }
                }
            }
            else if (r == ContentDialogResult.Secondary)
            {
                if (ClipboardHelper.SetText(BuildPlainText(result, cls, diagnosis)))
                {
                    status?.Invoke(ClassDocumentFeedback.CopyStatus(CopyObject.SeatingReport,
                        string.IsNullOrEmpty(cls?.Name) ? "当前排座结果" : cls.Name));
                }
                // 复制失败文案与座位页/统计页/学生页共用同一句，避免同类失败在不同入口措辞不同。
                else status?.Invoke(ClassDocumentFeedback.CopyFailed(CopyObject.SeatingReport));
            }
        }

        private static readonly RulePriority[] PriorityOrder =
        [
            RulePriority.Hard, RulePriority.High, RulePriority.Medium, RulePriority.Low
        ];

        private static ObjectiveLevelSummary FindObjectiveLevel(SeatingResult result, RulePriority priority)
        {
            List<ObjectiveLevelSummary> levels = result.BestObjective?.Levels ?? result.ObjectiveLevels;
            if (levels != null)
            {
                foreach (ObjectiveLevelSummary level in levels)
                    if (level != null && level.Priority == priority) return level;
            }
            return new ObjectiveLevelSummary { Priority = priority };
        }

        private static string PriorityLabel(RulePriority priority)
        {
            return ReportExportPolicy.PriorityLabel(priority);
        }

        private static string FormatMetric(double value)
        {
            return double.IsNaN(value) || double.IsInfinity(value)
                ? "—" : value.ToString("0.###", CultureInfo.InvariantCulture);
        }

        private static string GetSearchSettingsText(SeatingResult result)
        {
            return "遗传算法：" + (result.UsedGeneticAlgorithm ? "开启" : "关闭")
                + " · Pareto 种群：" + (result.UsedParetoPopulation ? "开启" : "关闭")
                + " · 随机程度：" + Math.Clamp(result.Randomness, 0, 100)
                + " · 偏差容差：0.001";
        }

        private static string GetSearchMetricsText(SeatingResult result)
        {
            return "GA 代数：" + result.GaGenerations
                + " · GA 评估：" + result.GaEvaluations
                + " · GA 改进：" + result.GaImprovements
                + " · Pareto 峰值：" + result.ParetoPeak
                + " · LNS：" + result.LnsAttempts + " 次/" + result.LnsImprovements + " 改进/"
                + result.LnsRulesTargeted + " 规则";
        }

        private static string BuildHtml(SeatingResult result, ClassGroup cls, List<string> diagnosis)
        {
            string html = SeatingReportHtml.BuildHtml(result, cls, diagnosis);
            StringBuilder section = new();
            section.AppendLine("<h2>求解指标与目标分层</h2>");
            section.AppendLine("<p>" + GetSearchSettingsText(result) + "</p>");
            section.AppendLine("<p>" + GetSearchMetricsText(result) + "</p>");
            section.AppendLine("<table><thead><tr><th>优先级</th><th>未满足数</th><th>偏差总和</th><th>最坏偏差</th></tr></thead><tbody>");
            foreach (RulePriority priority in PriorityOrder)
            {
                ObjectiveLevelSummary level = FindObjectiveLevel(result, priority);
                section.AppendLine("<tr><td>" + PriorityLabel(priority) + "</td><td>"
                    + level.UnmetCount + "</td><td>" + FormatMetric(level.DeviationSum)
                    + "</td><td>" + FormatMetric(level.WorstDeviation) + "</td></tr>");
            }
            section.AppendLine("</tbody></table>");
            section.AppendLine("<p>评估次数：" + result.Evaluations
                + " · 全量评估：" + result.FullEvaluations
                + " · 增量评估：" + result.IncrementalEvaluations
                + " · 重启：" + result.RestartCount
                + " · 重热：" + result.ReheatingCount + "</p>");
            int bodyEnd = html.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            return bodyEnd >= 0
                ? html.Insert(bodyEnd, section.ToString())
                : html + section.ToString();
        }

        private static string BuildPlainText(SeatingResult result, ClassGroup cls, List<string> diagnosis)
        {
            StringBuilder sb = new(SeatingReportHtml.BuildPlainText(result, cls, diagnosis));
            sb.AppendLine();
            sb.AppendLine("【求解指标与目标分层】");
            sb.AppendLine(GetSearchSettingsText(result));
            sb.AppendLine(GetSearchMetricsText(result));
            foreach (RulePriority priority in PriorityOrder)
            {
                ObjectiveLevelSummary level = FindObjectiveLevel(result, priority);
                sb.AppendLine("- " + PriorityLabel(priority) + "：未满足 " + level.UnmetCount
                    + "，偏差总和 " + FormatMetric(level.DeviationSum)
                    + "，最坏偏差 " + FormatMetric(level.WorstDeviation));
            }
            sb.AppendLine("评估次数：" + result.Evaluations
                + " · 全量评估：" + result.FullEvaluations
                + " · 增量评估：" + result.IncrementalEvaluations
                + " · 重启：" + result.RestartCount
                + " · 重热：" + result.ReheatingCount);
            return sb.ToString();
        }

        private static TextBlock MakeText(string text, double size, bool semibold)
        {
            TextBlock block = new()
            {
                Text = text ?? "",
                FontSize = size,
                TextWrapping = TextWrapping.Wrap
            };
            if (semibold) block.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            return block;
        }

        private static TextBlock MakeSectionTitle(string text)
        {
            TextBlock block = MakeText(text, 14, true);
            block.Margin = new Thickness(0, 8, 0, 0);
            return block;
        }

        private static TextBlock MakeBullet(string text, bool warning, Brush warningBrush = null)
        {
            TextBlock block = MakeText("· " + text, 12, false);
            if (warning && warningBrush != null) block.Foreground = warningBrush;
            return block;
        }
    }
}
