using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.WinUI.Helpers;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace ClassSeating.WinUI.Pages
{
    public sealed partial class ClassroomPage : UserControl, IPageLifecycle
    {
        private readonly AppState _state;
        private bool _suppress;
        private readonly DeferredRefreshGate _refreshGate = new();
        private bool _pendingClassChange;
        private bool _pendingSeatingChange;

        public ClassroomPage(AppState state)
        {
            _state = state;
            InitializeComponent();

            CboDirection.Items.Add("上方（讲台在上）");
            CboDirection.Items.Add("下方（讲台在下）");
            CboDirection.Items.Add("右方（讲台在右）");
            CboDirection.Items.Add("左方（讲台在左）");

            TglDeskmates.Toggled += (_, _) =>
            {
                if (_suppress) return;
                NumPerDesk.IsEnabled = TglDeskmates.IsOn;
                TglEditDeskmate.IsEnabled = TglDeskmates.IsOn;
                if (!TglDeskmates.IsOn) TglEditDeskmate.IsOn = false;
                BuildPreview();
            };
            // 预览所见即所得：控件值变化立即重建预览，无需等“应用布局”。
            NumRows.ValueChanged += (_, _) => { if (!_suppress) { RevalidateLayoutInputs(); BuildPreview(); }; };
            NumCols.ValueChanged += (_, _) => { if (!_suppress) { RevalidateLayoutInputs(); BuildPreview(); }; };
            NumPodium.ValueChanged += (_, _) => { if (!_suppress) { RevalidateLayoutInputs(); BuildPreview(); }; };
            NumPerDesk.ValueChanged += (_, _) => { if (!_suppress) { RevalidateLayoutInputs(); BuildPreview(); }; };
            CboDirection.SelectionChanged += (_, _) => { if (!_suppress) BuildPreview(); };

            _state.ClassChanged += OnClassChanged;
            // 座位启用/停用、安排学生等只触发 SeatingChanged，预览需要跟随即时刷新。
            _state.SeatingChanged += OnSeatingChanged;
            this.ActualThemeChanged += (_, _) =>
            {
                // 主题切换后重取提示色，避免深色主题下沿用浅色主题的报错颜色。
                if (LblLayoutError != null && LblLayoutError.Visibility == Visibility.Visible)
                    ShowLayoutError(LblLayoutError.Text);
                if (_refreshGate.CanRefreshNow()) BuildPreview();
                else _pendingSeatingChange = true;
            };
            RefreshFromClass();
            Loaded += ClassroomPage_Loaded;
        }

        public void OnPageDeactivated()
        {
            _refreshGate.Deactivate();
        }

        public void OnPageActivated()
        {
            if (!_refreshGate.Activate()) return;
            if (_pendingClassChange)
            {
                _pendingClassChange = false;
                _pendingSeatingChange = false;
                RefreshFromClass();
            }
            else if (_pendingSeatingChange)
            {
                _pendingSeatingChange = false;
                if (_state.Class == null) return;
                BuildPreview();
                UpdateSummary();
            }
        }

        private bool _scrollReset;
        private double _previewViewport;
        private double _previewViewportH;

        private void PreviewScroll_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            double width = PreviewScroll.ViewportWidth;
            if (width <= 0) width = e.NewSize.Width;
            double height = PreviewScroll.ViewportHeight;
            if (height <= 0) height = e.NewSize.Height;
            if (width <= 0) return;
            // 宽高任一明显变化都要重算座位尺寸，否则窗口变矮时预览会被截掉。
            if (Math.Abs(width - _previewViewport) < 24 && Math.Abs(height - _previewViewportH) < 24) return;
            _previewViewport = width;
            _previewViewportH = height;
            if (_state.Class != null)
            {
                if (_refreshGate.CanRefreshNow()) BuildPreview();
                else _pendingSeatingChange = true;
            }
        }

        private void ClassroomPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_scrollReset) return;
            _scrollReset = true;
            // 首次显示时焦点会把参数面板滚动到中部，令“布局参数”和字段标题被顶出视野。
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                LayoutScroll?.ChangeView(null, 0, null, true);
            });
        }

        private void OnClassChanged()
        {
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingClassChange = true;
                return;
            }
            RefreshFromClass();
        }

        private void OnSeatingChanged()
        {
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingSeatingChange = true;
                return;
            }
            if (_state.Class == null) return;
            BuildPreview();
            UpdateSummary();
        }

        private void RefreshFromClass()
        {
            if (_state.Class == null) return;
            Classroom room = _state.Class.Classroom;

            _suppress = true;
            ClearLayoutError();
            NumRows.Value = room.Rows;
            NumCols.Value = room.Columns;
            CboDirection.SelectedIndex = (int)room.Direction;
            NumPodium.Value = room.PodiumWidth;
            TglDeskmates.IsOn = room.HasDeskmates;
            NumPerDesk.Value = room.StudentsPerDesk;
            NumPerDesk.IsEnabled = room.HasDeskmates;
            TglEditDeskmate.IsOn = false;
            TglEditDeskmate.IsEnabled = room.HasDeskmates;
            _suppress = false;

            BuildPreview();
            UpdateSummary();
        }

        private void UpdateSummary()
        {
            Classroom room = _state.Class.Classroom;
            SeatOccupancySummary occupancy = SeatOccupancySummary.From(room, _state.Class.Students.Count);
            LblSummary.Text = occupancy.FormatClassroomSummary(
                room.Rows, room.Columns, Visuals.DirectionName(room.Direction));
        }

        #region 预览

        private void BuildPreview()
        {
            Seat focusedSeat = null;
            try
            {
                if (FocusManager.GetFocusedElement(XamlRoot) is Button focusedButton
                    && focusedButton.Tag is Seat seatTag)
                    focusedSeat = seatTag;
            }
            catch { }
            PreviewHost.Children.Clear();
            SeatPalette palette = Visuals.Palette(this);

            Classroom room = _state.Class.Classroom;
            // 预览所见即所得：方向、排数、列数、讲台宽度、同桌开关直接取控件当前值；
            // 座位数据来自 model，超出当前 model 的新座位按启用空座位预览。
            ClassroomDirection dir = (ClassroomDirection)Math.Max(0, Math.Min(3, CboDirection.SelectedIndex));
            // 数值框被清空时同样回退到当前已应用布局的值，与应用布局保持同一口径。
            int podiumWidth = LayoutInputResolver.Resolve(NumPodium.Value, room.PodiumWidth);
            bool previewDeskmates = TglDeskmates.IsOn;
            int previewPerDesk = Math.Max(1, Math.Min(6,
                LayoutInputResolver.Resolve(NumPerDesk.Value, room.StudentsPerDesk)));
            // 排数/列数也直接取控件值，改完立即看到预览；超出当前模型的新座位按启用空座位绘制。
            int previewRows = Math.Max(1, Math.Min(60,
                LayoutInputResolver.Resolve(NumRows.Value, room.Rows)));
            int previewCols = Math.Max(1, Math.Min(60,
                LayoutInputResolver.Resolve(NumCols.Value, room.Columns)));
            bool useSavedDeskmateGroups = previewCols == room.Columns && previewPerDesk == room.StudentsPerDesk;
            bool transposed = SeatChartGeometry.IsTransposed(dir);
            int gridCols = transposed ? previewRows : previewCols;
            int gridRows = transposed ? previewCols : previewRows;
            bool podiumTop = dir == ClassroomDirection.North;
            bool podiumBottom = dir == ClassroomDirection.South;
            bool podiumLeft = dir == ClassroomDirection.West;
            bool podiumRight = dir == ClassroomDirection.East;

            Grid grid = new Grid();
            grid.HorizontalAlignment = HorizontalAlignment.Left;
            grid.VerticalAlignment = VerticalAlignment.Top;

            int totalRows = gridRows + ((podiumTop || podiumBottom) ? 1 : 0);
            int totalCols = gridCols + ((podiumLeft || podiumRight) ? 1 : 0);
            // 座位随预览区宽度放大，充分利用右侧空白；列很多时自动缩小并保留滚动。
            double available = PreviewScroll != null && PreviewScroll.ViewportWidth > 0
                ? PreviewScroll.ViewportWidth : 520;
            double fitWidth = (available - 12 - totalCols * 4) / gridCols;
            double seatW = Math.Clamp(fitWidth, 28, 64);
            // 再按可用高度收敛：窗口变矮时整体缩小座位，避免最后一排被裁掉。
            double availableH = PreviewScroll != null && PreviewScroll.ViewportHeight > 0
                ? PreviewScroll.ViewportHeight : 0;
            if (availableH > 0 && totalRows > 0)
            {
                double podiumChrome = (podiumTop || podiumBottom) ? 30 : 0;
                double fitHeight = (availableH - podiumChrome - totalRows * 4) / totalRows;
                if (fitHeight > 0) seatW = Math.Min(seatW, fitHeight / 0.84);
            }
            seatW = Math.Clamp(seatW, 24, 64);
            double seatH = Math.Round(seatW * 0.84);

            for (int i = 0; i < totalRows; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < totalCols; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 同桌连体预览底板（画在座位按钮下层，不拦截点击）
            RenderPreviewDeskmateBackdrops(grid, room, dir, transposed, previewDeskmates,
                previewRows, previewCols, previewPerDesk, useSavedDeskmateGroups, podiumLeft ? 1 : 0, podiumTop ? 1 : 0);

            List<Button> allButtons = [];
            Dictionary<(int Row, int Col), Button> visualButtons = [];
            Button restoreTabButton = null;
            for (int r = 0; r < previewRows; r++)
            {
                for (int c = 0; c < previewCols; c++)
                {
                    int vcol;
                    int vrow;
                    GetPreviewVPos(r, c, dir, previewRows, out vcol, out vrow);

                    Seat seat = r < room.Rows && c < room.Columns ? room.Seats[r, c] : null;
                    Button button = new Button();
                    button.Content = (r + 1) + "-" + (c + 1);
                    button.FontSize = seatW < 36 ? 9 : 11;
                    button.Width = seatW;
                    button.Height = seatH;
                    button.Margin = new Thickness(2);
                    button.CornerRadius = new CornerRadius(6);
                    button.Padding = new Thickness(0);
                    button.Tag = seat;
                    button.HorizontalContentAlignment = HorizontalAlignment.Center;
                    button.IsTabStop = false;

                    if (seat != null && !seat.IsActive)
                    {
                        button.Background = Visuals.Brush(palette.InactiveSeat);
                        button.Foreground = Visuals.Brush(palette.SeatSubText);
                        button.BorderBrush = Visuals.Brush(palette.SeatBorder);
                    }
                    else if (seat != null && seat.Student != null)
                    {
                        button.Background = Visuals.Brush(palette.DeskmateBackdrop);
                        button.Foreground = Visuals.Brush(palette.SeatText);
                        button.BorderBrush = Visuals.Brush(palette.SeatSelectedBorder);
                    }
                    else
                    {
                        button.Background = Visuals.Brush(palette.EmptySeat);
                        button.Foreground = Visuals.Brush(palette.SeatText);
                        button.BorderBrush = Visuals.Brush(palette.SeatBorder);
                    }

                    string seatState = seat == null
                        ? "尚未应用布局（点击“应用布局”后生效）"
                        : (!seat.IsActive ? "已停用" : (seat.Student == null ? "启用 · 空座" : "启用 · " + seat.Student.Name));
                    ToolTipService.SetToolTip(button, string.Format(
                        "第 {0} 排第 {1} 列\n{2}\n点击可切换启用状态；右键、Shift+F10 或菜单键可按排或按列批量操作",
                        r + 1, c + 1, seatState));
                    AutomationProperties.SetName(button,
                        string.Format("第 {0} 排第 {1} 列，{2}", r + 1, c + 1, seatState));
                    AutomationProperties.SetHelpText(button,
                        seatState + "\n点击可切换启用状态；方向键可移动；右键、Shift+F10 或菜单键可按排或按列批量启用/停用");

                    int row = r, col = c;
                    button.Click += SeatButton_Click;
                    button.RightTapped += SeatButton_RightTapped;
                    button.GotFocus += (_, _) =>
                    {
                        foreach (Button candidate in allButtons)
                            candidate.IsTabStop = ReferenceEquals(candidate, button);
                    };
                    button.KeyDown += (_, keyArgs) =>
                    {
                        if (KeyboardAccess.IsContextMenuKey(keyArgs))
                        {
                            keyArgs.Handled = true;
                            ShowSeatContextMenu(button, new Windows.Foundation.Point(8, Math.Max(8, button.ActualHeight / 2)));
                            return;
                        }
                        if (MovePreviewFocus(keyArgs, row, col, dir, previewRows, gridRows, gridCols,
                            visualButtons, allButtons))
                            keyArgs.Handled = true;
                    };

                    Grid.SetRow(button, vrow + (podiumTop ? 1 : 0));
                    Grid.SetColumn(button, vcol + (podiumLeft ? 1 : 0));
                    grid.Children.Add(button);
                    allButtons.Add(button);
                    visualButtons[(vrow, vcol)] = button;
                    if (focusedSeat != null && seat != null
                        && seat.Row == focusedSeat.Row && seat.Column == focusedSeat.Column)
                        restoreTabButton = button;
                }
            }
            Button initialTabStop = restoreTabButton ?? (allButtons.Count > 0 ? allButtons[0] : null);
            if (initialTabStop != null) initialTabStop.IsTabStop = true;

            Border podium = new Border();
            podium.Background = Visuals.Brush(palette.Podium);
            podium.CornerRadius = new CornerRadius(6);
            podium.Margin = new Thickness(2);
            TextBlock podiumLabel = new TextBlock();
            podiumLabel.Text = "讲 台";
            podiumLabel.Foreground = Visuals.Brush(palette.PodiumText);
            podiumLabel.HorizontalAlignment = HorizontalAlignment.Center;
            podiumLabel.VerticalAlignment = VerticalAlignment.Center;
            podiumLabel.FontSize = 12;
            podium.Child = podiumLabel;

            // 讲台按 PodiumWidth 居中绘制，与座位图逻辑保持一致（0 = 自动 60%）。
            // 旋转后讲台方向的长度始终沿列轴（东/西向的垂直方向也对应模型的列数）。
            int podiumMax = previewCols;
            int podiumLength = podiumWidth;
            if (podiumLength <= 0) podiumLength = (int)Math.Ceiling(podiumMax * 0.6);
            podiumLength = Math.Max(1, Math.Min(podiumLength, podiumMax));

            if (podiumTop)
            {
                Grid.SetRow(podium, 0);
                Grid.SetColumn(podium, (totalCols - podiumLength) / 2);
                Grid.SetColumnSpan(podium, podiumLength);
                grid.Children.Add(podium);
            }
            else if (podiumBottom)
            {
                Grid.SetRow(podium, totalRows - 1);
                Grid.SetColumn(podium, (totalCols - podiumLength) / 2);
                Grid.SetColumnSpan(podium, podiumLength);
                grid.Children.Add(podium);
            }
            else if (podiumLeft)
            {
                Grid.SetColumn(podium, 0);
                Grid.SetRow(podium, (totalRows - podiumLength) / 2);
                Grid.SetRowSpan(podium, podiumLength);
                grid.Children.Add(podium);
            }
            else
            {
                Grid.SetColumn(podium, totalCols - 1);
                Grid.SetRow(podium, (totalRows - podiumLength) / 2);
                Grid.SetRowSpan(podium, podiumLength);
                grid.Children.Add(podium);
            }

            PreviewHost.Children.Add(grid);
            if (focusedSeat != null)
            {
                int row = focusedSeat.Row, col = focusedSeat.Column;
                DispatcherQueue.TryEnqueue(() =>
                {
                    foreach (FrameworkElement element in grid.Children)
                    {
                        if (element is Button button && button.Tag is Seat seat
                            && seat.Row == row && seat.Column == col)
                        {
                            button.Focus(FocusState.Programmatic);
                            break;
                        }
                    }
                });
            }

            if (TglEditDeskmate.IsOn && TglDeskmates.IsOn)
                LblHint.Text = "编辑同桌关系：点击座位切换它与相邻列的同桌关系（再点一次取消）；关闭此开关后再点座位才会启用/停用。";
            else
                LblHint.Text = "预览：浅色为启用座位，灰色为停用座位，蓝色连体为同桌。第 1 排始终紧邻讲台；右键、Shift+F10 或菜单键可按排或按列批量启用/停用。";
        }

        private async void SeatButton_Click(object sender, RoutedEventArgs e)
        {
            if (_state.IsArranging)
            {
                // 动作名按本次点击真会做的事点名（与下方分流的同一对开关判定）。
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(
                    TglEditDeskmate.IsOn && TglDeskmates.IsOn ? ClassAction.AdjustDeskmate : ClassAction.ToggleSeat));
                return;
            }
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "座位操作", async () =>
            {
            Button button = sender as Button;
            if (button == null) return;
            ClassGroup group = _state.Class;
            Seat seat = button.Tag as Seat;
            Classroom room = group == null ? null : group.Classroom;
            if (seat == null || room == null)
            {
                _state.RaiseStatus("该座位尚未应用，请先点击“应用布局”");
                return;
            }
            // 预览可能落后于模型（撤销/重做会替换整个 Classroom）：始终按行列取当前模型里的座位，
            // 避免对已脱离模型的旧 Seat 对象做修改而看起来“点了没反应”。
            int row = seat.Row;
            int col = seat.Column;
            if (row < 0 || row >= room.Rows || col < 0 || col >= room.Columns)
            {
                BuildPreview();
                _state.RaiseStatus("座位图已刷新，请重试");
                return;
            }
            seat = room.Seats[row, col];

            // 编辑同桌关系模式：点击座位切换它所在的那一对同桌关系
            if (TglEditDeskmate.IsOn && TglDeskmates.IsOn)
            {
                if (!room.HasDeskmates)
                {
                    _state.RaiseStatus("当前教室未开启同桌模式，请先在参数中开启同桌模式并点击“应用布局”");
                    return;
                }
                if (room.Columns < 2)
                {
                    _state.RaiseStatus("当前教室只有一列座位，无法设置同桌关系");
                    return;
                }
                // 点击任意一侧都应切换这对同桌，而不是一律取“当前列 + 右侧列”。
                int toggleCol = seat.Column;
                if (toggleCol > 0 && room.AreDeskmates(seat.Column - 1, seat.Column))
                    toggleCol = seat.Column - 1;
                else if (toggleCol >= room.Columns - 1 && toggleCol > 0)
                    toggleCol = seat.Column - 1;
                _state.ToggleDeskmateAdjacent(toggleCol);
                UpdateSummary();
                _state.RaiseStatus(room.AreDeskmates(toggleCol, Math.Min(toggleCol + 1, room.Columns - 1))
                    ? "已将第 " + (toggleCol + 1) + " 列与第 " + (toggleCol + 2) + " 列设为同桌"
                    : "已取消第 " + (toggleCol + 1) + " 列与第 " + (toggleCol + 2) + " 列的同桌关系");
                return;
            }

            if (seat.IsActive && seat.Student != null)
            {
                string studentName = seat.Student.Name;
                if (!await ConfirmSeatDisableAsync(ConfirmDialogText.SeatDisableSingle(studentName,
                    SeatEditFeedback.FixedSeatDisableNote(group, seat)), group)) return;
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.DisableSeat));
                    return;
                }
                Classroom current = group.Classroom;
                if (current == null || row < 0 || row >= current.Rows || col < 0 || col >= current.Columns)
                {
                    BuildPreview();
                    _state.RaiseStatus("座位图已刷新，请重试");
                    return;
                }
                seat = current.Seats[row, col];
                // 确认框期间可能发生撤销/重做：若目标座位已被停用，不能按“取反”又把它启用。
                if (!seat.IsActive)
                {
                    BuildPreview();
                    _state.RaiseStatus("座位状态已变化，请重试");
                    return;
                }
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.ToggleSeat));
                return;
            }
            // 左键点击与右键菜单必须给同一句反馈：以前左键改完状态栏什么都不写，
            // 用户只能靠颜色猜自己到底启停了没有。
            bool clickTarget = !seat.IsActive;
            if (_state.SetSeatActive(seat, clickTarget))
                _state.RaiseStatus(WorkflowText.SeatToggleAppliedStatus(clickTarget, row + 1, col + 1));
            });
        }

        private void TglEditDeskmate_Toggled(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            BuildPreview();
        }

        private void SeatButton_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            e.Handled = true;
            ShowSeatContextMenu(button, e.GetPosition(button));
        }

        private void ShowSeatContextMenu(Button button, Windows.Foundation.Point position)
        {
            Seat tagged = button.Tag as Seat;
            if (_state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.OpenSeatMenu));
                return;
            }
            ClassGroup group = _state.Class;
            Classroom room = group == null ? null : group.Classroom;
            if (tagged == null || room == null)
            {
                _state.RaiseStatus("该座位尚未应用，请先点击“应用布局”");
                return;
            }
            // 与左键一致：所有操作都按行列解析当前模型里的座位，撤销/重做后也不会误改旧对象。
            int row = tagged.Row;
            int col = tagged.Column;
            if (row < 0 || row >= room.Rows || col < 0 || col >= room.Columns)
            {
                BuildPreview();
                _state.RaiseStatus("座位图已刷新，请重试");
                return;
            }
            Seat CurrentSeat()
            {
                Classroom current = group == null ? null : group.Classroom;
                if (current == null || row < 0 || row >= current.Rows || col < 0 || col >= current.Columns)
                    return null;
                return current.Seats[row, col];
            }
            Seat openingSeat = CurrentSeat();
            if (openingSeat == null) return;
            bool targetActive = !openingSeat.IsActive;

            MenuFlyout flyout = new MenuFlyout();
            MenuFlyoutItem toggle = new MenuFlyoutItem
            {
                Text = openingSeat.IsActive ? "停用此座位" : "启用此座位"
            };
            toggle.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "座位启停", async () =>
                {
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.ToggleSeat));
                    return;
                }
                Seat seat = CurrentSeat();
                if (seat == null)
                {
                    BuildPreview();
                    _state.RaiseStatus("座位图已刷新，请重试");
                    return;
                }
                if (seat.IsActive == targetActive)
                {
                    _state.RaiseStatus(WorkflowText.SeatToggleAlreadyStatus(targetActive, row + 1, col + 1));
                    return;
                }
                if (!targetActive && seat.IsActive && seat.Student != null)
                {
                    string studentName = seat.Student.Name;
                    if (!await ConfirmSeatDisableAsync(ConfirmDialogText.SeatDisableSingle(studentName,
                        SeatEditFeedback.FixedSeatDisableNote(group, seat)), group)) return;
                    if (!ReferenceEquals(_state.Class, group))
                    {
                        _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.DisableSeat));
                        return;
                    }
                    seat = CurrentSeat();
                    if (seat == null)
                    {
                        BuildPreview();
                        _state.RaiseStatus("座位图已刷新，请重试");
                        return;
                    }
                    if (seat.IsActive == targetActive)
                    {
                        _state.RaiseStatus("座位状态已是最新");
                        return;
                    }
                }
                // 只有真正改动才报“已启用/已停用”：被演示模式或撤销栈受限时，
                // 状态层已经给出原因，这里再补一句成功文案会自相矛盾。
                if (_state.SetSeatActive(seat, targetActive))
                    _state.RaiseStatus(WorkflowText.SeatToggleAppliedStatus(targetActive, row + 1, col + 1));
                });
            };
            flyout.Items.Add(toggle);
            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem rowOn = new MenuFlyoutItem { Text = "启用第 " + (row + 1) + " 排" };
            rowOn.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "启用整排座位",
                    () => SetSeatsActiveAsync(group, RowSeats(group, row), true, "第 " + (row + 1) + " 排"));
            };
            flyout.Items.Add(rowOn);
            MenuFlyoutItem rowOff = new MenuFlyoutItem { Text = "停用第 " + (row + 1) + " 排" };
            rowOff.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "停用整排座位",
                    () => SetSeatsActiveAsync(group, RowSeats(group, row), false, "第 " + (row + 1) + " 排"));
            };
            flyout.Items.Add(rowOff);
            MenuFlyoutItem colOn = new MenuFlyoutItem { Text = "启用第 " + (col + 1) + " 列" };
            colOn.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "启用整列座位",
                    () => SetSeatsActiveAsync(group, ColumnSeats(group, col), true, "第 " + (col + 1) + " 列"));
            };
            flyout.Items.Add(colOn);
            MenuFlyoutItem colOff = new MenuFlyoutItem { Text = "停用第 " + (col + 1) + " 列" };
            colOff.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "停用整列座位",
                    () => SetSeatsActiveAsync(group, ColumnSeats(group, col), false, "第 " + (col + 1) + " 列"));
            };
            flyout.Items.Add(colOff);

            flyout.ShowAt(button, position);
        }

        private static List<Seat> RowSeats(ClassGroup group, int row)
        {
            List<Seat> list = [];
            Classroom room = group == null ? null : group.Classroom;
            if (room == null || row < 0 || row >= room.Rows) return list;
            for (int c = 0; c < room.Columns; c++) list.Add(room.Seats[row, c]);
            return list;
        }

        private static List<Seat> ColumnSeats(ClassGroup group, int column)
        {
            List<Seat> list = [];
            Classroom room = group == null ? null : group.Classroom;
            if (room == null || column < 0 || column >= room.Columns) return list;
            for (int r = 0; r < room.Rows; r++) list.Add(room.Seats[r, column]);
            return list;
        }

        /// <summary>
        /// 整排/整列启停的动作名由三段合成（「启用」+「第 3 排」+「座位」），三段词都取自
        /// <see cref="ClassActions"/>；拦截语与「班级已切换」取消说明共用这一处合成，不再各写各的（第 61 轮）。
        /// </summary>
        private static string RangeSeatActionName(bool active, string label)
        {
            return (active ? ClassActions.EnableWord : ClassActions.DisableWord)
                + (label ?? "") + ClassActions.SeatWord;
        }

        private async Task SetSeatsActiveAsync(ClassGroup group, List<Seat> seats, bool active, string label)
        {
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(RangeSeatActionName(active, label)));
                return;
            }
            if (_state.IsArranging)
            {
                // label 形如「第 3 排」，与 active 合成用户此刻点的菜单项名称；三段词都取自同一张表。
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(
                    (active ? ClassActions.EnableWord : ClassActions.DisableWord) + label
                    + ClassActions.SeatWord));
                return;
            }
            // 捕获目标坐标而不是座位对象：等待确认框期间若发生撤销/重做，
            // 教室对象会被整体替换，必须按行列解析当前模型中的活座位再修改。
            List<(int Row, int Column)> coords = [];
            HashSet<long> seen = [];
            if (seats != null)
            {
                foreach (Seat seat in seats)
                {
                    if (seat == null) continue;
                    long key = (long)seat.Row * 1000 + seat.Column;
                    if (seen.Add(key)) coords.Add((seat.Row, seat.Column));
                }
            }
            List<Seat> ResolveTargets(out int validCount)
            {
                validCount = 0;
                List<Seat> result = [];
                Classroom room = group == null ? null : group.Classroom;
                if (room == null) return result;
                foreach ((int row, int col) in coords)
                {
                    if (row < 0 || row >= room.Rows || col < 0 || col >= room.Columns) continue;
                    validCount++;
                    Seat seat = room.Seats[row, col];
                    if (seat != null && seat.IsActive != active) result.Add(seat);
                }
                return result;
            }
            List<Seat> targets = ResolveTargets(out _);
            if (targets.Count == 0)
            {
                _state.RaiseStatus(label + "已经全部" + (active ? "启用" : "停用"));
                return;
            }
            if (!active)
            {
                int occupied = targets.FindAll(s => s.IsActive && s.Student != null).Count;
                if (occupied > 0)
                {
                    if (!await ConfirmSeatDisableAsync(ConfirmDialogText.SeatDisableRange(label, occupied,
                        SeatEditFeedback.FixedRangeDisableNote(SeatEditFeedback.ActiveFixedRules(group), targets)),
                        group)) return;
                    if (!ReferenceEquals(_state.Class, group))
                    {
                        _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(RangeSeatActionName(active, label)));
                        return;
                    }
                }
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(RangeSeatActionName(active, label)));
                return;
            }
            List<Seat> liveTargets = ResolveTargets(out int liveValidCount);
            if (liveTargets.Count == 0)
            {
                if (liveValidCount == 0)
                {
                    BuildPreview();
                    _state.RaiseStatus("座位图已刷新，请重试");
                }
                else
                {
                    _state.RaiseStatus(label + "已经全部" + (active ? "启用" : "停用"));
                }
                return;
            }
            // 整排/整列的写入收回状态层：与单座启停共用同一套守卫（演示模式、撤销步骤、
            // 快照定位失效、最近排座结果失效），页面不再直接改 Seat。
            int applied = _state.SetSeatsActive(coords, active);
            if (applied < 0) return;
            if (applied == 0)
            {
                BuildPreview();
                _state.RaiseStatus("座位状态已变化，请重试");
                return;
            }
            string rangeStatus = label + "已" + (active ? "启用 " : "停用 ") + applied + " 个座位";
            string fixedNote = SeatEditFeedback.FixedRangeDisableNote(
                SeatEditFeedback.ActiveFixedRules(group), liveTargets);
            _state.RaiseStatus(ConfirmDialogText.Combine(rangeStatus, fixedNote));
        }

        /// <summary>
        /// 停用座位的确认：文案说明“谁会受影响、能不能撤销”，破坏性操作默认聚焦“取消”。
        /// 确认框本身没能显示时不能伪装成“用户取消”，要在状态栏写明原因，否则点了按钮像毫无反应。
        /// </summary>
        private async Task<bool> ConfirmSeatDisableAsync(string message, ClassGroup group,
            ClassAction title = ClassAction.DisableSeat)
        {
            ConfirmResult confirm = await DialogHelper.ConfirmWithErrorAsync(this.XamlRoot, title,
                message, "停用", true);
            if (!string.IsNullOrEmpty(confirm.Error))
            {
                _state.RaiseStatus("确认框未能显示，未做修改：" + confirm.Error);
                return false;
            }
            return confirm.Ok;
        }

        private void BtnResetDeskmate_Click(object sender, RoutedEventArgs e)
        {
            if (_suppress || _state.Class == null || _state.Class.Classroom == null) return;
            Classroom room = _state.Class.Classroom;
            bool deskmatesOn = TglDeskmates.IsOn;
            string fieldError = FormValidationPolicy.FirstLayoutError(
                NumRows.Value, InputText(NumRows), NumCols.Value, InputText(NumCols),
                NumPodium.Value, InputText(NumPodium), NumPerDesk.Value, InputText(NumPerDesk),
                deskmatesOn, out string badField);
            if (!string.IsNullOrEmpty(fieldError))
            {
                ShowLayoutError(fieldError);
                FocusLayoutField(badField);
                _state.RaiseStatus("同桌分组未恢复：" + fieldError);
                return;
            }
            ClearLayoutError();
            int rows = Math.Max(1, Math.Min(60,
                LayoutInputResolver.Resolve(NumRows.Value, room.Rows)));
            int cols = Math.Max(1, Math.Min(60,
                LayoutInputResolver.Resolve(NumCols.Value, room.Columns)));
            ClassroomDirection dir = (ClassroomDirection)Math.Max(0, Math.Min(3, CboDirection.SelectedIndex));
            int podium = Math.Max(0, Math.Min(cols,
                LayoutInputResolver.Resolve(NumPodium.Value, room.PodiumWidth)));
            int perDesk = Math.Max(1, Math.Min(6,
                LayoutInputResolver.Resolve(NumPerDesk.Value, room.StudentsPerDesk)));
            // 这里直接修改已应用的班级模型：预览参数若尚未应用，应先让用户点击“应用布局”，
            // 避免把未确认的“每桌人数/布局”顺带写入模型。
            if (rows != room.Rows || cols != room.Columns || dir != room.Direction
                || podium != room.PodiumWidth || TglDeskmates.IsOn != room.HasDeskmates
                || perDesk != room.StudentsPerDesk)
            {
                _state.RaiseStatus("布局参数尚未应用：请先点击“应用布局”，再恢复默认同桌分组");
                return;
            }
            if (!TglDeskmates.IsOn)
            {
                _state.RaiseStatus("当前未开启同桌模式，请先开启并点击“应用布局”");
                return;
            }
            if (!_state.ResetDeskmateGroupsToDefault(perDesk)) return;
            _state.RaiseStatus("已按每桌 " + perDesk + " 人恢复连续分组");
        }

        private static void GetPreviewVPos(int r, int c, ClassroomDirection dir, int rows, out int vcol, out int vrow)
        {
            // 布局预览与座位图、规则页选择器共用同一行列映射，切换讲台方向时三处不会互相矛盾。
            SeatChartGeometry.GetVisualPos(r, c, dir, rows, out vcol, out vrow);
        }

        private static bool MovePreviewFocus(KeyRoutedEventArgs e, int row, int col,
            ClassroomDirection dir, int previewRows, int gridRows, int gridCols,
            Dictionary<(int Row, int Col), Button> visualButtons, List<Button> allButtons)
        {
            int dr = 0, dc = 0;
            if (e.Key == VirtualKey.Left) dc = -1;
            else if (e.Key == VirtualKey.Right) dc = 1;
            else if (e.Key == VirtualKey.Up) dr = -1;
            else if (e.Key == VirtualKey.Down) dr = 1;
            else return false;
            GetPreviewVPos(row, col, dir, previewRows, out int vcol, out int vrow);
            int nr = Math.Max(0, Math.Min(gridRows - 1, vrow + dr));
            int nc = Math.Max(0, Math.Min(gridCols - 1, vcol + dc));
            if (visualButtons.TryGetValue((nr, nc), out Button target) && target != null)
            {
                foreach (Button candidate in allButtons)
                    candidate.IsTabStop = ReferenceEquals(candidate, target);
                try { target.StartBringIntoView(); } catch { }
                try { target.Focus(FocusState.Programmatic); } catch { }
            }
            return true;
        }

        /// <summary>预览分组与“应用布局”使用同一规则：参数变化时生成新默认组，否则保留自定义分组。</summary>
        private static List<int> PreviewDeskmateGroup(Classroom room, int col, int previewCols,
            int previewPerDesk, bool useSavedGroups)
        {
            List<int> result = [];
            if (useSavedGroups && room.DeskmateGroups != null)
            {
                foreach (List<int> group in room.DeskmateGroups)
                {
                    if (!group.Contains(col)) continue;
                    foreach (int c in group)
                        if (c >= 0 && c < previewCols) result.Add(c);
                    break;
                }
            }
            if (result.Count == 0)
            {
                foreach (List<int> group in Classroom.GenerateDefaultDeskmateGroups(previewCols, previewPerDesk))
                {
                    if (!group.Contains(col)) continue;
                    result.AddRange(group);
                    break;
                }
            }
            result.Sort();
            return result;
        }

        private void RenderPreviewDeskmateBackdrops(Grid grid, Classroom room, ClassroomDirection dir,
            bool transposed, bool hasDeskmates, int previewRows, int previewCols, int previewPerDesk,
            bool useSavedGroups, int colOffset, int rowOffset)
        {
            if (!hasDeskmates) return;
            for (int r = 0; r < previewRows; r++)
            {
                HashSet<int> drawn = new HashSet<int>();
                for (int c = 0; c < previewCols; c++)
                {
                    List<int> group = PreviewDeskmateGroup(room, c, previewCols, previewPerDesk, useSavedGroups);
                    if (group.Count < 2) continue;
                    int key = group[0];
                    if (!drawn.Add(key)) continue;

                    int minV = int.MaxValue, maxV = int.MinValue, ortho = 0;
                    foreach (int c2 in group)
                    {
                        int vc2, vr2;
                        GetPreviewVPos(r, c2, dir, previewRows, out vc2, out vr2);
                        if (!transposed) { minV = Math.Min(minV, vc2); maxV = Math.Max(maxV, vc2); ortho = vr2; }
                        else { minV = Math.Min(minV, vr2); maxV = Math.Max(maxV, vr2); ortho = vc2; }
                    }

                    Border bd = new Border();
                    bd.Background = Visuals.Brush(this, p => p.DeskmateBackdrop);
                    bd.CornerRadius = new CornerRadius(8);
                    bd.Margin = new Thickness(2);
                    bd.IsHitTestVisible = false;
                    if (!transposed)
                    {
                        Grid.SetRow(bd, ortho + rowOffset);
                        Grid.SetColumn(bd, minV + colOffset);
                        Grid.SetColumnSpan(bd, maxV - minV + 1);
                    }
                    else
                    {
                        Grid.SetColumn(bd, ortho + colOffset);
                        Grid.SetRow(bd, minV + rowOffset);
                        Grid.SetRowSpan(bd, maxV - minV + 1);
                    }
                    grid.Children.Add(bd);
                }
            }
        }

        #endregion

        #region 应用布局

        private async void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "应用布局", async () =>
            {
            if (_suppress) return;
            ClassGroup group = _state.Class;
            if (group == null || group.Classroom == null) return;
            Classroom room = group.Classroom;
            bool hasDeskmates = TglDeskmates.IsOn;
            // 越界与非法输入先就地提示并聚焦出问题的框，不再由控件静默改数或被 Math.Clamp 悄悄收进范围。
            string fieldError = FormValidationPolicy.FirstLayoutError(
                NumRows.Value, InputText(NumRows), NumCols.Value, InputText(NumCols),
                NumPodium.Value, InputText(NumPodium), NumPerDesk.Value, InputText(NumPerDesk),
                hasDeskmates, out string badField);
            if (!string.IsNullOrEmpty(fieldError))
            {
                ShowLayoutError(fieldError);
                FocusLayoutField(badField);
                _state.RaiseStatus("布局参数有错误，未应用：" + fieldError);
                return;
            }
            ClearLayoutError();
            // 数值框被清空时保持当前已应用布局的值，与预览的“所见即所得”口径一致。
            int rows = Math.Max(1, Math.Min(60,
                LayoutInputResolver.Resolve(NumRows.Value, room.Rows)));
            int cols = Math.Max(1, Math.Min(60,
                LayoutInputResolver.Resolve(NumCols.Value, room.Columns)));
            int podium = Math.Max(0, Math.Min(cols,
                LayoutInputResolver.Resolve(NumPodium.Value, room.PodiumWidth)));
            int perDesk = Math.Max(1, Math.Min(6,
                LayoutInputResolver.Resolve(NumPerDesk.Value, room.StudentsPerDesk)));
            ClassroomDirection pickedDir = (ClassroomDirection)Math.Max(0, Math.Min(3, CboDirection.SelectedIndex));
            // 留空=沿用当前值要说出来，否则用户以为留空把该项改成了 0。
            string keepNote = FormValidationPolicy.JoinNotes(new[]
            {
                FormValidationPolicy.BlankKeepNote("排数", FormValidationPolicy.IsBlank(NumRows.Value),
                    FormValidationPolicy.FormatNumber(room.Rows)),
                FormValidationPolicy.BlankKeepNote("每排列数", FormValidationPolicy.IsBlank(NumCols.Value),
                    FormValidationPolicy.FormatNumber(room.Columns)),
                FormValidationPolicy.BlankKeepNote("讲台宽度", FormValidationPolicy.IsBlank(NumPodium.Value),
                    FormValidationPolicy.FormatNumber(room.PodiumWidth)),
                hasDeskmates ? FormValidationPolicy.BlankKeepNote("每桌人数",
                    FormValidationPolicy.IsBlank(NumPerDesk.Value),
                    FormValidationPolicy.FormatNumber(room.StudentsPerDesk)) : ""
            });
            int lost = 0;
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                    if (room.Seats[r, c].Student != null && (r >= rows || c >= cols))
                        lost++;

            if (lost > 0)
            {
                bool ok = await DialogHelper.ConfirmAsync(this.XamlRoot, "应用布局",
                    ConfirmDialogText.LayoutApplyConfirm(lost), "应用布局", true);
                if (!ok) return;
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.ApplyLayout));
                return;
            }

            // 影响范围要在应用前先记下来：改行列/方向会让最近排座结果失效，快照仍按当时布局保存。
            bool hadArrangeResult = _state.LastArrangeResult != null;
            int snapshotCount = group.Snapshots?.Count ?? 0;
            if (_state.ApplyClassroomLayout(rows, cols, pickedDir, podium, hasDeskmates, perDesk))
                _state.RaiseStatus(string.Format("布局已应用：{0} 排 × {1} 列，讲台在{2}{3}", rows, cols,
                    Visuals.DirectionName(pickedDir), keepNote)
                    + RosterEditFeedback.LayoutImpactNote(lost > 0, hadArrangeResult, snapshotCount));
            else if (rows == room.Rows && cols == room.Columns && pickedDir == room.Direction
                && podium == room.PodiumWidth && hasDeskmates == room.HasDeskmates
                && perDesk == room.StudentsPerDesk)
            {
                // 各项都与当前布局相同：要给“没改动”的反馈，但呈现模式/排座中之类原因已由状态自行说明。
                _state.RaiseStatus(ConfirmDialogText.UnchangedStatus("布局参数") + keepNote);
            }
            });
        }

        /// <summary>
        /// 取数值框里当前输入的原始文本。校验模式关闭后，无法解析的输入会留在框里但不改变 Value，
        /// 只能从模板内的文本框读出，才能把“输入 abc 却没生效”说清楚；模板尚未应用时返回空串，
        /// 空串按“留空”口径处理，不会误报。
        /// </summary>
        private static string InputText(NumberBox box)
        {
            if (box == null) return "";
            try
            {
                TextBox inner = FindTextBox(box, 0);
                return inner == null ? "" : (inner.Text ?? "");
            }
            catch
            {
                return "";
            }
        }

        private static TextBox FindTextBox(DependencyObject root, int depth)
        {
            if (root == null || depth > 8) return null;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is TextBox box) return box;
                TextBox nested = FindTextBox(child, depth + 1);
                if (nested != null) return nested;
            }
            return null;
        }

        /// <summary>
        /// 已经报过布局错误时，随输入即时复算：改成合法值就撤掉提示，仍然越界就换成最新数值，
        /// 避免红字停留在已经修好的字段上继续误导。
        /// </summary>
        private void RevalidateLayoutInputs()
        {
            if (LblLayoutError == null || LblLayoutError.Visibility != Visibility.Visible) return;
            ClassGroup group = _state.Class;
            if (group == null || group.Classroom == null) return;
            string error = FormValidationPolicy.FirstLayoutError(
                NumRows.Value, InputText(NumRows), NumCols.Value, InputText(NumCols),
                NumPodium.Value, InputText(NumPodium), NumPerDesk.Value, InputText(NumPerDesk),
                TglDeskmates.IsOn, out _);
            if (string.IsNullOrEmpty(error)) ClearLayoutError();
            else ShowLayoutError(error);
        }

        private void ShowLayoutError(string message)
        {
            if (LblLayoutError == null) return;
            LblLayoutError.Text = message ?? "";
            LblLayoutError.Foreground = Visuals.CriticalTextBrush(this);
            LblLayoutError.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void ClearLayoutError()
        {
            if (LblLayoutError == null) return;
            LblLayoutError.Text = "";
            LblLayoutError.Visibility = Visibility.Collapsed;
        }

        /// <summary>把焦点交给报错的那个框，避免用户在一堆参数里找哪一项有问题。</summary>
        private void FocusLayoutField(string badField)
        {
            NumberBox box = badField switch
            {
                "rows" => NumRows,
                "cols" => NumCols,
                "podium" => NumPodium,
                "perDesk" => NumPerDesk,
                _ => null
            };
            if (box == null) return;
            try
            {
                box.StartBringIntoView();
                box.Focus(Microsoft.UI.Xaml.FocusState.Programmatic);
            }
            catch { }
        }

        private void BtnAllActive_Click(object sender, RoutedEventArgs e)
        {
            if (_state.SetAllSeatsActive(true))
                _state.RaiseStatus("已启用全部座位");
        }

        private async void BtnNoneActive_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DisableAllSeats, async () =>
            {
                ClassGroup group = _state.Class;
                if (group == null || group.Classroom == null) return;
                if (!await ConfirmSeatDisableAsync(ConfirmDialogText.SeatDisableAll(), group, ClassAction.DisableAllSeats)) return;
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.DisableAllSeats));
                    return;
                }
                if (_state.SetAllSeatsActive(false))
                    _state.RaiseStatus("已停用全部座位");
            });
        }

        #endregion
    }
}
