using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace ClassSeating.WinUI.Pages
{
    /// <summary>
    /// 班级库：收藏 / 最近打开 / 数据目录中的 .seat 文件统一浏览。
    /// 扫描放在后台线程执行，避免大目录阻塞 UI。
    /// </summary>
    public sealed partial class LibraryPage : UserControl
    {
        private readonly AppState _state;
        private readonly Action<string> _openPath;
        private List<LibraryItem> _items = [];
        private CancellationTokenSource _refreshCts;
        private int _refreshGeneration;
        private int _filterSource;
        private string _pendingFocusPath;
        private string _refreshSearch;
        private DispatcherQueueTimer _searchDebounceTimer;

        private TextBox _searchBox;
        private Button _btnClearSearch;
        private bool _suppressSearchEvent;
        private ComboBox _filterBox;
        private Button _btnRefresh;
        private Button _btnOpen;
        private Button _btnFavorite;
        private Button _btnReveal;
        // 悬停基础说明与置灰原因分开持有：置灰时在原说明后追加原因，可用时文案不动。
        private const string OpenTip = "在新标签页打开选中的班级文件";
        private const string FavoriteTip = "收藏或取消收藏选中的班级文件";
        private const string RevealTip = "在资源管理器中显示选中的班级文件";
        private ListView _listFiles;
        private StackPanel _filesEmptyState;
        private TextBlock _filesEmptyTitle;
        private TextBlock _filesEmptyHint;
        private TextBlock _lblCount;
        private ListView _listFolders;
        private Button _btnRemoveFolder;
        private Button _btnOpenFolder;
        private TextBlock _lblHint;

        public LibraryPage(AppState state, Action<string> openPath)
        {
            _state = state;
            _openPath = openPath;
            InitializeComponent();
            BuildUi();
            RefreshFolderList();
            RefreshData();
        }

        /// <summary>Ctrl+F 聚焦当前页搜索框。</summary>
        public void FocusSearch()
        {
            if (_searchBox == null) return;
            _searchBox.Focus(FocusState.Programmatic);
            _searchBox.SelectAll();
        }

        /// <summary>在班级库中定位并选中指定文件（供标签页右键“在班级库中定位”使用）。</summary>
        public void FocusFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            // 页面刚创建时后台扫描可能还没完成：记录待定位路径，扫描结束后再应用。
            _pendingFocusPath = path;
            _filterBox.SelectedIndex = 0;
            _suppressSearchEvent = true;
            _searchBox.Text = Path.GetFileNameWithoutExtension(path);
            _suppressSearchEvent = false;
            UpdateClearSearchButton();
            ApplyPendingFocus(false);
        }

        private void ApplyPendingFocus(bool scanCompleted)
        {
            string focus = _pendingFocusPath;
            if (string.IsNullOrEmpty(focus)) return;
            string focusSearch = Path.GetFileNameWithoutExtension(focus);
            // 扫描期间用户可能已用 ✕ 或手删清空搜索词：尊重用户的清空，不再把定位词写回搜索框
            // （否则清空动作被旧扫描结果复活，还会再触发一次多余的防抖刷新）。
            if (!string.IsNullOrEmpty(_searchBox.Text)) focusSearch = _searchBox.Text;
            ApplyFilter(focus);
            bool refreshRunning = _refreshCts != null;
            bool refreshUsesSearch = refreshRunning && string.Equals(
                (_refreshSearch ?? "").Trim(), focusSearch.Trim(),
                StringComparison.OrdinalIgnoreCase);
            LibraryFocusAction action = LibraryFocusPolicy.Resolve(true, SelectedItem != null,
                scanCompleted, refreshRunning, refreshUsesSearch);
            switch (action)
            {
                case LibraryFocusAction.ClearAndSelect:
                    _pendingFocusPath = null;
                    if (_listFiles.SelectedItem is ListViewItem row)
                        _listFiles.ScrollIntoView(row);
                    break;
                case LibraryFocusAction.Refresh:
                    // 保留待定位路径与搜索词，按当前搜索词重新扫描后再定位。
                    _lblHint.Text = "正在刷新并定位…";
                    _state.RaiseStatus("正在刷新并定位…");
                    RefreshData();
                    break;
                case LibraryFocusAction.HintAndClear:
                    _pendingFocusPath = null;
                    string message = "未在班级库中找到：" + Path.GetFileName(focus);
                    _lblHint.Text = message;
                    _state.RaiseStatus(message);
                    break;
            }
        }

        /// <summary>重新扫描班级库（后台线程，可被后续刷新取消）。</summary>
        public void RefreshData()
        {
            _ = DialogHelper.RunSafeAsync(this.XamlRoot, "刷新班级库", RefreshAsync);
        }

        private void BuildUi()
        {
            ScrollViewer scroller = new()
            {
                Padding = new Thickness(24, 12, 24, 24),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                // 内容随窗口收放，禁止横向滚动，避免高 DPI 下卡片超出视口。
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollMode = ScrollMode.Disabled
            };
            StackPanel host = new()
            {
                Spacing = 12,
                MaxWidth = 1080,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            scroller.Content = host;
            PageRoot.Children.Add(scroller);

            StackPanel header = new() { Spacing = 2 };
            header.Children.Add(new TextBlock
            {
                Text = "班级库",
                FontSize = 24,
                FontWeight = FontWeights.SemiBold
            });
            header.Children.Add(new TextBlock
            {
                Text = "全局入口：收藏、最近打开与数据目录中的班级文件。打开后会新建标签页，不影响当前班级。",
                Style = StyleOf("QuietTextStyle")
            });
            host.Children.Add(header);

            host.Children.Add(BuildSearchCard());
            host.Children.Add(BuildFileCard());
            host.Children.Add(BuildFolderCard());

            _lblHint = new TextBlock
            {
                Style = StyleOf("QuietTextStyle"),
                Text = "目录扫描仅限单层 *.seat 文件，每目录最多列出最近 300 个；自动保存与备份文件已自动纳入。"
            };
            AutomationProperties.SetLiveSetting(_lblHint, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            host.Children.Add(_lblHint);

            _searchBox.TextChanged += SearchBox_TextChanged;
            _filterBox.SelectionChanged += FilterBox_SelectionChanged;
            _btnRefresh.Click += BtnRefresh_Click;
            _btnOpen.Click += BtnOpen_Click;
            _btnFavorite.Click += BtnFavorite_Click;
            _btnRemoveFolder.Click += BtnRemoveFolder_Click;
            _listFiles.SelectionChanged += (_, _) => { UpdateFavoriteButton(); UpdateFolderButtons(); };
            _listFiles.ItemClick += ListFiles_ItemClick;
            _listFiles.DoubleTapped += ListFiles_DoubleTapped;
            _listFiles.RightTapped += ListFiles_RightTapped;
            _listFiles.KeyDown += ListFiles_KeyDown;
            _listFolders.SelectionChanged += (_, _) => UpdateFolderButtons();
        }

        private Border BuildSearchCard()
        {
            StackPanel body = new() { Spacing = 10 };
            body.Children.Add(new TextBlock
            {
                Text = "查找班级",
                Style = StyleOf("SubsectionTitleStyle")
            });

            Grid searchRow = new() { ColumnSpacing = 8 };
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(140) });
            searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            Grid searchBoxHost = new();
            _searchBox = new TextBox
            {
                PlaceholderText = "搜索文件名 / 班级名 / 年级…"
            };
            AutomationProperties.SetName(_searchBox, "搜索班级文件");
            ToolTipService.SetToolTip(_searchBox, "按文件名、班级名或年级搜索（Ctrl+F 聚焦）");
            searchBoxHost.Children.Add(_searchBox);
            _btnClearSearch = new Button
            {
                Content = "✕",
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                FontSize = 11,
                Style = StyleOf("QuietButtonStyle"),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 3, 0),
                Visibility = Visibility.Collapsed
            };
            ToolTipService.SetToolTip(_btnClearSearch, "清空搜索");
            AutomationProperties.SetName(_btnClearSearch, "清空搜索");
            _btnClearSearch.Click += BtnClearSearch_Click;
            searchBoxHost.Children.Add(_btnClearSearch);
            searchRow.Children.Add(searchBoxHost);

            _filterBox = new ComboBox();
            AutomationProperties.SetName(_filterBox, "按来源筛选班级文件");
            foreach (string label in new[] { "全部来源", "仅收藏", "最近打开", "扫描目录" })
                _filterBox.Items.Add(new ComboBoxItem { Content = label });
            _filterBox.SelectedIndex = 0;
            ToolTipService.SetToolTip(_filterBox, "按来源筛选班级文件");
            Grid.SetColumn(_filterBox, 1);
            searchRow.Children.Add(_filterBox);

            _btnRefresh = new Button
            {
                Content = "刷新",
                Style = StyleOf("QuietButtonStyle")
            };
            ToolTipService.SetToolTip(_btnRefresh, "重新扫描收藏、最近打开与所有数据目录");
            Grid.SetColumn(_btnRefresh, 2);
            searchRow.Children.Add(_btnRefresh);
            body.Children.Add(searchRow);

            StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
            _btnOpen = new Button
            {
                Content = "打开",
                Style = Application.Current.Resources["AccentButtonStyle"] as Style,
                IsEnabled = false
            };
            ToolTipService.SetToolTip(_btnOpen, OpenTip);
            actions.Children.Add(_btnOpen);
            _btnFavorite = new Button
            {
                Content = "收藏",
                Style = StyleOf("QuietButtonStyle"),
                IsEnabled = false
            };
            ToolTipService.SetToolTip(_btnFavorite, FavoriteTip);
            actions.Children.Add(_btnFavorite);
            _btnReveal = new Button
            {
                Content = "在文件夹中显示",
                Style = StyleOf("QuietButtonStyle"),
                IsEnabled = false
            };
            ToolTipService.SetToolTip(_btnReveal, RevealTip);
            _btnReveal.Click += BtnReveal_Click;
            actions.Children.Add(_btnReveal);
            body.Children.Add(actions);

            return new Border { Style = StyleOf("CardStyle"), Child = body };
        }

        private Border BuildFileCard()
        {
            Grid layout = new() { RowSpacing = 8 };
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            layout.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid header = new() { ColumnSpacing = 8 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.Children.Add(new TextBlock
            {
                Text = "班级文件",
                Style = StyleOf("SubsectionTitleStyle")
            });
            _lblCount = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                Style = StyleOf("QuietTextStyle")
            };
            Grid.SetColumn(_lblCount, 1);
            header.Children.Add(_lblCount);
            layout.Children.Add(header);

            _listFiles = new ListView
            {
                SelectionMode = ListViewSelectionMode.Single,
                IsItemClickEnabled = true,
                BorderThickness = new Thickness(0),
                MinHeight = 180,
                MaxHeight = 460
            };
            AutomationProperties.SetName(_listFiles, "班级文件列表");
            AutomationProperties.SetHelpText(_listFiles, "双击或按 Enter 打开，右键、Shift+F10 或菜单键打开更多操作");
            _filesEmptyState = new StackPanel
            {
                Spacing = 4,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed
            };
            _filesEmptyTitle = new TextBlock
            {
                Text = WorkflowText.LibraryEmptyTitle(false),
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _filesEmptyHint = new TextBlock
            {
                Text = WorkflowText.LibraryEmptyHint(false),
                Style = StyleOf("QuietTextStyle"),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 420
            };
            _filesEmptyState.Children.Add(_filesEmptyTitle);
            _filesEmptyState.Children.Add(_filesEmptyHint);
            Grid filesHost = new();
            filesHost.Children.Add(_listFiles);
            filesHost.Children.Add(_filesEmptyState);
            Grid.SetRow(filesHost, 1);
            layout.Children.Add(filesHost);

            return new Border { Style = StyleOf("CardStyle"), Child = layout };
        }

        private Border BuildFolderCard()
        {
            StackPanel body = new() { Spacing = 8 };
            body.Children.Add(new TextBlock
            {
                Text = "自定义扫描目录",
                Style = StyleOf("SubsectionTitleStyle")
            });
            body.Children.Add(new TextBlock
            {
                Text = "只扫描目录下的单层 *.seat 文件；收藏、最近打开、当前文件目录与自动备份目录始终纳入。",
                Style = StyleOf("QuietTextStyle")
            });

            _listFolders = new ListView
            {
                Height = 140,
                SelectionMode = ListViewSelectionMode.Single,
                BorderThickness = new Thickness(0)
            };
            AutomationProperties.SetName(_listFolders, "自定义扫描目录列表");
            body.Children.Add(_listFolders);

            StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
            Button add = new()
            {
                Content = "添加目录…",
                Style = StyleOf("QuietButtonStyle")
            };
            ToolTipService.SetToolTip(add, "添加要扫描的文件夹（仅扫描该目录下的单层 *.seat）");
            add.Click += BtnAddFolder_Click;
            actions.Children.Add(add);
            _btnRemoveFolder = new Button
            {
                Content = "移除所选目录",
                Style = StyleOf("QuietButtonStyle"),
                IsEnabled = false
            };
            ToolTipService.SetToolTip(_btnRemoveFolder, "从自定义扫描目录中移除所选目录（不会删除文件）");
            actions.Children.Add(_btnRemoveFolder);
            _btnOpenFolder = new Button
            {
                Content = "打开所选目录",
                Style = StyleOf("QuietButtonStyle"),
                IsEnabled = false
            };
            ToolTipService.SetToolTip(_btnOpenFolder, "在资源管理器中打开所选扫描目录");
            _btnOpenFolder.Click += BtnOpenFolder_Click;
            actions.Children.Add(_btnOpenFolder);
            body.Children.Add(actions);

            return new Border { Style = StyleOf("CardStyle"), Child = body };
        }

        private static Style StyleOf(string key)
        {
            return Application.Current.Resources[key] as Style;
        }

        private async Task RefreshAsync()
        {
            // 新刷新必须取代旧扫描，不能在扫描期间直接忽略目录/收藏变更。
            _refreshCts?.Cancel();
            CancellationTokenSource cts = new();
            _refreshCts = cts;
            int generation = ++_refreshGeneration;
            _btnRefresh.IsEnabled = false;
            _lblHint.Text = !string.IsNullOrEmpty(_pendingFocusPath) ? "正在刷新并定位…" : "正在扫描班级库…";
            string selectedPath = SelectedItem?.Path;

            // 在 UI 线程快照设置与搜索词，后台扫描期间不再访问 UI 或设置对象。
            List<string> favorites = _state.Settings.GetFavorites();
            List<string> recents = _state.Settings.GetRecentFiles();
            List<string> folders = CollectFolders();
            string search = _searchBox.Text ?? "";
            _refreshSearch = search;

            try
            {
                List<string> scanWarnings = [];
                List<string> scanNotices = [];
                List<LibraryItem> items = await Task.Run(
                    () => ClassLibraryService.BuildItems(favorites, recents, folders, search, cts.Token,
                        scanWarnings, scanNotices));
                if (cts.IsCancellationRequested || generation != _refreshGeneration) return;
                string currentSearch = _searchBox.Text ?? "";
                if (LibraryFocusPolicy.ShouldRescheduleStaleSearch(true, search, currentSearch))
                {
                    // 用户输入新词或程序化定位改词：丢弃旧词结果，并确保当前词仍会触发一次刷新
                    // （程序化改词不会走 UserInput 防抖，旧扫描是唯一可能结束的扫描时不能只设提示）。
                    _lblHint.Text = "正在刷新…";
                    ScheduleSearchRefresh();
                    return;
                }
                _items = items;
                string countPrefix = string.IsNullOrWhiteSpace(search) ? "共 " : "匹配 ";
                int missingCount = 0;
                foreach (LibraryItem item in _items)
                    if (!item.Exists) missingCount++;
                string warningText = scanWarnings.Count == 0 ? ""
                    : "；另有 " + scanWarnings.Count + " 个目录未能扫描：" + scanWarnings[0]
                        + (scanWarnings.Count > 1 ? " 等" : "");
                string noticeText = scanNotices.Count == 0 ? ""
                    : "；" + scanNotices.Count + " 个目录文件较多已截断：" + scanNotices[0]
                        + (scanNotices.Count > 1 ? " 等" : "");
                _lblHint.Text = countPrefix + _items.Count + " 个文件 · 已扫描 " + folders.Count
                    + " 个目录（单层 *.seat）；收藏、最近打开、当前文件/自动保存/自动备份目录均已纳入。"
                    + WorkflowText.LibraryMissingSuffix(missingCount)
                    + warningText + noticeText;
                List<string> hintDetails = [];
                hintDetails.AddRange(scanWarnings);
                hintDetails.AddRange(scanNotices);
                ToolTipService.SetToolTip(_lblHint, hintDetails.Count == 0 ? null
                    : string.Join("\n", hintDetails));
                if (!string.IsNullOrEmpty(_pendingFocusPath)) ApplyPendingFocus(true);
                else ApplyFilter(selectedPath);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                CrashLog.Note("LibraryScan", ex.ToString());
                if (generation == _refreshGeneration && !cts.IsCancellationRequested)
                    _lblHint.Text = "班级库扫描失败：" + UserErrorText.Describe(ex, "扫描班级库目录");
            }
            finally
            {
                if (ReferenceEquals(_refreshCts, cts))
                {
                    _refreshCts = null;
                    _refreshSearch = null;
                    _btnRefresh.IsEnabled = true;
                }
                cts.Dispose();
            }
        }

        private List<string> CollectFolders()
        {
            List<string> folders = [];
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

            void Add(string folder)
            {
                string key = PathIdentity.NormalizeDirectoryPath(folder);
                if (string.IsNullOrEmpty(key)) return;
                if (!seen.Add(key)) return;
                try
                {
                    if (Directory.Exists(key)) folders.Add(key);
                }
                catch (Exception ex)
                {
                    CrashLog.Note("LibraryCollectFolders", ex.ToString());
                }
            }

            if (!string.IsNullOrEmpty(_state.FilePath))
            {
                try { Add(Path.GetDirectoryName(_state.FilePath)); }
                catch (Exception ex) { CrashLog.Note("LibraryCollectFolders.Current", ex.ToString()); }
            }
            try { Add(Path.GetDirectoryName(_state.Settings.GetAutoSavePath())); }
            catch (Exception ex) { CrashLog.Note("LibraryCollectFolders.AutoSave", ex.ToString()); }
            try { Add(_state.Settings.GetBackupDirectory()); }
            catch (Exception ex) { CrashLog.Note("LibraryCollectFolders.Backup", ex.ToString()); }
            foreach (string folder in _state.Settings.GetLibraryFolders()) Add(folder);
            return folders;
        }

        private void BtnRefresh_Click(object sender, RoutedEventArgs e)
        {
            _state.RaiseStatus("正在刷新班级库…");
            RefreshData();
        }

        private void UpdateClearSearchButton()
        {
            if (_btnClearSearch == null) return;
            _btnClearSearch.Visibility = string.IsNullOrEmpty(_searchBox.Text)
                ? Visibility.Collapsed : Visibility.Visible;
        }

        private void SearchBox_TextChanged(object sender, TextChangedEventArgs e)
        {
            UpdateClearSearchButton();
            if (_suppressSearchEvent) return;
            ApplyFilter(SelectedItem?.Path);
            _lblHint.Text = "正在刷新…";
            ScheduleSearchRefresh();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            if (_searchBox == null) return;
            _searchBox.Text = "";
            _searchBox.Focus(FocusState.Programmatic);
        }

        private void ScheduleSearchRefresh()
        {
            if (_searchDebounceTimer == null)
            {
                _searchDebounceTimer = DispatcherQueue.CreateTimer();
                _searchDebounceTimer.Interval = TimeSpan.FromMilliseconds(300);
                _searchDebounceTimer.IsRepeating = false;
                _searchDebounceTimer.Tick += (timer, args) =>
                {
                    timer.Stop();
                    RefreshData();
                };
            }
            _searchDebounceTimer.Stop();
            _searchDebounceTimer.Start();
        }

        private void FilterBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _filterSource = sender is ComboBox box ? box.SelectedIndex : 0;
            ApplyFilter(SelectedItem?.Path);
        }

        private void ApplyFilter(string selectedPath)
        {
            string search = _searchBox.Text ?? "";
            List<LibraryItem> filtered = [];
            foreach (LibraryItem item in _items)
            {
                if (!ClassLibraryService.Matches(item, search)) continue;
                if (_filterSource == 1 && !item.Favorite) continue;
                if (_filterSource == 2 && !item.ListedAsRecent) continue;
                if (_filterSource == 3 && !item.ListedFromDirectory) continue;
                filtered.Add(item);
            }
            _listFiles.ItemsSource = BuildRows(filtered);
            _lblCount.Text = filtered.Count == _items.Count
                ? "共 " + _items.Count + " 个"
                : "显示 " + filtered.Count + " / " + _items.Count + " 个";
            bool filteredEmpty = filtered.Count == 0;
            _filesEmptyState.Visibility = filteredEmpty ? Visibility.Visible : Visibility.Collapsed;
            if (filteredEmpty)
            {
                bool hasAnyItems = _items.Count > 0;
                _filesEmptyTitle.Text = WorkflowText.LibraryEmptyTitle(hasAnyItems);
                _filesEmptyHint.Text = WorkflowText.LibraryEmptyHint(hasAnyItems);
            }
            SelectItem(selectedPath);
            UpdateFavoriteButton();
        }

        /// <summary>列表行用代码构建，避免运行时解析 DataTemplate。</summary>
        private static List<ListViewItem> BuildRows(List<LibraryItem> items)
        {
            List<ListViewItem> rows = [];
            foreach (LibraryItem item in items)
            {
                StackPanel cell = new() { Spacing = 2, Padding = new Thickness(4, 6, 4, 6) };
                cell.Children.Add(new TextBlock
                {
                    Text = item.Title,
                    FontWeight = FontWeights.SemiBold,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                TextBlock subtitle = new()
                {
                    Text = item.Subtitle,
                    Style = StyleOf("CaptionTextStyle"),
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                cell.Children.Add(subtitle);
                TextBlock pathText = new()
                {
                    Text = item.Path,
                    Style = StyleOf("QuietTextStyle"),
                    FontSize = 11,
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                cell.Children.Add(pathText);
                rows.Add(new ListViewItem
                {
                    Content = cell,
                    Tag = item,
                    HorizontalContentAlignment = HorizontalAlignment.Stretch
                });
                ListViewItem row = rows[rows.Count - 1];
                ToolTipService.SetToolTip(row, item.Path);
                string rowName = string.IsNullOrWhiteSpace(item.Subtitle)
                    ? item.Title : item.Title + "，" + item.Subtitle;
                AutomationProperties.SetName(row, rowName);
                AutomationProperties.SetHelpText(row, ClassDocumentFeedback.LibraryRowHelpText(item.Exists, CanRevealItem(item)));
            }
            return rows;
        }

        private void SelectItem(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            foreach (object entry in _listFiles.Items)
            {
                if (entry is ListViewItem row && row.Tag is LibraryItem item
                    && PathIdentity.FileEquals(item.Path, path))
                {
                    _listFiles.SelectedItem = row;
                    return;
                }
            }
        }

        private void UpdateFavoriteButton()
        {
            LibraryItem item = SelectedItem;
            _btnFavorite.Content = item != null && item.Favorite ? "取消收藏" : "收藏";
            // 置灰口径与悬停原因都按磁盘实况判定，和 BtnOpen_Click / CanRevealItem 同一条件，
            // 避免「按钮能点但只会说不成功」或「列表快照过期导致的误判」。
            // 文件已不存在的条目仍可“显示”，但那只是打开所在文件夹，不能说成定位到文件。
            bool live = item != null && File.Exists(item.Path);
            _btnOpen.IsEnabled = live;
            _btnFavorite.IsEnabled = item != null;
            _btnReveal.IsEnabled = CanRevealItem(item);
            ToolTipService.SetToolTip(_btnOpen, ShortcutConsistency.ButtonTooltip(OpenTip,
                item == null ? ClassDocumentFeedback.NoFileSelected
                    : (live ? "" : ClassDocumentFeedback.MissingFileNote + "，无法打开")));
            ToolTipService.SetToolTip(_btnFavorite, ShortcutConsistency.ButtonTooltip(FavoriteTip,
                item == null ? ClassDocumentFeedback.NoFileSelected : ""));
            ToolTipService.SetToolTip(_btnReveal, ShortcutConsistency.ButtonTooltip(RevealTip,
                item == null ? ClassDocumentFeedback.NoFileSelected
                    : ClassDocumentFeedback.RevealReason(live, ParentDirExists(item.Path))));
            UpdateFolderButtons();
        }

        /// <summary>文件所在目录是否还在；路径异常时一律按“不在”处理。</summary>
        private static bool ParentDirExists(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                return !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
            }
            catch
            {
                return false;
            }
        }

        private void UpdateFolderButtons()
        {
            bool hasFolder = _listFolders != null && _listFolders.SelectedItem is string;
            bool hasFile = SelectedItem != null;
            if (_btnOpenFolder != null) _btnOpenFolder.IsEnabled = hasFolder;
            if (_btnRemoveFolder != null)
            {
                _btnRemoveFolder.IsEnabled = hasFolder || hasFile;
                // 按钮在只选中文件行时会退化为“移除该文件所在目录”，提示要说明对象，避免误以为删了文件。
                ToolTipService.SetToolTip(_btnRemoveFolder, hasFolder
                    ? "从自定义扫描目录中移除所选目录（不会删除文件）"
                    : "移除列表中“班级文件”所选一项所在的扫描目录（不会删除文件）");
            }
        }

        private static bool CanRevealItem(LibraryItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Path)) return false;
            try
            {
                if (File.Exists(item.Path)) return true;
                string dir = Path.GetDirectoryName(item.Path);
                return !string.IsNullOrEmpty(dir) && Directory.Exists(dir);
            }
            catch
            {
                return false;
            }
        }

        private LibraryItem SelectedItem
        {
            get { return (_listFiles.SelectedItem as ListViewItem)?.Tag as LibraryItem; }
        }

        private static ListViewItem FindRow(object original)
        {
            DependencyObject source = original as DependencyObject;
            while (source != null && source is not ListViewItem)
                source = VisualTreeHelper.GetParent(source);
            return source as ListViewItem;
        }

        private void ListFiles_ItemClick(object sender, ItemClickEventArgs e)
        {
            if (e.ClickedItem is not ListViewItem row) return;
            _listFiles.SelectedItem = row;
            UpdateFavoriteButton();
        }

        private void ListFiles_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            // 双击位置可能落在模板内部元素上，向上找到所属项再打开，保证双击一定生效。
            ListViewItem row = FindRow(e.OriginalSource);
            if (row?.Tag is not LibraryItem) return;
            _listFiles.SelectedItem = row;
            OpenSelected();
        }

        private void BtnOpen_Click(object sender, RoutedEventArgs e)
        {
            OpenSelected();
        }

        private void OpenSelected()
        {
            LibraryItem item = SelectedItem;
            if (item == null)
            {
                _state.RaiseStatus(ClassDocumentFeedback.NoFileSelected);
                return;
            }
            if (!File.Exists(item.Path))
            {
                _state.RaiseStatus(ClassDocumentFeedback.MissingFileStatus(item.Path));
                return;
            }
            _openPath?.Invoke(item.Path);
        }

        private void BtnFavorite_Click(object sender, RoutedEventArgs e)
        {
            LibraryItem item = SelectedItem;
            if (item == null)
            {
                _state.RaiseStatus(ClassDocumentFeedback.NoFileSelected);
                return;
            }
            _state.Settings.ToggleFavorite(item.Path);
            if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string saveError))
            {
                _state.Settings.ToggleFavorite(item.Path);
                _state.RaiseStatus(ClassDocumentFeedback.ConfigWriteFailed("收藏", saveError));
                return;
            }
            item.Favorite = _state.Settings.IsFavorite(item.Path);
            // 列表按“收藏优先”排序，就地重排后再刷新，否则新收藏仍留在原位置、与排序说明不符。
            ClassLibraryService.SortItems(_items);
            ApplyFilter(item.Path);
            _state.RaiseStatus(ClassDocumentFeedback.FavoriteStatus(item.Favorite, item.Title));
        }

        private void BtnReveal_Click(object sender, RoutedEventArgs e)
        {
            LibraryItem item = SelectedItem;
            if (item == null) return;
            RevealItem(item);
        }

        private void RevealItem(LibraryItem item)
        {
            try
            {
                if (File.Exists(item.Path))
                    Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + item.Path + "\"")
                    { UseShellExecute = true })?.Dispose();
                else
                {
                    string dir = Path.GetDirectoryName(item.Path);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                        Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
                        { UseShellExecute = true })?.Dispose();
                }
            }
            catch (Exception ex)
            {
                CrashLog.Note("LibraryReveal", ex.ToString());
                _state.RaiseStatus("无法打开文件夹："
                    + UserErrorText.Describe(ex, "打开文件夹", item?.Path));
            }
        }

        private async void BtnAddFolder_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "添加班级库目录", async () =>
            {
                string input = await DialogHelper.InputAsync(this.XamlRoot, "添加班级库目录",
                    "输入要扫描的文件夹完整路径（只扫描单层 *.seat）", "", "目录路径不能为空。");
                if (string.IsNullOrEmpty(input)) return;
                string rawFolder = input.Trim().Trim('"');
                if (rawFolder.Length == 0)
                {
                    await DialogHelper.ShowMessageAsync(this.XamlRoot, "目录无效", "请输入有效的文件夹路径。");
                    return;
                }
                string folder = PathIdentity.NormalizeDirectoryPath(rawFolder);
                bool exists;
                try { exists = !string.IsNullOrEmpty(folder) && Directory.Exists(folder); }
                catch { exists = false; }
                if (!exists)
                {
                    await DialogHelper.ShowMessageAsync(this.XamlRoot, "目录不存在", "找不到：" + rawFolder);
                    return;
                }
                List<string> folders = _state.Settings.GetLibraryFolders();
                foreach (string existing in folders)
                {
                    if (PathIdentity.DirectoryEquals(existing, folder))
                    {
                        _state.RaiseStatus(ClassDocumentFeedback.FolderAlreadyAdded(folder));
                        return;
                    }
                }
                folders.Add(folder);
                _state.Settings.SetLibraryFolders(folders);
                if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string saveError))
                {
                    folders.RemoveAt(folders.Count - 1);
                    _state.Settings.SetLibraryFolders(folders);
                    _state.RaiseStatus(ClassDocumentFeedback.ConfigWriteFailed("添加目录", saveError));
                    return;
                }
                RefreshFolderList();
                RefreshData();
                _state.RaiseStatus("已添加目录：" + folder);
            });
        }

        private void BtnRemoveFolder_Click(object sender, RoutedEventArgs e)
        {
            List<string> folders = _state.Settings.GetLibraryFolders();
            string dir = _listFolders.SelectedItem as string;
            string fromFileName = null;
            if (string.IsNullOrEmpty(dir))
            {
                // 未选中目录时，退化为“移除所选文件所在的目录”，保持原有操作习惯。
                LibraryItem item = SelectedItem;
                if (item == null)
                {
                    _state.RaiseStatus(ClassDocumentFeedback.NoFolderOrFileSelected());
                    return;
                }
                try { dir = Path.GetDirectoryName(item.Path); }
                catch { return; }
                fromFileName = Path.GetFileName(item.Path);
            }
            dir = PathIdentity.NormalizeDirectoryPath(dir);
            if (string.IsNullOrEmpty(dir)) return;
            List<string> previousFolders = [.. folders];
            int removed = folders.RemoveAll(f => PathIdentity.DirectoryEquals(f, dir));
            if (removed == 0)
            {
                _state.RaiseStatus(WorkflowText.LibraryFolderNotCustom(dir, fromFileName));
                return;
            }
            _state.Settings.SetLibraryFolders(folders);
            if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string saveError))
            {
                _state.Settings.SetLibraryFolders(previousFolders);
                _state.RaiseStatus(ClassDocumentFeedback.ConfigWriteFailed("移除目录", saveError));
                return;
            }
            RefreshFolderList();
            RefreshData();
            _state.RaiseStatus(WorkflowText.LibraryFolderRemoved(dir, fromFileName));
        }

        private void BtnOpenFolder_Click(object sender, RoutedEventArgs e)
        {
            string dir = _listFolders.SelectedItem as string;
            if (string.IsNullOrEmpty(dir))
            {
                _state.RaiseStatus(ClassDocumentFeedback.NoFolderSelected);
                return;
            }
            try
            {
                if (Directory.Exists(dir))
                    Process.Start(new ProcessStartInfo("explorer.exe", "\"" + dir + "\"")
                    { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                CrashLog.Note("LibraryOpenFolder", ex.ToString());
                _state.RaiseStatus("无法打开文件夹："
                    + UserErrorText.Describe(ex, "打开文件夹", dir));
            }
        }

        /// <summary>把自定义扫描目录同步到页面上的列表。</summary>
        private void RefreshFolderList()
        {
            List<string> folders = _state.Settings.GetLibraryFolders();
            _listFolders.ItemsSource = folders;
            if (folders.Count == 0)
                _lblHint.Text = "还没有自定义扫描目录；可添加目录，或直接使用收藏与最近打开。";
            UpdateFolderButtons();
        }

        private void ListFiles_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (KeyboardAccess.IsContextMenuKey(e))
            {
                e.Handled = true;
                if (_listFiles.SelectedItem is ListViewItem row && row.Tag is LibraryItem item)
                {
                    ShowFileContextMenu(row, item,
                        new Windows.Foundation.Point(8, Math.Max(8, row.ActualHeight / 2)));
                }
                else
                {
                    // 没选中文件时按键被吞下却毫无反应，会被当成失灵；给出与空列表一致的下一步提示。
                    _state?.RaiseStatus(ShortcutConsistency.LibraryMenuKeyNote());
                }
                return;
            }
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                e.Handled = true;
                OpenSelected();
            }
        }

        private void ListFiles_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ListViewItem row = FindRow(e.OriginalSource);
            if (row?.Tag is not LibraryItem item) return;
            e.Handled = true;
            _listFiles.SelectedItem = row;
            UpdateFavoriteButton();
            ShowFileContextMenu(row, item, e.GetPosition(row));
        }

        private void ShowFileContextMenu(ListViewItem row, LibraryItem item, Windows.Foundation.Point position)
        {
            MenuFlyout flyout = new();
            bool exists = File.Exists(item.Path);
            MenuFlyoutItem open = new()
            {
                // 失效收藏/最近打开也会出现在列表里，菜单项要说明为什么不能打开（与“最近打开”菜单同口径）。
                Text = ClassDocumentFeedback.OpenMenuLabel(exists),
                IsEnabled = exists
            };
            open.Click += (_, _) => { OpenSelected(); };
            flyout.Items.Add(open);

            MenuFlyoutItem favorite = new()
            {
                Text = item.Favorite ? "取消收藏" : "收藏"
            };
            ToolTipService.SetToolTip(favorite, ClassDocumentFeedback.FavoriteTipWithState(item.Favorite));
            favorite.Click += (_, _) => { BtnFavorite_Click(null, null); };
            flyout.Items.Add(favorite);

            MenuFlyoutItem reveal = new()
            {
                Text = ShortcutConsistency.ButtonTooltip("在文件夹中显示",
                    ClassDocumentFeedback.RevealReason(exists, ParentDirExists(item.Path))),
                IsEnabled = CanRevealItem(item)
            };
            reveal.Click += (_, _) => { RevealItem(item); };
            flyout.Items.Add(reveal);

            MenuFlyoutItem copy = new() { Text = "复制文件路径" };
            copy.Click += (_, _) =>
            {
                if (ClipboardHelper.SetText(item.Path))
                {
                    _state.RaiseStatus(ClassDocumentFeedback.CopyPathStatus(item.Path));
                }
                else
                {
                    _state.RaiseStatus(ClassDocumentFeedback.CopyFailed(CopyObject.Path));
                }
            };
            flyout.Items.Add(copy);

            flyout.ShowAt(row, position);
        }
    }
}
