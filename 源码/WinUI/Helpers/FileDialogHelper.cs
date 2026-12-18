using System;
using System.Runtime.InteropServices;
using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>文件对话框结果：区分“用户取消”与 Win32 错误。</summary>
    public sealed class FileDialogResult
    {
        public bool Ok { get; set; }
        public string Path { get; set; }
        /// <summary>非空表示对话框本身出错（而不是用户取消）。</summary>
        public string Error { get; set; }
        public bool Canceled
        {
            get { return !Ok && string.IsNullOrEmpty(Error); }
        }
    }

    /// <summary>
    /// Win32 通用文件对话框。
    /// WinUI 的 FileOpenPicker 在未打包（unpackaged）应用中受限制，
    /// 这里直接调用 comdlg32，保证在 .NET 11 + WinUI 3 下稳定可用。
    /// </summary>
    public static class FileDialogHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OPENFILENAME
        {
            public int lStructSize;
            public IntPtr hwndOwner;
            public IntPtr hInstance;
            public string lpstrFilter;
            public string lpstrCustomFilter;
            public int nMaxCustFilter;
            public int nFilterIndex;
            public IntPtr lpstrFile;
            public int nMaxFile;
            public string lpstrFileTitle;
            public int nMaxFileTitle;
            public string lpstrInitialDir;
            public string lpstrTitle;
            public int Flags;
            public short nFileOffset;
            public short nFileExtension;
            public string lpstrDefExt;
            public IntPtr lCustData;
            public IntPtr lpfnHook;
            public string lpTemplateName;
            public IntPtr pvReserved;
            public int dwReserved;
            public int flagsEx;
        }

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetOpenFileName(ref OPENFILENAME ofn);

        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool GetSaveFileName(ref OPENFILENAME ofn);

        [DllImport("comdlg32.dll")]
        private static extern int CommDlgExtendedError();

        private const int OFN_OVERWRITEPROMPT = 0x2;
        private const int OFN_HIDEREADONLY = 0x4;
        private const int OFN_NOCHANGEDIR = 0x8;
        private const int OFN_PATHMUSTEXIST = 0x800;
        private const int OFN_FILEMUSTEXIST = 0x1000;
        private const int OFN_EXPLORER = 0x80000;

        private const string Filter = "班级文件 (*.seat)\0*.seat\0所有文件 (*.*)\0*.*\0\0";

        public static FileDialogResult OpenSeatFile(IntPtr owner, string initialDir)
        {
            return Show(owner, initialDir, "", false);
        }

        public static FileDialogResult SaveSeatFile(IntPtr owner, string initialDir, string defaultName)
        {
            return Show(owner, initialDir, defaultName, true);
        }

        /// <summary>打开文本文件（名单导入）。</summary>
        public static FileDialogResult OpenTextFile(IntPtr owner, string initialDir, string filter)
        {
            return Show(owner, initialDir, "", false, filter, "txt");
        }

        /// <summary>导出文本文件（CSV 等）。</summary>
        public static FileDialogResult SaveTextFile(IntPtr owner, string initialDir, string defaultName,
            string filter, string defaultExt, string title = null)
        {
            return Show(owner, initialDir, defaultName, true, filter, defaultExt, title);
        }

        private static FileDialogResult Show(IntPtr owner, string initialDir, string defaultName, bool save)
        {
            return Show(owner, initialDir, defaultName, save, Filter, "seat");
        }

        private static FileDialogResult Show(IntPtr owner, string initialDir, string defaultName, bool save,
            string filter, string defaultExt, string title = null)
        {
            if (string.IsNullOrEmpty(filter)) filter = Filter;
            // lpstrFilter 必须是“描述\0模式\0…\0\0”；兼容调用方用 | 分隔的简写，避免越过缓冲区读取。
            else if (filter.IndexOf('\0') < 0) filter = filter.Replace("|", "\0") + "\0\0";
            const int bufferSize = 4096;
            IntPtr fileBuffer = Marshal.AllocHGlobal(bufferSize * sizeof(char));
            try
            {
                for (int i = 0; i < bufferSize; i++) Marshal.WriteInt16(fileBuffer, i * sizeof(char), 0);
                if (!string.IsNullOrEmpty(defaultName))
                {
                    char[] chars = defaultName.ToCharArray();
                    int count = Math.Min(chars.Length, bufferSize - 1);
                    for (int i = 0; i < count; i++)
                        Marshal.WriteInt16(fileBuffer, i * sizeof(char), (short)chars[i]);
                }

                OPENFILENAME ofn = new()
                {
                    lStructSize = Marshal.SizeOf(typeof(OPENFILENAME)),
                    hwndOwner = owner,
                    lpstrFilter = filter,
                    nFilterIndex = 1,
                    lpstrFile = fileBuffer,
                    nMaxFile = bufferSize,
                    lpstrTitle = !string.IsNullOrEmpty(title)
                        ? title
                        : save
                        ? (string.Equals(defaultExt, "csv", StringComparison.OrdinalIgnoreCase) ? "导出文件"
                            : (string.Equals(defaultExt, "html", StringComparison.OrdinalIgnoreCase) ? "保存座位表网页"
                            : (string.Equals(defaultExt, "png", StringComparison.OrdinalIgnoreCase) ? "导出座位图图片" : "保存班级文件")))
                        : (string.Equals(defaultExt, "txt", StringComparison.OrdinalIgnoreCase) ? "打开名单文件" : "打开班级文件"),
                    lpstrDefExt = string.IsNullOrEmpty(defaultExt) ? "seat" : defaultExt,
                    lpstrInitialDir = initialDir,
                    Flags = OFN_EXPLORER | OFN_NOCHANGEDIR | OFN_PATHMUSTEXIST | OFN_HIDEREADONLY
                        | (save ? OFN_OVERWRITEPROMPT : OFN_FILEMUSTEXIST)
                };

                bool ok = save ? GetSaveFileName(ref ofn) : GetOpenFileName(ref ofn);
                if (!ok)
                {
                    FileDialogResult failed = new();
                    int code = CommDlgExtendedError();
                    // CommDlgExtendedError 为 0 表示用户主动取消，不是错误。
                    if (code != 0) failed.Error = DescribeError(code);
                    return failed;
                }

                string path = Marshal.PtrToStringUni(fileBuffer);
                if (string.IsNullOrEmpty(path))
                {
                    FileDialogResult empty = new()
                    {
                        Error = "对话框未返回文件名"
                    };
                    return empty;
                }
                FileDialogResult result = new()
                {
                    Ok = true,
                    Path = path
                };
                return result;
            }
            finally
            {
                Marshal.FreeHGlobal(fileBuffer);
            }
        }

        private static string DescribeError(int code)
        {
            string message = code switch
            {
                0x0001 => "对话框参数错误",
                0x0002 => "对话框初始化失败",
                0x0009 or 0x000A => "内存不足",
                0x3001 => "对话框子类化失败",
                0x3002 => "文件路径无效",
                0x3003 => "文件名过长",
                _ => "未知错误",
            };
            return message + "（代码 0x" + code.ToString("X") + "）";
        }
    }
}
