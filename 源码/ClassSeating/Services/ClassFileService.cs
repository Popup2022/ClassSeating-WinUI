using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.Services
{
    /// <summary>
    /// 班级文件读写：可读、容错的 UTF-8 文本格式（.seat）。
    /// 字段缺失或多余不会导致整份文件读不出来；结构损坏处会在 LoadWarnings 中说明并修复。
    /// </summary>
    public class ClassFileService
    {
        public const string Header = "CLSSEAT 3";
        public const string Extension = ".seat";

        /// <summary>是否属于可预期、应转换为中文提示的文件/路径访问异常。</summary>
        public static bool IsFileAccessException(Exception ex)
        {
            return ex is IOException or UnauthorizedAccessException or PathTooLongException
                or NotSupportedException or ArgumentException
                or System.Security.SecurityException;
        }

        /// <summary>
        /// 把文件/目录访问异常转换为可理解的中文提示；不依赖系统语言，
        /// 文件被占用、只读、目录不可访问、磁盘空间不足都能给出明确原因。
        /// </summary>
        public static string DescribeFileError(Exception ex, string action = "操作", string filePath = null)
        {
            if (ex == null) return "未知错误";
            string verb = string.IsNullOrWhiteSpace(action) ? "操作" : action;
            string target = string.IsNullOrEmpty(filePath) ? "" : "“" + filePath + "”";
            string prefix = "无法" + verb + target;

            if (ex is UnauthorizedAccessException || ex is System.Security.SecurityException)
                return "没有权限" + verb + target
                    + "。请检查文件或文件夹是否只读、是否被其他程序占用，或换一个保存位置后重试。";
            if (ex is DirectoryNotFoundException)
                return "找不到" + verb + "位置，无法" + verb + target
                    + "。请确认文件夹仍然存在且可以访问，或换一个保存位置后重试。";
            if (ex is FileNotFoundException)
                return "文件不存在或已被移动" + (target.Length == 0 ? "" : "：" + target) + "。";
            if (ex is PathTooLongException)
                return "文件路径过长，无法" + verb + target + "。请缩短文件名或换一个更浅的文件夹后重试。";
            if (ex is IOException io)
            {
                string existing = io.Message ?? "";
                if (ex is FriendlyFileIOException
                    || existing.StartsWith("无法替换文件", StringComparison.Ordinal)
                    || existing.StartsWith("无法创建保存目录", StringComparison.Ordinal))
                    return existing;
                int code = io.HResult & 0xFFFF;
                if (code == 32 || code == 33)
                    return "文件" + (target.Length == 0 ? "" : target)
                        + "正被其他程序占用，无法" + verb + "。请关闭占用该文件的程序后重试。";
                if (code == 112 || code == 39 || code == 8)
                    return "磁盘空间不足，无法" + verb + target + "。请清理磁盘空间或换一个保存位置后重试。";
                if (code == 123 || code == 206 || code == 3 || code == 2)
                    return "文件路径格式无效" + (target.Length == 0 ? "" : "：" + target) + "。请检查路径是否包含非法字符。";
            }
            if (ex is NotSupportedException || ex is ArgumentException)
                return "文件路径格式无效" + (target.Length == 0 ? "" : "：" + target) + "。请检查路径是否包含非法字符。";
            // 未识别的底层文件异常不再拼接系统/运行库原始异常文本，避免向用户暴露内部细节。
            return prefix + "。请检查文件或文件夹是否存在、是否有读写权限、是否被其他程序占用，或换一个位置后重试。";
        }

        /// <summary>包装为中文 IOException；已经是本类生成的友好中文错误则保持原样。</summary>
        public static IOException ToFriendlyFileIOException(Exception ex, string action, string filePath)
        {
            if (ex is IOException io
                && ((io.Message ?? "").StartsWith("无法替换文件", StringComparison.Ordinal)
                    || (io.Message ?? "").StartsWith("无法创建保存目录", StringComparison.Ordinal)))
                return io;
            return new FriendlyFileIOException(DescribeFileError(ex, action, filePath), ex);
        }

        /// <summary>确保目标文件的上级目录存在；目录被同名文件占用或无权限时抛出中文说明。</summary>
        public static void EnsureParentDirectory(string filePath)
        {
            string dir = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(dir) || Directory.Exists(dir)) return;
            try
            {
                Directory.CreateDirectory(dir);
            }
            catch (Exception ex) when (IsFileAccessException(ex))
            {
                throw new IOException("无法创建保存目录“" + dir
                    + "”：该路径可能已被同名文件占用，或当前账户没有写入权限。", ex);
            }
        }

        #region 保存

        public static bool Save(ClassGroup cls, string filePath)
        {
            if (cls == null) throw new ArgumentNullException("cls");
            EnsureParentDirectory(filePath);

            StringBuilder sb = new(EstimateSerializedCapacity(cls));
            sb.AppendLine(Header);
            sb.AppendLine("; 班级排座系统数据文件（文本格式，可直接用记事本查看）");
            sb.AppendLine("; 本文件包含班级、学生、教室布局、规则、快照，修改前请先备份");

            WriteClass(sb, cls);
            WriteClassSettings(sb, cls);
            WriteClassroom(sb, cls);
            WriteStudents(sb, cls);
            WriteRules(sb, cls);
            WriteRuleFolders(sb, cls);
            WriteSnapshots(sb, cls);

            sb.AppendLine("[End]");

            // 先写唯一临时文件再替换，避免写入中断或并发保存把原文件截断。
            string tempPath = filePath + "." + System.Environment.ProcessId
                + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                try
                {
                    using (FileStream fs = new(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        WriteSerializedText(fs, sb, new UTF8Encoding(false));
                    }
                }
                catch (Exception ex) when (IsFileAccessException(ex))
                {
                    throw ToFriendlyFileIOException(ex, "保存", filePath);
                }
                try
                {
                    if (File.Exists(filePath)) ReplaceFile(tempPath, filePath);
                    else File.Move(tempPath, filePath);
                }
                catch (Exception ex) when (IsFileAccessException(ex))
                {
                    throw ToFriendlyFileIOException(ex, "保存", filePath);
                }
            }
            finally
            {
                // 保存已经成功时，临时文件清理失败不应让调用方误以为保存失败。
                try
                {
                    if (File.Exists(tempPath)) File.Delete(tempPath);
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return true;
        }

        /// <summary>
        /// 将序列化字符分块按 UTF-8 写入临时流并刷盘，避免大班级多快照保存时同时保留
        /// 完整字符串副本与整段字节数组造成托管内存峰值；最终文件内容与一次性转码完全一致。
        /// </summary>
        private static void WriteSerializedText(FileStream fs, StringBuilder sb, Encoding encoding)
        {
            char[] buffer = new char[16384];
            int position = 0;
            using (StreamWriter writer = new(fs, encoding, 16384, leaveOpen: true))
            {
                while (position < sb.Length)
                {
                    int count = Math.Min(buffer.Length, sb.Length - position);
                    sb.CopyTo(position, buffer, 0, count);
                    writer.Write(buffer, 0, count);
                    position += count;
                }
                writer.Flush();
            }
            fs.Flush(true);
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

            ReplaceWithBackup(tempPath, filePath, backupPath);
        }

        private const int MoveFileReplaceExisting = 0x1;
        private const int MoveFileWriteThrough = 0x8;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileEx(string existingFileName, string newFileName, int flags);

        /// <summary>
        /// 单次原子替换目标文件，并尽力保留一份 .bak。
        /// 不会先把原文件移走，因此替换失败时原文件始终存在。
        /// 供 ClassFileService 与 WinUI 的 AtomicFile 共用。
        /// </summary>
        /// <summary>
        /// 将 MoveFileEx 替换失败的 Win32 错误码转换为准确的中文说明；
        /// 原文件在失败时始终未被修改，提示需区分占用/只读、磁盘空间不足与路径无效。
        /// </summary>
        public static string DescribeReplaceFailure(string filePath, int code)
        {
            string prefix = "无法替换文件“" + filePath + "”（系统错误 " + code + "）。";
            if (code == 112 || code == 39 || code == 8)
                return prefix + "原文件未被修改；磁盘空间不足，请清理磁盘空间或换一个保存位置后重试。";
            if (code == 32 || code == 33)
                return prefix + "原文件未被修改，文件正被其他程序占用，请关闭占用该文件的程序后重试。";
            if (code == 5 || code == 19)
                return prefix + "原文件未被修改，可能正被其他程序占用、设为只读或当前账户没有写入权限，"
                    + "请关闭占用该文件的程序、取消只读或检查权限后重试。";
            if (code == 2 || code == 3 || code == 123 || code == 206)
                return prefix + "原文件未被修改；目标位置不存在或路径格式无效，请确认文件夹仍然存在且路径合法后重试。";
            return prefix + "原文件未被修改，请检查文件是否被其他程序占用或设为只读，关闭占用该文件的程序或取消只读后重试。";
        }

        public static void ReplaceWithBackup(string tempPath, string filePath, string backupPath)
        {
            // 先把旧内容复制到同目录临时文件，确认目标替换成功后再发布为 .bak；
            // 目标只读/占用导致替换失败时，既有 .bak 保持上一版内容，不会被当前版本覆盖。
            string stagedBackup = null;
            if (!string.IsNullOrEmpty(backupPath))
            {
                try
                {
                    stagedBackup = backupPath + "." + System.Environment.ProcessId
                        + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.Copy(filePath, stagedBackup, false);
                }
                catch (Exception ex) when (IsFileAccessException(ex)) { stagedBackup = null; }
            }

            try
            {
                bool replaced;
                try
                {
                    replaced = MoveFileEx(tempPath, filePath, MoveFileReplaceExisting | MoveFileWriteThrough);
                }
                catch (DllNotFoundException) { replaced = false; }
                catch (EntryPointNotFoundException) { replaced = false; }

                if (!replaced)
                {
                    int code = Marshal.GetLastWin32Error();
                    throw new IOException(DescribeReplaceFailure(filePath, code));
                }

                if (!string.IsNullOrEmpty(stagedBackup))
                {
                    bool backupCommitted = false;
                    try
                    {
                        backupCommitted = MoveFileEx(stagedBackup, backupPath,
                            MoveFileReplaceExisting | MoveFileWriteThrough);
                    }
                    catch (DllNotFoundException) { }
                    catch (EntryPointNotFoundException) { }
                    if (!backupCommitted)
                    {
                        try
                        {
                            File.Move(stagedBackup, backupPath, true);
                            backupCommitted = true;
                        }
                        catch (Exception)
                        {
                            // 备份更新是尽力而为；目标文件已替换成功，不能让备份失败把保存报告为失败。
                        }
                    }
                    if (backupCommitted) stagedBackup = null;
                }
            }
            finally
            {
                if (!string.IsNullOrEmpty(stagedBackup))
                {
                    try
                    {
                        if (File.Exists(stagedBackup))
                        {
                            // 复制只读源文件时临时副本会继承只读属性，清理前先恢复普通属性。
                            try { File.SetAttributes(stagedBackup, FileAttributes.Normal); }
                            catch (IOException) { }
                            catch (UnauthorizedAccessException) { }
                            File.Delete(stagedBackup);
                        }
                    }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
            }
        }

        private static void WriteClass(StringBuilder sb, ClassGroup cls)
        {
            sb.AppendLine();
            sb.AppendLine("[Class]");
            sb.AppendLine("Id=" + Escape(cls.Id));
            sb.AppendLine("Name=" + Escape(cls.Name));
            sb.AppendLine("Grade=" + Escape(cls.Grade));
            sb.AppendLine("Notes=" + Escape(cls.Notes));
            sb.AppendLine("CreateTime=" + FmtTime(cls.CreateTime));
            sb.AppendLine("LastModifyTime=" + FmtTime(cls.LastModifyTime));
            sb.AppendLine("CurrentSnapshotIndex=" + cls.CurrentSnapshotIndex);
        }

        private static void WriteClassSettings(StringBuilder sb, ClassGroup cls)
        {
            if (cls.Settings == null || cls.Settings.Count == 0) return;

            sb.AppendLine();
            sb.AppendLine("[ClassSettings]");
            foreach (KeyValuePair<string, string> kv in cls.Settings)
            {
                if (string.IsNullOrEmpty(kv.Key)) continue;
                sb.AppendLine("Setting=" + Escape(kv.Key) + "|" + Escape(kv.Value));
            }
        }

        private static void WriteClassroom(StringBuilder sb, ClassGroup cls)
        {
            Classroom room = cls.Classroom;
            if (room == null) return;

            sb.AppendLine();
            sb.AppendLine("[Classroom]");
            sb.AppendLine("Name=" + Escape(room.Name));
            sb.AppendLine("Rows=" + room.Rows);
            sb.AppendLine("Columns=" + room.Columns);
            sb.AppendLine("Direction=" + room.Direction);
            sb.AppendLine("PodiumWidth=" + room.PodiumWidth);
            sb.AppendLine("HasDeskmates=" + room.HasDeskmates);
            sb.AppendLine("StudentsPerDesk=" + room.StudentsPerDesk);

            // 同桌分组
            StringBuilder groups = new();
            if (room.DeskmateGroups != null)
            {
                foreach (List<int> g in room.DeskmateGroups)
                {
                    if (groups.Length > 0) groups.Append("|");
                    groups.Append(string.Join(",", g.Select(v => v.ToString())));
                }
            }
            sb.AppendLine("DeskmateGroups=" + groups.ToString());

            // 座位（只写有意义的：禁用座位 + 有学生的座位）
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat == null) continue;
                    string studentId = seat.Student != null ? seat.Student.Id : "";
                    if (seat.IsActive && studentId.Length == 0 && string.IsNullOrEmpty(seat.Label)) continue;
                    sb.Append("Seat=").Append(r).Append(',').Append(c).Append(',')
                      .Append(seat.IsActive ? "1" : "0").Append(',')
                      .Append(Escape(studentId).Replace(",", "%2C")).Append(',')
                      .AppendLine(Escape(seat.Label));
                }
            }
        }

        private static void WriteStudents(StringBuilder sb, ClassGroup cls)
        {
            if (cls.Students == null) return;
            sb.AppendLine();
            sb.AppendLine("[Students]");
            foreach (Student s in cls.Students)
            {
                if (s == null) continue;
                sb.AppendLine("Student="
                    + Escape(s.Id) + "|"
                    + Escape(s.Name) + "|"
                    + s.Gender + "|"
                    + s.Height + "|"
                    + (s.HasVision ? VisionHelper.Format(s.Vision) : "") + "|"
                    + Escape(s.StudentNumber) + "|"
                    + Escape(s.Group) + "|"
                    + (s.IsLeader ? "1" : "0") + "|"
                    + s.Grade + "|"
                    + Escape(s.Notes));
                // 扫描属性独立成行，ByCustom 规则依赖这些属性。
                if (s.CustomProperties != null)
                {
                    foreach (KeyValuePair<string, string> kv in s.CustomProperties)
                    {
                        if (string.IsNullOrEmpty(kv.Key)) continue;
                        sb.AppendLine("StudentProp=" + Escape(s.Id) + "|" + Escape(kv.Key) + "|" + Escape(kv.Value));
                    }
                }
            }
        }

        private static void WriteRules(StringBuilder sb, ClassGroup cls)
        {
            if (cls.Rules == null) return;
            sb.AppendLine();
            sb.AppendLine("[Rules]");
            foreach (SeatingRule rule in cls.Rules)
            {
                if (rule == null) continue;
                StringBuilder paramsText = new();
                if (rule.Parameters != null)
                {
                    foreach (KeyValuePair<string, string> kv in rule.Parameters)
                    {
                        if (paramsText.Length > 0) paramsText.Append(";");
                        paramsText.Append(Escape(kv.Key)).Append("=").Append(Escape(kv.Value));
                    }
                }

                sb.Append("Rule=");
                sb.Append("Id=").Append(Escape(rule.Id)).Append("|");
                string typeName = rule.TypeUnknown && rule.OriginalTypeName != null
                    ? rule.OriginalTypeName : rule.RuleType.ToString();
                sb.Append("Type=").Append(Escape(typeName)).Append("|");
                sb.Append("Name=").Append(Escape(rule.Name)).Append("|");
                sb.Append("FolderId=").Append(Escape(rule.FolderId)).Append("|");
                sb.Append("Priority=").Append(rule.Priority.ToString()).Append("|");
                sb.Append("Enabled=").Append(rule.IsEnabled ? "1" : "0").Append("|");
                sb.Append("Polarity=").Append(rule.Polarity.ToString()).Append("|");
                sb.Append("Usage=").Append(rule.Usage.ToString()).Append("|");
                sb.Append("Composite=").Append(rule.IsComposite ? "1" : "0").Append("|");
                sb.Append("CompOp=").Append(rule.CompositeOp.ToString()).Append("|");
                sb.Append("Selector=").Append(rule.StudentSelector.ToString()).Append("|");
                sb.Append("SelValue=").Append(Escape(rule.StudentSelectorValue)).Append("|");
                sb.Append("SeatRange=").Append(rule.SeatRange.ToString()).Append("|");
                sb.Append("SeatRangeValue=").Append(Escape(rule.SeatRangeValue)).Append("|");
                sb.Append("PairAll=").Append(rule.PairAllRequired ? "1" : "0").Append("|");
                sb.Append("Students=").Append(JoinIds(rule.StudentIds)).Append("|");
                sb.Append("Children=").Append(JoinIds(rule.ChildRuleIds)).Append("|");
                // 键值已各自转义，分隔符 ; 与 = 必须保持原样，读取端才能正确切分。
                sb.Append("Params=").Append(paramsText.ToString()).Append("|");
                sb.Append("Description=").Append(Escape(rule.Description));
                sb.AppendLine();
            }
        }

        private static void WriteRuleFolders(StringBuilder sb, ClassGroup cls)
        {
            if (cls.RuleFolders == null || cls.RuleFolders.Count == 0) return;
            sb.AppendLine();
            sb.AppendLine("[RuleFolders]");
            foreach (RuleFolder folder in cls.RuleFolders)
            {
                if (folder == null || string.IsNullOrEmpty(folder.Id)) continue;
                sb.Append("Folder=");
                sb.Append("Id=").Append(Escape(folder.Id)).Append("|");
                sb.Append("Name=").Append(Escape(folder.Name)).Append("|");
                sb.Append("Parent=").Append(Escape(folder.ParentId));
                sb.AppendLine();
            }
        }

        /// <summary>
        /// 估算序列化文本的字符容量，供 StringBuilder 一次分配，避免大班级多快照保存时多次扩容拷贝。
        /// 仅作容量提示：估算偏小会自动扩容，不影响输出格式。
        /// </summary>
        private static int EstimateSerializedCapacity(ClassGroup cls)
        {
            long estimate = 4096;
            int studentCount = cls.Students?.Count ?? 0;
            estimate += studentCount * 96L;
            if (cls.Classroom != null)
                estimate += (long)Math.Max(0, cls.Classroom.Rows)
                    * Math.Max(0, cls.Classroom.Columns) * 24L;
            estimate += (cls.Rules?.Count ?? 0) * 320L;
            estimate += (cls.RuleFolders?.Count ?? 0) * 128L;
            if (cls.Snapshots != null)
            {
                foreach (SeatingSnapshot snap in cls.Snapshots)
                {
                    if (snap == null) continue;
                    string snapId = snap.Id ?? "";
                    int assignmentCount = snap.Assignments?.Count ?? 0;
                    estimate += 512L + assignmentCount * (snapId.Length + 26L);
                }
            }
            const long MaxEstimate = 16L * 1024 * 1024;
            if (estimate > MaxEstimate) estimate = MaxEstimate;
            return (int)Math.Max(4096, estimate);
        }

        private static void WriteSnapshots(StringBuilder sb, ClassGroup cls)
        {
            if (cls.Snapshots == null) return;
            sb.AppendLine();
            sb.AppendLine("[Snapshots]");
            foreach (SeatingSnapshot snap in cls.Snapshots)
            {
                if (snap == null) continue;
                string escapedSnapId = Escape(snap.Id);
                sb.Append("Snapshot=");
                sb.Append("Id=").Append(escapedSnapId).Append("|");
                sb.Append("Name=").Append(Escape(snap.Name)).Append("|");
                sb.Append("Time=").Append(FmtTime(snap.CreateTime)).Append("|");
                sb.Append("Type=").Append(snap.Type.ToString()).Append("|");
                sb.Append("Score=").Append(snap.TotalScore).Append("|");
                sb.Append("HardSat=").Append(snap.HardSatisfied).Append("|");
                sb.Append("HardTotal=").Append(snap.HardTotal).Append("|");
                sb.Append("SoftSat=").Append(snap.SoftSatisfied).Append("|");
                sb.Append("SoftTotal=").Append(snap.SoftTotal).Append("|");
                sb.Append("Desc=").Append(Escape(snap.Description)).Append("|");
                sb.Append("Rows=").Append(snap.Rows).Append("|");
                sb.Append("Columns=").Append(snap.Columns).Append("|");
                sb.Append("Direction=").Append(snap.Direction.ToString()).Append("|");
                sb.Append("PodiumWidth=").Append(snap.PodiumWidth).Append("|");
                sb.Append("HasDeskmates=").Append(snap.HasDeskmates ? "True" : "False").Append("|");
                sb.Append("StudentsPerDesk=").Append(snap.StudentsPerDesk).Append("|");
                // 编码结果内部用 | 分隔小组，必须整体转义，否则会被快照字段分隔符截断。
                // “-”是 null（旧快照未记录）的专用标记：空串表示“已记录但没有分组/所有座位启用”，
                // 两者语义不同，不能混写，否则旧快照恢复时会重置同桌分组或重新启用已停用座位。
                sb.Append("DeskmateGroups=").Append(snap.DeskmateGroups == null
                    ? "-" : Escape(EncodeDeskmateGroups(snap.DeskmateGroups))).Append("|");
                sb.Append("InactiveSeats=").Append(snap.InactiveSeats == null
                    ? "-" : string.Join(",", snap.InactiveSeats.Select(v => v.ToString())));
                sb.AppendLine();

                if (snap.Assignments != null)
                {
                    foreach (StudentSeatPair pair in snap.Assignments)
                    {
                        if (pair == null) continue;
                        sb.Append("SnapshotSeat=");
                        sb.Append(escapedSnapId).Append("|");
                        sb.Append(Escape(pair.StudentId)).Append("|");
                        sb.Append(pair.Row).Append("|");
                        sb.Append(pair.Column);
                        sb.AppendLine();
                    }
                }
            }
        }

        #endregion

        #region 读取

        /// <summary>
        /// 读取文本格式的班级文件。失败时抛出 ClassFileException（带中文原因）。
        /// </summary>
        public static ClassGroup Load(string filePath)
        {
            if (!File.Exists(filePath))
                throw new ClassFileException("文件不存在：" + filePath);

            try
            {
                // 一次打开完成“文件头判定 + 全文读取”：判定顺序与原来完全一致，
                // 只是不再为同一份文件重复打开句柄、重复 stat 大小。
                using FileStream stream = new(filePath, FileMode.Open, FileAccess.Read);
                string headText = DecodeHead(ReadHead(stream, 64));
                if (headText.Length == 0)
                {
                    long length = 0;
                    try { length = stream.Length; }
                    catch (Exception) { }
                    throw new ClassFileException(length == 0
                        ? "文件为空（0 字节），无法打开。请确认文件是否在保存过程中被中断，或从备份/自动保存恢复。"
                        : "文件为空或只包含空白内容，无法识别为班级文件。请确认文件完整，或从备份/自动保存恢复。");
                }
                if (!headText.StartsWith(Header, StringComparison.Ordinal))
                    throw new ClassFileException(
                        "无法识别该 .seat 文件：文件头不是“" + Header + "”。\n"
                        + "可能原因：文件不是本程序生成的、文件已损坏，或是旧版二进制格式。\n"
                        + "旧版二进制文件请用对应旧版本程序另存为文本格式后再打开。");

                return ParseText(ReadTextFile(stream, filePath));
            }
            catch (ClassFileException)
            {
                throw;
            }
            catch (Exception ex) when (IsFileAccessException(ex))
            {
                throw new ClassFileException(DescribeFileError(ex, "读取", filePath), ex);
            }
        }

        private static byte[] ReadHead(FileStream stream, int count)
        {
            byte[] buffer = new byte[(int)Math.Min(count, stream.Length)];
            stream.ReadExactly(buffer);
            return buffer;
        }

        private static string DecodeHead(byte[] bytes)
        {
            // 记事本“Unicode”另存会产生 UTF-16 BOM；必须先按 UTF-16 解码，
            // 否则文件头会被当成 C\0L\0... 而无法识别。
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2)
                    .Trim(new char[] { '\0', '\r', '\n', ' ', '\t' });
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2)
                    .Trim(new char[] { '\0', '\r', '\n', ' ', '\t' });

            int start = 0;
            // 跳过 UTF-8 BOM
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF) start = 3;
            StringBuilder sb = new();
            for (int i = start; i < bytes.Length; i++)
            {
                byte b = bytes[i];
                if (b < 9 || (b > 13 && b < 32) || b == 0) break;
                sb.Append((char)b);
            }
            return sb.ToString().Trim();
        }

        /// <summary>
        /// 读取文本文件：有 BOM 按 BOM；无 BOM 必须是合法的 UTF-8。
        /// 复用载入已经打开的流，避免同一文件二次打开与额外 stat。
        /// </summary>
        private static string ReadTextFile(FileStream stream, string path)
        {
            const long MaxTextFileBytes = 64L * 1024 * 1024;
            long length = stream.Length;
            if (length > MaxTextFileBytes)
                throw new ClassFileException("文件过大（超过 64 MB），已停止读取。请确认这是班级文件，而不是其它大文件。");

            stream.Seek(0, SeekOrigin.Begin);
            byte[] bytes = new byte[(int)length];
            stream.ReadExactly(bytes);
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
                return Encoding.Unicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
                return Encoding.BigEndianUnicode.GetString(bytes, 2, bytes.Length - 2);
            if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
                return Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
            try
            {
                return new UTF8Encoding(false, true).GetString(bytes);
            }
            catch (DecoderFallbackException)
            {
                throw new ClassFileException(
                    "文件不是有效的 UTF-8 文本。请用记事本以 UTF-8 编码重新保存后再打开。");
            }
        }

        private static ClassGroup ParseText(string text)
        {
            // 本程序写出的 .seat 只用 \n；含 \r 时才需要归一化，避免对整份文本做两次全量拷贝。
            string[] lines = text.IndexOf('\r') < 0
                ? text.Split('\n')
                : text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            Classroom room = null;
            string section = "";

            ClassGroup cls = new()
            {
                Students = [],
                Rules = [],
                Snapshots = []
            };

            SeatingSnapshot currentSnapshot = null;
            Student currentStudent = null;
            List<string[]> seatLines = [];
            cls.LoadWarnings = [];
            bool sawEnd = false;
            int endLineIndex = -1;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line == null) continue;
                string trim = line.Trim();
                if (trim.Length == 0) continue;
                if (trim.StartsWith(";") || trim.StartsWith("#")) continue;
                if (trim == Header || trim.StartsWith("CLSSEAT")) continue;

                if (trim == "[End]")
                {
                    sawEnd = true;
                    endLineIndex = i;
                    break;
                }

                if (trim.StartsWith("[") && trim.EndsWith("]"))
                {
                    section = trim[1..^1].Trim();
                    if (section == "Classroom" && cls.Classroom == null) cls.Classroom = new Classroom();
                    if (section == "Classroom") room = cls.Classroom;
                    continue;
                }

                if (section == "Class")
                {
                    if (!SplitPair(trim, out string key, out string val)) continue;
                    switch (key)
                    {
                        case "Id": cls.Id = Unescape(val) ?? cls.Id; break;
                        case "Name": cls.Name = Unescape(val) ?? cls.Name; break;
                        case "Grade": cls.Grade = Unescape(val) ?? cls.Grade; break;
                        case "Notes": cls.Notes = Unescape(val) ?? cls.Notes; break;
                        case "CreateTime": cls.CreateTime = PTime(val, cls.CreateTime); break;
                        case "LastModifyTime": cls.LastModifyTime = PTime(val, cls.LastModifyTime); break;
                        case "CurrentSnapshotIndex": cls.CurrentSnapshotIndex = PInt(val, -1); break;
                    }
                }
                else if (section == "ClassSettings")
                {
                    if (!SplitPair(trim, out string settingKey, out string settingVal)
                        || settingKey != "Setting")
                    {
                        if (trim.StartsWith("Setting", StringComparison.Ordinal))
                            cls.LoadWarnings.Add("发现格式不完整的班级设置记录，已忽略。");
                        continue;
                    }
                    string[] settingParts = settingVal.Split('|');
                    if (settingParts.Length < 2)
                    {
                        cls.LoadWarnings.Add("发现格式不完整的班级设置记录，已忽略。");
                        continue;
                    }
                    string key = Unescape(settingParts[0]);
                    if (!string.IsNullOrEmpty(key)) cls.SetSetting(key, Unescape(settingParts[1]));
                }
                else if (section == "Classroom")
                {
                    if (!SplitPair(trim, out string key, out string val)) continue;
                    if (room == null) { room = new Classroom(); cls.Classroom = room; }
                    switch (key)
                    {
                        case "Name": room.Name = Unescape(val) ?? room.Name; break;
                        case "Rows": room.Rows = PInt(val, room.Rows); break;
                        case "Columns": room.Columns = PInt(val, room.Columns); break;
                        case "Direction":
                            room.Direction = PEnumWithWarning(room.Direction, val, "教室方向", cls.LoadWarnings);
                            break;
                        case "PodiumWidth": room.PodiumWidth = PInt(val, room.PodiumWidth); break;
                        case "HasDeskmates":
                            room.HasDeskmates = PBoolWithWarning(val, true, "教室同桌标记", cls.LoadWarnings);
                            break;
                        case "StudentsPerDesk":
                        {
                            int desk = PInt(val, 2);
                            if (desk < 1 || desk > 6)
                                cls.LoadWarnings.Add("教室每桌人数超出支持范围，已调整到 1～6。");
                            room.StudentsPerDesk = desk;
                            break;
                        }
                        case "DeskmateGroups": room.DeskmateGroups = ParseDeskmateGroups(Unescape(val)); break;
                        case "Seat": seatLines.Add(SplitSeatLine(val)); break;
                    }
                }
                else if (section == "Students")
                {
                    if (trim.StartsWith("StudentProp="))
                    {
                        // 值内部可能转义出可打印的 |（%7C 只在切分后还原），限制为 3 段。
                        string[] pp = trim["StudentProp=".Length..].Split(new char[] { '|' }, 3);
                        if (pp.Length < 3)
                        {
                            cls.LoadWarnings.Add("发现格式不完整的学生自定义属性记录，已忽略。");
                            continue;
                        }
                        if (pp.Length >= 3)
                        {
                            string ownerId = Unescape(pp[0]).Trim();
                            string propKey = Unescape(pp[1]);
                            if (propKey.Length > 0)
                            {
                                Student owner = currentStudent != null && currentStudent.Id == ownerId
                                    ? currentStudent : null;
                                if (owner == null)
                                {
                                    foreach (Student candidate in cls.Students)
                                    {
                                        if (candidate == null || candidate.Id != ownerId) continue;
                                        owner = candidate;
                                        break;
                                    }
                                }
                                if (owner != null)
                                {
                                    owner.CustomProperties ??= [];
                                    owner.CustomProperties[propKey] = Unescape(pp[2]);
                                }
                                else
                                {
                                    cls.LoadWarnings.Add("自定义属性“" + propKey + "”引用了不存在的学生（"
                                        + ownerId + "），已忽略。");
                                }
                            }
                        }
                        continue;
                    }
                    if (!SplitPair(trim, out string key, out string val)) continue;
                    if (key != "Student") continue;
                    Student s = ParseStudent(val, cls.LoadWarnings);
                    currentStudent = s;
                    if (s != null) cls.Students.Add(s);
                    else cls.LoadWarnings.Add("发现格式不完整的学生记录（字段不足），已忽略。");
                }
                else if (section == "Rules")
                {
                    if (!SplitPair(trim, out string key, out string val)) continue;
                    if (key != "Rule") continue;
                    SeatingRule r = ParseRule(val, cls.LoadWarnings);
                    if (r != null) cls.Rules.Add(r);
                }
                else if (section == "RuleFolders")
                {
                    if (!SplitPair(trim, out string key, out string val)) continue;
                    if (key != "Folder") continue;
                    string[] parts = val.Split('|');
                    Dictionary<string, string> map = [];
                    foreach (string part in parts)
                    {
                        int idx = part.IndexOf('=');
                        if (idx <= 0) continue;
                        map[part[..idx].Trim()] = Unescape(part[(idx + 1)..]).Trim();
                    }
                    string id = Get(map, "Id", "");
                    // 缺 ID 的规则架也保留，由 NormalizeRuleFolders 统一分配 ID 并给出载入警告。
                    cls.RuleFolders.Add(new RuleFolder
                    {
                        Id = id,
                        Name = Get(map, "Name", "未命名规则架"),
                        ParentId = Get(map, "Parent", "")
                    });
                }
                else if (section == "Snapshots")
                {
                    if (trim.StartsWith("SnapshotSeat="))
                    {
                        // 先按未转义的 | 切分，再逐个反转义；
                        // 否则 ID/姓名中的 %7C 会在切分前变回 |，导致字段错位。
                        // 每行 Split 会额外分配 1 个数组 + 4 个子串（大班级 20 万行即上百 MB）；
                        // 这里按下标扫描前 4 段，只有含 % 转义或非纯整数字段才退回原来的字符串路径，
                        // 段数判定、字段边界（第 4 段仍在下一个 | 结束）与裁剪口径保持不变。
                        if (TrySplitSeatFields(trim.AsSpan("SnapshotSeat=".Length),
                                out ReadOnlySpan<char> seatIdField, out ReadOnlySpan<char> seatStudentField,
                                out ReadOnlySpan<char> seatRowField, out ReadOnlySpan<char> seatColumnField))
                        {
                            // 归属判定与原实现同口径：先与当前快照比对，命中即不必构造 snapId 字符串。
                            bool sameAsCurrent = currentSnapshot != null
                                && UnescapeEqualsTrimmed(currentSnapshot.Id, seatIdField);
                            string snapId = sameAsCurrent ? currentSnapshot.Id
                                : Unescape(seatIdField.ToString()).Trim();
                            SeatingSnapshot snap = sameAsCurrent ? currentSnapshot : FindSnapshot(cls, snapId);
                            if (snap == null && cls.LoadWarnings != null)
                                cls.LoadWarnings.Add("快照座位记录引用了不存在的快照（" + snapId + "），已忽略。");
                            snap?.Assignments.Add(new StudentSeatPair
                                {
                                    StudentId = Unescape(seatStudentField.ToString()),
                                    Row = PIntSpan(seatRowField, -1),
                                    Column = PIntSpan(seatColumnField, -1)
                                });
                        }
                        else
                        {
                            cls.LoadWarnings.Add("发现格式不完整的快照座位记录（字段不足），已忽略。");
                        }
                        continue;
                    }

                    if (!SplitPair(trim, out string k2, out string v2)) continue;
                    if (k2 != "Snapshot") continue;
                    SeatingSnapshot s2 = ParseSnapshot(v2, cls.LoadWarnings);
                    currentSnapshot = s2;
                    if (s2 != null) cls.Snapshots.Add(s2);
                }
            }

            if (!sawEnd)
            {
                throw new ClassFileException("文件不完整：缺少 [End] 结束标记，可能是在保存过程中被中断或复制不完整。\n"
                    + "已读取到第 " + lines.Length + " 行。建议用“自动保存”恢复，或从备份中重新打开该文件。");
            }

            for (int i = endLineIndex + 1; i < lines.Length; i++)
            {
                string extra = lines[i] == null ? "" : lines[i].Trim();
                if (extra.Length == 0 || extra.StartsWith(";") || extra.StartsWith("#")) continue;
                cls.LoadWarnings.Add("文件中 [End] 之后还有内容，已忽略（第 " + (i + 1) + " 行）。");
                break;
            }

            Normalize(cls, seatLines);
            return cls;
        }

        /// <summary>
        /// 就地切分座位记录的 4 个字段（快照 ID、学生 ID、行、列），等价于
        /// body.Split('|') 且至少 4 段；返回 false 即原来的字段不足。第 4 段与 Split 一致，
        /// 遇到第 4 个分隔符即结束，之后的字段与原实现一样被忽略。
        /// </summary>
        internal static bool TrySplitSeatFields(ReadOnlySpan<char> body, out ReadOnlySpan<char> snapshotId,
            out ReadOnlySpan<char> studentId, out ReadOnlySpan<char> row, out ReadOnlySpan<char> column)
        {
            snapshotId = studentId = row = column = ReadOnlySpan<char>.Empty;
            int first = body.IndexOf('|');
            if (first < 0) return false;
            ReadOnlySpan<char> tail = body[(first + 1)..];
            int secondRel = tail.IndexOf('|');
            if (secondRel < 0) return false;
            int second = first + 1 + secondRel;
            tail = tail[(secondRel + 1)..];
            int thirdRel = tail.IndexOf('|');
            if (thirdRel < 0) return false;
            int third = second + 1 + thirdRel;
            tail = tail[(thirdRel + 1)..];
            int fourthRel = tail.IndexOf('|');
            snapshotId = body[..first];
            studentId = body[(first + 1)..second];
            row = body[(second + 1)..third];
            column = fourthRel < 0 ? tail : tail[..fourthRel];
            return true;
        }

        /// <summary>等价于 Unescape(raw).Trim() == value，常见（无 % 转义）情况不分配子串。</summary>
        internal static bool UnescapeEqualsTrimmed(string value, ReadOnlySpan<char> raw)
        {
            if (value == null) return false;
            if (raw.IndexOf('%') < 0) return raw.Trim().SequenceEqual(value.AsSpan());
            return Unescape(raw.ToString()).Trim() == value;
        }

        /// <summary>等价于 PInt(raw.ToString(), fallback)，纯整数字段不分配子串，其余走原路径。</summary>
        internal static int PIntSpan(ReadOnlySpan<char> raw, int fallback)
        {
            ReadOnlySpan<char> text = raw.Trim();
            int start = text.Length > 0 && (text[0] == '+' || text[0] == '-') ? 1 : 0;
            if (text.Length <= start || text.Length - start > 9) return PInt(raw.ToString(), fallback);
            for (int i = start; i < text.Length; i++)
                if ((uint)(text[i] - '0') > 9u) return PInt(raw.ToString(), fallback);
            int value = 0;
            for (int i = start; i < text.Length; i++) value = value * 10 + (text[i] - '0');
            return text[0] == '-' ? -value : value;
        }

        private static SeatingSnapshot FindSnapshot(ClassGroup cls, string id)
        {
            foreach (SeatingSnapshot s in cls.Snapshots)
                if (s.Id == id) return s;
            return null;
        }

        private static Student ParseStudent(string payload, List<string> warnings)
        {
            string[] p = payload.Split('|');
            if (p.Length < 2) return null;
            Student s = new();
            s.Id = U(p, 0, "");
            s.Name = U(p, 1, "");
            s.Gender = PEnumWithWarning(Gender.Male, U(p, 2, "Male"),
                "学生“" + s.Name + "”的性别", warnings);
            s.Height = PInt(U(p, 3, "160"), 160);
            // 字段存在且为空 = 未填写（NaN）；字段整体缺失视为旧文件，沿用旧默认值。
            string visionText = U(p, 4, null);
            s.Vision = visionText == null
                ? VisionHelper.DefaultValue
                : (visionText.Length == 0 ? double.NaN : VisionHelper.Parse(visionText, double.NaN));
            s.StudentNumber = U(p, 5, "");
            s.Group = U(p, 6, "");
            s.IsLeader = PBoolWithWarning(U(p, 7, "0"), false,
                "学生“" + s.Name + "”的班干部标记", warnings);
            s.Grade = PInt(U(p, 8, "80"), 80);
            s.Notes = U(p, 9, "");
            // 缺 ID 时保留空值，由 Normalize 统一分配并给出载入警告。
            return s;
        }

        private static SeatingRule ParseRule(string payload, List<string> warnings)
        {
            // 规则整体是 Id=..|Type=.. 形式；但描述里可能含 |（已转义），这里按未转义的 | 切分
            string[] parts = payload.Split('|');
            Dictionary<string, string> map = [];
            string rawParams = null;
            string rawStudents = null;
            string rawChildren = null;
            foreach (string part in parts)
            {
                int idx = part.IndexOf('=');
                if (idx <= 0) continue;
                string key = part[..idx].Trim();
                string rawValue = part[(idx + 1)..];
                map[key] = Unescape(rawValue);
                // Params/Students/Children 需要保留转义形态：内部含分隔符（; = ,）时先切分再逐项反转义。
                if (key == "Params") rawParams = rawValue;
                else if (key == "Students") rawStudents = rawValue;
                else if (key == "Children") rawChildren = rawValue;
            }

            SeatingRule rule = new()
            {
                // 缺 ID 时保留空值，由 Normalize 统一分配并给出载入警告。
                Id = Get(map, "Id", "")
            };
            string originalTypeName = Get(map, "Type", "Custom");
            string typeText = originalTypeName.Trim();
            // 旧版“同一张桌子”既可能保存为名称，也可能保存为已移除的枚举编号 37。
            bool legacyDeskmateAlias = string.Equals(typeText, "LeftRightSameDesk", StringComparison.OrdinalIgnoreCase)
                || typeText == "37";
            RuleType parsedType = RuleType.Custom;
            bool knownType = legacyDeskmateAlias
                || (Enum.TryParse<RuleType>(typeText, true, out parsedType)
                    && Enum.IsDefined(typeof(RuleType), parsedType));
            if (legacyDeskmateAlias) parsedType = RuleType.DeskmatePair;
            rule.RuleType = knownType ? parsedType : RuleType.Custom;
            rule.TypeUnknown = !knownType;
            rule.OriginalTypeName = knownType ? null : originalTypeName;
            rule.Name = Get(map, "Name", RuleCatalog.Get(rule.RuleType) != null
                ? RuleCatalog.Get(rule.RuleType).Name : rule.RuleType.ToString());
            rule.FolderId = Get(map, "FolderId", "");
            string ruleLabel = "规则“" + (rule.Name ?? "") + "”的";
            rule.Priority = PEnumWithWarning(RulePriority.Medium, Get(map, "Priority", "Medium"),
                ruleLabel + "优先级", warnings);
            rule.IsEnabled = PBoolWithWarning(Get(map, "Enabled", "1"), true,
                ruleLabel + "启用状态", warnings);
            rule.Polarity = PEnumWithWarning(RulePolarity.Positive, Get(map, "Polarity", "Positive"),
                ruleLabel + "方向", warnings);
            rule.Usage = PEnumWithWarning(RuleUsage.Standalone, Get(map, "Usage", "Standalone"),
                ruleLabel + "使用范围", warnings);
            rule.IsComposite = PBoolWithWarning(Get(map, "Composite", "0"), false,
                ruleLabel + "组合标记", warnings);
            rule.CompositeOp = PEnumWithWarning(CompositeOperator.And, Get(map, "CompOp", "And"),
                ruleLabel + "组合运算", warnings);
            rule.StudentSelector = PEnumWithWarning(StudentSelectorType.All, Get(map, "Selector", "All"),
                ruleLabel + "选择器", warnings);
            rule.StudentSelectorValue = Get(map, "SelValue", "");
            rule.SeatRange = PEnumWithWarning(SeatRangeType.BackRows, Get(map, "SeatRange", "BackRows"),
                ruleLabel + "座位范围", warnings);
            rule.SeatRangeValue = Get(map, "SeatRangeValue", "1");
            rule.PairAllRequired = PBoolWithWarning(Get(map, "PairAll", "1"), true,
                ruleLabel + "成对全部标记", warnings);
            rule.Description = Get(map, "Description", "");
            if (rule.TypeUnknown)
            {
                warnings?.Add("规则“" + (rule.Name ?? "") + "”的类型“" + originalTypeName
                    + "”无法识别，已按未知类型保留（不参与评分）。");
            }

            rule.StudentIds = SplitIds(rawStudents ?? "");
            rule.ChildRuleIds = SplitIds(rawChildren ?? "");

            // 参数：先按未转义的 ; 与 = 切分，再对键值各反转义一次，
            // 这样参数值里的 ; 或 = 不会被拆断，也不会被二次解码。
            if (!string.IsNullOrEmpty(rawParams))
            {
                Dictionary<string, string> parsed = ParseParams(rawParams);
                // 早期版本把整段 Params（连同分隔符）整体转义后写出，这里做一次兼容还原。
                if (parsed.Count == 0) parsed = ParseParams(Unescape(rawParams));
                foreach (KeyValuePair<string, string> kv in parsed)
                    rule.SetParam(kv.Key, kv.Value);
            }

            if (rule.IsComposite || IsCompositeType(rule.RuleType)) rule.IsComposite = true;
            ApplyLegacyRuleParameters(rule, map);
            RuleDefaults.Apply(rule);
            return rule;
        }

        /// <summary>
        /// 旧文件把排数、距离、目标座位和历史次数保存在独立字段中。
        /// 这里只在对应命名参数缺失时补值，保证新参数始终优先。
        /// </summary>
        private static void ApplyLegacyRuleParameters(SeatingRule rule, Dictionary<string, string> map)
        {
            string numericText = GetLegacyParameterValue(rule, map, "Numeric");
            bool hasLegacyNumeric = int.TryParse(numericText?.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int numeric);
            // 旧“连续坐最后一排/第一排”规则先合并成通用座位范围规则，
            // 让后续 Numeric/HistoryCount 迁移与默认值补全都按新类型的参数口径处理。
            RuleDefaults.NormalizeLegacyConsecutiveType(rule, hasLegacyNumeric ? numeric : 0);

            if (hasLegacyNumeric)
            {
                string key = GetLegacyNumericParameterKey(rule.RuleType);
                if (key != null && !rule.HasParam(key))
                    rule.SetParam(key, numeric);
            }

            if (rule.RuleType == RuleType.FixedPosition || rule.RuleType == RuleType.NotFixedPosition)
            {
                int row = PInt(GetLegacyParameterValue(rule, map, "TargetRow"), -1);
                int column = PInt(GetLegacyParameterValue(rule, map, "TargetCol"), -1);
                if (row >= 0 && !rule.HasParam(SeatingRule.ParamKeys.Row))
                    rule.SetParam(SeatingRule.ParamKeys.Row, row + 1);
                if (column >= 0 && !rule.HasParam(SeatingRule.ParamKeys.Column))
                    rule.SetParam(SeatingRule.ParamKeys.Column, column + 1);
            }

            int historyCount = PInt(GetLegacyParameterValue(rule, map, "HistoryCount"), 0);
            if (historyCount > 0 && HasCatalogParameter(rule.RuleType, SeatingRule.ParamKeys.Count)
                && !rule.HasParam(SeatingRule.ParamKeys.Count))
                rule.SetParam(SeatingRule.ParamKeys.Count, historyCount);

            string historyAllText = GetLegacyParameterValue(rule, map, "HistoryAll");
            if (TryParseLegacyBool(historyAllText, out bool historyAll)
                && HasCatalogParameter(rule.RuleType, SeatingRule.ParamKeys.All)
                && !rule.HasParam(SeatingRule.ParamKeys.All))
                rule.SetParam(SeatingRule.ParamKeys.All, historyAll);
        }

        private static string GetLegacyParameterValue(SeatingRule rule,
            Dictionary<string, string> map, string key)
        {
            if (rule.Parameters != null && rule.Parameters.TryGetValue(key, out string parameterValue)
                && !string.IsNullOrWhiteSpace(parameterValue)) return parameterValue;
            return Get(map, key, null);
        }

        private static string GetLegacyNumericParameterKey(RuleType type)
        {
            RuleTypeInfo info = RuleCatalog.Get(type);
            if (info == null) return null;
            string[] candidates =
            [
                SeatingRule.ParamKeys.N, SeatingRule.ParamKeys.Distance,
                SeatingRule.ParamKeys.Tiers, SeatingRule.ParamKeys.MaxHeightGap,
                SeatingRule.ParamKeys.MaxDiff, SeatingRule.ParamKeys.MaxRepeat,
                SeatingRule.ParamKeys.Ratio, SeatingRule.ParamKeys.Count
            ];
            foreach (string key in candidates)
                if (info.Params.Exists(spec => spec.Key == key)) return key;
            return null;
        }

        private static bool HasCatalogParameter(RuleType type, string key)
        {
            RuleTypeInfo info = RuleCatalog.Get(type);
            return info != null && info.Params.Exists(spec => spec.Key == key);
        }

        private static bool TryParseLegacyBool(string text, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(text)) return false;
            switch (text.Trim().ToLowerInvariant())
            {
                case "1":
                case "true":
                case "yes":
                case "是":
                    value = true;
                    return true;
                case "0":
                case "false":
                case "no":
                case "否":
                    return true;
                default:
                    return false;
            }
        }

        private static Dictionary<string, string> ParseParams(string text)
        {
            Dictionary<string, string> result = [];
            if (string.IsNullOrEmpty(text)) return result;
            foreach (string pair in text.Split(';'))
            {
                if (pair.Length == 0) continue;
                int eq = pair.IndexOf('=');
                if (eq <= 0) continue;
                string key = Unescape(pair[..eq]).Trim();
                if (key.Length == 0) continue;
                result[key] = Unescape(pair[(eq + 1)..]);
            }
            return result;
        }

        private static bool IsCompositeType(RuleType type)
        {
            return RuleTree.IsCompositeType(type);
        }

        // 列表字段逐项转义后再用逗号连接，使包含逗号的 ID 保存为 %2C 而不破坏分隔。
        private static string JoinIds(List<string> ids)
        {
            if (ids == null || ids.Count == 0) return "";
            StringBuilder sb = new();
            for (int i = 0; i < ids.Count; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(Escape(ids[i]).Replace(",", "%2C"));
            }
            return sb.ToString();
        }

        // 原始转义字段按逗号切分后逐项反转义；%2C 必须在通用反转义前还原为逗号，
        // 否则原本含 "%2C" 字面量的 ID（保存为 %252C）会被误当成逗号。
        private static List<string> SplitIds(string rawEscaped)
        {
            List<string> list = [];
            if (string.IsNullOrEmpty(rawEscaped)) return list;
            foreach (string part in rawEscaped.Split(','))
            {
                string id = Unescape(part.Replace("%2C", ",")).Trim();
                if (id.Length > 0) list.Add(id);
            }
            return list;
        }

        private static SeatingSnapshot ParseSnapshot(string payload, List<string> warnings)
        {
            string[] parts = payload.Split('|');
            Dictionary<string, string> map = [];
            foreach (string part in parts)
            {
                int idx = part.IndexOf('=');
                if (idx <= 0) continue;
                map[part[..idx].Trim()] = Unescape(part[(idx + 1)..]);
            }

            string snapshotName = Get(map, "Name", "");
            string snapshotLabel = "快照“" + (string.IsNullOrEmpty(snapshotName) ? "未命名" : snapshotName) + "”的";
            SeatingSnapshot snap = new()
            {
                // 缺 ID 时保留空值，由 Normalize 统一分配并给出载入警告。
                Id = Get(map, "Id", ""),
                Name = snapshotName,
                CreateTime = PTime(Get(map, "Time", ""), DateTime.Now),
                Type = PEnumWithWarning(SnapshotType.Manual, Get(map, "Type", "Manual"),
                    snapshotLabel + "类型", warnings),
                TotalScore = PInt(Get(map, "Score", "0"), 0),
                HardSatisfied = PInt(Get(map, "HardSat", "0"), 0),
                HardTotal = PInt(Get(map, "HardTotal", "0"), 0),
                SoftSatisfied = PInt(Get(map, "SoftSat", "0"), 0),
                SoftTotal = PInt(Get(map, "SoftTotal", "0"), 0),
                Description = Get(map, "Desc", ""),
                Rows = Math.Max(0, PInt(Get(map, "Rows", "0"), 0)),
                Columns = Math.Max(0, PInt(Get(map, "Columns", "0"), 0)),
                Direction = PEnumWithWarning(ClassroomDirection.North, Get(map, "Direction", "North"),
                    snapshotLabel + "方向", warnings),
                PodiumWidth = Math.Max(0, PInt(Get(map, "PodiumWidth", "0"), 0)),
                HasDeskmates = PBoolWithWarning(Get(map, "HasDeskmates", "True"), true,
                    snapshotLabel + "同桌标记", warnings),
                // 0 表示旧快照未记录每桌人数，恢复时沿用当前教室设置，不能当成 1 人一桌。
                StudentsPerDesk = Math.Max(0, PInt(Get(map, "StudentsPerDesk", "0"), 0)),
                // “-”与字段缺失都表示旧文件未记录（null）；空值才是“记录为无分组/全部启用”。
                DeskmateGroups = !map.ContainsKey("DeskmateGroups") || Get(map, "DeskmateGroups", "") == "-"
                    ? null : ParseDeskmateGroups(Get(map, "DeskmateGroups", "")),
                // 缺少该字段说明是旧文件，保持 null 表示“未记录”；显式空值表示当时所有座位都启用。
                InactiveSeats = !map.ContainsKey("InactiveSeats") || Get(map, "InactiveSeats", "") == "-"
                    ? null : []
            };
            string inactive = Get(map, "InactiveSeats", "-");
            if (snap.InactiveSeats != null && inactive.Length > 0)
            {
                int invalidInactive = 0;
                foreach (string part in inactive.Split(','))
                {
                    string trimmed = part.Trim();
                    if (int.TryParse(trimmed, out int idx) && idx >= 0) snap.InactiveSeats.Add(idx);
                    else if (trimmed.Length > 0) invalidInactive++;
                }
                if (invalidInactive > 0)
                {
                    warnings?.Add("快照“" + (string.IsNullOrEmpty(snapshotName) ? "未命名" : snapshotName)
                        + "”的停用座位记录包含 " + invalidInactive + " 个无效坐标，已忽略。");
                }
            }
            return snap;
        }

        /// <summary>
        /// 座位行：行,列,启用,学生Id,标签。先按逗号切分再逐字段反转义，
        /// 这样标签本身可以包含逗号，也不会被二次反转义。学生 Id 内的逗号写成 %2C，
        /// 必须在通用反转义前还原，避免含逗号或字面 %2C 的 Id 截断字段。
        /// </summary>
        private static string[] SplitSeatLine(string value)
        {
            string[] parts = (value ?? "").Split(',', 5);
            for (int i = 0; i < parts.Length; i++)
                parts[i] = i == 3 ? Unescape(parts[i].Replace("%2C", ",")) : Unescape(parts[i]);
            return parts;
        }

        private static void Normalize(ClassGroup cls, List<string[]> seatLines)
        {
            cls.LoadWarnings ??= [];
            cls.Classroom ??= new Classroom();
            Classroom room = cls.Classroom;
            if (room.Rows < 1 || room.Rows > 60 || room.Columns < 1 || room.Columns > 60)
            {
                cls.LoadWarnings.Add("教室行列数超出支持范围，已调整到 1～60。");
                room.Rows = Math.Min(60, Math.Max(1, room.Rows));
                room.Columns = Math.Min(60, Math.Max(1, room.Columns));
            }
            if (room.StudentsPerDesk < 1 || room.StudentsPerDesk > 6)
            {
                cls.LoadWarnings.Add("教室每桌人数超出支持范围，已调整到 1～6。");
                room.StudentsPerDesk = Math.Min(6, Math.Max(1, room.StudentsPerDesk));
            }
            if (room.PodiumWidth < 0 || room.PodiumWidth > 300)
            {
                cls.LoadWarnings.Add("教室讲台宽度超出支持范围，已调整到 0～300。");
                room.PodiumWidth = Math.Min(300, Math.Max(0, room.PodiumWidth));
            }

            // 旧二进制里已经有座位与就座信息，不能重建覆盖；
            // 只有缺座位数组、或行列数与文件记录不一致时才重建。
            if (room.Seats == null
                || room.Seats.GetLength(0) != room.Rows
                || room.Seats.GetLength(1) != room.Columns)
                room.InitializeSeats();
            bool repairedSeats = false;
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    if (room.Seats[r, c] == null)
                    {
                        room.Seats[r, c] = new Seat(r, c, true);
                        repairedSeats = true;
                    }
                    room.Seats[r, c].Owner = room;
                    room.Seats[r, c].Row = r;
                    room.Seats[r, c].Column = c;
                }
            }
            if (repairedSeats) room.NotifyLayoutChanged();
            room.EnsureDeskmateGroups();

            Dictionary<string, Student> studentMap = [];
            HashSet<string> ambiguousStudentIds = new(StringComparer.Ordinal);
            cls.Students ??= [];
            for (int i = cls.Students.Count - 1; i >= 0; i--)
            {
                if (cls.Students[i] != null) continue;
                cls.Students.RemoveAt(i);
                cls.LoadWarnings.Add("发现空的学生记录，已忽略。");
            }
            foreach (Student s in cls.Students)
            {
                string id = s.Id == null ? "" : s.Id.Trim();
                if (id.Length == 0 || studentMap.ContainsKey(id))
                {
                    string oldId = id;
                    s.Id = Guid.NewGuid().ToString();
                    if (oldId.Length == 0)
                        cls.LoadWarnings.Add("发现缺少 ID 的学生，已自动分配新 ID。");
                    else
                    {
                        ambiguousStudentIds.Add(oldId);
                        cls.LoadWarnings.Add("发现重复的学生 ID（" + oldId + "），已为后出现的“"
                            + (s.Name ?? "") + "”分配新 ID。");
                    }
                }
                else
                {
                    s.Id = id;
                }
                s.CustomProperties ??= [];
                studentMap[s.Id] = s;
            }

            // 座位激活状态与已坐学生。
            if (seatLines != null)
            {
                int ambiguousSeatRefs = 0;
                HashSet<string> ambiguousSeatAssigned = new(StringComparer.Ordinal);
                foreach (string[] parts in seatLines)
                {
                    if (parts == null || parts.Length < 3) continue;
                    int r = PInt(parts[0], -1);
                    int c = PInt(parts[1], -1);
                    if (r < 0 || r >= room.Rows || c < 0 || c >= room.Columns)
                    {
                        cls.LoadWarnings.Add("座位记录超出当前教室范围（第 " + (r + 1) + " 排第 " + (c + 1) + " 列），已忽略。");
                        continue;
                    }
                    Seat seat = room.Seats[r, c];
                    seat.IsActive = PBool(parts[2], true);
                    if (parts.Length >= 4)
                    {
                        string id = (parts[3] ?? "").Trim();
                        seat.Student = null;
                        if (id.Length > 0)
                        {
                            // 文件里重复 ID 的学生已被分配新 ID，旧 ID 的座位记录无法判断原指哪一位，
                            // 不能默认全部绑到第一个同 ID 学生，按冲突清除并警告。
                            if (ambiguousStudentIds.Contains(id))
                            {
                                // 第一个同旧 ID 的座位确定性归首名学生（兼容既有数据），
                                // 其余座位无法唯一归属，不再静默绑到第一人，而是清除并汇总警告。
                                if (ambiguousSeatAssigned.Add(id)
                                    && studentMap.TryGetValue(id, out Student firstOwner))
                                    seat.Student = firstOwner;
                                else
                                    ambiguousSeatRefs++;
                            }
                            else if (studentMap.TryGetValue(id, out Student student)) seat.Student = student;
                            else cls.LoadWarnings.Add("座位记录引用了不存在的学生（" + id + "），已清除该引用。");
                        }
                    }
                    if (parts.Length >= 5) seat.Label = parts[4];
                }
                if (ambiguousSeatRefs > 0)
                {
                    cls.LoadWarnings.Add("有 " + ambiguousSeatRefs
                        + " 条座位记录引用了重复的学生 ID，无法唯一确定归属，已清除相关座位引用。");
                }
            }

            // 统一重联学生对象，并清理悬空引用、停用座位和重复分配；首个座位记录优先。
            HashSet<string> seatedStudentIds = [];
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    Seat seat = room.Seats[r, c];
                    if (seat.Student == null) continue;
                    string id = seat.Student.Id == null ? "" : seat.Student.Id.Trim();
                    if (id.Length == 0 || !studentMap.TryGetValue(id, out Student student))
                    {
                        seat.Student = null;
                        cls.LoadWarnings.Add("第 " + (r + 1) + " 排第 " + (c + 1)
                            + " 列引用了不存在的学生，已清除该引用。");
                        continue;
                    }
                    if (!seat.IsActive)
                    {
                        seat.Student = null;
                        cls.LoadWarnings.Add("第 " + (r + 1) + " 排第 " + (c + 1)
                            + " 列已停用，已清除其中的学生分配。");
                        continue;
                    }
                    if (!seatedStudentIds.Add(id))
                    {
                        seat.Student = null;
                        cls.LoadWarnings.Add("学生“" + (student.Name ?? "") + "”被分配到多个座位，已仅保留首个座位。");
                        continue;
                    }
                    seat.Student = student;
                }
            }

            cls.Rules ??= [];
            for (int i = cls.Rules.Count - 1; i >= 0; i--)
            {
                if (cls.Rules[i] == null)
                {
                    cls.Rules.RemoveAt(i);
                    cls.LoadWarnings.Add("发现空的规则记录，已忽略。");
                }
            }
            // 规则 ID 是组合规则引用和界面定位的键，必须先保证唯一且非空。
            HashSet<string> ruleIds = [];
            foreach (SeatingRule rule in cls.Rules)
            {
                string id = rule.Id == null ? "" : rule.Id.Trim();
                if (id.Length == 0 || ruleIds.Contains(id))
                {
                    string oldId = id;
                    rule.Id = Guid.NewGuid().ToString();
                    if (oldId.Length == 0)
                        cls.LoadWarnings.Add("发现缺少 ID 的规则，已自动分配新 ID。");
                    else
                        cls.LoadWarnings.Add("发现重复的规则 ID（" + oldId + "），已为后出现的规则分配新 ID。");
                }
                else
                {
                    rule.Id = id;
                }
                ruleIds.Add(rule.Id);

                rule.StudentIds ??= [];
                rule.ChildRuleIds ??= [];
                for (int i = rule.ChildRuleIds.Count - 1; i >= 0; i--)
                    if (string.IsNullOrEmpty(rule.ChildRuleIds[i])) rule.ChildRuleIds.RemoveAt(i);
                rule.Parameters ??= [];

                List<string> validStudentIds = [];
                HashSet<string> seenStudentIds = [];
                int invalidStudentRefs = 0;
                int duplicateStudentRefs = 0;
                foreach (string rawId in rule.StudentIds)
                {
                    string studentId = rawId == null ? "" : rawId.Trim();
                    if (studentId.Length == 0 || !studentMap.ContainsKey(studentId))
                    {
                        invalidStudentRefs++;
                        continue;
                    }
                    if (!seenStudentIds.Add(studentId))
                    {
                        duplicateStudentRefs++;
                        continue;
                    }
                    validStudentIds.Add(studentId);
                }
                rule.StudentIds = validStudentIds;
                if (invalidStudentRefs > 0)
                {
                    rule.HasInvalidStudentReferences = true;
                    bool failsClosed = rule.StudentSelector == StudentSelectorType.Individual
                        || rule.StudentSelector == StudentSelectorType.All;
                    string referenceEffect = failsClosed
                        ? "该规则将按未满足处理。"
                        : (rule.StudentSelector == StudentSelectorType.AllExcept
                            ? "无效排除项已忽略。"
                            : "已按当前选择器继续评价。");
                    cls.LoadWarnings.Add("规则“" + (rule.Name ?? rule.RuleType.ToString())
                        + "”包含 " + invalidStudentRefs + " 个无效的学生引用，已清理；" + referenceEffect);
                }
                if (duplicateStudentRefs > 0)
                {
                    cls.LoadWarnings.Add("规则“" + (rule.Name ?? rule.RuleType.ToString())
                        + "”包含 " + duplicateStudentRefs + " 个重复的学生引用，已去重。");
                }

                RuleDefaults.Apply(rule);
            }

            // 组合规则里出现但已删除的子规则 ID 清理；多节点循环引用也必须断开，
            // 否则环内规则互相把对方标成“仅作子规则”，整个环会被顶层评价静默跳过。
            HashSet<string> existingIds = ruleIds;
            foreach (SeatingRule rule in cls.Rules)
            {
                if (!(rule.IsComposite || IsCompositeType(rule.RuleType))) continue;
                List<string> kept = [];
                HashSet<string> seenChildren = [];
                int invalidChildren = 0;
                int duplicateChildren = 0;
                foreach (string rawId in rule.ChildRuleIds)
                {
                    string cid = rawId == null ? "" : rawId.Trim();
                    if (!existingIds.Contains(cid) || cid == rule.Id)
                    {
                        invalidChildren++;
                        continue;
                    }
                    if (!seenChildren.Add(cid))
                    {
                        duplicateChildren++;
                        continue;
                    }
                    kept.Add(cid);
                }
                rule.ChildRuleIds = kept;
                if (invalidChildren > 0)
                {
                    rule.HasInvalidCompositeReferences = true;
                    cls.LoadWarnings.Add("组合规则“" + (rule.Name ?? rule.RuleType.ToString())
                        + "”包含 " + invalidChildren + " 个无效或自引用的子规则，已清理；该规则组将按未满足处理。");
                }
                if (duplicateChildren > 0)
                {
                    cls.LoadWarnings.Add("组合规则“" + (rule.Name ?? rule.RuleType.ToString())
                        + "”包含 " + duplicateChildren + " 个重复的子规则引用，已去重。");
                }
            }
            BreakCompositeCycles(cls);

            Dictionary<string, bool> childFlag = [];
            foreach (SeatingRule rule in cls.Rules)
            {
                if (!(rule.IsComposite || IsCompositeType(rule.RuleType)) || rule.ChildRuleIds == null) continue;
                foreach (string cid in rule.ChildRuleIds)
                    if (!string.IsNullOrEmpty(cid)) childFlag[cid] = true;
            }
            foreach (SeatingRule rule in cls.Rules)
            {
                if (childFlag.ContainsKey(rule.Id) && rule.Usage != RuleUsage.SubRuleOnly)
                    rule.Usage = RuleUsage.SubRuleOnly;
                else if (!childFlag.ContainsKey(rule.Id) && rule.Usage == RuleUsage.SubRuleOnly)
                {
                    // 父规则组已被删除或引用已清理时，孤立子规则恢复独立生效，避免“看不见地失效”。
                    rule.Usage = RuleUsage.Standalone;
                    cls.LoadWarnings.Add("规则“" + (rule.Name ?? rule.RuleType.ToString())
                        + "”标记为仅作子规则，但没有任何规则组引用它，已改为独立生效。");
                }
            }

            NormalizeRuleFolders(cls);

            cls.Snapshots ??= [];
            for (int i = cls.Snapshots.Count - 1; i >= 0; i--)
            {
                if (cls.Snapshots[i] == null)
                {
                    cls.Snapshots.RemoveAt(i);
                    cls.LoadWarnings.Add("发现空的快照记录，已忽略。");
                }
            }
            HashSet<string> snapshotIds = [];
            foreach (SeatingSnapshot snap in cls.Snapshots)
            {
                snap.Assignments ??= [];
                string snapshotId = snap.Id == null ? "" : snap.Id.Trim();
                if (snapshotId.Length == 0 || snapshotIds.Contains(snapshotId))
                {
                    string oldId = snapshotId;
                    snap.Id = Guid.NewGuid().ToString();
                    if (oldId.Length == 0)
                        cls.LoadWarnings.Add("发现缺少 ID 的快照，已自动分配新 ID。");
                    else
                        cls.LoadWarnings.Add("发现重复的快照 ID（" + oldId + "），已为后出现的快照分配新 ID。");
                }
                else
                {
                    snap.Id = snapshotId;
                }
                snapshotIds.Add(snap.Id);

                if (snap.Rows < 0 || snap.Rows > 60 || snap.Columns < 0 || snap.Columns > 60)
                {
                    cls.LoadWarnings.Add("快照“" + (snap.Name ?? "") + "”的布局超出支持范围，已修正。");
                    snap.Rows = Math.Min(60, Math.Max(0, snap.Rows));
                    snap.Columns = Math.Min(60, Math.Max(0, snap.Columns));
                }
                if (snap.StudentsPerDesk > 6)
                {
                    cls.LoadWarnings.Add("快照“" + (snap.Name ?? "") + "”的每桌人数超出支持范围，已修正。");
                    snap.StudentsPerDesk = 6;
                }
                else if (snap.StudentsPerDesk > 0)
                {
                    snap.StudentsPerDesk = Math.Max(1, snap.StudentsPerDesk);
                }
                if (snap.PodiumWidth > 300)
                {
                    cls.LoadWarnings.Add("快照“" + (snap.Name ?? "") + "”的讲台宽度超出支持范围，已修正。");
                    snap.PodiumWidth = 300;
                }
                snap.PodiumWidth = Math.Max(0, snap.PodiumWidth);
                int rows = snap.Rows > 0 ? snap.Rows : room.Rows;
                int columns = snap.Columns > 0 ? snap.Columns : room.Columns;

                if (snap.DeskmateGroups != null)
                {
                    List<List<int>> groups = [];
                    HashSet<int> groupedColumns = [];
                    int invalidGroupColumns = 0;
                    foreach (List<int> group in snap.DeskmateGroups)
                    {
                        if (group == null) continue;
                        List<int> cleanGroup = [];
                        foreach (int column in group)
                        {
                            if (column < 0 || column >= columns || !groupedColumns.Add(column))
                            {
                                invalidGroupColumns++;
                                continue;
                            }
                            cleanGroup.Add(column);
                        }
                        if (cleanGroup.Count > 0) groups.Add(cleanGroup);
                    }
                    if (invalidGroupColumns > 0)
                    {
                        cls.LoadWarnings.Add("快照“" + (snap.Name ?? "") + "”的分组列超出布局范围或重复，已清理 "
                            + invalidGroupColumns + " 项。");
                    }
                    snap.DeskmateGroups = groups;
                }

                HashSet<int> inactiveSeatSet = null;
                if (snap.InactiveSeats != null)
                {
                    List<int> inactive = [];
                    HashSet<int> seenInactive = [];
                    int invalidInactive = 0;
                    foreach (int index in snap.InactiveSeats)
                    {
                        if (index < 0 || index >= rows * columns || !seenInactive.Add(index))
                        {
                            invalidInactive++;
                            continue;
                        }
                        inactive.Add(index);
                    }
                    if (invalidInactive > 0)
                    {
                        cls.LoadWarnings.Add("快照“" + (snap.Name ?? "") + "”的停用座位序号超出布局范围或重复，已清理 "
                            + invalidInactive + " 项。");
                    }
                    snap.InactiveSeats = inactive;
                    inactiveSeatSet = seenInactive;
                }

                List<StudentSeatPair> assignments = [];
                HashSet<string> assignedStudents = [];
                // 座位键用 (row, column) 编码成整数：与 "row:column" 字符串一一对应，但省掉每条快照记录一次字符串拼接。
                HashSet<long> occupiedSeats = [];
                int invalidReferences = 0;
                int outOfRange = 0;
                int inactiveAssignments = 0;
                int duplicateAssignments = 0;
                int ambiguousReferences = 0;
                foreach (StudentSeatPair pair in snap.Assignments)
                {
                    string studentId = pair == null || pair.StudentId == null
                        ? "" : pair.StudentId.Trim();
                    if (pair == null || studentId.Length == 0)
                    {
                        invalidReferences++;
                        continue;
                    }
                    if (ambiguousStudentIds.Contains(studentId))
                    {
                        // 旧 ID 对应多名学生，快照记录无法唯一绑定，忽略而不是错误绑到第一人。
                        ambiguousReferences++;
                        continue;
                    }
                    if (!studentMap.ContainsKey(studentId))
                    {
                        invalidReferences++;
                        continue;
                    }
                    if (pair.Row < 0 || pair.Row >= rows || pair.Column < 0 || pair.Column >= columns)
                    {
                        outOfRange++;
                        continue;
                    }
                    // 快照自己记录了该座位已停用，再恢复学生坐上去会形成“停用座位有人”的坏状态。
                    if (inactiveSeatSet != null
                        && inactiveSeatSet.Contains(pair.Row * columns + pair.Column))
                    {
                        inactiveAssignments++;
                        continue;
                    }
                    long seatKey = ((long)pair.Row << 32) | (uint)pair.Column;
                    if (assignedStudents.Contains(studentId) || occupiedSeats.Contains(seatKey))
                    {
                        duplicateAssignments++;
                        continue;
                    }
                    assignedStudents.Add(studentId);
                    occupiedSeats.Add(seatKey);
                    pair.StudentId = studentId;
                    assignments.Add(pair);
                }
                snap.Assignments = assignments;
                string snapshotName = string.IsNullOrEmpty(snap.Name) ? snap.Id : snap.Name;
                if (invalidReferences > 0)
                    cls.LoadWarnings.Add("快照“" + snapshotName + "”包含 " + invalidReferences
                        + " 条空记录或不存在的学生引用，已忽略。");
                if (outOfRange > 0)
                    cls.LoadWarnings.Add("快照“" + snapshotName + "”包含 " + outOfRange
                        + " 条超出其布局范围的座位记录，已忽略。");
                if (inactiveAssignments > 0)
                    cls.LoadWarnings.Add("快照“" + snapshotName + "”包含 " + inactiveAssignments
                        + " 条落在停用座位上的座位记录，已忽略。");
                if (duplicateAssignments > 0)
                    cls.LoadWarnings.Add("快照“" + snapshotName + "”包含 " + duplicateAssignments
                        + " 条重复学生或重复座位记录，已仅保留首条。");
                if (ambiguousReferences > 0)
                    cls.LoadWarnings.Add("快照“" + snapshotName + "”包含 " + ambiguousReferences
                        + " 条引用重复学生 ID 的座位记录，无法唯一确定归属，已忽略。");
            }

            if (cls.Id == null || cls.Id.Length == 0) cls.Id = Guid.NewGuid().ToString();
            if (string.IsNullOrEmpty(cls.Name)) cls.Name = "未命名班级";
            if (cls.CurrentSnapshotIndex < -1 || cls.CurrentSnapshotIndex >= cls.Snapshots.Count)
                // 索引失效时退回“正在编辑”状态（-1），不能臆断最新快照就是当前布局，
                // 否则历史规则会把一份无关快照当成当前状态而排除掉。
                cls.CurrentSnapshotIndex = -1;
        }

        /// <summary>组合规则图存在多节点环时，断开形成环的边并标记对应规则按未满足处理。</summary>
        private static void BreakCompositeCycles(ClassGroup cls)
        {
            Dictionary<string, SeatingRule> byId = [];
            foreach (SeatingRule rule in cls.Rules)
                if (rule != null && !string.IsNullOrEmpty(rule.Id)) byId[rule.Id] = rule;

            Dictionary<string, int> state = new(StringComparer.Ordinal); // 0 未访问 / 1 遍历中 / 2 已完成
            foreach (SeatingRule start in cls.Rules)
            {
                if (start == null || string.IsNullOrEmpty(start.Id)) continue;
                if (!(start.IsComposite || IsCompositeType(start.RuleType))) continue;
                if (state.TryGetValue(start.Id, out int st) && st != 0) continue;

                List<KeyValuePair<SeatingRule, int>> stack = [];
                state[start.Id] = 1;
                stack.Add(new KeyValuePair<SeatingRule, int>(start, 0));
                while (stack.Count > 0)
                {
                    SeatingRule current = stack[stack.Count - 1].Key;
                    int index = stack[stack.Count - 1].Value;
                    if (current.ChildRuleIds == null || index >= current.ChildRuleIds.Count)
                    {
                        state[current.Id] = 2;
                        stack.RemoveAt(stack.Count - 1);
                        continue;
                    }
                    stack[stack.Count - 1] = new KeyValuePair<SeatingRule, int>(current, index + 1);
                    string childId = current.ChildRuleIds[index];
                    if (string.IsNullOrEmpty(childId) || !byId.TryGetValue(childId, out SeatingRule child))
                        continue;
                    state.TryGetValue(child.Id, out int childState);
                    if (childState == 1)
                    {
                        // child 仍在当前递归路径上：current -> child 是回边，移除它，
                        // 并把当前环路径上的组合规则都标记为引用损坏（失败关闭）。
                        int cycleStart = 0;
                        for (int s = 0; s < stack.Count; s++)
                            if (stack[s].Key.Id == child.Id) { cycleStart = s; break; }
                        for (int s = cycleStart; s < stack.Count; s++)
                            stack[s].Key.HasInvalidCompositeReferences = true;
                        current.HasInvalidCompositeReferences = true;
                        current.ChildRuleIds.RemoveAt(index);
                        cls.LoadWarnings.Add("组合规则“" + (current.Name ?? current.RuleType.ToString())
                            + "”存在循环引用（“" + (child.Name ?? child.RuleType.ToString())
                            + "”），已断开该引用；相关规则组将按未满足处理。");
                        stack[stack.Count - 1] = new KeyValuePair<SeatingRule, int>(current, index);
                        continue;
                    }
                    if (childState == 0 && (child.IsComposite || IsCompositeType(child.RuleType)))
                    {
                        state[child.Id] = 1;
                        stack.Add(new KeyValuePair<SeatingRule, int>(child, 0));
                    }
                }
            }
        }

        /// <summary>清洗规则架：唯一 ID、缺失/自引用父级、父子循环引用均规范化，避免界面递归溢出。</summary>
        private static void NormalizeRuleFolders(ClassGroup cls)
        {
            cls.RuleFolders ??= [];
            for (int i = cls.RuleFolders.Count - 1; i >= 0; i--)
            {
                if (cls.RuleFolders[i] == null)
                {
                    cls.RuleFolders.RemoveAt(i);
                    cls.LoadWarnings.Add("发现空的规则架记录，已忽略。");
                }
            }
            HashSet<string> ids = [];
            foreach (RuleFolder folder in cls.RuleFolders)
            {
                string id = (folder.Id ?? "").Trim();
                if (id.Length == 0 || ids.Contains(id))
                {
                    string oldId = id;
                    folder.Id = Guid.NewGuid().ToString("N");
                    cls.LoadWarnings.Add(oldId.Length == 0
                        ? "发现缺少 ID 的规则架，已自动分配新 ID。"
                        : "发现重复的规则架 ID（" + oldId + "），已为后出现的规则架分配新 ID。");
                }
                else
                {
                    folder.Id = id;
                }
                ids.Add(folder.Id);
                folder.Name = string.IsNullOrWhiteSpace(folder.Name) ? "未命名规则架" : folder.Name;
                folder.ParentId = (folder.ParentId ?? "").Trim();
            }

            foreach (RuleFolder folder in cls.RuleFolders)
            {
                if (string.IsNullOrEmpty(folder.ParentId)) continue;
                if (folder.ParentId == folder.Id || !ids.Contains(folder.ParentId))
                {
                    cls.LoadWarnings.Add("规则架“" + folder.Name + "”的上级规则架不存在或指向自身，已移到顶层。");
                    folder.ParentId = "";
                }
            }

            Dictionary<string, RuleFolder> map = [];
            foreach (RuleFolder folder in cls.RuleFolders) map[folder.Id] = folder;
            foreach (RuleFolder folder in cls.RuleFolders)
            {
                HashSet<string> path = [];
                RuleFolder current = folder;
                while (current != null && !string.IsNullOrEmpty(current.ParentId))
                {
                    if (!path.Add(current.Id)) break;
                    if (!map.TryGetValue(current.ParentId, out RuleFolder parent)) break;
                    if (path.Contains(parent.Id))
                    {
                        current.ParentId = "";
                        cls.LoadWarnings.Add("规则架“" + current.Name + "”存在循环父子关系，已移到顶层。");
                        break;
                    }
                    current = parent;
                }
            }

            // 规则所属规则架必须存在：悬空引用在界面里虽会回退到根目录显示，
            // 但保存/重载会一直携带脏引用，这里统一清理并提示。
            foreach (SeatingRule rule in cls.Rules)
            {
                if (rule == null) continue;
                string folderId = (rule.FolderId ?? "").Trim();
                if (folderId.Length == 0)
                {
                    rule.FolderId = "";
                    continue;
                }
                if (!ids.Contains(folderId))
                {
                    cls.LoadWarnings.Add("规则“" + (rule.Name ?? rule.RuleType.ToString())
                        + "”引用的规则架不存在（" + folderId + "），已移到顶层。");
                    rule.FolderId = "";
                }
                else
                {
                    rule.FolderId = folderId;
                }
            }
        }

        #endregion

        #region 小工具

        /// <summary>
        /// 转义：| = ; % 换行
        /// </summary>
        private static string Escape(string text)
        {
            if (text == null) return "";
            bool needsEscape = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == '%' || ch == '|' || ch == '=' || ch == ';' || ch == '\r' || ch == '\n')
                {
                    needsEscape = true;
                    break;
                }
            }
            if (!needsEscape) return text;
            StringBuilder builder = new(text.Length + 8);
            for (int i = 0; i < text.Length; i++)
            {
                switch (text[i])
                {
                    case '%': builder.Append("%25"); break;
                    case '|': builder.Append("%7C"); break;
                    case '=': builder.Append("%3D"); break;
                    case ';': builder.Append("%3B"); break;
                    case '\r': builder.Append("%0D"); break;
                    case '\n': builder.Append("%0A"); break;
                    default: builder.Append(text[i]); break;
                }
            }
            return builder.ToString();
        }

        internal static string Unescape(string text)
        {
            if (text == null) return "";
            // 所有转义序列都以 % 开头：没有 % 就不可能有任何替换，直接返回原串。
            // 快照座位等大记录块每行都要反转义两次，这里省掉的是全量扫描与可能的整串拷贝。
            if (text.IndexOf('%') < 0) return text;
            return text.Replace("%0A", "\n")
                       .Replace("%0D", "\r")
                       .Replace("%3B", ";")
                       .Replace("%3D", "=")
                       .Replace("%7C", "|")
                       .Replace("%25", "%");
        }

        private static bool SplitPair(string line, out string key, out string val)
        {
            key = ""; val = "";
            int idx = line.IndexOf('=');
            if (idx <= 0) return false;
            key = line[..idx].Trim();
            val = line[(idx + 1)..].Trim();
            return true;
        }

        private static string Get(Dictionary<string, string> map, string key, string fallback)
        {
            return map != null && map.TryGetValue(key, out string value) && value != null ? value : fallback;
        }

        private static string U(string[] parts, int index, string fallback)
        {
            if (parts == null || index < 0 || index >= parts.Length) return fallback;
            string v = Unescape(parts[index]);
            return v == null ? fallback : v.Trim();
        }

        private static int PInt(string text, int fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v)) return v;
            if (double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double d))
                return (int)Math.Round(d);
            return fallback;
        }

        private static bool PBool(string text, bool fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            string t = text.Trim().ToLowerInvariant();
            if (t == "1" || t == "true" || t == "yes" || t == "是") return true;
            if (t == "0" || t == "false" || t == "no" || t == "否") return false;
            return fallback;
        }

        private static bool PBoolWithWarning(string text, bool fallback, string label, List<string> warnings)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            string t = text.Trim().ToLowerInvariant();
            if (t == "1" || t == "true" || t == "yes" || t == "是") return true;
            if (t == "0" || t == "false" || t == "no" || t == "否") return false;
            warnings?.Add((string.IsNullOrEmpty(label) ? "布尔值" : label) + "“" + text.Trim()
                + "”无法识别，已使用默认值“" + (fallback ? "是" : "否") + "”。");
            return fallback;
        }

        private static T PEnumWithWarning<T>(T fallback, string text, string label, List<string> warnings)
            where T : struct, Enum
        {
            if (string.IsNullOrWhiteSpace(text)) return fallback;
            string trimmed = text.Trim();
            if (Enum.TryParse(trimmed, true, out T value) && Enum.IsDefined(value))
                return value;
            warnings?.Add((string.IsNullOrEmpty(label) ? "枚举" : label) + "值“" + trimmed
                + "”无法识别，已使用默认值“" + fallback + "”。");
            return fallback;
        }

        private static string FmtTime(DateTime time)
        {
            return time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        }

        private static DateTime PTime(string text, DateTime fallback)
        {
            if (string.IsNullOrEmpty(text)) return fallback;
            if (DateTime.TryParse(text.Trim(), CultureInfo.InvariantCulture,
                DateTimeStyles.None, out DateTime t)) return t;
            return fallback;
        }

        private static string EncodeDeskmateGroups(List<List<int>> groups)
        {
            if (groups == null) return "";
            StringBuilder sb = new();
            foreach (List<int> group in groups)
            {
                if (sb.Length > 0) sb.Append('|');
                if (group != null) sb.Append(string.Join(",", group));
            }
            return sb.ToString();
        }

        private static List<List<int>> ParseDeskmateGroups(string text)
        {
            List<List<int>> groups = [];
            if (string.IsNullOrEmpty(text)) return groups;
            foreach (string part in text.Split('|'))
            {
                List<int> group = [];
                foreach (string cs in part.Split(','))
                {
                    if (int.TryParse(cs.Trim(), out int c)) group.Add(c);
                }
                if (group.Count > 0) groups.Add(group);
            }
            return groups;
        }

        #endregion
    }

    /// <summary>
    /// 规则参数默认值补齐：全新规则只保存显式设置过的参数，缺省值在读取时统一补全。
    /// </summary>
    public static class RuleDefaults
    {
        public static void Apply(SeatingRule rule)
        {
            if (rule == null) return;
            rule.Parameters ??= [];
            rule.StudentIds ??= [];
            rule.ChildRuleIds ??= [];

            NormalizeLegacyDoubleNegative(rule);
            NormalizeLegacyConsecutiveType(rule);
            NormalizeLegacyAlias(rule);
            NormalizeLegacyFrontBackType(rule);
            // 目录是默认值的唯一来源，避免读取、新建和语义签名各自维护一份默认值。
            rule.ApplyCatalogDefaults();
        }

        /// <summary>
        /// 把旧文件里“直接存反向别名”的规则统一规范为“正向动作 + 禁止出现”：
        /// 例如 NotSameCornerAsPrev/NotInSeatRange 等只保留读取兼容，加载后统一由
        /// 正向 RuleType + Polarity.Negative 表达，GetEffectiveType/判定/语义签名与原规则一致。
        /// 旧版双重反向别名已先由 NormalizeLegacyDoubleNegative 迁移成正向，不会被这里再次改回。
        /// </summary>
        public static void NormalizeLegacyAlias(SeatingRule rule)
        {
            if (rule == null || rule.TypeUnknown) return;
            RuleType? positive = RuleCatalog.GetPositiveEquivalent(rule.RuleType);
            if (positive == null) return;
            rule.RuleType = positive.Value;
            rule.Polarity = RulePolarity.Negative;
        }

        /// <summary>
        /// 旧版“坐在前/后N排”“不能坐在前/后N排”与通用的“坐在座位范围”
        /// （前N排/后N排，方向“禁止出现”即 NotInSeatRange）判定完全一致，
        /// 加载时折叠为 MustInSeatRange（+ Polarity）并保留原 N 为座位范围取值。
        /// </summary>
        public static void NormalizeLegacyFrontBackType(SeatingRule rule)
        {
            if (rule == null) return;
            if (rule.RuleType != RuleType.MustBeFrontRow
                && rule.RuleType != RuleType.MustBeBackRow) return;

            bool front = rule.RuleType == RuleType.MustBeFrontRow;
            int n = ResolveLegacyFrontBackN(rule);
            rule.RuleType = RuleType.MustInSeatRange;
            rule.SeatRange = front ? SeatRangeType.FrontRows : SeatRangeType.BackRows;
            rule.SeatRangeValue = n.ToString(CultureInfo.InvariantCulture);
            rule.Parameters ??= [];
            rule.Parameters.Remove(SeatingRule.ParamKeys.N);
            rule.Parameters.Remove(SeatingRule.ParamKeys.Count);
        }

        // 旧文件若缺省 N，ApplyCatalogDefaults 原本会补目录默认值 2；
        // 非数字值由旧引擎按回退 3 处理，0/负数按旧引擎钳制为 1。
        private static int ResolveLegacyFrontBackN(SeatingRule rule)
        {
            string raw = rule.GetParamString(SeatingRule.ParamKeys.N, "");
            if (string.IsNullOrWhiteSpace(raw)) return 2;
            if (!int.TryParse(raw.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int n)) return 3;
            return n > 0 ? n : 1;
        }

        /// <summary>
        /// 旧版“不能连续N次坐最后一排/第一排”与通用的“座位范围连续次数上限”
        /// （后N排/前N排，N=1）判定完全一致，加载时合并成通用规则，避免目录里
        /// 出现两条语义重复的宽泛规则。旧文件里的命名参数 N 或历史 Count 作为上限保留。
        /// </summary>
        public static void NormalizeLegacyConsecutiveType(SeatingRule rule, int fallbackLimit = 0)
        {
            if (rule == null) return;
            if (rule.RuleType != RuleType.NotBackRowConsecutive
                && rule.RuleType != RuleType.NotFrontRowConsecutive) return;

            // GetParamInt(N) 会触发旧 Count→N 规范化：命名参数 N 优先，其次旧 Count、旧 Numeric 字段。
            int limit = rule.GetParamInt(SeatingRule.ParamKeys.N, 0);
            if (limit <= 0) limit = rule.GetParamInt(SeatingRule.ParamKeys.Count, 0);
            if (limit <= 0) limit = fallbackLimit;
            if (limit <= 0) limit = 2;

            bool front = rule.RuleType == RuleType.NotFrontRowConsecutive;
            rule.RuleType = RuleType.NotConsecutiveInSeatRange;
            rule.SeatRange = front ? SeatRangeType.FrontRows : SeatRangeType.BackRows;
            rule.SeatRangeValue = "1";
            rule.Parameters ??= [];
            rule.Parameters.Remove(SeatingRule.ParamKeys.N);
            rule.Parameters.Remove(SeatingRule.ParamKeys.Count);
            rule.SetParam(SeatingRule.ParamKeys.Count, limit);
        }

        // 旧版目录中这些反向别名曾反向声明 WithPolarity，导致“别名 + 禁止出现”被旧引擎按正向动作执行。
        // 只有这些类型需要迁移；其余别名在旧引擎里本来就按禁止语义执行，不能改写。
        private static readonly HashSet<RuleType> LegacyDoubleNegativeAliases =
        [
            RuleType.NotInSeatRange,
            RuleType.NotFixedPosition,
            RuleType.NotInFrontRows,
            RuleType.NotInBackRows,
            RuleType.NotFrontBackAdjacent,
            RuleType.DistanceAtLeast,
            RuleType.DistanceAtMost,
            RuleType.GenderAvoidMix,
            RuleType.GroupConcentrate,
            RuleType.LeaderAvoidRows,
            RuleType.VisionPriorityReversed
        ];

        /// <summary>
        /// 旧版编辑器保存时会把正向动作写成“反向别名 + 禁止出现”，旧引擎按正向执行。
        /// 升级后必须规范回正向动作，否则这类历史规则会反转成禁止语义。
        /// </summary>
        private static void NormalizeLegacyDoubleNegative(SeatingRule rule)
        {
            if (rule.Polarity != RulePolarity.Negative) return;
            if (!LegacyDoubleNegativeAliases.Contains(rule.RuleType)) return;
            RuleType? positive = RuleCatalog.GetPositiveEquivalent(rule.RuleType);
            if (positive == null) return;
            rule.RuleType = positive.Value;
            rule.Polarity = RulePolarity.Positive;
        }

    }

    /// <summary>已经转换为用户可理解中文说明的文件访问异常。</summary>
    public sealed class FriendlyFileIOException : IOException
    {
        public FriendlyFileIOException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }

    public class ClassFileException : Exception
    {
        public ClassFileException(string message) : base(message)
        {
        }

        public ClassFileException(string message, Exception innerException) : base(message, innerException)
        {
        }
    }
}
