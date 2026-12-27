using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices.WindowsRuntime;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Controls;
using ClassSeating.WinUI.Helpers;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using Windows.System;

namespace ClassSeating.WinUI.Pages
{
    public sealed partial class SeatingPage : UserControl, IPageLifecycle
    {
        private readonly AppState _state;
        private readonly IntPtr _hwnd;
        private readonly SeatingChartView _chart;
        private readonly Action<string> _navigate;
        private bool _suppressNameChange;
        private readonly DeferredRefreshGate _refreshGate = new();
        private readonly AsyncOperationGate _pngExportGate = new();
        private bool _pendingClassChange;

        /// <summary>班级名称输入框中的 Ctrl+Z/Ctrl+Y 转交主窗口统一撤销/重做入口（合并为一次输入会话）。</summary>
        public event Action<bool> HistoryShortcutRequested;

        // 单击快照即预览，不修改真实座位；恢复按钮把预览内容应用到座位。
        private bool _previewing;
        private int _previewIndex = -1;
        // 正在预览的那一份快照的身份。座位改动会先结束预览，所以“序号换了对象”目前不会真的把旧布局留下；
        // 但按序号判断会在排序/筛选换了序号时白白重绘一次座位图并重算违规标注，也认不出“同一份快照换了位置”。
        private string _previewId;
        private SeatingSnapshot _previewRef;
        private List<RuleViolation> _previewViolations = [];
        private bool _suppressPreview;
        private readonly bool _suppressSnapshotRefresh;
        private bool _snapshotSortDescending = true;
        // 列表项构建时的快照 Id：刷新前 State.Snapshots 已被增删/重排，
        // 旧索引不能再用来回查新列表，否则会选中另一份快照。
        private readonly Dictionary<ListViewItem, string> _snapshotItemIds = [];
        private string _snapshotListSignature;

        public SeatingPage(AppState state, IntPtr hwnd, Action<string> navigate = null)
        {
            _state = state;
            _hwnd = hwnd;
            _navigate = navigate;
            InitializeComponent();

            _chart = new SeatingChartView
            {
                State = state
            };
            _chart.SelectionChanged += Chart_SelectionChanged;
            _chart.SeatContextRequested += Chart_SeatContextRequested;
            ChartHost.Children.Add(_chart);

            ListSnapshots.SelectionChanged += (_, _) => { UpdateSnapshotUi(!_suppressPreview); };
            ListSnapshots.RightTapped += ListSnapshots_RightTapped;
            ListSnapshots.KeyDown += ListSnapshots_KeyDown;
            this.ActualThemeChanged += (_, _) =>
            {
                if (_refreshGate.CanRefreshNow()) RefreshSnapshots(true);
            };

            TxtClassName.LostFocus += TxtClassName_LostFocus;
            TxtClassName.KeyDown += TxtClassName_KeyDown;
            TxtClassName.PreviewKeyDown += TxtClassName_PreviewKeyDown;
            _suppressSnapshotRefresh = true;
            CboSnapshotSort.Items.Add("按时间");
            CboSnapshotSort.Items.Add("按名称");
            CboSnapshotSort.Items.Add("按总罚分");
            CboSnapshotSort.Items.Add("按硬性违规数");
            CboSnapshotSort.Items.Add("按软约束满足率");
            CboSnapshotSort.SelectedIndex = 0;
            CboSnapshotFilter.Items.Add("全部快照");
            CboSnapshotFilter.Items.Add("有硬性未满足");
            CboSnapshotFilter.Items.Add("零硬性违规");
            CboSnapshotFilter.SelectedIndex = 0;
            _suppressSnapshotRefresh = false;
            // 排序/筛选依据的是快照创建当时记录的评价，手动保存的快照没有这些数字；
            // 只说“快照排列顺序/按硬性规则满足情况过滤”会让用户以为是按当前规则重算的。XAML 里的短文案挪到这里统一维护。
            ToolTipService.SetToolTip(CboSnapshotSort, SnapshotLifecycleFeedback.SortTip);
            ToolTipService.SetToolTip(CboSnapshotFilter, SnapshotLifecycleFeedback.FilterTip);
            // “更多”菜单里的三项在 XAML 里没有悬停说明（按钮区的同名操作有）：先补基础文案，
            // UpdateSnapshotUi 再按当前状态追加置灰原因，可用时也不会残留旧原因。
            ToolTipService.SetToolTip(BtnRenameSnapshot, SnapshotLifecycleFeedback.RenameTip);
            ToolTipService.SetToolTip(BtnDeleteSnapshot, SnapshotLifecycleFeedback.DeleteTip);
            ToolTipService.SetToolTip(BtnClearSnapshots, SnapshotLifecycleFeedback.ClearAllTip);
            AutomationProperties.SetName(BtnSnapshotSortDir, WorkflowText.SnapshotSortDirectionName(_snapshotSortDescending));

            _state.SeatingChanged += OnSeatingChanged;
            _state.ClassChanged += OnClassChanged;
            _state.ArrangingStateChanged += OnArrangingStateChanged;

            RefreshAll();
        }

        private void OnArrangingStateChanged()
        {
            if (!_refreshGate.CanRefreshNow()) return;
            UpdateSnapshotUi(_previewing);
            UpdateSelectionHint();
            UpdateActionStates();
        }

        /// <summary>预览/排座中/演示模式下与座位修改相关的入口保持统一禁用状态。</summary>
        private void UpdateActionStates()
        {
            bool hasClass = HasClass;
            bool arranging = _state.IsArranging;
            bool presentation = _state.IsPresentationMode;
            if (BtnClearSeats != null)
                BtnClearSeats.IsEnabled = hasClass && !arranging && !presentation && !_previewing;
            if (BtnPresentation != null)
                BtnPresentation.IsEnabled = hasClass && !arranging && !presentation && !_previewing;
            if (TxtClassName != null)
                TxtClassName.IsEnabled = hasClass && !arranging && !presentation;
        }

        public void OnPageDeactivated()
        {
            // 离开座位图页前提交仍在输入的内联班级名称会话，避免切换标签/页面时丢失撤销记录。
            _state.CommitInlineRenameEdit();
            _refreshGate.Deactivate();
        }

        public void OnPageActivated()
        {
            if (!_refreshGate.Activate()) return;
            if (_pendingClassChange)
            {
                _pendingClassChange = false;
                ApplyClassChanged();
            }
            else
            {
                ApplySeatingChanged();
            }
        }

        private void OnSeatingChanged()
        {
            if (!_refreshGate.CanRefreshNow()) return;
            ApplySeatingChanged();
        }

        private void ApplySeatingChanged()
        {
            // 只改显示偏好（座位图大小、学生属性显示等）时座位与规则都没变，
            // 不该因此丢掉正在查看的快照预览，也不该把用户关掉的违规高亮重新打开。
            if (!_state.IsDisplayOnlyRefresh)
            {
                EndSnapshotPreview(false);
                _chart.ResetViolationOverlay();
            }
            RefreshChart();
            RefreshSnapshots();
            UpdateSnapshotCount();
            UpdateReportButton();
        }

        private void OnClassChanged()
        {
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingClassChange = true;
                return;
            }
            ApplyClassChanged();
        }

        private void ApplyClassChanged()
        {
            EndSnapshotPreview(false);
            _chart.ClearSelection();
            _chart.ScrollToTop();
            RefreshAll();
        }

        private bool HasClass
        {
            get { return _state.Class != null && _state.Class.Classroom != null; }
        }

        private bool CanEditSnapshots
        {
            get
            {
                return InteractionPolicy.CanEditDocument(HasClass,
                    _state.IsArranging, _state.IsPresentationMode);
            }
        }

        /// <summary>
        /// 按钮、菜单与列表快捷键共用的快照修改守卫，避免排座中/演示模式/无班级时仍打开对话框或改动预览状态。
        /// <paramref name="action"/> 由调用方给出（保存/恢复/复制/重命名/删除/清空），拦截语因此点名
        /// 用户这次真正要做的动作，不再一律说「修改快照」；动词仍只取自 <see cref="ClassActions.Name"/>。
        /// </summary>
        private bool EnsureSnapshotsEditable(ClassAction action)
        {
            if (!HasClass)
            {
                _state.RaiseStatus("请先新建或打开一个班级");
                return false;
            }
            if (_state.IsPresentationMode)
            {
                _state.RaiseStatus(ClassDocumentFeedback.PresentationBlocked(action));
                return false;
            }
            if (_state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(action));
                return false;
            }
            return true;
        }

        /// <summary>
        /// 破坏性操作确认的统一入口：文案负责“影响什么、能否撤销”，这里负责把“确认框本身没显示出来”
        /// 与“用户点了取消”区分开——前者必须在状态栏说明，否则点了按钮像是毫无反应。
        /// </summary>
        private async Task<bool> ConfirmDestructiveAsync(string title, string message, string primaryText)
        {
            ConfirmResult confirm = await DialogHelper.ConfirmWithErrorAsync(this.XamlRoot, title,
                message, primaryText, true);
            if (!string.IsNullOrEmpty(confirm.Error))
            {
                _state.RaiseStatus("确认框未能显示，未做修改：" + confirm.Error);
                return false;
            }
            return confirm.Ok;
        }

        /// <summary>确认框标题的动作名枚举版（第 61 轮）：标题与拦截语、撤销栈取同一处说法。</summary>
        private Task<bool> ConfirmDestructiveAsync(ClassAction title, string message, string primaryText)
        {
            return ConfirmDestructiveAsync(ClassActions.Name(title), message, primaryText);
        }

        private void RefreshAll()
        {
            if (!HasClass)
            {
                _suppressNameChange = true;
                TxtClassName.Text = "";
                _suppressNameChange = false;
                LblDirection.Text = "没有打开的班级";
                RefreshChart();
                RefreshSnapshots(true);
                UpdateSnapshotCount();
                UpdateReportButton();
                UpdateActionStates();
                return;
            }
            _suppressNameChange = true;
            TxtClassName.Text = _state.Class == null ? "" : (_state.Class.Name ?? "");
            _suppressNameChange = false;

            Classroom room = _state.Class.Classroom;
            LblDirection.Text = string.Format("讲台在{0} {1} · 第 1 排紧邻讲台 · {2} 排 × {3} 列",
                Visuals.DirectionName(room.Direction), Visuals.DirectionArrow(room.Direction),
                room.Rows, room.Columns);

            RefreshChart();
            RefreshSnapshots(true);
            UpdateSnapshotCount();
            UpdateReportButton();
            UpdateActionStates();
        }

        private SeatingResult _overlayResult;

        private void UpdateReportButton()
        {
            UpdateActionStates();
            SeatingResult result = _state.LastArrangeResult;
            BtnReport.IsEnabled = result != null;
            TglViolationOverlay.IsEnabled = result != null || _previewing;
            // 灰掉要能在悬停上找到原因；预览态下还要分别说清标注与报告各自的数据来源，
            // 否则会以为图上标的还是 XAML 里写的“最近一次排座结果”。
            string overlayNote = _previewing ? ArrangeResultText.PreviewSourceNote : "";
            string reportNote = _previewing ? ArrangeResultText.PreviewReportButtonNote : "";
            SnapshotTip(TglViolationOverlay, TglViolationOverlay.IsEnabled
                ? overlayNote : ArrangeResultText.NoResultNote);
            SnapshotTip(BtnReport, BtnReport.IsEnabled ? reportNote : ArrangeResultText.NoResultNote);
            if (result == null)
            {
                _overlayResult = null;
                if (!_previewing) _chart.ClearViolationOverlay();
                return;
            }
            if (!ReferenceEquals(result, _overlayResult))
            {
                // 新结果默认重新显示标注；这是对“排座完成”而非用户操作的响应。
                _overlayResult = result;
                _violationOverlayEnabled = true;
                TglViolationOverlay.IsChecked = true;
                ApplyViolationOverlay();
            }
        }

        private bool _violationOverlayEnabled = true;

        private void TglViolationOverlay_Click(object sender, RoutedEventArgs e)
        {
            _violationOverlayEnabled = TglViolationOverlay.IsChecked == true;
            ApplyViolationOverlay();
        }

        /// <summary>打开最近一次排座报告（顶栏按钮与主窗口 InfoBar 共用）。</summary>
        public async Task ShowArrangeReport()
        {
            SeatingResult result = _state.LastArrangeResult;
            if (result == null)
            {
                _state.RaiseStatus("还没有自动排座结果；先按 F5 自动排座。");
                return;
            }
            ApplyViolationOverlay();
            bool timedOut = result.StopReason == SolveStopReason.TimeLimit;
            string exportDirectory = ReportExportPolicy.ResolveDirectory(
                _state.FilePath, AppSettings.GetDefaultDataDirectory());
            // “定位”只作用于当前真实布局：按住快照预览或演示模式时 FocusSeat 会静默返回，
            // 与其留一个点了没反应的链接，不如收掉入口并说明原因。
            bool canLocate = !_previewing && !_state.IsPresentationMode;
            await SeatingReportDialog.ShowAsync(this.XamlRoot, _hwnd, result, _state.Class,
                timedOut,
                canLocate ? (Action<int, int>)((int row, int col) => { _chart.FocusSeat(row, col); }) : null,
                (string msg) => { _state.RaiseStatus(msg); },
                exportDirectory,
                canLocate ? null : ArrangeResultText.LocateUnavailableNote(_previewing,
                    _state.IsPresentationMode),
                _previewing ? ArrangeResultText.PreviewReportScopeNote : null);
        }

        /// <summary>定位到指定座位（供统计页等外部入口跳转后聚焦违规座位）。</summary>
        public void LocateSeat(int row, int col)
        {
            _chart.FocusSeat(row, col);
        }

        private void ApplyViolationOverlay()
        {
            if (!_violationOverlayEnabled)
            {
                _chart.ClearViolationOverlay();
                return;
            }
            Dictionary<long, int> overlay = [];
            List<RuleViolation> violations = _previewing
                ? _previewViolations
                : _state?.LastArrangeResult?.Violations;
            if (violations != null)
            {
                foreach (RuleViolation v in violations)
                {
                    if (v == null || v.Seats == null) continue;
                    foreach (SeatRef seat in v.Seats)
                    {
                        long key = (long)seat.Row * 1000 + seat.Column;
                        overlay.TryGetValue(key, out int count);
                        overlay[key] = count + 1;
                    }
                }
            }
            _chart.SetViolationOverlay(overlay);
        }

        private async void BtnReport_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "排座报告", ShowArrangeReport);
        }

        /// <summary>退出演示模式后重绘（视口尺寸已变，需要重新自动缩放）。</summary>
        public void RefreshChartForPresentationExit()
        {
            UpdateActionStates();
            RefreshChart();
        }

        /// <summary>演示模式退出且原焦点控件已不可见时，把焦点收回到“演示模式”按钮。</summary>
        public void FocusPresentationButton()
        {
            try { BtnPresentation.Focus(FocusState.Programmatic); }
            catch { }
        }

        internal void RefreshChart()
        {
            LegendLeader.Visibility = _state.Settings.ShowLeaderOnSeat ? Visibility.Visible : Visibility.Collapsed;
            LegendVision.Visibility = _state.Settings.ShowVisionIconOnSeat ? Visibility.Visible : Visibility.Collapsed;
            if (!HasClass)
            {
                LegendDeskmate.Visibility = Visibility.Collapsed;
                ShowSeatEmptyState(WorkflowText.SeatingNoClassTitle, WorkflowText.SeatingNoClassHint, "", null);
                _chart.ClearSelection();
                UpdateSelectionHint();
                return;
            }
            LegendDeskmate.Visibility = _state.Class.Classroom.HasDeskmates
                ? Visibility.Visible : Visibility.Collapsed;
            int studentCount = _state.Class.Students == null ? 0 : _state.Class.Students.Count;
            int activeSeats = _state.Class.Classroom.GetActiveSeatCount();
            if (studentCount <= 0 || activeSeats <= 0)
            {
                ShowSeatEmptyState(
                    WorkflowText.SeatingEmptyTitle(studentCount, activeSeats),
                    WorkflowText.SeatingEmptyHint(studentCount, activeSeats),
                    WorkflowText.SeatingEmptyActionLabel(studentCount, activeSeats),
                    WorkflowText.SeatingEmptyActionTag(studentCount, activeSeats));
            }
            else
            {
                SeatEmptyState.Visibility = Visibility.Collapsed;
            }
            // 只重建一次：自动缩放下等本轮布局完成后再按视口尺寸重建。
            if (_state.Settings.AutoZoomSeatingChart)
            {
                DispatcherQueue.TryEnqueue(() =>
                {
                    _chart.Rebuild();
                    UpdateSelectionHint();
                });
            }
            else
            {
                _chart.Rebuild();
                UpdateSelectionHint();
            }
        }

        private string _emptyActionTag;

        private void ShowSeatEmptyState(string title, string hint, string actionLabel, string actionTag)
        {
            SeatEmptyTitle.Text = title ?? "";
            SeatEmptyHint.Text = hint ?? "";
            _emptyActionTag = actionTag ?? "";
            bool hasAction = _emptyActionTag.Length > 0 && !string.IsNullOrEmpty(actionLabel);
            BtnEmptyAction.Content = actionLabel ?? "";
            BtnEmptyAction.Visibility = hasAction ? Visibility.Visible : Visibility.Collapsed;
            BtnEmptyAction.IsEnabled = hasAction;
            SeatEmptyState.Visibility = Visibility.Visible;
        }

        private void Chart_SelectionChanged()
        {
            UpdateSelectionHint();
        }

        /// <summary>座位图下方提示统一入口：预览/排座中/演示模式只读提示与正常选中提示互不串用。</summary>
        private void UpdateSelectionHint()
        {
            if (!HasClass)
            {
                LblSelection.Text = "提示：请先新建或打开一个班级。";
                return;
            }
            if (_previewing)
            {
                LblSelection.Text = WorkflowText.SeatingPreviewHint;
                return;
            }
            if (_state.IsArranging)
            {
                LblSelection.Text = WorkflowText.SeatingArrangingHint;
                return;
            }
            if (_state.IsPresentationMode)
            {
                LblSelection.Text = WorkflowText.SeatingPresentationHint;
                return;
            }
            Seat seat = _chart.SelectedSeat;
            if (seat == null)
            {
                LblSelection.Text = WorkflowText.SeatingChartHint;
                return;
            }
            string who = seat.Student == null ? "空座" : seat.Student.Name;
            LblSelection.Text = WorkflowText.SeatingSelectedHint(seat.Row + 1, seat.Column + 1, who);
        }

        private void UpdateSnapshotCount()
        {
            if (!HasClass)
            {
                LblSnapshotCount.Text = "尚无快照";
                return;
            }
            int total = _state.Class.Snapshots.Count;
            string limit = "最多保留 " + Math.Max(1, _state.EffectiveMaxSnapshots) + " 条";
            if (total == 0)
            {
                LblSnapshotCount.Text = "尚无快照 · 上限 " + Math.Max(1, _state.EffectiveMaxSnapshots) + " 条";
                return;
            }
            int shown = GetSnapshotDisplayIndices().Count;
            LblSnapshotCount.Text = shown == total
                ? string.Format("共 {0} 条 · {1}", total, limit)
                : string.Format("显示 {0} / 共 {1} 条 · {2}", shown, total, limit);
        }

        private int SelectedSnapshotIndex
        {
            get
            {
                ListViewItem item = ListSnapshots.SelectedItem as ListViewItem;
                return item != null && item.Tag is int index ? index : -1;
            }
        }

        private List<int> GetSnapshotDisplayIndices()
        {
            if (!HasClass) return [];
            string keyword = TxtSnapshotSearch == null ? "" : (TxtSnapshotSearch.Text ?? "").Trim();
            int filter = CboSnapshotFilter == null ? 0 : Math.Max(0, CboSnapshotFilter.SelectedIndex);
            int mode = CboSnapshotSort == null ? 0 : CboSnapshotSort.SelectedIndex;
            return SeatingSnapshotQuery.DisplayIndices(_state.Class.Snapshots, keyword,
                filter, mode, _snapshotSortDescending);
        }

        private ListViewItem FindSnapshotItem(int realIndex)
        {
            foreach (object entry in ListSnapshots.Items)
            {
                ListViewItem item = entry as ListViewItem;
                if (item != null && item.Tag is int index && index == realIndex)
                    return item;
            }
            return null;
        }

        private ListViewItem FindSnapshotItemById(string snapshotId)
        {
            if (string.IsNullOrEmpty(snapshotId) || _state.Class == null) return null;
            foreach (object entry in ListSnapshots.Items)
            {
                ListViewItem item = entry as ListViewItem;
                if (item == null || item.Tag is not int index) continue;
                if (index < 0 || index >= _state.Class.Snapshots.Count) continue;
                SeatingSnapshot snap = _state.Class.Snapshots[index];
                if (snap != null && string.Equals(snap.Id, snapshotId, StringComparison.Ordinal))
                    return item;
            }
            return null;
        }

        /// <summary>
        /// 快照按钮与报告/标注开关等控件的悬停说明：首次调用记下 XAML 里的原始文案，之后每次按当前状态追加或去掉置灰原因，
        /// 保证“灰着”的按钮能在悬停上读到真实原因，可用时又不会被历史原因污染。
        /// </summary>
        private readonly Dictionary<DependencyObject, string> _snapshotBaseTips = [];

        private void SnapshotTip(DependencyObject target, params string[] notes)
        {
            if (target == null) return;
            if (!_snapshotBaseTips.TryGetValue(target, out string baseTip))
            {
                baseTip = ToolTipService.GetToolTip(target) as string ?? "";
                _snapshotBaseTips[target] = baseTip;
            }
            ToolTipService.SetToolTip(target, ShortcutConsistency.ButtonTooltip(baseTip, notes));
        }

        /// <summary>快照类操作共同的只读原因（无班级/排座中/演示模式），与 <see cref="CanEditSnapshots"/> 同源。</summary>
        private string SnapshotReadOnlyNote()
        {
            return ShortcutConsistency.ReadOnlyNote(HasClass, _state.IsArranging,
                _state.IsPresentationMode, false, ClassAction.EditSnapshotShort);
        }

        /// <summary>“保存当前布局”的悬停说明：预览态下额外说明为什么此刻不能保存。</summary>
        private void RefreshSaveSnapshotTip()
        {
            SnapshotTip(BtnSaveSnapshot, SnapshotReadOnlyNote(),
                _previewing ? ShortcutConsistency.SnapshotPreviewNote : "");
        }

        private void UpdateSnapshotUi(bool allowPreview)
        {
            if (!HasClass)
            {
                BtnRestoreSnapshot.IsEnabled = false;
                BtnRenameSnapshot.IsEnabled = false;
                BtnDeleteSnapshot.IsEnabled = false;
                BtnClearSnapshots.IsEnabled = false;
                BtnSaveSnapshot.IsEnabled = false;
                SnapshotEmptyState.Visibility = Visibility.Collapsed;
                PreviewBanner.Visibility = Visibility.Collapsed;
                string why = SnapshotReadOnlyNote();
                SnapshotTip(BtnRestoreSnapshot, why, ShortcutConsistency.NoSnapshotYetNote);
                SnapshotTip(BtnRenameSnapshot, why, ShortcutConsistency.NoSnapshotYetNote);
                SnapshotTip(BtnDeleteSnapshot, why, ShortcutConsistency.NoSnapshotYetNote);
                SnapshotTip(BtnClearSnapshots, why, ShortcutConsistency.NoSnapshotYetNote);
                RefreshSaveSnapshotTip();
                UpdateActionStates();
                return;
            }
            bool hasSnapshots = _state.Class.Snapshots.Count > 0;
            int index = SelectedSnapshotIndex;
            bool hasSelection = hasSnapshots && index >= 0 && index < _state.Class.Snapshots.Count;
            bool canEditSnapshots = CanEditSnapshots;
            BtnRestoreSnapshot.IsEnabled = hasSelection && canEditSnapshots;
            BtnRenameSnapshot.IsEnabled = hasSelection && canEditSnapshots;
            BtnDeleteSnapshot.IsEnabled = hasSelection && canEditSnapshots;
            BtnClearSnapshots.IsEnabled = hasSnapshots && canEditSnapshots;
            // 置灰原因与 EnsureSnapshotsEditable 的状态栏提示同一口径，避免“灰着但不知道为什么”。
            string readOnly = SnapshotReadOnlyNote();
            string needSelection = hasSnapshots
                ? ShortcutConsistency.SnapshotSelectionNote
                : ShortcutConsistency.NoSnapshotYetNote;
            SnapshotTip(BtnRestoreSnapshot, readOnly, hasSelection ? "" : needSelection);
            SnapshotTip(BtnRenameSnapshot, readOnly, hasSelection ? "" : needSelection);
            SnapshotTip(BtnDeleteSnapshot, readOnly, hasSelection ? "" : needSelection);
            SnapshotTip(BtnClearSnapshots, readOnly, hasSnapshots ? "" : ShortcutConsistency.NoSnapshotYetNote);
            SnapshotEmptyState.Visibility = ListSnapshots.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            SnapshotEmptyTitle.Text = hasSnapshots ? "没有匹配的快照" : "还没有快照";
            SnapshotEmptyHint.Text = WorkflowText.SnapshotEmptyHint(hasSnapshots);

            if (hasSelection && allowPreview && index != _state.Class.CurrentSnapshotIndex)
            {
                SeatingSnapshot previewSnap = _state.Class.Snapshots[index];
                if (!_previewing || !SnapshotLifecycleFeedback.SameSnapshot(previewSnap, _previewId, _previewRef))
                {
                    _previewing = true;
                    _previewIndex = index;
                    _previewId = previewSnap?.Id;
                    _previewRef = previewSnap;
                    _chart.PreviewSnapshot(previewSnap);
                    // 预览时按快照布局重新评价当前规则，违规标注与悬停都只反映该快照，不套用最近一次排座结果。
                    _previewViolations = EvaluatePreviewViolations(_chart.DisplayedClassroom);
                    _chart.SetPreviewViolations(_previewViolations);
                    TglViolationOverlay.IsEnabled = true;
                    ApplyViolationOverlay();
                    UpdateSelectionHint();
                }
                else
                {
                    // 还是同一份快照，只是排序/筛选或增删后换了序号：同步索引即可，不必重绘座位图与重算违规标注。
                    _previewIndex = index;
                }
                LblPreview.Text = "正在预览“" + SnapshotLifecycleFeedback.DisplayName(previewSnap)
                    + "”，座位图与导出（CSV/PNG）均使用该快照布局。点击“恢复此快照”应用。";
                PreviewBanner.Visibility = Visibility.Visible;
            }
            else
            {
                if (_previewing && !allowPreview)
                {
                    // 列表刷新期间保留预览，避免重绘造成闪烁。
                }
                else if (_previewing)
                {
                    EndSnapshotPreview();
                }
                if (!_previewing)
                {
                    PreviewBanner.Visibility = Visibility.Collapsed;
                    LblSnapshotHint.Text = hasSelection && index == _state.Class.CurrentSnapshotIndex
                        ? "当前座位正是这个快照的内容。"
                        : WorkflowText.SnapshotHint;
                }
            }
            // 预览时座位图展示的不是当前座位，禁止“保存当前布局”以免保存错内容；排座中也不允许改快照。
            BtnSaveSnapshot.IsEnabled = !_previewing && canEditSnapshots;
            RefreshSaveSnapshotTip();
            UpdateActionStates();
        }

        private void EndSnapshotPreview(bool restoreOverlay = true)
        {
            if (!_previewing) return;
            _previewing = false;
            _previewIndex = -1;
            _previewId = null;
            _previewRef = null;
            _previewViolations = [];
            _chart.EndPreview();
            TglViolationOverlay.IsEnabled = _state?.LastArrangeResult != null;
            if (restoreOverlay) ApplyViolationOverlay();
            PreviewBanner.Visibility = Visibility.Collapsed;
            BtnSaveSnapshot.IsEnabled = CanEditSnapshots;
            RefreshSaveSnapshotTip();
            UpdateSelectionHint();
            UpdateActionStates();
        }

        private SeatingSnapshot CurrentPreviewSnapshot()
        {
            if (!_previewing || !_chart.IsPreviewing || _state?.Class == null) return null;
            List<SeatingSnapshot> snapshots = _state.Class.Snapshots;
            if (snapshots == null) return null;
            // 按 Id 找回正在预览的那一份：那条快照被删掉时返回 null，预览即视为结束，
            // 不能让顶栏打印提醒与导出说明报出没预览过的名字；本来就没有 Id 的旧数据才退回序号。
            int resolved = SnapshotLifecycleFeedback.IndexById(snapshots, _previewId, _previewIndex);
            return resolved < 0 ? null : snapshots[resolved];
        }

        /// <summary>
        /// 座位页当前是否处于快照预览态。旧文件里的快照可能没有名字，只看 <see cref="PreviewSnapshotName"/>
        /// 是否为空串会把“正在预览无名快照”漏判成“没有预览”。
        /// </summary>
        public bool IsPreviewingSnapshot => CurrentPreviewSnapshot() != null;

        /// <summary>
        /// 正在预览的快照名，未预览时为空串。顶栏打印据此提示“打印的是当前布局而不是屏幕上的预览”，
        /// 避免用户在快照预览态下拿到与屏幕不一致的纸质座位表。
        /// </summary>
        public string PreviewSnapshotName
        {
            get
            {
                SeatingSnapshot snap = CurrentPreviewSnapshot();
                return snap == null ? "" : snap.Name ?? "";
            }
        }

        private List<RuleViolation> EvaluatePreviewViolations(Classroom previewRoom)
        {
            if (previewRoom == null || _state.Class == null) return [];
            try
            {
                SeatingSnapshot previewSnap = CurrentPreviewSnapshot();
                if (previewSnap == null) return [];
                List<SeatingSnapshot> history = SeatingSnapshotQuery.BuildPreviewHistory(
                    _state.Class.Snapshots, _previewIndex);
                RuleEngine engine = new(previewRoom, _state.Class.Students, _state.Class.Rules);
                engine.SetHistorySnapshots(history);
                return engine.CollectViolationsDetailed();
            }
            catch (Exception ex)
            {
                CrashLog.Note("CollectPreviewViolations", ex.ToString());
                return [];
            }
        }

        private void BtnExitPreview_Click(object sender, RoutedEventArgs e)
        {
            EndSnapshotPreview();
            LblSnapshotHint.Text = "已退出预览，座位图显示当前座位。";
        }

        private void BtnEmptyAction_Click(object sender, RoutedEventArgs e)
        {
            if (!string.IsNullOrEmpty(_emptyActionTag)) _navigate?.Invoke(_emptyActionTag);
        }

        #region 班级名称 / 刷新 / 清空 / 导出

        private void TxtClassName_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressNameChange || _state.Class == null) return;
            string text = TxtClassName.Text ?? "";
            // TextChanged 可能在 LoadTab 之后异步到达，名称没变时不能误标为已修改。
            if (string.Equals(_state.Class.Name ?? "", text, StringComparison.Ordinal)) return;
            if (_state.IsArranging || _state.IsPresentationMode)
            {
                _suppressNameChange = true;
                TxtClassName.Text = _state.Class.Name ?? "";
                _suppressNameChange = false;
                _state.RaiseStatus(_state.IsPresentationMode
                    ? ClassDocumentFeedback.PresentationBlocked(ClassAction.RenameClass)
                    : ClassDocumentFeedback.ArrangingBlocked(ClassAction.RenameClass));
                return;
            }
            _state.RenameClass(text);
            _state.RaiseDocumentInfoChanged();
            _state.RaiseStatus(ConfirmDialogText.ClassNameStatus(text));
        }

        private void TxtClassName_LostFocus(object sender, RoutedEventArgs e)
        {
            _state.CommitInlineRenameEdit();
        }

        private void TxtClassName_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            // 回车结束本次编辑会话，整段输入只留下一个撤销步骤。
            _state.CommitInlineRenameEdit();
            TxtClassName.SelectAll();
        }

        private void TxtClassName_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!IsControlDown()) return;
            bool redo;
            if (e.Key == VirtualKey.Z) redo = false;
            else if (e.Key == VirtualKey.Y) redo = true;
            else return;
            // 接管文本框自带的逐字撤销：走应用级撤销/重做，整段班级名称输入合并为一步。
            e.Handled = true;
            if (HistoryShortcutRequested != null)
            {
                HistoryShortcutRequested(redo);
            }
            else
            {
                _state.CommitInlineRenameEdit();
                if (redo) _state.Redo();
                else _state.Undo();
            }
        }

        private static bool IsControlDown()
        {
            return InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            RefreshAll();
            _state.RaiseStatus("座位图已刷新");
        }

        private async void BtnClearSeats_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.ClearSeat, async () =>
            {
                ClassGroup group = _state.Class;
                if (group == null || group.Classroom == null) return;
                if (_state.Settings.ConfirmOnClear)
                {
                    if (!await ConfirmDestructiveAsync(ClassAction.ClearSeat,
                        "确定清空所有座位上的学生吗？" + ConfirmDialogText.UndoableTail, "清空")) return;
                    if (!ReferenceEquals(_state.Class, group))
                    {
                        _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.ClearSeat));
                        return;
                    }
                }
                if (_state.ClearAllSeats())
                    _state.RaiseStatus("已清空座位（可撤销）");
            });
        }

        /// <summary>演示模式切换请求（由主窗口处理窗口级隐藏/恢复）。</summary>
        public event Action PresentationToggleRequested;

        private void BtnPresentation_Click(object sender, RoutedEventArgs e)
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return;
            }
            // 按钮随外壳一起隐藏后提示窗不会自动收起，进入全屏前主动关闭。
            PresentationTip.IsOpen = false;
            PresentationToggleRequested?.Invoke();
        }

        private async void BtnExportPng_Click(object sender, RoutedEventArgs e)
        {
            // 渲染与保存对话框都是异步的；连续点击会共用 ExportHost 并互相清空临时渲染内容。
            if (!_pngExportGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus("正在导出 PNG，请稍候");
                return;
            }
            try { await DialogHelper.RunSafeAsync(this.XamlRoot, "导出 PNG", ExportPngCoreAsync); }
            finally { lease?.Dispose(); }
        }

        private async Task ExportPngCoreAsync()
        {
            if (_state.Class == null || _state.Class.Classroom == null)
            {
                _state.RaiseStatus("没有打开的班级，无法导出 PNG");
                return;
            }
            if (_state.IsPresentationMode)
            {
                _state.RaiseStatus("请先退出演示模式再导出图片");
                return;
            }
            // await 后文档可能已切换：先捕获本次渲染对应的班级名与所在目录，保证文件名与内容一致。
            ClassGroup exportClass = _state.Class;
            string exportFilePath = _state.FilePath;
            string exportClassName = exportClass.Name;
            SeatingSnapshot previewSnapshot = CurrentPreviewSnapshot();

            SeatingChartView temp = new()
            {
                State = _state,
                ForceFullRender = true
            };
            ExportHost.Children.Clear();
            ExportHost.Children.Add(temp);
            string writtenPath = null;
            try
            {
                // 预览旧快照时导出座位图必须使用与预览完全相同的数据源，不能回退到当前真实教室。
                if (previewSnapshot != null) temp.PreviewSnapshot(previewSnapshot);
                else temp.Rebuild();
                Size content = temp.ContentSize;
                if (content.Width < 40 || content.Height < 40)
                {
                    _state.RaiseStatus("座位图尺寸异常，无法导出");
                    return;
                }
                temp.Width = content.Width;
                temp.Height = content.Height;
                ExportHost.Width = content.Width;
                ExportHost.Height = content.Height;
                this.UpdateLayout();

                // 限制单边长度、倍率与总像素，避免大教室一次分配数百 MB 像素缓冲。
                if (!ExportBudget.TryComputePixels(content.Width, content.Height,
                    out int pixelW, out int pixelH, out bool downsampled, out string budgetError))
                {
                    _state.RaiseStatus("导出 PNG 失败：" + budgetError);
                    return;
                }

                RenderTargetBitmap bitmap = new();
                await bitmap.RenderAsync(temp, pixelW, pixelH);
                IBuffer buffer = await bitmap.GetPixelsAsync();
                byte[] pixels = buffer.ToArray();
                if (!HasVisiblePixel(pixels))
                {
                    _state.RaiseStatus("导出 PNG 失败：渲染结果为空白，请刷新座位图后重试");
                    return;
                }

                string dir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                    exportFilePath, AppSettings.GetDefaultDataDirectory());
                string name = ExportFileNames.Sanitize(exportClassName)
                    + ExportFileNames.SnapshotPart(previewSnapshot?.Name)
                    + "座位图-" + ExportFileNames.StampMinute(DateTime.Now) + ".png";
                FileDialogResult picked = FileDialogHelper.SaveTextFile(_hwnd, dir, name,
                    "PNG 图片 (*.png)\0*.png\0所有文件 (*.*)\0*.*\0\0", "png");
                if (!picked.Ok)
                {
                    if (!picked.Canceled)
                        _state.RaiseStatus("打开导出对话框失败：" + picked.Error);
                    return;
                }
                string path = picked.Path;
                writtenPath = path;

                // 先在内存中渲染完整 PNG，再原子替换到目标路径，避免写入中断产生损坏图片。
                using (InMemoryRandomAccessStream mem = new())
                {
                    BitmapEncoder encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, mem);
                    encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
                        (uint)bitmap.PixelWidth, (uint)bitmap.PixelHeight, 96, 96, pixels);
                    await encoder.FlushAsync();
                    using DataReader reader = new(mem.GetInputStreamAt(0));
                    await reader.LoadAsync((uint)mem.Size);
                    byte[] data = new byte[mem.Size];
                    reader.ReadBytes(data);
                    AtomicFile.WriteAllBytes(path, data, createBackup: false);
                }
                _state.RaiseStatus("已导出 PNG" + (previewSnapshot != null
                    ? "（快照“" + SnapshotLifecycleFeedback.DisplayName(previewSnapshot) + "”）" : "") + "：" + path
                    + "（" + bitmap.PixelWidth + "×" + bitmap.PixelHeight
                    + (downsampled ? "，超大座位图已按像素上限降采样" : "") + "）");
            }
            catch (Exception ex)
            {
                CrashLog.Note("ExportPng", ex.ToString());
                _state.RaiseStatus("导出 PNG 失败：" + UserErrorText.Describe(ex, "导出 PNG", writtenPath));
            }
            finally
            {
                ExportHost.Children.Clear();
                // 临时视图用完即弃：停掉悬浮卡定时器，别让它比视图本身活得更久。
                temp.ReleaseHoverTracking();
                ExportHost.Width = double.NaN;
                ExportHost.Height = double.NaN;
            }
        }

        /// <summary>抽样检查 BGRA8 像素，任一不透明像素即视为渲染成功。</summary>
        private static bool HasVisiblePixel(byte[] pixels)
        {
            if (pixels == null || pixels.Length < 4) return false;
            int stride = 4;
            int count = pixels.Length / stride;
            // 按固定步长抽样，避免大图逐像素检查拖慢导出。
            int step = Math.Max(1, count / 20000);
            for (int i = 0; i < count; i += step)
            {
                if (pixels[i * stride + 3] != 0) return true;
            }
            return false;
        }

        private void BtnExportCsv_Click(object sender, RoutedEventArgs e)
        {
            if (_state == null || _state.Class == null || _state.Class.Classroom == null)
            {
                _state?.RaiseStatus("没有打开的班级，无法导出 CSV");
                return;
            }
            SeatingSnapshot previewSnapshot = CurrentPreviewSnapshot();
            Classroom exportRoom = previewSnapshot != null ? _chart.DisplayedClassroom : _state.Class.Classroom;
            if (exportRoom == null)
            {
                _state.RaiseStatus("没有可导出的座位布局");
                return;
            }
            string dir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                _state.FilePath, AppSettings.GetDefaultDataDirectory());
            string name = ExportFileNames.Sanitize(_state.Class.Name)
                + ExportFileNames.SnapshotPart(previewSnapshot?.Name) + "座位表.csv";
            FileDialogResult picked = FileDialogHelper.SaveTextFile(_hwnd, dir, name,
                "CSV 文件 (*.csv)\0*.csv\0所有文件 (*.*)\0*.*\0\0", "csv");
            if (!picked.Ok)
            {
                if (!picked.Canceled) _state.RaiseStatus("打开导出对话框失败：" + picked.Error);
                return;
            }
            string path = picked.Path;

            try
            {
                string csv = SeatingCsvExporter.BuildCsv(exportRoom);
                AtomicFile.WriteAllText(path, csv, new UTF8Encoding(true), createBackup: false);
                _state.RaiseStatus("已导出" + (previewSnapshot != null
                    ? "（快照“" + SnapshotLifecycleFeedback.DisplayName(previewSnapshot) + "”）" : "") + "：" + path);
            }
            catch (Exception ex)
            {
                CrashLog.Note("ExportSeatingCsv", ex.ToString());
                _state.RaiseStatus("导出失败：" + UserErrorText.Describe(ex, "导出座位表", path));
            }
        }

        #endregion

        #region 座位右键菜单

        private void Chart_SeatContextRequested(Seat seat, FrameworkElement target, Point position)
        {
            if (_state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.OpenSeatMenu));
                return;
            }
            MenuFlyout flyout = new();

            if (seat.IsActive)
            {
                MenuFlyoutItem assign = new()
                {
                    Text = seat.Student == null ? "安排学生…" : "更换学生…"
                };
                assign.Click += async (_, _) =>
                {
                    await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.AssignStudent,
                        () => PickAndAssignAsync(seat));
                };
                flyout.Items.Add(assign);

                if (seat.Student != null)
                {
                    MenuFlyoutItem edit = new() { Text = "编辑该学生…" };
                    Student student = seat.Student;
                    edit.Click += async (_, _) =>
                    {
                        await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.EditStudent, async () =>
                        {
                            ClassGroup group = _state.Class;
                            if (group == null) return;
                            Student edited = await StudentEditorDialog.ShowAsync(this.XamlRoot, student, group.Students,
                                (string reason) => _state.RaiseStatus("编辑学生的对话框未能打开：" + reason));
                            if (edited == null) return;
                            if (!ReferenceEquals(_state.Class, group))
                            {
                                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.EditStudent));
                                return;
                            }
                            // 撤销/重做会整体替换学生列表；按 Id 取回活学生，不能把字段写回旧引用。
                            Student liveStudent = _state.ResolveLiveStudent(student);
                            if (liveStudent == null)
                            {
                                _state.RaiseStatus("该学生已不存在，本次编辑已取消");
                                return;
                            }
                            if (!StudentFieldCopier.EditableFieldsDiffer(edited, liveStudent))
                            {
                                _state.RaiseStatus("学生信息没有变化");
                                return;
                            }
                            if (!_state.PushUndo(ClassAction.EditStudent)) return;
                            StudentEditorDialog.CopyEditableFields(edited, liveStudent);
                            _state.MarkDirty();
                            _state.RaiseSeatingChanged();
                            _state.RaiseStatus("已修改学生信息");
                        });
                    };
                    flyout.Items.Add(edit);

                    MenuFlyoutItem clear = new() { Text = "清空该座位" };
                    clear.Click += (_, _) =>
                    {
                        if (_state.ClearSeat(seat))
                            _state.RaiseStatus("已清空该座位（可撤销）");
                    };
                    flyout.Items.Add(clear);

                    SeatingRule fixedRule = FindFixedRule(seat.Student);
                    MenuFlyoutItem fix = new()
                    {
                        Text = fixedRule == null ? "设为固定位置" : "更新为此固定位置"
                    };
                    fix.Click += (_, _) => { SetSeatFixed(seat.Student, seat); };
                    flyout.Items.Add(fix);

                    if (fixedRule != null)
                    {
                        MenuFlyoutItem unfix = new() { Text = ClassActions.Name(ClassAction.UnfixSeatPosition) };
                        unfix.Click += (_, _) => { ClearSeatFixed(seat.Student); };
                        flyout.Items.Add(unfix);
                    }
                }
            }
            else if (seat.Student != null)
            {
                // 停用座位上残留的学生在座位图上可见，提供直接清空入口，便于清理旧/异常数据。
                MenuFlyoutItem clear = new() { Text = "清空该座位" };
                clear.Click += (_, _) =>
                {
                    if (_state.ClearSeat(seat))
                        _state.RaiseStatus("已清空该座位（可撤销）");
                };
                flyout.Items.Add(clear);
            }

            MenuFlyoutItem toggle = new()
            {
                Text = seat.IsActive ? "停用该座位" : "启用该座位"
            };
            bool targetActive = !seat.IsActive;
            toggle.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "座位启停", async () =>
                {
                    ClassGroup group = _state.Class;
                    if (group == null) return;
                    Seat liveSeat = _state.ResolveLiveSeat(seat);
                    if (liveSeat == null)
                    {
                        _state.RaiseStatus("座位图已刷新，请重试");
                        _state.RaiseSeatingChanged();
                        return;
                    }
                    if (liveSeat.IsActive == targetActive)
                    {
                        _state.RaiseStatus(WorkflowText.SeatToggleAlreadyStatus(targetActive,
                            liveSeat.Row + 1, liveSeat.Column + 1));
                        return;
                    }
                    if (!targetActive && liveSeat.IsActive && liveSeat.Student != null)
                    {
                        if (!await ConfirmDestructiveAsync(ClassAction.DisableSeat,
                            ConfirmDialogText.SeatDisableSingle(liveSeat.Student.Name,
                                SeatEditFeedback.FixedSeatDisableNote(group, liveSeat)), "停用")) return;
                        if (!ReferenceEquals(_state.Class, group))
                        {
                            _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.DisableSeat));
                            return;
                        }
                        liveSeat = _state.ResolveLiveSeat(seat);
                        if (liveSeat == null)
                        {
                            _state.RaiseStatus("座位图已刷新，请重试");
                            _state.RaiseSeatingChanged();
                            return;
                        }
                        if (liveSeat.IsActive == targetActive)
                        {
                            _state.RaiseStatus("座位状态已是最新");
                            return;
                        }
                    }
                    // 与教室布局页同一口径：改动成功才报“已启用/已停用第 X 排第 Y 列”，
                    // 被拒绝时状态层已经说明原因，这里不再补一句自相矛盾的成功提示。
                    if (_state.SetSeatActive(liveSeat, targetActive))
                        _state.RaiseStatus(WorkflowText.SeatToggleAppliedStatus(targetActive,
                            liveSeat.Row + 1, liveSeat.Column + 1));
                });
            };
            if (flyout.Items.Count > 0) flyout.Items.Add(new MenuFlyoutSeparator());
            flyout.Items.Add(toggle);

            flyout.ShowAt(target, position);
        }

        private async Task PickAndAssignAsync(Seat seat)
        {
            ClassGroup group = _state.Class;
            if (group == null) return;
            SeatPalette palette = Visuals.Palette(this);
            List<Student> students = [.. group.Students];
            List<Student> unseated = _state.GetUnseatedStudents();
            HashSet<string> unseatedIds = [];
            foreach (Student s in unseated) unseatedIds.Add(s.Id);
            students.Sort((Student a, Student b) =>
            {
                bool ua = unseatedIds.Contains(a.Id);
                bool ub = unseatedIds.Contains(b.Id);
                if (ua != ub) return ua ? -1 : 1;
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
            });

            TextBox search = new() { PlaceholderText = "搜索姓名或学号…" };
            AutomationProperties.SetName(search, "搜索学生");
            ListView list = new()
            {
                SelectionMode = ListViewSelectionMode.Single,
                Height = 340,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6)
            };
            AutomationProperties.SetName(list, "学生列表");

            Classroom room = group.Classroom;
            Dictionary<string, string> seatText = [];
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Student s = room.Seats[r, c].Student;
                    if (s != null) seatText[s.Id] = "第 " + (r + 1) + " 排第 " + (c + 1) + " 列";
                }
            }

            Action<string> fill = (string keyword) =>
            {
                list.Items.Clear();
                foreach (Student s in students)
                {
                    if (!string.IsNullOrEmpty(keyword))
                    {
                        string k = keyword.Trim();
                        if ((s.Name ?? "").IndexOf(k, StringComparison.CurrentCultureIgnoreCase) < 0
                            && (s.StudentNumber ?? "").IndexOf(k, StringComparison.OrdinalIgnoreCase) < 0)
                            continue;
                    }
                    if (!seatText.TryGetValue(s.Id, out string extra))
                        extra = "未入座";
                    List<string> details = [s.HasGender ? Visuals.GenderText(s.Gender) : "性别未填"];
                    if (s.HasHeight) details.Add("身高 " + s.Height + "cm");
                    if (s.HasVision) details.Add("视力 " + s.VisionText);
                    details.Add(extra);
                    string detail = string.Join(" · ", details);

                    StackPanel itemPanel = new() { Spacing = 1, Padding = new Thickness(2) };
                    TextBlock name = new() { Text = s.Name, FontWeight = FontWeights.SemiBold };
                    TextBlock detailText = new()
                    {
                        Text = detail,
                        FontSize = 11,
                        Foreground = Visuals.Brush(palette.SeatSubText)
                    };
                    itemPanel.Children.Add(name);
                    itemPanel.Children.Add(detailText);

                    ListViewItem item = new()
                    {
                        Content = itemPanel,
                        Tag = s,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch
                    };
                    list.Items.Add(item);
                }
            };

            fill("");
            search.TextChanged += (_, _) => { fill(search.Text); };

            StackPanel panel = new() { Spacing = 8, Width = 400 };
            panel.Children.Add(search);
            panel.Children.Add(list);
            TextBlock hint = new()
            {
                Text = "已入座的学生也可以选择，系统会把他/她从原座位移过来。",
                FontSize = 11,
                Foreground = Visuals.Brush(palette.SeatSubText),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(hint);

            ContentDialog dialog = new()
            {
                XamlRoot = this.XamlRoot,
                Title = string.Format("第 {0} 排第 {1} 列 · 安排学生", seat.Row + 1, seat.Column + 1),
                Content = panel,
                PrimaryButtonText = "安排",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            if (seat.Student != null) dialog.SecondaryButtonText = "清空该座位";

            list.SelectionChanged += (_, _) =>
            {
                dialog.IsPrimaryButtonEnabled = list.SelectedItem != null;
            };
            dialog.IsPrimaryButtonEnabled = false;
            dialog.Opened += (_, _) => { search.Focus(FocusState.Programmatic); };

            string pickError = null;
            ContentDialogResult result = await DialogHelper.ShowAsync(dialog,
                (string reason) => { pickError = reason; });
            if (!string.IsNullOrEmpty(pickError))
            {
                // 选择框没打开≠用户取消：说清原因，否则点击座位像是没反应。
                _state.RaiseStatus("安排学生的选择框未能打开：" + pickError);
                return;
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.AssignStudent));
                return;
            }
            if (result == ContentDialogResult.Primary)
            {
                ListViewItem selected = list.SelectedItem as ListViewItem;
                Student chosen = selected == null ? null : selected.Tag as Student;
                if (chosen == null) return;
                Seat liveSeat = _state.ResolveLiveSeat(seat) ?? seat;
                // 顶替原有学生时要点名被移出的人：只报“已安排 张三”，李四 像是自己离座的。
                string replacedName = liveSeat.Student != null && liveSeat.Student.Id != chosen.Id
                    ? liveSeat.Student.Name : null;
                if (_state.AssignStudent(liveSeat, chosen))
                {
                    _state.RaiseStatus(WorkflowText.SeatAssignStatus(chosen.Name, replacedName,
                        SeatEditFeedback.AssignFixedNote(group, liveSeat, chosen)));
                }
                else if (UndoChangeGuard.AssignStudentUnchanged(_state.Class == null ? null : _state.Class.Classroom,
                    liveSeat, _state.ResolveLiveStudent(chosen)))
                {
                    // 选择框里已入座的学生也可以再选一次，落在同一座位就是空操作；
                    // 不说明的话点了“安排”像没生效。其余失败原因由状态层给出。
                    _state.RaiseStatus(WorkflowText.SeatAssignUnchangedStatus(chosen.Name,
                        liveSeat.Row + 1, liveSeat.Column + 1));
                }
            }
            else if (result == ContentDialogResult.Secondary)
            {
                if (_state.ClearSeat(seat))
                    _state.RaiseStatus("已清空该座位（可撤销）");
            }
        }

        #endregion

        #region 固定位置规则

        private SeatingRule FindFixedRule(Student student)
        {
            if (student == null) return null;
            foreach (SeatingRule rule in _state.Class.Rules)
            {
                if (rule.GetEffectiveType() == RuleType.FixedPosition
                    && rule.StudentIds != null && rule.StudentIds.Contains(student.Id))
                    return rule;
            }
            return null;
        }

        private void SetSeatFixed(Student student, Seat seat)
        {
            Student liveStudent = _state.ResolveLiveStudent(student);
            Seat liveSeat = _state.ResolveLiveSeat(seat);
            if (liveStudent == null || liveSeat == null)
            {
                _state.RaiseStatus("座位或学生已变化，请刷新后重试");
                _state.RaiseSeatingChanged();
                return;
            }
            student = liveStudent;
            seat = liveSeat;
            SeatingRule rule = FindFixedRule(student);
            if (UndoChangeGuard.FixedPositionRuleAlreadyMatches(rule, student, seat))
            {
                _state.RaiseStatus("该学生已经固定在此座位");
                return;
            }
            if (!_state.PushUndo(ClassAction.FixSeatPosition)) return;
            if (rule != null && (rule.StudentIds == null || rule.StudentIds.Count != 1))
            {
                // 固定位置规则只能对应一个目标座位；旧规则若含多名学生，先把当前学生拆出来。
                rule.StudentIds.Remove(student.Id);
                rule = null;
            }
            if (rule == null)
            {
                rule = new SeatingRule(RuleType.FixedPosition, "固定位置")
                {
                    Priority = RulePriority.Hard
                };
                _state.Class.Rules.Add(rule);
            }
            // 必须写成“指定学生”，不能保留“所有学生”，否则规则会要求全班坐到同一座位。
            rule.StudentSelector = StudentSelectorType.Individual;
            rule.StudentIds = [student.Id];
            // 若命中的旧规则被手动禁用，重新固定时要一并启用，否则界面显示已固定但实际不生效。
            rule.IsEnabled = true;
            rule.TargetRow = seat.Row;
            rule.TargetColumn = seat.Column;
            rule.SetParam(SeatingRule.ParamKeys.Row, (seat.Row + 1).ToString());
            rule.SetParam(SeatingRule.ParamKeys.Column, (seat.Column + 1).ToString());
            _state.MarkDirty();
            _state.RaiseClassChanged();
            _state.RaiseStatus(string.Format("已固定 {0} 到第 {1} 排第 {2} 列",
                student.Name, seat.Row + 1, seat.Column + 1));
        }

        private void ClearSeatFixed(Student student)
        {
            Student liveStudent = _state.ResolveLiveStudent(student);
            if (liveStudent == null)
            {
                _state.RaiseStatus("该学生已不存在，请刷新后重试");
                _state.RaiseSeatingChanged();
                return;
            }
            student = liveStudent;
            SeatingRule rule = FindFixedRule(student);
            if (rule == null) return;
            if (!_state.PushUndo(ClassAction.UnfixSeatPosition)) return;
            rule.StudentIds?.Remove(student.Id);
            if (rule.StudentIds == null || rule.StudentIds.Count == 0)
            {
                _state.Class.Rules.Remove(rule);
                // 规则可能是某个组合的子规则，删除后同步清理父规则里的引用。
                foreach (SeatingRule other in _state.Class.Rules)
                {
                    other.ChildRuleIds?.RemoveAll(id => id == rule.Id);
                }
            }
            _state.MarkDirty();
            _state.RaiseClassChanged();
            _state.RaiseStatus("已取消 " + student.Name + " 的固定座位");
        }

        #endregion

        #region 快照

        private void RefreshSnapshots(bool force = false)
        {
            if (!HasClass)
            {
                _suppressPreview = true;
                _snapshotItemIds.Clear();
                ListSnapshots.Items.Clear();
                _suppressPreview = false;
                _snapshotListSignature = null;
                UpdateSnapshotUi(false);
                UpdateSnapshotCount();
                return;
            }
            List<SeatingSnapshot> snapshots = _state.Class.Snapshots;
            List<int> displayIndices = GetSnapshotDisplayIndices();
            string signature = SeatingSnapshotQuery.ListSignature(snapshots, displayIndices,
                _state.Class.CurrentSnapshotIndex, CanEditSnapshots);
            // 座位交换/编辑只改当前布局时快照条目未变，跳过整表重建以保留滚动位置与悬停状态。
            if (!force && string.Equals(signature, _snapshotListSignature, StringComparison.Ordinal))
            {
                UpdateSnapshotUi(_previewing);
                UpdateSnapshotCount();
                return;
            }

            bool hadFocus = ListSnapshots.FocusState != FocusState.Unfocused;
            string selectedId = null;
            if (ListSnapshots.SelectedItem is ListViewItem selectedItem)
                _snapshotItemIds.TryGetValue(selectedItem, out selectedId);

            _suppressPreview = true;
            _snapshotItemIds.Clear();
            ListSnapshots.Items.Clear();
            foreach (int i in displayIndices)
            {
                ListViewItem item = BuildSnapshotItem(i, snapshots[i]);
                _snapshotItemIds[item] = snapshots[i] == null ? null : snapshots[i].Id;
                ListSnapshots.Items.Add(item);
            }
            _snapshotListSignature = signature;

            // 新增/删除/排序会使索引变化，优先按快照 Id 找回原来选中的项。
            ListViewItem target = FindSnapshotItemById(selectedId);
            if (target == null)
            {
                int current = _state.Class.CurrentSnapshotIndex;
                if (current >= 0 && current < snapshots.Count)
                    target = FindSnapshotItem(current);
            }
            if (target == null && ListSnapshots.Items.Count > 0)
                target = (ListViewItem)ListSnapshots.Items[0];
            ListSnapshots.SelectedItem = target;
            _suppressPreview = false;

            // 选中项与正在预览的快照不再是同一份时才结束预览：切换排序/筛选会让同一条快照换序号，
            // 旧口径按序号比较会把正在看的预览莫名其妙地顶掉，还会多绘一次座位图并重算违规标注。
            int selectedIndex = SelectedSnapshotIndex;
            SeatingSnapshot selectedSnap = selectedIndex >= 0 && selectedIndex < snapshots.Count
                ? snapshots[selectedIndex] : null;
            if (_previewing && !SnapshotLifecycleFeedback.SameSnapshot(selectedSnap, _previewId, _previewRef))
                EndSnapshotPreview();
            UpdateSnapshotUi(_previewing);
            UpdateSnapshotCount();
            // 键盘操作（Enter/F2/Delete）或右键操作刷新列表后，把焦点留在新的选中项上。
            if (hadFocus)
            {
                try
                {
                    if (target != null) target.Focus(FocusState.Programmatic);
                    else ListSnapshots.Focus(FocusState.Programmatic);
                }
                catch { }
            }
        }

        private ListViewItem BuildSnapshotItem(int index, SeatingSnapshot snap)
        {
            SeatPalette palette = Visuals.Palette(this);
            StackPanel panel = new() { Spacing = 2, Padding = new Thickness(2) };
            Grid top = new();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 旧文件里的快照可以没有名字：直接铺到列表上就是一个空标题（悬停也是空的），
            // 读屏念出来只剩“快照 ”。与载入告警同一口径写「未命名」，重命名对话框仍用原名。
            string shownName = SnapshotLifecycleFeedback.DisplayName(snap);
            TextBlock name = new()
            {
                Text = shownName,
                FontWeight = FontWeights.SemiBold,
                FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTipService.SetToolTip(name, shownName);
            top.Children.Add(name);

            if (index == _state.Class.CurrentSnapshotIndex)
            {
                Border chip = new()
                {
                    Background = Visuals.Brush(palette.SnapshotChipBg),
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(6, 1, 6, 1),
                    VerticalAlignment = VerticalAlignment.Center
                };
                TextBlock chipText = new()
                {
                    Text = "当前",
                    FontSize = 10,
                    Foreground = Visuals.Brush(palette.SnapshotChipText)
                };
                chip.Child = chipText;
                Grid.SetColumn(chip, 1);
                top.Children.Add(chip);
            }
            panel.Children.Add(top);

            string meta = string.Format("{0} · {1:MM-dd HH:mm} · {2} 人",
                Visuals.SnapshotTypeText(snap.Type), snap.CreateTime, snap.Assignments.Count);
            TextBlock metaText = new()
            {
                Text = meta,
                FontSize = 11,
                Foreground = Visuals.Brush(palette.SeatSubText)
            };
            panel.Children.Add(metaText);

            if (snap.HardTotal + snap.SoftTotal > 0)
            {
                TextBlock score = new()
                {
                    Text = string.Format(CultureInfo.InvariantCulture,
                        "硬约束 {0}/{1} · 软约束 {2}/{3} · 总罚分 {4}",
                        snap.HardSatisfied, snap.HardTotal, snap.SoftSatisfied, snap.SoftTotal, snap.TotalScore),
                    FontSize = 11,
                    Foreground = Visuals.Brush(palette.SeatSubText)
                };
                panel.Children.Add(score);
            }

            if (!string.IsNullOrEmpty(snap.Description))
            {
                TextBlock desc = new()
                {
                    Text = snap.Description,
                    FontSize = 11,
                    Foreground = Visuals.Brush(palette.SeatSubText),
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                ToolTipService.SetToolTip(desc, snap.Description);
                panel.Children.Add(desc);
            }

            ListViewItem item = new()
            {
                Content = panel,
                Tag = index,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                IsDoubleTapEnabled = true
            };
            AutomationProperties.SetName(item, "快照 " + shownName);
            AutomationProperties.SetHelpText(item, WorkflowText.SnapshotItemHelpText(
                CanEditSnapshots, _state.IsPresentationMode));
            item.DoubleTapped += SnapshotItem_DoubleTapped;
            item.RightTapped += SnapshotItem_RightTapped;
            return item;
        }

        private void SnapshotItem_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            ListViewItem item = sender as ListViewItem;
            if (item == null || !(item.Tag is int index)) return;
            e.Handled = true;
            RestoreSnapshotAt(index);
        }

        private void SnapshotItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ListViewItem item = sender as ListViewItem;
            if (item == null || !(item.Tag is int index)) return;
            e.Handled = true;
            if (!HasClass) return;
            if (index < 0 || index >= _state.Class.Snapshots.Count) return;
            if (SelectedSnapshotIndex != index) ListSnapshots.SelectedItem = FindSnapshotItem(index);
            ShowSnapshotContextMenu(item, index, e.GetPosition(item));
        }

        private void ShowSnapshotContextMenu(ListViewItem item, int index, Point position)
        {
            if (item == null || !HasClass) return;
            if (index < 0 || index >= _state.Class.Snapshots.Count) return;
            bool canEdit = CanEditSnapshots;
            // 右键菜单里的每一项都写明“这项会做什么”，灰掉时再追加原因；过去同名操作在按钮上有悬停说明、
            // 在右键菜单里既没有说明也没有理由，用户只能点了才知道不能点。
            string readOnly = SnapshotReadOnlyNote();

            MenuFlyout flyout = new();
            MenuFlyoutItem restore = new()
            {
                Text = "恢复此快照",
                IsEnabled = canEdit,
                KeyboardAcceleratorTextOverride = "Enter"
            };
            ToolTipService.SetToolTip(restore, ShortcutConsistency.ButtonTooltip(
                SnapshotLifecycleFeedback.RestoreTip, canEdit ? "" : readOnly));
            restore.Click += (_, _) => { RestoreSnapshotAt(index); };
            flyout.Items.Add(restore);
            MenuFlyoutItem duplicate = new() { Text = "复制此快照（副本）", IsEnabled = canEdit };
            ToolTipService.SetToolTip(duplicate, ShortcutConsistency.ButtonTooltip(
                SnapshotLifecycleFeedback.DuplicateTip, canEdit ? "" : readOnly));
            duplicate.Click += (_, _) =>
            {
                if (!EnsureSnapshotsEditable(ClassAction.DuplicateSnapshot)) return;
                _state.DuplicateSnapshot(index);
            };
            flyout.Items.Add(duplicate);
            MenuFlyoutItem copyInfo = new() { Text = "复制快照信息" };
            ToolTipService.SetToolTip(copyInfo, SnapshotLifecycleFeedback.CopyInfoTip);
            copyInfo.Click += (_, _) => { CopySnapshotInfo(_state.Class.GetSnapshot(index)); };
            flyout.Items.Add(copyInfo);
            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem rename = new()
            {
                Text = "重命名…",
                IsEnabled = canEdit,
                KeyboardAcceleratorTextOverride = "F2"
            };
            ToolTipService.SetToolTip(rename, ShortcutConsistency.ButtonTooltip(
                SnapshotLifecycleFeedback.RenameTip, canEdit ? "" : readOnly));
            rename.Click += (_, _) =>
            {
                _ = DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.RenameSnapshot,
                    () => RenameSnapshotAt(index));
            };
            flyout.Items.Add(rename);
            MenuFlyoutItem delete = new()
            {
                Text = "删除此快照",
                IsEnabled = canEdit,
                KeyboardAcceleratorTextOverride = "Delete"
            };
            ToolTipService.SetToolTip(delete, ShortcutConsistency.ButtonTooltip(
                SnapshotLifecycleFeedback.DeleteTip, canEdit ? "" : readOnly));
            delete.Click += (_, _) =>
            {
                _ = DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteSnapshot,
                    () => DeleteSnapshotAt(index));
            };
            flyout.Items.Add(delete);
            if (_previewing)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                MenuFlyoutItem exit = new() { Text = "退出预览" };
                ToolTipService.SetToolTip(exit, SnapshotLifecycleFeedback.ExitPreviewTip);
                exit.Click += (_, _) => { EndSnapshotPreview(); };
                flyout.Items.Add(exit);
            }
            flyout.ShowAt(item, position);
        }

        private void ListSnapshots_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (Visuals.FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) return;
            e.Handled = true;
            ShowSnapshotEmptyAreaMenu(e.GetPosition(ListSnapshots));
        }

        private void ShowSnapshotEmptyAreaMenu(Point position)
        {
            if (!HasClass) return;
            MenuFlyout flyout = new();
            string readOnly = SnapshotReadOnlyNote();
            bool canSave = InteractionPolicy.CanSaveSnapshot(HasClass,
                _state.IsArranging, _state.IsPresentationMode, _previewing);
            MenuFlyoutItem save = new()
            {
                Text = "保存当前布局为快照",
                IsEnabled = canSave
            };
            ToolTipService.SetToolTip(save, ShortcutConsistency.ButtonTooltip(SnapshotLifecycleFeedback.SaveTip,
                canSave ? "" : readOnly,
                canSave || !_previewing ? "" : ShortcutConsistency.SnapshotPreviewNote));
            save.Click += (_, _) => { BtnSaveSnapshot_Click(save, new RoutedEventArgs()); };
            flyout.Items.Add(save);
            if (!string.IsNullOrEmpty(TxtSnapshotSearch.Text))
            {
                MenuFlyoutItem clear = new() { Text = "清空搜索" };
                ToolTipService.SetToolTip(clear, "清掉搜索框里的关键词，恢复显示全部快照");
                clear.Click += (_, _) => { TxtSnapshotSearch.Text = ""; };
                flyout.Items.Add(clear);
            }
            flyout.Items.Add(new MenuFlyoutSeparator());
            bool canClearAll = InteractionPolicy.CanClearSnapshots(_state.Class.Snapshots.Count,
                _state.IsArranging, _state.IsPresentationMode);
            MenuFlyoutItem clearAll = new()
            {
                Text = "清空全部快照…",
                IsEnabled = canClearAll
            };
            ToolTipService.SetToolTip(clearAll, ShortcutConsistency.ButtonTooltip(SnapshotLifecycleFeedback.ClearAllTip,
                canClearAll ? "" : readOnly,
                canClearAll || _state.Class.Snapshots.Count > 0 ? "" : ShortcutConsistency.NoSnapshotYetNote));
            clearAll.Click += (_, _) => { BtnClearSnapshots_Click(clearAll, new RoutedEventArgs()); };
            flyout.Items.Add(clearAll);
            flyout.ShowAt(ListSnapshots, position);
        }

        private void ShowSnapshotKeyboardContextMenu()
        {
            if (ListSnapshots.SelectedItem is ListViewItem item && item.Tag is int index)
            {
                if (HasClass && index >= 0 && index < _state.Class.Snapshots.Count)
                {
                    ShowSnapshotContextMenu(item, index,
                        new Point(8, Math.Max(8, item.ActualHeight / 2)));
                    return;
                }
            }
            ShowSnapshotEmptyAreaMenu(new Point(8, 8));
        }

        private void ListSnapshots_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (KeyboardAccess.IsContextMenuKey(e))
            {
                e.Handled = true;
                ShowSnapshotKeyboardContextMenu();
                return;
            }
            if (e.Key != VirtualKey.Enter && e.Key != VirtualKey.F2 && e.Key != VirtualKey.Delete) return;
            e.Handled = true;
            // 先按按键确定这次是哪个快照动作，守卫才能说出「不能恢复/重命名/删除快照」，
            // 而不是笼统回答「不能修改快照」。
            ClassAction verb = e.Key == VirtualKey.Enter ? ClassAction.RestoreSnapshot
                : (e.Key == VirtualKey.F2 ? ClassAction.RenameSnapshot : ClassAction.DeleteSnapshot);
            if (!EnsureSnapshotsEditable(verb)) return;
            int index = SelectedSnapshotIndex;
            if (index < 0 || index >= _state.Class.Snapshots.Count) return;
            if (e.Key == VirtualKey.Enter)
            {
                RestoreSnapshotAt(index);
            }
            else if (e.Key == VirtualKey.F2)
            {
                _ = DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.RenameSnapshot,
                    () => RenameSnapshotAt(index));
            }
            else if (e.Key == VirtualKey.Delete)
            {
                _ = DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteSnapshot,
                    () => DeleteSnapshotAt(index));
            }
        }

        private void FocusSelectedSnapshot()
        {
            if (!HasClass) return;
            try
            {
                ListViewItem target = FindSnapshotItem(SelectedSnapshotIndex);
                if (target != null) target.Focus(FocusState.Programmatic);
                else ListSnapshots.Focus(FocusState.Programmatic);
            }
            catch { }
        }

        public void FocusSearch()
        {
            TxtSnapshotSearch.Focus(FocusState.Programmatic);
            TxtSnapshotSearch.SelectAll();
        }

        private void SnapshotSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            BtnClearSnapshotSearch.Visibility = string.IsNullOrEmpty(TxtSnapshotSearch.Text)
                ? Visibility.Collapsed : Visibility.Visible;
            RefreshSnapshots();
        }

        private void BtnClearSnapshotSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtSnapshotSearch.Text = "";
            TxtSnapshotSearch.Focus(FocusState.Programmatic);
        }

        private void SnapshotSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSnapshotRefresh) return;
            RefreshSnapshots();
        }

        private void SnapshotFilter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSnapshotRefresh) return;
            RefreshSnapshots();
        }

        private void BtnSnapshotSortDir_Click(object sender, RoutedEventArgs e)
        {
            _snapshotSortDescending = !_snapshotSortDescending;
            BtnSnapshotSortDir.Content = _snapshotSortDescending ? "↓ 降序" : "↑ 升序";
            AutomationProperties.SetName(BtnSnapshotSortDir, WorkflowText.SnapshotSortDirectionName(_snapshotSortDescending));
            RefreshSnapshots();
        }

        private void CopySnapshotInfo(SeatingSnapshot snap)
        {
            if (snap == null) return;
            StringBuilder sb = new();
            sb.AppendLine("快照：" + SnapshotLifecycleFeedback.DisplayName(snap));
            sb.AppendLine("时间：" + ExportFileNames.FullTimestamp(snap.CreateTime));
            sb.AppendLine("类型：" + Visuals.SnapshotTypeText(snap.Type));
            sb.AppendLine("人数：" + snap.Assignments.Count);
            if (snap.HardTotal + snap.SoftTotal > 0)
                sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                    "硬约束 {0}/{1} · 软约束 {2}/{3} · 总罚分 {4}",
                    snap.HardSatisfied, snap.HardTotal, snap.SoftSatisfied, snap.SoftTotal, snap.TotalScore));
            if (!string.IsNullOrEmpty(snap.Description))
                sb.AppendLine("说明：" + snap.Description);
            CopyToClipboard(sb.ToString().TrimEnd(), SnapshotLifecycleFeedback.DisplayName(snap));
        }

        private void CopyToClipboard(string text, string snapshotName)
        {
            if (ClipboardHelper.SetText(text))
                _state.RaiseStatus(ClassDocumentFeedback.CopyStatus(CopyObject.SnapshotInfo, snapshotName));
            else
                _state.RaiseStatus(ClassDocumentFeedback.CopyFailed(CopyObject.SnapshotInfo));
        }

        private void BtnSaveSnapshot_Click(object sender, RoutedEventArgs e)
        {
            if (!EnsureSnapshotsEditable(ClassAction.SaveSnapshot)) return;
            if (_previewing)
            {
                _state.RaiseStatus("正在预览快照，请先退出预览再保存当前布局");
                return;
            }
            // 一键保存：默认用时间命名，需要时可在下方重命名，避免每次保存都弹窗打断操作。
            string name = "快照 " + DateTime.Now.ToString("MM-dd HH:mm:ss");
            ClassGroup group = _state.Class;
            int before = group == null || group.Snapshots == null ? 0 : group.Snapshots.Count;
            if (_state.SaveSnapshot(name, SnapshotType.Manual))
            {
                int after = group == null || group.Snapshots == null ? before : group.Snapshots.Count;
                // 达到上限时最早一条会被挤掉，过去完全没提示；这里按前后条数说明被移除的快照。
                _state.RaiseStatus(ConfirmDialogText.SnapshotSavedStatus(name,
                    ConfirmDialogText.CountEvicted(before, after)));
            }
        }

        private void BtnRestoreSnapshot_Click(object sender, RoutedEventArgs e)
        {
            RestoreSnapshotAt(SelectedSnapshotIndex);
        }

        private void RestoreSnapshotAt(int index)
        {
            if (!EnsureSnapshotsEditable(ClassAction.RestoreSnapshot)) return;
            SeatingSnapshot snap = _state.Class.GetSnapshot(index);
            if (snap == null)
            {
                _state.RaiseStatus("请先在右侧选择一个快照");
                return;
            }
            EndSnapshotPreview();
            // 恢复后的状态由 AppState 一条写完（含“已按快照重建教室布局”“有 N 个座位无法还原”），
            // 这里再补一句“已恢复快照：X（可撤销）”会把那些原因顶掉，用户只看到恢复了、看不到丢了什么。
            _state.RestoreSnapshot(index);
        }

        private async void BtnRenameSnapshot_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.RenameSnapshot,
                () => RenameSnapshotAt(SelectedSnapshotIndex));
        }

        private async Task RenameSnapshotAt(int index)
        {
            if (!EnsureSnapshotsEditable(ClassAction.RenameSnapshot)) return;
            ClassGroup group = _state.Class;
            SeatingSnapshot snap = group.GetSnapshot(index);
            if (snap == null)
            {
                _state.RaiseStatus("请先在右侧选择一个快照");
                return;
            }
            string name = await DialogHelper.InputAsync(this.XamlRoot, ClassAction.RenameSnapshot, "快照名称", snap.Name,
                "快照名称不能为空。");
            if (name == null) return;
            if (string.IsNullOrWhiteSpace(name))
            {
                _state.RaiseStatus("快照名称不能为空");
                return;
            }
            string trimmed = name.Trim();
            if (trimmed == (snap.Name ?? ""))
            {
                // 输入与原名称相同：过去点了确定毫无反馈，现在明确说明“没有改动”。
                _state.RaiseStatus(ConfirmDialogText.UnchangedStatus("快照名称"));
                return;
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.RenameSnapshot));
                return;
            }
            int current = string.IsNullOrEmpty(snap.Id)
                ? group.Snapshots.IndexOf(snap) : group.IndexOfSnapshot(snap.Id);
            if (current < 0)
            {
                _state.RaiseStatus("该快照已不存在，本次重命名已取消");
                return;
            }
            if (_state.RenameSnapshot(current, name.Trim()))
            {
                _state.RaiseStatus("快照已重命名为：" + name.Trim());
                FocusSelectedSnapshot();
            }
        }

        private async void BtnDeleteSnapshot_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteSnapshot,
                () => DeleteSnapshotAt(SelectedSnapshotIndex));
        }

        private async Task DeleteSnapshotAt(int index)
        {
            if (!EnsureSnapshotsEditable(ClassAction.DeleteSnapshot)) return;
            ClassGroup group = _state.Class;
            SeatingSnapshot snap = group.GetSnapshot(index);
            if (snap == null)
            {
                _state.RaiseStatus("请先在右侧选择一个快照");
                return;
            }
            string shown = SnapshotLifecycleFeedback.DisplayName(snap);
            if (!await ConfirmDestructiveAsync(ClassAction.DeleteSnapshot,
                "确定删除快照“" + shown + "”吗？" + ConfirmDialogText.UndoableTail, "删除")) return;
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus("班级已切换，本次删除已取消");
                return;
            }
            int current = string.IsNullOrEmpty(snap.Id)
                ? group.Snapshots.IndexOf(snap) : group.IndexOfSnapshot(snap.Id);
            if (current < 0)
            {
                _state.RaiseStatus("该快照已不存在，本次删除已取消");
                return;
            }
            if (_state.DeleteSnapshot(current))
            {
                _state.RaiseStatus(SnapshotLifecycleFeedback.DeleteStatus(snap));
                FocusSelectedSnapshot();
            }
        }

        private async void BtnClearSnapshots_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.ClearSnapshots, async () =>
            {
                if (!EnsureSnapshotsEditable(ClassAction.ClearSnapshots)) return;
                ClassGroup group = _state.Class;
                if (group == null || group.Snapshots.Count == 0) return;
                if (!await ConfirmDestructiveAsync(ClassAction.ClearSnapshots,
                    "确定清空全部 " + group.Snapshots.Count + " 条快照吗？" + ConfirmDialogText.UndoableTail,
                    "清空")) return;
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.ClearSnapshots));
                    return;
                }
                if (_state.ClearSnapshots())
                    _state.RaiseStatus("已清空快照（可撤销）");
            });
        }

        #endregion
    }
}
