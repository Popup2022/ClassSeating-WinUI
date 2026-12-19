using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using ClassSeating.WinUI.Helpers;

namespace ClassSeating.Models
{
    /// <summary>
    /// 关闭最后一个标签页时的行为
    /// </summary>
    public enum CloseLastTabAction
    {
        CloseWindow = 0,  // 关闭窗口（先处理未保存内容）
        NewTab = 1,       // 新建一个空白标签
        None = 2          // 不允许关闭最后一个标签
    }

    /// <summary>
    /// WinUI 版应用设置（与 WinForms 版共用同一份 settings.ini 的键名）。
    /// </summary>
    public class AppSettings
    {
        /// <summary>配置项被修改（批量或单次）后触发。订阅方收到后做轻量刷新（Rebuild / RefreshColumns 等），不得再次改设置避免递归。</summary>
        public event Action Changed;

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        public void NotifyChanged()
        {
            // 防御：订阅方在 Changed 事件中再次调用 NotifyChanged（或设置 setter 间接触发）会抛 StackOverflow。
            // 这里不做锁保护，调用方须保证只在批量修改结束后调一次。
            try { Changed?.Invoke(); }
            catch { /* 订阅方异常不影响主流程 */ }
        }

        public bool ShowStudentNumber { get; set; }
        public bool ShowGender { get; set; }
        public bool ShowHeight { get; set; }
        public bool ShowVision { get; set; }
        public bool ShowGroup { get; set; }
        public bool ShowLeader { get; set; }
        public bool ShowGrade { get; set; }
        public bool ShowNotes { get; set; }

        public bool ShowLeaderOnSeat { get; set; }
        public bool ShowHeightOnSeat { get; set; }
        public bool ShowVisionIconOnSeat { get; set; }
        public bool ShowGradeOnSeat { get; set; }
        public bool ShowGroupOnSeat { get; set; }
        public bool ShowRowNumber { get; set; }
        public bool ShowColumnNumber { get; set; }
        public bool AutoZoomSeatingChart { get; set; }
        public bool ShowSeatHoverCard { get; set; }
        public int MinSeatWidth { get; set; }
        public int MaxSeatWidth { get; set; }

        public bool ConfirmOnClear { get; set; }

        public int MaxSolveSeconds { get; set; }
        public SolveStrength SolverStrength { get; set; }
        public bool UseGeneticAlgorithm { get; set; }
        public bool UseParetoPopulation { get; set; }
        public int SearchRandomness { get; set; }
        public bool AutoSaveSnapshot { get; set; }
        public int MaxSnapshots { get; set; }

        public bool SaveOnExit { get; set; }
        public string LastOpenFile { get; set; }
        public string LastClassFile { get; set; }
        public string RecentFiles { get; set; }
        public bool AutoRestoreLastClass { get; set; }

        /// <summary>最近打开列表的上限。</summary>
        public int MaxRecentFiles { get; set; }

        /// <summary>收藏的班级文件路径，| 分隔。</summary>
        public string Favorites { get; set; }

        /// <summary>班级库额外扫描的目录，| 分隔。</summary>
        public string LibraryFolders { get; set; }

        /// <summary>撤销栈最大步数。</summary>
        public int MaxUndoSteps { get; set; }

        /// <summary>主题：System / Light / Dark。</summary>
        public string ThemeMode { get; set; }

        // 上次关闭时的窗口位置与尺寸（[Window] 段）。
        public int WindowX { get; set; }
        public int WindowY { get; set; }
        public int WindowWidth { get; set; }
        public int WindowHeight { get; set; }
        public int WindowDpi { get; set; }
        public string WindowState { get; set; }

        /// <summary>自动保存目录。空字符串表示使用默认用户数据目录（不可写时依次回退，不会优先写发布目录）。</summary>
        public string DataDirectory { get; set; }

        /// <summary>新建班级标签页时，是否立即在自动保存目录下创建对应的 .seat 文件。</summary>
        public bool AutoCreateFileOnNewClass { get; set; }

        /// <summary>是否启用实时自动保存。</summary>
        public bool AutoSaveEnabled { get; set; }

        /// <summary>自动保存延迟（秒），1~300。</summary>
        public int AutoSaveIntervalSeconds { get; set; }

        /// <summary>切换班级时保留的自动备份数量，0 表示不备份。</summary>
        public int MaxBackups { get; set; }

        /// <summary>关闭最后一个标签页时的行为。</summary>
        public CloseLastTabAction CloseLastTabAction { get; set; }

        /// <summary>排座求解器的随机种子，0 表示每次随机。</summary>
        public int SolverSeed { get; set; }

        /// <summary>自动保存文件名（固定放在 DataDirectory 下）。</summary>
        public const string AutoSaveFileName = "自动保存.seat";
        public const string BackupFolderName = "自动备份";

        // 读取时保留下来的未知键（section|key → value），保存时原样写回。
        private readonly Dictionary<string, string> _unknown = [];

        /// <summary>配置文件存在但读取失败时的错误信息（仅内存状态，不写回）。</summary>
        [field: NonSerialized]
        public string LoadError { get; set; }

        /// <summary>上次读取是否失败；再次保存前会先备份损坏文件。</summary>
        [field: NonSerialized]
        public bool LoadFailed { get; set; }

        public AppSettings()
        {
            ShowStudentNumber = true;
            ShowGender = true;
            ShowHeight = false;
            ShowVision = false;
            ShowGroup = false;
            ShowLeader = false;
            ShowGrade = false;
            ShowNotes = true;

            ShowLeaderOnSeat = false;
            ShowHeightOnSeat = false;
            ShowVisionIconOnSeat = true;
            ShowGradeOnSeat = false;
            ShowGroupOnSeat = false;
            ShowRowNumber = true;
            ShowColumnNumber = true;
            AutoZoomSeatingChart = true;
            ShowSeatHoverCard = true;
            MinSeatWidth = 50;
            MaxSeatWidth = 140;

            ConfirmOnClear = true;

            MaxSolveSeconds = 10;
            SolverStrength = SolveStrength.Balanced;
            UseGeneticAlgorithm = false;
            UseParetoPopulation = false;
            SearchRandomness = 100;
            AutoSaveSnapshot = true;
            MaxSnapshots = 20;

            SaveOnExit = false;
            LastOpenFile = "";
            LastClassFile = "";
            RecentFiles = "";
            MaxRecentFiles = 10;
            Favorites = "";
            LibraryFolders = "";
            AutoRestoreLastClass = true;
            DataDirectory = "";
            AutoCreateFileOnNewClass = true;

            MaxUndoSteps = 50;
            ThemeMode = "System";
            WindowX = 0;
            WindowY = 0;
            WindowWidth = 0;
            WindowHeight = 0;
            WindowDpi = 96;
            WindowState = "Normal";

            AutoSaveEnabled = true;
            AutoSaveIntervalSeconds = 1;
            MaxBackups = 10;
            CloseLastTabAction = CloseLastTabAction.CloseWindow;
            SolverSeed = 0;
        }

        public List<string> GetRecentFiles()
        {
            List<string> list = ParsePathList(RecentFiles, false);
            // 上限设置降低后立即在展示/班级库读取口径生效，而不是等到下一次添加最近文件。
            int cap = MaxRecentFiles <= 0 ? 10 : MaxRecentFiles;
            if (list.Count > cap) list.RemoveRange(cap, list.Count - cap);
            return list;
        }

        public void AddRecentFile(string path)
        {
            string normalized = PathIdentity.NormalizePath(path);
            if (string.IsNullOrEmpty(normalized)) return;
            List<string> list = GetRecentFiles();
            list.RemoveAll(p => PathIdentity.FileEquals(p, normalized));
            list.Insert(0, normalized);
            int cap = MaxRecentFiles <= 0 ? 10 : MaxRecentFiles;
            while (list.Count > cap) list.RemoveAt(list.Count - 1);
            RecentFiles = string.Join("|", list);
        }

        public List<string> GetFavorites()
        {
            return ParsePathList(Favorites, false);
        }

        public void ToggleFavorite(string path)
        {
            string normalized = PathIdentity.NormalizePath(path);
            if (string.IsNullOrEmpty(normalized)) return;
            List<string> list = GetFavorites();
            int index = list.FindIndex(p => PathIdentity.FileEquals(p, normalized));
            if (index >= 0) list.RemoveAt(index);
            else list.Insert(0, normalized);
            Favorites = string.Join("|", list);
        }

        public bool IsFavorite(string path)
        {
            foreach (string p in GetFavorites())
                if (PathIdentity.FileEquals(p, path)) return true;
            return false;
        }

        public List<string> GetLibraryFolders()
        {
            return ParsePathList(LibraryFolders, true);
        }

        public void SetLibraryFolders(List<string> folders)
        {
            List<string> normalized = [];
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            if (folders != null)
            {
                foreach (string folder in folders)
                {
                    string path = PathIdentity.NormalizeDirectoryPath(folder);
                    if (string.IsNullOrEmpty(path)) continue;
                    if (seen.Add(path)) normalized.Add(path);
                }
            }
            LibraryFolders = string.Join("|", normalized);
        }

        private static List<string> ParsePathList(string raw, bool directory)
        {
            List<string> list = [];
            if (string.IsNullOrEmpty(raw)) return list;
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            foreach (string part in raw.Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string path = directory
                    ? PathIdentity.NormalizeDirectoryPath(part)
                    : PathIdentity.NormalizePath(part);
                if (string.IsNullOrEmpty(path)) continue;
                if (seen.Add(path)) list.Add(path);
            }
            return list;
        }

        private static string GetAppDataDir()
        {
            // 程序可能安装在 Program Files（只读），配置与恢复文件放到用户数据目录。
            string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return ClassSeating.WinUI.Helpers.DataDirectoryPolicy.GetAppDataDirectory(root);
        }

        public static string GetDefaultConfigPath()
        {
            return Path.Combine(GetAppDataDir(), "settings.ini");
        }

        public static string GetSessionRecoveryPath()
        {
            return Path.Combine(GetAppDataDir(), "last-session.seat");
        }

        private static string _defaultDataDir;
        private static readonly object DefaultDirLock = new();

        /// <summary>
        /// 默认自动保存/备份目录固定在 %LOCALAPPDATA%\ClassSeating\Data；
        /// 目录不可写时回退用户数据根目录，再回退程序目录（便携/受限环境兜底）。
        /// </summary>
        public static string GetDefaultDataDirectory()
        {
            lock (DefaultDirLock)
            {
                if (_defaultDataDir == null)
                {
                    _defaultDataDir = ClassSeating.WinUI.Helpers.DataDirectoryPolicy.GetDefaultDataDirectory(
                        GetAppDataDir(), AppContext.BaseDirectory, CanWriteDirectory);
                }
                return _defaultDataDir;
            }
        }

        /// <summary>当前生效的自动保存目录：显式配置 DataDirectory 时优先，否则使用默认用户数据目录。</summary>
        public string GetAutoSaveDirectory()
        {
            return ClassSeating.WinUI.Helpers.DataDirectoryPolicy.ResolveAutoSaveDirectory(
                DataDirectory, GetDefaultDataDirectory());
        }

        public string GetAutoSavePath()
        {
            return Path.Combine(GetAutoSaveDirectory(), AutoSaveFileName);
        }

        public string GetBackupDirectory()
        {
            return Path.Combine(GetAutoSaveDirectory(), BackupFolderName);
        }

        /// <summary>目录存在（或可创建）且能真实写入文件时返回 true。</summary>
        public static bool CanWriteDirectory(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) return false;
            string probe = null;
            try
            {
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                // 探针名带上进程号：进程中途被结束、或删除探针失败时留下的 .tmp，
                // 下次启动能按“归属进程已退出”回收（见 AutoSaveProvenance.CleanupStaleWriteProbeFiles）。
                probe = Path.Combine(dir, ".write-probe-" + Environment.ProcessId.ToString(CultureInfo.InvariantCulture)
                    + "-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (FileStream fs = File.Open(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.WriteByte(0);
                }
                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                // 写成功与否都要清探针，删除失败留给下次启动回收，不在目录里长期堆积隐藏文件。
                if (probe != null) { try { if (File.Exists(probe)) File.Delete(probe); } catch { } }
            }
        }

        public static bool Save(AppSettings settings, string filePath)
        {
            return SaveWithError(settings, filePath, out _);
        }

        public static bool SaveWithError(AppSettings settings, string filePath, out string error)
        {
            error = null;
            try
            {
                string dir = Path.GetDirectoryName(filePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                // 上次读取失败时先留一份损坏文件备份，再允许写入，避免直接覆盖用户配置。
                if (settings.LoadFailed && File.Exists(filePath))
                {
                    // 时间戳固定 InvariantCulture，与导出文件名同一口径。
                    string corrupt = filePath + ".corrupt-" + ExportFileNames.StampSecond(DateTime.Now);
                    try { File.Copy(filePath, corrupt, true); }
                    catch (Exception ex) when (ClassSeating.Services.ClassFileService.IsFileAccessException(ex))
                    {
                        error = "配置文件读取失败后的备份未成功（"
                            + ClassSeating.Services.ClassFileService.DescribeFileError(ex, "备份配置文件", corrupt)
                            + "），为避免覆盖原配置已取消保存。请先手动备份该文件或检查文件占用/权限后重试。";
                        return false;
                    }
                }
                using (StringWriter sw = new())
                {
                    sw.WriteLine("; 班级排座系统配置文件");
                    sw.WriteLine("; 生成时间: " + ExportFileNames.FullTimestamp(DateTime.Now));
                    sw.WriteLine();
                    sw.WriteLine("[StudentAttributes]");
                    sw.WriteLine("ShowStudentNumber=" + settings.ShowStudentNumber);
                    sw.WriteLine("ShowGender=" + settings.ShowGender);
                    sw.WriteLine("ShowHeight=" + settings.ShowHeight);
                    sw.WriteLine("ShowVision=" + settings.ShowVision);
                    sw.WriteLine("ShowGroup=" + settings.ShowGroup);
                    sw.WriteLine("ShowLeader=" + settings.ShowLeader);
                    sw.WriteLine("ShowGrade=" + settings.ShowGrade);
                    sw.WriteLine("ShowNotes=" + settings.ShowNotes);
                    sw.WriteLine();
                    sw.WriteLine("[SeatingChart]");
                    sw.WriteLine("ShowLeaderOnSeat=" + settings.ShowLeaderOnSeat);
                    sw.WriteLine("ShowHeightOnSeat=" + settings.ShowHeightOnSeat);
                    sw.WriteLine("ShowVisionIconOnSeat=" + settings.ShowVisionIconOnSeat);
                    sw.WriteLine("ShowGradeOnSeat=" + settings.ShowGradeOnSeat);
                    sw.WriteLine("ShowGroupOnSeat=" + settings.ShowGroupOnSeat);
                    sw.WriteLine("ShowRowNumber=" + settings.ShowRowNumber);
                    sw.WriteLine("ShowColumnNumber=" + settings.ShowColumnNumber);
                    sw.WriteLine("AutoZoomSeatingChart=" + settings.AutoZoomSeatingChart);
                    sw.WriteLine("ShowSeatHoverCard=" + settings.ShowSeatHoverCard);
                    sw.WriteLine("MinSeatWidth=" + settings.MinSeatWidth);
                    sw.WriteLine("MaxSeatWidth=" + settings.MaxSeatWidth);
                    sw.WriteLine();
                    sw.WriteLine("[UI]");
                    sw.WriteLine("ConfirmOnClear=" + settings.ConfirmOnClear);
                    sw.WriteLine();
                    sw.WriteLine("[Seating]");
                    sw.WriteLine("MaxSolveSeconds=" + settings.MaxSolveSeconds);
                    sw.WriteLine("AutoSaveSnapshot=" + settings.AutoSaveSnapshot);
                    sw.WriteLine("MaxSnapshots=" + settings.MaxSnapshots);
                    sw.WriteLine();
                    sw.WriteLine("[General]");
                    sw.WriteLine("SaveOnExit=" + settings.SaveOnExit);
                    sw.WriteLine("LastOpenFile=" + settings.LastOpenFile);
                    sw.WriteLine("LastClassFile=" + settings.LastClassFile);
                    sw.WriteLine("RecentFiles=" + settings.RecentFiles);
                    sw.WriteLine("MaxRecentFiles=" + settings.MaxRecentFiles);
                    sw.WriteLine("AutoRestoreLastClass=" + settings.AutoRestoreLastClass);
                    sw.WriteLine("CloseLastTabAction=" + settings.CloseLastTabAction.ToString());
                    sw.WriteLine("MaxUndoSteps=" + settings.MaxUndoSteps);
                    sw.WriteLine("ThemeMode=" + settings.ThemeMode);
                    sw.WriteLine();
                    sw.WriteLine("[AutoSave]");
                    sw.WriteLine("AutoSaveEnabled=" + settings.AutoSaveEnabled);
                    sw.WriteLine("AutoSaveIntervalSeconds=" + settings.AutoSaveIntervalSeconds);
                    sw.WriteLine("MaxBackups=" + settings.MaxBackups);
                    sw.WriteLine();
                    sw.WriteLine("[Solver]");
                    sw.WriteLine("SolverStrength=" + settings.SolverStrength);
                    sw.WriteLine("UseGeneticAlgorithm=" + settings.UseGeneticAlgorithm);
                    sw.WriteLine("UseParetoPopulation=" + settings.UseParetoPopulation);
                    sw.WriteLine("SearchRandomness=" + settings.SearchRandomness);
                    sw.WriteLine("SolverSeed=" + settings.SolverSeed);
                    sw.WriteLine();
                    sw.WriteLine("[Files]");
                    sw.WriteLine("DataDirectory=" + settings.DataDirectory);
                    sw.WriteLine("AutoCreateFileOnNewClass=" + settings.AutoCreateFileOnNewClass);
                    sw.WriteLine("Favorites=" + settings.Favorites);
                    sw.WriteLine("LibraryFolders=" + settings.LibraryFolders);
                    sw.WriteLine();
                    sw.WriteLine("[Window]");
                    sw.WriteLine("X=" + settings.WindowX);
                    sw.WriteLine("Y=" + settings.WindowY);
                    sw.WriteLine("Width=" + settings.WindowWidth);
                    sw.WriteLine("Height=" + settings.WindowHeight);
                    sw.WriteLine("Dpi=" + settings.WindowDpi);
                    sw.WriteLine("State=" + settings.WindowState);

                    // 手改或旧版写入的未知键原样保留，避免升级后丢失
                    if (settings._unknown.Count > 0)
                    {
                        sw.WriteLine();
                        foreach (KeyValuePair<string, string> kv in settings._unknown)
                        {
                            string[] parts = kv.Key.Split('|');
                            if (parts.Length != 2) continue;
                            sw.WriteLine("[" + parts[0] + "]");
                            sw.WriteLine(parts[1] + "=" + kv.Value);
                            sw.WriteLine();
                        }
                    }
                    ClassSeating.WinUI.Helpers.AtomicFile.WriteAllText(filePath, sw.ToString());
                }
                settings.LoadFailed = false;
                settings.LoadError = null;
                return true;
            }
            catch (Exception ex)
            {
                error = ex is System.IO.IOException io
                    && (ex is ClassSeating.Services.FriendlyFileIOException
                        || (io.Message ?? "").StartsWith("无法替换文件", StringComparison.Ordinal)
                        || (io.Message ?? "").StartsWith("无法创建保存目录", StringComparison.Ordinal))
                    ? io.Message
                    : ClassSeating.Services.ClassFileService.DescribeFileError(ex, "保存配置文件", filePath);
                return false;
            }
        }

        public static AppSettings Load(string filePath)
        {
            AppSettings settings = new();
            if (!File.Exists(filePath)) return settings;

            try
            {
                string[] lines = File.ReadAllLines(filePath);
                string section = "";
                foreach (string line in lines)
                {
                    string trim = line.Trim();
                    if (trim.Length == 0 || trim.StartsWith(";") || trim.StartsWith("#")) continue;
                    if (trim.StartsWith("[") && trim.EndsWith("]"))
                    {
                        section = trim[1..^1];
                        continue;
                    }
                    int idx = trim.IndexOf('=');
                    if (idx <= 0) continue;
                    string key = trim[..idx].Trim();
                    string val = trim[(idx + 1)..].Trim();

                    switch (section)
                    {
                        case "StudentAttributes":
                            if (key == "ShowStudentNumber") settings.ShowStudentNumber = PBool(val, settings.ShowStudentNumber);
                            else if (key == "ShowGender") settings.ShowGender = PBool(val, settings.ShowGender);
                            else if (key == "ShowHeight") settings.ShowHeight = PBool(val, settings.ShowHeight);
                            else if (key == "ShowVision") settings.ShowVision = PBool(val, settings.ShowVision);
                            else if (key == "ShowGroup") settings.ShowGroup = PBool(val, settings.ShowGroup);
                            else if (key == "ShowLeader") settings.ShowLeader = PBool(val, settings.ShowLeader);
                            else if (key == "ShowGrade") settings.ShowGrade = PBool(val, settings.ShowGrade);
                            else if (key == "ShowNotes") settings.ShowNotes = PBool(val, settings.ShowNotes);
                            break;
                        case "SeatingChart":
                            if (key == "ShowLeaderOnSeat") settings.ShowLeaderOnSeat = PBool(val, settings.ShowLeaderOnSeat);
                            else if (key == "ShowHeightOnSeat") settings.ShowHeightOnSeat = PBool(val, settings.ShowHeightOnSeat);
                            else if (key == "ShowVisionIconOnSeat") settings.ShowVisionIconOnSeat = PBool(val, settings.ShowVisionIconOnSeat);
                            else if (key == "ShowGradeOnSeat") settings.ShowGradeOnSeat = PBool(val, settings.ShowGradeOnSeat);
                            else if (key == "ShowGroupOnSeat") settings.ShowGroupOnSeat = PBool(val, settings.ShowGroupOnSeat);
                            else if (key == "ShowRowNumber") settings.ShowRowNumber = PBool(val, settings.ShowRowNumber);
                            else if (key == "ShowColumnNumber") settings.ShowColumnNumber = PBool(val, settings.ShowColumnNumber);
                            else if (key == "AutoZoomSeatingChart") settings.AutoZoomSeatingChart = PBool(val, settings.AutoZoomSeatingChart);
                            else if (key == "ShowSeatHoverCard") settings.ShowSeatHoverCard = PBool(val, settings.ShowSeatHoverCard);
                            else if (key == "MinSeatWidth") settings.MinSeatWidth = PInt(val, settings.MinSeatWidth);
                            else if (key == "MaxSeatWidth") settings.MaxSeatWidth = PInt(val, settings.MaxSeatWidth);
                            break;
                        case "UI":
                            if (key == "ConfirmOnClear") settings.ConfirmOnClear = PBool(val, settings.ConfirmOnClear);
                            break;
                        case "Seating":
                            if (key == "MaxSolveSeconds") settings.MaxSolveSeconds = PInt(val, settings.MaxSolveSeconds);
                            else if (key == "AutoSaveSnapshot") settings.AutoSaveSnapshot = PBool(val, settings.AutoSaveSnapshot);
                            else if (key == "MaxSnapshots") settings.MaxSnapshots = PInt(val, settings.MaxSnapshots);
                            break;
                        case "General":
                            if (key == "SaveOnExit") settings.SaveOnExit = PBool(val, settings.SaveOnExit);
                            else if (key == "LastOpenFile") settings.LastOpenFile = val;
                            else if (key == "LastClassFile") settings.LastClassFile = val;
                            else if (key == "RecentFiles") settings.RecentFiles = val;
                            else if (key == "MaxRecentFiles") settings.MaxRecentFiles = PInt(val, settings.MaxRecentFiles);
                            else if (key == "AutoRestoreLastClass") settings.AutoRestoreLastClass = PBool(val, settings.AutoRestoreLastClass);
                            else if (key == "CloseLastTabAction") settings.CloseLastTabAction = ParseCloseAction(val);
                            else if (key == "MaxUndoSteps") settings.MaxUndoSteps = PInt(val, settings.MaxUndoSteps);
                            else if (key == "ThemeMode") settings.ThemeMode = val;
                            else if (key == "DataDirectory") settings.DataDirectory = val;
                            break;
                        case "AutoSave":
                            if (key == "AutoSaveEnabled") settings.AutoSaveEnabled = PBool(val, settings.AutoSaveEnabled);
                            else if (key == "AutoSaveIntervalSeconds") settings.AutoSaveIntervalSeconds = PInt(val, settings.AutoSaveIntervalSeconds);
                            else if (key == "MaxBackups") settings.MaxBackups = PInt(val, settings.MaxBackups);
                            break;
                        case "Solver":
                            if (key == "SolverStrength") settings.SolverStrength = SolveStrengthExtensions.Parse(val);
                            else if (key == "UseGeneticAlgorithm") settings.UseGeneticAlgorithm = PBool(val, settings.UseGeneticAlgorithm);
                            else if (key == "UseParetoPopulation") settings.UseParetoPopulation = PBool(val, settings.UseParetoPopulation);
                            else if (key == "SearchRandomness") settings.SearchRandomness = PInt(val, settings.SearchRandomness);
                            else if (key == "SolverSeed") settings.SolverSeed = PInt(val, settings.SolverSeed);
                            break;
                        case "Files":
                            if (key == "DataDirectory") settings.DataDirectory = val;
                            else if (key == "AutoCreateFileOnNewClass") settings.AutoCreateFileOnNewClass = PBool(val, settings.AutoCreateFileOnNewClass);
                            else if (key == "Favorites") settings.Favorites = val;
                            else if (key == "LibraryFolders") settings.LibraryFolders = val;
                            break;
                        case "Window":
                            if (key == "X") settings.WindowX = PInt(val, settings.WindowX);
                            else if (key == "Y") settings.WindowY = PInt(val, settings.WindowY);
                            else if (key == "Width") settings.WindowWidth = PInt(val, settings.WindowWidth);
                            else if (key == "Height") settings.WindowHeight = PInt(val, settings.WindowHeight);
                            else if (key == "Dpi") settings.WindowDpi = PInt(val, settings.WindowDpi);
                            else if (key == "State") settings.WindowState = val;
                            break;
                    }

                    if (!IsKnownKey(section, key))
                        settings._unknown[section + "|" + key] = val;
                }
            }
            catch (Exception ex)
            {
                settings.LoadError = ClassSeating.Services.ClassFileService.DescribeFileError(
                    ex, "读取配置文件", filePath);
                settings.LoadFailed = true;
            }

            // 旧文件/手工编辑可能写入越界数值，统一收敛到界面允许的范围。
            if (settings.MinSeatWidth < 36) settings.MinSeatWidth = 36;
            if (settings.MinSeatWidth > 120) settings.MinSeatWidth = 120;
            if (settings.MaxSeatWidth < 60) settings.MaxSeatWidth = 60;
            if (settings.MaxSeatWidth > 200) settings.MaxSeatWidth = 200;
            if (settings.MaxSeatWidth < settings.MinSeatWidth) settings.MaxSeatWidth = settings.MinSeatWidth;
            if (settings.MaxSolveSeconds < 1) settings.MaxSolveSeconds = 1;
            if (settings.MaxSolveSeconds > 120) settings.MaxSolveSeconds = 120;
            if (settings.MaxSnapshots < 1) settings.MaxSnapshots = 1;
            if (settings.MaxSnapshots > 100) settings.MaxSnapshots = 100;
            if (settings.AutoSaveIntervalSeconds < 1) settings.AutoSaveIntervalSeconds = 1;
            if (settings.AutoSaveIntervalSeconds > 300) settings.AutoSaveIntervalSeconds = 300;
            if (settings.MaxBackups < 0) settings.MaxBackups = 0;
            if (settings.MaxBackups > 50) settings.MaxBackups = 50;
            if (settings.SolverSeed < 0) settings.SolverSeed = 0;
            if (settings.SolverSeed > 999999) settings.SolverSeed = 999999;
            if (settings.SearchRandomness < 0) settings.SearchRandomness = 0;
            if (settings.SearchRandomness > 100) settings.SearchRandomness = 100;
            if (settings.MaxRecentFiles < 0) settings.MaxRecentFiles = 0;
            if (settings.MaxRecentFiles > 50) settings.MaxRecentFiles = 50;
            if (settings.MaxUndoSteps < 10) settings.MaxUndoSteps = 10;
            if (settings.MaxUndoSteps > 200) settings.MaxUndoSteps = 200;
            settings.ThemeMode = NormalizeThemeMode(settings.ThemeMode);
            if (settings.WindowWidth < 0) settings.WindowWidth = 0;
            if (settings.WindowHeight < 0) settings.WindowHeight = 0;
            if (settings.WindowDpi < 72) settings.WindowDpi = 96;
            if (settings.WindowDpi > 768) settings.WindowDpi = 768;
            if (settings.WindowState != "Maximized") settings.WindowState = "Normal";
            settings.NotifyChanged();
            return settings;
        }

        /// <summary>
        /// 主题只有 System/Light/Dark 三种。手工编辑或旧版本可能写成 light、DARK，
        /// 大小写不同不该让用户“跟随系统”的选择被静默改掉，按不区分大小写归一。
        /// </summary>
        private static string NormalizeThemeMode(string value)
        {
            if (string.Equals(value, "Light", StringComparison.OrdinalIgnoreCase)) return "Light";
            if (string.Equals(value, "Dark", StringComparison.OrdinalIgnoreCase)) return "Dark";
            return "System";
        }

        private static CloseLastTabAction ParseCloseAction(string val)
        {
            if (Enum.TryParse(val, true, out CloseLastTabAction action)
                && Enum.IsDefined(typeof(CloseLastTabAction), action))
                return action;
            return CloseLastTabAction.CloseWindow;
        }

        private static bool IsKnownKey(string section, string key)
        {
            return section switch
            {
                "StudentAttributes" => key == "ShowStudentNumber" || key == "ShowGender" || key == "ShowHeight"
                                        || key == "ShowVision" || key == "ShowGroup" || key == "ShowLeader"
                                        || key == "ShowGrade" || key == "ShowNotes",
                "SeatingChart" => key == "ShowLeaderOnSeat" || key == "ShowHeightOnSeat"
                                        || key == "ShowVisionIconOnSeat" || key == "ShowGradeOnSeat"
                                        || key == "ShowGroupOnSeat" || key == "ShowRowNumber"
                                        || key == "ShowColumnNumber" || key == "AutoZoomSeatingChart"
                                        || key == "ShowSeatHoverCard"
                                        || key == "MinSeatWidth" || key == "MaxSeatWidth",
                "UI" => key == "ConfirmOnClear",
                "Seating" => key == "MaxSolveSeconds" || key == "AutoSaveSnapshot" || key == "MaxSnapshots",
                "General" => key == "SaveOnExit" || key == "LastOpenFile" || key == "LastClassFile"
                                        || key == "RecentFiles" || key == "MaxRecentFiles" || key == "AutoRestoreLastClass"
                                        || key == "CloseLastTabAction" || key == "DataDirectory"
                                        || key == "MaxUndoSteps" || key == "ThemeMode",
                "AutoSave" => key == "AutoSaveEnabled" || key == "AutoSaveIntervalSeconds" || key == "MaxBackups",
                "Solver" => key == "SolverSeed" || key == "SolverStrength"
                                        || key == "UseGeneticAlgorithm" || key == "UseParetoPopulation"
                                        || key == "SearchRandomness",
                "Files" => key == "DataDirectory" || key == "AutoCreateFileOnNewClass"
                                        || key == "Favorites" || key == "LibraryFolders",
                "Window" => key == "X" || key == "Y" || key == "Width"
                                        || key == "Height" || key == "Dpi" || key == "State",
                _ => false,
            };
        }

        private static bool PBool(string val, bool fallback)
        {
            if (string.IsNullOrWhiteSpace(val)) return fallback;
            string text = val.Trim();
            if (bool.TryParse(text, out bool r)) return r;
            // bool.TryParse 只认 True/False，而手工编辑或旧版本写下的 settings.ini
            // 里 1/0、yes/no、on/off 与大小写混写都出现过，按等价含义解释；
            // 认不出来的取值仍保留原值，不会静默变成“关”。
            switch (text.ToLowerInvariant())
            {
                case "1":
                case "yes":
                case "on":
                case "y":
                    return true;
                case "0":
                case "no":
                case "off":
                case "n":
                    return false;
                default:
                    return fallback;
            }
        }

        private static int PInt(string val, int fallback)
        {
            return int.TryParse(val, out int r) ? r : fallback;
        }
    }
}
