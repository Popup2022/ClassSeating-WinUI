using System;
using System.IO;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 数据目录解析策略（纯逻辑，可被回归测试直接链接）：
    /// 默认数据目录固定在 %LOCALAPPDATA%\ClassSeating\Data，只有用户显式设置 DataDirectory 时才使用自定义目录。
    /// </summary>
    public static class DataDirectoryPolicy
    {
        public const string UserFolderName = "ClassSeating";
        public const string DataFolderName = "Data";

        public static string GetAppDataDirectory(string localApplicationData)
        {
            string root = localApplicationData ?? "";
            return Path.Combine(root, UserFolderName);
        }

        /// <summary>
        /// 默认自动保存/备份目录：优先用户数据目录下的 Data；若 Data 不可写，依次回退到
        /// 用户数据根目录、程序目录（便携/受限环境最后兜底），都不可写时仍返回首选路径。
        /// </summary>
        public static string GetDefaultDataDirectory(string userDataRoot, string exeDirectory,
            Func<string, bool> canWrite)
        {
            string preferred = Path.Combine(userDataRoot ?? "", DataFolderName);
            Func<string, bool> probe = canWrite ?? (_ => false);
            try
            {
                if (!string.IsNullOrWhiteSpace(userDataRoot) && probe(preferred)) return preferred;
                if (!string.IsNullOrWhiteSpace(userDataRoot) && probe(userDataRoot)) return userDataRoot;
                if (!string.IsNullOrWhiteSpace(exeDirectory) && probe(exeDirectory)) return exeDirectory;
            }
            catch
            {
            }
            return preferred;
        }

        /// <summary>显式配置了 DataDirectory 时展开环境变量并取规范路径；留空或无效时使用默认目录。</summary>
        public static string ResolveAutoSaveDirectory(string configuredDirectory, string defaultDirectory)
        {
            if (!string.IsNullOrWhiteSpace(configuredDirectory))
            {
                try
                {
                    string expanded = Environment.ExpandEnvironmentVariables(configuredDirectory.Trim().Trim('"'));
                    if (expanded.Length > 0) return Path.GetFullPath(expanded);
                }
                catch
                {
                }
            }
            return defaultDirectory;
        }

        /// <summary>
        /// 目标自动保存目录是否已有自动保存正文/元数据或备份文件。
        /// 切换目录前据此阻止覆盖另一份工作区；无法枚举时保守按“已有数据”处理。
        /// </summary>
        public static bool HasExistingData(string directory, string autoSaveFileName, string backupFolderName)
        {
            if (string.IsNullOrWhiteSpace(directory)) return false;
            try
            {
                if (!Directory.Exists(directory)) return false;
                string autoName = autoSaveFileName ?? "";
                if (autoName.Length > 0)
                {
                    if (File.Exists(Path.Combine(directory, autoName))) return true;
                    if (File.Exists(Path.Combine(directory, autoName + ".meta"))) return true;
                }
                string backupName = backupFolderName ?? "";
                if (backupName.Length > 0)
                {
                    string backupDir = Path.Combine(directory, backupName);
                    if (Directory.Exists(backupDir) && Directory.GetFiles(backupDir).Length > 0) return true;
                }
                return false;
            }
            catch
            {
                return true;
            }
        }
    }
}
