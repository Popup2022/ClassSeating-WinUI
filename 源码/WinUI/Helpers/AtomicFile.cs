using System;
using System.IO;
using System.Text;
using ClassSeating.Services;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>写入临时文件后原子替换，避免程序中断把配置/会话/导出文件截断。</summary>
    internal static class AtomicFile
    {
        public static void WriteAllText(string filePath, string text)
        {
            WriteAllText(filePath, text, new UTF8Encoding(false));
        }

        public static void WriteAllText(string filePath, string text, Encoding encoding)
        {
            WriteAllText(filePath, text, encoding, createBackup: true);
        }

        /// <summary>写入文本并原子替换；createBackup=false 时不生成 .bak（用于面向用户的导出文件）。</summary>
        public static void WriteAllText(string filePath, string text, Encoding encoding, bool createBackup)
        {
            Encoding effective = encoding ?? new UTF8Encoding(false);
            byte[] body = effective.GetBytes(text ?? "");
            byte[] preamble = effective.GetPreamble();
            byte[] bytes;
            if (preamble != null && preamble.Length > 0)
            {
                bytes = new byte[preamble.Length + body.Length];
                Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
                Buffer.BlockCopy(body, 0, bytes, preamble.Length, body.Length);
            }
            else
            {
                bytes = body;
            }
            WriteAllBytes(filePath, bytes, createBackup);
        }

        public static void WriteAllBytes(string filePath, byte[] bytes)
        {
            WriteAllBytes(filePath, bytes, createBackup: true);
        }

        public static void WriteAllBytes(string filePath, byte[] bytes, bool createBackup)
        {
            ClassFileService.EnsureParentDirectory(filePath);

            string tempPath = filePath + "." + System.Diagnostics.Process.GetCurrentProcess().Id
                + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                try
                {
                    using (FileStream fs = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        if (bytes != null && bytes.Length > 0) fs.Write(bytes, 0, bytes.Length);
                        fs.Flush(true);
                    }
                }
                catch (Exception ex) when (ClassFileService.IsFileAccessException(ex))
                {
                    throw ClassFileService.ToFriendlyFileIOException(ex, "写入", filePath);
                }
                try
                {
                    Commit(tempPath, filePath, createBackup);
                }
                catch (Exception ex) when (ClassFileService.IsFileAccessException(ex))
                {
                    throw ClassFileService.ToFriendlyFileIOException(ex, "保存", filePath);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void Commit(string tempPath, string filePath, bool createBackup)
        {
            if (!File.Exists(filePath))
            {
                File.Move(tempPath, filePath);
                return;
            }
            if (!createBackup)
            {
                ClassFileService.ReplaceWithBackup(tempPath, filePath, null);
                return;
            }
            ReplaceFile(tempPath, filePath);
        }

        private static void ReplaceFile(string tempPath, string filePath)
        {
            string backupPath = filePath + ".bak";
            try
            {
                File.Replace(tempPath, filePath, backupPath, true);
                return;
            }
            catch (IOException) { }
            catch (PlatformNotSupportedException) { }
            catch (UnauthorizedAccessException) { }

            ClassFileService.ReplaceWithBackup(tempPath, filePath, backupPath);
        }
    }
}
