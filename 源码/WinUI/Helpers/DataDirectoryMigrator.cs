using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>一次旧数据目录迁移的结果统计（纯数据，可测试）。</summary>
    public sealed class DataMigrationReport
    {
        public List<string> Migrated { get; } = [];
        public List<string> DuplicatesCleaned { get; } = [];
        public List<string> Conflicts { get; } = [];
        public List<string> Failures { get; } = [];

        public int MigratedCount => Migrated.Count;
        public int DuplicatesCleanedCount => DuplicatesCleaned.Count;
        public int ConflictCount => Conflicts.Count;
        public int FailureCount => Failures.Count;

        public string Summary
        {
            get
            {
                StringBuilder sb = new();
                sb.Append("迁移=").Append(Migrated.Count);
                if (DuplicatesCleaned.Count > 0) sb.Append("，清理旧同内容副本=").Append(DuplicatesCleaned.Count);
                if (Conflicts.Count > 0) sb.Append("，冲突保留=").Append(Conflicts.Count);
                if (Failures.Count > 0) sb.Append("，失败=").Append(Failures.Count);
                if (Migrated.Count > 0) sb.Append("；").Append(string.Join("、", Migrated));
                if (Conflicts.Count > 0) sb.Append("；冲突：").Append(string.Join("、", Conflicts));
                if (Failures.Count > 0) sb.Append("；失败：").Append(string.Join("、", Failures));
                return sb.ToString();
            }
        }
    }

    /// <summary>
    /// 把旧版本放在程序目录的自动保存/备份数据迁移到新的默认数据目录：
    /// 先复制到临时文件并校验 SHA-256，再落位并复核目标哈希，全部一致后才删除旧文件；
    /// 目标已存在不同内容时绝不覆盖，保留旧文件并记录冲突；任何失败都保留旧文件。
    /// </summary>
    public static class DataDirectoryMigrator
    {
        public static readonly string[] DefaultLegacyRootFiles =
        [
            "自动保存.seat",
            "自动保存.seat.meta",
            "自动保存.seat.bak",
            "示例班级.seat.bak"
        ];

        public const string DefaultBackupFolderName = "自动备份";

        public static DataMigrationReport MigrateLegacyData(string legacyDirectory, string newDirectory,
            IEnumerable<string> rootFileNames = null, string backupFolderName = DefaultBackupFolderName,
            Action<string> log = null)
        {
            DataMigrationReport report = new();
            if (string.IsNullOrWhiteSpace(legacyDirectory) || string.IsNullOrWhiteSpace(newDirectory))
                return report;
            string legacyRoot;
            string targetRoot;
            try
            {
                legacyRoot = Path.GetFullPath(legacyDirectory);
                targetRoot = Path.GetFullPath(newDirectory);
            }
            catch (Exception ex)
            {
                report.Failures.Add("目录路径无效：" + UserErrorText.Describe(ex, "解析数据目录路径"));
                log?.Invoke("DataDirectoryMigrator: " + ex);
                log?.Invoke("DataDirectoryMigrator: " + report.Summary);
                return report;
            }
            if (string.Equals(legacyRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    targetRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
                return report;
            if (!Directory.Exists(legacyRoot)) return report;
            try
            {
                Directory.CreateDirectory(targetRoot);
            }
            catch (Exception ex)
            {
                report.Failures.Add(UserErrorText.Describe(ex, "创建新数据目录", targetRoot));
                log?.Invoke("DataDirectoryMigrator: " + ex);
                log?.Invoke("DataDirectoryMigrator: " + report.Summary);
                return report;
            }

            HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> requested = rootFileNames ?? DefaultLegacyRootFiles;
            foreach (string name in requested)
            {
                string safe = string.IsNullOrEmpty(name) ? "" : Path.GetFileName(name);
                if (!string.IsNullOrEmpty(safe)) names.Add(safe);
            }
            foreach (string name in names)
            {
                string source = Path.Combine(legacyRoot, name);
                if (!File.Exists(source)) continue;
                MigrateOneFile(source, Path.Combine(targetRoot, name), name, report, log);
            }

            string folderName = string.IsNullOrWhiteSpace(backupFolderName)
                ? DefaultBackupFolderName : Path.GetFileName(backupFolderName);
            string legacyBackup = Path.Combine(legacyRoot, folderName);
            if (Directory.Exists(legacyBackup))
            {
                try
                {
                    string[] files = Directory.GetFiles(legacyBackup, "*", SearchOption.TopDirectoryOnly);
                    foreach (string file in files)
                    {
                        string name = Path.GetFileName(file);
                        MigrateOneFile(file, Path.Combine(targetRoot, folderName, name),
                            Path.Combine(folderName, name), report, log);
                    }
                    // 旧备份文件全部成功迁走后清理空目录；仍有冲突/失败文件时保留目录。
                    try
                    {
                        if (Directory.Exists(legacyBackup) && !Directory.EnumerateFileSystemEntries(legacyBackup).Any())
                            Directory.Delete(legacyBackup, false);
                    }
                    catch (Exception ex)
                    {
                        report.Failures.Add("旧备份目录清理失败："
                            + UserErrorText.Describe(ex, "清理旧备份目录", legacyBackup));
                        log?.Invoke("DataDirectoryMigrator: " + ex);
                    }
                }
                catch (Exception ex)
                {
                    report.Failures.Add("扫描旧备份目录失败："
                        + UserErrorText.Describe(ex, "扫描旧备份目录", legacyBackup));
                    log?.Invoke("DataDirectoryMigrator: " + ex);
                }
            }
            if (report.Migrated.Count > 0 || report.DuplicatesCleaned.Count > 0
                || report.Conflicts.Count > 0 || report.Failures.Count > 0)
                log?.Invoke("DataDirectoryMigrator: " + report.Summary);
            return report;
        }

        private static void MigrateOneFile(string source, string target, string label,
            DataMigrationReport report, Action<string> log)
        {
            try
            {
                string targetDir = Path.GetDirectoryName(target);
                if (!string.IsNullOrEmpty(targetDir)) Directory.CreateDirectory(targetDir);
                if (File.Exists(target))
                {
                    string existingSourceHash = ComputeSha256(source);
                    string existingTargetHash = ComputeSha256(target);
                    if (!string.IsNullOrEmpty(existingSourceHash)
                        && string.Equals(existingSourceHash, existingTargetHash, StringComparison.OrdinalIgnoreCase))
                    {
                        try
                        {
                            File.Delete(source);
                            report.DuplicatesCleaned.Add(label);
                        }
                        catch (Exception ex)
                        {
                            report.Failures.Add(label + "：目标已有相同内容，但旧文件删除失败："
                                + UserErrorText.Describe(ex, "删除旧文件", source));
                            log?.Invoke("DataDirectoryMigrator: " + label + " " + ex);
                        }
                    }
                    else
                    {
                        report.Conflicts.Add(label);
                    }
                    return;
                }

                string sourceHash = ComputeSha256(source);
                if (string.IsNullOrEmpty(sourceHash))
                {
                    report.Failures.Add(label + "：无法读取源文件计算 SHA-256");
                    return;
                }
                string temp = target + ".migrating-" + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.Copy(source, temp, false);
                    string copiedHash = ComputeSha256(temp);
                    if (!string.Equals(sourceHash, copiedHash, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("复制后的 SHA-256 与源文件不一致");
                    File.Move(temp, target, false);
                    string targetHash = ComputeSha256(target);
                    if (!string.Equals(sourceHash, targetHash, StringComparison.OrdinalIgnoreCase))
                    {
                        try { File.Delete(target); } catch { }
                        throw new IOException("写入目标后的 SHA-256 与源文件不一致");
                    }
                }
                catch (Exception ex)
                {
                    try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                    report.Failures.Add(label + "：迁移失败，旧文件保留："
                        + UserErrorText.Describe(ex, "迁移旧数据", target));
                    log?.Invoke("DataDirectoryMigrator: " + label + " " + ex);
                    return;
                }

                report.Migrated.Add(label);
                try
                {
                    File.Delete(source);
                }
                catch (Exception ex)
                {
                    // 目标已校验成功，旧文件留待下次启动按同哈希识别后清理。
                    report.Failures.Add(label + "：已复制并校验到新目录，但旧文件删除失败："
                        + UserErrorText.Describe(ex, "删除旧文件", source));
                    log?.Invoke("DataDirectoryMigrator: " + label + " " + ex);
                }
            }
            catch (Exception ex)
            {
                report.Failures.Add(label + "：" + UserErrorText.Describe(ex, "迁移旧数据", target));
                log?.Invoke("DataDirectoryMigrator: " + label + " " + ex);
            }
        }

        private static string ComputeSha256(string filePath)
        {
            try
            {
                if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath)) return null;
                using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read, FileShare.Read);
                using SHA256 sha = SHA256.Create();
                byte[] hash = sha.ComputeHash(stream);
                StringBuilder sb = new(hash.Length * 2);
                foreach (byte value in hash) sb.Append(value.ToString("x2"));
                return sb.ToString();
            }
            catch
            {
                return null;
            }
        }
    }
}
