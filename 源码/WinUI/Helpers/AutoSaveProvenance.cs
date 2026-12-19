using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>自动保存文件的来源信息：用于判断它是否确实属于目标文档且比目标文件更新。</summary>
    public sealed class AutoSaveMetadata
    {
        public int Version { get; set; } = AutoSaveProvenance.CurrentVersion;
        public string ClassId { get; set; }
        public string SourcePath { get; set; }
        public string TabId { get; set; }
        public long Revision { get; set; }
        public DateTime SavedUtc { get; set; }
        /// <summary>写入元数据时自动保存正文的 SHA-256；用于识别“正文已更新但元数据仍是旧的”不一致状态。</summary>
        public string ContentHash { get; set; }
    }

    /// <summary>启动恢复判定用的会话标签快照（纯数据，不依赖窗口类型）。</summary>
    public sealed class AutoSaveSessionTab
    {
        public string TabId { get; set; }
        public string FilePath { get; set; }
        public string ClassId { get; set; }
        public string RecoveryPath { get; set; }
        public bool IsDirty { get; set; }
        public DateTime? RecoveryWriteUtc { get; set; }
    }

    /// <summary>启动文件与全局自动保存归属的判定结果。</summary>
    public sealed class StartupAutoSaveDecision
    {
        /// <summary>是否需要保留全局自动保存，避免打开启动文件后被覆盖丢失。</summary>
        public bool Preserve { get; set; }
        /// <summary>是否需要把自动保存内容复制为恢复副本；原标签已有不早于它的恢复副本时为 false。</summary>
        public bool NeedsCopy { get; set; }
        /// <summary>匹配到的原会话标签 Id；为空且 Preserve 为 true 表示需要新建恢复标签。</summary>
        public string OwnerTabId { get; set; }
        /// <summary>没有匹配到原标签时，是否应新增一个承载恢复副本的标签页。</summary>
        public bool AddRecoveryTab { get; set; }
        public string Reason { get; set; }
    }

    /// <summary>
    /// 自动保存来源校验与文档身份辅助（纯逻辑，可被回归测试直接链接）。
    /// 只有来源路径/标签/班级身份匹配且写入时间确实晚于目标磁盘文件时才允许恢复自动保存。
    /// </summary>
    public static class AutoSaveProvenance
    {
        public const int CurrentVersion = 1;

        public static string GetMetadataPath(string autoSavePath)
        {
            return string.IsNullOrEmpty(autoSavePath) ? null : autoSavePath + ".meta";
        }

        public static void Write(string autoSavePath, AutoSaveMetadata metadata)
        {
            if (string.IsNullOrEmpty(autoSavePath) || metadata == null)
                throw new ArgumentException("自动保存路径与元数据不能为空");
            AutoSaveMetadata copy = new()
            {
                Version = CurrentVersion,
                ClassId = metadata.ClassId ?? "",
                SourcePath = metadata.SourcePath ?? "",
                TabId = metadata.TabId ?? "",
                Revision = metadata.Revision,
                SavedUtc = metadata.SavedUtc == default || metadata.SavedUtc == DateTime.MinValue
                    ? DateTime.UtcNow : metadata.SavedUtc.ToUniversalTime(),
                ContentHash = metadata.ContentHash ?? ""
            };
            StringBuilder sb = new();
            sb.AppendLine("Version=" + copy.Version.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("ClassId=" + Encode(copy.ClassId));
            sb.AppendLine("SourcePath=" + Encode(copy.SourcePath));
            sb.AppendLine("TabId=" + Encode(copy.TabId));
            sb.AppendLine("Revision=" + copy.Revision.ToString(CultureInfo.InvariantCulture));
            sb.AppendLine("SavedUtc=" + copy.SavedUtc.ToString("O", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(copy.ContentHash))
                sb.AppendLine("ContentHash=" + copy.ContentHash);
            string metaPath = GetMetadataPath(autoSavePath);
            string dir = Path.GetDirectoryName(metaPath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            AtomicFile.WriteAllText(metaPath, sb.ToString(), new UTF8Encoding(false), createBackup: false);
        }

        public static AutoSaveMetadata Read(string autoSavePath)
        {
            string metaPath = GetMetadataPath(autoSavePath);
            if (string.IsNullOrEmpty(metaPath) || !File.Exists(metaPath)) return null;
            try
            {
                Dictionary<string, string> map = [];
                foreach (string line in File.ReadAllLines(metaPath, Encoding.UTF8))
                {
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    map[line[..eq].Trim()] = line[(eq + 1)..].Trim();
                }
                if (!int.TryParse(Get(map, "Version"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out int version) || version != CurrentVersion)
                    return null;
                if (!long.TryParse(Get(map, "Revision"), NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out long revision))
                    revision = 0;
                if (!DateTime.TryParse(Get(map, "SavedUtc"), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out DateTime savedUtc))
                    return null;
                AutoSaveMetadata meta = new()
                {
                    Version = version,
                    ClassId = Decode(Get(map, "ClassId")),
                    SourcePath = Decode(Get(map, "SourcePath")),
                    TabId = Decode(Get(map, "TabId")),
                    Revision = revision,
                    SavedUtc = savedUtc.ToUniversalTime(),
                    ContentHash = Get(map, "ContentHash").Trim()
                };
                if (string.IsNullOrEmpty(meta.ClassId) || string.IsNullOrEmpty(meta.TabId)) return null;
                // 元数据若记录了正文哈希，必须与当前正文一致；不一致说明正文已更新但元数据
                // 写入失败或来自旧文件，按“无有效元数据”处理，避免用旧来源信息误判新正文。
                if (!string.IsNullOrEmpty(meta.ContentHash))
                {
                    string actualHash = ComputeContentHash(autoSavePath);
                    if (string.IsNullOrEmpty(actualHash)
                        || !string.Equals(actualHash, meta.ContentHash, StringComparison.OrdinalIgnoreCase))
                        return null;
                }
                return meta;
            }
            catch
            {
                return null;
            }
        }

        public static void Delete(string autoSavePath)
        {
            if (string.IsNullOrEmpty(autoSavePath)) return;
            TryDeleteFile(autoSavePath);
            DeleteMetadata(autoSavePath);
        }

        /// <summary>只清理来源元数据，保留自动保存正文（正文写入成功但元数据失败时使用）。</summary>
        public static void DeleteMetadata(string autoSavePath)
        {
            if (string.IsNullOrEmpty(autoSavePath)) return;
            TryDeleteFile(GetMetadataPath(autoSavePath));
        }

        /// <summary>计算自动保存正文字节流的 SHA-256（十六进制小写）；文件不存在或读取失败返回 null。</summary>
        public static string ComputeContentHash(string filePath)
        {
            if (string.IsNullOrEmpty(filePath)) return null;
            try
            {
                if (!File.Exists(filePath)) return null;
                using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using System.Security.Cryptography.SHA256 sha =
                    System.Security.Cryptography.SHA256.Create();
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder sb = new(hash.Length * 2);
                foreach (byte value in hash)
                    sb.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 判断某个自动保存是否可恢复到指定磁盘文件。
        /// meta 存在时必须同时满足：班级身份一致、来源路径就是目标文件、标签一致（若会话有记录）、
        /// 自动保存写入时间与目标磁盘文件修改时间相比确实更新。
        /// 旧版没有 meta 时，只有会话明确记录了同一标签为未保存且对应同一路径才允许兜底。
        /// </summary>
        public static bool CanRestoreForTarget(AutoSaveMetadata meta, bool hasAutoSaveMetadata,
            string targetPath, string diskClassId, string autoClassId,
            DateTime autoSaveWriteUtc, DateTime targetWriteUtc,
            string sessionAutoSaveTabId, string sessionAutoSaveTabFilePath,
            bool sessionDirtyMatchingTab)
        {
            if (string.IsNullOrEmpty(targetPath) || string.IsNullOrEmpty(diskClassId)
                || string.IsNullOrEmpty(autoClassId) || !ClassIdsMatch(diskClassId, autoClassId))
                return false;
            // 只有确实比目标磁盘文件新才算未保存内容；旧自动保存或同一时刻的副本不能回滚覆盖。
            if (autoSaveWriteUtc <= targetWriteUtc) return false;

            if (hasAutoSaveMetadata)
            {
                if (meta == null || meta.Version != CurrentVersion) return false;
                if (!ClassIdsMatch(meta.ClassId, diskClassId)) return false;
                if (string.IsNullOrEmpty(meta.TabId)) return false;
                if (!PathsEqual(meta.SourcePath, targetPath)) return false;
                if (meta.SavedUtc != default && meta.SavedUtc <= targetWriteUtc.ToUniversalTime()) return false;
                if (!string.IsNullOrEmpty(sessionAutoSaveTabId))
                {
                    if (!string.Equals(meta.TabId, sessionAutoSaveTabId, StringComparison.Ordinal))
                        return false;
                    if (!string.IsNullOrEmpty(sessionAutoSaveTabFilePath)
                        && !PathsEqual(sessionAutoSaveTabFilePath, targetPath))
                        return false;
                }
                return true;
            }

            // 旧版本自动保存没有来源元数据：仅在会话清单能证明是同一标签的未保存修改时兼容恢复。
            return sessionDirtyMatchingTab && !string.IsNullOrEmpty(sessionAutoSaveTabId);
        }

        /// <summary>启动时全局恢复的自动保存是否属于当前活动标签（防止自动保存串到同 Id 的其他文档）。</summary>
        public static bool IsOwnedByTab(AutoSaveMetadata meta, string classId, string tabId, string filePath)
        {
            if (meta == null || meta.Version != CurrentVersion) return false;
            if (!ClassIdsMatch(meta.ClassId, classId)) return false;
            if (string.IsNullOrEmpty(tabId) || !string.Equals(meta.TabId, tabId, StringComparison.Ordinal))
                return false;
            return PathsEqual(meta.SourcePath, filePath);
        }

        /// <summary>旧版恢复副本只有在与 LastClassFile 是同一班级时才允许绑定该路径，避免保存时覆盖错班。</summary>
        public static string SelectLegacyRecoveryPath(string recoveryClassId, string lastClassFile,
            string lastFileClassId)
        {
            if (string.IsNullOrEmpty(recoveryClassId) || string.IsNullOrEmpty(lastClassFile)) return null;
            return ClassIdsMatch(recoveryClassId, lastFileClassId) ? lastClassFile : null;
        }

        /// <summary>
        /// 为承载自动保存的恢复标签解析可绑定的正式文件路径：仅当来源路径未被其他会话标签以
        /// 不同班级身份占用，且磁盘文件可读时其班级 Id 与自动保存班级一致，才保留原路径；
        /// 否则返回 null，让恢复标签成为未命名脏标签由用户另存，避免与错班标签共用正式文件。
        /// </summary>
        public static string ResolveRecoveryTabPath(string sourcePath, string autoClassId,
            IReadOnlyList<AutoSaveSessionTab> tabs, string diskClassId)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) || string.IsNullOrWhiteSpace(autoClassId))
                return null;
            if (!string.IsNullOrWhiteSpace(diskClassId)
                && !ClassIdsMatch(diskClassId, autoClassId))
                return null;
            if (tabs != null)
            {
                foreach (AutoSaveSessionTab tab in tabs)
                {
                    if (tab == null || string.IsNullOrWhiteSpace(tab.FilePath)) continue;
                    if (!PathsEqual(tab.FilePath, sourcePath)) continue;
                    if (!ClassIdsMatch(tab.ClassId, autoClassId)) return null;
                }
            }
            return sourcePath;
        }

        /// <summary>
        /// 全局自动保存归当前活动标签所有时，若该标签自己的恢复副本存在、标记为未保存且写入时间
        /// 晚于自动保存，应优先恢复恢复副本，避免旧自动保存覆盖关闭自动保存期间的新修改。
        /// </summary>
        public static bool ShouldPreferTabRecovery(bool restoredFromAutoSave, bool autoSaveOwnedByTab,
            bool sessionTabDirty, string recoveryPath, string autoSavePath)
        {
            if (!restoredFromAutoSave || !autoSaveOwnedByTab || !sessionTabDirty) return false;
            if (string.IsNullOrEmpty(recoveryPath) || string.IsNullOrEmpty(autoSavePath)) return false;
            try
            {
                if (!File.Exists(recoveryPath) || !File.Exists(autoSavePath)) return false;
                return File.GetLastWriteTimeUtc(recoveryPath) > File.GetLastWriteTimeUtc(autoSavePath);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// 启动文件对应的会话标签存在未保存恢复副本时，是否应优先读取它：
        /// 没有恢复自动保存内容时必须沿用恢复副本；已有较新自动保存时仅恢复副本比自动保存更新才优先。
        /// </summary>
        public static bool ShouldReuseStartupTabRecovery(bool restoredFromAutoSave, bool sessionTabDirty,
            string recoveryPath, string autoSavePath)
        {
            if (!sessionTabDirty || string.IsNullOrEmpty(recoveryPath) || !File.Exists(recoveryPath))
                return false;
            if (!restoredFromAutoSave) return true;
            return ShouldPreferTabRecovery(true, true, true, recoveryPath, autoSavePath);
        }

        /// <summary>启动时从自动保存/旧版恢复副本载入的标签必须保持未保存标记，直到用户保存或撤销回保存点。</summary>
        public static bool ShouldMarkRestoredTabDirty(bool restoredFromAutoSave, bool isDirty)
        {
            return restoredFromAutoSave && !isDirty;
        }

        /// <summary>
        /// 启动时挂接全局自动保存的活动标签是否需要标记未保存：
        /// 会话记录为脏，或自动保存正文与磁盘文件有差异时都不能当作已保存。
        /// </summary>
        public static bool ShouldMarkActiveAutoSaveDirty(bool sessionTabDirty, string filePath,
            bool differsFromFile)
        {
            if (sessionTabDirty) return true;
            if (string.IsNullOrWhiteSpace(filePath)) return false;
            return differsFromFile;
        }

        /// <summary>标签页初始化完成前不得把空标签列表写进会话清单，避免启动恢复时覆盖多标签会话。</summary>
        public static bool CanPersistSessionState(bool tabsInitialized)
        {
            return tabsInitialized;
        }

        /// <summary>
        /// 清理指定目录中由本项目原子写入遗留的临时文件（形如 baseName[.meta|.bak].&lt;pid&gt;.&lt;guid&gt;.tmp）。
        /// 只删除能解析出进程号且进程已退出的临时文件，避免误删其他正在运行的实例正在写入的临时文件；
        /// 不触碰正文、.meta 与 .bak 文件。
        /// </summary>
        public static int CleanupOrphanedTempFiles(string directory, string baseFileName,
            Func<int, bool> isProcessAlive)
        {
            if (string.IsNullOrEmpty(baseFileName)) return 0;
            string prefix = baseFileName + ".";
            return CleanupOrphanedTempFilesCore(directory,
                name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase), isProcessAlive);
        }

        /// <summary>按文件名前缀清理孤儿临时文件（如 tabs 目录下的 tab-*.seat.*.tmp）。</summary>
        public static int CleanupOrphanedTempFilesByPrefix(string directory, string filePrefix,
            Func<int, bool> isProcessAlive)
        {
            if (string.IsNullOrEmpty(filePrefix)) return 0;
            return CleanupOrphanedTempFilesCore(directory,
                name => name.StartsWith(filePrefix, StringComparison.OrdinalIgnoreCase), isProcessAlive);
        }

        /// <summary>
        /// 清理自动备份目录里由备份写入中断遗留的临时文件（形如 班级_20261219-173000.seat.&lt;pid&gt;.&lt;guid&gt;.tmp）。
        /// 备份目录原本只有轮换会清理 *.seat 正文，中断写入留下的 .tmp 既不算备份也永远不会被删；
        /// 这里同样只删除能解析出进程号且进程已退出的文件，不触碰正文、.bak 与无关文件。
        /// </summary>
        public static int CleanupOrphanedBackupTempFiles(string backupDirectory,
            Func<int, bool> isProcessAlive)
        {
            return CleanupOrphanedTempFilesCore(backupDirectory,
                name => name.Contains(".seat.", StringComparison.OrdinalIgnoreCase), isProcessAlive);
        }

        /// <summary>
        /// 清理目录可用性探针遗留（形如 .write-probe-&lt;pid&gt;-&lt;guid&gt;.tmp）。
        /// 探针名不含点号分隔的进程段，无法走原子写入的解析路径，因此单独按 “-” 取进程号。
        /// </summary>
        public static int CleanupStaleWriteProbeFiles(string directory, Func<int, bool> isProcessAlive)
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory)) return 0;
            return RemoveOrphanedFiles(directory, name =>
            {
                if (!name.StartsWith(".write-probe-", StringComparison.OrdinalIgnoreCase)) return null;
                if (!name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) return null;
                string stem = name[".write-probe-".Length..^4];
                int dash = stem.IndexOf('-');
                if (dash <= 0) return null;
                return int.TryParse(stem[..dash], NumberStyles.None, CultureInfo.InvariantCulture,
                    out int pid) && pid > 0 ? pid : (int?)null;
            }, isProcessAlive);
        }

        private static int CleanupOrphanedTempFilesCore(string directory, Func<string, bool> matches,
            Func<int, bool> isProcessAlive)
        {
            if (matches == null) return 0;
            return RemoveOrphanedFiles(directory, name =>
            {
                if (!name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || !matches(name)) return null;
                return TryParseAtomicOwnerPid(name);
            }, isProcessAlive);
        }

        /// <summary>从原子写入临时文件名（&lt;目标名&gt;.&lt;pid&gt;.&lt;guid&gt;.tmp）里解析归属进程号。</summary>
        private static int? TryParseAtomicOwnerPid(string fileName)
        {
            string stem = fileName[..^4];
            int guidDot = stem.LastIndexOf('.');
            if (guidDot <= 0) return null;
            int pidDot = stem.LastIndexOf('.', guidDot - 1);
            if (pidDot < 0 || pidDot + 1 >= guidDot) return null;
            return int.TryParse(stem[(pidDot + 1)..guidDot], NumberStyles.None,
                CultureInfo.InvariantCulture, out int pid) && pid > 0 ? pid : (int?)null;
        }

        private static int RemoveOrphanedFiles(string directory, Func<string, int?> ownerPid,
            Func<int, bool> isProcessAlive)
        {
            if (string.IsNullOrEmpty(directory) || ownerPid == null || !Directory.Exists(directory))
                return 0;
            int removed = 0;
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(directory); }
            catch { return 0; }
            foreach (string path in files)
            {
                string name = Path.GetFileName(path);
                int? pid = ownerPid(name);
                if (pid == null) continue;
                bool alive = false;
                if (isProcessAlive != null)
                {
                    try { alive = isProcessAlive(pid.Value); }
                    catch { alive = true; }
                }
                if (alive) continue;
                try
                {
                    File.Delete(path);
                    removed++;
                }
                catch
                {
                }
            }
            return removed;
        }

        public static bool ClassIdsMatch(string left, string right)
        {
            return !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
                && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// 启动时携带了另一个班级文件：判断全局自动保存是否属于其他会话标签/班级、
        /// 打开启动文件前是否需要把它转存为该标签的恢复副本（或新增恢复标签），避免被启动文件的自动保存覆盖。
        /// 属于启动文件本身、用户已显式关闭全部标签或信息不足时返回 Preserve=false。
        /// </summary>
        public static StartupAutoSaveDecision DecideStartupFileAutoSave(
            string startupFilePath, string startupClassId,
            string autoSaveClassId, AutoSaveMetadata metadata,
            IReadOnlyList<AutoSaveSessionTab> sessionTabs,
            string sessionAutoSaveTabId,
            DateTime autoSaveWriteUtc,
            bool sessionExplicitlyEmpty = false)
        {
            StartupAutoSaveDecision decision = new();
            if (string.IsNullOrWhiteSpace(startupFilePath)
                || string.IsNullOrWhiteSpace(startupClassId)
                || string.IsNullOrWhiteSpace(autoSaveClassId))
            {
                decision.Reason = "缺少启动文件或自动保存的班级信息";
                return decision;
            }

            bool sameClass = ClassIdsMatch(startupClassId, autoSaveClassId);
            bool metadataSameTarget = metadata != null
                && ClassIdsMatch(metadata.ClassId, startupClassId)
                && PathsEqual(metadata.SourcePath, startupFilePath);
            if (sameClass && (metadata == null || metadataSameTarget))
            {
                decision.Reason = "自动保存属于启动文件本身";
                return decision;
            }

            List<AutoSaveSessionTab> tabs = [];
            if (sessionTabs != null)
            {
                foreach (AutoSaveSessionTab tab in sessionTabs)
                    if (tab != null) tabs.Add(tab);
            }

            AutoSaveSessionTab owner = null;
            bool metadataOwnerConflict = false;
            if (metadata != null)
            {
                // 有元数据时标签 Id 必须以元数据为准；不能仅凭会话的 AutoSaveTabId 兜底，
                // 否则元数据所属标签已不在会话时，会把自动保存挂到另一个标签并串写其恢复副本/正式路径。
                if (!string.IsNullOrWhiteSpace(metadata.TabId))
                {
                    AutoSaveSessionTab metadataTab = tabs.Find(t =>
                        string.Equals(t.TabId, metadata.TabId, StringComparison.Ordinal));
                    if (metadataTab != null)
                    {
                        if (OwnerMatchesAutoSave(metadataTab.ClassId, metadataTab.FilePath,
                                autoSaveClassId, metadata))
                            owner = metadataTab;
                        else
                            metadataOwnerConflict = true;
                    }
                }
                if (owner == null && !metadataOwnerConflict)
                    owner = FindUniqueOwner(tabs, autoSaveClassId, metadata);
            }
            else
            {
                // 旧版无元数据兼容：可按会话活动标签定位，但标签记录了班级 Id 时必须与自动保存班级一致。
                if (!string.IsNullOrEmpty(sessionAutoSaveTabId))
                {
                    AutoSaveSessionTab sessionTab = tabs.Find(t =>
                        string.Equals(t.TabId, sessionAutoSaveTabId, StringComparison.Ordinal));
                    if (sessionTab != null
                        && OwnerMatchesAutoSave(sessionTab.ClassId, sessionTab.FilePath, autoSaveClassId, null))
                        owner = sessionTab;
                }
                if (owner == null)
                    owner = FindUniqueOwner(tabs, autoSaveClassId, null);
            }

            if (owner != null)
            {
                decision.Preserve = true;
                decision.OwnerTabId = owner.TabId;
                bool existingNewer = !string.IsNullOrWhiteSpace(owner.RecoveryPath)
                    && owner.RecoveryWriteUtc.HasValue
                    && owner.RecoveryWriteUtc.Value >= autoSaveWriteUtc;
                decision.NeedsCopy = !existingNewer;
                decision.Reason = existingNewer
                    ? "原标签已有不早于自动保存的恢复副本"
                    : "将自动保存转存为原标签恢复副本";
                return decision;
            }

            if (sessionExplicitlyEmpty)
            {
                decision.Reason = "用户已显式关闭全部标签";
                return decision;
            }

            decision.Preserve = true;
            decision.NeedsCopy = true;
            decision.AddRecoveryTab = true;
            decision.Reason = "未找到原标签，添加承载自动保存的恢复标签";
            return decision;
        }

        /// <summary>
        /// 校验会话标签是否确实对应该自动保存文档：
        /// 有元数据时标签必须记录匹配的班级 Id（空也不放行）以及匹配的来源路径；
        /// 旧版无元数据时，标签若记录了班级 Id 则必须与自动保存班级一致。
        /// </summary>
        public static bool OwnerMatchesAutoSave(string ownerClassId, string ownerFilePath,
            string autoSaveClassId, AutoSaveMetadata metadata)
        {
            if (string.IsNullOrWhiteSpace(autoSaveClassId)) return false;
            if (metadata != null)
            {
                if (!ClassIdsMatch(ownerClassId, autoSaveClassId)) return false;
                if (!string.IsNullOrWhiteSpace(metadata.ClassId)
                    && !ClassIdsMatch(metadata.ClassId, autoSaveClassId)) return false;
                if (!string.IsNullOrWhiteSpace(metadata.SourcePath))
                    return PathsEqual(ownerFilePath, metadata.SourcePath);
                return string.IsNullOrWhiteSpace(ownerFilePath);
            }
            return string.IsNullOrWhiteSpace(ownerClassId) || ClassIdsMatch(ownerClassId, autoSaveClassId);
        }

        private static AutoSaveSessionTab FindUniqueOwner(List<AutoSaveSessionTab> tabs,
            string autoSaveClassId, AutoSaveMetadata metadata)
        {
            // 元数据引用的标签缺失/冲突时，仅在能按班级/来源路径唯一确定一个标签时兜底；
            // 出现多个候选宁可新建恢复标签，也不把自动保存挂错标签。
            AutoSaveSessionTab unique = null;
            bool ambiguous = false;
            foreach (AutoSaveSessionTab tab in tabs)
            {
                if (tab == null) continue;
                if (metadata != null)
                {
                    if (!OwnerMatchesAutoSave(tab.ClassId, tab.FilePath, autoSaveClassId, metadata)) continue;
                }
                else
                {
                    // 旧版无元数据兜底必须能按班级身份确认标签，不接受空 ClassId。
                    if (string.IsNullOrWhiteSpace(tab.ClassId)
                        || !ClassIdsMatch(tab.ClassId, autoSaveClassId)) continue;
                }
                if (unique != null)
                {
                    ambiguous = true;
                    break;
                }
                unique = tab;
            }
            return ambiguous ? null : unique;
        }

        public static bool PathsEqual(string left, string right)
        {
            return PathIdentity.FileEquals(left, right);
        }

        private static string Get(Dictionary<string, string> map, string key)
        {
            return map.TryGetValue(key, out string value) ? value : "";
        }

        private static string Encode(string text)
        {
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(text ?? ""));
        }

        private static string Decode(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(text)); }
            catch { return ""; }
        }

        private static void TryDeleteFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                if (File.Exists(path)) File.Delete(path);
            }
            catch
            {
            }
        }
    }

    /// <summary>文档身份辅助：复制标签/另存为新文件时生成独立 Class Id。</summary>
    public static class DocumentIdentity
    {
        public static string CreateNewId()
        {
            return Guid.NewGuid().ToString("N");
        }

        /// <summary>另存到不同路径时视为新文档身份；覆盖原路径不换 Id。</summary>
        public static bool NeedsNewIdentityOnSaveAs(string currentFilePath, string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath)) return false;
            return !AutoSaveProvenance.PathsEqual(currentFilePath, targetPath);
        }
    }
}
