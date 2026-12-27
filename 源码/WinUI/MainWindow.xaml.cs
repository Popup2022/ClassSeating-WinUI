using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Controls;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Pages;
using Microsoft.UI;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;
using Windows.UI;
using WinRT.Interop;

namespace ClassSeating.WinUI
{
    /// <summary>
    /// 主窗口：命令栏 + 导航 + 状态栏，负责文件操作、排座入口与页面切换。
    /// </summary>
    public sealed partial class MainWindow : Window
    {
        private readonly AppState _state;
        private SeatingPrintHelper _printHelper;
        private readonly IntPtr _hwnd;
        private readonly Dictionary<string, FrameworkElement> _pages = [];
        private bool _isBusy;
        /// <summary>“自动排座”按钮在 XAML 里的原始悬停说明，置灰原因每次从这里重新追加，避免说明套娃。</summary>
        private string _arrangeBaseTooltip;
        private bool _navAutoCompact;
        private bool _closingConfirmed;
        private bool _updatingWindowConstraints;
        private readonly PresentationMode _presentation;
        private SeatingChartView _presentationChart;

        private sealed class DocumentTab
        {
            public string Id = Guid.NewGuid().ToString("N");
            public string FilePath;
            public string UntitledName;
            public string ClassName;
            public string ClassId;
            public string DisplayNameOverride;
            public string RecoveryPath;
            public bool HasRecovery;
            public bool IsDirty;
            /// <summary>该标签页最近停留的模块（座位图/学生/规则…），切换标签页时恢复。</summary>
            public string PageTag = "seating";
            /// <summary>
            /// 打开链路验证阶段已解析出的班级内容，仅在文件未被外部改动时被本标签复用一次，
            /// 避免同一个 .seat 在“验证可读”和“载入标签页”里反序列化两遍。
            /// </summary>
            public ClassGroup PreloadedClass;
            public DateTime PreloadedStamp;
            public long PreloadedLength;
            public StudentsPage.StudentViewState StudentsState;
            /// <summary>切走该标签时暂存的撤销/重做历史，切回时恢复到 AppState。</summary>
            public AppState.UndoHistorySnapshot UndoHistory;
            public TabViewItem Item;

            public string DisplayName
            {
                get
                {
                    if (!string.IsNullOrEmpty(DisplayNameOverride)) return DisplayNameOverride;
                    // 普通标签页始终以班级名称为准，文件名只作为班级名称为空时的兜底。
                    if (!string.IsNullOrEmpty(ClassName)) return ClassName;
                    if (!string.IsNullOrEmpty(FilePath))
                        return Path.GetFileNameWithoutExtension(FilePath);
                    return UntitledName;
                }
            }
        }

        private sealed class SessionTabInfo
        {
            public string TabId { get; set; }
            public string FilePath { get; set; }
            public string UntitledName { get; set; }
            public string SpecialName { get; set; }
            public string ClassId { get; set; }
            public string RecoveryPath { get; set; }
            public bool IsDirty { get; set; }
            public string PageTag { get; set; } = "seating";
        }

        private sealed class SessionState
        {
            public int Version { get; set; } = 4;
            public List<SessionTabInfo> Tabs { get; set; } = [];
            public int ActiveIndex { get; set; }
            public string AutoSaveTabId { get; set; }
        }

        private readonly List<DocumentTab> _tabs = [];
        private DocumentTab _activeTab;
        private bool _suppressTabSelection;
        private readonly AsyncOperationGate _tabOperationGate = new();
        private readonly AsyncOperationGate _historyOperationGate = new();
        private bool _suppressNavSelection;
        private string _currentPageTag = "seating";
        private int _untitledCounter = 2;
        private bool _restoredFromAutoSave;
        private AutoSaveMetadata _startupAutoSaveMetadata;
        private bool _startupPreservedOtherAutoSave;
        private string _autoSaveTabId;
        private bool _tabsInitialized;
        private string _startupFilePath;
        private string _pendingConfigLoadWarning;
        private static readonly string TabRecoveryDirectory = Path.Combine(
            Path.GetDirectoryName(AppSettings.GetDefaultConfigPath()) ?? Path.GetTempPath(), "tabs");
        private static readonly string SessionStatePath = Path.Combine(
            Path.GetDirectoryName(AppSettings.GetDefaultConfigPath()) ?? Path.GetTempPath(), "session.json");

        public MainWindow(string arguments)
        {
            InitializeComponent();

            // 标题栏保持固定短标题：班级名与文件名在标签页和命令栏里展示，
            // 过长的窗口标题在窄窗口下会被系统压成竖排换行。
            Title = "班级排座系统";
            _hwnd = WindowNative.GetWindowHandle(this);
            CrashGuard.Start();
            AppSettings settings = AppSettings.Load(AppSettings.GetDefaultConfigPath());
            if (settings.LoadFailed)
            {
                // 延后到启动恢复提示都生成后再追加显示，避免被后续提示覆盖。
                _pendingConfigLoadWarning = "配置文件读取失败（" + (settings.LoadError ?? "未知原因")
                    + "），本次使用默认设置；下次保存配置前会自动备份原文件。";
            }
            string dataMigrationNotice = MigrateLegacyDataIfNeeded(settings);
            CleanupOrphanedTempFiles(settings);
            ApplyThemeMode(settings);
            RootGrid.ActualThemeChanged += (_, _) => { ApplyTitleBarTheme(); };
            RootGrid.SizeChanged += RootGrid_SizeChanged;
            AppWindow.Changed += AppWindow_Changed;
            TrySetWindowIcon();
            RestoreWindowBounds(settings);
            TrySetMinimumWindowSize();
            TryApplyBackdrop();

            _state = new AppState(settings);
            _state.StatusMessage += OnStatusMessage;
            _state.StatusTooltipChanged += OnStatusTooltip;
            _state.SeatingChanged += OnSeatingChanged;
            _state.ClassChanged += OnClassChanged;
            _state.DirtyChanged += OnDirtyChanged;
            _state.AutoSaveStateChanged += OnAutoSaveStateChanged;
            _state.DocumentInfoChanged += UpdateStatus;
            _state.ThemeChanged += () => ApplyThemeMode(_state.Settings);
            _state.Settings.Changed += OnSettingsChanged;

            RestoreInitialClass(arguments);
            // 启动/命令行里给了打不开的参数时必须说明，否则用户只会看到“程序正常启动、文件没打开”。
            AppendStartupInfo(LaunchArgumentHelper.BuildArgumentNotice(ScanSeatArgument(arguments)));
            // 单实例转发没生效（另一实例正在运行但仍开出了新窗口）时，两个窗口共用同一份自动保存与
            // 会话文件，后写入的一方覆盖前者；不说明的话用户只会看到“改动莫名少了”。
            if (CrashGuard.HasOtherLiveInstance) AppendStartupInfo(RecoveryNoticeText.OtherInstanceNote);
            CleanupStaleTabRecovery();
            AddInitialTab();
            ShowLoadWarningsForCurrent();
            ShowDataMigrationNotice(dataMigrationNotice);
            if (!string.IsNullOrEmpty(_pendingConfigLoadWarning))
            {
                AppendStartupInfo(_pendingConfigLoadWarning);
                _pendingConfigLoadWarning = null;
            }
            ShowConfigSaveWarningIfAny();

            AddKeyboardAccelerators();
            this.Closed += MainWindow_Closed;
            this.AppWindow.Closing += AppWindow_Closing;

            _presentation = new PresentationMode(this);
            _presentation.RegisterChrome(TopBar);
            _presentation.RegisterChrome(DocTabs);
            _presentation.RegisterChrome(StatusBar);

            NavigationViewItem seating = FindNavItem("seating");
            if (seating != null) Nav.SelectedItem = seating;
            ShowPage("seating");
            UpdateStatus();
            UpdateAutoSaveStatus();
            if (CrashGuard.PreviousExitAbnormal)
                DispatcherQueue.TryEnqueue(ShowCrashRecoveryPrompt);
        }

        /// <summary>清理上次异常中断时遗留的自动保存/会话清单原子写入临时文件，避免目录堆积和误读。</summary>
        private static void CleanupOrphanedTempFiles(AppSettings settings)
        {
            try
            {
                string autoSave = settings == null ? null : settings.GetAutoSavePath();
                if (!string.IsNullOrEmpty(autoSave))
                {
                    AutoSaveProvenance.CleanupOrphanedTempFiles(Path.GetDirectoryName(autoSave),
                        Path.GetFileName(autoSave), IsProcessAlive);
                    AutoSaveProvenance.CleanupStaleWriteProbeFiles(Path.GetDirectoryName(autoSave),
                        IsProcessAlive);
                }
                AutoSaveProvenance.CleanupOrphanedTempFiles(Path.GetDirectoryName(SessionStatePath),
                    Path.GetFileName(SessionStatePath), IsProcessAlive);
                string configPath = AppSettings.GetDefaultConfigPath();
                string configDir = Path.GetDirectoryName(configPath);
                if (!string.IsNullOrEmpty(configDir))
                {
                    AutoSaveProvenance.CleanupOrphanedTempFiles(configDir,
                        Path.GetFileName(configPath), IsProcessAlive);
                    AutoSaveProvenance.CleanupOrphanedTempFiles(configDir,
                        Path.GetFileName(CrashGuard.LockPath), IsProcessAlive);
                    AutoSaveProvenance.CleanupStaleWriteProbeFiles(configDir, IsProcessAlive);
                }
                // 未打包单实例转发的交接文件写在 LocalAppData 根目录（activation-<pid>-<ticks>-<guid>.txt），
                // 名称不是原子写入的 “.<pid>.<guid>.tmp” 结构，前缀清理识别不了，必须单独按存活/超期判定。
                ActivationHandoff.CleanupStaleHandoffFiles(IsProcessAlive);
                AutoSaveProvenance.CleanupOrphanedTempFilesByPrefix(TabRecoveryDirectory,
                    "tab-", IsProcessAlive);
                // 自动备份目录里可能留下原子写入的 .seat.<pid>.<guid>.tmp 与 .bak，
                // 以及可写性探测的 .write-probe-*；这些都不是备份，堆积会让“保留 N 份”与实际文件数对不上。
                string backupDir = GetBackupDirForCleanup(settings);
                if (!string.IsNullOrEmpty(backupDir)
                    && !string.Equals(Path.GetFullPath(backupDir),
                        Path.GetFullPath(configDir ?? ""), StringComparison.OrdinalIgnoreCase))
                {
                    AutoSaveProvenance.CleanupOrphanedBackupTempFiles(backupDir, IsProcessAlive);
                    AutoSaveProvenance.CleanupStaleWriteProbeFiles(backupDir, IsProcessAlive);
                }
            }
            catch (Exception ex)
            {
                CrashLog.Note("CleanupOrphanedTempFiles", ex.ToString());
            }
        }

        /// <summary>备份目录可能指向无效路径；清理属于附加动作，不能因此影响启动。</summary>
        private static string GetBackupDirForCleanup(AppSettings settings)
        {
            try { return settings?.GetBackupDirectory(); }
            catch { return null; }
        }

        private static bool IsProcessAlive(int pid)
        {
            if (pid == Environment.ProcessId) return true;
            try
            {
                using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
                return !process.HasExited;
            }
            catch (ArgumentException)
            {
                return false;
            }
            catch
            {
                // 无法确认时保守视为仍在运行，宁可暂不清理也不误删其他实例正在写的临时文件。
                return true;
            }
        }

        private void TrySetWindowIcon()
        {
            try
            {
                string icon = Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico");
                if (File.Exists(icon)) AppWindow.SetIcon(icon);
            }
            catch
            {
                // 图标只是外观，缺失或格式异常时保持系统默认图标。
            }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);

        /// <summary>当前窗口的 DPI 缩放比例（100% = 1.0），用于把界面 DIP 换算成 AppWindow 使用的物理像素。</summary>
        private double WindowScale
        {
            get
            {
                try
                {
                    uint dpi = GetDpiForWindow(_hwnd);
                    if (dpi >= 72) return dpi / 96.0;
                }
                catch
                {
                    // 取不到 DPI 时按 100% 处理。
                }
                return 1.0;
            }
        }

        private void TrySetMinimumWindowSize()
        {
            try
            {
                OverlappedPresenter presenter = AppWindow.Presenter as OverlappedPresenter;
                if (presenter == null) return;
                DisplayArea area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary);
                RectInt32 work = area?.WorkArea ?? new RectInt32(0, 0, int.MaxValue, int.MaxValue);
                double scale = WindowScale;
                int preferredWidth = (int)Math.Round(960 * scale);
                int preferredHeight = (int)Math.Round(600 * scale);
                presenter.PreferredMinimumWidth = work.Width > 0 ? Math.Min(preferredWidth, work.Width) : preferredWidth;
                presenter.PreferredMinimumHeight = work.Height > 0 ? Math.Min(preferredHeight, work.Height) : preferredHeight;
            }
            catch
            {
                // 旧系统不支持最小尺寸设置时保持默认行为。
            }
        }

        private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
        {
            if (_updatingWindowConstraints || _closingConfirmed) return;
            _updatingWindowConstraints = true;
            try { TrySetMinimumWindowSize(); }
            finally { _updatingWindowConstraints = false; }
        }

        /// <summary>第二个实例转来的激活：把已有窗口带到前台并打开指定文件。</summary>
        public void HandleActivation(string arguments)
        {
            try
            {
                Activate();
                LaunchArgumentHelper.SeatArgumentScan scan = ScanSeatArgument(arguments);
                string path = scan.FirstSeatPath;
                if (!string.IsNullOrEmpty(path)) OpenFile(path);
                AppendStartupInfo(LaunchArgumentHelper.BuildArgumentNotice(scan));
            }
            catch (Exception ex)
            {
                CrashLog.Note("HandleActivation", ex.ToString());
                ShowStartupInfo("处理外部打开请求失败：" + UserErrorText.Describe(ex, "打开外部文件"));
            }
        }

        private void RestoreWindowBounds(AppSettings settings)
        {
            try
            {
                AppWindow appWindow = AppWindow;
                double savedScale = settings != null && settings.WindowDpi >= 72
                    ? settings.WindowDpi / 96.0 : 1.0;
                if (settings != null && settings.WindowWidth >= 480 && settings.WindowHeight >= 360)
                {
                    // 先落到保存位置，让 Windows 完成目标显示器的 DPI 切换，再按目标 DPI 换算尺寸。
                    appWindow.MoveAndResize(new RectInt32(settings.WindowX, settings.WindowY,
                        settings.WindowWidth, settings.WindowHeight));
                    double targetScale = WindowScale;
                    int width = Math.Max(1, (int)Math.Round(settings.WindowWidth * targetScale / savedScale));
                    int height = Math.Max(1, (int)Math.Round(settings.WindowHeight * targetScale / savedScale));
                    RectInt32 saved = new(settings.WindowX, settings.WindowY, width, height);
                    DisplayArea area = DisplayArea.GetFromRect(saved, DisplayAreaFallback.Primary);
                    RectInt32 work = area?.WorkArea ?? new RectInt32(0, 0, width, height);
                    int minWidth = Math.Min((int)Math.Round(960 * targetScale), work.Width);
                    int minHeight = Math.Min((int)Math.Round(600 * targetScale), work.Height);
                    width = Math.Max(minWidth, Math.Min(width, work.Width));
                    height = Math.Max(minHeight, Math.Min(height, work.Height));
                    int left = Math.Max(work.X, Math.Min(saved.X, work.X + work.Width - width));
                    int top = Math.Max(work.Y, Math.Min(saved.Y, work.Y + work.Height - height));
                    RectInt32 bounds = new(left, top, width, height);
                    appWindow.MoveAndResize(bounds);
                    if (settings.WindowState == "Maximized")
                    {
                        OverlappedPresenter presenter = appWindow.Presenter as OverlappedPresenter;
                        presenter?.Maximize();
                    }
                    return;
                }
                CenterDefaultSize(appWindow);
            }
            catch (Exception ex)
            {
                CrashLog.Note("RestoreWindowBounds", ex.ToString());
            }
        }

        private void CenterDefaultSize(AppWindow appWindow)
        {
            DisplayArea area = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary);
            double scale = WindowScale;
            RectInt32 work = area?.WorkArea ?? new RectInt32(0, 0,
                (int)Math.Round(1320 * scale), (int)Math.Round(880 * scale));
            int minWidth = Math.Min((int)Math.Round(960 * scale), work.Width);
            int minHeight = Math.Min((int)Math.Round(600 * scale), work.Height);
            int maxWidth = Math.Max(minWidth, work.Width - 40);
            int maxHeight = Math.Max(minHeight, work.Height - 40);
            int width = Math.Max(minWidth, Math.Min((int)Math.Round(1320 * scale), maxWidth));
            int height = Math.Max(minHeight, Math.Min((int)Math.Round(880 * scale), maxHeight));
            appWindow.MoveAndResize(new RectInt32(
                work.X + (work.Width - width) / 2,
                work.Y + (work.Height - height) / 2,
                width, height));
        }

        private void SaveWindowBounds()
        {
            try
            {
                AppWindow appWindow = AppWindow;
                OverlappedPresenter presenter = appWindow.Presenter as OverlappedPresenter;
                if (presenter == null) return;
                if (presenter.State == OverlappedPresenterState.Maximized)
                {
                    _state.Settings.WindowState = "Maximized";
                    _state.Settings.WindowDpi = (int)Math.Round(WindowScale * 96);
                    return;
                }
                // 最小化时系统返回占位位置与尺寸（-32000、160×28），写入会破坏下次启动的窗口位置。
                if (presenter.State != OverlappedPresenterState.Restored) return;
                SizeInt32 size = appWindow.Size;
                if (size.Width < 480 || size.Height < 360) return;
                PointInt32 position = appWindow.Position;
                _state.Settings.WindowState = "Normal";
                _state.Settings.WindowX = position.X;
                _state.Settings.WindowY = position.Y;
                _state.Settings.WindowWidth = size.Width;
                _state.Settings.WindowHeight = size.Height;
                _state.Settings.WindowDpi = (int)Math.Round(WindowScale * 96);
            }
            catch (Exception ex)
            {
                CrashLog.Note("SaveWindowBounds", ex.ToString());
            }
        }

        private void ApplyThemeMode(AppSettings settings)
        {
            ElementTheme theme = ElementTheme.Default;
            if (settings != null)
            {
                if (settings.ThemeMode == "Light") theme = ElementTheme.Light;
                else if (settings.ThemeMode == "Dark") theme = ElementTheme.Dark;
            }
            RootGrid.RequestedTheme = theme;
            ApplyTitleBarTheme();
        }

        private async void ShowCrashRecoveryPrompt()
        {
            try
            {
                bool hasAutoSave = File.Exists(_state.AutoSavePath);
                string backupDir = _state.Settings.GetBackupDirectory();
                // 文案按“实际恢复了什么”给结论：自动保存属于别的标签、或本次按磁盘文件打开时，
                // 不能写成“已恢复最近的修改”，否则用户会以为未保存内容已经回到当前窗口。
                string message = RecoveryNoticeText.Build(_startupPreservedOtherAutoSave,
                    _restoredFromAutoSave, hasAutoSave);

                // 复用顶部行内提示条，避免浮层遮挡导航栏底部的全局入口。
                StartupInfo.Title = RecoveryNoticeText.InfoBarTitle;
                StartupInfo.Severity = InfoBarSeverity.Warning;
                StartupInfo.Message = message;
                StartupInfo.IsOpen = true;

                ContentDialog dialog = new()
                {
                    XamlRoot = this.Content.XamlRoot,
                    Title = RecoveryNoticeText.DialogTitle,
                    Content = new TextBlock
                    {
                        Text = RecoveryNoticeText.DialogBody(message, backupDir),
                        TextWrapping = TextWrapping.Wrap
                    },
                    PrimaryButtonText = "打开备份目录",
                    CloseButtonText = "知道了",
                    DefaultButton = ContentDialogButton.Primary
                };
                ContentDialogResult result = await DialogHelper.ShowAsync(dialog);
                if (result == ContentDialogResult.Primary)
                {
                    Directory.CreateDirectory(backupDir);
                    Process.Start(new ProcessStartInfo { FileName = backupDir, UseShellExecute = true })?.Dispose();
                }
            }
            catch (Exception ex)
            {
                CrashLog.Note("ShowCrashRecoveryPrompt", ex.ToString());
            }
        }

        private void TryApplyBackdrop()
        {
            try
            {
                if (MicaController.IsSupported())
                {
                    SystemBackdrop = new MicaBackdrop { Kind = MicaKind.BaseAlt };
                    RootGrid.Background = new SolidColorBrush(Colors.Transparent);
                    return;
                }
                SystemBackdrop = new DesktopAcrylicBackdrop();
                RootGrid.Background = new SolidColorBrush(Colors.Transparent);
            }
            catch
            {
                // Win10 或远程桌面等不支持系统材质时退回纯色页面背景，避免透明穿透。
                SystemBackdrop = null;
                RootGrid.Background = Application.Current.Resources["ApplicationPageBackgroundThemeBrush"] as Brush;
            }
        }

        private void ApplyTitleBarTheme()
        {
            try
            {
                AppWindowTitleBar bar = AppWindow.TitleBar;
                if (bar == null || !AppWindowTitleBar.IsCustomizationSupported()) return;
                bool dark = RootGrid.ActualTheme == ElementTheme.Dark
                    || (RootGrid.ActualTheme == ElementTheme.Default
                        && Application.Current.RequestedTheme == ApplicationTheme.Dark);
                Color fg = dark ? Colors.White : Colors.Black;
                bar.ButtonBackgroundColor = Colors.Transparent;
                bar.ButtonInactiveBackgroundColor = Colors.Transparent;
                bar.ButtonForegroundColor = fg;
                bar.ButtonInactiveForegroundColor = dark
                    ? Color.FromArgb(255, 150, 150, 150)
                    : Color.FromArgb(255, 110, 110, 110);
                bar.ButtonHoverBackgroundColor = dark
                    ? Color.FromArgb(40, 255, 255, 255)
                    : Color.FromArgb(24, 0, 0, 0);
                bar.ButtonHoverForegroundColor = fg;
                bar.ButtonPressedBackgroundColor = dark
                    ? Color.FromArgb(64, 255, 255, 255)
                    : Color.FromArgb(48, 0, 0, 0);
                bar.ButtonPressedForegroundColor = fg;
            }
            catch (Exception ex)
            {
                CrashLog.Note("ApplyTitleBarTheme", ex.ToString());
            }
        }

        /// <summary>
        /// 窗口变窄时把导航栏折叠成图标条并收起命令栏上下文，把横向空间让给页面内容；
        /// 变宽后恢复文字导航。只在跨越阈值时切换，避免覆盖用户手动收起导航的操作。
        /// </summary>
        private void RootGrid_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            if (Nav == null) return;
            bool compact = e.NewSize.Width < 1100;
            if (compact == _navAutoCompact) return;
            _navAutoCompact = compact;
            Nav.PaneDisplayMode = compact
                ? NavigationViewPaneDisplayMode.LeftCompact
                : NavigationViewPaneDisplayMode.Left;
            Nav.IsPaneOpen = !compact;
            if (BarSubtitle != null)
                BarSubtitle.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        }

        #region 启动恢复

        private void RestoreInitialClass(string arguments)
        {
            string startupFile = FindSeatArgument(arguments);
            if (!string.IsNullOrEmpty(startupFile))
            {
                if (File.Exists(startupFile))
                {
                    try
                    {
                        ClassGroup diskClass = ClassFileService.Load(startupFile);
                        ClassGroup newerAutoSave = TryLoadNewerAutoSave(diskClass, startupFile, out string autoSaveLoadError);
                        if (newerAutoSave == null)
                        {
                            // 全局自动保存可能属于上一个活动标签（另一个班级/标签）：必须在
                            // SetClass 调度自动保存前先转存为该标签的恢复副本，否则约 1 秒后会被启动文件覆盖。
                            PreserveOtherSessionAutoSave(startupFile, diskClass);
                        }
                        if (!_state.SetClass(newerAutoSave ?? diskClass, startupFile))
                        {
                            string failed = "指定的班级文件无法打开：" + startupFile;
                            if (!string.IsNullOrEmpty(autoSaveLoadError))
                                failed += "\n\n另：检测到自动保存文件但读取失败：" + autoSaveLoadError;
                            ShowStartupInfo(failed);
                        }
                        else
                        {
                            _startupFilePath = startupFile;
                            if (newerAutoSave != null)
                            {
                                // 自动保存里有同一班级未保存的最新修改：保留脏标记，避免立刻被旧文件覆盖。
                                _restoredFromAutoSave = true;
                                _state.MarkDirty();
                                ShowStartupInfo("检测到该班级有未保存的自动保存内容，已恢复最新修改；确认无误后请保存。");
                            }
                            else if (!string.IsNullOrEmpty(autoSaveLoadError))
                            {
                                // 不能静默按旧磁盘文件打开：较新的自动保存可能含有未保存修改，必须让用户知情。
                                ShowStartupInfo("检测到自动保存文件，但读取失败，已按磁盘文件打开：\n"
                                    + autoSaveLoadError
                                    + "\n\n如自动保存中有未保存修改，请先备份自动保存文件或自动备份目录后再保存当前班级。");
                            }
                            return;
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("RestoreInitialClass.StartupFile", ex.ToString());
                        ShowStartupInfo("指定的班级文件无法读取："
                            + UserErrorText.Describe(ex, "读取班级文件", startupFile)
                            + "，已尝试恢复上次工作内容。");
                    }
                }
                else
                {
                    // 带上具体路径：多个入口（双击、命令行、拖到快捷方式）都可能给出不同文件，只说“指定的文件”无从核对。
                    ShowStartupInfo("指定的班级文件不存在，已尝试恢复上次工作内容。\n" + startupFile);
                }
            }

            SessionState startupSession = ReadSessionState();
            // 空会话是用户明确关闭全部标签后的合法状态，不能再被旧自动保存复活。
            if (startupSession != null && startupSession.Tabs.Count == 0)
            {
                _state.CreateNewClass(false);
                return;
            }

            // 实时自动保存文件优先：启动时直接恢复上次退出时的完整状态（座位、快照、规则）。
            string autoSave = _state.Settings.GetAutoSavePath();
            if (File.Exists(autoSave))
            {
                try
                {
                    ClassGroup cls = ClassSeating.Services.ClassFileService.Load(autoSave);
                    // 不在这里沿用 LastClassFile：自动保存文件可能来自未命名标签页，
                    // 绑错路径会让后续保存直接覆盖另一个班级文件。真正的文件路径
                    // 由 TryRestoreSessionTabs 按活动标签页的清单与来源元数据重新挂接。
                    _startupAutoSaveMetadata = AutoSaveProvenance.Read(autoSave);
                    _state.SetClass(cls, null);
                    _restoredFromAutoSave = true;
                    _state.RaiseStatus("已从自动保存恢复上次工作内容");
                    return;
                }
                catch (Exception ex)
                {
                    CrashLog.Note("RestoreInitialClass.AutoSave", ex.ToString());
                    ShowStartupInfo("自动保存文件无法读取（"
                        + UserErrorText.Describe(ex, "读取自动保存", autoSave) + "），已尝试旧的恢复副本。");
                }
            }

            // 只有没有多标签会话的旧版本才使用全局旧版恢复副本，
            // 避免它覆盖当前会话中各标签自己的恢复内容。
            if (startupSession == null)
            {
                string recovery = AppSettings.GetSessionRecoveryPath();
                if (File.Exists(recovery))
                {
                    try
                    {
                        ClassGroup cls = ClassSeating.Services.ClassFileService.Load(recovery);
                        // 旧版恢复副本没有来源元数据：只有与 LastClassFile 属于同一班级时才绑定路径，
                        // 否则保持“未保存/未绑定文件”，避免后续保存覆盖另一个班级的文件。
                        string source = _state.Settings.LastClassFile;
                        string path = null;
                        string fileClassId = null;
                        if (!string.IsNullOrEmpty(source) && File.Exists(source))
                        {
                            try
                            {
                                ClassGroup sourceClass = ClassSeating.Services.ClassFileService.Load(source);
                                fileClassId = sourceClass?.Id;
                            }
                            catch (Exception ex)
                            {
                                CrashLog.Note("RestoreInitialClass.SourceProbe", ex.ToString());
                            }
                        }
                        path = AutoSaveProvenance.SelectLegacyRecoveryPath(cls.Id, source, fileClassId);
                        _state.SetClass(cls, path);
                        _restoredFromAutoSave = true;
                        if (path == null && !string.IsNullOrEmpty(source) && File.Exists(source))
                            _state.RaiseStatus("已恢复上次工作内容（未绑定原文件路径，请确认所属班级后保存）");
                        return;
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("RestoreInitialClass.Recovery", ex.ToString());
                        ShowStartupInfo("上次工作区恢复副本无法读取（"
                            + UserErrorText.Describe(ex, "读取恢复副本", recovery) + "），已新建班级。");
                    }
                }
            }

            _state.CreateNewClass(startupSession == null);
        }

        /// <summary>
        /// 命令行/双击打开某个班级文件时，如果全局自动保存属于同一班级且包含未保存修改，
        /// 返回自动保存内容；否则返回 null 表示以磁盘文件为准。
        /// </summary>
        private ClassGroup TryLoadNewerAutoSave(ClassGroup diskClass, string filePath, out string loadError)
        {
            loadError = null;
            if (diskClass == null || string.IsNullOrEmpty(filePath) || _state == null) return null;
            try
            {
                string autoSave = _state.Settings.GetAutoSavePath();
                if (!File.Exists(autoSave) || !File.Exists(filePath)) return null;
                DateTime autoWriteUtc = File.GetLastWriteTimeUtc(autoSave);
                DateTime targetWriteUtc = File.GetLastWriteTimeUtc(filePath);
                AutoSaveMetadata metadata = AutoSaveProvenance.Read(autoSave);
                string metaPath = AutoSaveProvenance.GetMetadataPath(autoSave);
                bool hasMetaFile = !string.IsNullOrEmpty(metaPath) && File.Exists(metaPath);
                ClassGroup auto = ClassFileService.Load(autoSave);
                if (auto == null || !ClassIdsMatch(auto.Id, diskClass.Id)) return null;

                SessionState session = ReadSessionState();
                string sessionTabId = session?.AutoSaveTabId;
                string sessionTabFilePath = null;
                bool sessionDirtyMatchingTab = false;
                if (session?.Tabs != null && !string.IsNullOrEmpty(sessionTabId))
                {
                    foreach (SessionTabInfo spec in session.Tabs)
                    {
                        if (spec == null || !string.Equals(spec.TabId, sessionTabId, StringComparison.Ordinal))
                            continue;
                        sessionTabFilePath = spec.FilePath;
                        sessionDirtyMatchingTab = spec.IsDirty && PathsEqual(spec.FilePath, filePath);
                        break;
                    }
                }
                // 元数据文件存在但无法解析/正文哈希不一致时不能退回“无元数据”的旧版会话兜底；
                // 只有真正的旧版无 meta 场景才允许按会话凭证兼容恢复。
                bool allowed = AutoSaveProvenance.CanRestoreForTarget(
                    metadata, hasMetaFile, filePath, diskClass.Id, auto.Id,
                    autoWriteUtc, targetWriteUtc, sessionTabId, sessionTabFilePath,
                    sessionDirtyMatchingTab);
                if (!allowed || !AutoSaveDiffersFromFile(filePath)) return null;
                auto.Classroom ??= new Classroom(6, 8);
                auto.Classroom.EnsureDeskmateGroups();
                return auto;
            }
            catch (Exception ex)
            {
                CrashLog.Note("TryLoadNewerAutoSave", ex.ToString());
                loadError = UserErrorText.Describe(ex, "读取自动保存", _state?.Settings?.GetAutoSavePath());
                return null;
            }
        }

        /// <summary>
        /// 启动时携带启动文件且全局自动保存不属于它时，把自动保存转存到原会话标签的恢复副本并置脏，
        /// 避免随后 SetClass 调度的实时自动保存覆盖掉其他标签未保存的修改。
        /// </summary>
        private bool PreserveOtherSessionAutoSave(string startupFile, ClassGroup diskClass)
        {
            if (string.IsNullOrEmpty(startupFile) || diskClass == null || _state == null) return false;
            try
            {
                string autoSave = _state.Settings.GetAutoSavePath();
                if (!File.Exists(autoSave)) return false;
                AutoSaveMetadata metadata = AutoSaveProvenance.Read(autoSave);
                ClassGroup autoClass;
                try { autoClass = ClassFileService.Load(autoSave); }
                catch (Exception ex)
                {
                    CrashLog.Note("PreserveOtherSessionAutoSave.Load", ex.ToString());
                    return false;
                }
                if (autoClass == null) return false;
                string autoClassId = !string.IsNullOrWhiteSpace(autoClass.Id)
                    ? autoClass.Id
                    : (metadata != null ? metadata.ClassId : null);
                if (string.IsNullOrWhiteSpace(autoClassId)) return false;

                SessionState session = ReadSessionState();
                bool explicitEmpty = session != null && session.Tabs != null && session.Tabs.Count == 0;
                List<AutoSaveSessionTab> tabs = [];
                if (session != null && session.Tabs != null)
                {
                    foreach (SessionTabInfo spec in session.Tabs)
                    {
                        if (spec == null) continue;
                        DateTime? recoveryWrite = null;
                        if (!string.IsNullOrEmpty(spec.RecoveryPath))
                        {
                            try
                            {
                                if (File.Exists(spec.RecoveryPath))
                                    recoveryWrite = File.GetLastWriteTimeUtc(spec.RecoveryPath);
                            }
                            catch { }
                        }
                        tabs.Add(new AutoSaveSessionTab
                        {
                            TabId = spec.TabId,
                            FilePath = spec.FilePath,
                            ClassId = spec.ClassId,
                            RecoveryPath = spec.RecoveryPath,
                            IsDirty = spec.IsDirty,
                            RecoveryWriteUtc = recoveryWrite
                        });
                    }
                }
                DateTime autoWriteUtc;
                try { autoWriteUtc = File.GetLastWriteTimeUtc(autoSave); }
                catch { autoWriteUtc = DateTime.MinValue; }

                StartupAutoSaveDecision decision = AutoSaveProvenance.DecideStartupFileAutoSave(
                    startupFile, diskClass.Id, autoClassId, metadata, tabs,
                    session?.AutoSaveTabId, autoWriteUtc, explicitEmpty);
                if (!decision.Preserve) return false;

                SessionTabInfo owner = null;
                if (!string.IsNullOrEmpty(decision.OwnerTabId) && session?.Tabs != null)
                {
                    owner = session.Tabs.Find(t => t != null
                        && string.Equals(t.TabId, decision.OwnerTabId, StringComparison.Ordinal));
                    if (owner == null) return false;
                    // 写入恢复副本/ClassId 前再次核对标签身份：元数据存在时班级与来源路径都必须一致，
                    // 旧版无元数据时标签记录的班级 Id 也必须与自动保存班级一致，避免挂错标签后串写正式文件。
                    if (!AutoSaveProvenance.OwnerMatchesAutoSave(owner.ClassId, owner.FilePath,
                            autoClassId, metadata))
                    {
                        CrashLog.Note("PreserveOtherSessionAutoSave",
                            "标签身份与自动保存不一致，放弃绑定：" + owner.TabId);
                        return false;
                    }
                    // 同一路径但班级身份不同（文件内容已被替换）时，不能继续绑定启动文件路径；
                    // 转为无路径恢复标签，避免随后被启动文件路径的标签去重逻辑误删。
                    if (!string.IsNullOrEmpty(owner.FilePath)
                        && PathsEqual(owner.FilePath, startupFile)
                        && !ClassIdsMatch(owner.ClassId, diskClass.Id))
                    {
                        owner.FilePath = null;
                        if (string.IsNullOrWhiteSpace(owner.UntitledName))
                            owner.UntitledName = string.IsNullOrWhiteSpace(autoClass.Name)
                                ? "恢复的班级" : autoClass.Name;
                    }
                }
                else if (decision.AddRecoveryTab)
                {
                    session ??= new SessionState();
                    session.Tabs ??= [];
                    string recoveryTabId = metadata != null && !string.IsNullOrWhiteSpace(metadata.TabId)
                        && !session.Tabs.Exists(t => t != null
                            && string.Equals(t.TabId, metadata.TabId, StringComparison.Ordinal))
                        ? metadata.TabId : Guid.NewGuid().ToString("N");
                    string sourcePath = metadata != null && !string.IsNullOrWhiteSpace(metadata.SourcePath)
                        ? metadata.SourcePath : null;
                    string candidateSourcePath = sourcePath != null && PathsEqual(sourcePath, startupFile)
                        ? null : sourcePath;
                    string diskClassId = null;
                    if (!string.IsNullOrEmpty(candidateSourcePath))
                    {
                        try
                        {
                            if (File.Exists(candidateSourcePath))
                            {
                                ClassGroup targetClass = ClassFileService.Load(candidateSourcePath);
                                diskClassId = targetClass?.Id;
                            }
                        }
                        catch (Exception ex)
                        {
                            CrashLog.Note("PreserveOtherSessionAutoSave.SourceProbe", ex.ToString());
                            diskClassId = null;
                        }
                    }
                    string recoveryFilePath = AutoSaveProvenance.ResolveRecoveryTabPath(
                        candidateSourcePath, autoClassId, tabs, diskClassId);
                    owner = new SessionTabInfo
                    {
                        TabId = recoveryTabId,
                        FilePath = recoveryFilePath,
                        UntitledName = string.IsNullOrWhiteSpace(autoClass.Name) ? "恢复的班级" : autoClass.Name,
                        ClassId = autoClassId,
                        RecoveryPath = null,
                        IsDirty = true,
                        PageTag = "seating"
                    };
                    session.Tabs.Add(owner);
                }
                if (owner == null) return false;

                if (decision.NeedsCopy)
                {
                    Directory.CreateDirectory(TabRecoveryDirectory);
                    string recoveryPath;
                    do
                    {
                        recoveryPath = Path.Combine(TabRecoveryDirectory,
                            "tab-" + Guid.NewGuid().ToString("N") + ".seat");
                    } while (File.Exists(recoveryPath));
                    AtomicFile.WriteAllBytes(recoveryPath, File.ReadAllBytes(autoSave), createBackup: false);
                    owner.RecoveryPath = recoveryPath;
                }
                owner.IsDirty = true;
                if (!string.IsNullOrWhiteSpace(autoClassId)) owner.ClassId = autoClassId;
                if (!TryWriteSessionState(session, "PreserveOtherSessionAutoSave"))
                {
                    CrashLog.Note("PreserveOtherSessionAutoSave",
                        "自动保存已转存为恢复副本，但标签会话写入失败：" + owner.RecoveryPath);
                    return false;
                }
                _startupPreservedOtherAutoSave = true;
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("PreserveOtherSessionAutoSave", ex.ToString());
                return false;
            }
        }

        /// <summary>直接把会话状态写回磁盘（不依赖尚未创建的标签页控件）。</summary>
        private static bool TryWriteSessionState(SessionState session, string context)
        {
            if (session == null) return false;
            try
            {
                AtomicFile.WriteAllText(SessionStatePath, JsonSerializer.Serialize(session));
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("WriteSessionState." + (context ?? ""), ex.ToString());
                return false;
            }
        }

        /// <summary>自动保存文件内容是否与磁盘正式文件不同（用于会话脏标记缺失时的兜底判断）。</summary>
        private bool AutoSaveDiffersFromFile(string filePath)
        {
            if (string.IsNullOrEmpty(filePath) || _state == null) return false;
            try
            {
                string autoSave = _state.AutoSavePath;
                if (!File.Exists(autoSave) || !File.Exists(filePath)) return false;
                byte[] left = File.ReadAllBytes(autoSave);
                byte[] right = File.ReadAllBytes(filePath);
                if (left.Length != right.Length) return true;
                for (int i = 0; i < left.Length; i++)
                    if (left[i] != right[i]) return true;
                return false;
            }
            catch (Exception ex)
            {
                // 无法确认自动保存与正式文件一致时必须保守认为“有差异”，避免丢失未保存内容。
                CrashLog.Note("AutoSaveDiffersFromFile", ex.ToString());
                return true;
            }
        }

        internal static string FindSeatArgument(string arguments)
        {
            return ScanSeatArgument(arguments).FirstSeatPath;
        }

        /// <summary>
        /// 与 FindSeatArgument 同一优先级的参数扫描：激活参数里已有 .seat 时不再看进程命令行。
        /// 返回完整分类结果，供启动提示说明“哪些参数被忽略”，避免非 .seat 文件静默无反应。
        /// </summary>
        internal static LaunchArgumentHelper.SeatArgumentScan ScanSeatArgument(string arguments)
        {
            LaunchArgumentHelper.SeatArgumentScan scan = new();
            // 激活参数优先于进程命令行：单实例转发时命令行属于第一个进程。
            if (!string.IsNullOrEmpty(arguments))
                scan.Merge(LaunchArgumentHelper.ScanSeatArguments(arguments));
            if (scan.SeatCount == 0)
            {
                List<string> tokens = [];
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 1; i < args.Length; i++) tokens.Add(args[i]);
                scan.Merge(LaunchArgumentHelper.ScanSeatTokens(tokens));
            }
            return scan;
        }

        /// <summary>
        /// 老版本默认把自动保存/备份写在程序目录；新版本默认目录改到用户数据目录后，
        /// 启动时只在未显式设置 DataDirectory 时自动把程序目录里遗留的数据按哈希校验迁移过去。
        /// </summary>
        private static string MigrateLegacyDataIfNeeded(AppSettings settings)
        {
            if (settings == null || !string.IsNullOrWhiteSpace(settings.DataDirectory)) return null;
            try
            {
                string legacyDirectory = AppContext.BaseDirectory;
                string targetDirectory = AppSettings.GetDefaultDataDirectory();
                DataMigrationReport report = DataDirectoryMigrator.MigrateLegacyData(
                    legacyDirectory, targetDirectory, DataDirectoryMigrator.DefaultLegacyRootFiles,
                    AppSettings.BackupFolderName, message => CrashLog.Note("DataDirectoryMigration", message));
                if (report.MigratedCount == 0 && report.DuplicatesCleanedCount == 0
                    && report.ConflictCount == 0 && report.FailureCount == 0)
                    return null;
                CrashLog.Note("DataDirectoryMigration", "旧位置=" + legacyDirectory + "；新位置=" + targetDirectory
                    + "；" + report.Summary);
                StringBuilder sb = new();
                if (report.MigratedCount > 0)
                {
                    sb.Append("已将旧版自动保存/备份数据（").Append(report.MigratedCount)
                        .Append(" 个文件）校验并迁移到默认数据目录：\n").Append(targetDirectory);
                }
                if (report.ConflictCount > 0)
                {
                    if (sb.Length > 0) sb.Append("\n\n");
                    sb.Append("旧位置仍有 ").Append(report.ConflictCount)
                        .Append(" 个同名但内容不同的文件，已保留原处未覆盖。");
                }
                if (report.FailureCount > 0)
                {
                    if (sb.Length > 0) sb.Append("\n\n");
                    sb.Append("旧数据迁移有 ").Append(report.FailureCount)
                        .Append(" 项未完成，旧文件已保留，可查看日志。");
                }
                return sb.ToString();
            }
            catch (Exception ex)
            {
                CrashLog.Note("DataDirectoryMigration", ex.ToString());
                return null;
            }
        }

        private void ShowDataMigrationNotice(string notice)
        {
            if (string.IsNullOrEmpty(notice)) return;
            if (StartupInfo.IsOpen && !string.IsNullOrEmpty(StartupInfo.Message))
                StartupInfo.Message = notice + "\n\n" + StartupInfo.Message;
            else
            {
                StartupInfo.Title = "提示";
                StartupInfo.Severity = InfoBarSeverity.Informational;
                StartupInfo.Message = notice;
                StartupInfo.IsOpen = true;
            }
        }

        private void AppendStartupInfo(string message)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (StartupInfo.IsOpen && !string.IsNullOrEmpty(StartupInfo.Message))
            {
                StartupInfo.Message = StartupInfo.Message + "\n\n" + message;
                return;
            }
            ShowStartupInfo(message);
        }

        private void ShowLoadWarningsForCurrent()
        {
            ClassGroup cls = _state?.Class;
            if (cls == null || cls.LoadWarnings == null || cls.LoadWarnings.Count == 0) return;
            System.Text.StringBuilder sb = new();
            sb.Append("文件已打开，但发现 ").Append(cls.LoadWarnings.Count).Append(" 处问题：");
            int shown = Math.Min(5, cls.LoadWarnings.Count);
            for (int i = 0; i < shown; i++)
                sb.Append("\n· ").Append(cls.LoadWarnings[i]);
            if (cls.LoadWarnings.Count > shown)
                sb.Append("\n…其余 ").Append(cls.LoadWarnings.Count - shown).Append(" 条未展开。");
            AppendStartupInfo(sb.ToString());
        }

        /// <summary>若最近一次配置/最近打开列表写入失败，向用户显示一次明确提示。</summary>
        private void ShowConfigSaveWarningIfAny(string messagePrefix = "配置文件写入失败（最近打开列表或应用设置可能未保存）：")
        {
            string error = _state?.ConsumeConfigSaveError();
            if (string.IsNullOrEmpty(error)) return;
            AppendStartupInfo(messagePrefix + error);
        }

        private void ShowStartupInfo(string message)
        {
            StartupInfo.Title = "提示";
            StartupInfo.Severity = InfoBarSeverity.Warning;
            StartupInfo.Message = message;
            StartupInfo.IsOpen = true;
        }

        #endregion

        #region 命令栏事件

        private async void BtnNew_Click(object sender, RoutedEventArgs e)
        {
            await Helpers.DialogHelper.RunGuardedAsync(this.Content?.XamlRoot, ClassAction.NewClass,
                async () => { await NewTabAsync(ClassAction.NewClass); });
        }

        private async void BtnOpen_Click(object sender, RoutedEventArgs e)
        {
            await Helpers.DialogHelper.RunGuardedAsync(this.Content?.XamlRoot, ClassAction.OpenClass, async () =>
            {
                string dir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                    _state.FilePath, AppSettings.GetDefaultDataDirectory());
                FileDialogResult picked = FileDialogHelper.OpenSeatFile(_hwnd, dir);
                if (!picked.Ok)
                {
                    if (!picked.Canceled) ShowStartupInfo("打开文件对话框失败：" + picked.Error);
                    return;
                }
                await OpenFileAsync(picked.Path);
            });
        }

        private void OpenFile(string path)
        {
            _ = Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                ClassAction.OpenClass, () => OpenFileAsync(path));
        }

        private async Task<bool> OpenFileAsync(string path)
        {
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(ClassAction.OpenFile));
                return false;
            }
            try { return await OpenFileCoreAsync(path); }
            finally { lease?.Dispose(); }
        }

        private async Task<bool> OpenFileCoreAsync(string path)
        {
            if (_state != null && _state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.OpenOtherClass));
                return false;
            }
            try
            {
                string fullPath = PathIdentity.NormalizePath(path) ?? Path.GetFullPath(path);
                DocumentTab existing = _tabs.Find(t =>
                    !string.IsNullOrEmpty(t.FilePath) && PathIdentity.FileEquals(t.FilePath, fullPath));
                if (existing != null)
                {
                    StartupInfo.IsOpen = false;
                    if (!ReferenceEquals(existing, _activeTab) && !await SelectTabAsync(existing)) return false;
                    _state.RaiseStatus("已切换到：" + fullPath);
                    return true;
                }

                // 先验证文件可读，避免为损坏文件创建空标签页。
                ClassGroup verified = ClassFileService.Load(fullPath);
                DateTime verifiedStamp;
                long verifiedLength;
                try
                {
                    verifiedStamp = File.GetLastWriteTimeUtc(fullPath);
                    verifiedLength = new FileInfo(fullPath).Length;
                }
                catch
                {
                    verifiedStamp = default;
                    verifiedLength = -1;
                }

                if (!await ConfirmRuleDraftBeforeLeaveAsync(ClassAction.OpenClass)) return false;
                if (!PersistActiveTab()) return false;
                DocumentTab previous = _activeTab;
                DocumentTab tab = CreateTab(fullPath, null);
                tab.PreloadedClass = verified;
                tab.PreloadedStamp = verifiedStamp;
                tab.PreloadedLength = verifiedLength;
                if (!await SelectTabAsync(tab))
                {
                    _tabs.Remove(tab);
                    TryDeleteRecovery(tab);
                    _suppressTabSelection = true;
                    DocTabs.TabItems.Remove(tab.Item);
                    DocTabs.SelectedItem = previous?.Item;
                    _suppressTabSelection = false;
                    return false;
                }
                _state.RaiseStatus("已打开：" + fullPath);
                StartupInfo.IsOpen = false;
                ShowLoadWarningsForCurrent();
                ShowConfigSaveWarningIfAny();
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("OpenFileCoreAsync", ex.ToString());
                ShowStartupInfo("打开失败：" + UserErrorText.Describe(ex, "打开班级文件", path));
                return false;
            }
        }

        private void BtnSave_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent(false);
        }

        private void BtnSaveAs_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrent(true);
        }

        private void BtnRecent_Click(object sender, RoutedEventArgs e)
        {
            MenuFlyout flyout = new();
            List<string> files = _state.Settings.GetRecentFiles();
            if (files.Count == 0)
            {
                flyout.Items.Add(new MenuFlyoutItem { Text = "（暂无最近打开的文件）", IsEnabled = false });
            }
            else
            {
                foreach (string file in files)
                {
                    string path = file;
                    bool exists = File.Exists(path);
                    MenuFlyoutSubItem item = new()
                    {
                        Text = exists
                            ? Path.GetFileName(path)
                            : Path.GetFileName(path) + "（文件已不存在）"
                    };
                    ToolTipService.SetToolTip(item, path);

                    MenuFlyoutItem open = new() { Text = ClassDocumentFeedback.OpenMenuLabel(exists), IsEnabled = exists };
                    open.Click += async (_, _) =>
                    {
                        await Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                            "打开最近班级", async () =>
                        {
                            if (!File.Exists(path))
                            {
                                ShowStartupInfo(ClassDocumentFeedback.MissingFileStatus(path));
                                return;
                            }
                            await OpenFileAsync(path);
                        });
                    };
                    item.Items.Add(open);
                    MenuFlyoutItem reveal = new()
                    {
                        Text = ShortcutConsistency.ButtonTooltip("在文件夹中显示",
                            ClassDocumentFeedback.RevealReason(exists,
                                Directory.Exists(Path.GetDirectoryName(path)))),
                        IsEnabled = exists
                    };
                    reveal.Click += (_, _) => { RevealInExplorer(path); };
                    item.Items.Add(reveal);
                    MenuFlyoutItem copy = new() { Text = "复制文件路径" };
                    copy.Click += (_, _) => { CopyText(path); };
                    item.Items.Add(copy);
                    item.Items.Add(new MenuFlyoutSeparator());
                    MenuFlyoutItem remove = new() { Text = "从列表移除" };
                    remove.Click += (_, _) => { RemoveRecentFile(path); };
                    item.Items.Add(remove);

                    flyout.Items.Add(item);
                }
                flyout.Items.Add(new MenuFlyoutSeparator());
                MenuFlyoutItem clear = new() { Text = "清除最近打开记录" };
                clear.Click += (_, _) =>
                {
                    string previous = _state.Settings.RecentFiles;
                    _state.Settings.RecentFiles = "";
                    if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string error))
                    {
                        _state.Settings.RecentFiles = previous;
                        ShowStartupInfo(ClassDocumentFeedback.ConfigWriteFailed("清除最近打开记录", error));
                        return;
                    }
                    _state.RaiseStatus("已清除最近打开记录");
                };
                flyout.Items.Add(clear);
            }
            // 溢出菜单里的按钮关闭后不一定能作为浮出层锚点，固定挂在始终可见的“新建”按钮下方。
            flyout.ShowAt(BtnNew);
        }

        private void RemoveRecentFile(string path)
        {
            string previous = _state.Settings.RecentFiles;
            List<string> remain = _state.Settings.GetRecentFiles();
            remain.RemoveAll(x => PathIdentity.FileEquals(x, path));
            _state.Settings.RecentFiles = string.Join("|", remain);
            if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string error))
            {
                _state.Settings.RecentFiles = previous;
                ShowStartupInfo(ClassDocumentFeedback.ConfigWriteFailed("从最近打开移除", error));
                return;
            }
            _state.RaiseStatus("已从最近打开中移除：" + Path.GetFileName(path));
        }

        private async void BtnClassInfo_Click(object sender, RoutedEventArgs e)
        {
            await Helpers.DialogHelper.RunGuardedAsync(this.Content?.XamlRoot, "班级信息", async () =>
            {
                await ShowClassInfoAsync();
            });
        }

        private async Task ShowClassInfoAsync()
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return;
            }
            if (_state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.EditClassInfo));
                return;
            }
            // 与名单/座位编辑同一入口守卫：演示模式下不收集输入，避免用户填完一整张表才被拦下。
            if (_state.IsPresentationMode)
            {
                _state.RaiseStatus(ClassDocumentFeedback.PresentationBlocked(ClassAction.EditClassInfo));
                return;
            }
            ClassGroup cls = _state.Class;

            TextBox name = new() { Header = "班级名称", Text = cls.Name ?? "" };
            TextBox grade = new() { Header = "年级", Text = cls.Grade ?? "" };
            TextBox notes = new()
            {
                Header = "备注",
                Text = cls.Notes ?? "",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                Height = 96
            };

            int seated = 0;
            Classroom room = cls.Classroom;
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                    if (room.Seats[r, c].Student != null) seated++;

            TextBlock info = new()
            {
                Text = string.Format(
                    "学生 {0} 人 · 已入座 {1} 人 · 座位 {2} 排 × {3} 列 · 规则 {4} 条 · 快照 {5} 条\n创建时间：{6:yyyy-MM-dd HH:mm}\n{7}",
                    cls.Students.Count, seated, room.Rows, room.Columns,
                    cls.Rules.Count, cls.Snapshots.Count, cls.CreateTime,
                    RosterEditFeedback.ClassInfoScopeNote()),
                Style = Application.Current.Resources["CaptionTextStyle"] as Style,
                TextWrapping = TextWrapping.Wrap
            };

            StackPanel panel = new() { Spacing = 10, Width = 380 };
            panel.Children.Add(name);
            panel.Children.Add(grade);
            panel.Children.Add(notes);
            panel.Children.Add(info);

            ContentDialog dialog = new()
            {
                XamlRoot = this.Content.XamlRoot,
                Title = "班级信息",
                Content = panel,
                PrimaryButtonText = "保存",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            dialog.Opened += (_, _) =>
            {
                name.Focus(FocusState.Programmatic);
                name.SelectAll();
            };
            string editError = null;
            if (await DialogHelper.ShowAsync(dialog, message2 => editError = message2)
                != ContentDialogResult.Primary)
            {
                if (!string.IsNullOrEmpty(editError)) ShowStartupInfo("无法显示班级信息对话框：" + editError);
                return;
            }

            if (!ReferenceEquals(_state.Class, cls))
            {
                _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.EditClassInfo));
                return;
            }
            string nextName = name.Text == null ? "" : name.Text.Trim();
            string nextGrade = grade.Text == null ? "" : grade.Text.Trim();
            string nextNotes = notes.Text ?? "";
            if (UndoChangeGuard.ClassInfoUnchanged(cls, nextName, nextGrade, nextNotes))
            {
                _state.RaiseStatus(ConfirmDialogText.UnchangedStatus("班级信息"));
                return;
            }
            // 名称从有到空要单独说明，否则标签页突然改用文件名显示像是出了错。
            bool nameCleared = nextName.Length == 0 && (cls.Name ?? "").Trim().Length > 0;
            bool hadResult = _state.LastArrangeResult != null;
            if (!_state.PushUndo(ClassAction.EditClassInfo)) return;
            _state.ApplyClassInfo(nextName, nextGrade, nextNotes);
            _state.RaiseClassChanged();
            _state.RaiseStatus(RosterEditFeedback.ClassInfoSavedStatus(hadResult, nameCleared));
        }

        private async void BtnPrint_Click(object sender, RoutedEventArgs e)
        {
            if (_state == null || _state.Class == null || _state.Class.Classroom == null)
            {
                _state?.RaiseStatus(WorkflowText.NoClassStatus);
                return;
            }
            // 座位页正在预览快照时，打印与可打印网页输出的是当前布局（PNG/CSV 导出会跟随预览），
            // 不先说清就容易拿到一份和屏幕不一样的纸质座位表。
            string previewingName = "";
            bool previewingSnapshot = false;
            if (_pages.TryGetValue("seating", out FrameworkElement seatingFrame)
                && seatingFrame is SeatingPage seatingPage)
            {
                previewingSnapshot = seatingPage.IsPreviewingSnapshot;
                previewingName = seatingPage.PreviewSnapshotName;
            }
            if (previewingSnapshot)
            {
                bool keepGoing = await Helpers.DialogHelper.ConfirmAsync(
                    RootGrid?.XamlRoot ?? this.Content?.XamlRoot, "正在预览快照",
                    ConfirmDialogText.PrintWhilePreviewing(previewingName), "继续打印当前布局");
                if (!keepGoing)
                {
                    _state.RaiseStatus("已取消打印：在座位页退出快照预览后，打印的才是屏幕上的快照");
                    return;
                }
            }
            MenuFlyout flyout = new();
            MenuFlyoutItem native = new() { Text = "系统打印…" };
            ToolTipService.SetToolTip(native, "打开 Windows 打印对话框并预览当前座位表（大班级自动分页）");
            native.Click += async (_, _) =>
            {
                await Helpers.DialogHelper.RunGuardedAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    "系统打印", ShowNativePrintAsync);
            };
            MenuFlyoutItem html = new() { Text = "导出可打印网页…" };
            ToolTipService.SetToolTip(html, "把当前座位表导出为可打印网页并自动用浏览器打开");
            html.Click += (_, _) => { ExportPrintableHtml(); };
            flyout.Items.Add(native);
            flyout.Items.Add(html);
            flyout.ShowAt(BtnPrint);
        }

        private async Task ShowNativePrintAsync()
        {
            _printHelper ??= new SeatingPrintHelper(this, _state);
            if (!await _printHelper.ShowPrintUIAsync())
            {
                string reason = _printHelper.LastError;
                ShowStartupInfo((string.IsNullOrEmpty(reason) ? "系统打印不可用" : "系统打印失败：" + reason)
                    + "，已改为导出可打印网页。");
                ExportPrintableHtml();
            }
            else if (!string.IsNullOrEmpty(_printHelper.LastError))
            {
                ShowStartupInfo("打印页面渲染失败：" + _printHelper.LastError + "\n建议改用“导出可打印网页”。");
            }
        }

        private void ExportPrintableHtml()
        {
            if (_state.Class == null) return;
            Classroom room = _state.Class.Classroom;
            string dir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                _state.FilePath, AppSettings.GetDefaultDataDirectory());
            string name = ExportFileNames.Sanitize(_state.Class.Name) + "座位表.html";
            FileDialogResult picked = FileDialogHelper.SaveTextFile(_hwnd, dir, name,
                "网页文件 (*.html)\0*.html\0所有文件 (*.*)\0*.*\0\0", "html");
            if (!picked.Ok)
            {
                if (!picked.Canceled) ShowStartupInfo("选择导出位置失败：" + picked.Error);
                return;
            }
            string path = picked.Path;

            try
            {
                int studentCount = _state.Class.Students == null ? 0 : _state.Class.Students.Count;
                int ruleCount = _state.Class.Rules == null ? 0 : _state.Class.Rules.Count;
                AtomicFile.WriteAllText(path,
                    SeatingPrintableHtml.Build(room, _state.Class.Name, studentCount, ruleCount, DateTime.Now),
                    new UTF8Encoding(true), createBackup: false);
            }
            catch (Exception ex)
            {
                CrashLog.Note("ExportPrintableHtml.Write", ex.ToString());
                ShowStartupInfo("生成座位表失败：" + UserErrorText.Describe(ex, "生成座位表", path));
                return;
            }
            try
            {
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
                _state.RaiseStatus("已生成可打印座位表：" + path);
            }
            catch (Exception ex)
            {
                // 文件已成功写入，打开浏览器失败不能再误报为生成失败。
                CrashLog.Note("ExportPrintableHtml.Open", ex.ToString());
                _state.RaiseStatus("已生成可打印座位表，但无法自动打开：" + path);
                ShowStartupInfo("已生成可打印座位表：\n" + path
                    + "\n但无法自动用浏览器打开，请手动打开该文件。");
            }
        }

        private async void BtnAbout_Click(object sender, RoutedEventArgs e)
        {
            await Helpers.DialogHelper.RunGuardedAsync(this.Content?.XamlRoot, "帮助与关于", ShowAboutAsync);
        }

        private async Task ShowAboutAsync()
        {
            string version = "";
            try
            {
                System.Version v = typeof(MainWindow).Assembly.GetName().Version;
                if (v != null) version = " " + v.ToString(3);
            }
            catch (Exception ex)
            {
                CrashLog.Note("AboutVersionRead", ex.ToString());
            }

            string help = WorkflowText.AboutHelpText();

            StackPanel content = new() { Spacing = 14, MaxWidth = 480 };
            content.Children.Add(BuildAuthorHeader(version));

            TextBlock helpText = new()
            {
                Text = help,
                TextWrapping = TextWrapping.Wrap,
                Style = Application.Current.Resources["QuietTextStyle"] as Style
            };
            content.Children.Add(helpText);

            ScrollViewer scroll = new()
            {
                Content = content,
                MaxHeight = 560,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto
            };

            ContentDialog dialog = new()
            {
                Title = "帮助 / 关于",
                Content = scroll,
                CloseButtonText = "关闭",
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = this.Content.XamlRoot
            };
            string error = null;
            await Helpers.DialogHelper.ShowAsync(dialog, message => { error = message; });
            if (!string.IsNullOrEmpty(error))
                ShowStartupInfo("无法显示帮助窗口：" + error);
        }

        private UIElement BuildAuthorHeader(string version)
        {
            Grid header = new() { ColumnSpacing = 14 };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Border avatarBorder = new()
            {
                Width = 64,
                Height = 64,
                CornerRadius = new CornerRadius(32),
                Background = Application.Current.Resources["CardBackgroundFillColorDefaultBrush"] as Brush
            };
            Image avatar = new()
            {
                Width = 64,
                Height = 64,
                Stretch = Stretch.UniformToFill
            };
            // 头像随程序一起发布到 Assets\author.jpg。
            try { avatar.Source = new BitmapImage(new Uri("ms-appx:///Assets/author.jpg")); }
            catch { }
            avatarBorder.Child = avatar;
            header.Children.Add(avatarBorder);

            StackPanel info = new() { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = new()
            {
                Text = "班级排座系统 · WinUI 3" + version,
                FontSize = 16,
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
            };
            info.Children.Add(title);

            TextBlock author = new()
            {
                Text = "作者：Logy-Phenom",
                FontSize = 13
            };
            info.Children.Add(author);

            // 自己打开链接而不交给 HyperlinkButton 默认导航：默认导航打不开时既不报错也没有提示，
            // 看起来像点了没反应；地址放进悬停与读屏说明，失败时可直接手动访问。
            HyperlinkButton link = new()
            {
                Content = ExternalLinkOpener.AuthorProfileLabel,
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            string linkTip = ExternalLinkOpener.LinkTooltip(ExternalLinkOpener.AuthorProfileUrl);
            ToolTipService.SetToolTip(link, linkTip);
            AutomationProperties.SetHelpText(link, ExternalLinkOpener.AuthorProfileUrl);
            if (Application.Current.Resources.TryGetValue("AccentTextFillColorPrimaryBrush", out object linkBrush)
                && linkBrush is Brush accent)
                link.Foreground = accent;
            link.Click += (_, _) =>
            {
                if (ExternalLinkOpener.TryOpen(ExternalLinkOpener.AuthorProfileUrl, out string openError)) return;
                ShowStartupInfo(ExternalLinkOpener.FailureNote(ExternalLinkOpener.AuthorProfileUrl, openError));
            };
            info.Children.Add(link);

            Grid.SetColumn(info, 1);
            header.Children.Add(info);
            return header;
        }

        private bool SaveCurrent(bool saveAs)
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return false;
            }
            try
            {
                ClassGroup classAtStart = _state.Class;
                string path = _state.FilePath;
                if (saveAs || string.IsNullOrEmpty(path))
                {
                    string name = ExportFileNames.Sanitize(_state.Class.Name) + ".seat";
                    string dir = DefaultUserDialogDirectory.ResolveForCurrentUser(
                        path, AppSettings.GetDefaultDataDirectory());
                    FileDialogResult picked = FileDialogHelper.SaveSeatFile(_hwnd, dir, name);
                    if (!picked.Ok)
                    {
                        if (!picked.Canceled) ShowStartupInfo("打开保存对话框失败：" + picked.Error);
                        return false;
                    }
                    if (!ReferenceEquals(_state.Class, classAtStart))
                    {
                        _state.RaiseStatus("文档已切换，已取消保存");
                        return false;
                    }
                    path = PathIdentity.NormalizePath(picked.Path) ?? picked.Path;
                }
                DocumentTab conflict = _tabs.Find(t =>
                    !ReferenceEquals(t, _activeTab) && !string.IsNullOrEmpty(t.FilePath)
                    && PathIdentity.FileEquals(t.FilePath, path));
                if (conflict != null)
                {
                    ShowStartupInfo("该文件已在标签页“" + conflict.DisplayName
                        + "”中打开，不能覆盖。请先关闭该标签页，或选择其他保存路径。");
                    return false;
                }
                if (_activeTab != null) _state.AutoSaveTabId = _activeTab.Id;
                string originalClassId = _state.Class.Id;
                string adoptedClassId = null;
                if (saveAs && DocumentIdentity.NeedsNewIdentityOnSaveAs(_state.FilePath, path))
                {
                    adoptedClassId = DocumentIdentity.CreateNewId();
                    _state.Class.Id = adoptedClassId;
                }
                if (!_state.SaveToFile(path))
                {
                    if (adoptedClassId != null) _state.Class.Id = originalClassId;
                    ShowStartupInfo("保存失败："
                        + (_state.LastSaveError ?? "请检查文件是否被占用或没有写入权限。"));
                    return false;
                }
                if (_activeTab != null)
                {
                    _activeTab.FilePath = path;
                    _activeTab.ClassName = _state.Class.Name;
                    _activeTab.ClassId = _state.Class.Id;
                    _activeTab.IsDirty = false;
                    if (_activeTab.HasRecovery)
                    {
                        TryDeleteRecovery(_activeTab);
                        _activeTab.HasRecovery = false;
                    }
                    UpdateTabHeaders();
                }
                bool sessionSaved = SaveSessionState();
                UpdateStatus();
                if (!sessionSaved)
                {
                    string configError = _state.ConsumeConfigSaveError();
                    ShowStartupInfo("班级文件已保存，但标签会话写入失败。请检查数据目录写入权限。"
                        + (string.IsNullOrEmpty(configError) ? "" : "\n配置文件也写入失败：" + configError));
                    return false;
                }
                ShowConfigSaveWarningIfAny("班级文件已保存，但配置文件写入失败：");
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("SaveCurrent", ex.ToString());
                ShowStartupInfo("保存失败：" + UserErrorText.Describe(ex, "保存", _state?.FilePath));
                return false;
            }
        }

        private void RequestUndoRedo(bool redo)
        {
            _ = Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                redo ? ClassAction.Redo : ClassAction.Undo, () => UndoRedoAsync(redo));
        }

        private void BtnUndo_Click(object sender, RoutedEventArgs e)
        {
            RequestUndoRedo(false);
        }

        private void BtnRedo_Click(object sender, RoutedEventArgs e)
        {
            RequestUndoRedo(true);
        }

        /// <summary>
        /// 撤销/重做统一入口：按钮与 Ctrl+Z/Ctrl+Y 共用，可用性判断也共用
        /// <see cref="ShortcutConsistency.CanRunHistory"/>（排座中 / 忙碌 / 演示模式一律不动文档）。
        /// 规则编辑器有未应用草稿时先确认放弃（不写入撤销栈），再执行撤销/重做。
        /// </summary>
        private async Task UndoRedoAsync(bool redo)
        {
            if (_state == null) return;
            bool hasHistory = redo ? _state.CanRedo : _state.CanUndo;
            // 按钮置灰时 Ctrl+Z / Ctrl+Y 必须同样不动文档，并说清为什么（与按钮悬停同源文案），
            // 避免出现“按钮灰着、快捷键却真的把排座途中的布局撤掉了”。
            if (_state.Class == null || !ShortcutConsistency.CanRunHistory(hasHistory, _state.IsArranging,
                    _isBusy, _state.IsPresentationMode))
            {
                _state.RaiseStatus(HistoryBlockedMessage(redo));
                return;
            }
            if (!_historyOperationGate.TryEnter(out IDisposable lease))
            {
                _state.RaiseStatus("另一个撤销/重做操作正在进行，请稍候");
                return;
            }
            try
            {
                // 内联班级名称仍在输入时先作为一次完整编辑提交，Ctrl+Z 才能撤销整段输入而不是逐字撤销。
                _state.CommitInlineRenameEdit();
                if (redo ? !_state.CanRedo : !_state.CanUndo)
                {
                    UpdateStatus();
                    _state.RaiseStatus(HistoryBlockedMessage(redo));
                    return;
                }
                if (_pages.TryGetValue("rules", out FrameworkElement page)
                    && page is RulesPage rules && rules.HasUnsavedDraft)
                {
                    ClassGroup group = _state.Class;
                    string action = ClassActions.Name(redo ? ClassAction.Redo : ClassAction.Undo);
                    if (!await rules.ConfirmDiscardDraftBeforeHistoryAsync(action,
                        RootGrid?.XamlRoot ?? this.Content?.XamlRoot))
                        return;
                    // 等待确认期间文档可能已被切换/撤销历史已变化。
                    if (_state == null || !ReferenceEquals(_state.Class, group)) return;
                    if (redo ? !_state.CanRedo : !_state.CanUndo) return;
                    // 等待确认期间可能已开始排座或进入演示模式，此时与按钮口径一致：不动文档，只说明原因。
                    if (!ShortcutConsistency.CanRunHistory(redo ? _state.CanRedo : _state.CanUndo,
                            _state.IsArranging, _isBusy, _state.IsPresentationMode))
                    {
                        _state.RaiseStatus(HistoryBlockedMessage(redo));
                        return;
                    }
                }
                if (redo) _state.Redo();
                else _state.Undo();
            }
            finally
            {
                lease?.Dispose();
            }
        }

        /// <summary>撤销/重做挡下时的说明（与工具栏按钮悬停同一条判断、同一套措辞）。</summary>
        private string HistoryBlockedMessage(bool redo)
        {
            return ShortcutConsistency.HistoryBlockedNote(redo, _state != null && _state.Class != null,
                _state != null && _state.IsArranging, _isBusy,
                _state != null && _state.IsPresentationMode,
                _state != null && (redo ? _state.CanRedo : _state.CanUndo));
        }

        private async void BtnArrange_Click(object sender, RoutedEventArgs e)
        {
            await Helpers.DialogHelper.RunSafeAsync(this.Content?.XamlRoot, ClassAction.Arrange, () => RunArrangeAsync());
        }

        private void BtnCancelArrange_Click(object sender, RoutedEventArgs e)
        {
            if (_state == null || !_state.IsArranging) return;
            _state.CancelArrange();
            BtnCancelArrange.IsEnabled = false;
            _state.RaiseStatus("正在取消排座…");
        }

        private async Task RunArrangeAsync()
        {
            if (_state == null) return;
            // 无班级 / 排座中 / 演示模式三种“此刻不该发起排座”的状态与按钮置灰原因、F5 同一句话，
            // 避免按钮灰着、快捷键却静默，或两处各写一套说法。
            string blocked = ArrangeFlowPolicy.StartBlockedNote(_state.Class != null,
                _state.IsArranging || _isBusy, _state.IsPresentationMode);
            if (blocked.Length > 0)
            {
                _state.RaiseStatus(blocked);
                return;
            }
            if (_state.Class.Students.Count == 0)
            {
                await Helpers.DialogHelper.ShowMessageAsync(this.Content.XamlRoot,
                    "班级里还没有学生", "请先在『学生管理』里添加学生，或通过『更多 → 导入名单…』批量导入。");
                return;
            }
            int validSeats = _state.Class.Classroom.GetActiveSeatCount();
            int disabledSeats = Math.Max(0, _state.Class.Classroom.Rows * _state.Class.Classroom.Columns
                - validSeats);
            if (validSeats <= 0)
            {
                await Helpers.DialogHelper.ShowMessageAsync(this.Content.XamlRoot,
                    "教室里没有可用座位", ArrangeFlowPolicy.NoSeatGuidance(disabledSeats));
                return;
            }
            if (_state.Class.Students.Count > validSeats)
            {
                await Helpers.DialogHelper.ShowMessageAsync(this.Content.XamlRoot,
                    "学生数量超过可用座位",
                    $"当前有 {_state.Class.Students.Count} 名学生，但只有 {validSeats} 个启用的座位。\n\n" +
                    ArrangeFlowPolicy.OverCapacityGuidance(_state.Class.Students.Count, validSeats,
                        disabledSeats));
                return;
            }
            _isBusy = true;
            UpdateStatus();
            BusyRing.IsActive = true;
            ArrangeProgress.IsIndeterminate = true;
            ArrangeProgress.Visibility = Visibility.Visible;
            BtnCancelArrange.IsEnabled = true;
            BtnCancelArrange.Visibility = Visibility.Visible;
            _state.RaiseStatus(ArrangeFlowPolicy.CancelHint);
            try
            {
                SeatingResult result = await _state.ArrangeAsync();
                ArrangeProgress.Visibility = Visibility.Collapsed;
                if (result != null)
                    await ShowArrangeResultDialogAsync(result);
            }
            catch (Exception ex)
            {
                CrashLog.Note("RunArrangeAsync", ex.ToString());
                ArrangeProgress.Visibility = Visibility.Collapsed;
                ShowStartupInfo("排座失败：" + UserErrorText.Describe(ex, ClassAction.Arrange));
            }
            finally
            {
                ArrangeProgress.Visibility = Visibility.Collapsed;
                ArrangeProgress.IsIndeterminate = true;
                BusyRing.IsActive = false;
                BtnCancelArrange.Visibility = Visibility.Collapsed;
                BtnCancelArrange.IsEnabled = true;
                _isBusy = false;
                // “自动排座”按钮的可用状态与悬停原因都由 UpdateStatus 单源给出。
                UpdateStatus();
            }
        }

        /// <summary>排座结束后以模态窗口汇报结果；未满足规则按高/中/低分组并给出原因。</summary>
        private async Task ShowArrangeResultDialogAsync(SeatingResult result)
        {
            // 违规按“硬约束在前、罚分从大到小”排列，与排座报告及导出报告同一顺序；
            // 沿用结果里的原始顺序会让对话框列出的前几条与报告开头列出的并不是同一批。
            List<RuleViolation> violations = SeatingReportHtml.OrderedViolations(result);
            StringBuilder sb = new();
            sb.AppendLine(result.GetSummary());
            // 导出报告里有“停止原因”“随机种子”两张卡片，屏上只字不提会让人以为报告多写了内容；
            // 满意度与约束计数都看不出“有人没坐上座位”，所以补一行入座情况。
            string stopReason = ArrangeResultText.StopReasonLine(result);
            if (stopReason.Length > 0) sb.AppendLine(stopReason);
            ClassGroup arrangedClass = _state.Class;
            if (arrangedClass?.Classroom != null)
            {
                sb.AppendLine(ArrangeResultText.OccupancyLine(SeatOccupancySummary.From(arrangedClass.Classroom,
                    arrangedClass.Students.Count)));
            }
            if (_state.ResultHistory.Count > 1)
            {
                string comparison = ResultComparisonFormatter.Describe(
                    _state.ResultHistory[1].Result, result);
                if (!string.IsNullOrEmpty(comparison))
                {
                    sb.AppendLine();
                    sb.AppendLine(comparison);
                }
            }

            if (violations.Count == 0)
            {
                sb.AppendLine();
                string completion = WorkflowText.ArrangeCompletionMessage(
                    0, result.HardConstraintsTotal, result.SoftConstraintsTotal);
                if (!string.IsNullOrEmpty(completion)) sb.Append(completion);
            }
            else
            {
                int hard = 0, high = 0, medium = 0, low = 0;
                foreach (RuleViolation v in violations)
                {
                    switch (v.Priority)
                    {
                        case RulePriority.Hard: hard++; break;
                        case RulePriority.High: high++; break;
                        case RulePriority.Medium: medium++; break;
                        default: low++; break;
                    }
                }
                List<string> parts = [];
                if (hard > 0) parts.Add("硬约束 " + hard + " 条");
                if (high > 0) parts.Add("高优先级 " + high + " 条");
                if (medium > 0) parts.Add("中优先级 " + medium + " 条");
                if (low > 0) parts.Add("低优先级 " + low + " 条");

                sb.AppendLine();
                sb.Append("未满足规则共 ").Append(violations.Count).Append(" 条（")
                  .Append(string.Join("，", parts)).AppendLine("）：");
                int shown = Math.Min(violations.Count, ArrangeResultText.DialogViolationLimit);
                for (int i = 0; i < shown; i++)
                {
                    RuleViolation v = violations[i];
                    string name = !string.IsNullOrEmpty(v.RuleName) ? v.RuleName
                        : (!string.IsNullOrEmpty(v.Description) ? v.Description : "未命名规则");
                    sb.Append("· ").Append(name)
                        .Append("（满足程度 ").Append(v.SatisfactionPercentage.ToString("0.0")).Append("%）");
                    string reason = !string.IsNullOrEmpty(v.Reason) ? v.Reason : v.Description;
                    if (!string.IsNullOrEmpty(reason)) sb.Append("：").Append(reason);
                    sb.AppendLine();
                }
                string tail = ArrangeResultText.ViolationTailNote(violations.Count, shown);
                if (tail.Length > 0) sb.AppendLine(tail);
                sb.AppendLine();
                sb.Append("排座会先满足硬约束，再按高、中、低优先级的顺序尽量满足其余规则；" +
                          "未满足条数严格优先，小于 0.001 的偏差波动视为持平。");
            }

            // 状态栏末尾会带一句预检提示，对话框此前完全不提，规则配置有问题时只看到“排座成功”。
            string preflight = ArrangeResultText.PreflightDialogLine(result.PreflightMessages);
            if (preflight.Length > 0)
            {
                sb.AppendLine();
                sb.AppendLine(preflight);
            }

            List<string> diagnosis = SeatingDiagnosis.Build(result, _state.Class, false);
            if (diagnosis.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("诊断与建议：");
                int shownDiagnosis = Math.Min(2, diagnosis.Count);
                for (int i = 0; i < shownDiagnosis; i++)
                    sb.Append("· ").AppendLine(diagnosis[i]);
                if (diagnosis.Count > shownDiagnosis)
                    sb.AppendLine("· …… 其余见排座报告");
            }

            ContentDialog dialog = new()
            {
                XamlRoot = Content.XamlRoot,
                Title = result.IsSuccess ? "自动排座完成" : "自动排座完成（硬约束未全部满足）",
                Content = new TextBlock
                {
                    Text = sb.ToString(),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 560,
                    IsTextSelectionEnabled = true
                },
                PrimaryButtonText = "查看排座报告",
                CloseButtonText = "关闭",
                DefaultButton = violations.Count > 0 ? ContentDialogButton.Primary : ContentDialogButton.Close
            };
            string error = null;
            ContentDialogResult choice = await Helpers.DialogHelper.ShowAsync(dialog,
                (string message) => { error = message; });
            if (choice == ContentDialogResult.Primary)
            {
                NavigateTo("seating");
                if (_pages.TryGetValue("seating", out FrameworkElement page) && page is SeatingPage seatingPage)
                    await seatingPage.ShowArrangeReport();
            }
            else if (choice == ContentDialogResult.None && !string.IsNullOrEmpty(error))
            {
                _state.RaiseStatus("无法显示排座结果提示：" + error);
            }
        }

        #endregion

        #region 导航

        private NavigationViewItem FindNavItem(string tag)
        {
            foreach (object item in Nav.MenuItems)
            {
                NavigationViewItem nvi = item as NavigationViewItem;
                if (nvi != null && nvi.Tag is string && (string)nvi.Tag == tag) return nvi;
            }
            foreach (object item in Nav.FooterMenuItems)
            {
                NavigationViewItem nvi = item as NavigationViewItem;
                if (nvi != null && nvi.Tag is string && (string)nvi.Tag == tag) return nvi;
            }
            NavigationViewItem footer = Nav.PaneFooter as NavigationViewItem;
            if (footer != null && footer.Tag is string && (string)footer.Tag == tag) return footer;
            return null;
        }

        private void Nav_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (_suppressNavSelection) return;
            NavigationViewItem item = args.SelectedItem as NavigationViewItem;
            if (item == null) return;
            ShowPage((string)item.Tag);
        }

        /// <summary>导航栏里的模块页签；班级库属于全局页，不写入标签页记忆。</summary>
        private static readonly string[] ModuleTags =
            ["seating", "students", "classroom", "rules", "stats", "settings"];

        private static string NormalizePageTag(string tag)
        {
            return tag != null && Array.IndexOf(ModuleTags, tag) >= 0 ? tag : "seating";
        }

        private static string PageTitle(string tag)
        {
            return tag switch
            {
                "students" => "学生管理",
                "classroom" => "教室布局",
                "rules" => "排座规则",
                "stats" => "座位统计",
                "settings" => "设置",
                "library" => "班级库",
                _ => "座位图"
            };
        }

        private static string PageGlyph(string tag)
        {
            return tag switch
            {
                "students" => "\uE716",
                "classroom" => "\uE7C3",
                "rules" => "\uE8FD",
                "stats" => "\uE9D2",
                "settings" => "\uE713",
                "library" => "\uE8F1",
                _ => "\uE80F"
            };
        }

        /// <summary>更新导航栏顶部的“班级 · 模块”上下文，让标签页与模块保持同一语境。</summary>
        private void UpdateNavHeader(string tag)
        {
            UpdateNavHeader(tag, null, 0, 0);
        }

        /// <summary>状态栏刚统计过同一教室的座位占用时直接复用计数，避免导航栏再扫一遍整张座位表。</summary>
        private void UpdateNavHeader(string tag, Classroom roomForUsage, int capacitySeats, int seatedStudents)
        {
            if (BarTitle == null) return;
            bool global = tag == "library" || tag == "settings";
            string module = PageTitle(tag);
            string className = _state == null || _state.Class == null ? "未打开班级" : _state.Class.Name;
            if (string.IsNullOrWhiteSpace(className)) className = "未命名班级";
            BarTitle.Text = global ? module : className;
            BarSubtitle.Text = global ? "全局工具" : module;
            if (!global && _state != null && _state.Class != null)
            {
                ClassGroup cls = _state.Class;
                Classroom classroom = cls.Classroom;
                int capacity = 0;
                int seated = 0;
                if (classroom != null)
                {
                    if (roomForUsage != null && ReferenceEquals(roomForUsage, classroom))
                    {
                        capacity = capacitySeats;
                        seated = seatedStudents;
                    }
                    else
                    {
                        SeatOccupancySummary usage = SeatOccupancySummary.From(classroom, cls.Students.Count);
                        capacity = usage.Capacity;
                        seated = usage.Seated;
                    }
                }
                BarSubtitle.Text = module + " · " + cls.Students.Count + " 名学生 · " + seated + "/" + capacity + " 座";
            }
            BarDirtyText.Visibility = _state != null && _state.IsDirty ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>
        /// 页脚里的“设置”等项不会稳定触发 SelectionChanged，这里统一用 ItemInvoked 兜底并同步选中状态。
        /// </summary>
        private void Nav_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
        {
            NavigationViewItem item = args.InvokedItemContainer as NavigationViewItem;
            if (item == null || item.Tag == null) return;
            if (!ReferenceEquals(sender.SelectedItem, item)) sender.SelectedItem = item;
            ShowPage((string)item.Tag);
        }

        private void NavigateTo(string tag)
        {
            NavigationViewItem item = FindNavItem(tag);
            if (item != null) Nav.SelectedItem = item;
            ShowPage(tag);
        }

        /// <summary>统计页报告中的“定位”：切到座位图并聚焦目标座位。</summary>
        private void LocateSeatFromStats(int row, int col)
        {
            NavigateTo("seating");
            if (!_pages.TryGetValue("seating", out FrameworkElement page) || page is not SeatingPage seatingPage) return;
            // 座位图处于只读态时 FocusSeat 会直接返回：不跳过去不说，用户只看到换了页却没高亮任何座位。
            string blocked = ArrangeResultText.StatsLocateBlockedNote(
                seatingPage.IsPreviewingSnapshot, _state != null && _state.IsPresentationMode);
            if (blocked.Length > 0)
            {
                _state?.RaiseStatus(blocked);
                return;
            }
            seatingPage.LocateSeat(row, col);
        }

        private void ShowPage(string tag)
        {
            if (_state == null || string.IsNullOrEmpty(tag)) return;
            _currentPageTag = tag;
            if (Array.IndexOf(ModuleTags, tag) >= 0 && _activeTab != null)
                _activeTab.PageTag = tag;
            // 标签页副标题与图标跟随当前模块实时刷新，避免停留在上一个模块。
            UpdateTabHeaders();
            UpdateNavHeader(tag);
            // 切换标签页时把导航栏选中项同步到该标签页记忆的模块。
            NavigationViewItem navItem = FindNavItem(tag);
            if (navItem != null && !ReferenceEquals(Nav.SelectedItem, navItem))
            {
                _suppressNavSelection = true;
                try
                {
                    Nav.SelectedItem = navItem;
                }
                finally
                {
                    _suppressNavSelection = false;
                }
            }
            if (!_pages.TryGetValue(tag, out FrameworkElement page))
            {
                try
                {
                    page = CreatePage(tag);
                }
                catch (Exception ex)
                {
                    CrashLog.Note("ShowPage." + tag, ex.ToString());
                    ShowStartupInfo("页面加载失败：" + UserErrorText.Describe(ex, "加载页面"));
                    return;
                }
                if (page == null) return;
                _pages[tag] = page;
            }
            // 选中变化与 ItemInvoked 可能先后触发，当前页已是目标页时不要重复卸载/挂载。
            FrameworkElement current = PageHost.Children.Count == 1
                ? PageHost.Children[0] as FrameworkElement : null;
            if (ReferenceEquals(current, page)) return;
            if (current is IPageLifecycle previousLifecycle) previousLifecycle.OnPageDeactivated();
            PageHost.Children.Clear();
            PageHost.Children.Add(page);
            if (page is IPageLifecycle nextLifecycle) nextLifecycle.OnPageActivated();
        }

        private FrameworkElement CreatePage(string tag)
        {
            switch (tag)
            {
                case "students": return new StudentsPage(_state, _hwnd);
                case "classroom": return new ClassroomPage(_state);
                case "rules": return new RulesPage(_state);
                case "stats": return new StatsPage(_state, _hwnd, LocateSeatFromStats);
                case "settings": return new SettingsPage(_state, _hwnd);
                case "library": return new LibraryPage(_state, OpenFile);
                default:
                    SeatingPage seating = new(_state, _hwnd, NavigateTo);
                    seating.PresentationToggleRequested += TogglePresentation;
                    seating.HistoryShortcutRequested += RequestUndoRedo;
                    return seating;
            }
        }

        private void TogglePresentation()
        {
            if (_state.Class == null) return;
            if (_presentation == null) return;
            if (_presentation.IsActive)
            {
                _presentation.Exit();
                return;
            }
            // 记录进入演示前拥有焦点的控件，退出后恢复，避免焦点留在已隐藏的退出按钮上。
            Control focusBeforePresentation = null;
            try
            {
                if (this.Content != null && this.Content.XamlRoot != null)
                    focusBeforePresentation = FocusManager.GetFocusedElement(this.Content.XamlRoot) as Control;
            }
            catch { }
            _state.IsPresentationMode = true;
            // 演示模式是只读态：顶栏按钮的可用状态与置灰原因要立刻跟上（命令栏隐藏期间也不会残留旧说明）。
            UpdateStatus();
            PresentationChartHost.Children.Clear();
            _presentationChart = new SeatingChartView { State = _state };
            PresentationChartHost.Children.Add(_presentationChart);
            PresentationHost.Visibility = Visibility.Visible;
            BtnExitPresentation.Visibility = Visibility.Visible;
            DispatcherQueue.TryEnqueue(() => { _presentationChart?.Rebuild(); });
            _presentation.Enter(() =>
            {
                _state.IsPresentationMode = false;
                // 退出演示后必须把只读态下的置灰与说明撤掉，否则“自动排座”会停在演示模式那一版文案。
                UpdateStatus();
                BtnExitPresentation.Visibility = Visibility.Collapsed;
                PresentationHost.Visibility = Visibility.Collapsed;
                PresentationChartHost.Children.Clear();
                // 演示视图即将丢弃：先停掉悬浮卡定时器，避免脱离视觉树后还有一次 Tick 残留。
                _presentationChart?.ReleaseHoverTracking();
                _presentationChart = null;
                // 退出后按当前主题刷新座位图，避免全屏切换期间的缩放尺寸残留。
                if (_pages.TryGetValue("seating", out FrameworkElement page))
                {
                    SeatingPage seatingPage = page as SeatingPage;
                    seatingPage?.RefreshChartForPresentationExit();
                }
                Control restore = focusBeforePresentation;
                DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        if (restore != null && restore.IsLoaded && restore.Visibility == Visibility.Visible)
                        {
                            restore.Focus(FocusState.Programmatic);
                            return;
                        }
                    }
                    catch { }
                    try
                    {
                        if (_pages.TryGetValue("seating", out FrameworkElement seatingPage)
                            && seatingPage is SeatingPage page)
                            page.FocusPresentationButton();
                    }
                    catch { }
                });
            });
            // 隐藏命令栏后原焦点会丢失，主动把焦点交给退出按钮，保证 Esc 加速键可用。
            BtnExitPresentation.Focus(FocusState.Programmatic);
        }

        private void BtnExitPresentation_Click(object sender, RoutedEventArgs e)
        {
            _presentation?.Exit();
        }

        #endregion

        #region 标签页

        private void AddInitialTab()
        {
            _suppressTabSelection = true;
            try
            {
                SessionState session = ReadSessionState();
                _autoSaveTabId = session?.AutoSaveTabId;
                if (session == null || !TryRestoreSessionTabs(session, _startupFilePath))
                {
                    DocumentTab tab = CreateTab(_state.FilePath, "未命名班级");
                    DocTabs.SelectedItem = tab.Item;
                    _activeTab = tab;
                    _state.AutoSaveTabId = tab.Id;
                    tab.ClassId = _state.Class?.Id;
                    tab.IsDirty = _state.IsDirty;
                    if (_restoredFromAutoSave) _autoSaveTabId = tab.Id;
                    // 没有多标签会话时恢复的自动保存/旧版恢复副本必须保持“未保存”，
                    // 否则会被当成已保存内容，关闭时直接丢弃或下次启动不再提示。
                    if (AutoSaveProvenance.ShouldMarkRestoredTabDirty(_restoredFromAutoSave, _state.IsDirty))
                        _state.MarkDirty();
                    tab.IsDirty = _state.IsDirty;
                }
            }
            finally
            {
                _suppressTabSelection = false;
                _tabsInitialized = true;
            }
            UpdateTabHeaders();
            SaveSessionState();
        }

        /// <summary>按上次退出时的标签页清单恢复多个班级；内容取自各标签页自己的恢复副本。</summary>
        private bool TryRestoreSessionTabs(SessionState session, string startupFile)
        {
            if (session == null || session.Tabs == null) return false;
            List<SessionTabInfo> specs = [];
            int skipped = 0;
            int requestedActive = session.Tabs.Count == 0 ? 0
                : Math.Max(0, Math.Min(session.ActiveIndex, session.Tabs.Count - 1));
            int activeIndex = -1;

            for (int i = 0; i < session.Tabs.Count; i++)
            {
                SessionTabInfo spec = session.Tabs[i];
                if (spec == null) continue;
                string normalizedFilePath = PathIdentity.NormalizePath(spec.FilePath);
                string normalizedRecoveryPath = PathIdentity.NormalizePath(spec.RecoveryPath);
                bool hasFile = !string.IsNullOrEmpty(normalizedFilePath) && File.Exists(normalizedFilePath);
                bool hasRecovery = !string.IsNullOrEmpty(normalizedRecoveryPath) && File.Exists(normalizedRecoveryPath);
                if (!hasFile && !hasRecovery && !string.IsNullOrEmpty(spec.FilePath))
                {
                    skipped++;
                    continue;
                }
                // 原活动项失效时选择其后第一份有效标签；后面没有则选最后一份。
                if (activeIndex < 0 && i >= requestedActive) activeIndex = specs.Count;
                specs.Add(new SessionTabInfo
                {
                    TabId = spec.TabId,
                    FilePath = hasFile ? normalizedFilePath : null,
                    RecoveryPath = hasRecovery ? normalizedRecoveryPath : null,
                    UntitledName = spec.UntitledName,
                    SpecialName = spec.SpecialName,
                    ClassId = spec.ClassId,
                    IsDirty = spec.IsDirty,
                    PageTag = NormalizePageTag(spec.PageTag)
                });
            }
            // 保留与启动文件匹配的旧会话项用于判断是否复用其恢复副本，再从待创建列表中移除，
            // 避免为同一文件创建两个标签页；必须在 RemoveAll 之前查找。
            SessionTabInfo existing = !string.IsNullOrEmpty(startupFile)
                ? specs.Find(s => !string.IsNullOrEmpty(s.FilePath) && PathsEqual(s.FilePath, startupFile))
                : null;
            if (!string.IsNullOrEmpty(startupFile))
                specs.RemoveAll(s => s.FilePath != null && PathsEqual(s.FilePath, startupFile));

            // 会话清单里可能残留指向同一 .seat 的多个标签项（大小写/相对路径写法不同或重复记录）：
            // 同一时间只允许一个标签占用正式文件路径，否则保存/另存/关闭会互相冲突或覆盖；
            // 若重复项带有自己的恢复副本，则降级为未命名且未保存的独立恢复标签，保留未保存内容。
            SessionTabInfo preferredActive = activeIndex >= 0 && activeIndex < specs.Count ? specs[activeIndex] : null;
            List<SessionTabInfo> uniqueSpecs = [];
            HashSet<string> seenFilePaths = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenTabIds = new(StringComparer.Ordinal);
            foreach (SessionTabInfo spec in specs)
            {
                if (!string.IsNullOrEmpty(spec.FilePath))
                {
                    string pathKey = PathIdentity.NormalizePath(spec.FilePath) ?? spec.FilePath;
                    spec.FilePath = pathKey;
                    if (!seenFilePaths.Add(pathKey))
                    {
                        if (!string.IsNullOrEmpty(spec.RecoveryPath) && File.Exists(spec.RecoveryPath))
                        {
                            string baseName = Path.GetFileNameWithoutExtension(pathKey);
                            spec.UntitledName = string.IsNullOrEmpty(spec.UntitledName)
                                ? (string.IsNullOrEmpty(baseName) ? "恢复的班级" : baseName + "（重复恢复）")
                                : spec.UntitledName;
                            spec.FilePath = null;
                            spec.IsDirty = true;
                        }
                        else
                        {
                            skipped++;
                            continue;
                        }
                    }
                }
                if (!string.IsNullOrEmpty(spec.TabId) && !seenTabIds.Add(spec.TabId))
                    spec.TabId = Guid.NewGuid().ToString("N");
                uniqueSpecs.Add(spec);
            }
            specs = uniqueSpecs;
            if (preferredActive != null)
            {
                int newActiveIndex = specs.IndexOf(preferredActive);
                activeIndex = newActiveIndex >= 0 ? newActiveIndex
                    : Math.Min(Math.Max(0, activeIndex), Math.Max(0, specs.Count - 1));
            }

            if (specs.Count == 0 && string.IsNullOrEmpty(startupFile)) return false;
            if (specs.Count > 0 && (activeIndex < 0 || activeIndex >= specs.Count))
                activeIndex = specs.Count - 1;

            DocumentTab[] created = new DocumentTab[specs.Count];
            for (int i = 0; i < specs.Count; i++)
            {
                SessionTabInfo spec = specs[i];
                created[i] = CreateTab(spec.FilePath, spec.FilePath == null ? spec.UntitledName : null,
                    spec.RecoveryPath, spec.TabId);
                created[i].DisplayNameOverride = spec.SpecialName;
                created[i].ClassId = spec.ClassId;
                created[i].IsDirty = spec.IsDirty;
                created[i].PageTag = NormalizePageTag(spec.PageTag);
            }

            if (!string.IsNullOrEmpty(startupFile))
            {
                // 同名标签若留有较新的恢复副本，直接挂到启动标签并按其内容加载，
                // 不能把会话项一删了之导致未保存修改丢失。
                bool reuseRecovery = existing != null && existing.IsDirty
                    && AutoSaveProvenance.ShouldReuseStartupTabRecovery(
                        _restoredFromAutoSave, existing.IsDirty, existing.RecoveryPath, _state.AutoSavePath);
                DocumentTab startupTab = CreateTab(startupFile, null,
                    reuseRecovery ? existing.RecoveryPath : null,
                    existing != null && reuseRecovery ? existing.TabId : null);
                // LoadTab 只在标签为“未保存”时优先读取恢复副本；必须在加载前同步脏标记，
                // 否则即使复用了恢复路径也会误读旧磁盘文件并静默丢掉未保存修改。
                if (reuseRecovery) startupTab.IsDirty = true;
                DocTabs.SelectedItem = startupTab.Item;
                _activeTab = startupTab;
                // 命令行/拖放打开的启动标签必须接管自动保存归属，否则会话仍记着被替换的旧标签 Id。
                _autoSaveTabId = startupTab.Id;
                _state.AutoSaveTabId = startupTab.Id;
                if (reuseRecovery && LoadTab(startupTab) && startupTab.IsDirty)
                {
                    startupTab.ClassId = _state.Class?.Id;
                    startupTab.IsDirty = _state.IsDirty;
                    _state.RaiseStatus("已打开 " + Path.GetFileName(startupFile)
                        + "，并恢复了该标签页未保存的内容"
                        + (specs.Count > 0 ? "（另恢复 " + specs.Count + " 个标签页）" : "")
                        + (_startupPreservedOtherAutoSave
                            ? "；已保留其他标签页未保存的自动保存内容" : ""));
                    return true;
                }
                startupTab.ClassId = _state.Class?.Id;
                startupTab.IsDirty = _state.IsDirty;
                UpdateTabHeaders();
                SaveSessionState();
                _state.RaiseStatus((specs.Count > 0
                    ? "已打开 " + Path.GetFileName(startupFile) + "，另恢复 " + specs.Count + " 个标签页"
                    : "已打开 " + Path.GetFileName(startupFile))
                    + (_startupPreservedOtherAutoSave
                        ? "；已保留其他标签页未保存的自动保存内容" : ""));
                return true;
            }

            DocumentTab active = created[activeIndex];
            DocTabs.SelectedItem = active.Item;
            SessionTabInfo activeSpec = specs[activeIndex];
            bool sameClass = ClassIdsMatch(activeSpec.ClassId, _state.Class?.Id);
            bool sameTab = !string.IsNullOrEmpty(activeSpec.TabId) && !string.IsNullOrEmpty(_autoSaveTabId)
                ? string.Equals(activeSpec.TabId, _autoSaveTabId, StringComparison.Ordinal)
                : sameClass;
            // 新版本自动保存带来源元数据：必须确实属于该活动标签的班级/路径/标签才挂接；
            // 只有旧版没有元数据时才退回原来的班级+标签 id 判断。
            bool autoBelongsToActive = _startupAutoSaveMetadata != null
                ? AutoSaveProvenance.IsOwnedByTab(_startupAutoSaveMetadata,
                    _state.Class?.Id, activeSpec.TabId, activeSpec.FilePath)
                : sameClass && sameTab;
            // 全局自动保存可能比活动标签自己的恢复副本更旧（例如关闭自动保存后产生的
            // 未保存修改）：此时让 LoadTab 优先读取更新的恢复副本，不能用旧自动保存覆盖。
            bool preferTabRecovery = AutoSaveProvenance.ShouldPreferTabRecovery(
                _restoredFromAutoSave, autoBelongsToActive, activeSpec.IsDirty,
                activeSpec.RecoveryPath, _state.AutoSavePath);
            if (_restoredFromAutoSave && autoBelongsToActive && !preferTabRecovery)
            {
                // 只有身份与来源都一致时，全局自动保存才能挂到活动标签，避免把其他文档写入当前文件。
                _activeTab = active;
                _state.AutoSaveTabId = active.Id;
                active.ClassId = _state.Class.Id;
                if (!PathsEqual(activeSpec.FilePath, _state.FilePath)
                    && !_state.SetClass(_state.Class, activeSpec.FilePath))
                {
                    RollbackCreatedTabs(created);
                    return false;
                }
                // 会话清单可能来自旧版本或被中断，磁盘文件与自动保存内容不一致时也按未保存处理。
                if (AutoSaveProvenance.ShouldMarkActiveAutoSaveDirty(activeSpec.IsDirty,
                        activeSpec.FilePath, AutoSaveDiffersFromFile(activeSpec.FilePath)))
                    _state.MarkDirty();
                UpdateTabHeaders();
                UpdateStatus();
                ShowPage(NormalizePageTag(activeSpec.PageTag));
            }
            else if (!LoadTab(active))
            {
                RollbackCreatedTabs(created);
                return false;
            }

            string message = specs.Count > 1
                ? "已恢复上次打开的 " + specs.Count + " 个班级标签页"
                : "已恢复上次打开的班级";
            if (skipped > 0) message += "，跳过 " + skipped + " 个已失效或重复的标签页";
            _state.RaiseStatus(message);
            return true;
        }

        private void RollbackCreatedTabs(DocumentTab[] tabs)
        {
            if (tabs == null) return;
            _suppressTabSelection = true;
            try
            {
                foreach (DocumentTab tab in tabs)
                {
                    if (tab == null) continue;
                    _tabs.Remove(tab);
                    if (tab.Item != null) DocTabs.TabItems.Remove(tab.Item);
                }
                if (_activeTab != null && !_tabs.Contains(_activeTab)) _activeTab = null;
                DocTabs.SelectedItem = null;
            }
            finally
            {
                _suppressTabSelection = false;
            }
        }

        private static bool ClassIdsMatch(string expected, string actual)
        {
            return !string.IsNullOrWhiteSpace(expected) && !string.IsNullOrWhiteSpace(actual)
                && string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase);
        }

        private DocumentTab CreateTab(string path, string untitledName, string recoveryPath = null, string tabId = null)
        {
            DocumentTab tab = new()
            {
                Id = string.IsNullOrWhiteSpace(tabId) ? Guid.NewGuid().ToString("N") : tabId,
                FilePath = path,
                UntitledName = path == null && string.IsNullOrEmpty(untitledName) ? NextUntitledName() : untitledName,
                RecoveryPath = string.IsNullOrEmpty(recoveryPath)
                    ? Path.Combine(TabRecoveryDirectory, "tab-" + Guid.NewGuid().ToString("N") + ".seat")
                    : recoveryPath
            };
            tab.HasRecovery = File.Exists(tab.RecoveryPath);
            TabViewItem item = new()
            {
                Tag = tab,
                IsClosable = true,
                IconSource = new FontIconSource { Glyph = PageGlyph("seating") }
            };
            tab.Item = item;
            item.RightTapped += (object sender, RightTappedRoutedEventArgs e) =>
            {
                ShowTabContextMenu(tab, item, e);
            };
            // 中键关闭：与浏览器/编辑器的标签页习惯保持一致。
            item.PointerPressed += (object sender, PointerRoutedEventArgs e) =>
            {
                if (!e.GetCurrentPoint(item).Properties.IsMiddleButtonPressed) return;
                e.Handled = true;
                CloseTabSafely(tab);
            };
            _tabs.Add(tab);
            DocTabs.TabItems.Add(item);
            UpdateTabHeaders();
            return tab;
        }

        private string NextUntitledName()
        {
            while (true)
            {
                string candidate = "未命名 " + _untitledCounter++;
                bool used = false;
                foreach (DocumentTab tab in _tabs)
                {
                    if (string.Equals(tab.DisplayName, candidate, StringComparison.OrdinalIgnoreCase))
                    {
                        used = true;
                        break;
                    }
                }
                if (!used) return candidate;
            }
        }

        private static bool PathsEqual(string a, string b)
        {
            return PathIdentity.FileEquals(a, b);
        }

        private static SessionState ReadSessionState()
        {
            try
            {
                if (!File.Exists(SessionStatePath)) return null;
                SessionState session = JsonSerializer.Deserialize<SessionState>(File.ReadAllText(SessionStatePath));
                if (session == null || (session.Version != 1 && session.Version != 2
                    && session.Version != 3 && session.Version != 4)
                    || session.Tabs == null)
                    return null;
                return session;
            }
            catch (Exception ex)
            {
                CrashLog.Note("ReadSessionState", ex.ToString());
                return null;
            }
        }

        private bool SaveSessionState()
        {
            try
            {
                if (DocTabs == null) return false;
                SessionState session = new();
                for (int i = 0; i < DocTabs.TabItems.Count; i++)
                {
                    TabViewItem item = DocTabs.TabItems[i] as TabViewItem;
                    DocumentTab tab = item == null ? null : item.Tag as DocumentTab;
                    if (tab == null) continue;
                    if (ReferenceEquals(tab, _activeTab)) session.ActiveIndex = session.Tabs.Count;
                    session.Tabs.Add(new SessionTabInfo
                    {
                        TabId = tab.Id,
                        FilePath = tab.FilePath,
                        UntitledName = tab.UntitledName,
                        SpecialName = tab.DisplayNameOverride,
                        ClassId = ReferenceEquals(tab, _activeTab) ? _state.Class?.Id : tab.ClassId,
                        RecoveryPath = !string.IsNullOrEmpty(tab.RecoveryPath) && File.Exists(tab.RecoveryPath)
                            ? tab.RecoveryPath : null,
                        IsDirty = ReferenceEquals(tab, _activeTab) ? _state.IsDirty : tab.IsDirty,
                        PageTag = ReferenceEquals(tab, _activeTab) ? _currentPageTag : tab.PageTag
                    });
                }
                // 空列表也必须落盘，它表示用户明确关闭了全部标签。
                session.AutoSaveTabId = _tabs.Count == 0 ? null : _autoSaveTabId;
                AtomicFile.WriteAllText(SessionStatePath, JsonSerializer.Serialize(session));
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("SaveSessionState", ex.ToString());
                _state?.RaiseStatus("保存标签会话失败："
                    + UserErrorText.Describe(ex, "保存标签会话", SessionStatePath));
                return false;
            }
        }

        /// <summary>
        /// 切换标签页/班级前保护规则页尚未点击“应用”的草稿。
        /// <paramref name="action"/> 说明用户本来要做的事，草稿被拦下时状态栏才不至于回答“已取消切换”
        /// 而用户点的明明是“关闭标签页”或“复制标签页”。</summary>
        private async Task<bool> ConfirmRuleDraftBeforeLeaveAsync(string action = null)
        {
            if (_pages.TryGetValue("rules", out FrameworkElement page)
                && page is RulesPage rules && rules.HasUnsavedDraft)
                return await rules.ResolveDraftBeforeLeaveAsync(this.Content?.XamlRoot, action);
            return true;
        }

        /// <summary>草稿保护通道的动作名枚举版（第 61 轮）：提示里的动作名与拦截语、状态栏同一处取值。</summary>
        private Task<bool> ConfirmRuleDraftBeforeLeaveAsync(ClassAction action)
        {
            return ConfirmRuleDraftBeforeLeaveAsync(ClassActions.Name(action));
        }

        /// <summary>新建标签页（内含新建班级）。被挡下时按入口点名：工具栏与 Ctrl+N 是“新建班级”，标签页“+”与 Ctrl+T 是“新建标签页”。</summary>
        private async Task<bool> NewTabAsync(ClassAction what = ClassAction.NewTab)
        {
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(what));
                return false;
            }
            try { return await NewTabCoreAsync(what); }
            finally { lease?.Dispose(); }
        }

        private async Task<bool> NewTabCoreAsync(ClassAction what)
        {
            if (_state != null && _state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(what));
                return false;
            }
            if (!await ConfirmRuleDraftBeforeLeaveAsync(what)) return false;
            if (!PersistActiveTab()) return false;
            // 新标签页会通过 CreateNewClass 清空撤销栈，先把原标签的撤销历史挂回原标签。
            if (_activeTab != null) _activeTab.UndoHistory = _state.CaptureUndoHistory();
            _suppressTabSelection = true;
            DocumentTab tab = CreateTab(null, null);
            DocTabs.SelectedItem = tab.Item;
            _suppressTabSelection = false;
            _activeTab = tab;
            _state.AutoSaveTabId = tab.Id;
            try
            {
                _state.CreateNewClass(false);
                tab.ClassId = _state.Class?.Id;
                tab.StudentsState = null;
                if (_pages.TryGetValue("students", out FrameworkElement studentPage) && studentPage is StudentsPage students)
                    students.ResetViewState();
                if (_state.Settings.AutoCreateFileOnNewClass)
                    AutoCreateFileForTab(tab);
            }
            catch (Exception ex)
            {
                CrashLog.Note("NewTabCoreAsync", ex.ToString());
                ShowStartupInfo("新建班级失败：" + UserErrorText.Describe(ex, ClassAction.NewClass));
            }
            UpdateTabHeaders();
            UpdateStatus();
            SaveSessionState();
            ShowConfigSaveWarningIfAny();
            return true;
        }

        /// <summary>新建标签页时按设置直接落盘，避免用户忘记保存；失败则保留未保存警告。</summary>
        private void AutoCreateFileForTab(DocumentTab tab)
        {
            if (tab == null || _state == null || _state.Class == null) return;
            try
            {
                string dir = _state.Settings.GetAutoSaveDirectory();
                if (!AppSettings.CanWriteDirectory(dir))
                {
                    _state.RaiseStatus("新建班级已保留为未保存状态：自动保存目录不可写");
                    return;
                }
                // Sanitize 已保证非空（空白名回退为“班级”），不再需要额外的空名兜底。
                string baseName = ExportFileNames.Sanitize(tab.DisplayName);
                string path = Path.Combine(dir, baseName + ".seat");
                int n = 2;
                // 不仅要跳过磁盘已存在的文件，也要跳过其它标签已占用的路径，
                // 避免外部删除文件后新标签复用旧标签路径并在后续保存时互相覆盖。
                while (File.Exists(path) || _tabs.Exists(t =>
                    !ReferenceEquals(t, tab) && !string.IsNullOrEmpty(t.FilePath)
                    && PathIdentity.FileEquals(t.FilePath, path)))
                    path = Path.Combine(dir, baseName + " (" + n++ + ").seat");
                if (_state.SaveToFile(path))
                {
                    tab.FilePath = path;
                    tab.ClassName = _state.Class.Name;
                    tab.ClassId = _state.Class.Id;
                    tab.IsDirty = false;
                    tab.HasRecovery = false;
                    TryDeleteRecovery(tab);
                }
                else
                {
                    _state.RaiseStatus("自动创建班级文件失败，已保留为未保存状态");
                }
            }
            catch (Exception ex)
            {
                CrashLog.Note("AutoCreateFileForTab", ex.ToString());
                _state.RaiseStatus("自动创建班级文件失败："
                    + UserErrorText.Describe(ex, "自动创建班级文件"));
            }
        }

        private void RestoreTabSelection(DocumentTab tab)
        {
            _suppressTabSelection = true;
            try { DocTabs.SelectedItem = tab?.Item; }
            finally { _suppressTabSelection = false; }
        }

        private async Task<bool> SelectTabAsync(DocumentTab tab)
        {
            if (tab == null || !_tabs.Contains(tab)) return false;
            if (ReferenceEquals(tab, _activeTab)) return true;
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                // 另一个标签页流程未结束时拒绝并发切换，并把控件选中项恢复到当前活动文档。
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(ClassAction.SwitchTab));
                RestoreTabSelection(_activeTab);
                return false;
            }
            try { return await SelectTabCoreAsync(tab); }
            finally { lease?.Dispose(); }
        }

        private async Task<bool> SelectTabCoreAsync(DocumentTab tab)
        {
            if (tab == null || !_tabs.Contains(tab)) return false;
            if (ReferenceEquals(tab, _activeTab)) return true;
            DocumentTab previous = _activeTab;
            if (_state?.IsArranging == true)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.SwitchTab));
                RestoreTabSelection(previous);
                return false;
            }
            if (!await ConfirmRuleDraftBeforeLeaveAsync(ClassAction.SwitchTab))
            {
                RestoreTabSelection(previous);
                return false;
            }
            if (!PersistActiveTab())
            {
                RestoreTabSelection(previous);
                return false;
            }
            // LoadTab 的 SetClass 会清空当前撤销栈；先拷贝原标签历史，加载成功后挂回原标签，
            // 加载失败时恢复到当前文档，避免切换失败丢历史。
            AppState.UndoHistorySnapshot previousHistory = _state.CaptureUndoHistory();
            _suppressTabSelection = true;
            try { DocTabs.SelectedItem = tab.Item; }
            finally { _suppressTabSelection = false; }
            if (!LoadTab(tab))
            {
                _state.RestoreUndoHistory(previousHistory);
                RestoreTabSelection(previous);
                return false;
            }
            if (previous != null) previous.UndoHistory = previousHistory;
            SaveSessionState();
            ShowConfigSaveWarningIfAny();
            return true;
        }

        /// <summary>
        /// 判断标签页缓存的验证解析结果是否仍与磁盘一致（长度 + 最后写入时间）。
        /// 取不到指纹一律视为已改动，宁可重读一次也不改变原有行为。
        /// </summary>
        private static bool PreloadedStillMatches(DocumentTab tab)
        {
            if (tab == null || tab.PreloadedLength < 0 || string.IsNullOrEmpty(tab.FilePath)) return false;
            try
            {
                FileInfo info = new(tab.FilePath);
                info.Refresh();
                return info.Exists && info.Length == tab.PreloadedLength
                    && info.LastWriteTimeUtc == tab.PreloadedStamp;
            }
            catch
            {
                return false;
            }
        }

        private bool LoadTab(DocumentTab tab)
        {
            if (tab == null || _state.IsArranging) return false;
            // 预解析结果只服务一次载入，取出来即从标签上摘掉，不会在后续切换里被重复使用。
            ClassGroup preloaded = tab.PreloadedClass;
            tab.PreloadedClass = null;
            bool hasFile = !string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath);
            bool hasRecovery = tab.HasRecovery && !string.IsNullOrEmpty(tab.RecoveryPath)
                && File.Exists(tab.RecoveryPath);
            bool preferRecovery = hasRecovery && (!hasFile || tab.IsDirty);
            ClassGroup candidate = null;
            bool usedRecovery = false;
            string recoveryError = null;

            if (preferRecovery)
            {
                try
                {
                    candidate = ClassFileService.Load(tab.RecoveryPath);
                    usedRecovery = true;
                }
                catch (Exception ex)
                {
                    CrashLog.Note("LoadTab.Recovery", ex.ToString());
                    recoveryError = UserErrorText.Describe(ex, "读取恢复副本", tab.RecoveryPath);
                }
            }
            if (candidate == null && hasFile)
            {
                // 打开链路刚验证过同一个文件：内容指纹没变就直接复用那次解析结果，
                // 变了（或取不到指纹）则退回原来的重新读取路径，出错提示口径不变。
                if (preloaded != null && PreloadedStillMatches(tab))
                {
                    candidate = preloaded;
                }
                else
                {
                    try { candidate = ClassFileService.Load(tab.FilePath); }
                    catch (Exception ex)
                    {
                        CrashLog.Note("LoadTab.File", ex.ToString());
                        ShowStartupInfo("标签页文件加载失败："
                            + UserErrorText.Describe(ex, "读取班级文件", tab.FilePath));
                        if (!hasRecovery || preferRecovery) return false;
                    }
                }
            }
            if (candidate == null && hasRecovery && !preferRecovery)
            {
                try
                {
                    candidate = ClassFileService.Load(tab.RecoveryPath);
                    usedRecovery = true;
                }
                catch (Exception ex)
                {
                    CrashLog.Note("LoadTab.RecoveryFallback", ex.ToString());
                    recoveryError = UserErrorText.Describe(ex, "读取恢复副本", tab.RecoveryPath);
                }
            }
            if (recoveryError != null)
            {
                ShowStartupInfo(candidate == null
                    ? "恢复副本无法读取（" + recoveryError + "）。"
                    : "恢复副本无法读取（" + recoveryError + "），已回退到正式文件。");
            }
            if (candidate == null)
            {
                if (!string.IsNullOrEmpty(tab.FilePath) || hasRecovery)
                {
                    // 文件被外部删除是最常见的成因，直接说“加载失败”会让用户去找文件是否损坏。
                    ShowStartupInfo(WorkflowText.TabSwitchBlockedMessage(
                        !hasFile && !string.IsNullOrEmpty(tab.FilePath), tab.DisplayName));
                    return false;
                }
                candidate = new ClassGroup
                {
                    Name = "未命名班级"
                };
            }
            candidate.Classroom ??= new Classroom(6, 8);
            candidate.Classroom.EnsureDeskmateGroups();

            DocumentTab previous = _activeTab;
            // SetClass 会触发 SetDirty(false) → OnDirtyChanged，把新活动标签的脏标记清掉；
            // 切换前先记录该标签原本的脏状态，恢复副本内容才能正确保持“未保存”。
            bool wasDirty = tab.IsDirty;
            _activeTab = tab;
            _state.AutoSaveTabId = tab.Id;
            try
            {
                // 恢复副本只提供内容，正式文件路径必须始终保留。
                if (!_state.SetClass(candidate, tab.FilePath))
                {
                    _activeTab = previous;
                    _state.AutoSaveTabId = previous?.Id;
                    return false;
                }
            }
            catch (Exception ex)
            {
                _activeTab = previous;
                _state.AutoSaveTabId = previous?.Id;
                CrashLog.Note("LoadTab.SetClass", ex.ToString());
                ShowStartupInfo("标签页切换失败：" + UserErrorText.Describe(ex, ClassAction.SwitchTab));
                return false;
            }
            if (usedRecovery && wasDirty) _state.MarkDirty();
            if (tab.UndoHistory != null)
            {
                _state.RestoreUndoHistory(tab.UndoHistory);
                tab.UndoHistory = null;
            }
            tab.ClassName = _state.Class?.Name;
            tab.ClassId = _state.Class?.Id;
            tab.IsDirty = _state.IsDirty;
            UpdateTabHeaders();
            UpdateStatus();
            // 恢复该标签页上次停留的模块，让标签页真正承载工作现场而不只是文件句柄。
            ShowPage(NormalizePageTag(tab.PageTag));
            if (_pages.TryGetValue("students", out FrameworkElement studentPage) && studentPage is StudentsPage students)
            {
                if (tab.StudentsState != null) students.RestoreViewState(tab.StudentsState);
                else students.ResetViewState();
            }
            return true;
        }

        /// <summary>切换标签页前把当前文档写入磁盘，避免多标签之间互相覆盖。</summary>
        private bool PersistActiveTab()
        {
            DocumentTab tab = _activeTab;
            if (tab == null || _state == null || _state.Class == null) return true;
            tab.ClassId = _state.Class.Id;
            if (_pages.TryGetValue("students", out FrameworkElement studentPage) && studentPage is StudentsPage students)
                tab.StudentsState = students.CaptureViewState();
            if (!string.IsNullOrEmpty(tab.FilePath))
            {
                if (!_state.IsDirty)
                {
                    tab.IsDirty = false;
                    return true;
                }
                if (!_state.SaveToFile(tab.FilePath))
                {
                    tab.IsDirty = true;
                    _state.RaiseStatus("保存失败，已保留未保存状态：" + tab.FilePath);
                    ShowStartupInfo("保存失败，已保留未保存状态：\n" + tab.FilePath
                        + "\n" + (_state.LastSaveError ?? "请检查文件是否被占用或没有写入权限。"));
                    return false;
                }
                tab.IsDirty = false;
                ShowConfigSaveWarningIfAny("班级文件已保存，但配置文件写入失败：");
                if (tab.HasRecovery)
                {
                    TryDeleteRecovery(tab);
                    tab.HasRecovery = false;
                }
                return true;
            }
            try
            {
                Directory.CreateDirectory(TabRecoveryDirectory);
                if (!ClassFileService.Save(_state.Class, tab.RecoveryPath)) return false;
                tab.HasRecovery = true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("PersistActiveTab", ex.ToString());
                _state.RaiseStatus("暂存标签页失败："
                    + UserErrorText.Describe(ex, "暂存标签页"));
                return false;
            }
            tab.IsDirty = _state.IsDirty;
            return true;
        }

        private void OnDirtyChanged()
        {
            if (_activeTab != null && _state != null)
            {
                _activeTab.IsDirty = _state.IsDirty;
                _state.AutoSaveTabId = _activeTab.Id;
            }
            UpdateStatus();
            // 脏标记必须同步进会话清单：否则崩溃恢复后会话仍记录“干净”，
            // 切走再切回时会直接读磁盘旧文件，未保存的自动保存内容被静默丢弃。
            // 但启动恢复完成标签页之前不能写会话：此时标签列表还是空的，
            // 写入会把上次多标签会话覆盖成空清单。
            if (AutoSaveProvenance.CanPersistSessionState(_tabsInitialized))
                SaveSessionState();
        }

        private async Task<bool> CloseTabAsync(DocumentTab tab)
        {
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(ClassAction.CloseTab));
                return false;
            }
            try { return await CloseTabCoreAsync(tab); }
            finally { lease?.Dispose(); }
        }

        private async Task<bool> CloseTabCoreAsync(DocumentTab tab)
        {
            if (tab == null || !_tabs.Contains(tab)) return false;
            if (_state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.CloseTab));
                return false;
            }
            if (_tabs.Count == 1 && _state.Settings.CloseLastTabAction == CloseLastTabAction.None)
            {
                _state.RaiseStatus("已设置为禁止关闭最后一个标签页：该行为没有设置界面，需修改数据目录下的 settings.ini"
                    + "（CloseLastTabAction=NewTab 关闭后新建，或 CloseWindow 关闭后退出程序）");
                return false;
            }

            if (ReferenceEquals(tab, _activeTab) && !await ConfirmRuleDraftBeforeLeaveAsync(ClassAction.CloseTab))
                return false;
            bool dirty = ReferenceEquals(tab, _activeTab) ? _state.IsDirty : tab.IsDirty;
            // 非活动标签也必须先成功激活，保存的才一定是这份文档。
            if (dirty && !ReferenceEquals(tab, _activeTab) && !await SelectTabAsync(tab)) return false;
            dirty = ReferenceEquals(tab, _activeTab) ? _state.IsDirty : tab.IsDirty;

            if (dirty && string.IsNullOrEmpty(tab.FilePath))
            {
                ContentDialog dialog = new()
                {
                    XamlRoot = this.Content.XamlRoot,
                    Title = "保存更改",
                    Content = new TextBlock
                    {
                        Text = ConfirmDialogText.CloseUnsavedTabConfirm(tab.DisplayName),
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 520
                    },
                    PrimaryButtonText = "保存",
                    SecondaryButtonText = "不保存",
                    CloseButtonText = "取消",
                    // 三个选项里只有“取消”是什么都不做；回车/Esc 都应落在这个安全侧，
                    // 不能让一次回车就保存文件并关闭标签。
                    DefaultButton = ContentDialogButton.Close
                };
                string dialogError = null;
                ContentDialogResult result = await DialogHelper.ShowAsync(dialog,
                    (string message2) => { dialogError = message2; });
                if (result == ContentDialogResult.None)
                {
                    if (!string.IsNullOrEmpty(dialogError))
                        ShowStartupInfo("无法显示保存提示：" + dialogError + "\n已取消关闭标签页。");
                    return false;
                }
                if (result == ContentDialogResult.Secondary)
                {
                    // 用户明确丢弃未保存内容：关闭标签会触发班级切换，而切换前的自动备份会把刚丢弃的
                    // 改动又写成一份备份文件，等于“撤销”了用户的选择，这里抑制紧随的那次备份。
                    _state.SkipNextSwitchBackup();
                }
                if (result == ContentDialogResult.Primary)
                {
                    // 对话框等待期间可能因外部激活切换了活动文档，必须确认保存的是本标签页。
                    if (!ReferenceEquals(tab, _activeTab) && !await SelectTabAsync(tab))
                    {
                        _state.RaiseStatus("文档已切换，已取消关闭标签页");
                        return false;
                    }
                    if (!SaveCurrent(false))
                    {
                        _state.RaiseStatus("保存失败，已取消关闭标签页");
                        return false;
                    }
                }
            }
            else if (dirty)
            {
                if (!ReferenceEquals(tab, _activeTab) && !await SelectTabAsync(tab))
                {
                    _state.RaiseStatus("文档已切换，已取消关闭标签页");
                    return false;
                }
                if (!SaveCurrent(false))
                {
                    tab.IsDirty = true;
                    _state.RaiseStatus("保存失败，已取消关闭标签页");
                    return false;
                }
            }
            await RemoveTabAsync(tab);
            return true;
        }

        private async Task RemoveTabAsync(DocumentTab tab)
        {
            int index = DocTabs.TabItems.IndexOf(tab.Item);
            bool wasActive = ReferenceEquals(tab, _activeTab);
            _tabs.Remove(tab);
            TryDeleteRecovery(tab);
            _suppressTabSelection = true;
            DocTabs.TabItems.Remove(tab.Item);
            _suppressTabSelection = false;

            if (_tabs.Count == 0)
            {
                _activeTab = null;
                _autoSaveTabId = null;
                // 最后一份文档已关闭，清空内存引用，退出时不得再次写入它的自动保存。
                _state.SetClass(null, null);
                if (_state.Settings.CloseLastTabAction == CloseLastTabAction.CloseWindow)
                {
                    SaveSessionState();
                    this.Close();
                    return;
                }
                await NewTabAsync();
                return;
            }
            if (wasActive)
            {
                _activeTab = null;
                List<DocumentTab> candidates = [];
                if (index >= 0 && index < DocTabs.TabItems.Count)
                {
                    TabViewItem nextItem = DocTabs.TabItems[index] as TabViewItem;
                    DocumentTab next = nextItem == null ? null : nextItem.Tag as DocumentTab;
                    if (next != null) candidates.Add(next);
                }
                foreach (DocumentTab candidate in _tabs)
                    if (!candidates.Contains(candidate)) candidates.Add(candidate);
                bool loaded = false;
                foreach (DocumentTab candidate in candidates)
                {
                    if (await SelectTabAsync(candidate)) { loaded = true; break; }
                }
                if (!loaded)
                {
                    DocumentTab fallback = CreateTab(null, null);
                    _activeTab = fallback;
                    _state.AutoSaveTabId = fallback.Id;
                    _state.CreateNewClass(false);
                    fallback.ClassId = _state.Class?.Id;
                    fallback.StudentsState = null;
                    if (_pages.TryGetValue("students", out FrameworkElement studentPage) && studentPage is StudentsPage students)
                        students.ResetViewState();
                    DocTabs.SelectedItem = fallback.Item;
                    ShowConfigSaveWarningIfAny();
                }
            }
            else
            {
                UpdateTabHeaders();
            }
            SaveSessionState();
        }

        private void CloseActiveTab()
        {
            CloseTabSafely(_activeTab);
        }

        private void CloseTabSafely(DocumentTab tab)
        {
            if (tab == null) return;
            _ = Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                ClassAction.CloseTab, async () => { await CloseTabAsync(tab); });
        }

        private async Task CycleTabAsync(int delta)
        {
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(ClassAction.SwitchTab));
                return;
            }
            try { await CycleTabCoreAsync(delta); }
            finally { lease?.Dispose(); }
        }

        private async Task CycleTabCoreAsync(int delta)
        {
            // Ctrl+Tab / Ctrl+Shift+Tab 是帮助里列出的快捷键，只有一个标签时说明下一步，不要静默无反应。
            if (DocTabs.TabItems.Count < 2)
            {
                _state?.RaiseStatus(ShortcutConsistency.TabCycleBlockedNote(DocTabs.TabItems.Count));
                return;
            }
            int index = _activeTab == null ? -1 : DocTabs.TabItems.IndexOf(_activeTab.Item);
            if (index < 0) index = 0;
            index = (index + delta + DocTabs.TabItems.Count) % DocTabs.TabItems.Count;
            TabViewItem item = DocTabs.TabItems[index] as TabViewItem;
            DocumentTab tab = item == null ? null : item.Tag as DocumentTab;
            if (tab == null)
            {
                _state?.RaiseStatus(ShortcutConsistency.TabCycleBlockedNote(DocTabs.TabItems.Count));
                return;
            }
            if (!ReferenceEquals(tab, _activeTab)) await SelectTabAsync(tab);
        }

        private async void DocTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            await Helpers.DialogHelper.RunSafeAsync(this.Content?.XamlRoot, ClassAction.SwitchTab, async () =>
            {
                if (_suppressTabSelection) return;
                TabViewItem item = DocTabs.SelectedItem as TabViewItem;
                DocumentTab tab = item == null ? null : item.Tag as DocumentTab;
                if (tab == null || ReferenceEquals(tab, _activeTab))
                {
                    UpdateTabHeaders();
                    return;
                }
                await SelectTabAsync(tab);
            });
        }

        private async void DocTabs_AddTabButtonClick(TabView sender, object args)
        {
            await Helpers.DialogHelper.RunGuardedAsync(this.Content?.XamlRoot, ClassAction.NewTab,
                async () => { await NewTabAsync(); });
        }

        private async void DocTabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args)
        {
            await Helpers.DialogHelper.RunSafeAsync(this.Content?.XamlRoot, ClassAction.CloseTab, async () =>
            {
                DocumentTab tab = args.Tab == null ? null : args.Tab.Tag as DocumentTab;
                if (tab != null) await CloseTabAsync(tab);
            });
        }

        private void DocTabs_TabDragCompleted(TabView sender, TabViewTabDragCompletedEventArgs args)
        {
            // 拖动重排后立即保存标签顺序。
            SaveSessionState();
        }

        private void UpdateTabHeaders()
        {
            foreach (DocumentTab tab in _tabs)
            {
                if (tab.Item == null) continue;
                // 活动标签保存实时班级名称，切换后仍能显示正确的标题。
                if (ReferenceEquals(tab, _activeTab) && _state != null && _state.Class != null)
                {
                    tab.ClassName = _state.Class.Name;
                    tab.ClassId = _state.Class.Id;
                }
                tab.Item.Header = BuildTabHeader(tab);
                // 恢复中的标签用专门 glyph（警告三角 + 时钟组合的 MDL2 无直接对应，用 ⚠ 替代）；
                // 其余按 PageTag 选 glyph；新建未保存的标签也给一个特殊 glyph。
                // 恢复文件存在性每个标签只 stat 一次，图标与提示共用同一个结果。
                bool recoveryReady = tab.HasRecovery && !string.IsNullOrEmpty(tab.RecoveryPath)
                    && File.Exists(tab.RecoveryPath);
                string glyph;
                if (recoveryReady)
                    glyph = "\uE783"; // ErrorBadge / 警告
                else if (string.IsNullOrEmpty(tab.FilePath))
                    glyph = "\uE7BA"; // Warning：尚未保存到班级文件
                else
                    glyph = PageGlyph(NormalizePageTag(tab.PageTag));
                if (!(tab.Item.IconSource is FontIconSource icon) || icon.Glyph != glyph)
                    tab.Item.IconSource = new FontIconSource { Glyph = glyph };
                bool tabHasFile = !string.IsNullOrEmpty(tab.FilePath);
                bool tabDirty = ReferenceEquals(tab, _activeTab) && _state != null
                    ? _state.IsDirty : tab.IsDirty;
                ToolTipService.SetToolTip(tab.Item, ClassDocumentFeedback.TabTooltip(tabHasFile,
                    tabHasFile && !File.Exists(tab.FilePath), tab.FilePath, tab.DisplayName,
                    tabDirty, recoveryReady, PageTitle(NormalizePageTag(tab.PageTag))));
                AutomationProperties.SetName(tab.Item, "标签页 " + tab.DisplayName);
            }
        }

        private UIElement BuildTabHeader(DocumentTab tab)
        {
            bool dirty = tab.IsDirty;
            if (_state != null && ReferenceEquals(tab, _activeTab)) dirty = _state.IsDirty;
            string text = tab.DisplayName ?? "";
            if (text.Length > 18) text = text[..17] + "…";
            StackPanel header = new()
            {
                Spacing = 0,
                VerticalAlignment = VerticalAlignment.Center
            };
            header.Children.Add(new TextBlock
            {
                Text = dirty ? text + " *" : text,
                FontSize = 12,
                MaxWidth = 210,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            header.Children.Add(new TextBlock
            {
                Text = PageTitle(NormalizePageTag(tab.PageTag)),
                FontSize = 10,
                Foreground = Application.Current.Resources["TextFillColorSecondaryBrush"] as Brush,
                MaxWidth = 210,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            return header;
        }

        private static void TryDeleteRecovery(DocumentTab tab)
        {
            if (tab == null || string.IsNullOrEmpty(tab.RecoveryPath)) return;
            try
            {
                if (File.Exists(tab.RecoveryPath)) File.Delete(tab.RecoveryPath);
            }
            catch (Exception ex)
            {
                CrashLog.Note("TryDeleteRecovery", ex.ToString());
            }
        }

        private static void CleanupStaleTabRecovery()
        {
            try
            {
                if (!Directory.Exists(TabRecoveryDirectory)) return;
                // 会话里仍引用的恢复文件不能删，即使时间较久（例如软件装上后很久没启动）。
                HashSet<string> referenced = new(StringComparer.OrdinalIgnoreCase);
                SessionState session = ReadSessionState();
                bool hasValidSession = session != null && session.Tabs != null && session.Tabs.Count > 0;
                if (hasValidSession)
                {
                    foreach (SessionTabInfo info in session.Tabs)
                    {
                        if (info == null || string.IsNullOrEmpty(info.RecoveryPath)) continue;
                        try { referenced.Add(Path.GetFullPath(info.RecoveryPath)); }
                        catch (Exception ex) { CrashLog.Note("CleanupStaleTabRecovery.AddReferenced", ex.ToString()); }
                    }
                }
                // 会话文件缺失/损坏时无法确认哪些恢复文件仍被引用，放宽到 30 天，避免误删唯一可恢复数据。
                DateTime cutoff = DateTime.Now.AddDays(hasValidSession ? -3 : -30);
                foreach (string file in Directory.GetFiles(TabRecoveryDirectory, "tab-*.seat"))
                {
                    try
                    {
                        string full = Path.GetFullPath(file);
                        if (referenced.Contains(full)) continue;
                        if (File.GetLastWriteTime(file) < cutoff) File.Delete(file);
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("CleanupStaleTabRecovery.DeleteStale", ex.ToString());
                    }
                }
            }
            catch (Exception ex)
            {
                CrashLog.Note("CleanupStaleTabRecovery", ex.ToString());
            }
        }

        private async void ShowTabContextMenu(DocumentTab tab, TabViewItem item, RightTappedRoutedEventArgs e)
        {
            e.Handled = true;
            await Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                "标签页菜单", async () =>
            {
                await ShowTabContextMenuCoreAsync(tab, item, e);
            });
        }

        private async Task ShowTabContextMenuCoreAsync(DocumentTab tab, TabViewItem item,
            RightTappedRoutedEventArgs e)
        {
            if (!ReferenceEquals(tab, _activeTab) && !await SelectTabAsync(tab)) return;

            MenuFlyout flyout = new();
            MenuFlyoutItem save = new() { Text = "保存", KeyboardAcceleratorTextOverride = "Ctrl+S" };
            save.Click += (_, _) => { SaveCurrent(false); };
            flyout.Items.Add(save);
            MenuFlyoutItem saveAs = new() { Text = "另存为…", KeyboardAcceleratorTextOverride = "Ctrl+Shift+S" };
            saveAs.Click += (_, _) => { SaveCurrent(true); };
            flyout.Items.Add(saveAs);
            flyout.Items.Add(new MenuFlyoutSeparator());

            // 标签页直接承载模块切换：从标签页右键即可跳到任意模块，而不必先回导航栏。
            MenuFlyoutSubItem modules = new() { Text = "打开模块" };
            string currentTag = NormalizePageTag(tab.PageTag);
            foreach (string tag in ModuleTags)
            {
                string target = tag;
                MenuFlyoutItem module = new()
                {
                    Text = (tag == currentTag ? "● " : "   ") + PageTitle(tag),
                    Icon = new FontIcon { Glyph = PageGlyph(tag) }
                };
                module.Click += (_, _) => { NavigateTo(target); };
                modules.Items.Add(module);
            }
            flyout.Items.Add(modules);
            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem copyPath = new()
            {
                Text = ShortcutConsistency.ButtonTooltip("复制文件路径",
                    ClassDocumentFeedback.CopyPathUnavailableReason(!string.IsNullOrEmpty(tab.FilePath))),
                IsEnabled = !string.IsNullOrEmpty(tab.FilePath)
            };
            copyPath.Click += (_, _) => { CopyText(tab.FilePath); };
            flyout.Items.Add(copyPath);
            MenuFlyoutItem reveal = new()
            {
                Text = ShortcutConsistency.ButtonTooltip("在文件夹中显示",
                    ClassDocumentFeedback.TabRevealReason(!string.IsNullOrEmpty(tab.FilePath),
                        !string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath),
                        !string.IsNullOrEmpty(tab.FilePath) && Directory.Exists(Path.GetDirectoryName(tab.FilePath)))),
                IsEnabled = !string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath)
            };
            reveal.Click += (_, _) => { RevealInExplorer(tab.FilePath); };
            flyout.Items.Add(reveal);
            MenuFlyoutItem locate = new()
            {
                Text = ShortcutConsistency.ButtonTooltip("在班级库中定位",
                    ClassDocumentFeedback.TabLocateReason(!string.IsNullOrEmpty(tab.FilePath),
                        !string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath))),
                IsEnabled = !string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath)
            };
            locate.Click += (_, _) =>
            {
                NavigateTo("library");
                if (_pages.TryGetValue("library", out FrameworkElement page)
                    && page is LibraryPage library)
                    library.FocusFile(tab.FilePath);
            };
            flyout.Items.Add(locate);
            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem duplicate = new() { Text = "复制为新标签页" };
            duplicate.Click += async (_, _) =>
            {
                await Helpers.DialogHelper.RunGuardedAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    ClassAction.DuplicateTab, () => DuplicateTabAsync(tab));
            };
            flyout.Items.Add(duplicate);
            MenuFlyoutItem rename = new() { Text = "重命名标签页…" };
            rename.Click += async (_, _) =>
            {
                await Helpers.DialogHelper.RunGuardedAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    ClassAction.RenameTab, () => RenameTabAsync(tab));
            };
            flyout.Items.Add(rename);
            MenuFlyoutItem resetName = new()
            {
                Text = ShortcutConsistency.ButtonTooltip("恢复默认标签名称",
                    ClassDocumentFeedback.ResetNameUnavailableReason(!string.IsNullOrEmpty(tab.DisplayNameOverride))),
                IsEnabled = !string.IsNullOrEmpty(tab.DisplayNameOverride)
            };
            resetName.Click += (_, _) =>
            {
                tab.DisplayNameOverride = null;
                UpdateTabHeaders();
                SaveSessionState();
                _state?.RaiseStatus("已恢复默认标签名称");
            };
            flyout.Items.Add(resetName);
            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem close = new() { Text = "关闭", KeyboardAcceleratorTextOverride = "Ctrl+W" };
            close.Click += (_, _) => { CloseTabSafely(tab); };
            flyout.Items.Add(close);
            MenuFlyoutItem closeOthers = new()
            {
                Text = ShortcutConsistency.ButtonTooltip("关闭其他标签页",
                    ClassDocumentFeedback.CloseOthersUnavailableReason(DocTabs.TabItems.Count)),
                IsEnabled = DocTabs.TabItems.Count > 1
            };
            closeOthers.Click += async (_, _) =>
            {
                await Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    "关闭其他标签页", async () =>
                {
                    List<DocumentTab> others = [];
                    foreach (object entry in DocTabs.TabItems)
                    {
                        TabViewItem otherItem = entry as TabViewItem;
                        DocumentTab other = otherItem == null ? null : otherItem.Tag as DocumentTab;
                        if (other != null && !ReferenceEquals(other, tab)) others.Add(other);
                    }
                    foreach (DocumentTab other in others)
                    {
                        if (!await CloseTabAsync(other)) break;
                    }
                });
            };
            flyout.Items.Add(closeOthers);
            MenuFlyoutItem closeRight = new() { Text = "关闭右侧标签页" };
            closeRight.Click += async (_, _) =>
            {
                await Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    "关闭右侧标签页", async () =>
                {
                    int start = DocTabs.TabItems.IndexOf(tab.Item);
                    List<DocumentTab> rightTabs = [];
                    for (int i = start + 1; i >= 0 && i < DocTabs.TabItems.Count; i++)
                    {
                        TabViewItem otherItem = DocTabs.TabItems[i] as TabViewItem;
                        DocumentTab other = otherItem == null ? null : otherItem.Tag as DocumentTab;
                        if (other != null) rightTabs.Add(other);
                    }
                    foreach (DocumentTab other in rightTabs)
                    {
                        if (!await CloseTabAsync(other)) break;
                    }
                });
            };
            int rightIndex = DocTabs.TabItems.IndexOf(tab.Item);
            bool hasTabOnRight = rightIndex >= 0 && rightIndex < DocTabs.TabItems.Count - 1;
            closeRight.Text = ShortcutConsistency.ButtonTooltip("关闭右侧标签页",
                ClassDocumentFeedback.CloseRightUnavailableReason(hasTabOnRight));
            closeRight.IsEnabled = hasTabOnRight;
            flyout.Items.Add(closeRight);
            flyout.ShowAt(item, e.GetPosition(item));
        }

        private async Task RenameTabAsync(DocumentTab tab)
        {
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(ClassAction.RenameTab));
                return;
            }
            try { await RenameTabCoreAsync(tab); }
            finally { lease?.Dispose(); }
        }

        private async Task RenameTabCoreAsync(DocumentTab tab)
        {
            if (tab == null || DocTabs == null) return;
            string current = tab.DisplayName ?? "";
            string name = await DialogHelper.InputAsync(DocTabs.XamlRoot, ClassAction.RenameTab,
                "只改变标签显示名称，不会修改班级名称或文件名。留空可恢复默认名称。", current);
            if (name == null) return;
            string next = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
            // 提交内容与当前显示一致（含留空且本来就用默认名）：不能报“已重命名”，
            // 也不能顺手把显示名钉死成同一个文本，否则后续班级改名会被这个覆盖挡住。
            if ((next ?? "") == (tab.DisplayNameOverride ?? "") || (next != null && next == current))
            {
                _state?.RaiseStatus(ConfirmDialogText.UnchangedStatus("标签显示名称"));
                return;
            }
            tab.DisplayNameOverride = next;
            UpdateTabHeaders();
            SaveSessionState();
            _state?.RaiseStatus(ClassDocumentFeedback.TabRenamedStatus(tab.DisplayName, next == null));
        }

        private async Task DuplicateTabAsync(DocumentTab tab)
        {
            if (!_tabOperationGate.TryEnter(out IDisposable lease))
            {
                _state?.RaiseStatus(ShortcutConsistency.TabBusyNote(ClassAction.DuplicateTab));
                return;
            }
            try { await DuplicateTabCoreAsync(tab); }
            finally { lease?.Dispose(); }
        }

        private async Task DuplicateTabCoreAsync(DocumentTab tab)
        {
            if (tab == null) return;
            if (_state.IsArranging)
            {
                _state.RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.DuplicateTab));
                return;
            }
            if (!await ConfirmRuleDraftBeforeLeaveAsync(ClassAction.DuplicateTab)) return;
            if (ReferenceEquals(tab, _activeTab) && !PersistActiveTab()) return;
            string source = !string.IsNullOrEmpty(tab.FilePath) && File.Exists(tab.FilePath)
                ? tab.FilePath
                : (tab.HasRecovery && File.Exists(tab.RecoveryPath) ? tab.RecoveryPath : null);
            if (string.IsNullOrEmpty(source))
            {
                _state.RaiseStatus("该标签页还没有可复制的内容（既没有班级文件，也没有暂存副本），请先按 Ctrl+S 保存");
                return;
            }
            try
            {
                ClassGroup copy = ClassFileService.Load(source);
                // 复制出的标签是独立文档：生成新的 Class Id，避免与原文件共享身份导致
                // 自动保存恢复或后续另存时串到原班级。
                copy.Id = DocumentIdentity.CreateNewId();
                DocumentTab previous = _activeTab;
                // 复制标签会把活动文档切到新标签并清空撤销栈，先保存原标签历史供失败回滚/挂回。
                AppState.UndoHistorySnapshot previousHistory = _state.CaptureUndoHistory();
                DocumentTab newTab = CreateTab(null, null);
                _suppressTabSelection = true;
                try { DocTabs.SelectedItem = newTab.Item; }
                finally { _suppressTabSelection = false; }
                _activeTab = newTab;
                _state.AutoSaveTabId = newTab.Id;
                bool applied = false;
                try { applied = _state.SetClass(copy, null); }
                catch (Exception ex) { CrashLog.Note("DuplicateTab.SetClass", ex.ToString()); }
                if (!applied)
                {
                    // 载入失败（例如期间开始了自动排座）时回滚新标签，避免活动标签与文档状态分裂。
                    _state.RestoreUndoHistory(previousHistory);
                    _activeTab = previous;
                    _state.AutoSaveTabId = previous?.Id;
                    RestoreTabSelection(previous);
                    _tabs.Remove(newTab);
                    DocTabs.TabItems.Remove(newTab.Item);
                    UpdateTabHeaders();
                    _state.RaiseStatus("复制标签页失败：无法载入复制出的班级");
                    return;
                }
                if (previous != null) previous.UndoHistory = previousHistory;
                newTab.ClassId = copy.Id;
                newTab.ClassName = copy.Name;
                try
                {
                    if (ClassFileService.Save(copy, newTab.RecoveryPath)) newTab.HasRecovery = true;
                }
                catch (Exception ex) { CrashLog.Note("DuplicateTab", ex.ToString()); }
                // 复制出的标签是未保存到用户文件的独立文档：必须置脏（含会话脏标记），
                // 否则关闭标签页时不会询问保存还会删除恢复副本，且重启恢复后也会被当成已保存文档。
                _state.MarkDirty();
                newTab.IsDirty = true;
                UpdateTabHeaders();
                UpdateStatus();
                SaveSessionState();
                _state.RaiseStatus("已复制到新标签页：" + newTab.DisplayName);
                ShowConfigSaveWarningIfAny();
            }
            catch (Exception ex)
            {
                CrashLog.Note("DuplicateTab", ex.ToString());
                _state.RaiseStatus("复制标签页失败：" + UserErrorText.Describe(ex, ClassAction.DuplicateTab));
            }
        }

        private void CopyText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (Helpers.ClipboardHelper.SetText(text))
                _state.RaiseStatus(ClassDocumentFeedback.CopyPathStatus(text));
            else
                _state.RaiseStatus(ClassDocumentFeedback.CopyFailed(CopyObject.Path));
        }

        private void RevealInExplorer(string path)
        {
            try
            {
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"")
                {
                    UseShellExecute = true
                })?.Dispose();
            }
            catch (Exception ex)
            {
                CrashLog.Note("RevealInExplorer", ex.ToString());
                ShowStartupInfo("无法打开文件夹：" + UserErrorText.Describe(ex, "打开文件夹", path));
            }
        }

        #endregion

        #region 状态与事件

        private DispatcherTimer _statusClearTimer;

        private void OnStatusMessage(string text)
        {
            StatusText.Text = text ?? "";
            ToolTipService.SetToolTip(StatusText, string.IsNullOrEmpty(text) ? null : text);
            if (_statusClearTimer == null)
            {
                // WinUI 的 DispatcherTimer 不重复触发需要自己在 Tick 里 Stop（下面就是这么做的）。
                _statusClearTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
                _statusClearTimer.Tick += (_, _) =>
                {
                    _statusClearTimer.Stop();
                    StatusText.Text = "";
                    ToolTipService.SetToolTip(StatusText, null);
                };
            }
            _statusClearTimer.Stop();
            // 操作反馈只在状态栏停留片刻，避免旧提示长期占据空间。
            if (!string.IsNullOrEmpty(text)) _statusClearTimer.Start();
        }

        private void OnStatusTooltip(string tooltip)
        {
            ToolTipService.SetToolTip(StatusText, string.IsNullOrEmpty(tooltip) ? null : tooltip);
        }

        private void OnSeatingChanged()
        {
            UpdateStatus();
        }

        private void OnClassChanged()
        {
            // UpdateStatus 末尾已经刷新过标签页标题，这里不再重复重建一次表头。
            UpdateStatus();
        }

        private void OnSettingsChanged()
        {
            if (_state == null) return;
            // 同上：UpdateStatus 已包含标签页标题刷新。
            UpdateStatus();
            // 主题切换等视觉设置需要立即生效（RaiseSeatingChanged 已覆盖座位图重建，
            // 这里处理顶栏、标签页等 MainWindow 自己的 UI）。
            try { ApplyThemeMode(_state.Settings); }
            catch (Exception ex) { CrashLog.Note("ApplyThemeMode", ex.ToString()); }
        }

        private void OnAutoSaveStateChanged()
        {
            UpdateAutoSaveStatus();
            if (_activeTab == null || _state.LastAutoSaveError != null || !_state.LastAutoSaveTime.HasValue) return;
            _state.AutoSaveTabId = _activeTab.Id;
            if (string.Equals(_autoSaveTabId, _activeTab.Id, StringComparison.Ordinal)) return;
            _autoSaveTabId = _activeTab.Id;
            SaveSessionState();
        }

        private void UpdateAutoSaveStatus()
        {
            if (_state == null) return;
            if (_state.LastAutoSaveError != null)
            {
                AutoSaveText.Text = "自动保存失败";
                AutoSaveText.Foreground = Visuals.CriticalTextBrush(RootGrid);
                ToolTipService.SetToolTip(AutoSaveText,
                    "自动保存失败：" + _state.LastAutoSaveError + "\n保存位置：" + _state.AutoSavePath);
            }
            else if (!_state.Settings.AutoSaveEnabled)
            {
                AutoSaveText.Text = "自动保存已暂停";
                AutoSaveText.ClearValue(TextBlock.ForegroundProperty);
                ToolTipService.SetToolTip(AutoSaveText,
                    "实时自动保存已关闭，可在“设置 · 自动保存”中重新启用。\n保存位置：" + _state.AutoSavePath);
            }
            else if (_state.LastAutoSaveTime.HasValue)
            {
                AutoSaveText.Text = "已自动保存 " + _state.LastAutoSaveTime.Value.ToString("HH:mm:ss");
                AutoSaveText.ClearValue(TextBlock.ForegroundProperty);
                ToolTipService.SetToolTip(AutoSaveText, "保存位置：" + _state.AutoSavePath);
            }
            else
            {
                AutoSaveText.Text = "";
                AutoSaveText.ClearValue(TextBlock.ForegroundProperty);
                ToolTipService.SetToolTip(AutoSaveText, "保存位置：" + _state.AutoSavePath);
            }
        }

        private void UpdateStatus()
        {
            // “自动排座”按钮与 F5 用同一判定：灰掉时悬停要点名是哪种状态挡住的，
            // 不能留下一个看起来坏掉的按钮，也不能出现“按钮灰着、快捷键却照样排座”。
            if (BtnArrange != null)
            {
                if (_arrangeBaseTooltip == null)
                    _arrangeBaseTooltip = ToolTipService.GetToolTip(BtnArrange) as string ?? "";
                bool arrangingNow = _state != null && (_state.IsArranging || _isBusy);
                BtnArrange.IsEnabled = ArrangeFlowPolicy.CanStartArrange(_state?.Class != null,
                    arrangingNow, _state != null && _state.IsPresentationMode);
                ToolTipService.SetToolTip(BtnArrange, ArrangeFlowPolicy.ArrangeTooltip(_arrangeBaseTooltip,
                    _state?.Class != null, arrangingNow, _state != null && _state.IsPresentationMode));
            }
            if (_state == null || _state.Class == null)
            {
                StatusClassText.Text = "班级：未打开";
                ToolTipService.SetToolTip(StatusClassText, null);
                StatusStudentText.Text = "";
                StatusSeatText.Text = "";
                BtnUndo.IsEnabled = false;
                BtnRedo.IsEnabled = false;
                // 置灰要能在悬停上找到原因，否则“撤销”看起来像一个坏掉的按钮。
                ToolTipService.SetToolTip(BtnUndo, ShortcutConsistency.HistoryTooltip(false, false,
                    false, false, false, false, ""));
                ToolTipService.SetToolTip(BtnRedo, ShortcutConsistency.HistoryTooltip(true, false,
                    false, false, false, false, ""));
                Title = "班级排座系统";
                DirtyDot.Visibility = Visibility.Collapsed;
                ToolTipService.SetToolTip(BtnSave, "保存班级 (Ctrl+S)");
                UpdateNavHeader(_currentPageTag);
                UpdateTabHeaders();
                return;
            }
            ClassGroup cls = _state.Class;
            StatusClassText.Text = "班级：" + (string.IsNullOrEmpty(cls.Name) ? "未命名班级" : cls.Name);
            ToolTipService.SetToolTip(StatusClassText, StatusClassText.Text);
            StatusStudentText.Text = "学生：" + cls.Students.Count;
            StatusSeatText.Text = "座位：—";
            Classroom room = cls.Classroom;
            int capacity = 0;
            int seated = 0;
            if (room != null)
            {
                room.GetSeatUsage(out int active, out seated, out int occupiedActive);
                SeatOccupancySummary usage = SeatOccupancySummary.FromUsage(active, seated, occupiedActive, cls.Students.Count);
                capacity = usage.Capacity;
                StatusSeatText.Text = "座位：" + seated + "/" + capacity;
            }
            // 按钮与 Ctrl+Z / Ctrl+Y 用同一个可用性判断，不会出现“按钮灰着但快捷键照样改文档”。
            string undoName = _state.NextUndoName;
            string redoName = _state.NextRedoName;
            BtnUndo.IsEnabled = ShortcutConsistency.CanRunHistory(_state.CanUndo, _state.IsArranging,
                _isBusy, _state.IsPresentationMode);
            BtnRedo.IsEnabled = ShortcutConsistency.CanRunHistory(_state.CanRedo, _state.IsArranging,
                _isBusy, _state.IsPresentationMode);
            ToolTipService.SetToolTip(BtnUndo, ShortcutConsistency.HistoryTooltip(false, true,
                _state.IsArranging, _isBusy, _state.IsPresentationMode, _state.CanUndo, undoName));
            ToolTipService.SetToolTip(BtnRedo, ShortcutConsistency.HistoryTooltip(true, true,
                _state.IsArranging, _isBusy, _state.IsPresentationMode, _state.CanRedo, redoName));
            string dirty = _state.IsDirty ? " *" : "";
            Title = "班级排座系统" + dirty;
            DirtyDot.Visibility = _state.IsDirty ? Visibility.Visible : Visibility.Collapsed;
            ToolTipService.SetToolTip(BtnSave, _state.IsDirty
                ? "保存当前班级（有未保存修改）(Ctrl+S)"
                : "保存班级 (Ctrl+S)");
            UpdateNavHeader(_currentPageTag, room, capacity, seated);
            UpdateTabHeaders();
        }

        #endregion

        #region 快捷键 / 拖放 / 关闭

        private void AddKeyboardAccelerators()
        {
            AddAccelerator(VirtualKey.N, VirtualKeyModifiers.Control, () => { BtnNew_Click(null, null); });
            AddAccelerator(VirtualKey.O, VirtualKeyModifiers.Control, () => { BtnOpen_Click(null, null); });
            AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control, () => { SaveCurrent(false); });
            AddAccelerator(VirtualKey.S, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift,
                () => { BtnSaveAs_Click(null, null); });
            AddAccelerator(VirtualKey.R, VirtualKeyModifiers.Control, () => { BtnRecent_Click(null, null); });
            AddAccelerator(VirtualKey.P, VirtualKeyModifiers.Control, () => { BtnPrint_Click(null, null); });
            AddAccelerator(VirtualKey.F, VirtualKeyModifiers.Control, FocusCurrentSearch);
            AddAccelerator(VirtualKey.F2, VirtualKeyModifiers.None, EditSelectedStudent, true,
                StudentsShortcutAvailable);
            AddAccelerator(VirtualKey.Delete, VirtualKeyModifiers.None, DeleteSelectedStudent, true,
                StudentsShortcutAvailable);
            AddAccelerator(VirtualKey.Escape, VirtualKeyModifiers.None, HandleEscapeShortcut);
            AddAccelerator(VirtualKey.Number1, VirtualKeyModifiers.Control, () => NavigateTo("seating"));
            AddAccelerator(VirtualKey.Number2, VirtualKeyModifiers.Control, () => NavigateTo("students"));
            AddAccelerator(VirtualKey.Number3, VirtualKeyModifiers.Control, () => NavigateTo("classroom"));
            AddAccelerator(VirtualKey.Number4, VirtualKeyModifiers.Control, () => NavigateTo("rules"));
            AddAccelerator(VirtualKey.Number5, VirtualKeyModifiers.Control, () => NavigateTo("stats"));
            AddAccelerator(VirtualKey.Number6, VirtualKeyModifiers.Control, () => NavigateTo("settings"));
            AddAccelerator(VirtualKey.Number7, VirtualKeyModifiers.Control, () => NavigateTo("library"));
            AddAccelerator(VirtualKey.Z, VirtualKeyModifiers.Control, () => RequestUndoRedo(false), true);
            AddAccelerator(VirtualKey.Y, VirtualKeyModifiers.Control, () => RequestUndoRedo(true), true);
            AddAccelerator(VirtualKey.F5, VirtualKeyModifiers.None, () => { BtnArrange_Click(null, null); }, true);
            AddAccelerator(VirtualKey.T, VirtualKeyModifiers.Control, () =>
            {
                _ = Helpers.DialogHelper.RunGuardedAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    ClassAction.NewTab, async () => { await NewTabAsync(); });
            });
            AddAccelerator(VirtualKey.W, VirtualKeyModifiers.Control, () => { CloseActiveTab(); });
            AddAccelerator(VirtualKey.Tab, VirtualKeyModifiers.Control, () =>
            {
                _ = Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    ClassAction.SwitchTab, async () => { await CycleTabAsync(1); });
            });
            AddAccelerator(VirtualKey.Tab, VirtualKeyModifiers.Control | VirtualKeyModifiers.Shift, () =>
            {
                _ = Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                    ClassAction.SwitchTab, async () => { await CycleTabAsync(-1); });
            });
        }

        private void FocusCurrentSearch()
        {
            bool focused = false;
            if (_pages.TryGetValue(_currentPageTag, out FrameworkElement page))
            {
                switch (page)
                {
                    case StudentsPage students: students.FocusSearch(); focused = true; break;
                    case RulesPage rules: rules.FocusSearch(); focused = true; break;
                    case SettingsPage settings: settings.FocusSearch(); focused = true; break;
                    case SeatingPage seating: seating.FocusSearch(); focused = true; break;
                    case LibraryPage library: library.FocusSearch(); focused = true; break;
                }
            }
            // 帮助里写明的搜索框只有上述五处，其余页面按 Ctrl+F 要说明落点而不是无声失败。
            if (!focused)
                _state?.RaiseStatus(ShortcutConsistency.SearchUnavailableNote(PageTitle(_currentPageTag)));
        }

        /// <summary>
        /// F2 / Delete 是否由学生页接管：与帮助里“学生页 F2 编辑、Delete 删除”的范围一致。
        /// 其他页面（规则架重命名、快照列表等）由各自的列表处理，全局加速键不能先把它吞掉。
        /// </summary>
        private bool StudentsShortcutAvailable()
        {
            return ShortcutConsistency.StudentsPageKeyApplies(_currentPageTag,
                _pages.TryGetValue("students", out FrameworkElement page) && page is StudentsPage);
        }

        private void EditSelectedStudent()
        {
            if (!StudentsShortcutAvailable()) return;
            if (_pages.TryGetValue("students", out FrameworkElement page) && page is StudentsPage students)
                _ = students.EditSelectedForShortcut();
        }

        private void DeleteSelectedStudent()
        {
            if (!StudentsShortcutAvailable()) return;
            if (_pages.TryGetValue("students", out FrameworkElement page) && page is StudentsPage students)
                _ = students.DeleteSelectedForShortcut();
        }

        private void HandleEscapeShortcut()
        {
            if (_presentation != null && _presentation.IsActive)
            {
                _presentation.Exit();
                return;
            }
            if (_state != null && _state.IsArranging)
            {
                BtnCancelArrange_Click(BtnCancelArrange, new RoutedEventArgs());
                return;
            }
            StartupInfo.IsOpen = false;
        }

        private bool IsTextInputFocused()
        {
            try
            {
                DependencyObject current = FocusManager.GetFocusedElement(this.Content.XamlRoot) as DependencyObject;
                while (current != null)
                {
                    if (current is TextBox || current is PasswordBox || current is RichEditBox
                        || current is AutoSuggestBox || current is NumberBox)
                        return true;
                    if (current is ComboBox combo && combo.IsEditable) return true;
                    current = VisualTreeHelper.GetParent(current);
                }
            }
            catch
            {
                return false;
            }
            return false;
        }

        private void AddAccelerator(VirtualKey key, VirtualKeyModifiers modifiers, Action action,
            bool skipInTextInput = false, Func<bool> willRun = null)
        {
            KeyboardAccelerator acc = new()
            {
                Key = key,
                Modifiers = modifiers
            };
            bool isEscape = key == VirtualKey.Escape && modifiers == VirtualKeyModifiers.None;
            acc.Invoked += (KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args) =>
            {
                bool dialogOpen = Helpers.DialogHelper.HasOpenDialog;
                if (InteractionPolicy.ShouldSuppressGlobalShortcut(
                    _state != null && _state.IsPresentationMode, dialogOpen, isEscape))
                {
                    // 对话框打开时不抢键，把 Esc/Enter/Ctrl+Z 等交给对话框自身处理；
                    // 演示模式下除 Esc 退出外直接吞掉全局快捷键，避免触发已隐藏的命令。
                    if (!dialogOpen) args.Handled = true;
                    return;
                }
                // 文本框里 Ctrl+Z / Ctrl+Y 应交给文本自身处理，不能撤销整个座位表。
                if (skipInTextInput && IsTextInputFocused()) return;
                // 当前页面/状态下动作根本不会执行时不吞键：帮助与教程把键写在特定页面上，
                // 在这里吞掉会让页面自己的处理也收不到按键，表现为“按了没反应”。
                if (willRun != null && !ShortcutConsistency.ShouldClaimShortcut(willRun())) return;
                args.Handled = true;
                action();
            };
            RootGrid.KeyboardAccelerators.Add(acc);
        }

        private void RootGrid_DragOver(object sender, DragEventArgs e)
        {
            if (e.DataView.Contains(StandardDataFormats.StorageItems))
            {
                e.AcceptedOperation = DataPackageOperation.Copy;
                e.DragUIOverride.Caption = "打开班级文件";
            }
        }

        private async void RootGrid_Drop(object sender, DragEventArgs e)
        {
            await Helpers.DialogHelper.RunSafeAsync(RootGrid?.XamlRoot ?? this.Content?.XamlRoot,
                "打开拖入的班级文件", async () =>
            {
                if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
                List<string> seats = [];
                List<string> ignored = [];
                try
                {
                    IReadOnlyList<Windows.Storage.IStorageItem> items = await e.DataView.GetStorageItemsAsync();
                    foreach (Windows.Storage.IStorageItem item in items)
                    {
                        if (item == null) continue;
                        if (item is Windows.Storage.StorageFolder)
                        {
                            ignored.Add("文件夹“" + item.Name + "”");
                            continue;
                        }
                        Windows.Storage.StorageFile file = item as Windows.Storage.StorageFile;
                        if (file == null)
                        {
                            ignored.Add(item.Name);
                            continue;
                        }
                        if (file.Name.EndsWith(".seat", StringComparison.OrdinalIgnoreCase)) seats.Add(file.Path);
                        else ignored.Add(file.Name);
                    }
                }
                catch (Exception ex)
                {
                    CrashLog.Note("RootGrid_Drop", ex.ToString());
                    ShowStartupInfo("读取拖入内容失败：" + UserErrorText.Describe(ex, "读取拖入的文件"));
                    return;
                }

                foreach (string path in seats)
                {
                    if (!await OpenFileAsync(path)) break;
                }

                if (ignored.Count > 0)
                {
                    StringBuilder sb = new();
                    sb.Append(seats.Count > 0 ? "已忽略 " + ignored.Count + " 个非 .seat 项：" : "仅支持拖入 .seat 班级文件：");
                    for (int i = 0; i < ignored.Count && i < 5; i++)
                        sb.Append(i == 0 ? "" : "、").Append(ignored[i]);
                    if (ignored.Count > 5) sb.Append(" 等");
                    ShowStartupInfo(sb.ToString());
                }
            });
        }

        private bool _closePromptPending;

        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            if (_closingConfirmed) return;
            if (_state.IsArranging)
            {
                // 允许退出时取消正在进行的排座，而不是强制用户等待长计算结束。
                _state.CancelArrange();
            }
            // 演示模式会改窗口边框/尺寸，关闭前先恢复，避免保存到异常的窗口状态。
            if (_presentation != null && _presentation.IsActive) _presentation.Exit();
            // 规则编辑器中尚未点击“应用”的草稿不在文档模型里，退出前必须像关闭标签页一样让用户选择；
            // 已保存文档的未保存修改由 SaveExitState 自动落盘（或写恢复副本），不在此处重复打断。
            if (_closePromptPending)
            {
                args.Cancel = true;
                return;
            }
            if (HasUnsavedRuleDraft())
            {
                args.Cancel = true;
                _closePromptPending = true;
                DispatcherQueue.TryEnqueue(async () =>
                {
                    bool canClose = false;
                    try
                    {
                        canClose = await ConfirmRuleDraftBeforeLeaveAsync(ClassAction.ExitApp);
                        if (canClose && HasUnsavedRuleDraft())
                        {
                            _state.RaiseStatus("规则草稿尚未保存，已取消退出");
                            canClose = false;
                        }
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("ConfirmRuleDraftBeforeLeave", ex.ToString());
                        _state.RaiseStatus("关闭前确认规则草稿失败，已取消退出："
                            + UserErrorText.Describe(ex, "确认规则草稿"));
                        canClose = false;
                    }
                    finally
                    {
                        _closePromptPending = false;
                    }
                    if (canClose) this.Close();
                });
                return;
            }
            _closingConfirmed = true;
            if (!SaveExitState())
            {
                // 保存失败时取消退出，保留异常标记，避免下次启动误以为数据已完整落盘。
                _closingConfirmed = false;
                args.Cancel = true;
                return;
            }
            CrashGuard.MarkCleanExit();
        }

        private bool HasUnsavedRuleDraft()
        {
            return _pages.TryGetValue("rules", out FrameworkElement page)
                && page is RulesPage rules && rules.HasUnsavedDraft;
        }

        private bool SaveExitState()
        {
            try
            {
                if (!PersistActiveTab()) return false;
                if (!SaveSessionState())
                {
                    ShowStartupInfo("退出前保存标签会话失败，已取消退出。请检查数据目录写入权限。");
                    return false;
                }
                // 退出时强制写一次：关闭前已取消正在进行的排座，IsArranging 可能还没复位，
                // 非 force 的 FlushAutoSave 会因“排座中”返回 false，导致无法退出。
                if (_state.Class != null && !_state.FlushAutoSave(true))
                {
                    ShowStartupInfo("退出前自动保存失败，已取消退出："
                        + (_state.LastAutoSaveError ?? "无法写入自动保存文件"));
                    return false;
                }
                if (!SaveSessionState())
                {
                    ShowStartupInfo("退出前更新自动保存标签身份失败，已取消退出。");
                    return false;
                }
                if (!string.IsNullOrEmpty(_state.FilePath))
                    _state.Settings.LastClassFile = _state.FilePath;
                SaveWindowBounds();
                if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string error))
                {
                    ShowStartupInfo("退出前保存设置失败：" + (error ?? "无法写入配置文件"));
                    return false;
                }
                return true;
            }
            catch (Exception ex)
            {
                CrashLog.Note("SaveExitState", ex.ToString());
                ShowStartupInfo("退出前保存失败：" + UserErrorText.Describe(ex, "保存退出状态"));
                return false;
            }
        }

        private void MainWindow_Closed(object sender, WindowEventArgs args)
        {
            // 正常关闭已由 AppWindow_Closing 处理；这里只兜底保存。
            if (_closingConfirmed) return;
            _closingConfirmed = true;
            if (SaveExitState()) CrashGuard.MarkCleanExit();
        }

        #endregion
    }
}
