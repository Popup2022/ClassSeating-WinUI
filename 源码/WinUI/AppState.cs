using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using Microsoft.UI.Dispatching;

namespace ClassSeating.WinUI
{
    /// <summary>
    /// 应用运行状态：当前班级、文件、设置、撤销/重做与快照操作。
    /// 所有页面共享同一个实例，通过事件刷新界面。
    /// </summary>
    public class AppState
    {
        public ClassGroup Class { get; private set; }
        public string FilePath { get; private set; }
        public AppSettings Settings { get; private set; }

        /// <summary>
        /// 当前班级真正生效的设置：班级级设置优先，未设置时回落到全局设置。
        /// </summary>
        public bool AutoSaveSnapshotEnabled
            => Class == null ? Settings.AutoSaveSnapshot
                : Class.GetSettingBool(ClassGroup.SettingKeys.AutoSaveSnapshot, Settings.AutoSaveSnapshot);

        // 班级覆盖值一律按设置页声明的范围收敛：旧班级文件、其它写入方可能留下越界数值，
        // 直接采信会让“均衡档计算时长”变成几十小时、快照无限增长，与界面上的取值对不上。
        public int EffectiveMaxSnapshots
            => Class == null ? Settings.MaxSnapshots
                : SettingsStore.EffectiveInt(ClassGroup.SettingKeys.MaxSnapshots,
                    Class.GetSetting(ClassGroup.SettingKeys.MaxSnapshots, null), Settings.MaxSnapshots);

        public int EffectiveBaseMaxSolveSeconds
            => Class == null ? Settings.MaxSolveSeconds
                : SettingsStore.EffectiveInt(ClassGroup.SettingKeys.MaxSolveSeconds,
                    Class.GetSetting(ClassGroup.SettingKeys.MaxSolveSeconds, null), Settings.MaxSolveSeconds);

        public SolveStrength EffectiveSolveStrength
            => Class == null ? Settings.SolverStrength
                : SolveStrengthExtensions.Parse(Class.GetSetting(ClassGroup.SettingKeys.SolveStrength, null),
                    Settings.SolverStrength);

        public int EffectiveSolverSeed
            => Class == null ? Settings.SolverSeed
                : SettingsStore.EffectiveInt(ClassGroup.SettingKeys.SolverSeed,
                    Class.GetSetting(ClassGroup.SettingKeys.SolverSeed, null), Settings.SolverSeed);

        public bool EffectiveUseGeneticAlgorithm
            => Class == null ? Settings.UseGeneticAlgorithm
                : Class.GetSettingBool(ClassGroup.SettingKeys.UseGeneticAlgorithm, Settings.UseGeneticAlgorithm);

        public bool EffectiveUseParetoPopulation
            => Class == null ? Settings.UseParetoPopulation
                : Class.GetSettingBool(ClassGroup.SettingKeys.UseParetoPopulation, Settings.UseParetoPopulation);

        public int EffectiveSearchRandomness
            => Math.Clamp(Class == null ? Settings.SearchRandomness
                : Class.GetSettingInt(ClassGroup.SettingKeys.SearchRandomness, Settings.SearchRandomness), 0, 100);

        /// <summary>座位/快照发生变化（座位图、快照列表、统计刷新）</summary>
        public event Action SeatingChanged;
        /// <summary>学生/教室/规则发生变化（所有页面刷新）</summary>
        public event Action ClassChanged;
        /// <summary>状态栏文字</summary>
        public event Action<string> StatusMessage;
        /// <summary>状态栏悬停完整文本（用于保留进度 message 等长说明）</summary>
        public event Action<string> StatusTooltipChanged;
        /// <summary>未保存标记变化（标题栏刷新）</summary>
        public event Action DirtyChanged;
        /// <summary>自动保存完成或失败（状态栏刷新）</summary>
        public event Action AutoSaveStateChanged;
        /// <summary>班级名称等文档信息变化（仅刷新标题栏与状态栏，不重载各页面）</summary>
        public event Action DocumentInfoChanged;
        /// <summary>主题设置变化，需要立即套用到根元素。</summary>
        public event Action ThemeChanged;
        /// <summary>自动排座开始/结束（快照等编辑按钮据此禁用/恢复）。</summary>
        public event Action ArrangingStateChanged;

        public bool IsDirty { get; private set; }

        private readonly Stack<UiState> _undo = new();
        private readonly Stack<UiState> _redo = new();
        private readonly UndoSavePoint _savePoint = new();
        // 内联班级名称编辑会话：整个输入过程合并为一个撤销点，失焦/回车/保存/其他操作时提交。
        private InlineRenameSession _inlineRename;
        private ClassGroup _inlineRenameClass;
        private UiState _inlineRenameBeforeState;
        /// <summary>切换前自动备份的节流记录，按班级身份分别计时（多标签共用同一个 AppState）。</summary>
        private readonly Dictionary<string, DateTime> _lastBackupUtc = [];
        /// <summary>用户明确“不保存”后置位：紧随的那次班级切换不再补做切换前备份。</summary>
        private bool _skipNextSwitchBackup;
        /// <summary>上一次自动保存失败原因，同因不重复记诊断日志。</summary>
        private string _lastAutoSaveLogError;

        private readonly DispatcherQueue _dispatcher;
        private readonly DispatcherQueueTimer _autoSaveTimer;
        private bool _autoSaveWriting;
        // 写入进行中又发生修改时置位，当前写入结束后补写一次，避免最后一刻编辑丢失。
        private bool _autoSavePending;
        // 是否有尚未落盘的修改：没有改动时不重复写同一个文件。
        private bool _autoSaveDesired;

        // 排座取消：新一次排座或关闭窗口时取消前一次求解，避免长时间占用 CPU。
        private CancellationTokenSource _arrangeCts;
        private int _arrangeVersion;

        /// <summary>取消正在进行的自动排座（若有）。求解线程会在下次迭代退出，结果被丢弃。</summary>
        public void CancelArrange()
        {
            CancellationTokenSource cts = Interlocked.Exchange(ref _arrangeCts, null);
            if (cts == null) return;
            try { cts.Cancel(); } catch { }
        }

        public DateTime? LastAutoSaveTime { get; private set; }
        public string LastAutoSaveError { get; private set; }
        /// <summary>最近一次手动保存失败的原因；保存成功后清空。</summary>
        public string LastSaveError { get; private set; }
        /// <summary>最近一次切换班级或保存后写入配置文件/最近打开列表失败的原因。</summary>
        public string LastConfigSaveError { get; private set; }

        /// <summary>取出并清空最近一次配置文件写入失败原因，供主窗口一次性提示用户。</summary>
        public string ConsumeConfigSaveError()
        {
            string error = LastConfigSaveError;
            LastConfigSaveError = null;
            return error;
        }
        public string AutoSavePath { get { return Settings == null ? "" : Settings.GetAutoSavePath(); } }
        /// <summary>当前自动保存写入归属的标签页 Id，由主窗口在活动标签切换时同步。</summary>
        public string AutoSaveTabId { get; set; }

        public bool IsArranging { get; private set; }
        /// <summary>当前文档修订号。后台任务写回前必须核对，防止过期结果覆盖新修改。</summary>
        public long Revision { get; private set; }

        /// <summary>演示模式：只读展示座位图，修改座位的操作一律拒绝。</summary>
        public bool IsPresentationMode { get; set; }

        /// <summary>
        /// 演示模式下的写操作守卫：句式取自拦截语单源 <see cref="ClassDocumentFeedback.PresentationBlocked"/>，
        /// 主语必须是 <see cref="ClassActions"/> 动作表里的一个成员（与 PushUndo 记进撤销栈的名字同一份）。
        /// 第 61 轮起取消“修改座位”默认值：漏写主语的入口直接编译失败，
        /// 不会再静默地把改班级名称提示成不能动座位。
        /// </summary>
        private bool RejectInPresentation(ClassAction subject)
        {
            if (!IsPresentationMode) return false;
            RaiseStatus(ClassDocumentFeedback.PresentationBlocked(subject));
            return true;
        }

        /// <summary>最近一次自动排座的完整结果（报告页/顶栏按钮使用）。</summary>
        public SeatingResult LastArrangeResult { get; private set; }

        /// <summary>会话内最近排座结果（新→旧），附带结果产生时的轻量班级快照；小班级最多 20 条，大班级按规模减少。</summary>
        public sealed record ResultHistoryEntry(DateTime Time, SeatingResult Result, ClassGroup Snapshot);

        private readonly List<ResultHistoryEntry> _resultHistory = [];
        public IReadOnlyList<ResultHistoryEntry> ResultHistory => _resultHistory;

        /// <summary>当前班级规模下会话内排座结果历史上限（3～20）。</summary>
        public int ResultHistoryLimit
        {
            get
            {
                int students = Class == null || Class.Students == null ? 0 : Class.Students.Count;
                int seats = Class == null || Class.Classroom == null
                    ? 0 : Math.Max(0, Class.Classroom.Rows) * Math.Max(0, Class.Classroom.Columns);
                return ResultHistoryPolicy.ComputeLimit(students, seats);
            }
        }

        private void RecordArrangeResult(SeatingResult result)
        {
            if (result == null) return;
            ClassGroup snapshot = Class == null ? null : CloneClassForReport(Class);
            _resultHistory.Insert(0, new ResultHistoryEntry(DateTime.Now, result, snapshot));
            int limit = ResultHistoryLimit;
            if (_resultHistory.Count > limit)
                _resultHistory.RemoveRange(limit, _resultHistory.Count - limit);
        }

        /// <summary>只保留报告/诊断需要的班级信息（名称、学生、教室布局、规则），避免保存整份可编辑文档。</summary>
        private static ClassGroup CloneClassForReport(ClassGroup source)
        {
            if (source == null) return null;
            ClassGroup copy = new()
            {
                Id = source.Id,
                Name = source.Name,
                Grade = source.Grade,
                Notes = source.Notes
            };
            Dictionary<string, Student> map = [];
            if (source.Students != null)
            {
                foreach (Student student in source.Students)
                {
                    if (student == null) continue;
                    Student cloned = CloneStudent(student);
                    copy.Students.Add(cloned);
                    map[cloned.Id] = cloned;
                }
            }
            copy.Classroom = source.Classroom == null ? null : CloneClassroom(source.Classroom, map);
            if (source.Rules != null)
                foreach (SeatingRule rule in source.Rules) copy.Rules.Add(CloneRule(rule));
            if (source.RuleFolders != null)
                foreach (RuleFolder folder in source.RuleFolders) copy.RuleFolders.Add(CloneFolder(folder));
            return copy;
        }

        /// <summary>学生页筛选后高亮到座位图的学生 Id 集合，空或 null 表示不高亮。</summary>
        public HashSet<string> HighlightStudentIds { get; private set; }

        public void SetHighlight(IEnumerable<string> ids)
        {
            if (ids == null)
            {
                HighlightStudentIds = null;
            }
            else
            {
                HashSet<string> set = [.. ids];
                HighlightStudentIds = set.Count == 0 ? null : set;
            }
            RaiseSeatingChanged();
        }

        private void SetDirty(bool dirty)
        {
            // 每次标记修改都推进修订号，即使连续修改时 Dirty 一直为 true。
            if (dirty) Revision++;
            if (IsDirty != dirty)
            {
                IsDirty = dirty;
                DirtyChanged?.Invoke();
            }
            // 连续修改时 IsDirty 始终为 true，也必须重新计时，
            // 否则第一次自动保存写完后，后续改动可能永远不会落盘。
            if (dirty) ScheduleAutoSave();
        }

        public AppState(AppSettings settings)
        {
            Settings = settings ?? new AppSettings();
            _dispatcher = DispatcherQueue.GetForCurrentThread();
            if (_dispatcher != null)
            {
                _autoSaveTimer = _dispatcher.CreateTimer();
                _autoSaveTimer.Interval = TimeSpan.FromSeconds(1);
                _autoSaveTimer.IsRepeating = false;
                _autoSaveTimer.Tick += (_, _) => { FlushAutoSave(); };
                ConfigureAutoSaveTimer();
            }
        }

        #region 实时自动保存

        private void ConfigureAutoSaveTimer()
        {
            if (_autoSaveTimer == null) return;
            _autoSaveTimer.Interval = TimeSpan.FromSeconds(
                AutoSaveSchedulePolicy.DebounceSeconds(Settings.AutoSaveIntervalSeconds));
        }

        /// <summary>设置页修改自动保存相关选项后调用，立即应用新的间隔与开关。</summary>
        public void ApplyAutoSaveSettings()
        {
            if (_autoSaveTimer != null && _autoSaveTimer.IsRunning) _autoSaveTimer.Stop();
            ConfigureAutoSaveTimer();
            NotifyAutoSave();
            if (Settings.AutoSaveEnabled && (IsDirty || _autoSaveDesired)) ScheduleAutoSave();
        }

        /// <summary>
        /// 按设置的延迟写入自动保存文件，避免连续编辑时反复写盘。
        /// </summary>
        public void ScheduleAutoSave()
        {
            if (Class == null) return;
            if (!Settings.AutoSaveEnabled) return;
            _autoSaveDesired = true;
            // 排座过程中数据处于中间态：等求解结束（ArrangeAsync 的 finally）后再落盘，
            // 避免把“排到一半”的座次写进自动保存文件。
            if (AutoSaveSchedulePolicy.DeferWhileArranging(IsArranging, false)) return;
            if (_autoSaveTimer == null)
            {
                FlushAutoSave();
                return;
            }
            _autoSaveTimer.Stop();
            // 失败补写可能把间隔拉长到 30 秒以上，新的真实修改要回到用户设定的去抖节奏。
            _autoSaveTimer.Interval = TimeSpan.FromSeconds(
                AutoSaveSchedulePolicy.DebounceSeconds(Settings.AutoSaveIntervalSeconds));
            _autoSaveTimer.Start();
        }

        /// <summary>立即写入自动保存文件（关闭、切换目录等场景）。force 会跳过“无改动”判断。</summary>
        public bool FlushAutoSave(bool force = false)
        {
            if (Class == null) return false;
            // 没有待写改动时直接视为已完成：不产生磁盘写入，也不覆盖上一次的自动保存时间。
            if (!AutoSaveSchedulePolicy.CanAttemptWrite(true, force, _autoSaveDesired)) return true;
            if (AutoSaveSchedulePolicy.DeferWhileArranging(IsArranging, force))
            {
                _autoSaveDesired = true;
                return false;
            }
            if (_autoSaveWriting)
            {
                // 正在写入时又来了新修改：标记为待补写，当前写入结束后会再触发一次。
                _autoSavePending = true;
                return false;
            }
            _autoSaveWriting = true;
            string autoSavePath = Settings.GetAutoSavePath();
            bool contentSaved = false;
            string error = null;
            try
            {
                ClassFileService.Save(Class, autoSavePath);
                contentSaved = true;
                // 先落自动保存内容，再写带正文哈希的来源元数据；启动/打开文件时只有在来源路径、
                // 标签与班级身份匹配、元数据与正文一致且自动保存确实比目标磁盘文件更新时才会恢复它。
                string contentHash = AutoSaveProvenance.ComputeContentHash(autoSavePath);
                if (string.IsNullOrEmpty(contentHash))
                    throw new IOException("无法校验自动保存文件内容");
                AutoSaveProvenance.Write(autoSavePath, new AutoSaveMetadata
                {
                    ClassId = Class.Id,
                    SourcePath = FilePath,
                    TabId = AutoSaveTabId,
                    Revision = Revision,
                    SavedUtc = DateTime.UtcNow,
                    ContentHash = contentHash
                });
                _autoSaveDesired = false;
                LastAutoSaveTime = DateTime.Now;
                LastAutoSaveError = null;
                CrashGuard.Touch();
                NotifyAutoSave();
                return true;
            }
            catch (Exception ex)
            {
                // 正文已更新但元数据未写成时，清理旧元数据，避免旧来源/旧哈希把新正文误判为旧文档。
                if (contentSaved)
                    AutoSaveProvenance.DeleteMetadata(autoSavePath);
                // 失败时保留 _autoSaveDesired，稍后由补写定时器静默重试；状态条只说明一次，不弹窗。
                error = UserErrorText.Describe(ex, "自动保存", autoSavePath);
                if (AutoSaveSchedulePolicy.ShouldLogFailure(_lastAutoSaveLogError, error))
                {
                    _lastAutoSaveLogError = error;
                    CrashLog.Note("FlushAutoSave", ex.ToString());
                }
                LastAutoSaveError = error;
                NotifyAutoSave();
                return false;
            }
            finally
            {
                _autoSaveWriting = false;
                if (_autoSavePending)
                {
                    _autoSavePending = false;
                    // 写期间发生过修改，补写一次；走定时器保持与正常保存一致的去抖行为。
                    ScheduleAutoSave();
                }
                else if (error != null)
                {
                    ArmAutoSaveRetry();
                }
                else
                {
                    _lastAutoSaveLogError = null;
                }
            }
        }

        /// <summary>
        /// 自动保存写失败后安排一次静默补写：沿用同一个一次性定时器，成功即停止，
        /// 因此不会无限循环、也不会反复弹窗；间隔不短于设置值且不小于 <see cref="AutoSaveSchedulePolicy.MinRetrySeconds"/>，
        /// 避免目录长期不可写时每秒尝试把诊断日志刷满。
        /// </summary>
        private void ArmAutoSaveRetry()
        {
            if (_autoSaveTimer == null) return;
            if (!AutoSaveSchedulePolicy.ShouldRetryAfterFailure(
                    Settings.AutoSaveEnabled, _autoSaveDesired, IsArranging)) return;
            _autoSaveTimer.Stop();
            _autoSaveTimer.Interval = TimeSpan.FromSeconds(
                AutoSaveSchedulePolicy.RetrySeconds(Settings.AutoSaveIntervalSeconds));
            _autoSaveTimer.Start();
        }

        private void NotifyAutoSave()
        {
            AutoSaveStateChanged?.Invoke();
        }

        /// <summary>作废磁盘上旧的自动保存及其来源元数据，避免保存后崩溃恢复成保存前内容。</summary>
        private void InvalidateAutoSaveFile()
        {
            try { AutoSaveProvenance.Delete(Settings.GetAutoSavePath()); }
            catch (Exception ex) { CrashLog.Note("InvalidateAutoSaveFile", ex.ToString()); }
            _autoSaveDesired = false;
        }

        /// <summary>
        /// 切换班级前的自动备份。节流按班级计算：刚备份完 A 班后立刻切到 B 班，B 班仍需拿到自己的备份。
        /// 失败与轮换清理不全是数据安全缺口，必须在状态栏说明（含备份目录），但一律不弹窗、不阻断切换。
        /// </summary>
        private void TryBackupBeforeSwitch()
        {
            if (Class == null || !IsDirty) return;
            if (_skipNextSwitchBackup) return;
            string key = BackupPolicy.ThrottleKey(Class.Id, Class.Name);
            if (!BackupPolicy.ShouldCreateBackup(_lastBackupUtc, key, DateTime.UtcNow)) return;
            BackupOutcome outcome = BackupCurrentClass();
            // 失败也推进该班级的节流时间：目录长期不可写时，反复切换会每次重试并刷同一句提示。
            BackupPolicy.Remember(_lastBackupUtc, key, DateTime.UtcNow);
            if (!outcome.Attempted) return;
            if (!outcome.Succeeded)
            {
                RaiseStatus(BackupPolicy.BackupFailedStatus(outcome));
                return;
            }
            if (outcome.TrimFailed > 0)
                RaiseStatus(BackupPolicy.TrimFailedStatus(outcome.TrimFailed, outcome.Directory));
        }

        /// <summary>
        /// 用户明确放弃未保存修改（关闭标签选“不保存”）后调用：紧随的那次班级切换不再做切换前备份。
        /// 否则刚被丢弃的改动会以自动备份的形式重新出现，与用户的选择矛盾。
        /// </summary>
        public void SkipNextSwitchBackup()
        {
            _skipNextSwitchBackup = true;
        }

        /// <summary>
        /// 切换班级前把当前内容另存一份备份，避免自动保存文件被新班级覆盖后丢失修改。
        /// 保留份数为 0 视为“不备份”，不产生任何磁盘写入。
        /// </summary>
        public BackupOutcome BackupCurrentClass(int keepCount = -1)
        {
            BackupOutcome outcome = new() { Directory = GetBackupDirectoryForNote() };
            if (Class == null) return outcome;
            int keep = keepCount < 0 ? Settings.MaxBackups : keepCount;
            if (keep <= 0) return outcome;
            outcome.Attempted = true;
            try
            {
                string dir = Settings.GetBackupDirectory();
                outcome.Directory = dir;
                Directory.CreateDirectory(dir);
                string baseName = ExportFileNames.Sanitize(Class.Name);
                // 同一次备份用同一时间戳，冲突时只加序号；时间戳固定 InvariantCulture，
                // 避免非公历或本地数字的区域设置把佛历年、波斯数字写进备份文件名。
                string stamp = ExportFileNames.StampSecond(DateTime.Now);
                string path = Path.Combine(dir, baseName + "_" + stamp + ".seat");
                int seq = 1;
                while (File.Exists(path))
                    path = Path.Combine(dir, baseName + "_" + stamp + "-" + (seq++) + ".seat");
                ClassFileService.Save(Class, path);
                outcome.Path = path;
                outcome.TrimFailed = TrimBackups(dir, keep);
                return outcome;
            }
            catch (Exception ex)
            {
                // 切换班级前的自动备份是数据安全网，失败不能阻断切换，但必须留下诊断记录并告知用户。
                CrashLog.Note("BackupCurrentClass", ex.ToString());
                outcome.Error = UserErrorText.Describe(ex, "自动备份", outcome.Directory);
                return outcome;
            }
        }

        /// <summary>失败提示需要给出目录，但目录解析本身出错时不能再次抛出。</summary>
        private string GetBackupDirectoryForNote()
        {
            try { return Settings?.GetBackupDirectory(); }
            catch { return null; }
        }

        private static int TrimBackups(string dir, int keepCount)
        {
            try
            {
                string[] files = Directory.GetFiles(dir, "*.seat");
                // 删除集合交给 BackupPolicy 确定：同秒写出的备份按路径倒序，结果可复现。
                List<string> expired = BackupPolicy.SelectExpired(files, File.GetLastWriteTimeUtc, keepCount);
                int failed = 0;
                foreach (string file in expired)
                {
                    try { File.Delete(file); }
                    catch (Exception ex)
                    {
                        CrashLog.Note("TrimBackups.Delete", file + " :: " + ex);
                        failed++;
                    }
                }
                return failed;
            }
            catch (Exception ex)
            {
                CrashLog.Note("TrimBackups", ex.ToString());
                return 0;
            }
        }

        #endregion

        #region 班级载入 / 保存

        public void CreateNewClass(bool withSample)
        {
            ClassGroup cls = new()
            {
                Name = "未命名班级"
            };
            if (withSample) AddSampleStudents(cls);
            SetClass(cls, null);
        }

        public bool SetClass(ClassGroup cls, string path)
        {
            if (IsArranging)
            {
                RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.SwitchClass));
                return false;
            }
            // 切换前把尚未落盘的改动备份一份，避免自动保存文件被新班级覆盖。
            TryBackupBeforeSwitch();
            // 标记只在紧随的一次切换内有效，无论这次有没有真的备份，都不能顺延抑制后面的切换。
            _skipNextSwitchBackup = false;
            Class = cls;
            FilePath = path;
            Revision++;
            LastArrangeResult = null;
            _resultHistory.Clear();
            HighlightStudentIds = null;
            ResetInlineRenameSession();
            _undo.Clear();
            _redo.Clear();
            _savePoint.Reset();
            // 自动保存状态属于文档而非应用，切换班级时清掉上一个班级的提示。
            LastAutoSaveTime = null;
            LastAutoSaveError = null;
            LastSaveError = null;
            LastConfigSaveError = null;
            NotifyAutoSave();
            SetDirty(false);

            if (Class != null)
            {
                if (Class.Classroom == null) Class.Classroom = new Classroom(6, 8);
                Class.Classroom.EnsureDeskmateGroups();
            }
            if (!string.IsNullOrEmpty(path))
            {
                Settings.AddRecentFile(path);
                Settings.LastClassFile = path;
            }
            if (!AppSettings.SaveWithError(Settings, AppSettings.GetDefaultConfigPath(), out string configError))
            {
                LastConfigSaveError = string.IsNullOrWhiteSpace(configError)
                    ? "无法写入配置文件" : configError;
                CrashLog.Note("SetClass.SaveConfig", LastConfigSaveError);
            }

            RaiseClassChanged();
            RaiseSeatingChanged();
            // 载入后立刻同步到自动保存文件，下次启动即可直接恢复这个班级。
            ScheduleAutoSave();
            return true;
        }

        public bool LoadFromFile(string path)
        {
            ClassGroup cls = ClassFileService.Load(path);
            cls.Classroom ??= new Classroom(6, 8);
            cls.Classroom.EnsureDeskmateGroups();
            return SetClass(cls, path);
        }

        public bool SaveToFile(string path)
        {
            // 保存前先把仍在输入中的内联班级名称编辑提交为单个撤销步骤，
            // 这样保存后撤销能回到旧名称且正确显示为未保存，重做回到已保存状态。
            CommitInlineRenameEdit();
            LastConfigSaveError = null;
            try
            {
                ClassFileService.Save(Class, path);
            }
            catch (Exception ex)
            {
                LastSaveError = ClassFileService.DescribeFileError(ex, "保存", path);
                RaiseStatus("保存失败：" + LastSaveError);
                return false;
            }
            LastSaveError = null;
            FilePath = path;
            _savePoint.MarkSaved();
            SetDirty(false);
            Settings.LastClassFile = path;
            Settings.AddRecentFile(path);
            if (!AppSettings.SaveWithError(Settings, AppSettings.GetDefaultConfigPath(), out string configError))
            {
                LastConfigSaveError = string.IsNullOrWhiteSpace(configError)
                    ? "无法写入配置文件" : configError;
                RaiseStatus("已保存班级文件，但配置文件写入失败");
            }
            else
                RaiseStatus("已保存：" + path);
            // 保存成功后立即把自动保存同步到刚保存的内容（来源路径已更新为新路径）；
            // 若无法写入则作废旧自动保存，防止下次启动/打开时恢复成保存前的旧状态。
            if (Settings.AutoSaveEnabled)
            {
                _autoSaveDesired = true;
                if (!FlushAutoSave(true)) InvalidateAutoSaveFile();
            }
            else
            {
                InvalidateAutoSaveFile();
            }
            return true;
        }

        public void SaveSession()
        {
            // 关闭程序时无条件写一次，确保最后的状态一定落在自动保存文件里。
            FlushAutoSave(true);
        }

        #endregion

        #region 事件通知

        public void RaiseSeatingChanged()
        {
            IsDisplayOnlyRefresh = false;
            SeatingChanged?.Invoke();
        }

        /// <summary>
        /// 只是显示口径变了（座位图尺寸、学生属性显示等偏好），座位与规则没有任何改动。
        /// 订阅方据此避免把“改个设置”当成“换了结果”，例如快照预览不该因此退出。
        /// </summary>
        public void RaiseSeatingDisplayChanged()
        {
            IsDisplayOnlyRefresh = true;
            try
            {
                SeatingChanged?.Invoke();
            }
            finally
            {
                IsDisplayOnlyRefresh = false;
            }
        }

        /// <summary>本次 SeatingChanged 是否只由显示偏好触发（仅 RaiseSeatingDisplayChanged 期间为 true）。</summary>
        public bool IsDisplayOnlyRefresh { get; private set; }

        public void RaiseClassChanged()
        {
            ClassChanged?.Invoke();
            RaiseSeatingChanged();
        }

        public void RaiseStatus(string text)
        {
            StatusMessage?.Invoke(text);
        }

        public void RaiseStatus(string text, string tooltip)
        {
            StatusMessage?.Invoke(text);
            StatusTooltipChanged?.Invoke(tooltip);
        }

        public void RaiseDocumentInfoChanged()
        {
            DocumentInfoChanged?.Invoke();
        }

        /// <summary>设置页切换主题后通知窗口立即套用。</summary>
        public void ApplyThemeSettings()
        {
            ThemeChanged?.Invoke();
        }

        public void MarkDirty()
        {
            LastArrangeResult = null;
            SetDirty(true);
        }

        /// <summary>
        /// 应用班级信息（名称/年级/备注）修改：与内联改名一致，修改名称不清空最近排座结果，
        /// 并同步结果历史快照中的班级名，避免最新报告消失或历史报告继续显示旧班级名。
        /// 调用前界面应已完成无变化判断并记录撤销点。
        /// </summary>
        public void ApplyClassInfo(string name, string grade, string notes)
        {
            if (Class == null) return;
            UndoChangeGuard.ApplyClassInfo(Class, name, grade, notes);
            SyncResultHistoryClassName();
            SetDirty(true);
        }

        /// <summary>
        /// 修改班级名称：座位布局与排座结果仍然有效，不清空最近结果；同步历史结果快照中的班级名，
        /// 避免最新报告消失或历史报告继续显示旧班级名。
        /// 内联输入框使用此入口：一次连续输入只会在提交时产生一个“修改班级名称”撤销步骤。
        /// </summary>
        public bool RenameClass(string name)
        {
            if (Class == null) return false;
            if (RejectInPresentation(ClassAction.RenameClass)) return false;
            if (IsArranging)
            {
                RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.RenameClass));
                return false;
            }
            name ??= "";
            if (string.Equals(Class.Name ?? "", name, StringComparison.Ordinal)) return false;
            if (_inlineRename == null || !_inlineRename.IsActive || !ReferenceEquals(_inlineRenameClass, Class))
            {
                ResetInlineRenameSession();
                _inlineRename = new InlineRenameSession();
                _inlineRename.Begin(Class.Name ?? "", IsDirty);
                _inlineRenameClass = Class;
                // 在真正改动前捕获一次状态，逐字输入期间只复用这份撤销起点。
                _inlineRenameBeforeState = CaptureState();
            }
            ApplyClassName(name);
            InlineRenameTextAction action = _inlineRename.ClassifyText(name);
            bool backToOriginal = action == InlineRenameTextAction.RevertToOriginal;
            bool originalDirty = _inlineRename.OriginalDirty;
            if (backToOriginal && !originalDirty)
            {
                // 输入后又完整改回起始名称：恢复“已保存”显示，并让自动保存同步回当前内容。
                SetDirty(false);
                ScheduleAutoSave();
            }
            else
            {
                SetDirty(true);
            }
            return true;
        }

        private void ApplyClassName(string name)
        {
            Class.Name = name ?? "";
            SyncResultHistoryClassName();
        }

        private void SyncResultHistoryClassName()
        {
            UndoChangeGuard.SyncHistoricalClassName(
                _resultHistory.Select(entry => entry == null ? null : entry.Snapshot), Class.Name);
        }

        /// <summary>
        /// 结束当前内联班级名称编辑会话：若名称已实际变化，把编辑前捕获的状态压入撤销栈（一次输入仅一条）；
        /// 若已改回起始名称则丢弃本次起点且不破坏重做栈；返回是否写入了撤销记录。
        /// </summary>
        public bool CommitInlineRenameEdit()
        {
            InlineRenameSession session = _inlineRename;
            if (session == null || !session.IsActive)
            {
                ResetInlineRenameSession();
                return false;
            }
            ClassGroup editClass = _inlineRenameClass;
            UiState before = _inlineRenameBeforeState;
            string originalName = session.OriginalName;
            bool originalDirty = session.OriginalDirty;
            string currentName = editClass == null ? "" : (editClass.Name ?? "");
            InlineRenameFinishAction action = session.Finish(currentName);
            _inlineRename = null;
            _inlineRenameClass = null;
            _inlineRenameBeforeState = null;
            if (editClass == null || !ReferenceEquals(editClass, Class)) return false;
            if (action == InlineRenameFinishAction.Commit)
            {
                if (before == null) return false;
                PushUndoState(before, ClassActions.Name(ClassAction.RenameClass));
                return true;
            }
            if (action == InlineRenameFinishAction.Drop && !originalDirty
                && string.Equals(Class.Name ?? "", originalName, StringComparison.Ordinal))
            {
                SetDirty(false);
                ScheduleAutoSave();
            }
            return false;
        }

        private void ResetInlineRenameSession()
        {
            _inlineRename?.Cancel();
            _inlineRename = null;
            _inlineRenameClass = null;
            _inlineRenameBeforeState = null;
        }

        public List<SeatingSnapshot> GetHistorySnapshotsForCurrentState()
        {
            if (Class == null || Class.Snapshots == null) return [];
            // 当前布局正好是某个已恢复/选中的快照时，历史只取比它更旧的快照，
            // 与快照预览评价口径一致，不能把列表里更新的快照当成“上一次”。
            return SeatingSnapshotQuery.BuildHistoryForCurrentState(Class.Snapshots,
                Class.CurrentSnapshotIndex, Class.Classroom);
        }

        #endregion

        #region 撤销 / 重做

        private UiState CaptureState()
        {
            UiState state = new();
            Classroom room = Class.Classroom;
            // 撤销只关心布局与座位归属，不需要在 Room 里再克隆一份学生对象或完整 Seat 数组。
            state.Room = CaptureClassroomLayout(room);
            if (room != null && room.Seats != null)
            {
                for (int r = 0; r < room.Rows; r++)
                {
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Student s = room.Seats[r, c] == null ? null : room.Seats[r, c].Student;
                        if (s != null) state.Assignments[s.Id] = new SeatPosition(r, c);
                    }
                }
            }
            // 快照对象按写时复制共享：捕获撤销点时不再深拷贝全部快照，
            // 重命名/删除学生等修改会替换为新副本，不触碰历史撤销栈里的旧快照。
            foreach (SeatingSnapshot snap in Class.Snapshots)
                state.Snapshots.Add(snap);
            state.CurrentSnapshotIndex = Class.CurrentSnapshotIndex;
            foreach (Student s in Class.Students) state.Students.Add(CloneStudent(s));
            foreach (SeatingRule r in Class.Rules) state.Rules.Add(CloneRule(r));
            foreach (RuleFolder f in Class.RuleFolders ?? []) state.RuleFolders.Add(CloneFolder(f));
            if (Class.Settings != null)
                foreach (KeyValuePair<string, string> kv in Class.Settings)
                    state.Settings[kv.Key] = kv.Value;
            state.Name = Class.Name;
            state.Grade = Class.Grade;
            state.Notes = Class.Notes;
            state.SavedToken = _savePoint.TokenForCurrentState(IsDirty);
            return state;
        }

        /// <summary>捕获紧凑教室布局（用于撤销状态保存）。</summary>
        private static RoomLayoutState CaptureClassroomLayout(Classroom src)
        {
            if (src == null) return null;
            RoomLayoutState layout = new()
            {
                Name = src.Name,
                Rows = src.Rows,
                Columns = src.Columns,
                Direction = src.Direction,
                PodiumWidth = src.PodiumWidth,
                HasDeskmates = src.HasDeskmates,
                StudentsPerDesk = src.StudentsPerDesk,
                DeskmateGroups = []
            };
            if (src.DeskmateGroups != null)
            {
                foreach (List<int> g in src.DeskmateGroups)
                    layout.DeskmateGroups.Add(g == null ? [] : [.. g]);
            }
            int rows = Math.Max(0, src.Rows);
            int cols = Math.Max(0, src.Columns);
            layout.Active = new bool[rows * cols];
            // Seat 默认 IsActive=true；绝大多数座位没有自定义标签，仅记录非空标签。
            Array.Fill(layout.Active, true);
            if (src.Seats == null) return layout;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (r >= src.Seats.GetLength(0) || c >= src.Seats.GetLength(1)) continue;
                    Seat seat = src.Seats[r, c];
                    if (seat == null) continue;
                    layout.Active[r * cols + c] = seat.IsActive;
                    if (seat.Label != null)
                    {
                        layout.Labels ??= [];
                        layout.Labels[r * cols + c] = seat.Label;
                    }
                }
            }
            return layout;
        }

        /// <summary>由紧凑布局还原可编辑教室（座位对象按当前尺寸重新创建）。</summary>
        private static Classroom RestoreClassroomLayout(RoomLayoutState layout)
        {
            if (layout == null) return null;
            Classroom clone = new()
            {
                Name = layout.Name,
                Rows = layout.Rows,
                Columns = layout.Columns,
                Direction = layout.Direction,
                PodiumWidth = layout.PodiumWidth,
                HasDeskmates = layout.HasDeskmates,
                StudentsPerDesk = layout.StudentsPerDesk
            };
            clone.InitializeSeats();
            clone.DeskmateGroups = [];
            if (layout.DeskmateGroups != null)
                foreach (List<int> g in layout.DeskmateGroups)
                    clone.DeskmateGroups.Add(g == null ? [] : [.. g]);
            clone.NotifyDeskmateGroupsChanged();
            int rows = Math.Max(0, layout.Rows);
            int cols = Math.Max(0, layout.Columns);
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    Seat seat = clone.Seats[r, c];
                    if (seat == null) continue;
                    int index = r * cols + c;
                    if (layout.Active != null && index < layout.Active.Length)
                        seat.IsActive = layout.Active[index];
                    if (layout.Labels != null && layout.Labels.TryGetValue(index, out string label))
                        seat.Label = label;
                }
            }
            return clone;
        }

        private static Student CloneStudent(Student src)
        {
            if (src == null) return null;
            Student s = new()
            {
                Id = src.Id,
                Name = src.Name,
                Gender = src.Gender,
                Height = src.Height,
                Vision = src.Vision,
                StudentNumber = src.StudentNumber,
                Notes = src.Notes,
                Group = src.Group,
                IsLeader = src.IsLeader,
                Grade = src.Grade
            };
            // Student 构造函数已初始化 CustomProperties，这里直接复用，避免每个撤消/快照克隆多分配一个集合。
            if (src.CustomProperties != null)
                foreach (KeyValuePair<string, string> kv in src.CustomProperties)
                    s.CustomProperties[kv.Key] = kv.Value;
            return s;
        }

        private static SeatingRule CloneRule(SeatingRule src)
        {
            if (src == null) return null;
            SeatingRule r = new()
            {
                Id = src.Id,
                RuleType = src.RuleType,
                Name = src.Name,
                FolderId = src.FolderId,
                Description = src.Description,
                Priority = src.Priority,
                StudentIds = src.StudentIds == null ? [] : [.. src.StudentIds],
                IsEnabled = src.IsEnabled,
                StudentSelector = src.StudentSelector,
                StudentSelectorValue = src.StudentSelectorValue,
                SeatRange = src.SeatRange,
                SeatRangeValue = src.SeatRangeValue,
                IsComposite = src.IsComposite,
                ChildRuleIds = src.ChildRuleIds == null ? [] : [.. src.ChildRuleIds],
                CompositeOp = src.CompositeOp
            };
            // SeatingRule 构造函数已初始化 Parameters，避免重复分配空字典。
            if (src.Parameters != null)
                foreach (KeyValuePair<string, string> kv in src.Parameters)
                    r.Parameters[kv.Key] = kv.Value;
            r.Polarity = src.Polarity;
            r.Usage = src.Usage;
            r.PairAllRequired = src.PairAllRequired;
            r.HasInvalidStudentReferences = src.HasInvalidStudentReferences;
            r.HasInvalidCompositeReferences = src.HasInvalidCompositeReferences;
            r.TypeUnknown = src.TypeUnknown;
            r.OriginalTypeName = src.OriginalTypeName;
            return r;
        }

        private static RuleFolder CloneFolder(RuleFolder src)
        {
            if (src == null) return null;
            return new RuleFolder
            {
                Id = src.Id,
                Name = src.Name,
                ParentId = src.ParentId
            };
        }

        internal static SeatingSnapshot CloneSnapshot(SeatingSnapshot src)
        {
            if (src == null) return null;
            SeatingSnapshot snap = new()
            {
                Id = src.Id,
                Name = src.Name,
                CreateTime = src.CreateTime,
                Description = src.Description,
                TotalScore = src.TotalScore,
                HardSatisfied = src.HardSatisfied,
                HardTotal = src.HardTotal,
                SoftSatisfied = src.SoftSatisfied,
                SoftTotal = src.SoftTotal,
                Type = src.Type,
                Rows = src.Rows,
                Columns = src.Columns,
                Direction = src.Direction,
                PodiumWidth = src.PodiumWidth,
                HasDeskmates = src.HasDeskmates,
                StudentsPerDesk = src.StudentsPerDesk,
                InactiveSeats = src.InactiveSeats == null
                    ? null : [.. src.InactiveSeats]
            };
            if (src.DeskmateGroups != null)
            {
                snap.DeskmateGroups = [];
                foreach (List<int> group in src.DeskmateGroups)
                    snap.DeskmateGroups.Add(group == null ? [] : [.. group]);
            }
            if (src.Assignments != null)
            {
                foreach (StudentSeatPair pair in src.Assignments)
                {
                    if (pair == null) continue;
                    snap.Assignments.Add(new StudentSeatPair
                    {
                        StudentId = pair.StudentId,
                        Row = pair.Row,
                        Column = pair.Column
                    });
                }
            }
            return snap;
        }

        public bool CanUndo { get { return _undo.Count > 0; } }
        public bool CanRedo { get { return _redo.Count > 0; } }

        /// <summary>
        /// 一份文档的撤销/重做历史副本。切换标签页时由 MainWindow 暂存在对应标签上，
        /// 切回该标签后再恢复，避免切换标签或恢复标签内容时丢失本标签自己的撤销记录。
        /// </summary>
        public sealed class UndoHistorySnapshot
        {
            internal UiState[] Undo;
            internal UiState[] Redo;

            public bool IsEmpty
            {
                get
                {
                    return (Undo == null || Undo.Length == 0)
                        && (Redo == null || Redo.Length == 0);
                }
            }
        }

        /// <summary>捕获当前文档的撤销/重做栈快照（不修改当前栈；先提交尚未结束的内联改名会话）。</summary>
        public UndoHistorySnapshot CaptureUndoHistory()
        {
            CommitInlineRenameEdit();
            return new UndoHistorySnapshot
            {
                Undo = UndoHistoryTransfer.Export(_undo),
                Redo = UndoHistoryTransfer.Export(_redo)
            };
        }

        /// <summary>
        /// 用保存的历史替换当前撤销/重做栈。历史状态里的旧保存令牌不会匹配当前保存点，
        /// 仅当前文档在撤销/重做时重新捕获的状态才继承新的保存点。
        /// </summary>
        public void RestoreUndoHistory(UndoHistorySnapshot history)
        {
            _undo.Clear();
            _redo.Clear();
            if (history == null) return;
            UndoHistoryTransfer.Import(_undo, history.Undo);
            UndoHistoryTransfer.Import(_redo, history.Redo);
            TrimUndo();
        }

        /// <summary>下一次撤销将回退的操作名，供工具栏提示。</summary>
        public string NextUndoName
        {
            get { return _undo.Count > 0 ? _undo.Peek().ActionName : null; }
        }

        /// <summary>下一次重做将恢复的操作名。</summary>
        public string NextRedoName
        {
            get { return _redo.Count > 0 ? _redo.Peek().ActionName : null; }
        }

        /// <summary>
        /// 记录一次可撤销的改动（规则页、学生页等外部修改前调用）。
        /// 第 61 轮起参数是 <see cref="ClassAction"/> 成员：撤销栈里的名字、被拦时的主语、
        /// 工具栏“撤销：X”悬停用的是同一处取值，新增操作只能往动作表里加成员。
        /// </summary>
        public bool PushUndo(ClassAction actionName)
        {
            if (Class == null) return false;
            // 拦截语点名本次动作：撤销成功后状态栏写“已撤销：X”，被拦下时说的也是同一个 X。
            string act = ClassActions.Name(actionName);
            if (RejectInPresentation(actionName)) return false;
            if (IsArranging)
            {
                RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(actionName));
                return false;
            }
            // 若内联改名尚未结束，先作为更早的一步提交，再压入当前操作的撤销点，保证撤销顺序正确。
            CommitInlineRenameEdit();
            PushUndoState(CaptureState(), act);
            return true;
        }

        private void PushUndoState(UiState state, string actionName)
        {
            if (state == null) return;
            state.ActionName = actionName;
            _undo.Push(state);
            TrimUndo();
            _redo.Clear();
        }

        /// <summary>设置页修改撤销步数后立即裁剪历史。</summary>
        public void ApplyUndoSettings()
        {
            TrimUndo();
            TrimStack(_redo);
        }

        private int MaxUndoDepth
        {
            get
            {
                int max = Settings == null ? 50 : Settings.MaxUndoSteps;
                return max < 10 ? 10 : max;
            }
        }

        private void TrimUndo()
        {
            TrimStack(_undo);
            TrimStack(_redo);
        }

        private void TrimStack(Stack<UiState> stack)
        {
            int max = MaxUndoDepth;
            while (stack.Count > max)
            {
                // Stack 不支持删除栈底，改为重建
                UiState[] arr = stack.ToArray();
                stack.Clear();
                for (int i = arr.Length - 2; i >= 0; i--) stack.Push(arr[i]);
            }
        }

        public void Undo()
        {
            if (RejectInPresentation(ClassAction.Undo)) return;
            if (IsArranging) { RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.Undo)); return; }
            CommitInlineRenameEdit();
            if (_undo.Count == 0) return;
            UiState current = CaptureState();
            UiState target = _undo.Pop();
            string name = target.ActionName;
            current.ActionName = name;
            _redo.Push(current);
            TrimStack(_redo);
            ApplyState(target, current);
            RaiseStatus(string.IsNullOrEmpty(name) ? "已撤销" : "已撤销：" + name);
        }

        public void Redo()
        {
            if (RejectInPresentation(ClassAction.Redo)) return;
            if (IsArranging) { RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.Redo)); return; }
            // 未提交的新输入会清空重做栈，因此先提交再判断是否还有可重做步骤。
            CommitInlineRenameEdit();
            if (_redo.Count == 0) return;
            UiState current = CaptureState();
            UiState target = _redo.Pop();
            string name = target.ActionName;
            current.ActionName = name;
            _undo.Push(current);
            TrimUndo();
            ApplyState(target, current);
            RaiseStatus(string.IsNullOrEmpty(name) ? "已重做" : "已重做：" + name);
        }

        private void ApplyState(UiState state, UiState current)
        {
            bool onlyClassInfoChanged = UndoStateComparer.OnlyClassInfoChanged(current, state);
            // 还原班级信息、学生、规则，再还原教室布局与学生座位
            Class.Name = state.Name;
            SyncResultHistoryClassName();
            Class.Grade = state.Grade;
            Class.Notes = state.Notes;
            Class.Students.Clear();
            foreach (Student s in state.Students) Class.Students.Add(CloneStudent(s));
            Class.Rules.Clear();
            foreach (SeatingRule r in state.Rules) Class.Rules.Add(CloneRule(r));
            Class.RuleFolders ??= [];
            Class.RuleFolders.Clear();
            foreach (RuleFolder f in state.RuleFolders) Class.RuleFolders.Add(CloneFolder(f));
            Class.Settings ??= [];
            Class.Settings.Clear();
            foreach (KeyValuePair<string, string> kv in state.Settings)
                Class.Settings[kv.Key] = kv.Value;

            Class.Classroom = RestoreClassroomLayout(state.Room);
            Classroom room = Class.Classroom;
            room.ClearAllAssignments();

            Dictionary<string, Student> map = [];
            foreach (Student s in Class.Students) map[s.Id] = s;

            foreach (KeyValuePair<string, SeatPosition> kv in state.Assignments)
            {
                int r = kv.Value.Row, c = kv.Value.Column;
                if (r >= 0 && r < room.Rows && c >= 0 && c < room.Columns && map.TryGetValue(kv.Key, out Student s))
                    room.Seats[r, c].Student = s;
            }

            Class.Snapshots.Clear();
            // 快照共享引用，后续修改操作采用替换副本的写时复制策略。
            foreach (SeatingSnapshot snap in state.Snapshots)
                Class.Snapshots.Add(snap);
            Class.CurrentSnapshotIndex = state.CurrentSnapshotIndex;

            // 仅班级名称/年级/备注变化时排座结果与高亮仍有效；其余撤销/重做会改变布局或规则，
            // 旧排座结果的违规标注与高亮不再对应当前状态，必须清空。
            if (!onlyClassInfoChanged)
            {
                LastArrangeResult = null;
                HighlightStudentIds = null;
            }
            if (_savePoint.IsSaved(state.SavedToken))
            {
                // 只有正好回到当前保存点的快照才恢复为“已保存”；旧保存点已随新保存失效。
                Revision++;
                SetDirty(false);
                // 撤销回保存点后自动保存文件仍是较新的未保存内容，需要同步回已保存状态。
                ScheduleAutoSave();
            }
            else
            {
                SetDirty(true);
            }
            RaiseClassChanged();
        }

        #endregion

        #region 座位操作

        public void SwapSeats(Seat a, Seat b)
        {
            if (Class == null || Class.Classroom == null) return;
            Classroom current = Class.Classroom;
            a = LiveReferenceResolver.ResolveSeat(current, a);
            b = LiveReferenceResolver.ResolveSeat(current, b);
            if (a == null || b == null || ReferenceEquals(a, b)) return;
            if (RejectInPresentation(ClassAction.SwapSeat)) return;
            if (UndoChangeGuard.SwapSeatsUnchanged(a, b)) return;
            if (!PushUndo(ClassAction.SwapSeat)) return;
            (b.Student, a.Student) = (a.Student, b.Student);
            Class.CurrentSnapshotIndex = -1;
            // 座位表已变化，旧排座结果的违规标注/统计不再对应当前状态。
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
        }

        /// <summary>按行列取回当前模型中的活座位；异步等待/撤销重做后旧引用可能已脱钩。</summary>
        public Seat ResolveLiveSeat(Seat seat)
        {
            return LiveReferenceResolver.ResolveSeat(Class == null ? null : Class.Classroom, seat);
        }

        /// <summary>按学生 Id 取回当前模型中的活学生。</summary>
        public Student ResolveLiveStudent(Student student)
        {
            return LiveReferenceResolver.ResolveStudent(Class == null ? null : Class.Students, student);
        }

        public bool AssignStudent(Seat seat, Student student)
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(ClassAction.AssignStudent)) return false;
            Seat liveSeat = ResolveLiveSeat(seat);
            if (liveSeat == null)
            {
                RaiseStatus("座位布局已变化，请刷新后重试");
                return false;
            }
            Student liveStudent = null;
            if (student != null)
            {
                liveStudent = ResolveLiveStudent(student);
                if (liveStudent == null)
                {
                    RaiseStatus("该学生已不存在，本次安排已取消");
                    return false;
                }
            }
            if (UndoChangeGuard.AssignStudentUnchanged(Class.Classroom, liveSeat, liveStudent)) return false;
            if (!PushUndo(ClassAction.AssignStudent)) return false;
            // 先把该学生从其它座位移走
            if (liveStudent != null)
            {
                Classroom room = Class.Classroom;
                for (int r = 0; r < room.Rows; r++)
                    for (int c = 0; c < room.Columns; c++)
                        if (room.Seats[r, c].Student != null && room.Seats[r, c].Student.Id == liveStudent.Id)
                            room.Seats[r, c].Student = null;
            }
            liveSeat.Student = liveStudent;
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        public bool ClearSeat(Seat seat)
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(ClassAction.ClearSeat)) return false;
            Seat liveSeat = ResolveLiveSeat(seat);
            if (liveSeat == null)
            {
                RaiseStatus("座位布局已变化，请刷新后重试");
                return false;
            }
            if (liveSeat.Student == null) return false;
            if (!PushUndo(ClassAction.ClearSeat)) return false;
            liveSeat.Student = null;
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        public bool ClearAllSeats()
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(ClassAction.ClearAllSeats)) return false;
            if (!UndoChangeGuard.HasAnySeatedStudent(Class.Classroom)) return false;
            if (!PushUndo(ClassAction.ClearAllSeats)) return false;
            Class.Classroom.ClearAllAssignments();
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        /// <summary>
        /// 应用新的教室布局（行列/方向/讲台宽度/同桌设置），尽量保留重叠区域的座位与学生。
        /// </summary>
        public bool ApplyClassroomLayout(int rows, int columns, ClassroomDirection direction,
            int podiumWidth, bool hasDeskmates, int studentsPerDesk)
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(ClassAction.ApplyLayout)) return false;
            if (IsArranging) { RaiseStatus(ClassDocumentFeedback.ArrangingBlocked(ClassAction.ApplyLayout)); return false; }
            Classroom old = Class.Classroom;
            if (UndoChangeGuard.ClassroomLayoutUnchanged(old, rows, columns, direction,
                podiumWidth, hasDeskmates, studentsPerDesk))
                return false;
            int overlapRows = Math.Min(old.Rows, rows);
            int overlapCols = Math.Min(old.Columns, columns);

            if (!PushUndo(ClassAction.ApplyLayout)) return false;

            Classroom room = new(rows, columns)
            {
                Direction = direction,
                PodiumWidth = podiumWidth,
                HasDeskmates = hasDeskmates,
                StudentsPerDesk = Math.Max(1, Math.Min(6, studentsPerDesk))
            };
            room.InitializeSeats();
            // 列数与每桌人数都不变时保留用户自定义的同桌分组，避免仅修改方向/讲台就丢失分组；
            // 否则按新的每桌人数重新生成默认分组。
            if (old.Columns == columns && old.DeskmateGroups != null
                && old.StudentsPerDesk == room.StudentsPerDesk)
            {
                room.DeskmateGroups = [];
                foreach (List<int> group in old.DeskmateGroups)
                    room.DeskmateGroups.Add([.. group]);
                room.NotifyDeskmateGroupsChanged();
            }
            else
            {
                room.ResetDeskmateGroupsToDefault();
            }
            for (int r = 0; r < overlapRows; r++)
            {
                for (int c = 0; c < overlapCols; c++)
                {
                    room.Seats[r, c].Student = old.Seats[r, c].Student;
                    room.Seats[r, c].IsActive = old.Seats[r, c].IsActive;
                    room.Seats[r, c].Label = old.Seats[r, c].Label;
                }
            }
            room.EnsureDeskmateGroups();

            Class.Classroom = room;
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseClassChanged();
            return true;
        }

        /// <summary>
        /// 切换第 col 列与第 col+1 列是否为同桌（仅修改同桌分组，不动座位分配）。
        /// </summary>
        public void ToggleDeskmateAdjacent(int col)
        {
            if (Class == null || Class.Classroom == null) return;
            if (RejectInPresentation(ClassAction.AdjustDeskmate)) return;
            if (UndoChangeGuard.DeskmateToggleUnchanged(Class.Classroom, col)) return;
            if (!PushUndo(ClassAction.AdjustDeskmate)) return;
            Class.Classroom.ToggleDeskmateAdjacent(col);
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
        }

        /// <summary>
        /// 恢复默认的连续两列同桌分组。
        /// </summary>
        public bool ResetDeskmateGroupsToDefault(int? studentsPerDesk = null)
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(ClassAction.ResetDeskmateDefault)) return false;
            if (UndoChangeGuard.DeskmateResetUnchanged(Class.Classroom, studentsPerDesk)) return false;
            if (!PushUndo(ClassAction.ResetDeskmateDefault)) return false;
            Class.Classroom.ResetDeskmateGroupsToDefault(studentsPerDesk);
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        public bool SetAllSeatsActive(bool active)
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(active ? ClassAction.EnableAllSeats : ClassAction.DisableAllSeats)) return false;
            if (UndoChangeGuard.AllSeatsAtActiveState(Class.Classroom, active)) return false;
            if (!PushUndo(active ? ClassAction.EnableAllSeats : ClassAction.DisableAllSeats)) return false;
            Classroom room = Class.Classroom;
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    room.Seats[r, c].IsActive = active;
                    if (!active) room.Seats[r, c].Student = null;
                }
            }
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            // 只改座位启用状态，不改变教室结构；用 SeatingChanged 避免教室页把未应用的布局参数重置。
            RaiseSeatingChanged();
            return true;
        }

        /// <summary>
        /// 单个座位启用/停用。返回是否真正改动了座位：调用方只在返回 true 时报“已启用/已停用”，
        /// 避免与“座位图已刷新”“演示模式下不能修改座位”“正在自动排座”这些拒绝原因同时出现，
        /// 让用户看到一条自相矛盾的成功提示。
        /// </summary>
        public bool SetSeatActive(Seat seat, bool active)
        {
            if (seat == null) return false;
            // 撤销/重做或应用布局后 Classroom 会被整体替换，旧引用不再属于当前模型。
            // 按行列取回当前模型中的座位，避免修改失效（界面上表现为“点了没反应”）。
            Classroom current = Class == null ? null : Class.Classroom;
            if (current == null || seat.Row < 0 || seat.Row >= current.Rows
                || seat.Column < 0 || seat.Column >= current.Columns)
            {
                RaiseSeatingChanged();
                RaiseStatus("座位图已刷新，请重试");
                return false;
            }
            Seat live = current.Seats[seat.Row, seat.Column];
            if (!ReferenceEquals(live, seat))
            {
                RaiseSeatingChanged();
                seat = live;
            }
            if (UndoChangeGuard.SeatToggleUnchanged(seat, active)) return false;
            if (RejectInPresentation(active ? ClassAction.EnableSeat : ClassAction.DisableSeat)) return false;
            if (!PushUndo(active ? ClassAction.EnableSeat : ClassAction.DisableSeat)) return false;
            seat.IsActive = active;
            if (!active) seat.Student = null;
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        /// <summary>
        /// 按行列批量启用/停用座位（整排、整列），与单座启停同样只算一个撤销步骤，
        /// 并一并失效最近排座结果与快照定位——批量停用会把学生移出座位，旧结果的违规标注不再成立。
        /// 返回值：实际改动的座位数；0 表示没有座位需要改动；-1 表示操作被拒绝且原因已在状态栏说明。
        /// </summary>
        public int SetSeatsActive(List<(int Row, int Column)> coords, bool active)
        {
            Classroom current = Class == null ? null : Class.Classroom;
            if (current == null || coords == null || coords.Count == 0) return 0;
            List<Seat> targets = [];
            foreach ((int row, int col) in coords)
            {
                if (row < 0 || row >= current.Rows || col < 0 || col >= current.Columns) continue;
                Seat seat = current.Seats[row, col];
                if (seat != null && !UndoChangeGuard.SeatToggleUnchanged(seat, active)
                    && !targets.Contains(seat)) targets.Add(seat);
            }
            if (targets.Count == 0) return 0;
            if (RejectInPresentation(ClassAction.AdjustSeatActivity)) return -1;
            if (!PushUndo(ClassAction.AdjustSeatActivity)) return -1;
            foreach (Seat seat in targets)
            {
                seat.IsActive = active;
                if (!active) seat.Student = null;
            }
            Class.CurrentSnapshotIndex = -1;
            LastArrangeResult = null;
            SetDirty(true);
            // 与单座启停一致：只改启用状态，不改变教室结构，避免教室页把未应用的布局参数重置。
            RaiseSeatingChanged();
            return targets.Count;
        }

        public List<Student> GetUnseatedStudents()
        {
            HashSet<string> seated = [];
            Classroom room = Class.Classroom;
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                    if (room.Seats[r, c].Student != null) seated.Add(room.Seats[r, c].Student.Id);

            List<Student> list = [];
            foreach (Student s in Class.Students)
                if (!seated.Contains(s.Id)) list.Add(s);
            return list;
        }

        #endregion

        #region 排座

        /// <summary>
        /// 按规则自动排座（模拟退火），在后台线程计算，返回结果摘要。
        /// </summary>
        public async Task<SeatingResult> ArrangeAsync()
        {
            // 主语必须是“自动排座”：沿用默认的“修改座位”会让发起排座被说成不能动座位。
            if (RejectInPresentation(ClassAction.Arrange)) return null;
            if (IsArranging)
            {
                // 新一次排座取消前一次未完成的求解，避免长计算持续占用 CPU；旧结果会因取消被丢弃。
                CancelArrange();
            }
            if (Class.Students.Count == 0)
            {
                RaiseStatus("班级里还没有学生");
                return null;
            }
            if (Class.Students.Count > Class.Classroom.GetActiveSeatCount())
            {
                RaiseStatus("学生数量超过有效座位数量，无法排座");
                return null;
            }

            // 内联班级改名可能尚未提交（F5 直接排座不会让输入框失焦）。先按“更早的一步”压入改名撤销点，
            // 再捕获排座起点；否则改名的撤销点会晚于“自动排座”，两步互相污染且可能整步丢失。
            CommitInlineRenameEdit();

            ClassGroup classAtStart = Class;
            long revisionAtStart = Revision;
            UiState before = CaptureState();

            // 后台求解只能接触深复制对象。尤其座位上的 Student 必须指向克隆学生，
            // 规则参数、子规则、历史快照及同桌分组也不能与当前文档共享引用。
            List<Student> students = [];
            Dictionary<string, Student> clonedStudents = [];
            foreach (Student student in Class.Students)
            {
                Student copy = CloneStudent(student);
                if (copy == null) continue;
                students.Add(copy);
                clonedStudents[copy.Id] = copy;
            }
            Classroom clone = CloneClassroom(Class.Classroom, clonedStudents);
            List<SeatingRule> rules = [];
            foreach (SeatingRule rule in Class.Rules) rules.Add(CloneRule(rule));
            // 排除“当前快照”，否则恢复快照后再排座会拿自己当历史对比。
            List<SeatingSnapshot> historySnapshots = [];
            foreach (SeatingSnapshot snapshot in GetHistorySnapshotsForCurrentState())
                historySnapshots.Add(CloneSnapshot(snapshot));
            int maxSeconds = EffectiveBaseMaxSolveSeconds;
            SolveStrength strength = EffectiveSolveStrength;
            int progressTimeLimitSeconds = SeatingSolver.ResolveMaxSeconds(maxSeconds, strength);
            bool useGeneticAlgorithm = EffectiveUseGeneticAlgorithm;
            bool useParetoPopulation = EffectiveUseParetoPopulation;
            int searchRandomness = EffectiveSearchRandomness;
            // 种子为 0 表示“每次随机”：这里生成一个具体种子并写回结果，
            // 既保证连续排座会得到不同方案，也让用户在报告里看到可复现的种子。
            int seed = EffectiveSolverSeed;
            if (seed <= 0) seed = Random.Shared.Next(1, 1000000);

            // 每次排座生成独立的取消令牌；版本号防止旧任务的 finally 覆盖新任务的 IsArranging。
            int arrangeVersion = ++_arrangeVersion;
            CancellationTokenSource cts = new();
            CancellationTokenSource previous = Interlocked.Exchange(ref _arrangeCts, cts);
            if (previous != null) { try { previous.Cancel(); } catch { } }

            SeatingResult result = null;
            bool cancelled = false;
            IsArranging = true;
            try { ArrangingStateChanged?.Invoke(); } catch { }
            CancellationToken arrangeToken = cts.Token;
            SolveProgress latestProgress = null;
            long lastProgressTick = 0;
            Progress<SolveProgress> progress = new(value =>
            {
                if (value == null || arrangeToken.IsCancellationRequested
                    || arrangeVersion != _arrangeVersion || !IsArranging) return;
                SolveProgress snapshot = CloneSolveProgress(value);
                Interlocked.Exchange(ref latestProgress, snapshot);
                long now = Environment.TickCount64;
                long previous = Interlocked.Read(ref lastProgressTick);
                if (now - previous < 120
                    || Interlocked.CompareExchange(ref lastProgressTick, now, previous) != previous) return;
                if (_dispatcher != null)
                {
                    _dispatcher.TryEnqueue(() =>
                    {
                        if (arrangeToken.IsCancellationRequested
                            || arrangeVersion != _arrangeVersion || !IsArranging) return;
                        SolveProgress current = Volatile.Read(ref latestProgress);
                        if (current != null)
                        {
                            RaiseStatus(
                                SolveProgressFormatter.Format(current, progressTimeLimitSeconds),
                                SolveProgressFormatter.FormatTooltip(current, progressTimeLimitSeconds));
                        }
                    });
                }
                else if (arrangeVersion == _arrangeVersion && IsArranging)
                {
                    RaiseStatus(
                        SolveProgressFormatter.Format(snapshot, progressTimeLimitSeconds),
                        SolveProgressFormatter.FormatTooltip(snapshot, progressTimeLimitSeconds));
                }
            });
            string arrangeError = null;
            try
            {
                result = await Task.Run(() =>
                {
                    SeatingSolver solver = new(clone, students, rules)
                    {
                        MaxSeconds = maxSeconds,
                        Strength = strength,
                        UseGeneticAlgorithm = useGeneticAlgorithm,
                        UseParetoPopulation = useParetoPopulation,
                        SearchRandomness = searchRandomness,
                        Progress = progress
                    };
                    solver.Seed = seed;
                    solver.SetHistorySnapshots(historySnapshots);
                    return solver.Solve(arrangeToken);
                }, arrangeToken);
            }
            catch (OperationCanceledException)
            {
                cancelled = true;
                result = null;
            }
            catch (Exception ex)
            {
                // 后台求解异常也要恢复 arranging 状态、保留原座位并给出原因。
                arrangeError = UserErrorText.Describe(ex, "自动排座");
                result = null;
                try { CrashLog.Note("ArrangeAsync", ex.ToString()); } catch { }
            }
            finally
            {
                if (arrangeVersion == _arrangeVersion)
                {
                    IsArranging = false;
                    // 排座期间被推迟的自动保存在这里恢复计时，避免结束后一直不落盘。
                    if (IsDirty || _autoSaveDesired) ScheduleAutoSave();
                    try { ArrangingStateChanged?.Invoke(); } catch { }
                }
                // 清理本次令牌；若已被新一次排座取代，_arrangeCts 已指向新任务，不能误清。
                Interlocked.CompareExchange(ref _arrangeCts, null, cts);
                try { cts.Dispose(); } catch { }
            }

            // 已被新一次排座取代：旧任务的任何状态提示都不应覆盖新任务的界面状态。
            if (arrangeVersion != _arrangeVersion) return null;

            if (arrangeError != null)
            {
                RaiseStatus("自动排座失败：" + arrangeError);
                return null;
            }

            if (cancelled)
            {
                RaiseStatus("已取消排座");
                return null;
            }

            // 排座期间只要文档被替换或出现任何新修改，就丢弃过期结果。
            if (Class != classAtStart || Revision != revisionAtStart || result == null)
            {
                RaiseStatus("文档已在排座期间变化，过期排座结果已丢弃");
                return null;
            }

            // 把结果写回真实教室
            PushUndoState(before, ClassActions.Name(ClassAction.Arrange));
            Classroom room = Class.Classroom;
            // 先标记未保存，再清空座位；即使后续写回失败也不会静默丢失旧座位表。
            SetDirty(true);
            room.ClearAllAssignments();
            Dictionary<string, Student> map = [];
            foreach (Student s in Class.Students) map[s.Id] = s;
            int copyRows = Math.Min(room.Rows, clone.Rows);
            int copyCols = Math.Min(room.Columns, clone.Columns);
            for (int r = 0; r < copyRows; r++)
            {
                for (int c = 0; c < copyCols; c++)
                {
                    Student s = clone.Seats[r, c].Student;
                    if (s != null && map.ContainsKey(s.Id))
                        room.Seats[r, c].Student = map[s.Id];
                }
            }

            Class.CurrentSnapshotIndex = -1;
            string autoName = null;
            int autoEvicted = 0;
            if (AutoSaveSnapshotEnabled)
            {
                // 编号取已有「排座结果 #N」的最大值加一：达到上限后条数不再变化，用“条数 + 1”会让新快照反复同名。
                autoName = SnapshotLifecycleFeedback.NextAutoSnapshotName(Class.Snapshots);
                int countBefore = Class.Snapshots.Count;
                SeatingSnapshot snap = SeatingSnapshot.FromClassroom(room, autoName, SnapshotType.Generated);
                snap.TotalScore = result.TotalScore;
                snap.HardSatisfied = result.HardConstraintsSatisfied;
                snap.HardTotal = result.HardConstraintsTotal;
                snap.SoftSatisfied = result.SoftConstraintsSatisfied;
                snap.SoftTotal = result.SoftConstraintsTotal;
                snap.Description = result.Message;
                Class.AddSnapshot(snap, Math.Max(1, EffectiveMaxSnapshots));
                autoEvicted = ConfirmDialogText.CountEvicted(countBefore, Class.Snapshots.Count);
            }

            SetDirty(true);
            // “已参考历史快照”必须同时满足：有可用历史快照，且本次求解启用了会读取快照的规则；
            // 只有快照、规则里却没有历史对比类判定时，报告不能写成“已参考”。
            result.HasHistorySnapshots = historySnapshots != null && historySnapshots.Count > 0;
            result.UsedHistory = result.HasHistorySnapshots && RuleCatalog.AnyRuleUsesHistory(rules);
            ApplySolverMetricsFallback(result, Volatile.Read(ref latestProgress));
            LastArrangeResult = result;
            RecordArrangeResult(result);
            string status = result.Message + "（" + result.ElapsedMilliseconds + " ms，种子 "
                + ResultComparisonFormatter.FormatSeed(result.Seed) + "）";
            string preflight = ArrangeResultText.PreflightNote(result.PreflightMessages);
            if (preflight.Length > 0) status += " · " + preflight;
            // 自动保存的快照过去悄悄进了列表却毫无说明，被上限挤掉时更像“排座把快照弄丢了”。
            if (autoName != null) status += SnapshotLifecycleFeedback.AutoSnapshotNote(autoName, autoEvicted);
            RaiseStatus(status);
            RaiseSeatingChanged();
            return result;
        }

        private static SolveProgress CloneSolveProgress(SolveProgress source)
        {
            return new SolveProgress
            {
                Stage = source.Stage,
                Iterations = source.Iterations,
                Evaluations = source.Evaluations,
                GaGenerations = source.GaGenerations,
                ParetoSize = source.ParetoSize,
                Randomness = source.Randomness,
                Temperature = source.Temperature,
                ElapsedMilliseconds = source.ElapsedMilliseconds,
                HardUnmet = source.HardUnmet,
                HighUnmet = source.HighUnmet,
                MediumUnmet = source.MediumUnmet,
                LowUnmet = source.LowUnmet,
                Message = source.Message
            };
        }

        private static void ApplySolverMetricsFallback(SeatingResult result, SolveProgress progress)
        {
            if (result == null) return;
            if (result.Evaluations <= 0)
            {
                if (progress != null && progress.Evaluations > 0)
                    result.Evaluations = progress.Evaluations;
                else if (result.Iterations > 0)
                    result.Evaluations = result.Iterations;
            }
            if (result.FullEvaluations <= 0 && result.IncrementalEvaluations <= 0
                && result.Evaluations > 0)
                result.FullEvaluations = result.Evaluations;

            result.InitialObjective ??= new ObjectiveVector();
            result.BestObjective ??= new ObjectiveVector();
            if (HasObjectiveData(result.BestObjective) || result.Violations == null) return;
            ObjectiveVector objective = new();
            foreach (RuleViolation violation in result.Violations)
            {
                if (violation == null) continue;
                int index = (int)violation.Priority;
                if (index < 0 || index >= objective.Levels.Count) continue;
                ObjectiveLevelSummary level = objective[index];
                level.UnmetCount++;
                if (double.IsNaN(violation.Deviation) || double.IsInfinity(violation.Deviation)) continue;
                level.DeviationSum += Math.Max(0, violation.Deviation);
                level.WorstDeviation = Math.Max(level.WorstDeviation, violation.Deviation);
            }
            result.BestObjective = objective;
        }

        private static bool HasObjectiveData(ObjectiveVector objective)
        {
            if (objective?.Levels == null) return false;
            foreach (ObjectiveLevelSummary level in objective.Levels)
            {
                if (level == null) continue;
                if (level.UnmetCount != 0 || level.DeviationSum != 0 || level.WorstDeviation != 0)
                    return true;
            }
            return false;
        }

        private static Classroom CloneClassroom(Classroom src, IDictionary<string, Student> studentMap = null)
        {
            Classroom clone = new()
            {
                Name = src.Name,
                Rows = src.Rows,
                Columns = src.Columns,
                Direction = src.Direction,
                PodiumWidth = src.PodiumWidth,
                HasDeskmates = src.HasDeskmates,
                StudentsPerDesk = src.StudentsPerDesk
            };
            clone.InitializeSeats();
            clone.DeskmateGroups = [];
            if (src.DeskmateGroups != null)
                foreach (List<int> g in src.DeskmateGroups)
                    clone.DeskmateGroups.Add(g == null ? [] : [.. g]);
            clone.NotifyDeskmateGroupsChanged();

            Dictionary<string, Student> localMap = null;
            for (int r = 0; r < src.Rows; r++)
            {
                for (int c = 0; c < src.Columns; c++)
                {
                    Seat sourceSeat = src.Seats[r, c];
                    clone.Seats[r, c].IsActive = sourceSeat.IsActive;
                    clone.Seats[r, c].Label = sourceSeat.Label;
                    Student student = sourceSeat.Student;
                    if (student == null) continue;
                    Student copy;
                    if (studentMap != null)
                    {
                        studentMap.TryGetValue(student.Id, out copy);
                    }
                    else
                    {
                        localMap ??= [];
                        if (!localMap.TryGetValue(student.Id, out copy))
                        {
                            copy = CloneStudent(student);
                            localMap[student.Id] = copy;
                        }
                    }
                    clone.Seats[r, c].Student = copy;
                }
            }
            return clone;
        }

        #endregion

        #region 快照

        public bool SaveSnapshot(string name, SnapshotType type)
        {
            if (Class == null || Class.Classroom == null) return false;
            if (RejectInPresentation(ClassAction.SaveSnapshot)) return false;
            if (!PushUndo(ClassAction.SaveSnapshot)) return false;
            SeatingSnapshot snap = SeatingSnapshot.FromClassroom(Class.Classroom,
                string.IsNullOrEmpty(name) ? "快照 " + (Class.Snapshots.Count + 1) : name, type);
            Class.AddSnapshot(snap, Math.Max(1, EffectiveMaxSnapshots));
            SetDirty(true);
            RaiseStatus("已保存快照，可撤销");
            RaiseSeatingChanged();
            return true;
        }

        public bool RestoreSnapshot(int index)
        {
            if (Class == null || Class.Classroom == null) return false;
            SeatingSnapshot snap = Class.GetSnapshot(index);
            if (snap == null) return false;
            if (RejectInPresentation(ClassAction.RestoreSnapshot)) return false;
            if (SeatingSnapshotQuery.SnapshotRestoreUnchanged(snap, Class.Classroom,
                Class.CurrentSnapshotIndex, index))
            {
                RaiseStatus("当前座位已经是该快照的内容");
                return false;
            }
            if (!PushUndo(ClassAction.RestoreSnapshot)) return false;
            Classroom room = Class.Classroom;
            string layoutNote = "";
            bool layoutChanged = false;
            // 快照记录了教室布局：布局不一致时按快照布局重建，避免座位错位或越界丢失。
            if (snap.Rows > 0 && snap.Columns > 0
                && (snap.Rows != room.Rows || snap.Columns != room.Columns
                    || snap.Direction != room.Direction || snap.PodiumWidth != room.PodiumWidth
                    || snap.HasDeskmates != room.HasDeskmates
                    || (snap.StudentsPerDesk > 0 && snap.StudentsPerDesk != room.StudentsPerDesk)))
            {
                Classroom rebuilt = new(snap.Rows, snap.Columns)
                {
                    Direction = snap.Direction,
                    PodiumWidth = snap.PodiumWidth,
                    HasDeskmates = snap.HasDeskmates
                };
                if (snap.StudentsPerDesk > 0) rebuilt.StudentsPerDesk = snap.StudentsPerDesk;
                // 列数与每桌人数一致时沿用当前同桌分组，避免恢复快照把用户调整过的同桌关系重置。
                if (snap.Columns == room.Columns && room.DeskmateGroups != null
                    && (snap.StudentsPerDesk <= 0 || snap.StudentsPerDesk == room.StudentsPerDesk))
                {
                    rebuilt.DeskmateGroups = [];
                    foreach (List<int> group in room.DeskmateGroups)
                        rebuilt.DeskmateGroups.Add([.. group]);
                    rebuilt.NotifyDeskmateGroupsChanged();
                }
                rebuilt.EnsureDeskmateGroups();
                Class.Classroom = rebuilt;
                room = rebuilt;
                layoutNote = "（已按快照重建教室布局）";
                layoutChanged = true;
            }
            // 快照记录了当时的同桌分组时，恢复快照应连同分组一起还原；
            // 旧快照未记录（null）时保持当前分组。
            if (snap.DeskmateGroups != null && snap.Columns == room.Columns)
            {
                room.DeskmateGroups = [];
                foreach (List<int> group in snap.DeskmateGroups)
                    room.DeskmateGroups.Add(group == null ? [] : [.. group]);
                room.NotifyDeskmateGroupsChanged();
                room.EnsureDeskmateGroups();
                layoutChanged = true;
            }
            ApplySnapshot(room, Class.Students, snap, out int dropped);
            ApplySnapshotSeatStates(room, snap);
            bool totalFailure = snappedCount(snap) > 0 && dropped >= snappedCount(snap);
            // 只要有座位未能还原，当前教室就不再与快照内容一致，不能继续把它标成“当前快照”；
            // 只有完整还原（dropped == 0，包括空快照）才把当前快照索引指向它。
            Class.CurrentSnapshotIndex = dropped == 0 ? index : -1;
            LastArrangeResult = null;
            SetDirty(true);
            string dropNote = "";
            if (dropped > 0)
                dropNote = totalFailure
                    ? "；快照内容已无法还原（座位越界、座位已停用或学生已删除）"
                    : "；有 " + dropped + " 个座位无法还原（座位越界、座位已停用或学生已删除）";
            RaiseStatus(SnapshotLifecycleFeedback.RestoreStatus(snap, layoutNote, dropNote));
            // 布局参数被重建/同桌分组变化时，教室布局页的编辑框也必须同步刷新，
            // 只发 SeatingChanged 会让页面保留旧的行列/方向值，再次“应用布局”会把布局改回去。
            if (layoutChanged) RaiseClassChanged();
            else RaiseSeatingChanged();
            return true;
        }

        private static int snappedCount(SeatingSnapshot snap)
        {
            if (snap == null || snap.Assignments == null) return 0;
            int count = 0;
            foreach (StudentSeatPair pair in snap.Assignments)
                if (pair != null) count++;
            return count;
        }

        public static void ApplySnapshot(Classroom room, List<Student> students, SeatingSnapshot snap)
        {
            ApplySnapshot(room, students, snap, out _);
        }

        public static void ApplySnapshot(Classroom room, List<Student> students, SeatingSnapshot snap, out int dropped)
        {
            dropped = 0;
            if (room == null || snap == null) return;
            Dictionary<string, Student> map = [];
            if (students != null)
                foreach (Student s in students) if (s != null) map[s.Id] = s;

            room.ClearAllAssignments();
            if (snap.Assignments == null) return;
            HashSet<int> inactiveSeats = null;
            int snapshotColumns = snap.Columns > 0 ? snap.Columns : room.Columns;
            if (snap.InactiveSeats != null && snapshotColumns > 0)
                inactiveSeats = new HashSet<int>(snap.InactiveSeats);
            foreach (StudentSeatPair pair in snap.Assignments)
            {
                if (pair == null) continue;
                // 学生 Id 缺失的记录无法归属到名单中的任何人：按“无法还原”计入，
                // 不能拿去查字典（空键会直接抛异常，导致整个恢复操作中断）。
                if (string.IsNullOrEmpty(pair.StudentId))
                {
                    dropped++;
                    continue;
                }
                if (pair.Row < 0 || pair.Row >= room.Rows || pair.Column < 0 || pair.Column >= room.Columns)
                {
                    dropped++;
                    continue;
                }
                if (inactiveSeats != null
                    && inactiveSeats.Contains(pair.Row * snapshotColumns + pair.Column))
                {
                    dropped++;
                    continue;
                }
                if (map.TryGetValue(pair.StudentId, out Student s))
                    room.Seats[pair.Row, pair.Column].Student = s;
                else
                    dropped++;
            }
        }

        /// <summary>恢复快照里记录的座位启停状态（旧快照没有记录时保持当前状态）。</summary>
        public static void ApplySnapshotSeatStates(Classroom room, SeatingSnapshot snap)
        {
            // null = 旧快照未记录，保持现状；空列表 = 当时全部启用，需要把停用座位重新启用。
            if (room == null || snap == null || snap.InactiveSeats == null)
                return;
            int columns = snap.Columns > 0 ? snap.Columns : room.Columns;
            if (columns <= 0) return;
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                    room.Seats[r, c].IsActive = true;
            foreach (int index in snap.InactiveSeats)
            {
                int r = index / columns;
                int c = index % columns;
                if (r >= 0 && r < room.Rows && c >= 0 && c < room.Columns)
                    room.Seats[r, c].IsActive = false;
            }
        }

        public bool DeleteSnapshot(int index)
        {
            if (Class == null || Class.Snapshots == null) return false;
            if (index < 0 || index >= Class.Snapshots.Count) return false;
            if (RejectInPresentation(ClassAction.DeleteSnapshot)) return false;
            if (!PushUndo(ClassAction.DeleteSnapshot)) return false;
            Class.RemoveSnapshot(index);
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        /// <summary>复制指定快照，方便在同一布局基础上继续微调。</summary>
        public bool DuplicateSnapshot(int index)
        {
            SeatingSnapshot src = Class == null ? null : Class.GetSnapshot(index);
            if (src == null) return false;
            if (RejectInPresentation(ClassAction.DuplicateSnapshot)) return false;
            if (!PushUndo(ClassAction.DuplicateSnapshot)) return false;
            SeatingSnapshot copy = CloneSnapshot(src);
            copy.Id = Guid.NewGuid().ToString("N");
            copy.Name = SnapshotLifecycleFeedback.CopyName(src.Name);
            copy.CreateTime = DateTime.Now;
            copy.Description = src.Description;
            // 复制只是新增一份历史，当前座位并没有变成副本内容；
            // AddSnapshot 会把 CurrentSnapshotIndex 置 0，这里恢复原“当前快照”标记（插入后后移一位）。
            int previousIndex = Class.CurrentSnapshotIndex;
            int countBefore = Class.Snapshots.Count;
            Class.AddSnapshot(copy, Math.Max(1, EffectiveMaxSnapshots));
            Class.CurrentSnapshotIndex = previousIndex < 0 || previousIndex + 1 >= Class.Snapshots.Count
                ? -1 : previousIndex + 1;
            SetDirty(true);
            RaiseStatus(SnapshotLifecycleFeedback.DuplicateStatus(src.Name, copy.Name,
                ConfirmDialogText.CountEvicted(countBefore, Class.Snapshots.Count)));
            RaiseSeatingChanged();
            return true;
        }

        public bool RenameSnapshot(int index, string name)
        {
            SeatingSnapshot snap = Class == null ? null : Class.GetSnapshot(index);
            if (snap == null) return false;
            if (RejectInPresentation(ClassAction.RenameSnapshot)) return false;
            if (UndoChangeGuard.SnapshotRenameUnchanged(snap, name)) return false;
            if (!PushUndo(ClassAction.RenameSnapshot)) return false;
            // 写时复制：撤销栈里可能共享该快照，不能原地改旧历史。
            SeatingSnapshot copy = CloneSnapshot(snap);
            copy.Name = name;
            Class.Snapshots[index] = copy;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        public bool ClearSnapshots()
        {
            if (Class == null || Class.Snapshots == null || Class.Snapshots.Count == 0) return false;
            if (RejectInPresentation(ClassAction.ClearSnapshots)) return false;
            if (!PushUndo(ClassAction.ClearSnapshots)) return false;
            Class.Snapshots.Clear();
            Class.CurrentSnapshotIndex = -1;
            SetDirty(true);
            RaiseSeatingChanged();
            return true;
        }

        #endregion

        #region 示例数据

        private static void AddSampleStudents(ClassGroup cls)
        {
            string[] names = { "张伟", "王芳", "李娜", "刘洋", "陈晨", "杨帆", "赵敏", "周杰", "吴磊", "徐静" };
            string[] groups = { "第一组", "第一组", "第二组", "第二组", "第三组", "第三组", "第四组", "第四组", "第五组", "第五组" };
            int[] heights = { 158, 162, 155, 170, 166, 175, 152, 168, 172, 160 };
            double[] visions = { 4.6, 5.0, 4.8, 5.0, 4.4, 4.9, 4.2, 5.0, 5.0, 4.7 };
            for (int i = 0; i < names.Length; i++)
            {
                Student s = new(names[i])
                {
                    Gender = i % 2 == 0 ? Gender.Male : Gender.Female,
                    Height = heights[i],
                    Vision = visions[i],
                    Group = groups[i],
                    StudentNumber = (i + 1).ToString("00"),
                    IsLeader = i == 0 || i == 5,
                    Grade = 70 + (i * 3) % 30
                };
                cls.Students.Add(s);
            }
        }

        #endregion
    }
}
