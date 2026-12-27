using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.WinUI.Controls;
using ClassSeating.WinUI.Helpers;
using Microsoft.UI.Input;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace ClassSeating.WinUI.Pages
{
    public sealed partial class StudentsPage : UserControl, IPageLifecycle
    {
        private readonly AppState _state;
        private readonly DeferredRefreshGate _refreshGate = new();
        private bool _pendingClassChange;
        private bool _pendingSeatingChange;
        private bool _pendingSearchRefresh;
        private readonly IntPtr _hwnd;
        private readonly bool _ready;
        private List<Student> _filtered = [];
        private List<StudentRowData> _rows = [];
        private StudentRowRenderContext _renderContext;
        private readonly Dictionary<int, TextBlock> _sortArrows = [];
        private bool _suppressSelection;
        private bool _suppressSortRefresh;
        private bool _suppressFilters;
        private bool _sortAscending = true;
        private sealed class SortKey
        {
            public int Field;
            public bool Ascending;
        }
        private readonly List<SortKey> _secondarySort = [];
        private sealed class ListColumn
        {
            public string Key;
            public string Header;
            public GridLength Width;
            public double MinWidth;
            public int SortIndex;   // -1 表示该列不可排序
        }
        private List<ListColumn> _columns = [];
        private string _columnSignature;
        private double _tableMinWidth;
        private double _tableWidth;
        private bool _syncingScroll;
        private ScrollViewer _subscribedListScroll;
        private readonly Dictionary<string, bool> _columnOverrides = [];
        private readonly Dictionary<DependencyObject, string> _rosterBaseTips = [];

        private double _minHeight = double.NaN;
        private double _maxHeight = double.NaN;
        private double _minGrade = double.NaN;
        private double _maxVision = double.NaN;
        private NumberBox _numMinHeight;
        private NumberBox _numMaxHeight;
        private NumberBox _numMinGrade;
        private NumberBox _numMaxVision;
        private Flyout _advancedFlyout;
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _searchTimer;
        private const string AllGroups = "全部小组";
        private const string Ungrouped = "（未分组）";

        public StudentsPage(AppState state, IntPtr hwnd)
        {
            _state = state;
            _hwnd = hwnd;
            InitializeComponent();

            CboSort.Items.Add("按姓名");
            CboSort.Items.Add("按学号");
            CboSort.Items.Add("按小组");
            CboSort.Items.Add("按成绩");
            CboSort.Items.Add("按身高");
            CboSort.Items.Add("按视力");
            CboSort.Items.Add("按座位");
            CboSort.SelectedIndex = 0;

            CboGenderFilter.Items.Add("全部性别");
            CboGenderFilter.Items.Add("男生");
            CboGenderFilter.Items.Add("女生");
            CboGenderFilter.Items.Add("其他");
            CboGenderFilter.SelectedIndex = 0;

            CboSeatFilter.Items.Add("全部座位状态");
            CboSeatFilter.Items.Add("已入座");
            CboSeatFilter.Items.Add("未入座");
            CboSeatFilter.Items.Add("需前排");
            CboSeatFilter.Items.Add("班干部");
            CboSeatFilter.SelectedIndex = 0;

            CboGroupFilter.Items.Add(AllGroups);
            CboGroupFilter.SelectedIndex = 0;
            BuildAdvancedFilter();
            _columns = BuildColumns();
            _columnSignature = ColumnSignature(_columns);
            ApplyColumnLayout();
            BuildHeader();
            UpdateSortUi();

            ListStudents.KeyDown += ListStudents_KeyDown;
            ListStudents.RightTapped += ListStudents_RightTapped;
            ListStudents.Loaded += (_, _) =>
            {
                ScrollViewer scroll = GetListScrollViewer();
                if (scroll == null || ReferenceEquals(_subscribedListScroll, scroll)) return;
                _subscribedListScroll = scroll;
                scroll.HorizontalScrollMode = ScrollMode.Auto;
                scroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
                scroll.VerticalScrollMode = ScrollMode.Auto;
                scroll.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
                scroll.ViewChanged += (sender, _) =>
                {
                    UpdateListWidth();
                    SyncHorizontalScroll(((ScrollViewer)sender).HorizontalOffset);
                };
            };

            _ready = true;

            _state.ClassChanged += OnClassChanged;
            // 安排/交换座位只触发 SeatingChanged，学生列表的“座位”列需要同步刷新。
            _state.SeatingChanged += OnSeatingChanged;
            _state.ArrangingStateChanged += OnArrangingStateChanged;
            _searchTimer = DispatcherQueue.CreateTimer();
            _searchTimer.Interval = TimeSpan.FromMilliseconds(200);
            _searchTimer.IsRepeating = false;
            _searchTimer.Tick += (_, _) =>
            {
                _searchTimer.Stop();
                _pendingSearchRefresh = false;
                if (!_refreshGate.CanRefreshNow())
                {
                    _pendingSeatingChange = true;
                    return;
                }
                RefreshList();
            };
            RefreshList();
        }

        public sealed class StudentViewState
        {
            public string Search = "";
            public int GenderFilter;
            public int SeatFilter;
            public string GroupFilter = AllGroups;
            public int SortIndex;
            public bool SortAscending = true;
            public List<KeyValuePair<int, bool>> SecondarySort = [];
            public double MinHeight = double.NaN;
            public double MaxHeight = double.NaN;
            public double MinGrade = double.NaN;
            public double MaxVision = double.NaN;
            public Dictionary<string, bool> ColumnOverrides = [];
            public double VerticalOffset;
            public double HorizontalOffset;
        }

        public StudentViewState CaptureViewState()
        {
            ScrollViewer scroll = GetListScrollViewer();
            return new StudentViewState
            {
                Search = TxtSearch.Text ?? "",
                GenderFilter = Math.Max(0, CboGenderFilter.SelectedIndex),
                SeatFilter = Math.Max(0, CboSeatFilter.SelectedIndex),
                GroupFilter = CboGroupFilter.SelectedItem as string ?? AllGroups,
                SortIndex = Math.Max(0, CboSort.SelectedIndex),
                SortAscending = _sortAscending,
                SecondarySort = _secondarySort.Select(k => new KeyValuePair<int, bool>(k.Field, k.Ascending)).ToList(),
                MinHeight = _minHeight,
                MaxHeight = _maxHeight,
                MinGrade = _minGrade,
                MaxVision = _maxVision,
                ColumnOverrides = new Dictionary<string, bool>(_columnOverrides),
                VerticalOffset = scroll?.VerticalOffset ?? 0,
                HorizontalOffset = scroll?.HorizontalOffset ?? 0
            };
        }

        public void RestoreViewState(StudentViewState state)
        {
            _suppressFilters = true;
            _suppressSortRefresh = true;
            _searchTimer?.Stop();
            TxtSearch.Text = state?.Search ?? "";
            CboGenderFilter.SelectedIndex = Math.Max(0, Math.Min(CboGenderFilter.Items.Count - 1, state?.GenderFilter ?? 0));
            CboSeatFilter.SelectedIndex = Math.Max(0, Math.Min(CboSeatFilter.Items.Count - 1, state?.SeatFilter ?? 0));
            RefreshGroupFilter();
            string group = state?.GroupFilter ?? AllGroups;
            int groupIndex = CboGroupFilter.Items.IndexOf(group);
            CboGroupFilter.SelectedIndex = groupIndex >= 0 ? groupIndex : 0;
            CboSort.SelectedIndex = Math.Max(0, Math.Min(CboSort.Items.Count - 1, state?.SortIndex ?? 0));
            _sortAscending = state?.SortAscending ?? true;
            _secondarySort.Clear();
            if (state?.SecondarySort != null)
                foreach (KeyValuePair<int, bool> key in state.SecondarySort)
                    _secondarySort.Add(new SortKey { Field = key.Key, Ascending = key.Value });
            _minHeight = state?.MinHeight ?? double.NaN;
            _maxHeight = state?.MaxHeight ?? double.NaN;
            _minGrade = state?.MinGrade ?? double.NaN;
            _maxVision = state?.MaxVision ?? double.NaN;
            if (_numMinHeight != null) _numMinHeight.Value = _minHeight;
            if (_numMaxHeight != null) _numMaxHeight.Value = _maxHeight;
            if (_numMinGrade != null) _numMinGrade.Value = _minGrade;
            if (_numMaxVision != null) _numMaxVision.Value = _maxVision;
            _columnOverrides.Clear();
            if (state?.ColumnOverrides != null)
                foreach (KeyValuePair<string, bool> key in state.ColumnOverrides)
                    _columnOverrides[key.Key] = key.Value;
            _suppressFilters = false;
            _suppressSortRefresh = false;
            RefreshColumns();
            UpdateSortUi();
            RefreshList();
            double vertical = state?.VerticalOffset ?? 0;
            double horizontal = state?.HorizontalOffset ?? 0;
            DispatcherQueue.TryEnqueue(() =>
            {
                GetListScrollViewer()?.ChangeView(horizontal, vertical, null, true);
                ListScroll?.ChangeView(horizontal, null, null, true);
            });
        }

        public void ResetViewState()
        {
            RestoreViewState(new StudentViewState());
        }

        public void FocusSearch()
        {
            TxtSearch.Focus(FocusState.Programmatic);
            TxtSearch.SelectAll();
        }

        public Task EditSelectedForShortcut()
        {
            // 与按钮/右键菜单/列表 Enter 共用同一防重入与异常保护入口。
            return DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.EditStudent, EditSelectedAsync);
        }

        public Task DeleteSelectedForShortcut()
        {
            return DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteStudent, DeleteSelectedAsync);
        }

        private void BtnColumns_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout flyout = new();
            (string Key, string Header)[] builtIns =
            [
                ("#", "序号"), ("name", "姓名"), ("number", "学号"), ("gender", "性别"),
                ("height", "身高"), ("vision", "视力"), ("group", "小组"), ("leader", "干部"),
                ("grade", "成绩"), ("notes", "备注"), ("seat", "座位")
            ];
            foreach ((string key, string header) in builtIns)
            {
                string columnKey = key;
                ToggleMenuFlyoutItem item = new()
                {
                    Text = header,
                    IsChecked = _columns.Exists(c => c.Key == columnKey)
                };
                item.Click += (_, _) =>
                {
                    _columnOverrides[columnKey] = item.IsChecked;
                    RefreshColumns();
                    RefreshList();
                };
                flyout.Items.Add(item);
            }
            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem all = new() { Text = "显示全部信息列" };
            all.Click += (_, _) =>
            {
                foreach ((string key, _) in builtIns) _columnOverrides[key] = true;
                RefreshColumns();
                RefreshList();
                _state.RaiseStatus("已显示全部学生信息列，自定义属性列会自动加入");
            };
            flyout.Items.Add(all);
            MenuFlyoutItem reset = new() { Text = "恢复默认列" };
            reset.Click += (_, _) =>
            {
                _columnOverrides.Clear();
                RefreshColumns();
                RefreshList();
            };
            flyout.Items.Add(reset);
            List<string> customKeys = GetCustomPropertyKeys();
            if (customKeys.Count > 0)
            {
                flyout.Items.Add(new MenuFlyoutSeparator());
                MenuFlyoutItem custom = new()
                {
                    Text = "自定义属性（自动显示）：" + string.Join("、", customKeys.ToArray()),
                    IsEnabled = false
                };
                flyout.Items.Add(custom);
            }
            flyout.ShowAt(BtnColumns);
        }

        public void OnPageDeactivated()
        {
            _refreshGate.Deactivate();
            // 去抖计时器尚未触发就切走页面时，保留待刷新标记，回到本页再按当前搜索词补刷新。
            if (_searchTimer != null && _searchTimer.IsRunning)
            {
                _searchTimer.Stop();
                _pendingSearchRefresh = true;
            }
        }

        public void OnPageActivated()
        {
            bool gatePending = _refreshGate.Activate();
            bool searchPending = _pendingSearchRefresh;
            _pendingSearchRefresh = false;
            UpdateSelectionUi();
            if (!gatePending && !searchPending && !_pendingClassChange && !_pendingSeatingChange) return;
            if (_pendingClassChange)
            {
                _pendingClassChange = false;
                _pendingSeatingChange = false;
                if (_state.Class == null)
                {
                    RefreshList();
                }
                else
                {
                    RefreshGroupFilter();
                    RefreshColumns();
                    RefreshList();
                }
            }
            else if (_pendingSeatingChange || searchPending)
            {
                _pendingSeatingChange = false;
                if (_state.Class != null) RefreshColumns();
                RefreshList();
            }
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
            if (_state.Class == null)
            {
                RefreshList();
                return;
            }
            RefreshGroupFilter();
            RefreshColumns();
            RefreshList();
        }

        private void OnSeatingChanged()
        {
            if (!_ready) return;
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingSeatingChange = true;
                return;
            }
            // 设置页切换“学生属性显示”只触发 SeatingChanged；列签名变化时重建表头与列表。
            RefreshColumns();
            RefreshList();
        }

        private void OnArrangingStateChanged()
        {
            UpdateSelectionUi();
        }

        /// <summary>内置列按设置显示，自定义属性列自动加入当前班级。</summary>
        private List<ListColumn> BuildColumns()
        {
            AppSettings settings = _state.Settings;
            List<ListColumn> columns = [];
            AddBuiltInColumn(columns, NewColumn("#", "#", 40, 40, -1), true);
            AddBuiltInColumn(columns, NewColumn("name", "姓名", 160, 160, 0), true);
            AddBuiltInColumn(columns, NewColumn("number", "学号", 80, 80, 1), settings.ShowStudentNumber);
            AddBuiltInColumn(columns, NewColumn("gender", "性别", 50, 50, -1), settings.ShowGender);
            AddBuiltInColumn(columns, NewColumn("height", "身高", 70, 70, 4), settings.ShowHeight);
            AddBuiltInColumn(columns, NewColumn("vision", "视力", 80, 80, 5), settings.ShowVision);
            AddBuiltInColumn(columns, NewColumn("group", "小组", 80, 80, 2), settings.ShowGroup);
            AddBuiltInColumn(columns, NewColumn("leader", "干部", 50, 50, -1), settings.ShowLeader);
            AddBuiltInColumn(columns, NewColumn("grade", "成绩", 55, 55, 3), settings.ShowGrade);
            AddBuiltInColumn(columns, NewColumn("notes", "备注", 150, 110, -1), settings.ShowNotes);
            AddBuiltInColumn(columns, NewColumn("seat", "座位", 100, 100, 6), true);
            foreach (string key in GetCustomPropertyKeys())
                columns.Add(NewColumn("custom:" + key, key, 130, 100, -1));
            return columns;
        }

        private void AddBuiltInColumn(List<ListColumn> columns, ListColumn column, bool defaultVisible)
        {
            bool visible = _columnOverrides.TryGetValue(column.Key, out bool overridden)
                ? overridden : defaultVisible;
            if (visible) columns.Add(column);
        }

        private List<string> GetCustomPropertyKeys()
        {
            HashSet<string> keys = new(StringComparer.OrdinalIgnoreCase);
            if (_state.Class?.Students != null)
            {
                foreach (Student student in _state.Class.Students)
                {
                    if (student?.CustomProperties == null) continue;
                    foreach (string key in student.CustomProperties.Keys)
                        if (!string.IsNullOrWhiteSpace(key)) keys.Add(key.Trim());
                }
            }
            List<string> result = [.. keys];
            result.Sort(StringComparer.CurrentCultureIgnoreCase);
            return result;
        }

        private static string GetCustomPropertyValue(Student student, string key)
        {
            if (student?.CustomProperties == null || string.IsNullOrWhiteSpace(key)) return "";
            foreach (KeyValuePair<string, string> property in student.CustomProperties)
            {
                if (string.Equals((property.Key ?? "").Trim(), key.Trim(), StringComparison.OrdinalIgnoreCase))
                    return property.Value ?? "";
            }
            return "";
        }

        private void RefreshColumns()
        {
            List<ListColumn> columns = BuildColumns();
            string signature = ColumnSignature(columns);
            if (signature == _columnSignature) return;
            _columns = columns;
            _columnSignature = signature;
            ApplyColumnLayout();
            BuildHeader();
        }

        private static ListColumn NewColumn(string key, string header, double width,
            double minWidth, int sortIndex)
        {
            return NewColumn(key, header, new GridLength(width), minWidth, sortIndex);
        }

        private static ListColumn NewColumn(string key, string header, GridLength width,
            double minWidth, int sortIndex)
        {
            ListColumn column = new()
            {
                Key = key,
                Header = header,
                Width = width,
                MinWidth = minWidth,
                SortIndex = sortIndex
            };
            return column;
        }

        private static string ColumnSignature(List<ListColumn> columns)
        {
            StringBuilder sb = new();
            foreach (ListColumn column in columns) sb.Append(column.Key).Append('|');
            return sb.ToString();
        }

        private void ApplyColumnLayout()
        {
            if (HeaderGrid == null) return;
            _tableMinWidth = 0;
            foreach (ListColumn column in _columns)
                _tableMinWidth += column.Width.IsAbsolute || column.Width.IsAuto
                    ? Math.Max(column.Width.Value, column.MinWidth) : column.MinWidth;
            HeaderGrid.MinWidth = Math.Max(600, _tableMinWidth);
            UpdateListWidth();
        }

        private void ListScroll_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            UpdateListWidth();
        }

        /// <summary>列宽总和小于视口时把表格撑满，避免右侧留下一条空白。</summary>
        private void UpdateListWidth()
        {
            if (HeaderGrid == null || ListStudents == null) return;
            ScrollViewer list = GetListScrollViewer();
            double listViewport = list?.ViewportWidth ?? ListStudents.ActualWidth;
            double headerViewport = ListScroll?.ViewportWidth ?? listViewport;
            if (listViewport <= 0 && headerViewport <= 0) return;
            double rowWidth = Math.Max(_tableMinWidth, listViewport);
            double headerWidth = Math.Max(_tableMinWidth, headerViewport);
            if (_tableMinWidth > listViewport)
                headerWidth += Math.Max(0, headerViewport - listViewport);
            _tableWidth = rowWidth;
            if (double.IsNaN(HeaderGrid.Width) || Math.Abs(HeaderGrid.Width - headerWidth) > 0.5)
                HeaderGrid.Width = headerWidth;
            if (_renderContext != null) _renderContext.RowWidth = rowWidth;
        }

        private ScrollViewer GetListScrollViewer()
        {
            return FindDescendant<ScrollViewer>(ListStudents);
        }

        private static T FindDescendant<T>(DependencyObject root) where T : DependencyObject
        {
            if (root == null) return null;
            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child is T match) return match;
                T nested = FindDescendant<T>(child);
                if (nested != null) return nested;
            }
            return null;
        }

        private void SyncHorizontalScroll(double offset)
        {
            if (_syncingScroll) return;
            _syncingScroll = true;
            try
            {
                ScrollViewer list = GetListScrollViewer();
                if (list == null || ListScroll == null) return;
                double listMax = Math.Max(0, list.ExtentWidth - list.ViewportWidth);
                double headerMax = Math.Max(0, ListScroll.ExtentWidth - ListScroll.ViewportWidth);
                double target = Math.Max(0, Math.Min(offset, Math.Min(listMax, headerMax)));
                list.ChangeView(target, null, null, false);
                ListScroll.ChangeView(target, null, null, false);
                double actual = Math.Min(list.HorizontalOffset, ListScroll.HorizontalOffset);
                if (Math.Abs(list.HorizontalOffset - actual) > 0.5)
                    list.ChangeView(actual, null, null, false);
                if (Math.Abs(ListScroll.HorizontalOffset - actual) > 0.5)
                    ListScroll.ChangeView(actual, null, null, false);
            }
            finally { _syncingScroll = false; }
        }

        #region 列表

        private void RefreshList()
        {
            if (!_ready || _state.Class == null) return;
            double previousOffset = GetListScrollViewer()?.VerticalOffset ?? 0;

            StudentSeatMap seatMap = StudentSeatMap.FromClassroom(_state.Class.Classroom);
            string keyword = (TxtSearch.Text ?? "").Trim();
            string[] tokens = keyword.Length == 0 ? new string[0]
                : keyword.Split(new char[] { ' ', '\t', '\u3000' }, StringSplitOptions.RemoveEmptyEntries);
            int genderFilter = Math.Max(0, CboGenderFilter.SelectedIndex);
            int seatFilter = Math.Max(0, CboSeatFilter.SelectedIndex);
            string groupFilter = CboGroupFilter.SelectedItem as string;
            bool groupFiltered = !string.IsNullOrEmpty(groupFilter) && groupFilter != AllGroups;
            bool ungroupedOnly = groupFilter == Ungrouped;

            List<Student> list = [];
            foreach (Student s in _state.Class.Students)
            {
                if (tokens.Length > 0 && !MatchesKeywords(s, tokens)) continue;
                if (genderFilter == 1 && s.Gender != Gender.Male) continue;
                if (genderFilter == 2 && s.Gender != Gender.Female) continue;
                if (genderFilter == 3 && s.Gender != Gender.Other) continue;
                if (seatFilter == 1 && !seatMap.Contains(s.Id)) continue;
                if (seatFilter == 2 && seatMap.Contains(s.Id)) continue;
                if (seatFilter == 3 && !s.NeedsFrontRow) continue;
                if (seatFilter == 4 && !s.IsLeader) continue;
                if (!double.IsNaN(_minHeight) && (!s.HasHeight || s.Height < _minHeight)) continue;
                if (!double.IsNaN(_maxHeight) && (!s.HasHeight || s.Height > _maxHeight)) continue;
                if (!double.IsNaN(_minGrade) && (!s.HasGrade || s.Grade < _minGrade)) continue;
                if (!double.IsNaN(_maxVision) && (!s.HasVision || s.Vision > _maxVision)) continue;
                if (groupFiltered)
                {
                    string group = (s.Group ?? "").Trim();
                    if (ungroupedOnly)
                    {
                        if (group.Length > 0) continue;
                    }
                    else if (!string.Equals(group, groupFilter, StringComparison.CurrentCultureIgnoreCase))
                    {
                        continue;
                    }
                }
                list.Add(s);
            }

            List<SortKey> sortKeys = ActiveSortKeys();
            list.Sort((Student a, Student b) =>
            {
                foreach (SortKey key in sortKeys)
                {
                    int result = StudentSortHelper.CompareByField(key.Field, a, b, seatMap, key.Ascending);
                    if (result != 0) return result;
                }
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCulture);
            });
            _filtered = list;

            // 重建列表后恢复原来的选中项，避免自动保存/座位变化把选择清空。
            List<string> selectedIds = [];
            foreach (object obj in ListStudents.SelectedItems)
            {
                Student selectedStudent = StudentOf(obj);
                if (selectedStudent != null) selectedIds.Add(selectedStudent.Id);
            }

            List<StudentRowColumn> rowColumns = [];
            foreach (ListColumn column in _columns)
            {
                rowColumns.Add(new StudentRowColumn
                {
                    Key = column.Key,
                    Width = column.Width,
                    MinWidth = column.MinWidth
                });
            }
            StudentRowRenderContext context = new(
                rowColumns, Visuals.Palette(this), _tableWidth > 0 ? _tableWidth : 600);
            _renderContext = context;
            _rows = StudentRowProjection.BuildFromSeatMap(list, seatMap, context);

            _suppressSelection = true;
            ListStudents.SelectedItems.Clear();
            ListStudents.ItemsSource = _rows;
            if (selectedIds.Count > 0)
            {
                HashSet<string> keep = [.. selectedIds];
                foreach (StudentRowData row in _rows)
                {
                    if (row.Student != null && keep.Contains(row.Student.Id))
                        ListStudents.SelectedItems.Add(row);
                }
            }
            _suppressSelection = false;

            LblFilterSummary.Text = BuildFilterSummary(keyword, genderFilter, seatFilter, groupFiltered ? groupFilter : null)
                + AdvancedFilterSummary();
            bool advancedActive = AdvancedFilterActive();
            BtnClearFilters.IsEnabled = keyword.Length > 0 || genderFilter > 0 || seatFilter > 0 || groupFiltered || advancedActive;

            bool filtering = keyword.Length > 0 || genderFilter > 0 || seatFilter > 0 || groupFiltered || advancedActive;
            bool empty = list.Count == 0;
            ListEmptyState.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
            if (empty)
            {
                EmptyTitle.Text = WorkflowText.StudentsEmptyTitle(filtering);
                EmptyHint.Text = WorkflowText.StudentsEmptyHint(filtering);
                BtnEmptyAdd.Visibility = filtering ? Visibility.Collapsed : Visibility.Visible;
                BtnEmptyImport.Visibility = filtering ? Visibility.Collapsed : Visibility.Visible;
                BtnEmptyClearFilters.Visibility = filtering ? Visibility.Visible : Visibility.Collapsed;
            }
            UpdateSelectionUi();
            UpdateListWidth();
            DispatcherQueue.TryEnqueue(UpdateListWidth);
            if (previousOffset > 0.5)
                DispatcherQueue.TryEnqueue(() => { GetListScrollViewer()?.ChangeView(null, previousOffset, null, true); });
        }

        private string BuildFilterSummary(string keyword, int gender, int seat, string group)
        {
            List<string> parts = [];
            if (keyword.Length > 0) parts.Add("搜索“" + keyword + "”");
            if (gender == 1) parts.Add("男生");
            else if (gender == 2) parts.Add("女生");
            else if (gender == 3) parts.Add("其他");
            if (seat == 1) parts.Add("已入座");
            else if (seat == 2) parts.Add("未入座");
            else if (seat == 3) parts.Add("需前排");
            else if (seat == 4) parts.Add("班干部");
            if (group != null) parts.Add(group);
            if (parts.Count == 0) return "";
            return "筛选：" + string.Join(" · ", parts);
        }

        private void UpdateSelectionUi()
        {
            ClassGroup cls = _state.Class;
            if (cls == null)
            {
                BtnAdd.IsEnabled = false;
                BtnDeleteStudent.IsEnabled = false;
                BtnDeleteStudent.Content = "删除选中";
                MenuEditSelected.IsEnabled = false;
                MenuSetLeader.IsEnabled = false;
                MenuUnsetLeader.IsEnabled = false;
                MenuMoveGroup.IsEnabled = false;
                MenuCopy.IsEnabled = false;
                MenuCopyTransfer.IsEnabled = false;
                MenuBulkEdit.IsEnabled = false;
                MenuPaste.IsEnabled = false;
                MenuSelectAll.IsEnabled = false;
                MenuInvertSelection.IsEnabled = false;
                MenuClearSelection.IsEnabled = false;
                MenuImport.IsEnabled = false;
                BtnEmptyAdd.IsEnabled = false;
                BtnEmptyImport.IsEnabled = false;
                BtnEmptyClearFilters.IsEnabled = false;
                RefreshRosterTips();
                return;
            }
            int selected = ListStudents.SelectedItems.Count;
            bool canEdit = InteractionPolicy.CanEditDocument(true, _state.IsArranging, _state.IsPresentationMode);
            bool anyLeader = false;
            bool allLeaders = selected > 0;
            foreach (object obj in ListStudents.SelectedItems)
            {
                Student student = StudentOf(obj);
                if (student != null && student.IsLeader) anyLeader = true;
                else allLeaders = false;
            }
            bool hasRows = _filtered.Count > 0;
            bool allSelected = hasRows && selected >= _filtered.Count;
            BtnAdd.IsEnabled = canEdit;
            BtnDeleteStudent.IsEnabled = canEdit && selected > 0;
            BtnDeleteStudent.Content = selected > 1 ? "删除选中（" + selected + "）" : "删除选中";
            // 与 Enter/F2、双击一样编辑“当前行”：多选时不再灰掉，改由提示与结果状态说明只编辑其中一名。
            MenuEditSelected.IsEnabled = canEdit && selected > 0;
            // “设为/取消班干部”只在真的会改变至少一名学生时可用，避免菜单项看似可点却无效果。
            MenuSetLeader.IsEnabled = canEdit && selected > 0 && !allLeaders;
            MenuUnsetLeader.IsEnabled = canEdit && selected > 0 && anyLeader;
            MenuMoveGroup.IsEnabled = canEdit && selected > 0;
            MenuCopy.IsEnabled = selected > 0;
            MenuCopyTransfer.IsEnabled = canEdit && selected > 0;
            MenuBulkEdit.IsEnabled = canEdit && selected > 0;
            MenuPaste.IsEnabled = canEdit;
            MenuSelectAll.IsEnabled = hasRows && !allSelected;
            MenuInvertSelection.IsEnabled = hasRows;
            MenuClearSelection.IsEnabled = selected > 0;
            MenuImport.IsEnabled = canEdit;
            BtnEmptyAdd.IsEnabled = canEdit;
            BtnEmptyImport.IsEnabled = canEdit;
            BtnEmptyClearFilters.IsEnabled = true;
            RefreshRosterTips();
            LblCount.Text = string.Format("共 {0} 名学生 · 显示 {1} 名{2}",
                _state.Class.Students.Count, _filtered.Count,
                selected > 0 ? " · 已选 " + selected + " 名" : "");
        }

        /// <summary>
        /// 名单写操作入口的统一置灰原因：不可用（无班级/演示模式/排座中）时把原因追加到
        /// 每个入口的悬浮与读屏说明里，可编辑时恢复原说明。
        /// </summary>
        private void RefreshRosterTips()
        {
            RosterTip(BtnAdd, null);
            RosterTip(BtnDeleteStudent, null);
            RosterTip(MenuEditSelected, "编辑当前行的学生信息（多选时只编辑其中一名）");
            RosterTip(MenuSetLeader, "把选中的学生设为班干部");
            RosterTip(MenuUnsetLeader, "取消选中学生的班干部身份");
            RosterTip(MenuMoveGroup, "把选中的学生移动到指定小组");
            RosterTip(MenuCopy, "把选中的学生复制为文本或跨班粘贴");
            RosterTip(MenuCopyTransfer, "复制为跨班内容，可在其它班级“粘贴导入学生”");
            RosterTip(MenuBulkEdit, "一次修改多名学生的性别、身高、视力、成绩、小组或班干部");
            RosterTip(MenuPaste, "从剪贴板导入学生（Excel 名单或另一班级复制的内容）");
            RosterTip(MenuImport, null);
            RosterTip(BtnEmptyAdd, null);
            RosterTip(BtnEmptyImport, null);
        }

        private static Student StudentOf(object item)
        {
            return (item as StudentRowData)?.Student;
        }

        private List<Student> GetSelectedStudents()
        {
            List<Student> list = [];
            foreach (object obj in ListStudents.SelectedItems)
            {
                Student student = StudentOf(obj);
                if (student != null) list.Add(student);
            }
            return list;
        }

        private Student GetSelected()
        {
            return StudentOf(ListStudents.SelectedItem);
        }

        #endregion

        #region 操作

        private void TxtSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            BtnClearSearch.Visibility = string.IsNullOrEmpty(TxtSearch.Text)
                ? Visibility.Collapsed : Visibility.Visible;
            // 快速输入时合并刷新，避免每个字符都重建整张列表；视图状态恢复/清除筛选由调用方统一刷新。
            if (!_suppressFilters) _searchTimer?.Start();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = "";
            TxtSearch.Focus(FocusState.Programmatic);
        }

        private void ListStudents_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressSelection || !_ready) return;
            UpdateSelectionUi();
        }

        private void CboSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready) return;
            UpdateSortUi();
            if (_suppressSortRefresh) return;
            RefreshList();
        }

        private async void BtnAdd_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.AddStudent, AddStudentAsync);
        }

        private async Task AddStudentAsync()
        {
            if (!EnsureCanModifyStudents()) return;
            ClassGroup group = _state.Class;
            if (group == null) return;
            Student student = await StudentEditorDialog.ShowAsync(this.XamlRoot, new Student(), group.Students,
                (string reason) => _state.RaiseStatus("添加学生的编辑框未能打开：" + reason));
            if (student == null) return;
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus("班级已切换，本次添加已取消");
                return;
            }
            if (!_state.PushUndo(ClassAction.AddStudent)) return;
            group.Students.Add(student);
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshGroupFilter();
            RefreshList();
            _state.RaiseStatus("已添加学生：" + student.Name);
        }

        private async void BtnEdit_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.EditStudent, EditSelectedAsync);
        }

        private async void ListStudents_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.EditStudent, async () =>
            {
                // 双击列表空白处时 e.OriginalSource 不是行，不能沿用上一次选中的学生。
                ListViewItem item = Visuals.FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
                if (item == null) return;
                StudentRowData row = ListStudents.ItemFromContainer(item) as StudentRowData
                    ?? item.DataContext as StudentRowData;
                if (row?.Student == null) return;
                ListStudents.SelectedItem = row;
                await EditSelectedAsync();
            });
        }

        private void ListStudents_ContainerContentChanging(ListViewBase sender,
            ContainerContentChangingEventArgs args)
        {
            if (args.InRecycleQueue) return;
            if (args.ItemContainer is ListViewItem container && args.Item is StudentRowData row)
            {
                AutomationProperties.SetName(container, row.Student?.Name ?? "");
                AutomationProperties.SetHelpText(container, WorkflowText.StudentItemHelp);
            }
        }

        private bool EnsureCanModifyStudents()
        {
            // 拦截原因与按钮置灰提示同源（RosterEditFeedback），排座中一档额外说明可按 Esc 取消。
            string reason = RosterEditFeedback.StatusReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            if (reason.Length == 0) return true;
            _state.RaiseStatus(reason);
            return false;
        }

        /// <summary>
        /// 学生页操作按钮与菜单项的悬浮/读屏说明：原说明在前，不可用的原因追加在后面；
        /// 可编辑时保持原文案不动。基准说明第一次读取后缓存，避免反复刷新叠加。
        /// </summary>
        private void RosterTip(DependencyObject target, string baseTip)
        {
            if (target == null) return;
            if (!_rosterBaseTips.TryGetValue(target, out string stored))
            {
                stored = baseTip ?? ToolTipService.GetToolTip(target) as string ?? "";
                _rosterBaseTips[target] = stored;
            }
            MenuTip(target as FrameworkElement, stored);
        }

        /// <summary>编辑/删除对话框关闭并刷新列表后，把焦点还给选中行或学生列表，便于继续键盘操作。</summary>
        private void FocusListSelection()
        {
            try
            {
                if (ListStudents.SelectedItem is StudentRowData row
                    && ListStudents.ContainerFromItem(row) is ListViewItem container)
                {
                    container.Focus(FocusState.Programmatic);
                    return;
                }
                ListStudents.Focus(FocusState.Programmatic);
            }
            catch { }
        }

        private async Task EditSelectedAsync()
        {
            if (!EnsureCanModifyStudents()) return;
            ClassGroup group = _state.Class;
            Student student = GetSelected();
            // 多选时 Enter/F2/双击编辑的仍是“当前行”那一名，先把选中数量记下来用于结果说明。
            int selectedCount = ListStudents.SelectedItems.Count;
            if (student == null || group == null)
            {
                _state.RaiseStatus("请先选择一名学生");
                return;
            }
            // 编辑器在副本上校验，取消时不会改动原对象；保存成功后才记录撤销点。
            Student edited = await StudentEditorDialog.ShowAsync(this.XamlRoot, student, group.Students,
                (string reason) => _state.RaiseStatus("编辑学生的对话框未能打开：" + reason));
            if (edited == null)
            {
                FocusListSelection();
                return;
            }
            Student liveStudent = _state.ResolveLiveStudent(student);
            if (!ReferenceEquals(_state.Class, group) || liveStudent == null)
            {
                _state.RaiseStatus("班级或学生名单已变化，本次编辑已取消");
                return;
            }
            if (!StudentFieldCopier.EditableFieldsDiffer(edited, liveStudent))
            {
                _state.RaiseStatus("学生信息没有变化");
                FocusListSelection();
                return;
            }
            if (!_state.PushUndo(ClassAction.EditStudent)) return;
            StudentEditorDialog.CopyEditableFields(edited, liveStudent);
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshGroupFilter();
            RefreshList();
            FocusListSelection();
            _state.RaiseStatus(RosterEditFeedback.EditedSingleStatus(liveStudent.Name, selectedCount));
        }

        private async void BtnDeleteStudent_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteStudent, DeleteSelectedAsync);
        }

        private async Task DeleteSelectedAsync()
        {
            if (!EnsureCanModifyStudents()) return;
            ClassGroup group = _state.Class;
            if (group == null) return;
            List<Student> selected = GetSelectedStudents();
            if (selected.Count == 0)
            {
                _state.RaiseStatus("请先选择学生");
                return;
            }
            // 确认框要点明这次删除会牵连什么：占着几个座位、被几条规则点名、出现在几条快照里，
            // 只说“会从座位、规则和快照中移除”等于没说什么。
            string message = RosterEditFeedback.DeleteConfirm(group, selected);
            ConfirmResult confirm = await DialogHelper.ConfirmWithErrorAsync(this.XamlRoot, ClassAction.DeleteStudent,
                message, "删除", true);
            if (!string.IsNullOrEmpty(confirm.Error))
            {
                // 确认框没能显示≠用户取消：写明原因，焦点仍留在名单上便于再试。
                _state.RaiseStatus("确认框未能显示，未做修改：" + confirm.Error);
                FocusListSelection();
                return;
            }
            if (!confirm.Ok)
            {
                FocusListSelection();
                return;
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus("班级已切换，本次删除已取消");
                return;
            }
            // 确认框期间可能发生撤销/重做：按 Id 解析当前名单中的活学生，
            // 只删除仍然存在的对象并按实际删除人数反馈。
            List<Student> liveSelected = [];
            HashSet<string> liveIds = new(StringComparer.Ordinal);
            foreach (Student oldStudent in selected)
            {
                Student liveStudent = _state.ResolveLiveStudent(oldStudent);
                if (liveStudent != null && liveIds.Add(liveStudent.Id)) liveSelected.Add(liveStudent);
            }
            if (liveSelected.Count == 0)
            {
                _state.RaiseStatus("选中的学生已不存在，本次删除已取消");
                RefreshList();
                FocusListSelection();
                return;
            }
            selected = liveSelected;

            HashSet<string> ids = [];
            foreach (Student student in selected) ids.Add(student.Id);
            // 先按改动前的名单统计影响面，删除完成后照这份数据回述结果，避免事后无从对照。
            RosterDeleteImpact impact = RosterEditFeedback.AnalyzeDelete(group, ids);

            if (!_state.PushUndo(ClassAction.DeleteStudent)) return;
            Classroom room = group.Classroom;
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                    if (room.Seats[r, c].Student != null && ids.Contains(room.Seats[r, c].Student.Id))
                        room.Seats[r, c].Student = null;

            group.Students.RemoveAll((Student s) => { return ids.Contains(s.Id); });
            // 同步清理规则里对这些学生的引用，否则规则会变成“作用对象为空”的静默永真规则。
            List<SeatingRule> emptyRules = [];
            foreach (SeatingRule rule in group.Rules)
            {
                if (rule == null) continue;
                bool touched = false;
                if (rule.StudentIds != null)
                {
                    foreach (string id in rule.StudentIds)
                    {
                        if (ids.Contains(id)) { touched = true; break; }
                    }
                    rule.StudentIds.RemoveAll((string id) => { return ids.Contains(id); });
                }
                if (touched && !rule.IsComposite && rule.StudentSelector == StudentSelectorType.Individual
                    && (rule.StudentIds == null || rule.StudentIds.Count == 0))
                    emptyRules.Add(rule);
            }
            // “指定学生”规则删空后已无任何作用对象，直接移除并清理其它规则对它们的组合引用。
            if (emptyRules.Count > 0)
            {
                HashSet<string> removedRuleIds = [];
                foreach (SeatingRule rule in emptyRules)
                {
                    group.Rules.Remove(rule);
                    if (!string.IsNullOrEmpty(rule.Id)) removedRuleIds.Add(rule.Id);
                }
                foreach (SeatingRule rule in group.Rules)
                {
                    if (rule != null && rule.ChildRuleIds != null && removedRuleIds.Count > 0)
                        rule.ChildRuleIds.RemoveAll(id => removedRuleIds.Contains(id));
                }
            }
            // 同步清理快照里的座位记录，避免恢复快照时出现“幽灵学生”。
            // 快照按写时复制共享于撤销栈，必须替换为新副本，不能原地改旧历史对象。
            for (int i = 0; i < group.Snapshots.Count; i++)
            {
                SeatingSnapshot snap = group.Snapshots[i];
                if (snap == null || snap.Assignments == null) continue;
                bool touched = false;
                foreach (StudentSeatPair pair in snap.Assignments)
                {
                    if (pair != null && ids.Contains(pair.StudentId)) { touched = true; break; }
                }
                if (!touched) continue;
                SeatingSnapshot copy = AppState.CloneSnapshot(snap);
                copy.Assignments.RemoveAll((StudentSeatPair p) => p == null || ids.Contains(p.StudentId));
                group.Snapshots[i] = copy;
            }
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshGroupFilter();
            RefreshList();
            FocusListSelection();
            _state.RaiseStatus(RosterEditFeedback.DeletedStatus(selected.Count == 1 ? selected[0].Name : "",
                selected.Count, impact));
        }

        private async void BtnExport_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunSafeAsync(this.XamlRoot, "导出学生名单", ExportStudentsAsync);
        }

        /// <summary>名单 CSV 导出：对话框与写文件都是同步 Win32 调用，统一走状态栏提示，因此不再需要 await。</summary>
        private Task ExportStudentsAsync()
        {
            if (_state.Class == null || _state.Class.Classroom == null)
            {
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return Task.CompletedTask;
            }
            string dir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                _state.FilePath, AppSettings.GetDefaultDataDirectory());
            string name = ExportFileNames.Sanitize(_state.Class.Name) + "学生名单.csv";
            FileDialogResult picked = FileDialogHelper.SaveTextFile(_hwnd, dir, name,
                "CSV 文件 (*.csv)\0*.csv\0所有文件 (*.*)\0*.*\0\0", "csv");
            if (!picked.Ok)
            {
                // 与座位表 CSV、PNG 导出同口径：对话框出错走状态栏提示，用户取消不打扰。
                if (!picked.Canceled) _state.RaiseStatus("打开导出对话框失败：" + picked.Error);
                return Task.CompletedTask;
            }
            string path = picked.Path;

            StudentSeatMap seatMap = StudentSeatMap.FromClassroom(_state.Class.Classroom);

            StringBuilder sb = new();
            // 导出列与学生列表当前可见列一致（含表头），隐藏的属性列不会写入 CSV。
            for (int i = 0; i < _columns.Count; i++)
            {
                if (i > 0) sb.Append(',');
                ListColumn column = _columns[i];
                // 表头不能以 # 开头：导入端把 # 行当注释，会导致导出文件再次导入时丢失列映射。
                sb.Append(ClipboardText.CsvField(column.Key == "height" ? "身高(cm)"
                    : column.Key == "#" ? "序号" : column.Header));
            }
            sb.AppendLine();
            // 与界面“显示 M 名”保持一致：按当前筛选与排序结果导出，而不是忽略筛选导出全班。
            List<Student> exported = [.. _filtered];
            int index = 0;
            foreach (Student s in exported)
            {
                index++;
                string seat = seatMap.GetText(s.Id);
                for (int i = 0; i < _columns.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(ClipboardText.CsvField(CsvCell(_columns[i], index, s, seat)));
                }
                sb.AppendLine();
            }

            try
            {
                // 用户导出文件不生成 .bak 副本，并统一走原子写入避免中途截断。
                AtomicFile.WriteAllText(path, sb.ToString(), new UTF8Encoding(true), createBackup: false);
                _state.RaiseStatus("已导出学生名单（当前筛选/排序 " + exported.Count + " 名）：" + path);
            }
            catch (Exception ex)
            {
                CrashLog.Note("StudentExport", ex.ToString());
                _state.RaiseStatus("导出失败：" + UserErrorText.Describe(ex, "导出学生名单", path));
            }
            return Task.CompletedTask;
        }

        private static string CsvCell(ListColumn column, int index, Student s, string seat)
        {
            string key = column.Key;
            if (key.StartsWith("custom:", StringComparison.Ordinal))
            {
                string propertyKey = key[7..];
                return GetCustomPropertyValue(s, propertyKey);
            }
            return key switch
            {
                "#" => index.ToString(),
                "name" => s.Name ?? "",
                "number" => s.StudentNumber ?? "",
                "gender" => s.HasGender ? Visuals.GenderText(s.Gender) : "",
                "height" => s.HasHeight ? s.Height.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                "vision" => s.VisionText,
                "group" => s.Group ?? "",
                "leader" => RosterText.LeaderText(s.IsLeader),
                "grade" => s.GradeText,
                "notes" => s.Notes ?? "",
                "seat" => seat,
                _ => "",
            };
        }

        private async void BtnImport_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "导入名单", ImportFileAsync);
        }

        private async Task ImportFileAsync()
        {
            if (!EnsureCanModifyStudents()) return;
            string importDir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                _state.FilePath, AppSettings.GetDefaultDataDirectory());
            FileDialogResult picked = FileDialogHelper.OpenTextFile(_hwnd, importDir,
                "名单文件 (*.txt;*.csv;*.tsv)\0*.txt;*.csv;*.tsv\0所有文件 (*.*)\0*.*\0\0");
            if (!picked.Ok)
            {
                if (!picked.Canceled)
                    await DialogHelper.ShowMessageAsync(this.XamlRoot, "导入失败", "打开文件对话框失败：" + picked.Error);
                return;
            }
            string path = picked.Path;

            List<StudentImportRow> rows;
            try
            {
                rows = StudentImportParser.ParseFile(path);
            }
            catch (Exception ex)
            {
                CrashLog.Note("StudentImport", ex.ToString());
                await DialogHelper.ShowMessageAsync(this.XamlRoot, "导入失败",
                    UserErrorText.Describe(ex, "读取名单文件", path));
                return;
            }
            if (rows.Count == 0)
            {
                await DialogHelper.ShowMessageAsync(this.XamlRoot, "导入名单",
                    "没有读到有效学生。请检查格式：姓名,性别,身高,视力,小组,学号（也支持 Tab 分隔与表头）。");
                return;
            }
            await ImportRowsAsync(rows);
        }

        /// <summary>统一导入入口：先预览冲突策略，再一次性应用（单次撤销）。</summary>
        private async Task ImportRowsAsync(List<StudentImportRow> rows)
        {
            if (rows == null || rows.Count == 0)
            {
                _state.RaiseStatus("没有可导入的数据");
                return;
            }
            if (!EnsureCanModifyStudents()) return;
            ClassGroup group = _state.Class;
            if (group == null)
            {
                _state.RaiseStatus("没有可导入的数据");
                return;
            }
            long revisionAtStart = _state.Revision;
            StudentImportPlan plan = await ImportPreviewDialog.ShowAsync(this.XamlRoot, rows, group.Students,
                (string reason) => _state.RaiseStatus("导入预览框未能打开：" + reason));
            if (plan == null) return;
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus("班级已切换，本次导入已取消");
                return;
            }
            // 冲突计划基于打开预览时的名单构建；若期间发生撤销/重做或名单修改，
            // 冲突判定与改名结果都可能失效，取消本次导入以避免覆盖错人。
            if (_state.Revision != revisionAtStart)
            {
                _state.RaiseStatus("学生名单已变化，请重新导入");
                RefreshList();
                return;
            }
            if (plan.AddedCount == 0 && plan.OverwrittenCount == 0)
            {
                _state.RaiseStatus("没有需要导入的学生");
                return;
            }
            int added = plan.AddedCount;
            int overwritten = plan.OverwrittenCount;
            int skipped = plan.SkippedCount;
            if (!_state.PushUndo(ClassAction.ImportStudents)) return;
            StudentImportPlanner.Apply(plan, group.Students);
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshGroupFilter();
            RefreshList();
            // 预览里说明过的“跳过/无法导入”行数在结果里同样出现，否则用户只能自己发现人数对不上。
            _state.RaiseStatus("导入完成：新增 " + added + " 人"
                + (overwritten > 0 ? "，覆盖 " + overwritten + " 人" : "")
                + (skipped > 0 ? "，跳过 " + skipped + " 行" : ""));
        }

        private async Task BulkEditSelectedAsync()
        {
            // 与添加/编辑/删除一致：菜单打开后到点击之间可能已进入排座或演示模式，动作前再确认一次。
            if (!EnsureCanModifyStudents()) return;
            ClassGroup group = _state.Class;
            List<Student> selected = GetSelectedStudents();
            if (selected.Count == 0 || group == null)
            {
                _state.RaiseStatus("请先选择要修改的学生");
                return;
            }
            BulkEditValues values = await BulkEditDialog.ShowAsync(this.XamlRoot, selected.Count,
                (string reason) => _state.RaiseStatus("批量修改框未能打开：" + reason));
            if (values == null) return;
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus("班级已切换，本次批量修改已取消");
                return;
            }
            // 按学生 Id 取回当前活跃对象（撤销/重做后旧列表已被替换），避免改到脱钩副本。
            List<Student> live = [];
            HashSet<string> liveIds = new(StringComparer.Ordinal);
            foreach (Student selectedStudent in selected)
            {
                Student liveStudent = _state.ResolveLiveStudent(selectedStudent);
                if (liveStudent == null || !liveIds.Add(liveStudent.Id)) continue;
                live.Add(liveStudent);
            }
            if (live.Count == 0)
            {
                _state.RaiseStatus("选中的学生已不存在，本次批量修改已取消");
                return;
            }
            bool anyChange = false;
            foreach (Student student in live)
            {
                if (values.WouldChange(student))
                {
                    anyChange = true;
                    break;
                }
            }
            if (!anyChange)
            {
                _state.RaiseStatus("所选学生的字段与要修改的值相同，无需修改");
                return;
            }
            if (!_state.PushUndo(ClassAction.BulkEditStudents)) return;
            int changed = 0;
            foreach (Student student in live)
                if (values.Apply(student)) changed++;
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshGroupFilter();
            RefreshList();
            // 只报真正被改动的人数，并说明“已不存在”和“原本就是这个值”的部分。
            _state.RaiseStatus(RosterEditFeedback.BulkEditStatus(selected.Count, live.Count, changed));
        }

        #endregion

        #region 表头排序 / 筛选

        private static bool MatchesKeywords(Student s, string[] tokens)
        {
            foreach (string token in tokens)
            {
                if ((s.Name ?? "").IndexOf(token, StringComparison.CurrentCultureIgnoreCase) >= 0) continue;
                if ((s.StudentNumber ?? "").IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if ((s.Group ?? "").IndexOf(token, StringComparison.CurrentCultureIgnoreCase) >= 0) continue;
                if ((s.Notes ?? "").IndexOf(token, StringComparison.CurrentCultureIgnoreCase) >= 0) continue;
                if ((s.VisionText ?? "").IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0) continue;
                if (s.CustomProperties != null)
                {
                    bool matched = false;
                    foreach (KeyValuePair<string, string> property in s.CustomProperties)
                    {
                        if ((property.Key ?? "").IndexOf(token, StringComparison.CurrentCultureIgnoreCase) >= 0
                            || (property.Value ?? "").IndexOf(token, StringComparison.CurrentCultureIgnoreCase) >= 0)
                        {
                            matched = true;
                            break;
                        }
                    }
                    if (matched) continue;
                }
                return false;
            }
            return true;
        }

        private List<SortKey> ActiveSortKeys()
        {
            List<SortKey> keys =
            [
                new SortKey
                {
                    Field = Math.Max(0, CboSort.SelectedIndex),
                    Ascending = _sortAscending
                },
            ];
            foreach (SortKey key in _secondarySort)
            {
                if (key.Field == keys[0].Field) continue;
                keys.Add(key);
                if (keys.Count >= 3) break;
            }
            return keys;
        }

        private bool AdvancedFilterActive()
        {
            return !double.IsNaN(_minHeight) || !double.IsNaN(_maxHeight)
                || !double.IsNaN(_minGrade) || !double.IsNaN(_maxVision);
        }

        private string AdvancedFilterSummary()
        {
            string text = "";
            if (!double.IsNaN(_minHeight)) text += " · 身高≥" + _minHeight + "cm";
            if (!double.IsNaN(_maxHeight)) text += " · 身高≤" + _maxHeight + "cm";
            if (!double.IsNaN(_minGrade)) text += " · 成绩≥" + _minGrade;
            if (!double.IsNaN(_maxVision)) text += " · 视力≤" + _maxVision.ToString("0.0", CultureInfo.InvariantCulture);
            return text;
        }

        private void BuildAdvancedFilter()
        {
            StackPanel panel = new() { Spacing = 10, MinWidth = 280 };

            TextBlock hint = new()
            {
                Text = "填写区间后立即生效，留空表示不限；多个条件同时满足。",
                Style = Application.Current.Resources["QuietTextStyle"] as Style,
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(hint);

            Grid ranges = new() { ColumnSpacing = 10, RowSpacing = 8 };
            ranges.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ranges.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            ranges.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            ranges.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _numMinHeight = MakeRangeBox("身高下限（cm）", 0, 250, 1);
            _numMaxHeight = MakeRangeBox("身高上限（cm）", 0, 250, 1);
            _numMinGrade = MakeRangeBox("成绩下限", 0, 100, 1);
            _numMaxVision = MakeRangeBox("视力上限", 0, 5.3, 0.1);
            Grid.SetRow(_numMinHeight, 0); Grid.SetColumn(_numMinHeight, 0);
            Grid.SetRow(_numMaxHeight, 0); Grid.SetColumn(_numMaxHeight, 1);
            Grid.SetRow(_numMinGrade, 1); Grid.SetColumn(_numMinGrade, 0);
            Grid.SetRow(_numMaxVision, 1); Grid.SetColumn(_numMaxVision, 1);
            ranges.Children.Add(_numMinHeight);
            ranges.Children.Add(_numMaxHeight);
            ranges.Children.Add(_numMinGrade);
            ranges.Children.Add(_numMaxVision);
            panel.Children.Add(ranges);

            TextBlock presetTitle = new()
            {
                Text = "常用预设（设置上方筛选框）",
                Style = Application.Current.Resources["QuietTextStyle"] as Style
            };
            panel.Children.Add(presetTitle);

            StackPanel presets = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
            presets.Children.Add(MakePresetButton("未入座", 2));
            presets.Children.Add(MakePresetButton("视力需关照", 3));
            presets.Children.Add(MakePresetButton("班干部", 4));
            panel.Children.Add(presets);

            Button clear = new()
            {
                Content = "清除区间条件",
                Style = Application.Current.Resources["QuietButtonStyle"] as Style
            };
            clear.Click += (_, _) => { ClearAdvancedFilter(); };
            panel.Children.Add(clear);

            _advancedFlyout = new Flyout
            {
                Content = panel
            };
            BtnAdvancedFilter.Flyout = _advancedFlyout;
        }

        private NumberBox MakeRangeBox(string header, double min, double max, double smallChange)
        {
            NumberBox box = new()
            {
                Header = header,
                Minimum = min,
                Maximum = max,
                SmallChange = smallChange,
                SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                Value = double.NaN
            };
            box.ValueChanged += (_, _) =>
            {
                if (!_ready || _suppressFilters) return;
                _minHeight = _numMinHeight.Value;
                _maxHeight = _numMaxHeight.Value;
                _minGrade = _numMinGrade.Value;
                _maxVision = _numMaxVision.Value;
                RefreshList();
            };
            return box;
        }

        private Button MakePresetButton(string text, int seatFilterIndex)
        {
            Button button = new()
            {
                Content = text,
                Style = Application.Current.Resources["QuietButtonStyle"] as Style
            };
            button.Click += (_, _) =>
            {
                _suppressFilters = true;
                CboSeatFilter.SelectedIndex = seatFilterIndex;
                _suppressFilters = false;
                RefreshList();
            };
            return button;
        }

        private void ClearAdvancedFilter()
        {
            _suppressFilters = true;
            _numMinHeight?.Value = double.NaN;
            _numMaxHeight?.Value = double.NaN;
            _numMinGrade?.Value = double.NaN;
            _numMaxVision?.Value = double.NaN;
            _minHeight = double.NaN;
            _maxHeight = double.NaN;
            _minGrade = double.NaN;
            _maxVision = double.NaN;
            _suppressFilters = false;
            RefreshList();
        }

        private void BtnAdvancedFilter_Click(object sender, RoutedEventArgs e)
        {
            BtnAdvancedFilter.Flyout?.ShowAt(BtnAdvancedFilter);
        }

        private void BtnHighlight_Click(object sender, RoutedEventArgs e)
        {
            if (_filtered.Count == 0)
            {
                _state.RaiseStatus("当前没有可高亮的学生，请先调整筛选条件");
                return;
            }
            HashSet<string> current = _state.HighlightStudentIds;
            bool same = current != null && current.Count == _filtered.Count;
            if (same)
            {
                foreach (Student s in _filtered)
                {
                    if (!current.Contains(s.Id)) { same = false; break; }
                }
            }
            if (same)
            {
                _state.SetHighlight(null);
                _state.RaiseStatus("已取消座位图高亮");
                return;
            }
            List<string> ids = [];
            foreach (Student s in _filtered) ids.Add(s.Id);
            _state.SetHighlight(ids);
            _state.RaiseStatus("已在座位图中高亮 " + ids.Count + " 名学生（再次点击取消）");
        }

        private void BuildHeader()
        {
            HeaderGrid.Children.Clear();
            HeaderGrid.ColumnDefinitions.Clear();
            _sortArrows.Clear();
            for (int i = 0; i < _columns.Count; i++)
            {
                ListColumn column = _columns[i];
                HeaderGrid.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = column.Width,
                    MinWidth = column.MinWidth
                });
                AddHeaderCell(i, column.Header, column.SortIndex);
            }
        }

        private void AddHeaderCell(int column, string text, int sortIndex)
        {
            TextBlock label = new()
            {
                Text = text,
                Style = Application.Current.Resources["TableHeaderTextStyle"] as Style,
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };

            if (sortIndex < 0)
            {
                Grid.SetColumn(label, column);
                HeaderGrid.Children.Add(label);
                return;
            }

            TextBlock arrow = new()
            {
                Text = "",
                FontSize = 9,
                Margin = new Thickness(2, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush
            };
            _sortArrows[sortIndex] = arrow;

            StackPanel content = new() { Orientation = Orientation.Horizontal };
            content.Children.Add(label);
            content.Children.Add(arrow);

            Button button = new()
            {
                Content = content,
                Tag = sortIndex,
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(0, 0, 0, 0)),
                BorderThickness = new Thickness(0),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center
            };
            button.Click += Header_Click;
            string headerTip = "点击按“" + text + "”排序；Shift+点击可追加为次要排序键";
            ToolTipService.SetToolTip(button, headerTip);
            AutomationProperties.SetName(button, WorkflowText.SortHeaderName(text));
            AutomationProperties.SetHelpText(button, headerTip);
            Grid.SetColumn(button, column);
            HeaderGrid.Children.Add(button);
        }

        private void Header_Click(object sender, RoutedEventArgs e)
        {
            Button button = sender as Button;
            if (button == null) return;
            int sort = (int)button.Tag;

            if (IsShiftPressed())
            {
                if (CboSort.SelectedIndex == sort)
                {
                    _sortAscending = !_sortAscending;
                }
                else
                {
                    SortKey existing = _secondarySort.Find(k => k.Field == sort);
                    if (existing != null)
                    {
                        existing.Ascending = !existing.Ascending;
                    }
                    else
                    {
                        _secondarySort.Add(new SortKey { Field = sort, Ascending = DefaultSortAscending(sort) });
                        if (_secondarySort.Count > 2) _secondarySort.RemoveAt(0);
                    }
                }
                UpdateSortUi();
                RefreshList();
                _state.RaiseStatus("已追加次要排序键（Shift+单击可再切换方向）");
                return;
            }

            _secondarySort.Clear();
            if (CboSort.SelectedIndex == sort)
            {
                _sortAscending = !_sortAscending;
            }
            else
            {
                _suppressSortRefresh = true;
                CboSort.SelectedIndex = sort;
                _suppressSortRefresh = false;
                _sortAscending = DefaultSortAscending(sort);
            }
            UpdateSortUi();
            RefreshList();
        }

        private static bool IsShiftPressed()
        {
            try
            {
                return InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Shift)
                    .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
            }
            catch
            {
                return false;
            }
        }

        private static bool DefaultSortAscending(int sort)
        {
            // 成绩、身高默认从高到低，其余默认升序。
            return sort != 3 && sort != 4;
        }

        private void BtnSortDir_Click(object sender, RoutedEventArgs e)
        {
            _sortAscending = !_sortAscending;
            UpdateSortUi();
            RefreshList();
            _state.RaiseStatus("排序方向：" + (_sortAscending ? "升序" : "降序"));
        }

        private void UpdateSortUi()
        {
            BtnSortDir.Content = _sortAscending ? "↑ 升序" : "↓ 降序";
            AutomationProperties.SetName(BtnSortDir, WorkflowText.StudentSortDirectionName(_sortAscending));
            int current = CboSort.SelectedIndex;
            foreach (KeyValuePair<int, TextBlock> pair in _sortArrows)
                pair.Value.Text = pair.Key == current ? (_sortAscending ? "↑" : "↓") : "";
            for (int i = 0; i < _secondarySort.Count; i++)
            {
                SortKey key = _secondarySort[i];
                if (key.Field == current) continue;
                if (!_sortArrows.TryGetValue(key.Field, out TextBlock arrow)) continue;
                string mark = i == 0 ? "②" : "③";
                arrow.Text = mark + (key.Ascending ? "↑" : "↓");
            }
        }

        private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _suppressFilters) return;
            RefreshList();
        }

        private void BtnClearFilters_Click(object sender, RoutedEventArgs e)
        {
            if (!BtnClearFilters.IsEnabled) return;
            _suppressFilters = true;
            TxtSearch.Text = "";
            CboGenderFilter.SelectedIndex = 0;
            CboSeatFilter.SelectedIndex = 0;
            CboGroupFilter.SelectedIndex = 0;
            _numMinHeight?.Value = double.NaN;
            _numMaxHeight?.Value = double.NaN;
            _numMinGrade?.Value = double.NaN;
            _numMaxVision?.Value = double.NaN;
            _minHeight = double.NaN;
            _maxHeight = double.NaN;
            _minGrade = double.NaN;
            _maxVision = double.NaN;
            // 排序（含表头叠加的次要排序键）不属于筛选条件：与按钮“清空搜索与所有筛选条件”同口径，清除筛选不改排序。
            _suppressFilters = false;
            UpdateSortUi();
            RefreshList();
            _state.RaiseStatus("已清除搜索与筛选条件");
        }

        private List<string> GetGroups()
        {
            List<string> groups = [];
            HashSet<string> seen = new(StringComparer.CurrentCultureIgnoreCase);
            foreach (Student s in _state.Class.Students)
            {
                string group = (s.Group ?? "").Trim();
                if (group.Length == 0 || !seen.Add(group)) continue;
                groups.Add(group);
            }
            groups.Sort(StringComparer.CurrentCulture);
            return groups;
        }

        private void RefreshGroupFilter()
        {
            if (!_ready || _state.Class == null) return;
            string selected = CboGroupFilter.SelectedItem as string;
            bool wasAll = string.IsNullOrEmpty(selected) || selected == AllGroups;
            bool hasUngrouped = false;
            foreach (Student s in _state.Class.Students)
                if (string.IsNullOrWhiteSpace(s.Group)) { hasUngrouped = true; break; }

            _suppressFilters = true;
            CboGroupFilter.Items.Clear();
            CboGroupFilter.Items.Add(AllGroups);
            foreach (string group in GetGroups()) CboGroupFilter.Items.Add(group);
            if (hasUngrouped) CboGroupFilter.Items.Add(Ungrouped);

            int index = 0;
            if (!wasAll)
            {
                int found = CboGroupFilter.Items.IndexOf(selected);
                if (found >= 0) index = found;
            }
            CboGroupFilter.SelectedIndex = index;
            _suppressFilters = false;
        }

        #endregion

        #region 右键菜单 / 批量操作

        private void ListStudents_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!_ready) return;
            if (KeyboardAccess.IsContextMenuKey(e))
            {
                e.Handled = true;
                if (ListStudents.SelectedItem is StudentRowData selected
                    && ListStudents.ContainerFromItem(selected) is ListViewItem selectedItem)
                {
                    ShowStudentMenu(selectedItem,
                        new Windows.Foundation.Point(8, Math.Max(8, selectedItem.ActualHeight / 2)));
                }
                else
                {
                    ShowEmptyAreaMenu(new Windows.Foundation.Point(8, 8));
                }
                return;
            }
            if (e.Key == VirtualKey.Delete)
            {
                e.Handled = true;
                _ = DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteStudent, DeleteSelectedAsync);
            }
            else if (e.Key == VirtualKey.Enter)
            {
                e.Handled = true;
                _ = DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.EditStudent, EditSelectedAsync);
            }
            else if (e.Key == VirtualKey.A && IsControlDown())
            {
                e.Handled = true;
                ListStudents.SelectAll();
                UpdateSelectionUi();
            }
        }

        private static bool IsControlDown()
        {
            return InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control)
                .HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        }

        private void ListStudents_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (!_ready) return;
            ListViewItem item = Visuals.FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
            if (item == null)
            {
                e.Handled = true;
                ShowEmptyAreaMenu(e.GetPosition(ListStudents));
                return;
            }
            StudentRowData row = ListStudents.ItemFromContainer(item) as StudentRowData
                ?? item.DataContext as StudentRowData;
            if (row?.Student == null) return;
            e.Handled = true;
            if (!item.IsSelected)
            {
                ListStudents.SelectedItems.Clear();
                ListStudents.SelectedItem = row;
            }
            UpdateSelectionUi();
            ShowStudentMenu(item, e.GetPosition(item));
        }

        private void ShowStudentMenu(ListViewItem item, Windows.Foundation.Point position)
        {
            List<Student> selected = GetSelectedStudents();
            if (selected.Count == 0) return;
            bool single = selected.Count == 1;
            bool canEdit = InteractionPolicy.CanEditDocument(_state.Class != null,
                _state.IsArranging, _state.IsPresentationMode);
            bool allLeaders = true;
            foreach (Student s in selected)
                if (!s.IsLeader) { allLeaders = false; break; }

            MenuFlyout flyout = new();

            MenuFlyoutItem edit = new()
            {
                Text = "编辑…",
                // 与 Enter/F2、双击同口径：始终编辑当前行，多选不再灰掉入口。
                IsEnabled = canEdit,
                KeyboardAcceleratorTextOverride = "F2"
            };
            // 置灰原因与工具栏、状态栏同一口径，避免“灰着但不知道为什么”。
            MenuTip(edit, single ? "编辑这名学生的信息"
                : "只编辑当前行的那一名学生；批量改字段请用“批量修改选中学生…”");
            edit.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.EditStudent, EditSelectedAsync);
            };
            flyout.Items.Add(edit);

            MenuFlyoutItem leaders = new()
            {
                Text = allLeaders ? "取消班干部" : "设为班干部",
                IsEnabled = canEdit
            };
            MenuTip(leaders, allLeaders ? "取消选中学生的班干部身份" : "把选中的学生设为班干部");
            leaders.Click += (_, _) => { ApplyLeader(!allLeaders); };
            flyout.Items.Add(leaders);

            MenuFlyoutSubItem move = new()
            {
                Text = single ? "移动到小组" : "批量移动到小组",
                IsEnabled = canEdit
            };
            MenuTip(move, "把选中的学生移动到指定小组，或清除小组归属");
            FillGroupMenu(move, MoveSelectedToGroup);
            flyout.Items.Add(move);

            MenuFlyoutItem bulkEdit = new()
            {
                Text = "批量修改选中学生…",
                IsEnabled = canEdit
            };
            MenuTip(bulkEdit, "一次修改 " + selected.Count + " 名学生的性别、身高、视力、成绩、小组或班干部");
            bulkEdit.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.BulkEditStudents, BulkEditSelectedAsync);
            };
            flyout.Items.Add(bulkEdit);

            MenuFlyoutSubItem copy = new() { Text = "复制" };
            MenuFlyoutItem copyNames = new() { Text = "复制姓名" };
            copyNames.Click += (_, _) => { CopySelectedNames(); };
            MenuFlyoutItem copyDetails = new() { Text = "复制详细信息" };
            copyDetails.Click += (_, _) => { CopySelectedDetails(); };
            // 跨班复制与“更多”菜单同一处入口，不再单独放在复制之外，避免两处菜单结构不一致。
            MenuFlyoutItem copyTransfer = new() { Text = "复制到剪贴板（跨班）" };
            copyTransfer.Click += (_, _) => { CopySelectedForTransfer(); };
            copy.Items.Add(copyNames);
            copy.Items.Add(copyDetails);
            copy.Items.Add(copyTransfer);
            flyout.Items.Add(copy);

            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem delete = new()
            {
                Text = single ? "删除学生…" : "删除选中的 " + selected.Count + " 名学生…",
                IsEnabled = canEdit,
                KeyboardAcceleratorTextOverride = "Delete"
            };
            MenuTip(delete, "删除前会先说明涉及的座位、规则与快照，可撤销");
            delete.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.DeleteStudent, DeleteSelectedAsync);
            };
            flyout.Items.Add(delete);

            flyout.ShowAt(item, position);
        }

        /// <summary>
        /// 右键菜单项的说明：可编辑时只显示用途，被拦截时把原因（无班级/演示模式/排座中）
        /// 追加在后面，与工具栏按钮和状态栏提示同一口径。
        /// </summary>
        private void MenuTip(FrameworkElement item, string baseTip)
        {
            if (item == null) return;
            string tip = RosterEditFeedback.TipWithReason(baseTip ?? "", _state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            ToolTipService.SetToolTip(item, tip);
            AutomationProperties.SetHelpText(item, tip);
        }

        private void ShowEmptyAreaMenu(Windows.Foundation.Point position)
        {
            bool canEdit = InteractionPolicy.CanEditDocument(_state.Class != null,
                _state.IsArranging, _state.IsPresentationMode);
            bool hasRows = _filtered.Count > 0;
            int selected = ListStudents.SelectedItems.Count;
            bool allSelected = hasRows && selected >= _filtered.Count;
            MenuFlyout flyout = new();
            MenuFlyoutItem add = new() { Text = "添加学生…", IsEnabled = canEdit };
            MenuTip(add, "新增一名学生（学号重复会被拒绝，同名需再次确认）");
            add.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.AddStudent, AddStudentAsync);
            };
            flyout.Items.Add(add);
            MenuFlyoutItem import = new() { Text = "导入名单…", IsEnabled = canEdit };
            MenuTip(import, "从 TXT / CSV / TSV 文件批量导入学生");
            import.Click += (_, _) => { BtnImport_Click(null, null); };
            flyout.Items.Add(import);
            MenuFlyoutItem paste = new() { Text = "粘贴导入学生", IsEnabled = canEdit };
            MenuTip(paste, "从剪贴板导入学生（Excel 名单或另一班级复制的内容）");
            paste.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "粘贴导入学生", PasteStudentsAsync);
            };
            flyout.Items.Add(paste);
            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem selectAll = new()
            {
                Text = "全选当前列表",
                IsEnabled = hasRows && !allSelected,
                KeyboardAcceleratorTextOverride = "Ctrl+A"
            };
            selectAll.Click += (_, _) => { ListStudents.SelectAll(); UpdateSelectionUi(); };
            flyout.Items.Add(selectAll);
            MenuFlyoutItem invert = new() { Text = "反向选择", IsEnabled = hasRows };
            invert.Click += (_, _) => { InvertSelection(); };
            flyout.Items.Add(invert);
            MenuFlyoutItem clear = new() { Text = "清除选择", IsEnabled = selected > 0 };
            clear.Click += (_, _) => { ListStudents.SelectedItems.Clear(); UpdateSelectionUi(); };
            flyout.Items.Add(clear);
            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem clearFilters = new()
            {
                Text = "清除搜索与筛选",
                IsEnabled = BtnClearFilters.IsEnabled
            };
            clearFilters.Click += (_, _) => { BtnClearFilters_Click(null, null); };
            flyout.Items.Add(clearFilters);

            flyout.ShowAt(ListStudents, position);
        }

        private void MoreMenu_Opening(object sender, object e)
        {
            UpdateSelectionUi();
            FillGroupMenu(MenuMoveGroup, MoveSelectedToGroup);
        }

        private void FillGroupMenu(MenuFlyoutSubItem menu, Action<string> apply)
        {
            menu.Items.Clear();
            List<string> groups = GetGroups();
            if (groups.Count == 0)
                menu.Items.Add(new MenuFlyoutItem { Text = "（暂无小组）", IsEnabled = false });
            foreach (string group in groups)
            {
                string target = group;
                MenuFlyoutItem item = new() { Text = target };
                item.Click += (_, _) => { apply(target); };
                menu.Items.Add(item);
            }
            menu.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem create = new() { Text = "新建小组…" };
            create.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(this.XamlRoot, "新建小组", async () =>
                {
                    ClassGroup group = _state.Class;
                    string input = await DialogHelper.InputAsync(this.XamlRoot, "新建小组", "小组名称", "",
                        "小组名称不能为空。");
                    if (input == null || input.Trim().Length == 0) return;
                    if (!ReferenceEquals(_state.Class, group))
                    {
                        _state.RaiseStatus("班级已切换，本次新建小组并移动操作已取消");
                        return;
                    }
                    apply(input.Trim());
                });
            };
            menu.Items.Add(create);
            MenuFlyoutItem remove = new() { Text = "清除小组归属" };
            remove.Click += (_, _) => { apply(""); };
            menu.Items.Add(remove);
        }

        private void InvertSelection()
        {
            HashSet<StudentRowData> current = [];
            foreach (object obj in ListStudents.SelectedItems)
            {
                if (obj is StudentRowData row) current.Add(row);
            }
            ListStudents.SelectedItems.Clear();
            foreach (StudentRowData row in _rows)
            {
                if (!current.Contains(row)) ListStudents.SelectedItems.Add(row);
            }
            UpdateSelectionUi();
        }

        private void ApplyLeader(bool leader)
        {
            // 与添加/编辑/删除一样先复核可编辑状态：菜单打开后才进入排座或演示模式时不能静默改动。
            if (!EnsureCanModifyStudents()) return;
            List<Student> selected = GetSelectedStudents();
            if (selected.Count == 0)
            {
                _state.RaiseStatus("请先选择学生");
                return;
            }
            if (!UndoChangeGuard.AnyLeaderStateChange(selected, leader))
            {
                _state.RaiseStatus(leader ? "所选学生已经都是班干部" : "所选学生都不是班干部");
                return;
            }
            if (!_state.PushUndo(leader ? ClassAction.SetClassLeader : ClassAction.UnsetClassLeader)) return;
            int changed = 0;
            foreach (Student s in selected)
            {
                if (s.IsLeader == leader) continue;
                s.IsLeader = leader;
                changed++;
            }
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshList();
            _state.RaiseStatus(RosterEditFeedback.LeaderStatus(leader, selected.Count, changed));
        }

        private void MoveSelectedToGroup(string group)
        {
            if (!EnsureCanModifyStudents()) return;
            List<Student> selected = GetSelectedStudents();
            if (selected.Count == 0)
            {
                _state.RaiseStatus("请先选择学生");
                return;
            }
            string targetGroup = group ?? "";
            if (!UndoChangeGuard.AnyGroupChange(selected, targetGroup))
            {
                _state.RaiseStatus(targetGroup.Length == 0
                    ? "所选学生已经都没有小组归属"
                    : "所选学生已经都在该小组");
                return;
            }
            if (!_state.PushUndo(ClassAction.MoveStudentToGroup)) return;
            int changed = 0;
            foreach (Student s in selected)
            {
                if (string.Equals(s.Group ?? "", targetGroup, StringComparison.Ordinal)) continue;
                s.Group = targetGroup;
                changed++;
            }
            _state.MarkDirty();
            _state.RaiseClassChanged();
            RefreshGroupFilter();
            RefreshList();
            _state.RaiseStatus(RosterEditFeedback.GroupStatus(targetGroup, selected.Count, changed));
        }

        private void MenuSetLeader_Click(object sender, RoutedEventArgs e)
        {
            ApplyLeader(true);
        }

        private void MenuUnsetLeader_Click(object sender, RoutedEventArgs e)
        {
            ApplyLeader(false);
        }

        private void MenuSelectAll_Click(object sender, RoutedEventArgs e)
        {
            ListStudents.SelectAll();
            UpdateSelectionUi();
        }

        private void MenuInvertSelection_Click(object sender, RoutedEventArgs e)
        {
            InvertSelection();
        }

        private void MenuClearSelection_Click(object sender, RoutedEventArgs e)
        {
            ListStudents.SelectedItems.Clear();
            UpdateSelectionUi();
        }

        private void MenuCopyNames_Click(object sender, RoutedEventArgs e)
        {
            CopySelectedNames();
        }

        private void MenuCopyDetails_Click(object sender, RoutedEventArgs e)
        {
            CopySelectedDetails();
        }

        /// <summary>“更多 → 复制 → 复制到剪贴板（跨班）”与右键菜单同一入口。</summary>
        private void MenuCopyTransfer_Click(object sender, RoutedEventArgs e)
        {
            CopySelectedForTransfer();
        }

        /// <summary>“更多 → 批量修改选中学生…”与右键菜单同一入口。</summary>
        private async void MenuBulkEdit_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, ClassAction.BulkEditStudents, BulkEditSelectedAsync);
        }

        /// <summary>“更多 → 粘贴导入学生”与列表空白处右键菜单同一入口。</summary>
        private async void MenuPaste_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "粘贴导入学生", PasteStudentsAsync);
        }

        /// <summary>
        /// 取选中学生并按列表当前显示顺序排列：复制出去的文本/跨班内容的行序要与屏幕上看到的一致，
        /// 不按鼠标点选的先后顺序。
        /// </summary>
        private List<Student> GetSelectedStudentsInDisplayOrder()
        {
            List<Student> selected = GetSelectedStudents();
            if (selected.Count == 0) return selected;
            List<Student> display = [];
            foreach (StudentRowData row in _rows)
                if (row?.Student != null) display.Add(row.Student);
            return RosterEditFeedback.InDisplayOrder(selected, display);
        }

        private void CopySelectedNames()
        {
            List<Student> selected = GetSelectedStudentsInDisplayOrder();
            if (selected.Count == 0)
            {
                _state.RaiseStatus("请先选择要复制的学生");
                return;
            }
            StringBuilder sb = new();
            for (int i = 0; i < selected.Count; i++)
            {
                if (i > 0) sb.AppendLine();
                sb.Append(ClipboardText.SingleLine(selected[i].Name));
            }
            CopyToClipboard(sb.ToString(), CopyObject.RosterNames, selected.Count + " 人");
        }

        private void CopySelectedDetails()
        {
            List<Student> selected = GetSelectedStudentsInDisplayOrder();
            if (selected.Count == 0)
            {
                _state.RaiseStatus("请先选择要复制的学生");
                return;
            }
            StudentSeatMap seats = StudentSeatMap.FromClassroom(_state.Class.Classroom);

            StringBuilder sb = new();
            List<string> customKeys = [];
            foreach (Student student in selected)
            {
                if (student.CustomProperties == null) continue;
                foreach (string key in student.CustomProperties.Keys)
                    if (!string.IsNullOrWhiteSpace(key) && !customKeys.Contains(key))
                        customKeys.Add(key);
            }
            sb.AppendLine("姓名\t学号\t性别\t身高\t视力\t小组\t班干部\t成绩\t座位\t备注"
                + (customKeys.Count > 0
                    ? "\t" + string.Join("\t", customKeys.Select(ClipboardText.TsvField).ToArray()) : ""));
            foreach (Student s in selected)
            {
                string seat = seats.GetTextOrUnseated(s.Id);
                sb.Append(ClipboardText.TsvField(s.Name)).Append('\t')
                  .Append(ClipboardText.TsvField(s.StudentNumber)).Append('\t')
                  .Append(ClipboardText.TsvField(s.HasGender ? Visuals.GenderText(s.Gender) : "")).Append('\t')
                  .Append(s.HasHeight ? s.Height.ToString(System.Globalization.CultureInfo.InvariantCulture) : "").Append('\t')
                  .Append(ClipboardText.TsvField(s.VisionText)).Append('\t')
                  .Append(ClipboardText.TsvField(s.Group)).Append('\t')
                  .Append(s.IsLeader ? "是" : "否").Append('\t')
                  .Append(ClipboardText.TsvField(s.GradeText)).Append('\t')
                  .Append(ClipboardText.TsvField(seat)).Append('\t')
                  .Append(ClipboardText.TsvField(s.Notes));
                foreach (string key in customKeys)
                {
                    string value = GetCustomPropertyValue(s, key);
                    sb.Append('\t').Append(ClipboardText.TsvField(value));
                }
                sb.AppendLine();
            }
            CopyToClipboard(sb.ToString(), CopyObject.RosterDetails, selected.Count + " 人（制表符分隔，含座位列）");
        }

        private void CopyToClipboard(string text, CopyObject what, string detail)
        {
            // 与班级库“已复制路径：X”同一句式：点名复制了什么内容、覆盖多少人。
            if (ClipboardHelper.SetText(text))
                _state.RaiseStatus(ClassDocumentFeedback.CopyStatus(what, detail));
            else
                _state.RaiseStatus(ClassDocumentFeedback.CopyFailed(what));
        }

        private void CopySelectedForTransfer()
        {
            List<Student> selected = GetSelectedStudentsInDisplayOrder();
            if (selected.Count == 0 || _state.Class == null)
            {
                _state.RaiseStatus("请先选择要复制的学生");
                return;
            }
            string json = CrossClassClipboard.BuildJson(null, selected);
            CopyToClipboard(json, CopyObject.TransferRoster,
                selected.Count + " 人（可在其他班级“粘贴导入学生”）");
        }

        private async Task PasteStudentsAsync()
        {
            if (!EnsureCanModifyStudents()) return;
            ClassGroup group = _state.Class;
            if (group == null) return;
            string text = null;
            string clipboardError = null;
            try
            {
                DataPackageView view = Clipboard.GetContent();
                if (view.Contains(StandardDataFormats.Text)) text = await view.GetTextAsync();
            }
            catch (Exception ex)
            {
                CrashLog.Note("PasteStudents.Clipboard", ex.ToString());
                clipboardError = UserErrorText.Describe(ex, "读取剪贴板");
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                _state.RaiseStatus("班级已切换，本次粘贴已取消");
                return;
            }
            if (clipboardError != null)
            {
                await DialogHelper.ShowMessageAsync(this.XamlRoot, "粘贴导入学生",
                    "读取剪贴板失败：" + clipboardError);
                return;
            }
            List<StudentImportRow> rows;
            RuleTransferPackage package = CrossClassClipboard.Read(text);
            if (package != null && package.Students.Count > 0)
            {
                rows = CrossClassClipboard.ImportStudents(package.Students);
            }
            else
            {
                // 兼容从 Excel / 记事本直接粘贴的 CSV、TSV 文本。
                rows = StudentImportParser.ParseText(text ?? "");
            }
            if (rows.Count == 0)
            {
                await DialogHelper.ShowMessageAsync(this.XamlRoot, "粘贴导入学生",
                    "剪贴板中没有可识别的学生数据。可粘贴 Excel 名单（姓名,性别,身高…），"
                    + "或在另一班级的学生页右键 → 复制 → 复制到剪贴板（跨班）。");
                return;
            }
            await ImportRowsAsync(rows);
        }

        #endregion
    }
}
