using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using Windows.Foundation;
using Windows.System;
using Windows.UI;

namespace ClassSeating.WinUI.Controls
{
    /// <summary>
    /// 座位图控件：按讲台方向绘制座位、排号/列号与讲台。
    /// 第 1 排永远紧邻讲台（North 上 / South 下 / East 右 / West 左）。
    /// 左键点选两个座位可交换，右键弹出操作菜单。
    /// </summary>
    public sealed class SeatingChartView : UserControl
    {
        private double _seatW = 84;
        private double _seatH = 48;
        private const double Gap = 8;
        private const double PodiumThickness = 34;
        private double _lastAutoZoomWidth = -1;
        private double _lastAutoZoomHeight = -1;
        // 座位网格顶边：悬停卡不允许越过它，避免遮挡列号与讲台。
        private double _gridTop = 68;

        private readonly ScrollViewer _scroll;
        private readonly Canvas _canvas;
        private int _selectedRow = -1;
        private int _selectedCol = -1;
        // 座位图采用单一 Tab 停靠点 + 方向键移动焦点，避免大教室出现成百上千次 Tab。
        private int _tabTargetRow = -1;
        private int _tabTargetCol = -1;
        private bool _tabTargetAssigned;

        // 按住快照预览时的临时教室（克隆体），不污染真实数据；为 null 时显示真实当前状态。
        private Classroom _previewRoom;
        // 预览快照时按快照布局重新评价出的违规列表（用于悬停说明）；null 表示非预览状态。
        private List<RuleViolation> _previewViolations;

        // 违规角标叠加：key = row*1000+col，value = 该座位涉及的未满足规则数。
        private Dictionary<long, int> _violationOverlay;
        private readonly Dictionary<long, FrameworkElement> _seatCards =
            [];
        // 大教室按视口裁剪时实际添加到画布的座位/同桌底板，用于滚动时只移除这部分内容。
        private readonly List<FrameworkElement> _windowElements = [];
        private bool _cullActive;
        private double _gridLeft;
        private bool _transposedLayout;
        private int _orthoCountLayout;
        private int _gridColsLayout;
        private int _renderedRowStart = -1;
        private int _renderedRowEnd = -1;
        private int _renderedColStart = -1;
        private int _renderedColEnd = -1;

        // 固定位置学生 Id 缓存：每次重建只评估一次固定规则，避免为 3600 个座位重复创建 RuleEngine。
        private readonly HashSet<string> _fixedStudentIds = new(StringComparer.Ordinal);
        private bool _fixedCacheValid;

        /// <summary>导出 PNG/打印等离屏场景强制完整渲染，避免因视口为 0 或尺寸受限漏画座位。</summary>
        public bool ForceFullRender { get; set; }

        // 打印分页：只渲染指定的一段“垂直方向”座位（非转置为排，转置为列）。
        private int _printSliceStart = -1;
        private int _printSliceCount = 0;

        // 拖拽交换状态：按下后移动超过阈值才进入拖拽，未超过时保持原有“点选→点选交换”。
        private Seat _dragSeat;
        private Point _dragStart;
        private uint _dragPointerId;
        private bool _dragPending;
        private bool _dragging;
        private bool _suppressClick;
        private FrameworkElement _dragGhost;
        private FrameworkElement _dragSourceCard;
        private double _dragSourceOpacity = 1;

        // 悬停详情卡（600ms 延迟，可设置关闭）。
        private readonly Microsoft.UI.Xaml.DispatcherTimer _hoverTimer;
        private readonly Microsoft.UI.Xaml.DispatcherTimer _hoverHideTimer;
        private Button _hoverOwner;
        private Seat _hoverSeat;
        private Border _hoverCard;
        private bool _hoverCardHovered;
        private Point _lastPointer;
        private bool _hasPointerPosition;

        public AppState State { get; set; }

        public event Action SelectionChanged;
        public event Action<Seat, FrameworkElement, Point> SeatContextRequested;

        public SeatingChartView()
        {
            _canvas = new Canvas
            {
                Background = Visuals.Brush(Visuals.Palette(this).ChartCanvas)
            };
            _scroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Auto,
                VerticalScrollMode = ScrollMode.Auto,
                ZoomMode = ZoomMode.Disabled,
                Content = _canvas
            };
            this.Content = _scroll;
            this.SizeChanged += OnViewSizeChanged;
            this.ActualThemeChanged += (_, _) => { Rebuild(); };
            _scroll.ViewChanged += (_, _) => UpdateWindowIfNeeded();
            _scroll.SizeChanged += (_, _) => UpdateWindowIfNeeded();

            // WinUI 的 DispatcherTimer 没有 IsRepeating，两个计时器都在 Tick 里自行 Stop。
            _hoverTimer = new Microsoft.UI.Xaml.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(600)
            };
            _hoverTimer.Tick += HoverTimer_Tick;
            _hoverHideTimer = new Microsoft.UI.Xaml.DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(220)
            };
            _hoverHideTimer.Tick += HoverHide_Tick;

            _canvas.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(Canvas_PointerPressed), true);
            _canvas.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Canvas_PointerMoved), true);
            AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(Chart_PointerMoved), true);
            _canvas.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(Canvas_PointerReleased), true);
            _canvas.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(Canvas_PointerCaptureLost), true);
            // 指针离开座位图后 Flyout 不再属于同一视觉树，必须由图表自己兜底关闭。
            this.PointerExited += (_, _) =>
            {
                _hoverTimer.Stop();
                _hoverHideTimer.Stop();
                _hoverHideTimer.Start();
            };
        }

        /// <summary>主题切换后重绘（页面也可主动调用）。</summary>
        public void RefreshTheme()
        {
            Rebuild();
        }

        private void OnViewSizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (State == null || State.Class == null) return;
            if (State.Settings != null && !State.Settings.AutoZoomSeatingChart)
            {
                UpdateWindowIfNeeded();
                return;
            }
            bool widthChanged = Math.Abs(e.NewSize.Width - _lastAutoZoomWidth) >= 4;
            bool heightChanged = Math.Abs(e.NewSize.Height - _lastAutoZoomHeight) >= 4;
            if (!widthChanged && !heightChanged) return;
            _lastAutoZoomWidth = e.NewSize.Width;
            _lastAutoZoomHeight = e.NewSize.Height;
            Rebuild();
        }

        public Seat SelectedSeat
        {
            get
            {
                if (State == null || State.Class == null || _selectedRow < 0) return null;
                Classroom room = State.Class.Classroom;
                if (_selectedRow >= room.Rows || _selectedCol >= room.Columns) return null;
                return room.Seats[_selectedRow, _selectedCol];
            }
        }

        public void ClearSelection()
        {
            _selectedRow = -1;
            _selectedCol = -1;
        }

        /// <summary>是否正在按住预览某个快照。</summary>
        public bool IsPreviewing => _previewRoom != null;

        /// <summary>当前实际显示（或导出）的教室：预览时为快照克隆体，否则为当前真实教室。</summary>
        public Classroom DisplayedClassroom => _previewRoom ?? State?.Class?.Classroom;

        /// <summary>
        /// 按住快照预览：克隆当前教室并应用该快照的座位分配，仅用于显示，不修改真实数据。
        /// </summary>
        public void PreviewSnapshot(SeatingSnapshot snap)
        {
            if (State == null || State.Class == null || snap == null) return;
            // 预览布局可能来自不同排数/列数的快照，旧的真实座位选中状态不能沿用。
            ClearSelection();
            _previewRoom = CloneRoomForPreview(snap);
            _previewViolations = null;
            AppState.ApplySnapshot(_previewRoom, State.Class.Students, snap);
            AppState.ApplySnapshotSeatStates(_previewRoom, snap);
            Rebuild();
        }

        /// <summary>结束按住预览，恢复显示当前真实状态。</summary>
        public void EndPreview()
        {
            _previewRoom = null;
            _previewViolations = null;
            Rebuild();
        }

        /// <summary>设置预览快照对应的违规规则（只更新悬停说明数据，不触发重建）。</summary>
        public void SetPreviewViolations(List<RuleViolation> violations)
        {
            _previewViolations = violations;
        }

        /// <summary>滚动到左上角，避免切换班级后停留在上一个班级的滚动位置。</summary>
        public void ScrollToTop()
        {
            DispatcherQueue.TryEnqueue(() => { _scroll.ChangeView(0, 0, null, true); });
        }

        /// <summary>打印分页：仅渲染垂直方向 [start, start+count) 范围内的座位。</summary>
        public void SetPrintSlice(int start, int count)
        {
            _printSliceStart = start;
            _printSliceCount = count;
        }

        public void ClearPrintSlice()
        {
            _printSliceStart = -1;
            _printSliceCount = 0;
        }

        /// <summary>设置违规角标（null 或空表示清除）。</summary>
        public void SetViolationOverlay(Dictionary<long, int> seatPenalty)
        {
            _violationOverlay = seatPenalty;
            Rebuild();
        }

        public void ClearViolationOverlay()
        {
            _violationOverlay = null;
            Rebuild();
        }

        /// <summary>仅清除角标数据，不重建（调用方随后会自行 Rebuild）。</summary>
        public void ResetViolationOverlay()
        {
            _violationOverlay = null;
        }

        /// <summary>定位并选中某个座位，滚动到可视区域。</summary>
        public void FocusSeat(int row, int col)
        {
            if (State == null || State.Class == null || State.Class.Classroom == null) return;
            // 快照预览与演示模式均为只读，不能把真实座位的选中状态叠加到只读展示上。
            if (_previewRoom != null || IsPresentationMode) return;
            Classroom room = State.Class.Classroom;
            if (row < 0 || row >= room.Rows || col < 0 || col >= room.Columns) return;
            _selectedRow = row;
            _selectedCol = col;
            Rebuild();
            if (_seatCards.TryGetValue((long)row * 1000 + col, out FrameworkElement card) && card != null)
            {
                try { card.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true }); }
                catch { }
                try { card.Focus(FocusState.Programmatic); }
                catch { }
            }
            SelectionChanged?.Invoke();
        }

        /// <summary>绘制内容的自然尺寸（导出图片时使用）。</summary>
        public Size ContentSize
        {
            get { return new Size(_canvas.Width, _canvas.Height); }
        }

        private Classroom CloneRoomForPreview()
        {
            Classroom src = State.Class.Classroom;
            Classroom clone = new(src.Rows, src.Columns)
            {
                Direction = src.Direction,
                PodiumWidth = src.PodiumWidth,
                HasDeskmates = src.HasDeskmates,
                StudentsPerDesk = src.StudentsPerDesk
            };
            if (src.DeskmateGroups != null)
            {
                clone.DeskmateGroups = [];
                foreach (var g in src.DeskmateGroups) clone.DeskmateGroups.Add([.. g]);
                clone.NotifyDeskmateGroupsChanged();
            }
            for (int r = 0; r < src.Rows; r++)
                for (int c = 0; c < src.Columns; c++)
                    clone.Seats[r, c].IsActive = src.Seats[r, c].IsActive;
            return clone;
        }

        /// <summary>
        /// 预览快照按快照记录重建布局（排数不同也能正确预览），
        /// 旧快照没有布局信息时退回当前布局。
        /// </summary>
        private Classroom CloneRoomForPreview(SeatingSnapshot snap)
        {
            Classroom src = State.Class.Classroom;
            if (snap.Rows <= 0 || snap.Columns <= 0) return CloneRoomForPreview();

            Classroom clone = new(snap.Rows, snap.Columns)
            {
                Direction = snap.Direction,
                PodiumWidth = snap.PodiumWidth,
                HasDeskmates = snap.HasDeskmates
            };
            if (snap.StudentsPerDesk > 0) clone.StudentsPerDesk = snap.StudentsPerDesk;
            if (snap.Columns == src.Columns && src.DeskmateGroups != null
                && (snap.StudentsPerDesk <= 0 || snap.StudentsPerDesk == src.StudentsPerDesk))
            {
                clone.DeskmateGroups = [];
                foreach (List<int> g in src.DeskmateGroups) clone.DeskmateGroups.Add([.. g]);
                clone.NotifyDeskmateGroupsChanged();
            }
            clone.EnsureDeskmateGroups();
            // 与恢复快照的逻辑保持一致：快照记录了分组时按快照还原，预览才不会“同桌显示错位”。
            if (snap.DeskmateGroups != null && snap.Columns == clone.Columns)
            {
                clone.DeskmateGroups = [];
                foreach (List<int> g in snap.DeskmateGroups) clone.DeskmateGroups.Add(g == null ? [] : [.. g]);
                clone.NotifyDeskmateGroupsChanged();
                clone.EnsureDeskmateGroups();
            }
            if (snap.Rows == src.Rows && snap.Columns == src.Columns)
            {
                for (int r = 0; r < src.Rows; r++)
                    for (int c = 0; c < src.Columns; c++)
                        clone.Seats[r, c].IsActive = src.Seats[r, c].IsActive;
            }
            return clone;
        }

        public void Rebuild()
        {
            int focusedRow = -1;
            int focusedCol = -1;
            try
            {
                if (FocusManager.GetFocusedElement(this.XamlRoot) is Button focusedButton
                    && focusedButton.Tag is Seat focusedSeat)
                {
                    focusedRow = focusedSeat.Row;
                    focusedCol = focusedSeat.Column;
                }
            }
            catch
            {
            }
            _hoverTimer.Stop();
            _hoverHideTimer.Stop();
            HideHoverCard();
            AbortDragForRebuild();
            _canvas.Children.Clear();
            _seatCards.Clear();
            _windowElements.Clear();
            _cullActive = false;
            _renderedRowStart = _renderedRowEnd = _renderedColStart = _renderedColEnd = -1;
            _fixedCacheValid = false;
            _fixedStudentIds.Clear();
            _canvas.Width = 0;
            _canvas.Height = 0;

            if (State == null || State.Class == null || State.Class.Classroom == null) return;
            Classroom room = _previewRoom ?? State.Class.Classroom;
            AppSettings settings = State.Settings;
            SeatPalette palette = Visuals.Palette(this);
            _canvas.Background = Visuals.Brush(palette.ChartCanvas);
            RefreshFixedStudentCache();

            bool transposed = room.Direction == ClassroomDirection.East || room.Direction == ClassroomDirection.West;
            int gridCols = transposed ? room.Rows : room.Columns;
            int orthoTotal = transposed ? room.Columns : room.Rows;
            int orthoStart = 0;
            int orthoCount = orthoTotal;
            if (_printSliceStart >= 0 && _printSliceCount > 0)
            {
                orthoStart = Math.Max(0, Math.Min(_printSliceStart, orthoTotal));
                orthoCount = Math.Min(_printSliceCount, orthoTotal - orthoStart);
            }
            int gridRows = orthoCount;

            // 自动缩放：按可用宽度计算座位卡片尺寸，并限制在设置的最小/最大值之间。
            // 优先用 ScrollViewer 视口宽度（布局刚完成时 ActualWidth 可能尚未准确），
            // 都不可用时保持默认尺寸，避免被 0 值压缩成极小座位。
            _seatW = 84;
            _seatH = 48;
            if (settings.AutoZoomSeatingChart && gridCols > 0)
            {
                double width = _scroll.ViewportWidth;
                if (width <= 0) width = this.ActualWidth;
                if (width <= 0) width = this.DesiredSize.Width;
                if (width > 0)
                {
                    double horizontalChrome = room.Direction switch
                    {
                        ClassroomDirection.East => 64,
                        ClassroomDirection.West => 96,
                        _ => 88
                    };
                    double available = Math.Max(240, width - horizontalChrome);
                    double fit = (available - (gridCols - 1) * Gap) / gridCols;
                    double min = Math.Max(36, settings.MinSeatWidth);
                    double max = Math.Max(min, settings.MaxSeatWidth);
                    _seatW = Math.Max(min, Math.Min(max, fit));
                    _seatH = Math.Max(38, Math.Min(80, _seatW * 48.0 / 84.0));
                }
                // 同时按可用高度收敛：默认窗口下尽量完整显示所有排，避免只露出 3~4 排还要滚动。
                double height = _scroll.ViewportHeight;
                if (height <= 0) height = this.ActualHeight;
                if (height > 0 && gridRows > 0)
                {
                    double chrome = room.Direction switch
                    {
                        ClassroomDirection.South => 8 + 60 + PodiumThickness + 16,
                        ClassroomDirection.East => 54,
                        ClassroomDirection.West => 54,
                        _ => 88
                    };
                    double fitH = (height - chrome - (gridRows - 1) * Gap) / gridRows;
                    if (fitH > 0)
                    {
                        double fitWByHeight = fitH * 84.0 / 48.0;
                        _seatW = Math.Min(_seatW, fitWByHeight);
                        _seatW = Math.Max(Math.Max(36, settings.MinSeatWidth), _seatW);
                        _seatH = Math.Max(30, Math.Min(80, _seatW * 48.0 / 84.0));
                    }
                }
            }

            double gridW = gridCols * _seatW + (gridCols - 1) * Gap;
            double gridH = gridRows * _seatH + (gridRows - 1) * Gap;

            double gridLeft;
            double gridTop;
            double canvasW;
            double canvasH;

            switch (room.Direction)
            {
                case ClassroomDirection.North:
                    gridLeft = 44;
                    gridTop = 68;
                    canvasW = gridLeft + gridW + 16;
                    canvasH = gridTop + gridH + 20;
                    break;
                case ClassroomDirection.South:
                    gridLeft = 44;
                    gridTop = 8;
                    canvasW = gridLeft + gridW + 16;
                    canvasH = gridTop + gridH + 60 + PodiumThickness + 16;
                    break;
                case ClassroomDirection.East:
                    gridLeft = 34;
                    gridTop = 28;
                    canvasW = gridLeft + gridW + 14 + PodiumThickness + 16;
                    canvasH = gridTop + gridH + 26;
                    break;
                default: // West
                    gridLeft = PodiumThickness + 26;
                    gridTop = 28;
                    canvasW = gridLeft + gridW + 36;
                    canvasH = gridTop + gridH + 26;
                    break;
            }
            _gridTop = gridTop;
            _gridLeft = gridLeft;
            _transposedLayout = transposed;
            _orthoCountLayout = orthoCount;
            _gridColsLayout = gridCols;
            _tabTargetRow = -1;
            _tabTargetCol = -1;
            _tabTargetAssigned = false;
            if (_selectedRow >= 0 && _selectedRow < room.Rows && _selectedCol >= 0 && _selectedCol < room.Columns)
            {
                _tabTargetRow = _selectedRow;
                _tabTargetCol = _selectedCol;
            }
            else if (focusedRow >= 0 && focusedRow < room.Rows && focusedCol >= 0 && focusedCol < room.Columns)
            {
                _tabTargetRow = focusedRow;
                _tabTargetCol = focusedCol;
            }

            _canvas.Width = Math.Max(canvasW, 200);
            _canvas.Height = Math.Max(canvasH, 200);

            // 排号与列号
            if (settings.ShowRowNumber)
            {
                for (int i = 0; i < room.Rows; i++)
                {
                    if (!transposed)
                    {
                        if (i < orthoStart || i >= orthoStart + orthoCount) continue;
                        int local = i - orthoStart;
                        // 排号在左侧，第 1 排贴讲台；打印分页时行号要加回切片起点。
                        // i 已经是绝对视觉行索引（循环含 continue 跳过非本页行），不能再叠加 orthoStart。
                        int absolute = i;
                        int row = room.Direction == ClassroomDirection.South ? room.Rows - 1 - absolute : absolute;
                        AddAxisLabel((row + 1).ToString(), 10, gridTop + local * (_seatH + Gap) + _seatH / 2 - 10, 22, palette);
                    }
                    else
                    {
                        // 排号在上方（横向排列）
                        int row = room.Direction == ClassroomDirection.East ? room.Rows - 1 - i : i;
                        AddAxisLabel((row + 1).ToString(), gridLeft + i * (_seatW + Gap) + _seatW / 2 - 10, 4, 22, palette);
                    }
                }
            }

            if (settings.ShowColumnNumber)
            {
                for (int i = 0; i < room.Columns; i++)
                {
                    if (!transposed)
                    {
                        // 列号在上方（South 时放在座位区下方）
                        double y = room.Direction == ClassroomDirection.South ? gridTop + gridH + 6 : gridTop - 22;
                        AddAxisLabel((i + 1).ToString(), gridLeft + i * (_seatW + Gap) + _seatW / 2 - 10, y, 22, palette);
                    }
                    else
                    {
                        if (i < orthoStart || i >= orthoStart + orthoCount) continue;
                        int local = i - orthoStart;
                        int col = i;
                        if (room.Direction == ClassroomDirection.East)
                            AddAxisLabel((col + 1).ToString(), 4, gridTop + local * (_seatH + Gap) + _seatH / 2 - 10, 24, palette);
                        else
                            AddAxisLabel((col + 1).ToString(), gridLeft + gridW + 10, gridTop + local * (_seatH + Gap) + _seatH / 2 - 10, 24, palette);
                    }
                }
            }

            // 讲台沿座位网格的列轴铺开：北/南向为水平方向，东/西向旋转后为垂直方向，长度都以列数为上限。
            int podiumCols = SeatingPrintLayout.GetPodiumColumns(room);
            bool showPodium;
            double verticalPodiumTop = 0;
            double verticalPodiumHeight = 0;
            if (!transposed)
            {
                // 讲台只画在靠近讲台的那一页（北：第一页；南：最后一页）。
                showPodium = podiumCols > 0 && (room.Direction == ClassroomDirection.North
                    ? orthoStart == 0
                    : orthoStart + orthoCount >= room.Rows);
            }
            else
            {
                // 东/西向分页时讲台只画与当前列切片相交的部分，避免每页重复整段或画到页外。
                showPodium = SeatingPrintLayout.TryGetVerticalPodiumSegment(room, orthoStart, orthoCount,
                    _seatH + Gap, Gap, out verticalPodiumTop, out verticalPodiumHeight);
            }

            if (showPodium)
            {
                Border podium = new()
                {
                    Background = Visuals.Brush(palette.Podium),
                    CornerRadius = new CornerRadius(6)
                };
                TextBlock podiumText = new()
                {
                    Text = "讲 台",
                    Foreground = Visuals.Brush(palette.PodiumText),
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                podium.Child = podiumText;

                if (!transposed)
                {
                    double pw = podiumCols * _seatW + (podiumCols - 1) * Gap;
                    double px = gridLeft + (gridW - pw) / 2;
                    double py;
                    if (room.Direction == ClassroomDirection.North) py = 6;
                    else py = gridTop + gridH + 30;
                    podium.Width = pw;
                    podium.Height = PodiumThickness;
                    Canvas.SetLeft(podium, px);
                    Canvas.SetTop(podium, py);
                }
                else
                {
                    double px = room.Direction == ClassroomDirection.East
                        ? gridLeft + gridW + 14
                        : 12;
                    podium.Width = PodiumThickness;
                    podium.Height = verticalPodiumHeight;
                    Canvas.SetLeft(podium, px);
                    Canvas.SetTop(podium, gridTop + verticalPodiumTop);
                }
                _canvas.Children.Add(podium);
            }

            // 大教室（超过 400 个座位）且处于可滚动交互界面时，只创建当前视口附近的座位卡片与同桌底板，
            // 避免一次创建 3600 个按钮/阴影造成明显卡顿与高内存占用；打印分页、离屏导出与视口尚未就绪时保持全量渲染。
            bool hasPrintSlice = _printSliceStart >= 0 && _printSliceCount > 0;
            _cullActive = !hasPrintSlice && !ForceFullRender
                && room.Rows * room.Columns > 400
                && _scroll.ViewportWidth > 0 && _scroll.ViewportHeight > 0;
            if (_cullActive)
            {
                RenderWindow(room, settings, palette, true);
                return;
            }

            // 同桌连体底板（画在座位卡片下层，不拦截命中）
            if (room.HasDeskmates)
                RenderDeskmateBackdrops(room, gridLeft, gridTop, transposed, orthoStart, orthoCount, palette);

            // 座位
            if (!transposed)
            {
                for (int i = 0; i < orthoCount; i++)
                {
                    int r = room.Direction == ClassroomDirection.South
                        ? room.Rows - 1 - (orthoStart + i) : orthoStart + i;
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Seat seat = room.Seats[r, c];
                        FrameworkElement card = CreateSeatCard(seat, settings, r == _selectedRow && c == _selectedCol, palette);
                        Canvas.SetLeft(card, gridLeft + c * (_seatW + Gap));
                        Canvas.SetTop(card, gridTop + i * (_seatH + Gap));
                        _canvas.Children.Add(card);
                        _seatCards[(long)r * 1000 + c] = card;
                    }
                }
            }
            else
            {
                for (int i = 0; i < orthoCount; i++)
                {
                    int c = orthoStart + i;
                    for (int r = 0; r < room.Rows; r++)
                    {
                        int vcol = room.Direction == ClassroomDirection.East ? room.Rows - 1 - r : r;
                        Seat seat = room.Seats[r, c];
                        FrameworkElement card = CreateSeatCard(seat, settings, r == _selectedRow && c == _selectedCol, palette);
                        Canvas.SetLeft(card, gridLeft + vcol * (_seatW + Gap));
                        Canvas.SetTop(card, gridTop + i * (_seatH + Gap));
                        _canvas.Children.Add(card);
                        _seatCards[(long)r * 1000 + c] = card;
                    }
                }
            }
            EnsureTabStopAssigned();
        }

        private void EnsureTabStopAssigned()
        {
            if (_tabTargetAssigned) return;
            foreach (FrameworkElement card in _seatCards.Values)
            {
                if (card is Button button)
                {
                    button.IsTabStop = true;
                    _tabTargetAssigned = true;
                    return;
                }
            }
        }

        private void ComputeVisibleRanges(out int rowStart, out int rowEnd, out int colStart, out int colEnd)
        {
            ComputeRanges(Math.Max(_seatH * 2, 48), Math.Max(_seatW * 2, 48),
                out rowStart, out rowEnd, out colStart, out colEnd);
        }

        private void ComputeCoreRanges(out int rowStart, out int rowEnd, out int colStart, out int colEnd)
        {
            ComputeRanges(0, 0, out rowStart, out rowEnd, out colStart, out colEnd);
        }

        private void ComputeRanges(double rowOverscan, double colOverscan,
            out int rowStart, out int rowEnd, out int colStart, out int colEnd)
        {
            if (!SeatViewportWindow.TryComputeRange(_orthoCountLayout, _gridTop, _seatH, Gap,
                _scroll.VerticalOffset, _scroll.ViewportHeight, rowOverscan, out rowStart, out rowEnd))
            {
                rowStart = 0;
                rowEnd = _orthoCountLayout;
            }
            if (!SeatViewportWindow.TryComputeRange(_gridColsLayout, _gridLeft, _seatW, Gap,
                _scroll.HorizontalOffset, _scroll.ViewportWidth, colOverscan, out colStart, out colEnd))
            {
                colStart = 0;
                colEnd = _gridColsLayout;
            }
        }

        private bool IsWindowContained(int rowStart, int rowEnd, int colStart, int colEnd)
        {
            return _renderedRowStart >= 0
                && rowStart >= _renderedRowStart && rowEnd <= _renderedRowEnd
                && colStart >= _renderedColStart && colEnd <= _renderedColEnd;
        }

        private void UpdateWindowIfNeeded()
        {
            if (ForceFullRender) return;
            if (State == null || State.Class == null) return;
            Classroom room = _previewRoom ?? State.Class.Classroom;
            if (room == null) return;
            if (!_cullActive)
            {
                // 首次 Rebuild 时视口尚未完成布局（或窗口刚从最小化恢复）会先全量渲染；
                // 一旦视口就绪，大教室再切回按视口裁剪，避免一直保留全部 3600 个控件。
                bool hasPrintSlice = _printSliceStart >= 0 && _printSliceCount > 0;
                if (!hasPrintSlice && room.Rows * room.Columns > 400
                    && _scroll.ViewportWidth > 0 && _scroll.ViewportHeight > 0)
                {
                    Rebuild();
                }
                return;
            }
            if (_dragging || _dragPending) return;
            // 窗口已带滚动缓冲：只要当前真正可见的范围仍在已渲染窗口内，就不随每次滚动事件重建控件。
            ComputeCoreRanges(out int rowStart, out int rowEnd, out int colStart, out int colEnd);
            if (IsWindowContained(rowStart, rowEnd, colStart, colEnd)) return;
            RenderWindow(room, State.Settings, Visuals.Palette(this), false);
        }

        private void RenderWindow(Classroom room, AppSettings settings, SeatPalette palette, bool forceReset)
        {
            if (room == null || settings == null) return;
            ComputeVisibleRanges(out int rowStart, out int rowEnd, out int colStart, out int colEnd);
            if (!forceReset && rowStart == _renderedRowStart && rowEnd == _renderedRowEnd
                && colStart == _renderedColStart && colEnd == _renderedColEnd) return;

            Seat focusedSeat = null;
            if (!forceReset)
            {
                _hoverTimer.Stop();
                _hoverHideTimer.Stop();
                HideHoverCard();
                try
                {
                    if (FocusManager.GetFocusedElement(this.XamlRoot) is FrameworkElement focused
                        && focused is Button focusedButton && focusedButton.Tag is Seat seat
                        && _seatCards.TryGetValue((long)seat.Row * 1000 + seat.Column, out FrameworkElement owner)
                        && ReferenceEquals(owner, focused))
                    {
                        focusedSeat = seat;
                    }
                }
                catch
                {
                }
            }
            foreach (FrameworkElement element in _windowElements)
                _canvas.Children.Remove(element);
            _windowElements.Clear();
            _seatCards.Clear();
            _tabTargetRow = -1;
            _tabTargetCol = -1;
            _tabTargetAssigned = false;
            if (focusedSeat != null && focusedSeat.Row >= 0 && focusedSeat.Row < room.Rows
                && focusedSeat.Column >= 0 && focusedSeat.Column < room.Columns)
            {
                _tabTargetRow = focusedSeat.Row;
                _tabTargetCol = focusedSeat.Column;
            }
            else if (_selectedRow >= 0 && _selectedRow < room.Rows && _selectedCol >= 0 && _selectedCol < room.Columns)
            {
                _tabTargetRow = _selectedRow;
                _tabTargetCol = _selectedCol;
            }
            _renderedRowStart = rowStart;
            _renderedRowEnd = rowEnd;
            _renderedColStart = colStart;
            _renderedColEnd = colEnd;

            if (room.HasDeskmates)
                RenderVisibleDeskmateBackdrops(room, rowStart, rowEnd, colStart, colEnd, palette);

            if (!_transposedLayout)
            {
                rowStart = Math.Max(0, Math.Min(rowStart, room.Rows));
                rowEnd = Math.Max(rowStart, Math.Min(rowEnd, room.Rows));
                colStart = Math.Max(0, Math.Min(colStart, room.Columns));
                colEnd = Math.Max(colStart, Math.Min(colEnd, room.Columns));
                for (int i = rowStart; i < rowEnd; i++)
                {
                    int r = room.Direction == ClassroomDirection.South ? room.Rows - 1 - i : i;
                    for (int c = colStart; c < colEnd; c++)
                        AddWindowSeat(room, r, c, settings, palette);
                }
            }
            else
            {
                rowStart = Math.Max(0, Math.Min(rowStart, room.Columns));
                rowEnd = Math.Max(rowStart, Math.Min(rowEnd, room.Columns));
                colStart = Math.Max(0, Math.Min(colStart, room.Rows));
                colEnd = Math.Max(colStart, Math.Min(colEnd, room.Rows));
                for (int i = rowStart; i < rowEnd; i++)
                {
                    int c = i;
                    for (int vcol = colStart; vcol < colEnd; vcol++)
                    {
                        int r = room.Direction == ClassroomDirection.East ? room.Rows - 1 - vcol : vcol;
                        AddWindowSeat(room, r, c, settings, palette);
                    }
                }
            }

            // 键盘定位/报告定位可能指向当前视口外的座位：额外保留选中卡片，
            // 让 StartBringIntoView 能滚动过去；滚动后 ViewChanged 会按新视口重建窗口。
            if (_selectedRow >= 0 && _selectedCol >= 0
                && _selectedRow < room.Rows && _selectedCol < room.Columns
                && !_seatCards.ContainsKey((long)_selectedRow * 1000 + _selectedCol))
            {
                AddWindowSeat(room, _selectedRow, _selectedCol, settings, palette);
            }

            if (focusedSeat != null
                && _seatCards.TryGetValue((long)focusedSeat.Row * 1000 + focusedSeat.Column, out FrameworkElement newOwner))
            {
                try { newOwner.Focus(FocusState.Programmatic); }
                catch { }
            }
            EnsureTabStopAssigned();
        }

        private void AddWindowSeat(Classroom room, int row, int col, AppSettings settings, SeatPalette palette)
        {
            if (room == null || row < 0 || row >= room.Rows || col < 0 || col >= room.Columns) return;
            Seat seat = room.Seats[row, col];
            if (seat == null) return;
            long key = (long)row * 1000 + col;
            if (_seatCards.ContainsKey(key)) return;
            FrameworkElement card = CreateSeatCard(seat, settings, row == _selectedRow && col == _selectedCol, palette);
            GetVisualPos(row, col, room, out int vcol, out int vrow);
            Canvas.SetLeft(card, _gridLeft + vcol * (_seatW + Gap));
            Canvas.SetTop(card, _gridTop + vrow * (_seatH + Gap));
            _canvas.Children.Add(card);
            _windowElements.Add(card);
            _seatCards[key] = card;
        }

        private void RenderVisibleDeskmateBackdrops(Classroom room, int rowStart, int rowEnd,
            int colStart, int colEnd, SeatPalette palette)
        {
            const double pad = 3;
            List<(int MinV, int MaxV)> groups = CollectDeskmateBackdrops(room);
            if (!_transposedLayout)
            {
                rowStart = Math.Max(0, Math.Min(rowStart, room.Rows));
                rowEnd = Math.Max(rowStart, Math.Min(rowEnd, room.Rows));
                colStart = Math.Max(0, Math.Min(colStart, room.Columns));
                colEnd = Math.Max(colStart, Math.Min(colEnd, room.Columns));
                for (int i = rowStart; i < rowEnd; i++)
                {
                    foreach ((int minV, int maxV) in groups)
                    {
                        // 同桌组只要与可见列范围有交集就绘制完整底板，横向滚动到同组另一端时底板保持连续。
                        if (maxV < colStart || minV >= colEnd) continue;
                        Border bd = new()
                        {
                            Background = Visuals.Brush(palette.DeskmateBackdrop),
                            CornerRadius = new CornerRadius(11),
                            IsHitTestVisible = false,
                            Width = (maxV - minV + 1) * _seatW + (maxV - minV) * Gap + pad * 2,
                            Height = _seatH + pad * 2
                        };
                        Canvas.SetLeft(bd, _gridLeft + minV * (_seatW + Gap) - pad);
                        Canvas.SetTop(bd, _gridTop + i * (_seatH + Gap) - pad);
                        _canvas.Children.Add(bd);
                        _windowElements.Add(bd);
                    }
                }
                return;
            }

            colStart = Math.Max(0, Math.Min(colStart, room.Rows));
            colEnd = Math.Max(colStart, Math.Min(colEnd, room.Rows));
            rowStart = Math.Max(0, Math.Min(rowStart, room.Columns));
            rowEnd = Math.Max(rowStart, Math.Min(rowEnd, room.Columns));
            for (int vcol = colStart; vcol < colEnd; vcol++)
            {
                foreach ((int minV, int maxV) in groups)
                {
                    int localMin = Math.Max(minV, rowStart);
                    int localMax = Math.Min(maxV, rowEnd - 1);
                    if (localMin > localMax) continue;
                    Border bd = new()
                    {
                        Background = Visuals.Brush(palette.DeskmateBackdrop),
                        CornerRadius = new CornerRadius(11),
                        IsHitTestVisible = false,
                        Width = _seatW + pad * 2,
                        Height = (localMax - localMin + 1) * _seatH + (localMax - localMin) * Gap + pad * 2
                    };
                    Canvas.SetLeft(bd, _gridLeft + vcol * (_seatW + Gap) - pad);
                    Canvas.SetTop(bd, _gridTop + localMin * (_seatH + Gap) - pad);
                    _canvas.Children.Add(bd);
                    _windowElements.Add(bd);
                }
            }
        }

        // ==================== 拖拽交换 ====================

        private bool IsPresentationMode
        {
            get { return State != null && State.IsPresentationMode; }
        }

        private void Chart_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            try
            {
                _lastPointer = e.GetCurrentPoint(this).Position;
                _hasPointerPosition = true;
            }
            catch
            {
            }
        }

        /// <summary>按最近一次指针位置判断是否仍在悬停的座位按钮内（避免子元素进出导致误判）。</summary>
        private bool IsPointerInsideHoverOwner()
        {
            if (!_hasPointerPosition || _hoverOwner == null) return false;
            try
            {
                GeneralTransform transform = _hoverOwner.TransformToVisual(this);
                Point origin = transform.TransformPoint(new Point(0, 0));
                return _lastPointer.X >= origin.X
                    && _lastPointer.X <= origin.X + _hoverOwner.ActualWidth
                    && _lastPointer.Y >= origin.Y
                    && _lastPointer.Y <= origin.Y + _hoverOwner.ActualHeight;
            }
            catch
            {
                return false;
            }
        }

        private void Canvas_PointerPressed(object sender, PointerRoutedEventArgs e)
        {
            if (State == null || State.Class == null || _previewRoom != null || IsPresentationMode) return;
            PointerPoint point = e.GetCurrentPoint(_canvas);
            if (!point.Properties.IsLeftButtonPressed) return;
            Seat seat = HitTestSeat(point.Position);
            if (seat == null || !seat.IsActive) return;
            // 排座中也记录按下位置，拖动超过阈值时给出明确提示，而不是毫无反馈。
            _dragSeat = seat;
            _dragStart = point.Position;
            _dragPointerId = e.Pointer.PointerId;
            _dragPending = true;
            _dragSourceCard = FindSeatCard(seat);
            _dragSourceOpacity = _dragSourceCard == null ? 1 : _dragSourceCard.Opacity;
        }

        private void Canvas_PointerMoved(object sender, PointerRoutedEventArgs e)
        {
            if (!_dragPending || e.Pointer.PointerId != _dragPointerId) return;
            Point p = e.GetCurrentPoint(_canvas).Position;
            if (!_dragging)
            {
                if (Math.Abs(p.X - _dragStart.X) < 6 && Math.Abs(p.Y - _dragStart.Y) < 6) return;
                if (State != null && State.IsArranging)
                {
                    EndDragState();
                    State.RaiseStatus(WorkflowText.SeatStatusArranging);
                    e.Handled = true;
                    return;
                }
                if (IsStudentFixed(_dragSeat?.Student))
                {
                    EndDragState();
                    State.RaiseStatus(WorkflowText.SeatDragFixedStatus);
                    return;
                }
                if (!_canvas.CapturePointer(e.Pointer))
                {
                    EndDragState();
                    return;
                }
                _dragging = true;
                _dragSourceCard?.Opacity = 0.3;
                _dragGhost = CreateDragGhost(_dragSeat);
                if (_dragGhost != null)
                {
                    _canvas.Children.Add(_dragGhost);
                    PositionDragGhost(p);
                }
            }
            else
            {
                PositionDragGhost(p);
            }
            e.Handled = true;
        }

        private void Canvas_PointerReleased(object sender, PointerRoutedEventArgs e)
        {
            if (!_dragPending || e.Pointer.PointerId != _dragPointerId) return;
            Seat source = _dragSeat;
            bool dragged = _dragging;
            Point p = e.GetCurrentPoint(_canvas).Position;
            EndDragState();
            if (!dragged || source == null) return;

            // 拖拽会伴随一次 Click，这里吞掉它避免“拖完又被当成点选”。
            _suppressClick = true;
            DispatcherQueue.TryEnqueue(() => { _suppressClick = false; });

            Seat target = HitTestSeat(p);
            if (target == null)
            {
                State?.RaiseStatus(WorkflowText.SeatDropOutsideStatus);
                return;
            }
            if (!target.IsActive)
            {
                State?.RaiseStatus(WorkflowText.SeatDropInactiveStatus);
                return;
            }
            if (target == source) return;
            if (IsStudentFixed(target.Student) || IsStudentFixed(source.Student))
            {
                State?.RaiseStatus(WorkflowText.SeatSwapFixedStatus);
                Rebuild();
                return;
            }
            if (source.Student == null && target.Student == null)
            {
                State?.RaiseStatus(WorkflowText.SeatDropEmptyStatus);
                return;
            }
            State.SwapSeats(source, target);
            Rebuild();
            SelectionChanged?.Invoke();
        }

        private void Canvas_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
        {
            if (_dragPending || _dragging) EndDragState();
        }

        private void EndDragState()
        {
            _dragPending = false;
            _dragging = false;
            _dragSeat = null;
            _dragPointerId = 0;
            if (_dragGhost != null)
            {
                _canvas.Children.Remove(_dragGhost);
                _dragGhost = null;
            }

            _dragSourceCard?.Opacity = _dragSourceOpacity;
            _dragSourceCard = null;
            try { _canvas.ReleasePointerCaptures(); }
            catch { }
        }

        private void AbortDragForRebuild()
        {
            // 重建会清空画布，必须同时释放捕获并恢复源卡片透明度，避免残影与后续点击粘连。
            EndDragState();
        }

        private FrameworkElement CreateDragGhost(Seat seat)
        {
            if (seat == null) return null;
            SeatPalette palette = Visuals.Palette(this);
            Border border = new()
            {
                Width = _seatW,
                Height = _seatH,
                CornerRadius = new CornerRadius(9),
                Background = Visuals.SeatBackground(seat.Student, true, palette),
                BorderThickness = new Thickness(2),
                BorderBrush = Visuals.Brush(palette.SeatSelectedBorder),
                Opacity = 0.92,
                Translation = new System.Numerics.Vector3(0, 0, 60),
                IsHitTestVisible = false
            };
            TextBlock text = new()
            {
                Text = seat.Student == null ? "空" : seat.Student.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Visuals.Brush(palette.SeatText),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            border.Child = text;
            return border;
        }

        private void PositionDragGhost(Point p)
        {
            if (_dragGhost == null) return;
            Canvas.SetLeft(_dragGhost, p.X - _seatW / 2);
            Canvas.SetTop(_dragGhost, p.Y - _seatH / 2);
        }

        private Seat HitTestSeat(Point p)
        {
            if (State == null || State.Class == null) return null;
            Classroom room = _previewRoom ?? State.Class.Classroom;
            foreach (KeyValuePair<long, FrameworkElement> kv in _seatCards)
            {
                FrameworkElement card = kv.Value;
                if (card == null) continue;
                double left = Canvas.GetLeft(card);
                double top = Canvas.GetTop(card);
                if (double.IsNaN(left) || double.IsNaN(top)) continue;
                if (p.X < left || p.X > left + card.Width) continue;
                if (p.Y < top || p.Y > top + card.Height) continue;
                int r = (int)(kv.Key / 1000);
                int c = (int)(kv.Key % 1000);
                if (r < room.Rows && c < room.Columns) return room.Seats[r, c];
            }
            return null;
        }

        private FrameworkElement FindSeatCard(Seat seat)
        {
            if (seat != null && _seatCards.TryGetValue((long)seat.Row * 1000 + seat.Column, out FrameworkElement card)) return card;
            return null;
        }

        // ==================== 键盘网格导航 ====================

        private bool HandleNavigationKey(Seat seat, KeyRoutedEventArgs e)
        {
            // 预览与演示模式只读：方向键只移动焦点不改变选中/座位；Esc 留给窗口退出演示。
            if (e.Key == VirtualKey.Escape)
            {
                if (_previewRoom != null || IsPresentationMode) return false;
                ClearSelection();
                Rebuild();
                SelectionChanged?.Invoke();
                return true;
            }
            int dCol = 0;
            int dRow = 0;
            if (e.Key == VirtualKey.Left) dCol = -1;
            else if (e.Key == VirtualKey.Right) dCol = 1;
            else if (e.Key == VirtualKey.Up) dRow = -1;
            else if (e.Key == VirtualKey.Down) dRow = 1;
            else return false;
            MoveFocusVisual(seat, dRow, dCol, _previewRoom == null && !IsPresentationMode);
            return true;
        }

        /// <summary>按视觉方向移动焦点，兼容四种讲台方向；只读状态仅移动焦点不改选中座位。</summary>
        private void MoveFocusVisual(Seat seat, int visualDRow, int visualDCol, bool select)
        {
            if (State == null || State.Class == null || seat == null) return;
            Classroom room = _previewRoom ?? State.Class.Classroom;
            bool transposed = room.Direction == ClassroomDirection.East || room.Direction == ClassroomDirection.West;
            int maxVCol = transposed ? room.Rows - 1 : room.Columns - 1;
            int maxVRow = transposed ? room.Columns - 1 : room.Rows - 1;

            GetVisualPos(seat.Row, seat.Column, room, out int vcol, out int vrow);
            vcol = Math.Max(0, Math.Min(maxVCol, vcol + visualDCol));
            vrow = Math.Max(0, Math.Min(maxVRow, vrow + visualDRow));

            VisualToSeat(room, vrow, vcol, out int r, out int c);
            if (r < 0 || r >= room.Rows || c < 0 || c >= room.Columns) return;
            if (!room.Seats[r, c].IsActive) return;
            if (select) FocusSeat(r, c);
            else FocusSeatReadOnly(r, c);
        }

        private void FocusSeatReadOnly(int row, int col)
        {
            if (!_seatCards.TryGetValue((long)row * 1000 + col, out FrameworkElement card)
                || card is not Button target) return;
            foreach (FrameworkElement entry in _seatCards.Values)
            {
                if (entry is Button button) button.IsTabStop = ReferenceEquals(button, target);
            }
            _tabTargetRow = row;
            _tabTargetCol = col;
            _tabTargetAssigned = true;
            try { target.StartBringIntoView(new BringIntoViewOptions { AnimationDesired = true }); }
            catch { }
            try { target.Focus(FocusState.Programmatic); }
            catch { }
        }

        private static void VisualToSeat(Classroom room, int vrow, int vcol, out int r, out int c)
        {
            switch (room.Direction)
            {
                case ClassroomDirection.South:
                    r = room.Rows - 1 - vrow;
                    c = vcol;
                    break;
                case ClassroomDirection.East:
                    r = room.Rows - 1 - vcol;
                    c = vrow;
                    break;
                case ClassroomDirection.West:
                    r = vcol;
                    c = vrow;
                    break;
                default:
                    r = vrow;
                    c = vcol;
                    break;
            }
        }

        // ==================== 悬停详情卡 ====================

        private void Seat_PointerEntered(Button button, Seat seat)
        {
            if (State == null || State.Settings == null || !State.Settings.ShowSeatHoverCard) return;
            bool sameOwner = ReferenceEquals(_hoverOwner, button) && ReferenceEquals(_hoverSeat, seat);
            _hoverOwner = button;
            _hoverSeat = seat;
            _hoverHideTimer.Stop();
            if (sameOwner && _hoverCard != null)
            {
                // 指针在按钮内部子元素之间移动时不要重建详情卡，避免闪一下又重新弹出。
                _hoverTimer.Stop();
                return;
            }
            if (!sameOwner) HideHoverCardCardOnly();
            _hoverTimer.Stop();
            _hoverTimer.Start();
        }

        private void Seat_PointerExited()
        {
            _hoverTimer.Stop();
            _hoverHideTimer.Stop();
            _hoverHideTimer.Start();
        }

        /// <summary>
        /// 视图即将被丢弃（退出演示、导出用的临时图）时调用：停掉两个悬浮卡定时器并放开悬停引用。
        /// 在屏视图的定时器本来就是一次性触发，这里只保证离屏后不再有一次 Tick 落在被丢弃的视图上。
        /// </summary>
        public void ReleaseHoverTracking()
        {
            _hoverTimer.Stop();
            _hoverHideTimer.Stop();
            _hoverOwner = null;
            _hoverSeat = null;
            _hoverCard = null;
        }

        private void HoverTimer_Tick(object sender, object e)
        {
            _hoverTimer.Stop();
            if (_hoverOwner == null || _hoverSeat == null || IsPresentationMode) return;
            if (!IsPointerInsideHoverOwner()) return;
            ShowHoverCard(_hoverOwner, _hoverSeat);
        }

        private void HoverHide_Tick(object sender, object e)
        {
            _hoverHideTimer.Stop();
            // 指针可能只是在按钮内部的文字/角标之间移动，真正离开后才关闭。
            if (IsPointerInsideHoverOwner()) return;
            if (_hoverCardHovered) return;
            HideHoverCard();
        }

        /// <summary>只关闭详情卡，不清空当前悬停的座位，便于切换到相邻座位。</summary>
        private void HideHoverCardCardOnly()
        {
            if (_hoverCard != null)
            {
                _canvas.Children.Remove(_hoverCard);
                _hoverCard = null;
            }
            _hoverCardHovered = false;
        }

        private void HideHoverCard()
        {
            _hoverOwner = null;
            _hoverSeat = null;
            HideHoverCardCardOnly();
        }

        private void ShowHoverCard(Button owner, Seat seat)
        {
            if (ReferenceEquals(_hoverOwner, owner) && ReferenceEquals(_hoverSeat, seat) && _hoverCard != null)
                return;
            HideHoverCardCardOnly();
            _hoverOwner = owner;
            _hoverSeat = seat;

            StackPanel panel = new()
            {
                Spacing = 3,
                MinWidth = 190
            };
            TextBlock head = new()
            {
                Text = !seat.IsActive
                    ? (seat.Student == null
                        ? string.Format("第 {0} 排第 {1} 列（已停用）", seat.Row + 1, seat.Column + 1)
                        : string.Format("{0} · 第 {1} 排第 {2} 列（已停用）",
                            seat.Student.Name, seat.Row + 1, seat.Column + 1))
                    : seat.Student == null
                        ? string.Format("第 {0} 排第 {1} 列（空座）", seat.Row + 1, seat.Column + 1)
                        : string.Format("{0} · 第 {1} 排第 {2} 列", seat.Student.Name, seat.Row + 1, seat.Column + 1),
                FontSize = 14,
                FontWeight = FontWeights.SemiBold
            };
            panel.Children.Add(head);

            bool arranging = State != null && State.IsArranging;
            string interactionHint = WorkflowText.SeatInteractionHint(seat.IsActive, seat.Student != null,
                seat.Student != null && IsStudentFixed(seat.Student), arranging, _previewRoom != null,
                IsPresentationMode);
            if (!seat.IsActive)
            {
                AddHoverLine(panel, interactionHint);
            }
            if (seat.Student != null)
            {
                Student s = seat.Student;
                if (!string.IsNullOrEmpty(s.StudentNumber)) AddHoverLine(panel, "学号：" + s.StudentNumber);
                string body = "";
                if (s.HasGender) body += "性别：" + Visuals.GenderText(s.Gender);
                if (s.HasHeight) body += (body.Length > 0 ? "　" : "") + "身高：" + s.Height + " cm";
                if (body.Length > 0) AddHoverLine(panel, body);
                if (s.HasVision && State.Settings.ShowVision)
                    AddHoverLine(panel, "视力：" + s.VisionDescription);
                string extra = "小组：" + (string.IsNullOrEmpty(s.Group) ? "无" : s.Group);
                if (s.HasGrade) extra += "　成绩：" + s.Grade;
                AddHoverLine(panel, extra);
                AddHoverLine(panel, "班干部：" + (s.IsLeader ? "是" : "否"));
                if (seat.IsActive)
                {
                    if (IsStudentFixed(s)) AddHoverLine(panel, "固定位置：已锁定");
                    List<string> ruleNames = CollectSeatViolationRules(seat);
                    if (ruleNames.Count > 0)
                        AddHoverLine(panel, "未满足规则：" + string.Join("、", ruleNames.ToArray()));
                    else
                        AddHoverLine(panel, _previewRoom != null
                            ? "未满足规则：无（当前快照）"
                            : "未满足规则：无（最近一次排座）");
                }
            }
            if (seat.IsActive && (_previewRoom != null || arranging))
                AddHoverLine(panel, interactionHint);

            // 系统卡片底色自带透明度，悬停在密集座位图上会让下层文字透出来，这里改用不透明调色板色。
            SeatPalette hoverPalette = Visuals.Palette(this);
            Border card = new()
            {
                Padding = new Thickness(12, 10, 12, 10),
                CornerRadius = new CornerRadius(8),
                MaxWidth = 300,
                Translation = new System.Numerics.Vector3(0, 0, 40),
                Shadow = new ThemeShadow(),
                Background = Visuals.Brush(hoverPalette.NeutralSeat),
                BorderBrush = Visuals.Brush(hoverPalette.SeatBorder),
                BorderThickness = new Thickness(1)
            };
            card.Child = panel;

            card.PointerEntered += (_, _) =>
            {
                _hoverCardHovered = true;
                _hoverHideTimer.Stop();
            };
            card.PointerExited += (_, _) =>
            {
                _hoverCardHovered = false;
                _hoverHideTimer.Stop();
                _hoverHideTimer.Start();
            };

            // 详情卡放在座位图自己的 Canvas 内，而不是弹出层：
            // 这样指针进出与会话/重绘生命周期一致，不会残留在桌面上。
            Canvas.SetZIndex(card, 10000);
            _canvas.Children.Add(card);
            card.Measure(new Size(300, double.PositiveInfinity));
            double cardW = card.DesiredSize.Width;
            double cardH = card.DesiredSize.Height;
            Point origin = owner.TransformToVisual(_canvas).TransformPoint(new Point(0, 0));
            double viewportLeft = Math.Max(0, _scroll.HorizontalOffset);
            double viewportTop = Math.Max(0, _scroll.VerticalOffset);
            double viewportWidth = _scroll.ViewportWidth > 0 ? _scroll.ViewportWidth : _canvas.Width;
            double viewportHeight = _scroll.ViewportHeight > 0 ? _scroll.ViewportHeight : _canvas.Height;
            double maxLeft = Math.Max(viewportLeft + 4, viewportLeft + viewportWidth - cardW - 4);
            double maxTop = Math.Max(viewportTop + 4, viewportTop + viewportHeight - cardH - 4);
            double left = Math.Max(viewportLeft + 4, Math.Min(origin.X + owner.ActualWidth / 2 - cardW / 2, maxLeft));
            double top = origin.Y - cardH - 6;
            // 顶部空间不足时改放到座位下方，再按当前可视区四边夹取，避免最后一排卡片被裁切。
            if (top < _gridTop) top = origin.Y + owner.ActualHeight + 6;
            top = Math.Max(viewportTop + 4, Math.Min(top, maxTop));
            Canvas.SetLeft(card, left);
            Canvas.SetTop(card, top);
            _hoverCard = card;
        }

        private void AddHoverLine(StackPanel panel, string text)
        {
            TextBlock line = new()
            {
                Text = text,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(line);
        }

        private List<string> CollectSeatViolationRules(Seat seat)
        {
            List<string> names = [];
            if (seat == null) return names;
            // 预览快照时只显示按快照布局评价出的未满足规则，不能把最近一次排座结果的违规套到旧快照上。
            List<RuleViolation> violations = _previewRoom != null
                ? _previewViolations
                : State?.LastArrangeResult?.Violations;
            if (violations == null) return names;
            foreach (RuleViolation violation in violations)
            {
                if (violation == null || violation.Seats == null) continue;
                foreach (SeatRef reference in violation.Seats)
                {
                    if (reference == null || reference.Row != seat.Row || reference.Column != seat.Column) continue;
                    string name = violation.RuleName;
                    if (string.IsNullOrEmpty(name)) name = "规则";
                    if (!names.Contains(name)) names.Add(name);
                    break;
                }
            }
            return names;
        }

        private void AddAxisLabel(string text, double x, double y, double width, SeatPalette palette)        {
            TextBlock block = new()
            {
                Text = text,
                FontSize = 12,
                Foreground = Visuals.Brush(palette.SeatSubText),
                Width = width,
                TextAlignment = TextAlignment.Center
            };
            Canvas.SetLeft(block, x);
            Canvas.SetTop(block, y);
            _canvas.Children.Add(block);
        }

        private FrameworkElement CreateSeatCard(Seat seat, AppSettings settings, bool selected, SeatPalette palette)
        {
            int violationCount = 0;
            _violationOverlay?.TryGetValue((long)seat.Row * 1000 + seat.Column, out violationCount);
            bool arranging = State != null && State.IsArranging;
            string interactionHint = WorkflowText.SeatInteractionHint(seat.IsActive, seat.Student != null,
                seat.Student != null && IsStudentFixed(seat.Student), arranging, _previewRoom != null,
                IsPresentationMode);

            Button button = new()
            {
                Width = _seatW,
                Height = _seatH,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(9),
                BorderThickness = new Thickness(selected ? 3 : (violationCount > 0 ? 2 : 1))
            };
            Color normalBorder = selected ? palette.SeatSelectedBorder
                : (violationCount > 0 ? palette.VisionAlert : palette.SeatBorder);
            button.BorderBrush = Visuals.Brush(normalBorder);
            button.Background = seat.IsActive
                ? Visuals.SeatBackground(seat.Student, settings.ShowGender, palette)
                : Visuals.Brush(palette.InactiveSeat);
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            button.VerticalContentAlignment = VerticalAlignment.Center;
            button.Translation = new System.Numerics.Vector3(0, 0, 16);
            button.Shadow = new ThemeShadow();
            button.Tag = seat;
            bool isTabTarget = (seat.Row == _tabTargetRow && seat.Column == _tabTargetCol)
                || (_tabTargetRow < 0 && !_tabTargetAssigned);
            if (isTabTarget) _tabTargetAssigned = true;
            button.IsTabStop = isTabTarget;
            button.UseSystemFocusVisuals = true;

            string tip;
            if (!seat.IsActive)
            {
                if (seat.Student != null)
                {
                    // 停用座位上若仍有学生（旧/异常数据），与报告/可打印座位表/CSV 一样显示姓名并标注已停用，
                    // 不能只画一个 ✕ 把学生静默隐藏。
                    Student s = seat.Student;
                    StackPanel stack = new()
                    {
                        Spacing = 0,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    stack.Children.Add(new TextBlock
                    {
                        Text = s.Name,
                        FontSize = _seatW < 64 ? 11 : 12,
                        FontWeight = FontWeights.SemiBold,
                        Foreground = Visuals.Brush(palette.SeatText),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(0, _seatW - 12),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextAlignment = TextAlignment.Center
                    });
                    stack.Children.Add(new TextBlock
                    {
                        Text = "已停用",
                        FontSize = 9,
                        Foreground = Visuals.Brush(palette.SeatSubText),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextAlignment = TextAlignment.Center
                    });
                    button.Content = stack;
                    tip = string.Format("{0}\n第 {1} 排第 {2} 列（已停用）", s.Name, seat.Row + 1, seat.Column + 1)
                        + "\n" + interactionHint;
                }
                else
                {
                    TextBlock x = new()
                    {
                        Text = "✕",
                        FontSize = 18,
                        Foreground = Visuals.Brush(palette.SeatSubText),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    button.Content = x;
                    tip = string.Format("第 {0} 排第 {1} 列（已停用）", seat.Row + 1, seat.Column + 1)
                        + "\n" + interactionHint;
                }
            }
            else if (seat.Student == null)
            {
                TextBlock empty = new()
                {
                    Text = "空",
                    FontSize = 13,
                    Foreground = Visuals.Brush(palette.SeatSubText),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                button.Content = empty;
                tip = string.Format("第 {0} 排第 {1} 列（空座）", seat.Row + 1, seat.Column + 1)
                    + "\n" + interactionHint;
            }
            else
            {
                Student s = seat.Student;
                Grid grid = new()
                {
                    Padding = new Thickness(4, 3, 4, 3)
                };
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

                TextBlock name = new()
                {
                    Text = s.Name,
                    FontSize = _seatW < 64 ? 12 : 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Visuals.Brush(palette.SeatText),
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = Math.Max(0, _seatW - 12),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextAlignment = TextAlignment.Center
                };
                grid.Children.Add(name);

                string subtitle = Visuals.SeatSubtitle(s, settings);
                if (!string.IsNullOrEmpty(subtitle) && _seatW >= 56)
                {
                    TextBlock sub = new()
                    {
                        Text = subtitle,
                        FontSize = 10,
                        Foreground = Visuals.Brush(palette.SeatSubText),
                        TextTrimming = TextTrimming.CharacterEllipsis,
                        MaxWidth = Math.Max(0, _seatW - 12),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        TextAlignment = TextAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetRow(sub, 1);
                    grid.Children.Add(sub);
                }

                if (s.IsLeader && settings.ShowLeaderOnSeat)
                {
                    bool compact = _seatW < 64;
                    double badgeSize = compact ? 12 : 16;
                    Border badge = new()
                    {
                        Background = Visuals.Brush(palette.LeaderBadge),
                        CornerRadius = new CornerRadius(badgeSize / 2),
                        Width = badgeSize,
                        Height = badgeSize,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        Translation = new System.Numerics.Vector3(0, 0, 30)
                    };
                    TextBlock badgeText = new()
                    {
                        Text = "干",
                        FontSize = compact ? 8 : 9,
                        FontWeight = FontWeights.Bold,
                        Foreground = Visuals.Brush(palette.LeaderBadgeText),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    badge.Child = badgeText;
                    grid.Children.Add(badge);
                }

                if (VisionHelper.NeedsFrontRow(s.Vision) && settings.ShowVisionIconOnSeat)
                {
                    Ellipse dot = new()
                    {
                        Width = 8,
                        Height = 8,
                        Fill = Visuals.Brush(palette.VisionAlert),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        VerticalAlignment = VerticalAlignment.Top,
                        Translation = new System.Numerics.Vector3(0, 0, 30)
                    };
                    ToolTipService.SetToolTip(dot, settings.ShowVision
                        ? "视力需要前排关照：" + s.VisionText
                        : "视力需要前排关照");
                    grid.Children.Add(dot);
                }

                if (IsStudentFixed(s))
                {
                    FontIcon lockIcon = new()
                    {
                        Glyph = "\uE72E",
                        FontSize = _seatW < 64 ? 9 : 11,
                        Foreground = Visuals.Brush(palette.SeatSubText),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Bottom,
                        Translation = new System.Numerics.Vector3(0, 0, 30)
                    };
                    ToolTipService.SetToolTip(lockIcon, "该座位已固定，取消固定位置后才能拖动或点选交换");
                    grid.Children.Add(lockIcon);
                }

                button.Content = grid;

                StringBuilder tipBuilder = new();
                tipBuilder.Append(s.Name).Append("\n第 ").Append(seat.Row + 1).Append(" 排第 ").Append(seat.Column + 1).Append(" 列");
                if (s.HasGender) tipBuilder.Append("\n性别：").Append(Visuals.GenderText(s.Gender));
                if (s.HasHeight) tipBuilder.Append("\n身高：").Append(s.Height).Append(" cm");
                if (s.HasVision && settings.ShowVision) tipBuilder.Append("\n视力：").Append(s.VisionDescription);
                tipBuilder.Append("\n小组：").Append(string.IsNullOrEmpty(s.Group) ? "无" : s.Group);
                tipBuilder.Append("\n班干部：").Append(s.IsLeader ? "是" : "否");
                if (s.HasGrade) tipBuilder.Append("\n成绩：").Append(s.Grade);
                tip = tipBuilder.ToString();
                if (settings.ShowStudentNumber && !string.IsNullOrEmpty(s.StudentNumber))
                    tip = "学号：" + s.StudentNumber + "\n" + tip;
                if (IsStudentFixed(s))
                    tip += "\n已固定位置（手动交换被阻止）";
                tip += "\n" + interactionHint;
            }

            if (violationCount > 0)
            {
                Grid overlay = new();
                UIElement inner = button.Content as UIElement;
                if (inner != null) overlay.Children.Add(inner);
                Border badge = new()
                {
                    Background = Visuals.Brush(palette.VisionAlert),
                    CornerRadius = new CornerRadius(7),
                    MinWidth = 14,
                    Height = 14,
                    Padding = new Thickness(2, 0, 2, 0),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Top,
                    Translation = new System.Numerics.Vector3(0, 0, 40)
                };
                TextBlock badgeText = new()
                {
                    Text = violationCount > 9 ? "9+" : violationCount.ToString(),
                    FontSize = 9,
                    FontWeight = FontWeights.Bold,
                    Foreground = Visuals.Brush(palette.LeaderBadgeText),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                badge.Child = badgeText;
                ToolTipService.SetToolTip(badge, "该座位涉及 " + violationCount + " 条未满足的规则");
                overlay.Children.Add(badge);
                button.Content = overlay;
            }

            // 开启悬停详情卡时不再挂原生 ToolTip，否则两者会同时出现并互相抢焦点造成闪烁。
            bool useHoverCard = State != null && State.Settings != null && State.Settings.ShowSeatHoverCard;
            if (!useHoverCard)
                ToolTipService.SetToolTip(button, tip);
            // 面向读屏软件的名称保持“位置优先”的一致格式，详细信息放进帮助文本。
            string seatName = !seat.IsActive
                ? (seat.Student == null
                    ? string.Format(CultureInfo.InvariantCulture, "第 {0} 排第 {1} 列（已停用）", seat.Row + 1, seat.Column + 1)
                    : string.Format(CultureInfo.InvariantCulture, "第 {0} 排第 {1} 列，{2}（已停用）",
                        seat.Row + 1, seat.Column + 1, seat.Student.Name))
                : seat.Student == null
                    ? string.Format(CultureInfo.InvariantCulture, "第 {0} 排第 {1} 列（空座）", seat.Row + 1, seat.Column + 1)
                    : string.Format(CultureInfo.InvariantCulture, "第 {0} 排第 {1} 列，{2}", seat.Row + 1, seat.Column + 1, seat.Student.Name);
            AutomationProperties.SetName(button, seatName);
            AutomationProperties.SetHelpText(button, tip);

            // 学生页筛选结果高亮：未命中的座位淡出显示。
            HashSet<string> highlight = State?.HighlightStudentIds;
            if (highlight != null && highlight.Count > 0 && seat.Student != null
                && !highlight.Contains(seat.Student.Id) && !Visuals.IsHighContrastActive())
            {
                button.Opacity = 0.35;
            }

            button.PointerEntered += (_, _) =>
            {
                button.BorderThickness = new Thickness(selected ? 3 : 2);
                button.BorderBrush = Visuals.Brush(palette.SeatHoverBorder);
                if (seat.IsActive || seat.Student != null) Seat_PointerEntered(button, seat);
            };
            button.PointerExited += (_, _) =>
            {
                button.BorderThickness = new Thickness(selected ? 3 : 1);
                button.BorderBrush = Visuals.Brush(normalBorder);
                Seat_PointerExited();
            };
            button.Click += Seat_Tapped;
            button.RightTapped += Seat_RightTapped;
            button.KeyDown += (object sender, KeyRoutedEventArgs e) =>
            {
                bool menuKey = KeyboardAccess.IsContextMenuKey(e);
                if (menuKey)
                {
                    e.Handled = true;
                    // 预览座位属于临时教室；打开菜单并安排学生会把真实座位移到预览克隆体中。
                    if (_previewRoom != null)
                    {
                        State?.RaiseStatus(WorkflowText.SeatStatusPreview);
                    }
                    else if (State != null && State.IsArranging)
                    {
                        State.RaiseStatus(WorkflowText.SeatStatusArranging);
                    }
                    else if (!IsPresentationMode && SeatContextRequested != null)
                    {
                        SeatContextRequested(seat, button, new Point(button.ActualWidth / 2, button.ActualHeight / 2));
                    }
                    return;
                }
                if (HandleNavigationKey(seat, e)) e.Handled = true;
            };
            return button;
        }

        private void RestoreSeatFocus(int row, int col)
        {
            if (_seatCards.TryGetValue((long)row * 1000 + col, out FrameworkElement card) && card != null)
            {
                try { card.Focus(FocusState.Programmatic); }
                catch { }
            }
        }

        private void Seat_Tapped(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            // 刚完成拖拽时，释放指针可能仍触发一次 Click，忽略它；由入队回调统一复位。
            if (_suppressClick)
            {
                return;
            }
            Seat seat = button.Tag as Seat;
            if (seat == null) return;
            // 快照按住预览期间显示的是临时数据，禁止拖选/交换真实座位并给出反馈。
            if (_previewRoom != null)
            {
                State?.RaiseStatus(WorkflowText.SeatStatusPreview);
                return;
            }
            if (IsPresentationMode) return;
            if (State != null && State.IsArranging)
            {
                State.RaiseStatus(WorkflowText.SeatStatusArranging);
                return;
            }
            if (!seat.IsActive) return;

            if (_selectedRow < 0)
            {
                _selectedRow = seat.Row;
                _selectedCol = seat.Column;
                Rebuild();
                RestoreSeatFocus(seat.Row, seat.Column);
                SelectionChanged?.Invoke();
                return;
            }

            if (_selectedRow == seat.Row && _selectedCol == seat.Column)
            {
                int row = seat.Row, col = seat.Column;
                ClearSelection();
                Rebuild();
                RestoreSeatFocus(row, col);
                SelectionChanged?.Invoke();
                return;
            }

            Seat first = SelectedSeat;
            ClearSelection();
            if (IsStudentFixed(first?.Student) || IsStudentFixed(seat.Student))
            {
                State.RaiseStatus(WorkflowText.SeatSwapFixedMenuStatus);
                Rebuild();
                RestoreSeatFocus(seat.Row, seat.Column);
                SelectionChanged?.Invoke();
                return;
            }
            if (first != null && (first.Student != null || seat.Student != null))
            {
                State.SwapSeats(first, seat);
            }
            Rebuild();
            RestoreSeatFocus(seat.Row, seat.Column);
            SelectionChanged?.Invoke();
        }

        /// <summary>学生是否被“固定位置”规则锁定在当前座位。</summary>
        private bool IsStudentFixed(Student student)
        {
            if (student == null || State == null || State.Class == null) return false;
            if (!_fixedCacheValid) RefreshFixedStudentCache();
            return !string.IsNullOrEmpty(student.Id) && _fixedStudentIds.Contains(student.Id);
        }

        /// <summary>重建时一次性收集固定位置规则涉及的学生 Id（与逐座位查询语义一致）。</summary>
        private void RefreshFixedStudentCache()
        {
            _fixedStudentIds.Clear();
            _fixedCacheValid = true;
            try
            {
                ClassGroup group = State == null ? null : State.Class;
                if (group == null || group.Classroom == null || group.Students == null || group.Rules == null) return;
                RuleEngine engine = new(group.Classroom, group.Students, group.Rules);
                foreach (SeatingRule rule in engine.CollectFixedPositionRules())
                {
                    if (rule == null || rule.StudentIds == null) continue;
                    foreach (string id in rule.StudentIds)
                        if (!string.IsNullOrEmpty(id)) _fixedStudentIds.Add(id);
                }
            }
            catch
            {
                // 规则异常时保持空集合，与原实现返回未固定的兜底一致，不阻塞座位图渲染。
            }
        }

        private void Seat_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            Seat seat = button.Tag as Seat;
            if (seat == null) return;
            if (_previewRoom != null)
            {
                e.Handled = true;
                State?.RaiseStatus(WorkflowText.SeatStatusPreview);
                return;
            }
            if (IsPresentationMode)
            {
                e.Handled = true;
                return;
            }
            if (State != null && State.IsArranging)
            {
                e.Handled = true;
                State.RaiseStatus(WorkflowText.SeatStatusArranging);
                return;
            }
            e.Handled = true;
            SeatContextRequested?.Invoke(seat, button, e.GetPosition(button));
        }

        private static void GetVisualPos(int r, int c, Classroom room, out int vcol, out int vrow)
        {
            switch (room.Direction)
            {
                case ClassroomDirection.South:
                    vcol = c; vrow = room.Rows - 1 - r; break;
                case ClassroomDirection.East:
                    vcol = room.Rows - 1 - r; vrow = c; break;
                case ClassroomDirection.West:
                    vcol = r; vrow = c; break;
                default:
                    vcol = c; vrow = r; break;
            }
        }

        /// <summary>
        /// 在座位卡片下层绘制同桌连体底板：同一同桌组的座位共用一块圆角背景。
        /// 非转置方向为水平连体，转置（东/西）方向为垂直连体；打印分页时按当前切片裁剪。
        /// </summary>
        /// <summary>一次计算本页所有同桌底板分组的列范围，避免逐行逐列重复扫描分组与分配列表。</summary>
        private static List<(int MinV, int MaxV)> CollectDeskmateBackdrops(Classroom room)
        {
            List<List<int>> groups = room.GetDeskmateLayoutGroups();
            List<(int MinV, int MaxV)> bounds = new(groups.Count);
            foreach (List<int> group in groups)
            {
                int minV = int.MaxValue, maxV = int.MinValue;
                foreach (int c2 in group)
                {
                    minV = Math.Min(minV, c2);
                    maxV = Math.Max(maxV, c2);
                }
                bounds.Add((minV, maxV));
            }
            return bounds;
        }

        private void RenderDeskmateBackdrops(Classroom room, double gridLeft, double gridTop,
            bool transposed, int orthoStart, int orthoCount, SeatPalette palette)
        {
            const double pad = 3;
            List<(int MinV, int MaxV)> groups = CollectDeskmateBackdrops(room);
            if (!transposed)
            {
                for (int i = 0; i < orthoCount; i++)
                {
                    foreach ((int minV, int maxV) in groups)
                    {
                        Border bd = new()
                        {
                            Background = Visuals.Brush(palette.DeskmateBackdrop),
                            CornerRadius = new CornerRadius(11),
                            IsHitTestVisible = false,
                            Width = (maxV - minV + 1) * _seatW + (maxV - minV) * Gap + pad * 2,
                            Height = _seatH + pad * 2
                        };
                        Canvas.SetLeft(bd, gridLeft + minV * (_seatW + Gap) - pad);
                        Canvas.SetTop(bd, gridTop + i * (_seatH + Gap) - pad);
                        _canvas.Children.Add(bd);
                    }
                }
                return;
            }

            // 转置方向：同桌分组沿垂直方向排列，每组在每条座位行上画一条竖条。
            for (int r = 0; r < room.Rows; r++)
            {
                int vcol = room.Direction == ClassroomDirection.East ? room.Rows - 1 - r : r;
                foreach ((int minV, int maxV) in groups)
                {
                    int localMin = Math.Max(minV, orthoStart) - orthoStart;
                    int localMax = Math.Min(maxV, orthoStart + orthoCount - 1) - orthoStart;
                    if (localMin > localMax) continue;

                    Border bd = new()
                    {
                        Background = Visuals.Brush(palette.DeskmateBackdrop),
                        CornerRadius = new CornerRadius(11),
                        IsHitTestVisible = false,
                        Width = _seatW + pad * 2,
                        Height = (localMax - localMin + 1) * _seatH + (localMax - localMin) * Gap + pad * 2
                    };
                    Canvas.SetLeft(bd, gridLeft + vcol * (_seatW + Gap) - pad);
                    Canvas.SetTop(bd, gridTop + localMin * (_seatH + Gap) - pad);
                    _canvas.Children.Add(bd);
                }
            }
        }
    }
}
