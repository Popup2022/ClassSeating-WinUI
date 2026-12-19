namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// comdlg32 文件对话框扩展错误码（CommDlgExtendedError）到中文说明的唯一映射（纯函数）。
    /// 打开/保存对话框失败时必须能区分“对话框自身出错”与“用户取消”，否则导出失败会被误报成取消；
    /// 错误码取值按微软 CommDlgExtendedError / Cderr.h 文档核对，避免把“文件名无效”误写成“路径无效”。
    /// </summary>
    public static class CommonDialogErrorText
    {
        /// <summary>0 表示用户主动取消，不是错误，返回空串。</summary>
        public static string Describe(int code)
        {
            if (code == 0) return "";
            string message = code switch
            {
                0x0001 => "对话框参数错误（结构体尺寸不符）",
                0x0002 => "对话框初始化失败（系统资源不足）",
                0x0003 => "对话框模板缺失",
                0x0004 => "对话框实例句柄缺失",
                0x0005 => "对话框文字资源加载失败",
                0x0006 => "对话框资源查找失败",
                0x0007 => "对话框资源加载失败",
                0x0008 => "对话框资源锁定失败",
                0x0009 or 0x000A => "内存不足（无法分配或锁定对话框内存）",
                0x000B => "对话框钩子过程缺失",
                0x000C => "对话框窗口消息注册失败",
                // FNERR_*：文件对话框专有
                0x3001 => "对话框子类化失败（内存不足）",
                0x3002 => "所选文件名无效（含系统不允许的字符或路径写法）",
                0x3003 => "文件路径过长，超出对话框限制",
                0xFFFF => "无法创建文件对话框（窗口句柄无效）",
                _ => "未知错误",
            };
            return message + "（代码 0x" + code.ToString("X") + "）";
        }
    }
}
