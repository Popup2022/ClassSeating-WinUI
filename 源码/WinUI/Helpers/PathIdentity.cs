using System;
using System.IO;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 文件/目录路径统一归一化与比较：相对路径转完整路径，目录去除尾部目录分隔符，
    /// Windows 路径按 OrdinalIgnoreCase 比较，避免收藏/最近/扫描目录/会话标签对同一文件重复或误判。
    /// </summary>
    public static class PathIdentity
    {
        public static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string value = path.Trim();
            if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
                value = value[1..^1].Trim();
            if (value.Length == 0) return null;
            try { return Path.GetFullPath(value); }
            catch { return value; }
        }

        public static string NormalizeDirectoryPath(string path)
        {
            string full = NormalizePath(path);
            if (string.IsNullOrEmpty(full)) return full;
            try { return Path.TrimEndingDirectorySeparator(full); }
            catch { return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); }
        }

        public static bool FileEquals(string left, string right)
        {
            bool leftEmpty = string.IsNullOrWhiteSpace(left);
            bool rightEmpty = string.IsNullOrWhiteSpace(right);
            if (leftEmpty || rightEmpty) return leftEmpty && rightEmpty;
            string a = NormalizePath(left) ?? left;
            string b = NormalizePath(right) ?? right;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        public static bool DirectoryEquals(string left, string right)
        {
            bool leftEmpty = string.IsNullOrWhiteSpace(left);
            bool rightEmpty = string.IsNullOrWhiteSpace(right);
            if (leftEmpty || rightEmpty) return leftEmpty && rightEmpty;
            string a = NormalizeDirectoryPath(left) ?? left;
            string b = NormalizeDirectoryPath(right) ?? right;
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }
    }
}
