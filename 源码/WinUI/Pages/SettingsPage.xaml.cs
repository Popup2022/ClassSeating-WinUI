using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;
using WinRT.Interop;

namespace ClassSeating.WinUI.Pages
{
    public sealed partial class SettingsPage : UserControl, IPageLifecycle
    {
        private readonly AppState _state;
        private readonly DeferredRefreshGate _refreshGate = new();
        private bool _pendingClassChange;
        private bool _pendingPaths;
        private readonly IntPtr _hwnd;
        private readonly Dictionary<string, FrameworkElement> _editors = [];
        private bool _loading;
        private bool _classSettingChanged;
        // 本轮提交里“被按边界生效/被联动改动”的说明，用于把静默钳制变成可见反馈。
        private readonly List<string> _clampNotes = [];
        private string _category = "全部";

        private TextBox _txtDataDir;
        private TextBlock _lblAboutDataDir;
        private TextBlock _lblDataDirInfo;
        private TextBlock _lblPath;
        private TextBlock _lblAutoSavePath;
        private ToggleSwitch _tglAutoCreate;

        public SettingsPage(AppState state, IntPtr hwnd)
        {
            _state = state;
            _hwnd = hwnd;
            InitializeComponent();

            List<string> categories = ["全部", .. SettingsCatalog.Categories];
            ListCategories.ItemsSource = categories;

            _loading = true;
            ListCategories.SelectedIndex = 0;
            _loading = false;

            Rebuild();
            _state.ClassChanged += OnClassChanged;
            _state.AutoSaveStateChanged += OnAutoSaveStateChanged;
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
                _pendingPaths = false;
                RefreshPaths();
                Rebuild();
            }
            else if (_pendingPaths)
            {
                _pendingPaths = false;
                RefreshPaths();
            }
        }

        private void OnClassChanged()
        {
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingClassChange = true;
                return;
            }
            RefreshPaths();
            Rebuild();
        }

        private void OnAutoSaveStateChanged()
        {
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingPaths = true;
                return;
            }
            RefreshPaths();
        }

        public void FocusSearch()
        {
            TxtSearch.Focus(FocusState.Programmatic);
            TxtSearch.SelectAll();
        }

        private void Search_TextChanged(object sender, TextChangedEventArgs e)
        {
            BtnClearSearch.Visibility = string.IsNullOrEmpty(TxtSearch.Text)
                ? Visibility.Collapsed : Visibility.Visible;
            if (_loading) return;
            Rebuild();
        }

        private void BtnClearSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtSearch.Text = "";
            TxtSearch.Focus(FocusState.Programmatic);
        }

        private void Category_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            string selected = ListCategories.SelectedItem as string;
            _category = string.IsNullOrEmpty(selected) ? "全部" : selected;
            Rebuild();
        }

        private void Rebuild()
        {
            if (SettingsHost == null) return;
            bool wasLoading = _loading;
            _loading = true;

            SettingsHost.Children.Clear();
            _editors.Clear();
            _txtDataDir = null;
            _lblAboutDataDir = null;
            _lblDataDirInfo = null;
            _lblPath = null;
            _lblAutoSavePath = null;

            string keyword = TxtSearch.Text == null ? "" : TxtSearch.Text.Trim();
            List<SettingDescriptor> visible = SettingsCatalog.All
                .Where(d => (_category == "全部" || d.Category == _category) && d.Matches(keyword))
                .ToList();

            List<SettingDescriptor> globalItems = visible
                .Where(d => d.Scope == SettingScope.Global).ToList();
            List<SettingDescriptor> classItems = visible
                .Where(d => d.Scope == SettingScope.Class).ToList();

            AddScopeSection(SettingsHost, "全局设置", "对所有班级生效，保存在本机配置中。", globalItems);
            AddScopeSection(SettingsHost, "当前班级设置",
                "仅对「" + (_state.Class == null ? "当前班级" : _state.Class.Name)
                    + "」生效，随班级文件一起保存。", classItems);

            bool showDataCard = (_category == "全部" || _category == SettingsCatalog.CatData)
                && MatchesDataCard(keyword);
            if (showDataCard)
            {
                SettingsHost.Children.Add(BuildDataCard());
            }

            bool showAboutCard = _category == "全部" && MatchesAboutCard(keyword);
            if (showAboutCard) SettingsHost.Children.Add(BuildAboutCard());

            if (SettingsHost.Children.Count == 0)
            {
                TextBlock empty = new()
                {
                    Text = WorkflowText.SettingsEmptyHint(),
                    Style = QuietStyle()
                };
                SettingsHost.Children.Add(empty);
            }

            LblScope.Text = (_category == "全部" ? "全部设置" : _category)
                + " · 全局 " + globalItems.Count + " 项 · 本班 " + classItems.Count + " 项";

            _loading = wasLoading;
            if (showDataCard) RefreshPaths();
        }

        /// <summary>
        /// 按作用域渲染一组设置：先给出作用域标题与说明，再按“分类 · 分组”生成卡片。
        /// </summary>
        private void AddScopeSection(StackPanel host, string title, string subtitle,
            List<SettingDescriptor> items)
        {
            if (items.Count == 0) return;

            StackPanel header = new()
            {
                Spacing = 2,
                Margin = new Thickness(0, 8, 0, 0)
            };
            header.Children.Add(new TextBlock
            {
                Text = title,
                Style = StyleOf("SubsectionTitleStyle")
            });
            header.Children.Add(new TextBlock
            {
                Text = subtitle,
                Style = QuietStyle(),
                TextWrapping = TextWrapping.Wrap
            });
            host.Children.Add(header);

            List<string> groupOrder = [];
            Dictionary<string, List<SettingDescriptor>> groups = [];
            foreach (SettingDescriptor desc in items)
            {
                string groupKey = desc.Category + "|" + desc.Group;
                if (!groups.ContainsKey(groupKey))
                {
                    groups[groupKey] = [];
                    groupOrder.Add(groupKey);
                }
                groups[groupKey].Add(desc);
            }

            foreach (string groupKey in groupOrder)
            {
                List<SettingDescriptor> groupItems = groups[groupKey];
                SettingDescriptor first = groupItems[0];
                host.Children.Add(BuildGroupCard(first.Category, first.Group, groupItems));
            }
        }

        private static bool MatchesDataCard(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return true;
            const string text = "数据与文件 自动保存目录 备份 路径 配置文件 打开文件夹 恢复默认 自动创建 新建班级";
            return text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool MatchesAboutCard(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return true;
            const string text = "关于 版本 作者 Logy B站 日志 配置 目录 退出 异常 崩溃";
            return text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private Border BuildAboutCard()
        {
            StackPanel panel = new()
            {
                Spacing = 8
            };

            TextBlock title = new()
            {
                Text = "关于",
                Style = StyleOf("SubsectionTitleStyle")
            };
            panel.Children.Add(title);

            Version version = typeof(SettingsPage).Assembly.GetName().Version;
            panel.Children.Add(AboutLine("版本", version == null ? CrashLog.Version : version.ToString(3)));
            panel.Children.Add(AboutLine("作者", "Logy-Phenom"));
            HyperlinkButton bilibili = new()
            {
                Content = "B 站主页：https://space.bilibili.com/3493136462514282",
                NavigateUri = new Uri("https://space.bilibili.com/3493136462514282"),
                Padding = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Left
            };
            ToolTipService.SetToolTip(bilibili, "在浏览器中打开作者的 B 站主页");
            panel.Children.Add(bilibili);
            _lblAboutDataDir = AboutLine("数据目录", _state.Settings.GetAutoSaveDirectory());
            panel.Children.Add(_lblAboutDataDir);
            panel.Children.Add(AboutLine("配置文件", AppSettings.GetDefaultConfigPath()));
            panel.Children.Add(AboutLine("日志目录", CrashLog.DirectoryPath));
            panel.Children.Add(AboutLine("上次退出", CrashGuard.PreviousExitAbnormal
                ? "异常退出（已生成恢复提示）" : "正常退出"));

            StackPanel buttons = new()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8
            };

            Button openLog = new()
            {
                Content = "打开日志目录",
                Style = StyleOf("QuietButtonStyle")
            };
            ToolTipService.SetToolTip(openLog, "在文件资源管理器中打开诊断日志目录");
            openLog.Click += (_, _) => { OpenDirectory(CrashLog.DirectoryPath); };
            buttons.Children.Add(openLog);

            Button openConfig = new()
            {
                Content = "打开配置目录",
                Style = StyleOf("QuietButtonStyle")
            };
            ToolTipService.SetToolTip(openConfig, "在文件资源管理器中打开全局配置文件所在目录");
            openConfig.Click += (_, _) =>
            {
                string configDir = Path.GetDirectoryName(AppSettings.GetDefaultConfigPath());
                OpenDirectory(configDir);
            };
            buttons.Children.Add(openConfig);
            panel.Children.Add(buttons);

            Border card = new()
            {
                Style = StyleOf("CardStyle"),
                Child = panel
            };
            return card;
        }

        private static TextBlock AboutLine(string label, string value)
        {
            TextBlock line = new()
            {
                Text = label + "：" + (value ?? ""),
                Style = QuietStyle(),
                TextWrapping = TextWrapping.Wrap
            };
            return line;
        }

        private static bool DirectoryHasAnyFile(string dir)
        {
            try
            {
                return Directory.Exists(dir) && Directory.GetFiles(dir).Length > 0;
            }
            catch
            {
                // 目录存在但无法枚举（权限/占用）时按“有旧数据”处理，让后续迁移复制流程给出明确失败提示。
                try { return Directory.Exists(dir); }
                catch { return false; }
            }
        }

        private void OpenDirectory(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                Directory.CreateDirectory(path);
                Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                CrashLog.Note("OpenDirectory", ex.ToString());
                _state?.RaiseStatus("无法打开目录：" + ClassSeating.Services.ClassFileService.DescribeFileError(ex, "打开目录", path));
            }
        }

        private Border BuildGroupCard(string category, string group, List<SettingDescriptor> items)
        {
            StackPanel panel = new()
            {
                Spacing = 12
            };

            TextBlock title = new()
            {
                Text = group,
                Style = StyleOf("SubsectionTitleStyle")
            };
            panel.Children.Add(title);

            TextBlock subtitle = new()
            {
                Text = category,
                Style = QuietStyle()
            };
            panel.Children.Add(subtitle);

            foreach (SettingDescriptor desc in items)
            {
                panel.Children.Add(BuildRow(desc));
            }

            Border card = new()
            {
                Style = StyleOf("CardStyle"),
                Child = panel
            };
            return card;
        }

        private Grid BuildRow(SettingDescriptor desc)
        {
            Grid row = new()
            {
                ColumnSpacing = 16
            };

            ColumnDefinition textColumn = new()
            {
                Width = new GridLength(1, GridUnitType.Star)
            };
            ColumnDefinition controlColumn = new()
            {
                Width = GridLength.Auto
            };
            row.ColumnDefinitions.Add(textColumn);
            row.ColumnDefinitions.Add(controlColumn);

            StackPanel text = new()
            {
                Spacing = 2,
                VerticalAlignment = VerticalAlignment.Center
            };

            TextBlock title = new()
            {
                Text = desc.Title,
                TextWrapping = TextWrapping.Wrap
            };
            text.Children.Add(title);

            if (!string.IsNullOrEmpty(desc.Description))
            {
                TextBlock description = new()
                {
                    Text = desc.Description,
                    Style = QuietStyle(),
                    TextWrapping = TextWrapping.Wrap
                };
                text.Children.Add(description);
            }

            // 班级设置若已覆盖全局值，提供一键回落入口，明确“本班覆盖/跟随全局”的关系。
            if (desc.Scope == SettingScope.Class && _state.Class != null
                && _state.Class.GetSetting(desc.Key, null) != null)
            {
                HyperlinkButton follow = new()
                {
                    Content = "跟随全局值（" + DisplayValue(desc, GetGlobalSetting(desc.Key)) + "）",
                    Padding = new Thickness(0),
                    FontSize = 12
                };
                follow.Click += (_, _) =>
                {
                    if (!_state.PushUndo("修改班级设置")) return;
                    _state.Class.SetSetting(desc.Key, null);
                    _classSettingChanged = true;
                    _state.MarkDirty();
                    SaveConfig();
                    _state.RaiseSeatingChanged();
                    _state.Settings.NotifyChanged();
                    Rebuild();
                };
                text.Children.Add(follow);
            }
            row.Children.Add(text);

            FrameworkElement editor = CreateEditor(desc);
            editor.VerticalAlignment = VerticalAlignment.Center;
            AutomationProperties.SetName(editor, desc.Title ?? "");
            if (!string.IsNullOrEmpty(desc.Description))
                AutomationProperties.SetHelpText(editor, desc.Description);
            Grid.SetColumn(editor, 1);
            row.Children.Add(editor);
            _editors[desc.Key] = editor;
            return row;
        }

        private FrameworkElement CreateEditor(SettingDescriptor desc)
        {
            if (desc.Kind == SettingKind.Bool)
            {
                ToggleSwitch toggle = new()
                {
                    OnContent = "开",
                    OffContent = "关",
                    IsOn = GetSetting(desc.Key) == "True",
                    Tag = desc.Key
                };
                toggle.Toggled += Option_Toggled;
                return toggle;
            }

            if (desc.Kind == SettingKind.Int)
            {
                // 关闭控件自带的“非法输入被覆盖”：越界或清空时把原样留在框里，
                // 由提交逻辑按边界生效并在状态栏说明改了哪一项、按哪个值生效。
                string rangeCaption = FormValidationPolicy.RangeCaption(desc.Min, desc.Max, desc.Unit);
                NumberBox number = new()
                {
                    Minimum = desc.Min,
                    Maximum = desc.Max,
                    ValidationMode = NumberBoxValidationMode.Disabled,
                    SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                    Width = 150,
                    Header = rangeCaption,
                    Value = Clamp(ParseInt(GetSetting(desc.Key), desc.Min), desc.Min, desc.Max)
                };
                ToolTipService.SetToolTip(number, rangeCaption);
                if (!string.IsNullOrEmpty(desc.Unit))
                    AutomationProperties.SetHelpText(number, desc.Unit);
                number.Tag = desc.Key;
                number.ValueChanged += Number_ValueChanged;
                return number;
            }

            ComboBox combo = new()
            {
                ItemsSource = desc.EnumLabels,
                Width = 168,
                Tag = desc.Key
            };
            int index = Array.IndexOf(desc.EnumValues, GetSetting(desc.Key));
            combo.SelectedIndex = index >= 0 ? index : 0;
            combo.SelectionChanged += Enum_SelectionChanged;
            return combo;
        }

        private void Option_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            Commit();
        }

        private void Number_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_loading) return;
            Commit();
        }

        private void Enum_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            Commit();
        }

        private void Commit()
        {
            _classSettingChanged = false;
            ApplyEditors();
            SaveConfig();
            _state.ApplyAutoSaveSettings();
            _state.ApplyUndoSettings();
            _state.ApplyThemeSettings();
            _state.RaiseSeatingChanged();
            SyncClampedEditorValues();
            // 越界/留空/联动的改动会被按边界生效，界面数字框随即跳成另一个数；
            // 不在状态栏说明，用户只看到“我填的数字自己变了”。
            if (_clampNotes.Count > 0)
                _state.RaiseStatus(string.Join("；", _clampNotes.ToArray()));
            // 通知所有订阅方：本次批量修改结束，执行一次整体刷新。
            _state.Settings.NotifyChanged();
        }

        /// <summary>把被 clamp 的实际值写回数值框，避免界面显示 500、实际只生效 200。</summary>
        private void SyncClampedEditorValues()
        {
            _loading = true;
            try
            {
                foreach (KeyValuePair<string, FrameworkElement> pair in _editors)
                {
                    SettingDescriptor desc = SettingsCatalog.Find(pair.Key);
                    if (desc == null || desc.Kind != SettingKind.Int) continue;
                    NumberBox number = pair.Value as NumberBox;
                    if (number == null) continue;
                    int value = ParseInt(GetSetting(desc.Key), desc.Min);
                    if (Math.Abs(number.Value - value) > 0.001) number.Value = value;
                }
            }
            finally
            {
                _loading = false;
            }
        }

        private void ApplyEditors()
        {
            _clampNotes.Clear();
            foreach (KeyValuePair<string, FrameworkElement> pair in _editors)
            {
                SettingDescriptor desc = SettingsCatalog.Find(pair.Key);
                if (desc == null) continue;

                ToggleSwitch toggle = pair.Value as ToggleSwitch;
                if (toggle != null)
                {
                    SetSetting(desc.Key, toggle.IsOn ? "True" : "False");
                    continue;
                }

                NumberBox number = pair.Value as NumberBox;
                if (number != null)
                {
                    int current = ParseInt(GetSetting(desc.Key), desc.Min);
                    bool blank = double.IsNaN(number.Value) || double.IsInfinity(number.Value);
                    // 留空沿用当前值：以前毫无说明，用户会以为数字框被自动填了个奇怪的值。
                    int value = blank ? current : (int)Math.Round(number.Value);
                    int applied = Clamp(value, desc.Min, desc.Max);
                    if (blank)
                    {
                        _clampNotes.Add("“" + desc.Title + "”留空，保持当前 " + applied);
                    }
                    else if (applied != value)
                    {
                        _clampNotes.Add(FormValidationPolicy.ClampedSettingHint(
                            desc.Title, value, desc.Min, desc.Max, applied));
                    }
                    SetSetting(desc.Key, applied.ToString());
                    continue;
                }

                ComboBox combo = pair.Value as ComboBox;
                if (combo != null && desc.EnumValues != null)
                {
                    int index = combo.SelectedIndex;
                    if (index >= 0 && index < desc.EnumValues.Length)
                        SetSetting(desc.Key, desc.EnumValues[index]);
                }
            }

            AppSettings s = _state.Settings;
            if (s.MaxSeatWidth < s.MinSeatWidth)
            {
                // 抬高最大值是为了让两项自洽，但它改的是用户没碰过的那一项，必须说明。
                int previousMax = s.MaxSeatWidth;
                s.MaxSeatWidth = s.MinSeatWidth;
                _clampNotes.Add(FormValidationPolicy.SeatWidthPairHint(
                    s.MinSeatWidth, s.MaxSeatWidth, previousMax));
            }
        }

        private static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        /// <summary>把设置值转成适合界面展示的文本（开关显示为开/关，枚举显示为标签）。</summary>
        private static string DisplayValue(SettingDescriptor desc, string value)
        {
            if (desc == null || value == null) return value ?? "";
            if (desc.Kind == SettingKind.Bool) return value == "True" ? "开" : "关";
            if (desc.Kind == SettingKind.Enum && desc.EnumValues != null && desc.EnumLabels != null)
            {
                int index = Array.IndexOf(desc.EnumValues, value);
                if (index >= 0 && index < desc.EnumLabels.Length) return desc.EnumLabels[index];
            }
            return value;
        }

        private static int ParseInt(string text, int fallback)
        {
            if (int.TryParse(text, out int value)) return value;
            return fallback;
        }

        private string GetSetting(string key)
        {
            SettingDescriptor desc = SettingsCatalog.Find(key);
            if (desc != null && desc.Scope == SettingScope.Class && _state.Class != null)
                return _state.Class.GetSetting(key, GetGlobalSetting(key));
            return GetGlobalSetting(key);
        }

        /// <summary>读取全局设置（班级设置未覆盖时的回退值）。</summary>
        private string GetGlobalSetting(string key)
        {
            AppSettings s = _state.Settings;
            return key switch
            {
                "ShowStudentNumber" => s.ShowStudentNumber ? "True" : "False",
                "ShowGender" => s.ShowGender ? "True" : "False",
                "ShowHeight" => s.ShowHeight ? "True" : "False",
                "ShowVision" => s.ShowVision ? "True" : "False",
                "ShowGroup" => s.ShowGroup ? "True" : "False",
                "ShowLeader" => s.ShowLeader ? "True" : "False",
                "ShowGrade" => s.ShowGrade ? "True" : "False",
                "ShowNotes" => s.ShowNotes ? "True" : "False",
                "ConfirmOnClear" => s.ConfirmOnClear ? "True" : "False",
                "CloseLastTabAction" => s.CloseLastTabAction.ToString(),
                "AutoSaveSnapshot" => s.AutoSaveSnapshot ? "True" : "False",
                "MaxUndoSteps" => s.MaxUndoSteps.ToString(),
                "ThemeMode" => s.ThemeMode,
                "ShowLeaderOnSeat" => s.ShowLeaderOnSeat ? "True" : "False",
                "ShowVisionIconOnSeat" => s.ShowVisionIconOnSeat ? "True" : "False",
                "ShowHeightOnSeat" => s.ShowHeightOnSeat ? "True" : "False",
                "ShowGradeOnSeat" => s.ShowGradeOnSeat ? "True" : "False",
                "ShowGroupOnSeat" => s.ShowGroupOnSeat ? "True" : "False",
                "ShowRowNumber" => s.ShowRowNumber ? "True" : "False",
                "ShowColumnNumber" => s.ShowColumnNumber ? "True" : "False",
                "ShowSeatHoverCard" => s.ShowSeatHoverCard ? "True" : "False",
                "AutoZoomSeatingChart" => s.AutoZoomSeatingChart ? "True" : "False",
                "MinSeatWidth" => s.MinSeatWidth.ToString(),
                "MaxSeatWidth" => s.MaxSeatWidth.ToString(),
                "AutoSaveEnabled" => s.AutoSaveEnabled ? "True" : "False",
                "AutoSaveIntervalSeconds" => s.AutoSaveIntervalSeconds.ToString(),
                "MaxBackups" => s.MaxBackups.ToString(),
                "MaxRecentFiles" => s.MaxRecentFiles.ToString(),
                "MaxSolveSeconds" => s.MaxSolveSeconds.ToString(),
                "SolveStrength" => s.SolverStrength.ToString(),
                "MaxSnapshots" => s.MaxSnapshots.ToString(),
                "SolverSeed" => s.SolverSeed.ToString(),
                "UseGeneticAlgorithm" => s.UseGeneticAlgorithm ? "True" : "False",
                "UseParetoPopulation" => s.UseParetoPopulation ? "True" : "False",
                "SearchRandomness" => s.SearchRandomness.ToString(),
                _ => "",
            };
        }

        private void SetSetting(string key, string value, bool pushClassUndo = true)
        {
            SettingDescriptor desc = SettingsCatalog.Find(key);
            if (desc != null && desc.Scope == SettingScope.Class && _state.Class != null)
            {
                string globalValue = GetGlobalSetting(key);
                string current = _state.Class.GetSetting(key, globalValue);
                if (current == value) return;
                if (pushClassUndo && !_state.PushUndo("修改班级设置")) return;
                // 与全局值一致时直接移除覆盖，之后全局调整仍能自动生效。
                _state.Class.SetSetting(key, value == globalValue ? null : value);
                _classSettingChanged = true;
                _state.MarkDirty();
                return;
            }

            AppSettings s = _state.Settings;
            bool flag = value == "True";
            switch (key)
            {
                case "ShowStudentNumber": s.ShowStudentNumber = flag; break;
                case "ShowGender": s.ShowGender = flag; break;
                case "ShowHeight": s.ShowHeight = flag; break;
                case "ShowVision": s.ShowVision = flag; break;
                case "ShowGroup": s.ShowGroup = flag; break;
                case "ShowLeader": s.ShowLeader = flag; break;
                case "ShowGrade": s.ShowGrade = flag; break;
                case "ShowNotes": s.ShowNotes = flag; break;
                case "ConfirmOnClear": s.ConfirmOnClear = flag; break;
                case "AutoSaveSnapshot": s.AutoSaveSnapshot = flag; break;
                case "MaxUndoSteps": s.MaxUndoSteps = Clamp(ParseInt(value, s.MaxUndoSteps), 10, 200); break;
                case "ThemeMode":
                    if (value == "Light" || value == "Dark" || value == "System") s.ThemeMode = value;
                    break;
                case "ShowLeaderOnSeat": s.ShowLeaderOnSeat = flag; break;
                case "ShowVisionIconOnSeat": s.ShowVisionIconOnSeat = flag; break;
                case "ShowHeightOnSeat": s.ShowHeightOnSeat = flag; break;
                case "ShowGradeOnSeat": s.ShowGradeOnSeat = flag; break;
                case "ShowGroupOnSeat": s.ShowGroupOnSeat = flag; break;
                case "ShowRowNumber": s.ShowRowNumber = flag; break;
                case "ShowColumnNumber": s.ShowColumnNumber = flag; break;
                case "ShowSeatHoverCard": s.ShowSeatHoverCard = flag; break;
                case "AutoZoomSeatingChart": s.AutoZoomSeatingChart = flag; break;
                case "AutoSaveEnabled": s.AutoSaveEnabled = flag; break;
                case "MinSeatWidth": s.MinSeatWidth = Clamp(ParseInt(value, s.MinSeatWidth), 36, 120); break;
                case "MaxSeatWidth": s.MaxSeatWidth = Clamp(ParseInt(value, s.MaxSeatWidth), 60, 200); break;
                case "AutoSaveIntervalSeconds": s.AutoSaveIntervalSeconds = Clamp(ParseInt(value, s.AutoSaveIntervalSeconds), 1, 300); break;
                case "MaxBackups": s.MaxBackups = Clamp(ParseInt(value, s.MaxBackups), 0, 50); break;
                case "MaxRecentFiles": s.MaxRecentFiles = Clamp(ParseInt(value, s.MaxRecentFiles), 0, 50); break;
                case "MaxSolveSeconds": s.MaxSolveSeconds = Clamp(ParseInt(value, s.MaxSolveSeconds), 1, 120); break;
                case "SolveStrength": s.SolverStrength = SolveStrengthExtensions.Parse(value, s.SolverStrength); break;
                case "MaxSnapshots": s.MaxSnapshots = Clamp(ParseInt(value, s.MaxSnapshots), 1, 100); break;
                case "SolverSeed": s.SolverSeed = Clamp(ParseInt(value, s.SolverSeed), 0, 999999); break;
                case "UseGeneticAlgorithm": s.UseGeneticAlgorithm = flag; break;
                case "UseParetoPopulation": s.UseParetoPopulation = flag; break;
                case "SearchRandomness": s.SearchRandomness = Clamp(ParseInt(value, s.SearchRandomness), 0, 100); break;
                case "CloseLastTabAction":
                    if (Enum.TryParse(value, true, out CloseLastTabAction action)
                        && Enum.IsDefined(typeof(CloseLastTabAction), action))
                        s.CloseLastTabAction = action;
                    break;
            }
        }

        private void SaveConfig()
        {
            if (AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string error))
            {
                // 班级级设置写入的是班级对象，实时自动保存关闭时必须等用户保存 .seat 才会落盘。
                LblSaved.Text = _classSettingChanged && !_state.Settings.AutoSaveEnabled
                    ? "已应用 · 本班设置尚未写入班级文件，请保存班级"
                    : "已保存 · " + DateTime.Now.ToString("HH:mm:ss");
            }
            else
            {
                string reason = string.IsNullOrEmpty(error) ? "无法写入配置文件" : error;
                LblSaved.Text = "保存失败：" + reason;
                _state.RaiseStatus("设置保存失败：" + reason);
            }
        }

        private Border BuildDataCard()
        {
            StackPanel panel = new()
            {
                Spacing = 12
            };

            TextBlock title = new()
            {
                Text = "自动保存与备份",
                Style = StyleOf("SubsectionTitleStyle")
            };
            panel.Children.Add(title);

            TextBlock info = new()
            {
                Text = "每次修改后按设定的延迟自动写入下面的目录，软件启动时自动恢复上次内容。"
                    + "班级文件（.seat）仍可用“保存 / 另存为”单独导出。",
                Style = QuietStyle(),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(info);

            _txtDataDir = new TextBox
            {
                Header = "自动保存目录",
                IsReadOnly = true,
                TextWrapping = TextWrapping.NoWrap
            };
            panel.Children.Add(_txtDataDir);

            StackPanel buttons = new()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 8
            };

            Button pick = new()
            {
                Content = "选择文件夹…"
            };
            ToolTipService.SetToolTip(pick, "选择自动保存与备份的根目录；切换时会询问是否复制旧目录数据");
            pick.Click += BtnPickDataDir_Click;
            buttons.Children.Add(pick);

            Button open = new()
            {
                Content = "打开文件夹",
                Style = StyleOf("QuietButtonStyle")
            };
            ToolTipService.SetToolTip(open, "在文件资源管理器中打开当前自动保存目录");
            open.Click += BtnOpenDataDir_Click;
            buttons.Children.Add(open);

            Button resetDir = new()
            {
                Content = "恢复默认目录",
                Style = StyleOf("QuietButtonStyle")
            };
            ToolTipService.SetToolTip(resetDir, "把自动保存目录恢复为默认目录（不删除已有数据）");
            resetDir.Click += BtnResetDataDir_Click;
            buttons.Children.Add(resetDir);

            panel.Children.Add(buttons);

            _lblDataDirInfo = new TextBlock
            {
                Style = QuietStyle(),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(_lblDataDirInfo);

            _tglAutoCreate = new ToggleSwitch
            {
                Header = "新建班级时自动创建班级文件",
                OnContent = "开",
                OffContent = "关",
                IsOn = _state.Settings.AutoCreateFileOnNewClass
            };
            AutomationProperties.SetHelpText(_tglAutoCreate,
                "开启后新建标签页会立即在自动保存目录下生成同名 .seat 文件。");
            _tglAutoCreate.Toggled += BtnAutoCreateToggled;
            panel.Children.Add(_tglAutoCreate);

            TextBlock autoCreateHint = new()
            {
                Text = "开启后，新建标签页会立即在自动保存目录下生成一个同名 .seat 文件，"
                    + "标签页不再显示未保存警告；若目录不可写，仍会显示警告图标并可手动另存为。",
                Style = QuietStyle(),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(autoCreateHint);

            _lblAutoSavePath = new TextBlock
            {
                Style = QuietStyle(),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            panel.Children.Add(_lblAutoSavePath);

            StackPanel resetRow = new()
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10
            };

            Button resetAll = new()
            {
                Content = "恢复默认值",
                Style = StyleOf("DangerButtonStyle")
            };
            ToolTipService.SetToolTip(resetAll, "恢复全部设置（不会改变自动保存目录）");
            resetAll.Click += BtnReset_Click;
            resetRow.Children.Add(resetAll);

            TextBlock resetHint = new()
            {
                Text = "只重置设置项，不会删除已保存的班级数据。",
                Style = QuietStyle(),
                VerticalAlignment = VerticalAlignment.Center
            };
            resetRow.Children.Add(resetHint);
            panel.Children.Add(resetRow);

            _lblPath = new TextBlock
            {
                Style = QuietStyle(),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            panel.Children.Add(_lblPath);

            Border card = new()
            {
                Style = StyleOf("CardStyle"),
                Child = panel
            };
            return card;
        }

        private static Style StyleOf(string key)
        {
            // 用 as 降级：缺键时返回 null 而不是整页崩溃。
            return Application.Current.Resources[key] as Style;
        }

        private static Style QuietStyle()
        {
            return StyleOf("QuietTextStyle");
        }

        private void RefreshPaths()
        {
            string configPath = AppSettings.GetDefaultConfigPath();
            if (_lblPath != null)
            {
                _lblPath.Text = "配置文件：" + configPath;
                ToolTipService.SetToolTip(_lblPath, configPath);
            }

            bool custom = !string.IsNullOrWhiteSpace(_state.Settings.DataDirectory);
            string dir = _state.Settings.GetAutoSaveDirectory();
            if (_lblAboutDataDir != null)
            {
                _lblAboutDataDir.Text = "数据目录：" + dir;
                ToolTipService.SetToolTip(_lblAboutDataDir, dir);
            }

            if (_txtDataDir != null)
            {
                _txtDataDir.Text = dir;
                ToolTipService.SetToolTip(_txtDataDir, dir);
            }

            _lblDataDirInfo?.Text = (custom
                        ? "当前使用自定义目录。"
                        : "当前使用默认目录（用户数据目录 Data，不可写时自动回退）。")
                    + "\n自动保存文件：" + _state.Settings.GetAutoSavePath()
                    + "\n修改前备份目录：" + _state.Settings.GetBackupDirectory();

            if (_lblAutoSavePath != null)
            {
                if (_state.LastAutoSaveError != null)
                    _lblAutoSavePath.Text = "最近自动保存失败：" + _state.LastAutoSaveError;
                else if (_state.LastAutoSaveTime.HasValue)
                    _lblAutoSavePath.Text = "最近自动保存："
                        + _state.LastAutoSaveTime.Value.ToString("yyyy-MM-dd HH:mm:ss")
                        + (_state.Settings.AutoSaveEnabled ? "" : "（实时自动保存已关闭）");
                else
                    _lblAutoSavePath.Text = _state.Settings.AutoSaveEnabled
                        ? "尚未自动保存" : "尚未自动保存（实时自动保存已关闭）";
            }
        }

        private void BtnAutoCreateToggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _state.Settings.AutoCreateFileOnNewClass = _tglAutoCreate.IsOn;
            SaveConfig();
            _state.Settings.NotifyChanged();
        }

        private async void BtnPickDataDir_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "选择自动保存目录", async () =>
            {
                try
                {
                    FolderPicker picker = new()
                    {
                        SuggestedStartLocation = PickerLocationId.ComputerFolder
                    };
                    picker.FileTypeFilter.Add("*");
                    // 未打包应用必须把选择器绑定到窗口句柄，否则会直接抛异常。
                    InitializeWithWindow.Initialize(picker, _hwnd);
                    StorageFolder folder = await picker.PickSingleFolderAsync();
                    if (folder == null) return;
                    await ApplyDataDirectory(folder.Path);
                }
                catch (Exception ex)
                {
                    string input = await DialogHelper.InputAsync(this.XamlRoot, "自动保存目录",
                        "目录路径（留空恢复默认）", _state.Settings.GetAutoSaveDirectory());
                    if (input == null) return;
                    if (await ApplyDataDirectory(input.Trim()) && !string.IsNullOrWhiteSpace(input))
                        _state.RaiseStatus("文件夹选择器不可用（" + UserErrorText.Describe(ex, "打开文件夹选择器")
                            + "），已按输入路径设置自动保存目录。");
                }
            });
        }

        private async Task<bool> ApplyDataDirectory(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
                return await ChangeDataDirectory("", AppSettings.GetDefaultDataDirectory());
            string full;
            try
            {
                full = Path.GetFullPath(Environment.ExpandEnvironmentVariables(path.Trim().Trim('"')));
            }
            catch (Exception ex)
            {
                LblSaved.Text = "目录无效：" + UserErrorText.Describe(ex, "解析目录路径", path);
                _state.RaiseStatus("自动保存目录无效：" + path);
                return false;
            }
            return await ChangeDataDirectory(full, full);
        }

        private async Task<bool> ChangeDataDirectory(string settingValue, string full)
        {
            if (!AppSettings.CanWriteDirectory(full))
            {
                LblSaved.Text = "目录不可写：" + full;
                _state.RaiseStatus("该目录不可写，请换一个位置：" + full);
                return false;
            }

            string oldDir = _state.Settings.GetAutoSaveDirectory();
            string previousDataDirectory = _state.Settings.DataDirectory;
            if (!string.Equals(Path.GetFullPath(oldDir), full, StringComparison.OrdinalIgnoreCase))
            {
                if (DataDirectoryPolicy.HasExistingData(full, AppSettings.AutoSaveFileName,
                        AppSettings.BackupFolderName))
                {
                    LblSaved.Text = "目标目录已有自动保存或备份数据，未切换：" + full;
                    _state.RaiseStatus("目标目录已有自动保存或备份数据，为避免覆盖未切换目录");
                    return false;
                }
                string oldAuto = _state.Settings.GetAutoSavePath();
                string oldBackup = _state.Settings.GetBackupDirectory();
                bool hasOldData = File.Exists(oldAuto) || DirectoryHasAnyFile(oldBackup);
                List<string> copiedFiles = [];
                List<string> createdDirectories = [];
                if (hasOldData)
                {
                    ConfirmOutcome confirm = await DialogHelper.ConfirmWithOptionsAsync(this.XamlRoot,
                        "迁移自动保存数据",
                        ConfirmDialogText.DataDirectoryMigrationConfirm(oldDir),
                        "复制到新目录", "只切换不复制", "取消", true);
                    if (!string.IsNullOrEmpty(confirm.Error))
                    {
                        LblSaved.Text = "无法显示确认对话框，未切换目录：" + confirm.Error;
                        _state.RaiseStatus("无法确认是否迁移自动保存数据，已保持原目录：" + confirm.Error);
                        return false;
                    }
                    // “取消/关闭/Esc”必须真的什么都不做：旧口径把它当成“只切换不复制”，
                    // 等于按 Esc 也会改数据目录。现在只切换由独立按钮表达。
                    if (confirm.Choice == ConfirmChoice.None)
                    {
                        LblSaved.Text = "已取消切换自动保存目录，仍为：" + oldDir;
                        _state.RaiseStatus(ConfirmDialogText.DataDirectoryBlockedNote("已取消，保持原目录"));
                        return false;
                    }
                    bool copy = confirm.Choice == ConfirmChoice.Primary;
                    if (copy)
                    {
                        try
                        {
                            List<KeyValuePair<string, string>> copies = [];
                            if (File.Exists(oldAuto))
                            {
                                copies.Add(new KeyValuePair<string, string>(oldAuto,
                                    Path.Combine(full, Path.GetFileName(oldAuto))));
                                string oldMeta = AutoSaveProvenance.GetMetadataPath(oldAuto);
                                if (!string.IsNullOrEmpty(oldMeta) && File.Exists(oldMeta))
                                {
                                    copies.Add(new KeyValuePair<string, string>(oldMeta,
                                        Path.Combine(full, Path.GetFileName(oldMeta))));
                                }
                            }
                            string newBackup = Path.Combine(full, Path.GetFileName(oldBackup));
                            if (Directory.Exists(oldBackup))
                            {
                                foreach (string file in Directory.GetFiles(oldBackup))
                                    copies.Add(new KeyValuePair<string, string>(file,
                                        Path.Combine(newBackup, Path.GetFileName(file))));
                            }
                            // 同名文件可能属于另一份工作区，绝不能静默覆盖。
                            foreach (KeyValuePair<string, string> item in copies)
                            {
                                if (!File.Exists(item.Value)) continue;
                                LblSaved.Text = "目标目录已有同名数据，未覆盖：" + item.Value;
                                _state.RaiseStatus("迁移冲突，未切换目录：" + Path.GetFileName(item.Value));
                                return false;
                            }
                            if (!Directory.Exists(full))
                            {
                                Directory.CreateDirectory(full);
                                createdDirectories.Add(full);
                            }
                            if (copies.Count > 0 && !Directory.Exists(newBackup))
                            {
                                Directory.CreateDirectory(newBackup);
                                createdDirectories.Add(newBackup);
                            }
                            foreach (KeyValuePair<string, string> item in copies)
                            {
                                CopyFileWithTemp(item.Key, item.Value);
                                copiedFiles.Add(item.Value);
                            }
                        }
                        catch (Exception ex)
                        {
                            CrashLog.Note("ChangeDataDirectory.Copy", ex.ToString());
                            RollbackCopiedData(copiedFiles, createdDirectories);
                            string copyError = UserErrorText.Describe(ex, "复制旧数据", full);
                            LblSaved.Text = "复制旧数据失败：" + copyError;
                            _state.RaiseStatus("复制旧数据到新目录失败，未切换目录：" + copyError);
                            return false;
                        }
                    }
                }

                _state.Settings.DataDirectory = settingValue;
                if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string error))
                {
                    _state.Settings.DataDirectory = previousDataDirectory;
                    RollbackCopiedData(copiedFiles, createdDirectories);
                    RefreshPaths();
                    LblSaved.Text = "配置写入失败：" + error;
                    _state.RaiseStatus("自动保存目录未切换：" + error);
                    return false;
                }
                if (_state.Class != null && !_state.FlushAutoSave(true))
                {
                    string saveError = _state.LastAutoSaveError ?? "无法写入自动保存文件";
                    _state.Settings.DataDirectory = previousDataDirectory;
                    // 回滚配置前把本次可能写入新目录的自动保存/元数据/备份也纳入清理，
                    // 避免下次重试被同名冲突挡住；旧目录中的原始数据不受影响。
                    string newAuto = Path.Combine(full, AppSettings.AutoSaveFileName);
                    string newMeta = AutoSaveProvenance.GetMetadataPath(newAuto);
                    copiedFiles.Add(newAuto);
                    if (!string.IsNullOrEmpty(newMeta))
                    {
                        copiedFiles.Add(newMeta);
                        copiedFiles.Add(newMeta + ".bak");
                    }
                    copiedFiles.Add(newAuto + ".bak");
                    RollbackCopiedData(copiedFiles, createdDirectories);
                    if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(),
                            out string rollbackError))
                    {
                        RefreshPaths();
                        string detail = string.IsNullOrEmpty(rollbackError)
                            ? "无法写入配置文件" : rollbackError;
                        LblSaved.Text = "自动保存写入失败，已恢复原目录设置，但配置回滚失败：" + detail;
                        _state.RaiseStatus("自动保存写入失败，且配置回滚失败，下次启动可能仍使用新目录："
                            + detail);
                        return false;
                    }
                    RefreshPaths();
                    LblSaved.Text = "自动保存写入失败，已回滚目录：" + saveError;
                    _state.RaiseStatus("目录切换已回滚：" + saveError);
                    return false;
                }
            }
            else
            {
                _state.Settings.DataDirectory = settingValue;
                if (!AppSettings.SaveWithError(_state.Settings, AppSettings.GetDefaultConfigPath(), out string error))
                {
                    _state.Settings.DataDirectory = previousDataDirectory;
                    RefreshPaths();
                    LblSaved.Text = "配置写入失败：" + error;
                    _state.RaiseStatus("未切换自动保存目录：" + error);
                    return false;
                }
            }
            RefreshPaths();
            _state.RaiseStatus("自动保存目录已切换：" + full);
            return true;
        }

        /// <summary>复制到同目录临时文件并刷盘后改名落位，避免中断留下半写文件。</summary>
        private static void CopyFileWithTemp(string source, string destination)
        {
            string temp = destination + "." + Environment.ProcessId + "."
                + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (FileStream input = new(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream output = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    input.CopyTo(output);
                    output.Flush(true);
                }
                File.Move(temp, destination);
            }
            finally
            {
                try
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        /// <summary>回滚本次目录迁移中复制出的文件，并只删除本次新建且为空的目录。</summary>
        private static void RollbackCopiedData(List<string> files, List<string> directories)
        {
            if (files != null)
            {
                for (int i = files.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        if (!string.IsNullOrEmpty(files[i]) && File.Exists(files[i]))
                            File.Delete(files[i]);
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("ChangeDataDirectory.RollbackFile", ex.ToString());
                    }
                }
            }
            if (directories != null)
            {
                for (int i = directories.Count - 1; i >= 0; i--)
                {
                    try
                    {
                        string dir = directories[i];
                        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)
                            && !Directory.EnumerateFileSystemEntries(dir).Any())
                            Directory.Delete(dir);
                    }
                    catch (Exception ex)
                    {
                        CrashLog.Note("ChangeDataDirectory.RollbackDirectory", ex.ToString());
                    }
                }
            }
        }

        private void BtnOpenDataDir_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                string dir = _state.Settings.GetAutoSaveDirectory();
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true })?.Dispose();
            }
            catch (Exception ex)
            {
                CrashLog.Note("OpenDataDirectory", ex.ToString());
                string dir = _state.Settings.GetAutoSaveDirectory();
                _state.RaiseStatus("无法打开自动保存目录："
                    + UserErrorText.Describe(ex, "打开自动保存目录", dir));
            }
        }

        private async void BtnResetDataDir_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "恢复默认保存目录", ResetDataDirectoryAsync);
        }

        private async Task ResetDataDirectoryAsync()
        {
            if (await ApplyDataDirectory(""))
                _state.RaiseStatus("已恢复默认自动保存目录：" + _state.Settings.GetAutoSaveDirectory());
        }

        private async void BtnReset_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(this.XamlRoot, "恢复默认设置", ResetAllSettingsAsync);
        }

        private async Task ResetAllSettingsAsync()
        {
            // 先算出本班是否有会被重置的覆盖项，确认框才能说实话：
            // 只有班级覆盖项会进撤销栈，全局设置项是直接写配置文件的。
            bool classSettingsWillChange = false;
            if (_state.Class != null)
            {
                foreach (SettingDescriptor desc in SettingsCatalog.All)
                {
                    if (desc.Scope != SettingScope.Class) continue;
                    if (_state.Class.GetSetting(desc.Key, GetGlobalSetting(desc.Key)) != desc.DefaultValue)
                    {
                        classSettingsWillChange = true;
                        break;
                    }
                }
            }
            ConfirmResult reset = await DialogHelper.ConfirmWithErrorAsync(this.XamlRoot, "恢复默认值",
                ConfirmDialogText.RestoreDefaultsConfirm(classSettingsWillChange),
                "恢复默认", true);
            if (!string.IsNullOrEmpty(reset.Error))
            {
                // 确认框没能显示≠用户点了取消：写明原因，避免点了按钮像没反应却被当成“已取消”。
                LblSaved.Text = "无法显示确认对话框，未恢复默认值：" + reset.Error;
                _state.RaiseStatus("无法确认是否恢复默认值，未做修改：" + reset.Error);
                return;
            }
            if (!reset.Ok) return;

            if (classSettingsWillChange && !_state.PushUndo("修改班级设置")) return;

            foreach (SettingDescriptor desc in SettingsCatalog.All)
            {
                SetSetting(desc.Key, desc.DefaultValue, pushClassUndo: false);
            }
            SettingsCatalog.ResetDataCardSettings(_state.Settings);

            Rebuild();
            SaveConfig();
            _state.ApplyAutoSaveSettings();
            _state.ApplyUndoSettings();
            _state.ApplyThemeSettings();
            _state.RaiseSeatingChanged();
            _state.RaiseClassChanged();
            _state.RaiseStatus("设置已恢复默认值");
        }
    }
}
