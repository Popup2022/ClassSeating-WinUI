using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.ApplicationModel.DataTransfer;
using Windows.UI;

namespace ClassSeating.WinUI.Pages
{
    public sealed partial class StatsPage : UserControl, IPageLifecycle
    {
        private readonly AppState _state;
        private readonly DeferredRefreshGate _refreshGate = new();
        private readonly IntPtr _hwnd;
        private readonly Action<int, int> _locateSeat;
        private readonly StringBuilder _report = new();
        private int _score;
        private int _hardSatisfied;
        private int _hardTotal;
        private int _softSatisfied;
        private int _softTotal;
        private List<StatsRuleDisplayEntry> _ruleEntries = [];
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _refreshTimer;

        private sealed class MetricSample
        {
            public SeatingSnapshot Snapshot;
            public double Value;
        }

        private readonly List<SeatingSnapshot> _metricSnapshots = [];
        private readonly List<MetricSample> _metricSamples = [];
        private readonly List<string> _metricLabels = [];
        private readonly List<string> _metricSubjectIds = [];
        private readonly List<string> _metricAnchorIds = [];
        private bool _metricUiReady;
        private string _metricChartMessage = "";
        private string _metricStudentSignature;

        public StatsPage(AppState state, IntPtr hwnd = default, Action<int, int> locateSeat = null)
        {
            _state = state;
            _hwnd = hwnd;
            _locateSeat = locateSeat;
            InitializeComponent();

            _state.SeatingChanged += OnSeatingChanged;
            _refreshTimer = DispatcherQueue.CreateTimer();
            _refreshTimer.Interval = TimeSpan.FromMilliseconds(200);
            _refreshTimer.IsRepeating = false;
            _refreshTimer.Tick += (_, _) =>
            {
                _refreshTimer.Stop();
                if (_refreshGate.CanRefreshNow()) RefreshStats();
            };
            this.ActualThemeChanged += (_, _) =>
            {
                if (_refreshGate.CanRefreshNow()) RefreshStats();
            };

            SetupMetricControls();

            AttachMetricMenu(LblStudents, "学生总数");
            AttachMetricMenu(LblSeated, "已入座");
            AttachMetricMenu(LblEmpty, "空座");
            AttachMetricMenu(LblHard, "硬约束满足");
            AttachMetricMenu(LblSoft, "软约束满足");
            AttachMetricMenu(LblScore, "总罚分");
            RefreshStats();
        }

        private void AttachMetricMenu(TextBlock valueBlock, string title)
        {
            MenuFlyout flyout = new();
            MenuFlyoutItem copy = new() { Text = "复制" + title };
            copy.Click += (_, _) => { CopyText(title + "：" + (valueBlock.Text ?? "")); };
            flyout.Items.Add(copy);
            MenuFlyoutItem copyAll = new() { Text = "复制全部统计" };
            copyAll.Click += (_, _) => { BtnCopy_Click(copyAll, new RoutedEventArgs()); };
            flyout.Items.Add(copyAll);
            valueBlock.ContextFlyout = flyout;
        }

        private void CopyText(string text)
        {
            if (ClipboardHelper.SetText(text))
                _state.RaiseStatus("已复制：" + text);
            else
                _state.RaiseStatus(WorkflowText.CopyFailedStatus);
        }

        public void OnPageDeactivated()
        {
            _refreshGate.Deactivate();
            _refreshTimer?.Stop();
        }

        public void OnPageActivated()
        {
            if (_refreshGate.Activate()) RefreshStats();
        }

        private void OnSeatingChanged()
        {
            if (!_refreshGate.CanRefreshNow()) return;
            _refreshTimer?.Start();
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus("当前没有打开的班级，无法刷新统计");
                return;
            }
            RefreshStatsImmediately();
            _state.RaiseStatus("统计已刷新");
        }

        /// <summary>
        /// 显式刷新/复制/详情前立即按当前文档重算，并取消可能仍挂起的座位变动自动刷新定时器，
        /// 避免同一次操作后再触发一次全量统计刷新。
        /// </summary>
        private void RefreshStatsImmediately()
        {
            _refreshTimer?.Stop();
            RefreshStats();
        }

        private async void BtnDetail_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "排座结果详情", ShowDetailAsync);
        }

        private async Task ShowDetailAsync()
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus("当前没有打开的班级，无法查看统计详情");
                return;
            }
            RefreshStatsImmediately();
            StringBuilder sb = new();
            sb.AppendLine("总罚分：" + _score);
            sb.AppendLine("硬约束：" + (_hardTotal == 0 ? "无" : StatsDisplayFormatter.ConstraintCount(_hardSatisfied, _hardTotal) + " 满足"));
            sb.AppendLine("软约束：" + (_softTotal == 0 ? "无" : StatsDisplayFormatter.ConstraintCount(_softSatisfied, _softTotal) + " 满足"));
            sb.AppendLine();
            // 与统计页规则满足情况/复制报告保持同一顺序（规则列表顺序）：
            // 参与评分、无效、不参与评分的独立规则按原位置交错列出，不把无效/不参与评分项挪到末尾。
            bool hasScored = false;
            foreach (StatsRuleDisplayEntry entry in _ruleEntries)
            {
                if (entry != null && entry.Scored) { hasScored = true; break; }
            }
            if (!hasScored)
            {
                sb.AppendLine("当前没有参与评分的独立生效规则。");
            }
            else
            {
                sb.AppendLine("规则满足程度：");
            }
            foreach (StatsRuleDisplayEntry entry in _ruleEntries)
            {
                if (entry == null || entry.Rule == null) continue;
                SeatingRule rule = entry.Rule;
                if (entry.InvalidReason != null)
                {
                    sb.AppendLine("· [无效] [" + StatsDisplayFormatter.RulePriorityName(rule.Priority) + "] "
                        + RuleDescription(rule) + "：" + entry.InvalidReason);
                }
                else if (!entry.Scored)
                {
                    sb.AppendLine("· [不参与评分] [" + StatsDisplayFormatter.RulePriorityName(rule.Priority) + "] "
                        + RuleDescription(rule) + "：不参与评分，不计入硬/软约束");
                }
                else if (entry.Analysis != null)
                {
                    RuleAnalysis analysis = entry.Analysis;
                    sb.Append("· [").Append(StatsDisplayFormatter.RulePriorityName(analysis.Priority)).Append("] ")
                        .Append(RuleDescription(rule)).Append("：");
                    if (analysis.IsGraded)
                        sb.Append("满足程度 ").Append(analysis.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture)).Append("%");
                    else
                        sb.Append(analysis.IsSatisfied ? "已满足" : "未满足");
                    string metric = analysis.GetMetricText();
                    if (!string.IsNullOrEmpty(metric)) sb.Append("（").Append(metric).Append("）");
                    if (!string.IsNullOrEmpty(analysis.Explanation)) sb.Append(" · ").Append(analysis.Explanation);
                    sb.AppendLine();
                }
            }
            await DialogHelper.ShowMessageAsync(this.XamlRoot, "排座结果详情", sb.ToString(), "关闭");
        }

        private void BtnCopy_Click(object sender, RoutedEventArgs e)
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus("当前没有打开的班级，无法复制统计结果");
                return;
            }
            // 座位变动后的刷新有节流延迟，复制前先按当前文档重算，避免复制到旧布局的统计；
            // 立即刷新会取消挂起的自动刷新定时器，避免随后重复全量计算。
            RefreshStatsImmediately();
            if (ClipboardHelper.SetText(_report.ToString()))
                _state.RaiseStatus("已复制统计结果到剪贴板");
            else
                _state.RaiseStatus(WorkflowText.CopyFailedStatus);
        }

        #region 统计主体

        private void RefreshStats()
        {
            if (_state.Class == null) return;
            Classroom room = _state.Class.Classroom;
            List<Student> students = _state.Class.Students;

            // ---------- 基础计数 ----------
            // 与可打印座位表、状态栏共用同一口径：容量把“停用但仍有人”计入，容量 - 已入座 = 空座。
            // 顶部占用、每排/小组/性别/视力/身高分布共用同一次全表扫描，不重复扫描 60×60 等大教室。
            StatsSeatBreakdown breakdown = StatsSeatBreakdown.Build(room, students);
            SeatOccupancySummary occupancy = breakdown.Occupancy;

            LblStudents.Text = occupancy.StudentCount.ToString(CultureInfo.InvariantCulture);
            LblSeated.Text = occupancy.Seated + " / " + occupancy.StudentCount;
            LblEmpty.Text = occupancy.Empty + " / " + occupancy.Capacity;

            // ---------- 规则评价 ----------
            // 统计页按创建时间把历史列表归一成“新→旧”：与规则引擎内部排序一致，
            // 也保证“与上一快照对比”“连续坐前/后排”取到的是真正最近的那一份。
            List<SeatingSnapshot> history = SeatingSnapshotQuery.OrderNewestFirst(
                _state.GetHistorySnapshotsForCurrentState());
            RuleEngine engine = new(room, students, _state.Class.Rules);
            engine.SetHistorySnapshots(history);
            // 统计页只读当前名单/规则：复用选择器匹配结果，避免规则评价与规则明细展示各扫描一次全班。
            engine.BeginSolveSelectionCache();
            int score = engine.EvaluateAllRules(out int hardSatisfied, out int hardTotal,
                out int softSatisfied, out int softTotal, out _);

            LblHard.Text = StatsDisplayFormatter.ConstraintCount(hardSatisfied, hardTotal);
            LblSoft.Text = StatsDisplayFormatter.ConstraintCount(softSatisfied, softTotal);
            LblScore.Text = score.ToString(CultureInfo.InvariantCulture);

            _score = score;
            _hardSatisfied = hardSatisfied;
            _hardTotal = hardTotal;
            _softSatisfied = softSatisfied;
            _softTotal = softTotal;

            _report.Clear();
            _report.AppendLine("座位分布统计 · " + (string.IsNullOrEmpty(_state.Class.Name) ? "未命名班级" : _state.Class.Name));
            _report.AppendLine("时间：" + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "学生 {0} 人 · 已入座 {1} 人 · 空座 {2} 个 · 可用容量 {3} 座",
                occupancy.StudentCount, occupancy.Seated, occupancy.Empty, occupancy.Capacity));
            if (occupancy.InactiveOccupied > 0)
                _report.AppendLine("停用座位占用 " + occupancy.InactiveOccupied
                    + " 人（已计入已入座与可用容量，不计入空座）");
            _report.AppendLine("硬约束 " + StatsDisplayFormatter.ConstraintCount(hardSatisfied, hardTotal)
                + " · 软约束 " + StatsDisplayFormatter.ConstraintCount(softSatisfied, softTotal)
                + " · 总罚分 " + score.ToString(CultureInfo.InvariantCulture));
            _report.AppendLine();

            BuildResultHistory();
            BuildRowStats(breakdown);
            BuildGroupStats(breakdown);
            int unseated = occupancy.Unseated;
            BuildGenderStats(breakdown, unseated);
            BuildVisionStats(breakdown, unseated);
            BuildHeightStats(breakdown, unseated);
            BuildRuleStats(engine);
            engine.EndSolveSelectionCache();
            BuildFairnessStats(room, students, history);
            BuildCrossSnapshotMetrics();
            BuildSnapshotDiff(room, students, history);
        }

        #region 最近排座结果

        private void BuildResultHistory()
        {
            ResultHistoryHost.Children.Clear();
            IReadOnlyList<AppState.ResultHistoryEntry> entries = _state.ResultHistory;
            bool hasLatest = entries.Count > 0;
            BtnLatestReport.IsEnabled = hasLatest;
            BtnCopyHistory.IsEnabled = ResultHistoryPolicy.CanCopyHistory(entries.Count);

            if (!hasLatest)
            {
                LblResultSummary.Text = "还没有自动排座结果；排座后（F5）无需回弹窗，这里可以直接查看报告与历次结果。";
                _report.AppendLine();
                _report.AppendLine("【最近排座结果】暂无。");
                return;
            }

            AppState.ResultHistoryEntry latest = entries[0];
            bool stale = !ReferenceEquals(latest.Result, _state.LastArrangeResult);
            LblResultSummary.Text = DescribeResult(latest, stale);
            _report.AppendLine();
            _report.AppendLine("【最近排座结果】" + DescribeResult(latest, stale));
            if (entries.Count > 1)
            {
                string comparison = ResultComparisonFormatter.Describe(entries[1].Result, latest.Result);
                if (!string.IsNullOrEmpty(comparison))
                {
                    AddPlaceholder(ResultHistoryHost, comparison);
                    _report.AppendLine(comparison);
                }
            }

            SeatPalette palette = Visuals.Palette(this);
            for (int i = 0; i < entries.Count; i++)
            {
                AppState.ResultHistoryEntry entry = entries[i];
                Grid row = new() { ColumnSpacing = 8, Padding = new Thickness(0, 1, 0, 1) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock text = new()
                {
                    Text = DescribeHistoryRow(entry),
                    FontSize = 11,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                if (i > 0) text.Foreground = Visuals.Brush(palette.SeatSubText);
                Grid.SetColumn(text, 0);
                row.Children.Add(text);

                HyperlinkButton view = new()
                {
                    Content = "查看",
                    VerticalAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(4, 0, 0, 0)
                };
                AppState.ResultHistoryEntry capturedEntry = entry;
                ToolTipService.SetToolTip(view, "打开这份排座结果的完整报告（违规、诊断、求解指标）");
                AutomationProperties.SetName(view, "查看 " + entry.Time.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + " 的排座报告");
                // 点击时再校验结果是否仍对应当前布局，避免刷新节流延迟期间布局变化后仍可定位到旧结果。
                view.Click += (_, _) => ShowResultReport(capturedEntry.Result, capturedEntry.Snapshot,
                    ReferenceEquals(capturedEntry.Result, _state.LastArrangeResult));
                Grid.SetColumn(view, 1);
                row.Children.Add(view);

                ResultHistoryHost.Children.Add(row);
                _report.AppendLine(DescribeHistoryRow(entry));
            }
            string retentionNote = ResultHistoryPolicy.DescribeRetentionNote(entries.Count, _state.ResultHistoryLimit);
            if (!string.IsNullOrEmpty(retentionNote))
            {
                AddPlaceholder(ResultHistoryHost, retentionNote);
                _report.AppendLine(retentionNote);
            }
            string reducedHint = ResultHistoryPolicy.DescribeReducedLimit(_state.ResultHistoryLimit);
            if (!string.IsNullOrEmpty(reducedHint))
            {
                AddPlaceholder(ResultHistoryHost, reducedHint);
                _report.AppendLine(reducedHint);
            }
        }

        private string DescribeResult(AppState.ResultHistoryEntry entry, bool stale)
        {
            SeatingResult r = entry.Result;
            string text = (r.IsSuccess ? "排座成功" : "未完全满足")
                + " · 硬约束 " + StatsDisplayFormatter.ConstraintCount(r.HardConstraintsSatisfied, r.HardConstraintsTotal)
                + " · 软约束 " + StatsDisplayFormatter.ConstraintCount(r.SoftConstraintsSatisfied, r.SoftConstraintsTotal)
                + " · 总罚分 " + r.TotalScore
                + " · 耗时 " + ResultComparisonFormatter.FormatElapsed(r.ElapsedMilliseconds)
                + " · " + StrengthText(r.Strength)
                + " · 种子 " + ResultComparisonFormatter.FormatSeed(r.Seed);
            if (!string.IsNullOrEmpty(r.FeasibleSolutionSummary)) text += " · " + r.FeasibleSolutionSummary;
            if (stale) text += " · 布局已修改，以下为当时结果";
            return text;
        }

        private string DescribeHistoryRow(AppState.ResultHistoryEntry entry)
        {
            SeatingResult r = entry.Result;
            return entry.Time.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture)
                + " · " + (r.IsSuccess ? "成功" : "未全满足")
                + " · 硬 " + StatsDisplayFormatter.ConstraintCount(r.HardConstraintsSatisfied, r.HardConstraintsTotal)
                + " · 软 " + StatsDisplayFormatter.ConstraintCount(r.SoftConstraintsSatisfied, r.SoftConstraintsTotal)
                + " · 罚分 " + r.TotalScore
                + " · " + ResultComparisonFormatter.FormatElapsed(r.ElapsedMilliseconds)
                + " · " + StrengthText(r.Strength)
                + " · 种子 " + ResultComparisonFormatter.FormatSeed(r.Seed);
        }

        private static string StrengthText(SolveStrength strength)
        {
            return strength switch
            {
                SolveStrength.Low => "快速档",
                SolveStrength.High => "强力档",
                _ => "均衡档"
            };
        }

        private async void ShowResultReport(SeatingResult result, ClassGroup snapshot, bool allowLocate)
        {
            await DialogHelper.RunGuardedAsync(XamlRoot, "排座报告",
                () => ShowResultReportCoreAsync(result, snapshot, allowLocate));
        }

        private async Task ShowResultReportCoreAsync(SeatingResult result, ClassGroup snapshot, bool allowLocate)
        {
            if (result == null) return;
            bool timedOut = result.StopReason == SolveStopReason.TimeLimit;
            // 历史结果必须使用当时捕获的轻量班级快照生成座位图与违规位置；
            // 只有仍对应当前布局的最新结果才允许点击“定位”跳回座位图。
            Action<int, int> locate = null;
            if (allowLocate && _locateSeat != null)
                locate = (row, col) => _locateSeat(row, col);
            string exportDirectory = ReportExportPolicy.ResolveDirectory(
                _state.FilePath, AppSettings.GetDefaultDataDirectory());
            // 没有“定位”链接时说明原因，否则用户会在违规卡片上找一个不存在的入口。
            string locateNote = locate == null && !allowLocate ? ArrangeResultText.HistoryLocateNote : null;
            await SeatingReportDialog.ShowAsync(XamlRoot, _hwnd, result, snapshot ?? _state.Class,
                timedOut, locate, (string msg) => _state.RaiseStatus(msg), exportDirectory, locateNote);
        }

        private void BtnLatestReport_Click(object sender, RoutedEventArgs e)
        {
            SeatingResult latest = _state.LastArrangeResult;
            if (latest != null)
            {
                AppState.ResultHistoryEntry latestEntry = null;
                foreach (AppState.ResultHistoryEntry entry in _state.ResultHistory)
                {
                    if (ReferenceEquals(entry.Result, latest)) { latestEntry = entry; break; }
                }
                ShowResultReport(latest, latestEntry?.Snapshot ?? _state.Class, true);
                return;
            }
            if (_state.ResultHistory.Count > 0)
            {
                AppState.ResultHistoryEntry entry = _state.ResultHistory[0];
                ShowResultReport(entry.Result, entry.Snapshot, false);
            }
        }

        private void BtnCopyHistory_Click(object sender, RoutedEventArgs e)
        {
            if (_state.ResultHistory.Count == 0)
            {
                _state.RaiseStatus("还没有排座结果历史可复制");
                return;
            }
            StringBuilder sb = new();
            sb.AppendLine("排座结果历史 · " + (string.IsNullOrEmpty(_state.Class?.Name) ? "未命名班级" : _state.Class.Name));
            foreach (AppState.ResultHistoryEntry entry in _state.ResultHistory)
            {
                sb.AppendLine(DescribeHistoryRow(entry));
            }
            if (ClipboardHelper.SetText(sb.ToString()))
                _state.RaiseStatus("已复制 " + _state.ResultHistory.Count + " 条排座结果历史");
            else
                _state.RaiseStatus(WorkflowText.CopyFailedStatus);
        }

        #endregion

        private void BuildFairnessStats(Classroom room, List<Student> students,
            List<SeatingSnapshot> history)
        {
            FairnessHost.Children.Clear();
            _report.AppendLine();
            _report.AppendLine("【公平性累计】");

            if (history == null || history.Count == 0)
            {
                LblFairnessHint.Text = "还没有历史快照；保存快照或开启“自动排座后保存快照”并排座几次后即可看到累计公平性。";
                AddPlaceholder(FairnessHost, "暂无历史数据");
                _report.AppendLine("暂无历史快照。");
                return;
            }

            int frontRows = FairnessAnalyzer.FrontRowCount(room.Rows);
            int backRows = FairnessAnalyzer.BackRowCount(room.Rows);
            string bandText = backRows > 0
                ? "前 " + frontRows + " 排 / 后 " + backRows + " 排"
                : "仅 1 排（只计前排）";
            LblFairnessHint.Text = "共 " + history.Count + " 份历史快照；数据来源为当前班级快照列表（手动保存，以及开启“自动排座后保存快照”时排座生成，兼容旧文件自动快照），不是会话内排座结果历史，也不是文档自动保存；开头的连续相同布局快照与当前布局不计入。"
                + "当前教室前排=" + bandText + "（各快照按自身排数约 1/3、至少 1 排划分）；停在用座位上的记录不计入。"
                + "有历史样本的学生按前后排次数差从大到小排列（同差按平均排号、姓名）；无历史样本但当前已入座的学生列在末尾并显示当前排号；最多显示前 60 名。";
            _report.AppendLine("数据来源：当前班级快照 " + history.Count + " 份（手动保存/自动排座生成，兼容旧文件自动快照；不含会话内排座结果历史与文档自动保存；开头连续相同布局与当前布局已排除）；前/后排各取约 1/3 排（当前教室" + bandText + "）；停在用座位上的记录不计入。");
            _report.AppendLine("排序：有历史样本者按前后排次数差从大到小（同差按平均排号、姓名），无历史样本者列在末尾。");

            List<StudentFairness> list = FairnessAnalyzer.Analyze(room, students, history);
            FairnessAnalyzer.SortForDisplay(list);

            List<StudentFairness> eligible = [];
            foreach (StudentFairness f in list)
            {
                // 既没有历史样本、当前也未入座的学生没有任何可展示的数据。
                if (f.Samples == 0 && f.AvgRow <= 0) continue;
                eligible.Add(f);
            }

            SeatPalette palette = Visuals.Palette(this);
            const int fairnessLimit = 60;
            int shown = 0;
            foreach (StudentFairness f in eligible)
            {
                if (shown >= fairnessLimit) break;
                string value = StatsDisplayFormatter.FairnessValue(f);
                double ratio = f.Samples <= 0
                    ? 0
                    : (room.Rows <= 1 ? 0.5 : 1.0 - (f.AvgRow - 1) / (room.Rows - 1));
                Color color = f.Samples <= 0
                    ? palette.StatEmpty
                    : (f.Imbalance >= 2 ? palette.VisionAlert : palette.StatGroup);
                AddStatRow(FairnessHost, f.Name, value, ratio, color, StatsDisplayFormatter.FairnessTooltip(f),
                    valueWidth: 260, wrapValue: true);
                _report.AppendLine(StatsDisplayFormatter.FairnessReportLine(f));
                shown++;
            }

            if (shown == 0)
            {
                AddPlaceholder(FairnessHost, "暂无入座学生");
                _report.AppendLine("暂无入座学生。");
            }
            else if (eligible.Count > shown)
            {
                string more = "… 另有 " + (eligible.Count - shown) + " 名学生未显示（按差距从大到小仅列出前 "
                    + shown + " 名）";
                AddPlaceholder(FairnessHost, more);
                _report.AppendLine("… 另有 " + (eligible.Count - shown) + " 名学生未列出（仅列出前 "
                    + shown + " 名）。");
            }
        }

        private void BuildSnapshotDiff(Classroom room, List<Student> students,
            List<SeatingSnapshot> history)
        {
            DiffHost.Children.Clear();
            _report.AppendLine();
            _report.AppendLine("【与上一快照对比】");

            if (history == null || history.Count == 0)
            {
                AddPlaceholder(DiffHost, "还没有历史快照可对比");
                _report.AppendLine("暂无历史快照。");
                return;
            }

            SnapshotDiff diff = FairnessAnalyzer.Diff(room, students, history[0]);
            string name = string.IsNullOrEmpty(diff.SnapshotName) ? "上一份快照" : diff.SnapshotName;
            string when = diff.SnapshotTime == DateTime.MinValue
                ? "" : "（" + diff.SnapshotTime.ToString("MM-dd HH:mm", CultureInfo.InvariantCulture) + "）";
            string avgDelta = StatsDisplayFormatter.MetricChange(diff.AvgRowDelta);
            AddPlaceholder(DiffHost, "对比：" + name + when);
            AddPlaceholder(DiffHost, "未变 " + diff.Unchanged + " · 调整 " + diff.Moved
                + "（前移 " + diff.Forward + " / 后移 " + diff.Backward + " / 平移 " + diff.Sideways + "）"
                + " · 新增 " + diff.Added + " · 移除 " + diff.Removed);
            AddPlaceholder(DiffHost, "平均排号变化 " + avgDelta + " 排（仅统计两处均有效入座的 "
                + diff.Common + " 人） · 换同桌 " + diff.DeskmateChanged + " 人");

            _report.AppendLine("对比：" + name + when);
            _report.AppendLine("未变 " + diff.Unchanged + "，调整 " + diff.Moved
                + "（前移 " + diff.Forward + " / 后移 " + diff.Backward + " / 平移 " + diff.Sideways + "），新增 "
                + diff.Added + "，移除 " + diff.Removed + "，换同桌 " + diff.DeskmateChanged + " 人。");
            _report.AppendLine("平均排号变化 " + avgDelta + " 排（仅统计两处均有效入座的 "
                + diff.Common + " 人）。");

            if (diff.Moves.Count == 0)
            {
                AddPlaceholder(DiffHost, "没有学生发生换排或换列");
                _report.AppendLine("没有学生发生换排或换列。");
            }
            else
            {
                int shown = 0;
                foreach (StudentMove move in diff.Moves)
                {
                    string dir = move.DeltaRow < 0 ? "前移" : (move.DeltaRow > 0 ? "后移" : "平移");
                    string line = move.Name + "：" + dir + "，第 " + move.FromRow + " 排第 "
                        + move.FromColumn + " 列 → 第 " + move.ToRow + " 排第 " + move.ToColumn + " 列"
                        + (move.DeskmateChanged ? "（换同桌）" : "");
                    _report.AppendLine(line);
                    if (shown < 15)
                    {
                        AddPlaceholder(DiffHost, "· " + move.Name + "  " + dir + "  " + move.FromRow + "排"
                            + move.FromColumn + "列 → " + move.ToRow + "排" + move.ToColumn + "列"
                            + (move.DeskmateChanged ? "（换同桌）" : ""));
                        shown++;
                    }
                }
                if (diff.Moves.Count > shown)
                    AddPlaceholder(DiffHost, "… 另有 " + (diff.Moves.Count - shown) + " 人变动");
            }
        }

        #endregion

        #region 跨快照指标

        private void SetupMetricControls()
        {
            CboMetric.Items.Add("排号（1 = 靠讲台）");
            CboMetric.Items.Add("列号（1 = 最左）");
            CboMetric.Items.Add("与参照同学的距离");
            CboMetric.Items.Add("与参照同学的排距");
            CboMetric.Items.Add("与参照同学的列距");
            CboMetric.SelectedIndex = 0;
            CboMetric.SelectionChanged += MetricSelection_Changed;
            CboMetricSubject.SelectionChanged += MetricSelection_Changed;
            CboMetricAnchor.SelectionChanged += MetricSelection_Changed;
            _metricUiReady = true;
        }

        private void MetricSelection_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (!_metricUiReady) return;
            if (!(sender is ComboBox combo)) return;
            if (combo == CboMetric)
            {
                UpdateMetricAnchorState();
                RebuildMetricSeries();
            }
            else if (combo == CboMetricSubject)
            {
                RebuildMetricSeries();
            }
            else if (combo == CboMetricAnchor)
            {
                RebuildMetricSeries();
            }
        }

        private SnapshotMetricKind CurrentMetric
        {
            get { return (SnapshotMetricKind)Math.Max(0, CboMetric.SelectedIndex); }
        }

        private bool MetricNeedsAnchor
        {
            get { return CurrentMetric != SnapshotMetricKind.RowNo && CurrentMetric != SnapshotMetricKind.ColumnNo; }
        }

        private string CurrentMetricName
        {
            get
            {
                if (CboMetric.SelectedItem is string text) return text;
                return CboMetric.SelectedIndex switch
                {
                    1 => "列号",
                    2 => "与参照同学的距离",
                    3 => "与参照同学的排距",
                    4 => "与参照同学的列距",
                    _ => "排号",
                };
            }
        }

        private void UpdateMetricAnchorState()
        {
            CboMetricAnchor.IsEnabled = MetricNeedsAnchor;
        }

        private static string SelectedMetricId(ComboBox combo, List<string> ids)
        {
            int index = combo.SelectedIndex;
            return index >= 0 && index < ids.Count ? ids[index] : "";
        }

        private void BuildCrossSnapshotMetrics()
        {
            _metricSnapshots.Clear();
            // 先按创建时间归一成“新→旧”，再倒序得到折线图需要的“旧→新”：
            // 快照列表通常已按新→旧存储，但旧文件或被外部改写的列表未必如此，
            // 直接依赖存储顺序会让趋势方向与“变化（最新−最早）”算反。
            foreach (SeatingSnapshot snap in SeatingSnapshotQuery.OrderNewestFirst(
                _state.Class?.Snapshots))
            {
                if (!StatsSnapshotMetrics.HasAnyActiveAssignment(snap)) continue;
                _metricSnapshots.Add(snap);
            }
            _metricSnapshots.Reverse();

            _report.AppendLine();
            _report.AppendLine("【跨快照指标】");
            RebuildMetricSelectors();
            UpdateMetricAnchorState();
            RebuildMetricSeries();
        }

        private void RebuildMetricSelectors()
        {
            List<Student> students = _state.Class?.Students ?? [];
            string signature = StatsDisplayFormatter.StudentOptionSignature(students);
            if (string.Equals(signature, _metricStudentSignature, StringComparison.Ordinal)) return;
            string previousSubject = SelectedMetricId(CboMetricSubject, _metricSubjectIds);
            string previousAnchor = SelectedMetricId(CboMetricAnchor, _metricAnchorIds);

            _metricUiReady = false;
            try
            {
                _metricSubjectIds.Clear();
                CboMetricSubject.Items.Clear();
                _metricSubjectIds.Add("");
                CboMetricSubject.Items.Add("全班平均");
                foreach (Student s in students)
                {
                    if (s == null) continue;
                    _metricSubjectIds.Add(s.Id);
                    CboMetricSubject.Items.Add(s.Name);
                }

                _metricAnchorIds.Clear();
                CboMetricAnchor.Items.Clear();
                foreach (Student s in students)
                {
                    if (s == null) continue;
                    _metricAnchorIds.Add(s.Id);
                    CboMetricAnchor.Items.Add(s.Name);
                }

                int subjectIndex = _metricSubjectIds.IndexOf(previousSubject);
                if (subjectIndex < 0) subjectIndex = 0;
                CboMetricSubject.SelectedIndex = subjectIndex;

                int anchorIndex = _metricAnchorIds.IndexOf(previousAnchor);
                if (anchorIndex < 0) anchorIndex = 0;
                CboMetricAnchor.SelectedIndex = _metricAnchorIds.Count > 0 ? anchorIndex : -1;
                _metricStudentSignature = signature;
            }
            finally
            {
                _metricUiReady = true;
            }
        }

        private void RebuildMetricSeries()
        {
            _metricSamples.Clear();
            _metricLabels.Clear();
            MetricTableHost.Children.Clear();
            MetricCanvas.Children.Clear();
            _metricChartMessage = "";

            string subjectId = SelectedMetricId(CboMetricSubject, _metricSubjectIds);
            string anchorId = SelectedMetricId(CboMetricAnchor, _metricAnchorIds);
            SnapshotMetricKind metric = CurrentMetric;
            bool needsAnchor = MetricNeedsAnchor;
            string subjectName = string.IsNullOrEmpty(subjectId)
                ? "全班平均" : (CboMetricSubject.SelectedItem as string ?? "学生");
            string anchorName = needsAnchor
                ? " · 参照 " + (CboMetricAnchor.SelectedItem as string ?? "未选择")
                : "";
            string prefix = "指标：" + CurrentMetricName + anchorName + " · 对象：" + subjectName;

            if (_metricSnapshots.Count == 0)
            {
                // 班级里有快照、但每份快照都没有停在在用座位上的学生时，不能说“还没有快照”。
                int totalSnapshots = _state.Class?.Snapshots?.Count ?? 0;
                string emptyText = totalSnapshots > 0
                    ? totalSnapshots + " 份快照里都没有停在在用座位上的学生，暂无可统计的快照"
                    : "还没有快照可供统计";
                string noSnapshotHint = totalSnapshots > 0
                    ? "先排座并保存快照，再回来查看变化趋势"
                    : "保存几次快照后即可查看变化趋势";
                LblMetricSummary.Text = prefix + " · " + emptyText;
                AddPlaceholder(MetricTableHost, noSnapshotHint);
                ShowChartPlaceholder(noSnapshotHint);
                _report.AppendLine(prefix + "：" + emptyText + "。");
                return;
            }

            if (needsAnchor && string.IsNullOrEmpty(anchorId))
            {
                string noAnchorText = _metricAnchorIds.Count == 0
                    ? "班级名单里还没有学生，无法选择参照同学。"
                    : "请选择参照同学后再查看距离类指标。";
                LblMetricSummary.Text = prefix + " · " + noAnchorText;
                const string noAnchorHint = "暂无可统计的数据";
                AddPlaceholder(MetricTableHost, noAnchorHint);
                ShowChartPlaceholder(noAnchorHint);
                _report.AppendLine(prefix + "：" + noAnchorText);
                return;
            }

            // 统计对象与参照同学是同一人时距离恒为 0，自动改选另一名参照同学。
            if (needsAnchor && !string.IsNullOrEmpty(subjectId) && subjectId == anchorId)
            {
                int replacement = -1;
                for (int i = 0; i < _metricAnchorIds.Count; i++)
                {
                    if (_metricAnchorIds[i] != subjectId)
                    {
                        replacement = i;
                        break;
                    }
                }
                if (replacement < 0)
                {
                    string samePrefix = "指标：" + CurrentMetricName + " · 参照 "
                        + (CboMetricAnchor.SelectedItem as string ?? "未选择") + " · 对象：" + subjectName;
                    LblMetricSummary.Text = samePrefix + " · 统计对象与参照同学是同一人，距离恒为 0；请改选其他参照同学。";
                    const string sameHint = "暂无可统计的数据";
                    AddPlaceholder(MetricTableHost, sameHint);
                    ShowChartPlaceholder(sameHint);
                    _report.AppendLine(samePrefix + "：统计对象与参照同学是同一人，距离恒为 0。");
                    return;
                }
                _metricUiReady = false;
                try { CboMetricAnchor.SelectedIndex = replacement; }
                finally { _metricUiReady = true; }
                anchorId = _metricAnchorIds[replacement];
            }

            anchorName = needsAnchor
                ? " · 参照 " + (CboMetricAnchor.SelectedItem as string ?? "未选择")
                : "";
            prefix = "指标：" + CurrentMetricName + anchorName + " · 对象：" + subjectName;

            double[] metricValues = StatsSnapshotMetrics.ComputeSeries(_metricSnapshots, subjectId, anchorId, metric);
            for (int i = 0; i < _metricSnapshots.Count; i++)
            {
                _metricSamples.Add(new MetricSample
                {
                    Snapshot = _metricSnapshots[i],
                    Value = i < metricValues.Length ? metricValues[i] : double.NaN
                });
            }
            // 趋势图标签、数据点悬停文案与“最近取值”/复制报告共用同一份简称（同分钟多份快照时可区分）。
            RefreshMetricLabels();

            List<double> valid = [];
            foreach (MetricSample sample in _metricSamples)
            {
                if (!double.IsNaN(sample.Value)) valid.Add(sample.Value);
            }

            if (valid.Count == 0)
            {
                LblMetricSummary.Text = prefix + " · 所选对象在现有快照中都没有有效座位记录（停用座位不计入）";
                const string noDataHint = "没有可统计的数据";
                AddPlaceholder(MetricTableHost, noDataHint);
                ShowChartPlaceholder(noDataHint);
                _report.AppendLine(prefix + "：所选对象在现有快照中未入座（或只在停用座位上）。");
                return;
            }

            double mean = StatsSnapshotMetrics.Mean(valid);
            double median = StatsSnapshotMetrics.Median(valid);
            double min = valid[0];
            double max = valid[0];
            foreach (double value in valid)
            {
                if (value < min) min = value;
                if (value > max) max = value;
            }
            double change = valid[valid.Count - 1] - valid[0];

            LblMetricSummary.Text = string.Format(CultureInfo.InvariantCulture,
                "{0} · 样本 {1}/{2} 份快照 · 平均 {3} · 中位数 {4} · 最低 {5} · 最高 {6} · 变化（最新−最早） {7}",
                prefix, valid.Count, _metricSnapshots.Count,
                StatsDisplayFormatter.MetricTwoDecimals(mean),
                StatsDisplayFormatter.MetricTwoDecimals(median),
                StatsDisplayFormatter.MetricTwoDecimals(min),
                StatsDisplayFormatter.MetricTwoDecimals(max),
                StatsDisplayFormatter.MetricChange(change));

            _report.AppendLine(prefix + "：样本 " + valid.Count + "/" + _metricSnapshots.Count + " 份快照。");
            _report.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "平均 {0}，中位数 {1}，最低 {2}，最高 {3}，变化 {4}。",
                StatsDisplayFormatter.MetricTwoDecimals(mean),
                StatsDisplayFormatter.MetricTwoDecimals(median),
                StatsDisplayFormatter.MetricTwoDecimals(min),
                StatsDisplayFormatter.MetricTwoDecimals(max),
                StatsDisplayFormatter.MetricChange(change)));

            if (valid.Count < 2)
            {
                ShowChartPlaceholder("至少需要 2 份有效快照才能绘制趋势线");
            }
            else
            {
                _metricChartMessage = "";
                RedrawMetricChart();
            }

            BuildMetricTable(metric, subjectId, anchorId, needsAnchor);
        }

        private void BuildMetricTable(SnapshotMetricKind metric, string subjectId, string anchorId, bool needsAnchor)
        {
            const int recentLimit = 12;
            if (!string.IsNullOrEmpty(subjectId))
            {
                // 单个对象：列出最近几份有记录的快照取值，跳过未入座/停用座位快照，避免被最近空白快照挤掉。
                int validCount = 0;
                List<int> recentIndices = [];
                for (int i = _metricSamples.Count - 1; i >= 0; i--)
                {
                    if (double.IsNaN(_metricSamples[i].Value)) continue;
                    validCount++;
                    if (recentIndices.Count < recentLimit) recentIndices.Add(i);
                }
                recentIndices.Reverse();
                StringBuilder recent = new();
                foreach (int index in recentIndices)
                {
                    MetricSample sample = _metricSamples[index];
                    if (recent.Length > 0) recent.Append(" · ");
                    recent.Append(MetricLabel(index))
                        .Append(' ').Append(StatsDisplayFormatter.MetricValue(sample.Value));
                }
                string header = StatsDisplayFormatter.MetricRecentHeader(validCount, recentIndices.Count);
                string text = recent.Length > 0 ? header + recent : "现有快照中没有该学生的有效座位记录";
                AddPlaceholder(MetricTableHost, text);
                _report.AppendLine(text);
                return;
            }

            // 全班平均：逐个学生计算各自的平均/中位数，按平均值从高到低排列。
            List<Student> students = _state.Class?.Students ?? [];
            List<StatsSnapshotMetrics.StudentMetricSummary> rows =
                StatsSnapshotMetrics.BuildStudentSummaries(_metricSnapshots, students, anchorId, metric, needsAnchor);

            if (rows.Count == 0)
            {
                string emptyText = "现有快照中没有当前学生名单的有效座位记录";
                AddPlaceholder(MetricTableHost, emptyText);
                _report.AppendLine(emptyText);
                return;
            }

            rows.Sort((StatsSnapshotMetrics.StudentMetricSummary a, StatsSnapshotMetrics.StudentMetricSummary b) =>
            {
                int cmp = b.Mean.CompareTo(a.Mean);
                if (cmp != 0) return cmp;
                return string.Compare(a.Student.Name, b.Student.Name, StringComparison.CurrentCulture);
            });

            const int rowLimit = 60;
            string tableHeader = "每名学生（共 " + rows.Count + " 名有有效记录，按平均从高到低"
                + (rows.Count > rowLimit ? "，最多显示前 " + rowLimit + " 名" : "") + "）：";
            AddPlaceholder(MetricTableHost, tableHeader);
            _report.AppendLine(tableHeader);
            int shown = 0;
            foreach (StatsSnapshotMetrics.StudentMetricSummary row in rows)
            {
                string text = row.Student.Name + "：样本 " + row.Samples + "/" + _metricSnapshots.Count
                    + " · 平均 " + StatsDisplayFormatter.MetricTwoDecimals(row.Mean)
                    + " · 中位 " + StatsDisplayFormatter.MetricTwoDecimals(row.Median)
                    + " · 区间 " + StatsDisplayFormatter.MetricValue(row.Min) + "–" + StatsDisplayFormatter.MetricValue(row.Max)
                    + " · 变化 " + StatsDisplayFormatter.MetricChange(row.Change);
                AddPlaceholder(MetricTableHost, text);
                _report.AppendLine(text);
                if (++shown >= rowLimit) break;
            }
            if (rows.Count > shown)
            {
                string more = "… 另有 " + (rows.Count - shown) + " 名学生未显示";
                AddPlaceholder(MetricTableHost, more);
                _report.AppendLine(more);
            }
        }

        private void ShowChartPlaceholder(string text)
        {
            _metricChartMessage = text ?? "";
            MetricCanvas.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);
            TextBlock block = new()
            {
                Text = _metricChartMessage,
                FontSize = 12,
                Foreground = Visuals.Brush(palette.SeatSubText),
                TextWrapping = TextWrapping.Wrap
            };
            AutomationProperties.SetName(block, _metricChartMessage);
            double width = MetricChartHost.ActualWidth;
            if (width > 24) block.Width = width - 20;
            Canvas.SetLeft(block, 10);
            Canvas.SetTop(block, 60);
            MetricCanvas.Children.Add(block);
        }

        private void MetricChart_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            RedrawMetricChart();
        }

        /// <summary>
        /// 为有有效取值样本的快照生成互不重复简称：同一分钟内保存的多份快照（连续排座、批量保存）
        /// 补到秒、仍重复再补 #n，避免趋势图 X 轴与悬停出现两个完全相同、读屏也念成一样的标签。
        /// </summary>
        private void RefreshMetricLabels()
        {
            _metricLabels.Clear();
            for (int i = 0; i < _metricSamples.Count; i++) _metricLabels.Add("");
            List<SeatingSnapshot> snapshots = [];
            List<int> indexes = [];
            for (int i = 0; i < _metricSamples.Count; i++)
            {
                MetricSample sample = _metricSamples[i];
                if (sample == null || double.IsNaN(sample.Value)) continue;
                snapshots.Add(sample.Snapshot);
                indexes.Add(i);
            }
            List<string> labels = StatsDisplayFormatter.SnapshotLabels(snapshots, indexes);
            for (int i = 0; i < labels.Count && i < indexes.Count; i++)
            {
                if (indexes[i] >= 0 && indexes[i] < _metricLabels.Count) _metricLabels[indexes[i]] = labels[i];
            }
        }

        private string MetricLabel(int sampleIndex)
        {
            if (sampleIndex >= 0 && sampleIndex < _metricLabels.Count
                && !string.IsNullOrEmpty(_metricLabels[sampleIndex])) return _metricLabels[sampleIndex];
            MetricSample sample = sampleIndex >= 0 && sampleIndex < _metricSamples.Count
                ? _metricSamples[sampleIndex] : null;
            return StatsDisplayFormatter.SnapshotShortName(sample?.Snapshot, sampleIndex);
        }

        private void RedrawMetricChart()
        {
            MetricCanvas.Children.Clear();
            if (!string.IsNullOrEmpty(_metricChartMessage))
            {
                ShowChartPlaceholder(_metricChartMessage);
                return;
            }
            SeatPalette palette = Visuals.Palette(this);

            // 直接使用 RebuildMetricSeries 统一计算的样本，避免窗口尺寸/主题变化时重算并覆盖
            // “缺少参照同学/对象与参照相同”等无效状态的占位提示与会话复制数据。
            List<double> values = [];
            List<int> sampleIndices = [];
            for (int i = 0; i < _metricSamples.Count; i++)
            {
                MetricSample sample = _metricSamples[i];
                if (sample != null && !double.IsNaN(sample.Value))
                {
                    values.Add(sample.Value);
                    sampleIndices.Add(i);
                }
            }

            if (values.Count < 2)
            {
                ShowChartPlaceholder("至少需要 2 份有效快照才能绘制趋势线");
                return;
            }

            double width = MetricChartHost.ActualWidth;
            double height = MetricChartHost.ActualHeight;
            if (width < 120 || height < 80) return;

            StatsChartLayout.AxisRange(values, out double min, out double max);

            double left = StatsChartLayout.LeftGutter, right = StatsChartLayout.RightGutter;
            double top = StatsChartLayout.TopGutter, bottom = StatsChartLayout.BottomGutter;
            double plotWidth = Math.Max(10, width - left - right);
            double plotHeight = Math.Max(10, height - top - bottom);

            // 三条水平网格线 + 数值刻度
            for (int i = 0; i <= 2; i++)
            {
                double gy = top + plotHeight * i / 2.0;
                Line grid = new()
                {
                    X1 = left,
                    X2 = left + plotWidth,
                    Y1 = gy,
                    Y2 = gy,
                    Stroke = Visuals.Brush(palette.StatTrack),
                    StrokeThickness = 1
                };
                MetricCanvas.Children.Add(grid);

                TextBlock label = new()
                {
                    Text = StatsDisplayFormatter.AxisTick(max - (max - min) * i / 2.0),
                    FontSize = 10,
                    Foreground = Visuals.Brush(palette.SeatSubText)
                };
                Canvas.SetLeft(label, 4);
                Canvas.SetTop(label, gy - 8);
                MetricCanvas.Children.Add(label);
            }

            double mean = StatsSnapshotMetrics.Mean(values);
            double meanY = top + plotHeight * (1 - (mean - min) / (max - min));
            Line meanLine = new()
            {
                X1 = left,
                X2 = left + plotWidth,
                Y1 = meanY,
                Y2 = meanY,
                Stroke = Visuals.Brush(palette.StatOk),
                StrokeThickness = 1.5,
                StrokeDashArray = new DoubleCollection { 4, 3 }
            };
            MetricCanvas.Children.Add(meanLine);

            double[] xs = new double[values.Count];
            double[] ys = new double[values.Count];
            for (int i = 0; i < values.Count; i++)
            {
                xs[i] = left + plotWidth * i / (values.Count - 1);
                ys[i] = top + plotHeight * (1 - (values[i] - min) / (max - min));
            }

            for (int i = 1; i < values.Count; i++)
            {
                Line segment = new()
                {
                    X1 = xs[i - 1],
                    X2 = xs[i],
                    Y1 = ys[i - 1],
                    Y2 = ys[i],
                    Stroke = Visuals.Brush(palette.StatGroup),
                    StrokeThickness = 2
                };
                MetricCanvas.Children.Add(segment);
            }

            string metricLabel = CurrentMetricName + (MetricNeedsAnchor
                ? "（参照 " + (CboMetricAnchor.SelectedItem as string ?? "") + "）"
                : "");
            for (int i = 0; i < values.Count; i++)
            {
                Ellipse dot = new()
                {
                    Width = 6,
                    Height = 6,
                    Fill = Visuals.Brush(palette.StatGroup)
                };
                int sampleIndex = sampleIndices[i];
                string pointText = MetricLabel(sampleIndex)
                    + " · " + metricLabel + " " + StatsDisplayFormatter.MetricValue(values[i]);
                ToolTipService.SetToolTip(dot, pointText);
                AutomationProperties.SetName(dot, pointText);
                Canvas.SetLeft(dot, xs[i] - 3);
                Canvas.SetTop(dot, ys[i] - 3);
                MetricCanvas.Children.Add(dot);
            }

            // X 轴时间标签：最多 6 个、首尾始终显示，并按画布实际宽度逐条校验占位间距，
            // 窄窗口或高 DPI 缩放下自动减少条数，避免标签互相压字或被钳到同一位置。
            List<int> labelIndices = StatsChartLayout.PickLabelIndices(xs, width);
            foreach (int index in labelIndices)
            {
                int sampleIndex = sampleIndices[index];
                TextBlock label = new()
                {
                    Text = MetricLabel(sampleIndex),
                    FontSize = 10,
                    Foreground = Visuals.Brush(palette.SeatSubText)
                };
                Canvas.SetLeft(label, StatsChartLayout.LabelLeft(index, xs.Length, xs[index], width));
                Canvas.SetTop(label, top + plotHeight + 6);
                MetricCanvas.Children.Add(label);
            }

            string meanText = StatsDisplayFormatter.MetricTwoDecimals(mean);
            TextBlock legend = new()
            {
                Text = "平均 " + meanText,
                FontSize = 10,
                Foreground = Visuals.Brush(palette.StatOk)
            };
            ToolTipService.SetToolTip(legend, "绿色虚线为有效样本平均值 " + meanText);
            AutomationProperties.SetName(legend, "平均值 " + meanText);
            Canvas.SetLeft(legend, left + 4);
            Canvas.SetTop(legend, Math.Max(0, meanY - 16));
            MetricCanvas.Children.Add(legend);

            TextBlock seriesLegend = new()
            {
                Text = "指标值",
                FontSize = 10,
                Foreground = Visuals.Brush(palette.StatGroup)
            };
            ToolTipService.SetToolTip(seriesLegend, "蓝绿色实线为每次快照的有效样本取值；悬停圆点可查看快照时间与数值");
            AutomationProperties.SetName(seriesLegend, "指标值折线");
            Canvas.SetLeft(seriesLegend, Math.Max(left, left + plotWidth - 44));
            Canvas.SetTop(seriesLegend, 0);
            MetricCanvas.Children.Add(seriesLegend);
        }

        private void BtnCopyMetric_Click(object sender, RoutedEventArgs e)
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus("当前没有打开的班级，无法复制指标数据");
                return;
            }
            // 与“复制统计结果”一致：座位变动后的刷新有节流延迟，复制前先按当前文档重算指标样本；
            // 立即刷新会取消挂起的自动刷新定时器，避免随后重复全量计算。
            RefreshStatsImmediately();
            bool hasValidSample = false;
            foreach (MetricSample sample in _metricSamples)
            {
                if (sample != null && !double.IsNaN(sample.Value)) { hasValidSample = true; break; }
            }
            if (!hasValidSample)
            {
                _state.RaiseStatus("暂无跨快照指标数据可复制");
                return;
            }
            string subjectId = SelectedMetricId(CboMetricSubject, _metricSubjectIds);
            string anchorId = SelectedMetricId(CboMetricAnchor, _metricAnchorIds);
            string subjectName = string.IsNullOrEmpty(subjectId) ? "全班平均" : (CboMetricSubject.SelectedItem as string ?? "学生");
            string anchorName = MetricNeedsAnchor ? (CboMetricAnchor.SelectedItem as string ?? "") : "";

            List<double> valid = [];
            foreach (MetricSample sample in _metricSamples)
            {
                if (sample != null && !double.IsNaN(sample.Value)) valid.Add(sample.Value);
            }
            StringBuilder sb = new();
            sb.Append("指标,").Append(ClipboardText.CsvField(CurrentMetricName)).Append('\n');
            if (MetricNeedsAnchor) sb.Append("参照同学,").Append(ClipboardText.CsvField(anchorName)).Append('\n');
            sb.Append("统计对象,").Append(ClipboardText.CsvField(subjectName)).Append('\n');
            sb.Append("有效样本,").Append(valid.Count).Append(" / ").Append(_metricSamples.Count).Append('\n');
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
            sb.Append("快照,时间,数值,状态\n");
            for (int i = 0; i < _metricSamples.Count; i++)
            {
                MetricSample sample = _metricSamples[i];
                bool sampleValid = sample != null && !double.IsNaN(sample.Value);
                DateTime sampleTime = sample?.Snapshot?.CreateTime ?? DateTime.MinValue;
                string time = sampleTime == DateTime.MinValue
                    ? "" : sampleTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                sb.Append('#').Append(i + 1).Append(',')
                    .Append(ClipboardText.CsvField(time)).Append(',')
                    .Append(StatsDisplayFormatter.MetricValue(sampleValid ? sample.Value : double.NaN)).Append(',')
                    .Append(sampleValid ? "有效" : "未入座或停用")
                    .Append('\n');
            }

            if (ClipboardHelper.SetText(sb.ToString()))
                _state.RaiseStatus("已复制跨快照指标数据");
            else
                _state.RaiseStatus(WorkflowText.CopyFailedStatus);
        }

        #endregion

        #region 每排 / 小组 / 性别

        private void BuildRowStats(StatsSeatBreakdown breakdown)
        {
            RowStatsHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            int rows = breakdown.Rows;
            int[] counts = breakdown.RowSeated;
            int[] capacity = breakdown.RowCapacity;

            if (rows == 0)
            {
                AddPlaceholder(RowStatsHost, "暂无座位数据");
                _report.AppendLine("【每排分布】");
                _report.AppendLine("暂无座位数据。");
                _report.AppendLine();
                return;
            }

            _report.AppendLine("【每排分布】");
            for (int r = 0; r < rows; r++)
            {
                // 按班级方向换算成“第几排（从讲台数起）”
                int rowNo = DisplayRowNo(r);
                string label = "第 " + rowNo + " 排";
                string value = counts[r] + " / " + capacity[r] + " 座";
                _report.AppendLine(label + "：" + value);
                Color color = counts[r] == 0 ? palette.StatEmpty : palette.StatGroup;
                AddStatRow(RowStatsHost, label, value,
                    StatsSeatBreakdown.BarRatio(counts[r], breakdown.RowSeatedMax), color);
            }

            int emptyRows = 0;
            for (int r = 0; r < rows; r++) if (counts[r] == 0) emptyRows++;
            string footerText = "共 " + rows + " 排 · 已入座 " + breakdown.Occupancy.Seated + " 人"
                + (emptyRows > 0 ? " · " + emptyRows + " 排为空" : "");
            _report.AppendLine(footerText);
            _report.AppendLine();
            TextBlock footer = new()
            {
                FontSize = 11,
                Foreground = Visuals.Brush(palette.SeatSubText),
                Margin = new Thickness(0, 4, 0, 0),
                Text = footerText
            };
            RowStatsHost.Children.Add(footer);
        }

        private static int DisplayRowNo(int row)
        {
            // 与座位图轴标、悬停提示、CSV 导出保持一致：row 0 是靠讲台的第一排。
            return row + 1;
        }

        private void BuildGroupStats(StatsSeatBreakdown breakdown)
        {
            GroupStatsHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            List<string> order = [.. breakdown.GroupOrder];
            Dictionary<string, int> total = breakdown.GroupTotal;
            Dictionary<string, int> seated = breakdown.GroupSeated;
            int listedCount = breakdown.ListedStudents;
            int seatedCount = breakdown.Occupancy.Seated;

            if (order.Count == 0)
            {
                AddPlaceholder(GroupStatsHost, "班级里还没有学生");
                string emptyFooter = "共 0 个小组 · 名单 0 人 · 已入座 " + seatedCount + " 人";
                AddFooter(GroupStatsHost, emptyFooter);
                _report.AppendLine("【小组分布】");
                _report.AppendLine("班级里还没有学生。");
                _report.AppendLine(emptyFooter + "。");
                _report.AppendLine();
                return;
            }

            order.Sort((string a, string b) => string.Compare(a, b, StringComparison.CurrentCulture));

            const int groupLimit = 60;
            int shown = 0;
            _report.AppendLine("【小组分布】");
            foreach (string g in order)
            {
                if (shown >= groupLimit) break;
                string value = seated[g] + " / " + total[g] + " 人";
                _report.AppendLine(g + "：" + value);
                // 条形与本行显示的首个数字（已入座人数）同基准，满格取各组已入座人数的最大值，
                // 与每排/性别/视力/身高分布一致；名单人数只在数值里体现，不再充当分母。
                AddStatRow(GroupStatsHost, g, value,
                    StatsSeatBreakdown.BarRatio(seated[g], breakdown.GroupSeatedMax), palette.StatOther);
                shown++;
            }
            string footerText = "共 " + order.Count + " 个小组 · 名单 " + listedCount + " 人 · 已入座 " + seatedCount + " 人"
                + (order.Count > shown
                    ? " · 另有 " + (order.Count - shown) + " 个小组未显示（按名称排序仅列出前 " + shown + " 个）"
                    : "");
            AddFooter(GroupStatsHost, footerText);
            _report.AppendLine(footerText + "。");
            _report.AppendLine();
        }

        private void BuildGenderStats(StatsSeatBreakdown breakdown, int unseated)
        {
            GenderStatsHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            int male = breakdown.Male;
            int female = breakdown.Female;
            int other = breakdown.Other;
            int unknown = breakdown.UnknownGender;
            int emptyActive = breakdown.EmptyActiveSeats;

            int total = male + female + other;
            if (total == 0)
            {
                string emptyText = StatsDisplayFormatter.GenderEmptyMessage(unknown);
                AddPlaceholder(GenderStatsHost, emptyText);
                if (unknown > 0)
                    AddStatRow(GenderStatsHost, "未填写", unknown + " 人", 0, palette.StatEmpty);
                if (emptyActive > 0)
                    AddStatRow(GenderStatsHost, "空座", emptyActive + " 个", 1, palette.StatEmpty);
                string emptyScope = StatsDisplayFormatter.GenderScope(unseated, unknown, total);
                AddFooter(GenderStatsHost, emptyScope);
                _report.AppendLine("【性别比例】");
                _report.AppendLine(emptyText + "。");
                if (unknown > 0) _report.AppendLine("未填写：" + unknown + " 人（未计入比例）");
                if (emptyActive > 0) _report.AppendLine("空座：" + emptyActive + " 个");
                _report.AppendLine(emptyScope + "。");
                _report.AppendLine();
                return;
            }

            int baseline = Math.Max(1, Math.Max(male, Math.Max(female, other)));
            // 满格取“男/女/其他”三项人数的最大值，用于比较各性别人数；“未填写”“空座”是辅助行，
            // 前者不计入比例（空条）、后者在不高于性别项时保持同一满格，比例口径与历史显示一致。
            _report.AppendLine("【性别比例】");
            _report.AppendLine("男生：" + male + " 人 · " + StatsDisplayFormatter.Percent(male, total));
            _report.AppendLine("女生：" + female + " 人 · " + StatsDisplayFormatter.Percent(female, total));
            if (other > 0) _report.AppendLine("其他：" + other + " 人 · " + StatsDisplayFormatter.Percent(other, total));
            if (unknown > 0) _report.AppendLine("未填写：" + unknown + " 人");
            if (emptyActive > 0) _report.AppendLine("空座：" + emptyActive + " 个");
            _report.AppendLine();
            AddStatRow(GenderStatsHost, "男生", male + " 人 · " + StatsDisplayFormatter.Percent(male, total),
                StatsSeatBreakdown.BarRatio(male, baseline), palette.StatMale);
            AddStatRow(GenderStatsHost, "女生", female + " 人 · " + StatsDisplayFormatter.Percent(female, total),
                StatsSeatBreakdown.BarRatio(female, baseline), palette.StatFemale);
            if (other > 0)
                AddStatRow(GenderStatsHost, "其他", other + " 人 · " + StatsDisplayFormatter.Percent(other, total),
                    StatsSeatBreakdown.BarRatio(other, baseline), palette.StatOther);
            if (unknown > 0)
                AddStatRow(GenderStatsHost, "未填写", unknown + " 人",
                    0, palette.StatEmpty);
            if (emptyActive > 0)
                AddStatRow(GenderStatsHost, "空座", emptyActive + " 个",
                    StatsSeatBreakdown.BarRatio(emptyActive, Math.Max(baseline, emptyActive)), palette.StatEmpty);

            string scope = StatsDisplayFormatter.GenderScope(unseated, unknown, total);
            AddFooter(GenderStatsHost, scope);
            _report.AppendLine(scope + "。");
            _report.AppendLine();
        }

        private static string DistributionScopeText(int unseated)
        {
            return "按已入座学生统计" + (unseated > 0 ? "（未入座 " + unseated + " 人未计入）" : "");
        }

        #endregion

        #region 视力 / 身高

        private void BuildVisionStats(StatsSeatBreakdown breakdown, int unseated)
        {
            VisionStatsHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            int[] bands = breakdown.VisionBands;
            int counted = breakdown.VisionCounted;
            int missing = breakdown.VisionMissing;

            if (counted == 0)
            {
                string emptyText = missing > 0
                    ? "暂无已填写的视力数据（" + missing + " 人未填写）" : "暂无已入座学生";
                string emptyFooter = StatsDisplayFormatter.DistributionFooter(unseated, missing, "视力");
                AddPlaceholder(VisionStatsHost, emptyText);
                AddFooter(VisionStatsHost, "视力低于 4.8 的学生建议安排前排 · " + emptyFooter);
                _report.AppendLine("【视力分布】");
                _report.AppendLine(emptyText + "。");
                _report.AppendLine(emptyFooter + "。");
                _report.AppendLine("视力低于 4.8 的学生建议安排前排。");
                _report.AppendLine();
                return;
            }

            int max = 1;
            foreach (int n in bands) max = Math.Max(max, n);

            Color[] colors =
            {
                palette.StatOk,
                palette.StatVisionMild,
                palette.StatVisionModerate,
                palette.StatBad
            };

            for (int i = 0; i < 4; i++)
            {
                AddStatRow(VisionStatsHost, VisionHelper.BandName(i),
                    bands[i] + " 人 · " + StatsDisplayFormatter.Percent(bands[i], counted),
                    StatsSeatBreakdown.BarRatio(bands[i], max), colors[i]);
            }

            _report.AppendLine("【视力分布】");
            for (int i = 0; i < 4; i++)
                _report.AppendLine(VisionHelper.BandName(i) + "：" + bands[i] + " 人 · " + StatsDisplayFormatter.Percent(bands[i], counted));
            if (missing > 0) _report.AppendLine("未填写：" + missing + " 人（未计入）");
            if (unseated > 0) _report.AppendLine("未入座：" + unseated + " 人（未计入）");
            _report.AppendLine(DistributionScopeText(unseated) + "。");
            _report.AppendLine("视力低于 4.8 的学生建议安排前排。");
            _report.AppendLine();

            AddFooter(VisionStatsHost, "视力低于 4.8 的学生建议安排前排 · "
                + StatsDisplayFormatter.DistributionFooter(unseated, missing, "视力"));
        }

        private void BuildHeightStats(StatsSeatBreakdown breakdown, int unseated)
        {
            HeightStatsHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            string[] names = { "150cm 以下", "150-159cm", "160-169cm", "170-179cm", "180cm 及以上" };
            int[] counts = breakdown.HeightBuckets;
            int counted = breakdown.HeightCounted;
            int missing = breakdown.HeightMissing;

            if (counted == 0)
            {
                string emptyText = missing > 0
                    ? "暂无已填写的身高数据（" + missing + " 人未填写）" : "暂无已入座学生";
                string emptyFooter = StatsDisplayFormatter.DistributionFooter(unseated, missing, "身高");
                AddPlaceholder(HeightStatsHost, emptyText);
                AddFooter(HeightStatsHost, emptyFooter);
                _report.AppendLine("【身高分布】");
                _report.AppendLine(emptyText + "。");
                _report.AppendLine(emptyFooter + "。");
                _report.AppendLine();
                return;
            }

            int max = 1;
            foreach (int n in counts) max = Math.Max(max, n);

            for (int i = 0; i < names.Length; i++)
            {
                AddStatRow(HeightStatsHost, names[i],
                    counts[i] + " 人 · " + StatsDisplayFormatter.Percent(counts[i], counted),
                    StatsSeatBreakdown.BarRatio(counts[i], max), palette.StatGroup);
            }

            _report.AppendLine("【身高分布】");
            for (int i = 0; i < names.Length; i++)
                _report.AppendLine(names[i] + "：" + counts[i] + " 人 · " + StatsDisplayFormatter.Percent(counts[i], counted));
            if (missing > 0) _report.AppendLine("未填写：" + missing + " 人（未计入）");
            if (unseated > 0) _report.AppendLine("未入座：" + unseated + " 人（未计入）");
            _report.AppendLine(DistributionScopeText(unseated) + "。");
            _report.AppendLine();

            AddFooter(HeightStatsHost, StatsDisplayFormatter.DistributionFooter(unseated, missing, "身高"));
        }

        #endregion

        #region 规则满足情况

        private void BuildRuleStats(RuleEngine engine)
        {
            RulesHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            List<SeatingRule> rules = _state.Class.Rules;
            _ruleEntries = StatsRuleDisplay.Build(engine, rules);
            int shown = 0;

            _report.AppendLine("【规则满足情况】");
            foreach (StatsRuleDisplayEntry entry in _ruleEntries)
            {
                if (entry == null || entry.Rule == null) continue;
                SeatingRule rule = entry.Rule;
                shown++;

                string invalidReason = entry.InvalidReason;
                bool scored = entry.Scored;
                bool satisfied = false;
                RuleAnalysis analysis = null;
                string iconText;
                Color iconColor;
                string suffix = "";
                if (invalidReason != null)
                {
                    iconText = "!";
                    iconColor = palette.StatBad;
                    suffix = "（无效：" + invalidReason + "）";
                }
                else if (!scored)
                {
                    // 自定义说明/未知类型不参与评分，不能显示成“满足”或“违规”。
                    iconText = "·";
                    iconColor = palette.SeatSubText;
                    suffix = "（不参与评分）";
                }
                else
                {
                    // 与结果详情/复制报告共用同一分类顺序；分析由 StatsRuleDisplay 复用顶层评价缓存，
                    // 避免大型排序规则重复 O(N²) 求解，诊断明细仍按规则类型生成。
                    analysis = entry.Analysis;
                    satisfied = analysis != null && analysis.IsSatisfied;
                    iconText = satisfied ? "✓" : "✗";
                    iconColor = satisfied ? palette.StatOk : palette.StatBad;
                }

                Grid row = new() { ColumnSpacing = 6, Padding = new Thickness(0, 2, 0, 2) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                TextBlock icon = new()
                {
                    Text = iconText,
                    FontSize = 14,
                    VerticalAlignment = VerticalAlignment.Top,
                    Foreground = Visuals.Brush(iconColor)
                };
                string iconName = invalidReason != null ? "无效规则"
                    : (!scored ? "不参与评分" : (satisfied ? "已满足" : "未满足"));
                AutomationProperties.SetName(icon, iconName);
                if (invalidReason != null) ToolTipService.SetToolTip(icon, "规则无效：" + invalidReason);
                Grid.SetColumn(icon, 0);
                row.Children.Add(icon);

                string text = RuleDescription(rule) + suffix;
                string metric = analysis?.GetMetricText() ?? "";
                if (analysis != null && analysis.IsGraded)
                {
                    text += " · 满足程度 "
                        + analysis.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                }

                StackPanel sentencePanel = new() { Spacing = 2 };
                sentencePanel.Children.Add(new TextBlock
                {
                    Text = text,
                    FontSize = 12,
                    TextWrapping = TextWrapping.Wrap
                });
                if (analysis != null)
                {
                    string detail = metric;
                    if (!string.IsNullOrEmpty(analysis.Explanation))
                        detail = string.IsNullOrEmpty(detail) ? analysis.Explanation : detail + " · " + analysis.Explanation;
                    if (!string.IsNullOrEmpty(detail))
                    {
                        sentencePanel.Children.Add(new TextBlock
                        {
                            Text = detail,
                            FontSize = 11,
                            Foreground = Visuals.Brush(palette.SeatSubText),
                            TextWrapping = TextWrapping.Wrap
                        });
                    }
                }
                Grid.SetColumn(sentencePanel, 1);
                row.Children.Add(sentencePanel);

                _report.AppendLine(iconText + " [" + StatsDisplayFormatter.RulePriorityName(rule.Priority) + "] "
                    + text
                    + (string.IsNullOrEmpty(metric) ? "" : "（" + metric + "）")
                    + (analysis == null || string.IsNullOrEmpty(analysis.Explanation)
                        ? "" : " · " + analysis.Explanation));

                string priorityName = StatsDisplayFormatter.RulePriorityName(rule.Priority);
                TextBlock priority = new()
                {
                    Text = StatsDisplayFormatter.RulePriorityShort(rule.Priority),
                    FontSize = 11,
                    Foreground = Visuals.Brush(palette.SeatSubText),
                    VerticalAlignment = VerticalAlignment.Top
                };
                ToolTipService.SetToolTip(priority, "优先级：" + priorityName);
                AutomationProperties.SetName(priority, "优先级：" + priorityName);
                Grid.SetColumn(priority, 2);
                row.Children.Add(priority);

                RulesHost.Children.Add(row);
            }

            if (shown == 0)
            {
                AddPlaceholder(RulesHost, "还没有独立生效的规则，可在“排座规则”里添加");
                _report.AppendLine("（还没有独立生效的规则）");
            }
        }

        private string RuleDescription(SeatingRule rule)
        {
            try { return rule.GetFriendlyDescription(_state.Class.Students); }
            catch { return rule.Name ?? rule.RuleType.ToString(); }
        }

        #endregion

        #region 行构建工具

        private void AddStatRow(StackPanel host, string label, string value, double ratio, Color color,
            string tooltip = null, double valueWidth = 120, bool wrapValue = false)
        {
            SeatPalette palette = Visuals.Palette(this);
            Grid row = new() { ColumnSpacing = 8 };
            // 固定左右两列宽度，让所有行的进度条从同一位置开始、到同一位置结束，避免长短不齐。
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(valueWidth) });

            TextBlock text = new()
            {
                Text = label ?? "",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTipService.SetToolTip(text, label ?? "");
            Grid.SetColumn(text, 0);
            row.Children.Add(text);

            ProgressBar bar = new()
            {
                Minimum = 0,
                Maximum = 1,
                Value = Math.Max(0, Math.Min(1, ratio)),
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = Visuals.Brush(palette.StatTrack),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Visuals.Brush(color)
            };
            AutomationProperties.SetName(bar, (label ?? "") + "：" + (value ?? ""));
            if (!string.IsNullOrEmpty(tooltip)) AutomationProperties.SetHelpText(bar, tooltip);
            Grid.SetColumn(bar, 1);
            row.Children.Add(bar);

            TextBlock valueText = new()
            {
                Text = value ?? "",
                FontSize = 12,
                Foreground = Visuals.Brush(palette.SeatSubText),
                Margin = new Thickness(4, 0, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = wrapValue ? TextTrimming.None : TextTrimming.CharacterEllipsis,
                TextWrapping = wrapValue ? TextWrapping.Wrap : TextWrapping.NoWrap
            };
            ToolTipService.SetToolTip(valueText, string.IsNullOrEmpty(tooltip) ? (value ?? "") : tooltip);
            Grid.SetColumn(valueText, 2);
            row.Children.Add(valueText);

            host.Children.Add(row);
        }

        private void AddFooter(StackPanel host, string text)
        {
            SeatPalette palette = Visuals.Palette(this);
            host.Children.Add(new TextBlock
            {
                FontSize = 11,
                Foreground = Visuals.Brush(palette.SeatSubText),
                Margin = new Thickness(0, 4, 0, 0),
                Text = text ?? "",
                TextWrapping = TextWrapping.Wrap
            });
        }

        private void AddPlaceholder(StackPanel host, string text)
        {
            TextBlock block = new()
            {
                Text = text,
                FontSize = 12,
                Foreground = Visuals.Brush(Visuals.Palette(this).SeatSubText),
                Margin = new Thickness(0, 2, 0, 2),
                TextWrapping = TextWrapping.Wrap
            };
            host.Children.Add(block);
        }

        #endregion
    }
}
