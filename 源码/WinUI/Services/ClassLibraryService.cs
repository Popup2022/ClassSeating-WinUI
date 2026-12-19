using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using ClassSeating.WinUI.Helpers;

namespace ClassSeating.WinUI.Services
{
    /// <summary>班级库中的一个 .seat 文件。</summary>
    public class LibraryItem
    {
        public string Path { get; set; }
        public string FileName { get; set; }
        public string ClassName { get; set; }
        public string Grade { get; set; }
        public int Rows { get; set; }
        public int Columns { get; set; }
        public int SnapshotCount { get; set; }
        public DateTime Modified { get; set; }
        public bool Favorite { get; set; }
        public bool Exists { get; set; }
        public string Source { get; set; }
        /// <summary>文件出现在“最近打开”列表中（即使它也来自收藏或扫描目录）。</summary>
        public bool ListedAsRecent { get; set; }
        /// <summary>文件由扫描目录发现（即使它同时也是收藏或最近打开）。</summary>
        public bool ListedFromDirectory { get; set; }

        public string Title
        {
            get
            {
                string name = string.IsNullOrEmpty(ClassName) ? FileName : ClassName;
                return Favorite ? "★ " + name : name;
            }
        }

        public string Subtitle
        {
            get
            {
                StringBuilder sb = new StringBuilder();
                if (!string.IsNullOrEmpty(Grade)) sb.Append(Grade + " · ");
                if (Rows > 0) sb.Append(Rows + " 排 × " + Columns + " 列 · ");
                else if (!Exists) sb.Append("文件不存在 · ");
                sb.Append("快照 " + SnapshotCount + " · ");
                if (Modified != DateTime.MinValue)
                    sb.Append(Modified.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
                return sb.ToString();
            }
        }
    }

    /// <summary>班级库扫描：流式读取元数据和完整快照区，不反序列化班级对象。</summary>
    public static class ClassLibraryService
    {
        private const int MaxScanPerFolder = 300;

        public static LibraryItem ReadInfo(string path, bool favorite,
            CancellationToken token = default(CancellationToken))
        {
            LibraryItem item = new LibraryItem();
            item.Path = path;
            item.FileName = Path.GetFileName(path);
            item.Favorite = favorite;
            item.Exists = File.Exists(path);
            if (!item.Exists) return item;
            try
            {
                FileInfo info = new FileInfo(path);
                item.Modified = info.LastWriteTime;
                if (info.Length > 64L * 1024 * 1024) return item;
                string section = "";
                using (StreamReader reader = new StreamReader(path, Encoding.UTF8, true))
                {
                    string line;
                    while (!token.IsCancellationRequested && (line = reader.ReadLine()) != null)
                    {
                        string trimmed = line.Trim();
                        if (trimmed.Length == 0) continue;
                        if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                        {
                            section = trimmed.Substring(1, trimmed.Length - 2);
                            continue;
                        }
                        int eq = trimmed.IndexOf('=');
                        if (eq <= 0) continue;
                        string key = trimmed.Substring(0, eq).Trim();
                        string value = trimmed.Substring(eq + 1).Trim();
                        if (section == "Class")
                        {
                            if (key == "Name") item.ClassName = Unescape(value);
                            else if (key == "Grade") item.Grade = Unescape(value);
                        }
                        else if (section == "Classroom")
                        {
                            if (key == "Rows") item.Rows = ParseInt(value);
                            else if (key == "Columns") item.Columns = ParseInt(value);
                        }
                        else if (section == "Snapshots" && key == "Snapshot")
                        {
                            item.SnapshotCount++;
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (DecoderFallbackException) { }
            return item;
        }

        public static List<LibraryItem> ScanFolder(string folder, List<string> favorites,
            string search, string source, CancellationToken token = default(CancellationToken),
            IList<string> warnings = null, IList<string> notices = null)
        {
            List<LibraryItem> result = [];
            if (string.IsNullOrEmpty(folder)) return result;
            if (!Directory.Exists(folder))
            {
                warnings?.Add("扫描目录不存在：" + folder);
                return result;
            }
            try
            {
                string[] files = Directory.GetFiles(folder, "*.seat", SearchOption.TopDirectoryOnly);
                List<FileInfo> infos = [];
                foreach (string file in files)
                {
                    if (token.IsCancellationRequested) return result;
                    string name = Path.GetFileName(file);
                    if (string.Equals(name, "自动保存.seat", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                    try { infos.Add(new FileInfo(file)); }
                    catch { }
                }
                infos.Sort((FileInfo a, FileInfo b) =>
                {
                    return b.LastWriteTime.CompareTo(a.LastWriteTime);
                });
                int count = 0;
                foreach (FileInfo info in infos)
                {
                    if (token.IsCancellationRequested) return result;
                    if (count >= MaxScanPerFolder)
                    {
                        // 每目录只列最近 MaxScanPerFolder 条：静默截断会让“共 N 个”看起来像全部，需要提示。
                        notices?.Add(FolderLabel(folder) + " 的班级文件多于 " + MaxScanPerFolder
                            + " 个，仅列出最近 " + MaxScanPerFolder + " 个");
                        break;
                    }
                    LibraryItem item = ReadInfo(info.FullName, IsFavorite(favorites, info.FullName), token);
                    if (token.IsCancellationRequested) return result;
                    item.Source = source;
                    // 上限约束“命中的结果数”，否则按关键词搜索时目标可能排在第 301 个之后被漏掉。
                    if (!Matches(item, search)) continue;
                    count++;
                    result.Add(item);
                }
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                CrashLog.Note("ClassLibraryService.ScanFolder", folder + " :: " + ex);
                warnings?.Add("无法扫描目录“" + folder + "”：" + UserErrorText.Describe(ex, "扫描目录", folder));
            }
            return result;
        }

        public static bool IsFavorite(List<string> favorites, string path)
        {
            if (favorites == null) return false;
            foreach (string p in favorites)
                if (PathIdentity.FileEquals(p, path)) return true;
            return false;
        }

        /// <summary>
        /// 与班级库页面一致的条目构建路径：合并收藏、最近打开与目录扫描结果。
        /// 搜索词会传入每个目录的扫描，使超出单目录 300 条上限的旧文件也能按关键词命中。
        /// <paramref name="warnings"/> 记录扫不了的目录，<paramref name="notices"/> 记录被 300 条上限截断的目录。
        /// </summary>
        public static List<LibraryItem> BuildItems(List<string> favorites, List<string> recents,
            List<string> folders, string search, CancellationToken token = default(CancellationToken),
            IList<string> warnings = null, IList<string> notices = null)
        {
            List<LibraryItem> items = [];
            Dictionary<string, LibraryItem> seen = new(StringComparer.OrdinalIgnoreCase);
            List<string> favoriteList = favorites ?? [];
            List<string> recentList = recents ?? [];
            List<string> folderList = folders ?? [];

            foreach (string path in favoriteList)
            {
                if (token.IsCancellationRequested) return items;
                string normalized = PathIdentity.NormalizePath(path);
                if (string.IsNullOrEmpty(normalized)) continue;
                string key = normalized;
                if (seen.TryGetValue(key, out LibraryItem existing))
                {
                    existing.Favorite = true;
                    continue;
                }
                LibraryItem item = ReadInfo(normalized, true, token);
                if (!item.Exists) continue; // 收藏的文件已被删除则不显示（但不从持久化收藏列表移除）
                if (!Matches(item, search)) continue; // 搜索词对收藏/最近打开同样生效，保证 _items 是完整匹配集
                item.Source = "收藏";
                seen[key] = item;
                items.Add(item);
            }

            foreach (string path in recentList)
            {
                if (token.IsCancellationRequested) return items;
                string normalized = PathIdentity.NormalizePath(path);
                if (string.IsNullOrEmpty(normalized)) continue;
                string key = normalized;
                // 同一文件可能同时是收藏/最近打开/扫描目录文件；标记来源位而不是丢掉后续来源，
                // 否则按“最近打开”或“扫描目录”过滤时会漏掉重叠文件。
                if (seen.TryGetValue(key, out LibraryItem existing))
                {
                    existing.ListedAsRecent = true;
                    continue;
                }
                LibraryItem item = ReadInfo(normalized, false, token);
                if (!item.Exists) continue; // 最近打开的文件已被删除则不显示
                if (!Matches(item, search)) continue; // 搜索词对收藏/最近打开同样生效
                item.Source = "最近打开";
                item.ListedAsRecent = true;
                seen[key] = item;
                items.Add(item);
            }

            HashSet<string> seenFolders = new(StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folderList)
            {
                if (token.IsCancellationRequested) return items;
                string folderPath = PathIdentity.NormalizeDirectoryPath(folder);
                if (string.IsNullOrEmpty(folderPath) || !seenFolders.Add(folderPath)) continue;
                List<LibraryItem> scanned = ScanFolder(
                    folderPath, favoriteList, search, "目录 · " + FolderLabel(folderPath), token,
                    warnings, notices);
                foreach (LibraryItem item in scanned)
                {
                    string key = PathIdentity.NormalizePath(item.Path) ?? item.Path;
                    if (seen.TryGetValue(key, out LibraryItem existing))
                    {
                        existing.ListedFromDirectory = true;
                        // 收藏标记只增不减：扫描时收藏路径可能与扫描返回路径写法不同，不能把已有收藏降级。
                        if (item.Favorite) existing.Favorite = true;
                        continue;
                    }
                    item.ListedFromDirectory = true;
                    seen[key] = item;
                    items.Add(item);
                }
            }

            items.Sort((LibraryItem a, LibraryItem b) =>
            {
                if (a.Favorite != b.Favorite) return a.Favorite ? -1 : 1;
                if (!a.Exists != !b.Exists) return a.Exists ? -1 : 1;
                return b.Modified.CompareTo(a.Modified);
            });
            return items;
        }

        private static string FolderLabel(string folder)
        {
            try
            {
                DirectoryInfo info = new(folder);
                return info.Name;
            }
            catch
            {
                return folder;
            }
        }

        public static bool Matches(LibraryItem item, string search)
        {
            if (string.IsNullOrEmpty(search)) return true;
            string q = search.Trim();
            if (q.Length == 0) return true;
            return Contains(item.FileName, q) || Contains(item.ClassName, q)
                || Contains(item.Grade, q) || Contains(item.Path, q);
        }

        private static bool Contains(string text, string q)
        {
            return !string.IsNullOrEmpty(text)
                && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static int ParseInt(string value)
        {
            int n;
            return int.TryParse(value, out n) ? n : 0;
        }

        private static string Unescape(string value)
        {
            if (string.IsNullOrEmpty(value)) return value;
            // 与 ClassFileService.Escape 对应：先还原特殊字符，最后还原 %25。
            return value.Replace("%0A", "\n").Replace("%0D", "\r").Replace("%3B", ";")
                .Replace("%3D", "=").Replace("%7C", "|").Replace("%25", "%");
        }
    }
}
