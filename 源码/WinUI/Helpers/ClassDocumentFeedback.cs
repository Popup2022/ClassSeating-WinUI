using System.Text;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 班级文件、班级库与标签页生命周期的反馈文案单源（第 59 轮）。
    /// 纯函数：只负责「为什么被挡下、下一步做什么、结果点名了哪个对象」这套说法，
    /// 让工具栏、最近打开、班级库、标签页右键与状态栏对同一件事用同一句话；
    /// 可用性判定本身仍在 <see cref="InteractionPolicy"/> 与 <see cref="ShortcutConsistency"/>，此处不改变口径。
    /// </summary>
    public static class ClassDocumentFeedback
    {
        /// <summary>配置文件写不进去时的兜底原因（过去在四处各写一遍）。</summary>
        public const string ConfigWriteFallback = "无法写入配置文件";

        /// <summary>
        /// 失效条目的统一标签。过去班级库副标题写“文件不存在”，最近打开与状态栏写“文件已不存在”，
        /// 同一个事实两种写法，读屏与培训文档难以对齐。
        /// </summary>
        public const string MissingFileNote = "文件已不存在";

        /// <summary>班级库/最近打开没有选中项时的下一步（与菜单键说明共用“选中”这个动词）。</summary>
        public const string NoFileSelected = "先选中一个班级文件";

        public const string NoFolderSelected = "先在目录列表中选择一项";

        /// <summary>移除目录按钮的两个对象：选中目录，或选中该目录下的班级文件。</summary>
        public static string NoFolderOrFileSelected()
        {
            return NoFolderSelected + "，或" + NoFileSelected + "以按它所在的目录移除";
        }

        /// <summary>点名对象的失效提示。</summary>
        public static string MissingFileStatus(string path)
        {
            return MissingFileNote + "：" + (path ?? "");
        }

        /// <summary>
        /// 排座中拦截：沿用只读原因的公共句式，再补一句“怎么解除”，
        /// 避免同一个拦截在快捷键上说“可按 Esc 取消排座”、在标签页上只说“请等待完成”。
        /// </summary>
        public static string ArrangingBlocked(string action)
        {
            string act = string.IsNullOrEmpty(action) ? "操作" : action;
            return ShortcutConsistency.ReadOnlyNote(true, true, false, false, act)
                + "（可按 Esc 取消排座）";
        }

        /// <summary>演示模式拦截：与快捷键、按钮悬停同一句式。</summary>
        public static string PresentationBlocked(string subject)
        {
            return ShortcutConsistency.ReadOnlyNote(true, false, true, false, subject);
        }

        /// <summary>
        /// 配置写入失败统一句式：先说哪件事没做成，再说原因，最后指向下一步。
        /// 过去收藏/添加目录/移除目录/清除最近打开各写一套（“未保存”“失败：无法保存配置（…）”“失败：”）。
        /// </summary>
        public static string ConfigWriteFailed(string action, string error)
        {
            string act = string.IsNullOrEmpty(action) ? "本次修改" : action;
            string reason = string.IsNullOrWhiteSpace(error) ? ConfigWriteFallback : error.Trim();
            return act + "失败：无法保存配置（" + reason + "），本次改动已回滚";
        }

        /// <summary>收藏结果点名对象，与“已打开/已移除”一类带名称的状态保持一致。</summary>
        public static string FavoriteStatus(bool favorite, string displayName)
        {
            string name = string.IsNullOrEmpty(displayName) ? "该班级文件" : displayName;
            return (favorite ? "已收藏：" : "已取消收藏：") + name;
        }

        /// <summary>重复添加扫描目录时点名是哪个目录。</summary>
        public static string FolderAlreadyAdded(string folder)
        {
            return "该目录已在班级库中：" + (folder ?? "");
        }

        /// <summary>菜单项文本：失效文件把原因写进标签本身，而不是只让菜单项变灰。</summary>
        public static string OpenMenuLabel(bool exists)
        {
            return exists ? "在新标签页打开" : "在新标签页打开（" + MissingFileNote + "）";
        }

        /// <summary>“在文件夹中显示”置灰或降级时的说明。</summary>
        public static string RevealReason(bool fileExists, bool directoryExists)
        {
            if (fileExists) return "";
            return directoryExists
                ? MissingFileNote + "，只能打开所在文件夹"
                : MissingFileNote + "，所在文件夹也已不存在，无法显示";
        }

        /// <summary>标签页右键「在文件夹中显示」的置灰或降级原因。</summary>
        public static string TabRevealReason(bool hasFilePath, bool fileExists, bool directoryExists)
        {
            if (!hasFilePath) return "该标签页还没有班级文件，也无从在文件夹中显示";
            return RevealReason(fileExists, directoryExists);
        }

        /// <summary>标签页右键「在班级库中定位」的置灰原因。</summary>
        public static string TabLocateReason(bool hasFilePath, bool fileExists)
        {
            if (!hasFilePath) return "该标签页还没有班级文件，班级库里没有对应条目";
            return LocateUnavailableReason(fileExists);
        }

        /// <summary>收藏菜单项的悬停说明：点下去会怎样、不会怎样。</summary>
        public static string FavoriteTipWithState(bool favorite)
        {
            return favorite
                ? "取消收藏：该文件不再在班级库置顶显示，不会删除文件"
                : "收藏：该文件在班级库置顶显示，不会移动文件";
        }

        /// <summary>“复制文件路径”置灰原因（新建未保存的标签没有路径可复制）。</summary>
        public static string CopyPathUnavailableReason(bool hasFilePath)
        {
            return hasFilePath ? "" : "该标签页还没有班级文件，暂无路径可复制";
        }

        /// <summary>“关闭其他标签页/关闭右侧标签页”置灰原因。</summary>
        public static string CloseOthersUnavailableReason(int tabCount)
        {
            return tabCount > 1 ? "" : "只剩这一个标签页，没有可关闭的其他标签页";
        }

        public static string CloseRightUnavailableReason(bool hasTabOnRight)
        {
            return hasTabOnRight ? "" : "右边已经没有其他标签页";
        }

        /// <summary>“在班级库中定位”置灰原因。</summary>
        public static string LocateUnavailableReason(bool fileExists)
        {
            return fileExists ? "" : MissingFileNote + "，班级库里也定位不到";
        }

        /// <summary>“恢复默认标签名称”置灰原因。</summary>
        public static string ResetNameUnavailableReason(bool hasOverride)
        {
            return hasOverride ? "" : "当前已经在使用默认名称";
        }

        /// <summary>重命名标签页的结果：改名只影响标签显示，必须同时说清没有动班级名和文件名。</summary>
        public static string TabRenamedStatus(string displayName, bool restoredDefault)
        {
            string name = string.IsNullOrEmpty(displayName) ? "该标签页" : displayName;
            return (restoredDefault ? "已恢复标签页默认名称：" : "已重命名标签页：") + name
                + "（只改标签显示，班级名称与文件名未变）";
        }

        /// <summary>
        /// 标签页悬停：过去只写“⚠ 有恢复文件，可恢复”，但用户并没有“恢复”按钮可点，
        /// 实际行为是切换到该标签时优先载入这份副本、保存后自动清除，这里按实际行为说明。
        /// </summary>
        public static string TabTooltip(bool hasFilePath, bool fileMissing, string filePath,
            string displayName, bool isDirty, bool hasRecovery, string pageName)
        {
            StringBuilder sb = new StringBuilder();
            if (hasFilePath)
            {
                sb.Append(filePath ?? "");
                if (fileMissing) sb.Append("\n⚠ ").Append(MissingFileNote).Append("，切换到该标签页会失败");
                else if (isDirty) sb.Append("\n⚠ 有未保存修改（标题带 * 号），按 Ctrl+S 保存到该文件");
            }
            else
            {
                sb.Append("⚠ 尚未保存到班级文件，按 Ctrl+S 保存 · ").Append(displayName ?? "");
                if (isDirty) sb.Append("\n⚠ 有未保存修改，内容暂存在恢复副本里");
            }
            if (hasRecovery)
            {
                // 只有「没有班级文件」或「有未保存修改」时，切换才会真的优先读这份副本；
                // 已保存且干净的标签留着旧副本只是还没清掉，不能一律承诺“会优先载入”。
                sb.Append(!hasFilePath || isDirty
                    ? "\n⚠ 有未保存的恢复副本：切换到该标签页时会优先载入这份副本，保存后自动清除"
                    : "\n该标签页还留有旧的恢复副本，保存到班级文件后会自动清除");
            }
            sb.Append("\n上次停留：").Append(pageName ?? "");
            return sb.ToString();
        }

        /// <summary>班级库列表行的读屏说明：失效条目不能再承诺“双击或按 Enter 打开”。</summary>
        public static string LibraryRowHelpText(bool exists, bool canReveal)
        {
            if (exists)
            {
                return "双击或按 Enter 在新标签页打开，右键、Shift+F10 或菜单键打开更多操作";
            }
            return MissingFileNote + "，双击或按 Enter 只会说明这一点；"
                + (canReveal ? "可在右键菜单里取消收藏，或在所在文件夹中查看" : "可在右键菜单里取消收藏");
        }

        /// <summary>复制路径成功的状态（与班级库同一句式和同一信息量）。</summary>
        public static string CopyPathStatus(string path)
        {
            return "已复制路径：" + (path ?? "");
        }
    }
}
