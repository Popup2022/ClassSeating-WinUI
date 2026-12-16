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

        public static bool ClassIdsMatch(string left, string right)
        {
            return !string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right)
                && string.Equals(left.Trim(), right.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static bool PathsEqual(string left, string right)
        {
            bool leftEmpty = string.IsNullOrEmpty(left);
            bool rightEmpty = string.IsNullOrEmpty(right);
            if (leftEmpty || rightEmpty) return leftEmpty && rightEmpty;
            try
            {
                return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right),
                    StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
            }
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
