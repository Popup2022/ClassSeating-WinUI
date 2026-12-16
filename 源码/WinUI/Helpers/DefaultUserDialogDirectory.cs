using System;
using System.IO;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 文件对话框默认目录策略：已关联文件的文档沿用所在目录；未保存的新班级/导入/导出
    /// 优先使用用户“文档”目录，再退回数据目录，绝不默认指向程序发布目录。
    /// </summary>
    public static class DefaultUserDialogDirectory
    {
        public static string Resolve(string currentFilePath, string documentsDirectory, string fallbackDirectory)
        {
            if (!string.IsNullOrWhiteSpace(currentFilePath))
            {
                try
                {
                    string dir = Path.GetDirectoryName(currentFilePath);
                    if (!string.IsNullOrWhiteSpace(dir)) return dir;
                }
                catch (ArgumentException) { }
                catch (NotSupportedException) { }
                catch (PathTooLongException) { }
            }
            if (!string.IsNullOrWhiteSpace(documentsDirectory)) return documentsDirectory.Trim();
            if (!string.IsNullOrWhiteSpace(fallbackDirectory)) return fallbackDirectory.Trim();
            return "";
        }

        public static string ResolveForCurrentUser(string currentFilePath, string fallbackDirectory)
        {
            string documents = "";
            try { documents = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }
            catch { }
            return Resolve(currentFilePath, documents, fallbackDirectory);
        }
    }
}
