using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 异常退出后的恢复提示文案（纯函数，可被回归测试直接链接）：
    /// 按“实际恢复了什么”给结论，避免自动保存属于别的班级、或本次按磁盘文件打开时
    /// 仍写成“已恢复最近的修改”。
    /// </summary>
    public static class RecoveryNoticeText
    {
        /// <summary>顶部提示条与对话框标题。</summary>
        public const string InfoBarTitle = "检测到上次异常退出";
        public const string DialogTitle = "恢复提示";

        /// <summary>另一个仍在运行的实例持有运行标记时的启动说明。</summary>
        public const string OtherInstanceNote =
            "检测到另一个实例正在运行（多实例转发未生效）。两个窗口会共用同一个自动保存与会话文件，"
            + "后写入的一方会覆盖前者，建议只保留一个窗口。";

        /// <summary>
        /// 依据本次启动的真实处置结果给出提示文本。
        /// preservedOtherAutoSave：自动保存属于其他标签，已转存为恢复副本；
        /// restoredFromAutoSave：本次载入的班级内容确实来自自动保存/会话恢复副本；
        /// hasAutoSave：数据目录里存在自动保存文件。
        /// </summary>
        public static string Build(bool preservedOtherAutoSave, bool restoredFromAutoSave, bool hasAutoSave)
        {
            if (preservedOtherAutoSave)
            {
                return "上次未正常退出。已打开指定的班级文件，之前未保存的自动保存内容已保留在原标签页的"
                    + "恢复副本中，可切换对应标签页继续。";
            }
            if (restoredFromAutoSave && hasAutoSave)
            {
                return "上次未正常退出，已从自动保存文件恢复最近的修改。";
            }
            if (restoredFromAutoSave)
            {
                return "上次未正常退出，已从旧的会话恢复副本恢复上次工作内容（自动保存文件不存在）。";
            }
            if (hasAutoSave)
            {
                return "上次未正常退出。检测到自动保存文件，但本次未从中恢复内容"
                    + "（属于其他班级或不比当前文件更新），已按磁盘文件打开。";
            }
            return "上次未正常退出。自动保存文件不存在，可尝试从自动备份目录恢复。";
        }

        /// <summary>对话框正文：提示文本 + 实际备份目录，便于用户直接打开核对。</summary>
        public static string DialogBody(string message, string backupDir)
        {
            string text = message ?? "";
            if (string.IsNullOrWhiteSpace(backupDir)) return text;
            return text + "\n\n自动备份目录：" + backupDir;
        }
    }
}
