using System;
using System.Collections.Generic;
using System.Globalization;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 快照生命周期（保存/恢复/复制/重命名/删除/自动快照）的反馈文案与身份判定（纯函数）。
    /// 集中在这里的原因：恢复与复制的状态过去由 AppState 与座位页各写一句，后写的那句会把
    /// “布局已重建／有 N 个座位无法还原”顶掉；无名快照又在十几个界面位置直接引用 <c>snap.Name</c>，
    /// 出现空标题与空书名号。命名与「未命名」措辞沿用 ClassFileService 的载入告警口径。
    /// </summary>
    public static class SnapshotLifecycleFeedback
    {
        /// <summary>无名快照的显示名，与载入器告警里的「快照“未命名”」同一口径。</summary>
        public const string UnnamedName = "未命名";

        /// <summary>自动排座保存快照的名字前缀。</summary>
        public const string AutoSnapshotPrefix = "排座结果 #";

        /// <summary>
        /// 快照右键菜单与“更多”菜单各项的基础说明。按钮区同类操作早有悬停说明，右键菜单里的同名操作却整片空白，
        /// 灰掉时更是既不知道为什么灰、也读不出这一项本来会做什么；调用处统一用 ShortcutConsistency.ButtonTooltip 追加原因。
        /// </summary>
        public const string RestoreTip = "把这条快照的座次应用到当前布局（可撤销）";
        public const string DuplicateTip = "复制一份同样的座次，便于在此基础上继续微调（可撤销）";
        public const string CopyInfoTip = "把这条快照的名称、时间与评价数字复制到剪贴板";
        public const string RenameTip = "只改名字，座次与规则都不受影响（可撤销）";
        public const string DeleteTip = "从历史列表里删除这条快照（可撤销）";
        public const string SaveTip = "把当前座次存为新快照（可重命名，可撤销）";
        public const string ClearAllTip = "删除全部历史快照（可撤销）";
        public const string ExitPreviewTip = "退出预览，座位图恢复显示当前座位；这条快照本身没有被改动";

        /// <summary>
        /// 排序下拉的悬停说明。三个“按评价”的排序项比较的是快照创建当时记录的评价数字，
        /// 手动保存的快照没有这些数字（列表里也不会显示那一行），过去只说“快照排列顺序”容易被读成按当前规则重算。
        /// </summary>
        public const string SortTip = "快照排列顺序：按总罚分／硬性违规数／软约束满足率排序时，比较的是快照创建当时记录的评价；"
            + "没有这些记录的快照（例如手动保存的）一律排在最后。";

        /// <summary>筛选下拉的悬停说明：点明“零硬性违规”包含没有评价记录的快照，不让它读成“已验证无违规”。</summary>
        public const string FilterTip = "按硬性规则满足情况过滤：依据快照创建当时记录的硬性约束数；"
            + "没有评价记录的快照（例如手动保存的）按没有未满足项处理，会留在“零硬性违规”里。";

        /// <summary>快照名的显示口径：空串或全空白都回落到「未命名」，避免界面出现空标题与空书名号。</summary>
        public static string DisplayName(string name)
        {
            string trimmed = (name ?? "").Trim();
            return trimmed.Length == 0 ? UnnamedName : trimmed;
        }

        /// <summary>快照对象的显示名；null 也返回「未命名」而不是空串。</summary>
        public static string DisplayName(SeatingSnapshot snap)
        {
            return snap == null ? UnnamedName : DisplayName(snap.Name);
        }

        /// <summary>副本名字：有名快照沿用“原名 副本”，无名快照不再产生前导空格的“ 副本”。</summary>
        public static string CopyName(string sourceName)
        {
            return DisplayName(sourceName) + " 副本";
        }

        /// <summary>恢复快照后的完整状态：名称 + 布局说明 + 无法还原说明 + 可撤销。</summary>
        public static string RestoreStatus(SeatingSnapshot snap, string layoutNote, string dropNote)
        {
            string text = "已恢复快照：" + DisplayName(snap);
            if (!string.IsNullOrEmpty(layoutNote)) text += layoutNote;
            if (!string.IsNullOrEmpty(dropNote)) text += dropNote;
            return text + "（可撤销）";
        }

        /// <summary>复制快照后的状态：说清副本名字与是否被上限挤掉旧快照，和“保存当前布局”的提示同一口径。</summary>
        public static string DuplicateStatus(string sourceName, string copyName, int evicted)
        {
            string text = "已复制快照：" + DisplayName(sourceName) + " → “" + DisplayName(copyName) + "”（可撤销）";
            if (evicted <= 0) return text;
            return text + "；快照数量已达上限，最早的 " + evicted + " 条已移除（可撤销）";
        }

        /// <summary>删除快照后的状态（无名快照不再显示成“已删除快照：”）。</summary>
        public static string DeleteStatus(SeatingSnapshot snap)
        {
            return "已删除快照：" + DisplayName(snap) + "（可撤销）";
        }

        /// <summary>自动快照编号：取列表里已有的「排座结果 #N」最大编号加一。旧口径用“条数 + 1”，达到上限后条数不再变化，会反复生成同名快照。</summary>
        public static string NextAutoSnapshotName(IList<SeatingSnapshot> snapshots)
        {
            return AutoSnapshotPrefix + (MaxAutoNumber(snapshots) + 1);
        }

        /// <summary>列表里已有的最大自动快照编号；没有自动命名的快照时为 0。</summary>
        public static int MaxAutoNumber(IList<SeatingSnapshot> snapshots)
        {
            int max = 0;
            if (snapshots == null) return max;
            for (int i = 0; i < snapshots.Count; i++)
            {
                string name = snapshots[i]?.Name;
                if (string.IsNullOrEmpty(name)) continue;
                string trimmed = name.Trim();
                if (!trimmed.StartsWith(AutoSnapshotPrefix, StringComparison.Ordinal)) continue;
                string digits = trimmed.Substring(AutoSnapshotPrefix.Length).Trim();
                if (!int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int value)) continue;
                if (value > max) max = value;
            }
            return max;
        }

        /// <summary>
        /// 自动排座后补写的状态：过去这条快照悄悄进了列表却没人说明，达到上限时被挤掉的旧快照也毫无提示，
        /// 用户只能从“共 N 条”里发现少了。这里与手动保存的口径一致，说明存了哪一条、挤掉了几条。
        /// </summary>
        public static string AutoSnapshotNote(string autoName, int evicted)
        {
            string text = " · 已自动保存快照“" + DisplayName(autoName) + "”";
            if (evicted > 0) text += "（数量已达上限，最早的 " + evicted + " 条已移除）";
            return text;
        }

        /// <summary>
        /// 座位图正在预览的那一份快照是否还是列表里选中的这一条。删除或重排后同一个序号可能指向另一份快照，
        /// 只比序号会让座位图停留在旧布局、横幅却写着新名字。重命名走写时复制但保留 Id，因此按 Id 比较不受影响；
        /// 旧文件里没有 Id 时退回引用比较。
        /// </summary>
        public static bool SameSnapshot(SeatingSnapshot snap, string previewId, SeatingSnapshot previewRef)
        {
            if (snap == null) return false;
            if (!string.IsNullOrEmpty(previewId) && !string.IsNullOrEmpty(snap.Id))
                return string.Equals(snap.Id, previewId, StringComparison.Ordinal);
            return ReferenceEquals(snap, previewRef);
        }

        /// <summary>
        /// 按 Id 定位正在预览的快照。Id 非空却在列表里找不到，说明那一份已经被删除，返回 -1 让预览结束——
        /// 此时退回旧序号会把“现在占着该序号的另一条快照”当成正在预览的对象，横幅与导出说明就会报出没预览过的名字。
        /// 只有本来就没有 Id 的旧数据才退回序号。
        /// </summary>
        public static int IndexById(IList<SeatingSnapshot> snapshots, string id, int fallbackIndex)
        {
            if (snapshots == null) return -1;
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < snapshots.Count; i++)
                {
                    if (snapshots[i] != null && string.Equals(snapshots[i].Id, id, StringComparison.Ordinal))
                        return i;
                }
                return -1;
            }
            return fallbackIndex >= 0 && fallbackIndex < snapshots.Count ? fallbackIndex : -1;
        }
    }
}
