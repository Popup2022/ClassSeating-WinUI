using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 规则页“规则列表 + 规则架”管理动作的反馈口径（纯函数）：把“为什么此刻不让改”“按钮置灰的真实原因”
    /// “批量操作实际改动了几条”“删除会牵连到哪些子规则与规则组”“规则架计数按什么口径”集中在一处，
    /// 供工具栏按钮、右键菜单、多选菜单、确认对话框与回归用例共用，避免同一个动作在两个入口各说一套。
    /// 本类只做判断与拼串，不改动数据、评分、规则语义、优先级与文件读写。
    /// </summary>
    public static class RuleShelfFeedback
    {
        /// <summary>规则页写操作的拦截主语：与状态栏守卫、按钮置灰提示共用同一说法（第 61 轮起取值来自 ClassActions 动作名表）。</summary>
        public static string EditSubject => ClassActions.Name(ClassAction.EditRule);

        /// <summary>
        /// 规则页写操作（启停/改序/移架/复制粘贴/删除/规则架增删改/应用预设）被拦截的原因：
        /// 无班级、演示模式、排座中各有明确说法；允许修改时返回空串。
        /// 复用 <see cref="ShortcutConsistency.ReadOnlyNote"/>，保证状态栏守卫、按钮置灰与
        /// 点击后的拦截提示同源，不再出现“按钮亮着但点下去只说‘修改文档’”。
        /// </summary>
        public static string GuardReason(bool hasClass, bool isPresentationMode, bool isArranging)
        {
            return ShortcutConsistency.ReadOnlyNote(hasClass, isArranging, isPresentationMode,
                false, EditSubject);
        }

        /// <summary>
        /// 状态栏拦截语（第 60 轮）：与 <see cref="GuardReason"/> 同判定同顺序，仅排座中一档补上
        /// 「可按 Esc 取消排座」，与页面其余入口（工具栏、标签页、座位图）的拦截语同一句式。
        /// </summary>
        public static string StatusReason(bool hasClass, bool isPresentationMode, bool isArranging)
        {
            return ClassDocumentFeedback.StatusReason(hasClass, isArranging, isPresentationMode,
                EditSubject);
        }

        /// <summary>
        /// 把入口原本的悬浮说明与只读拦截原因合成一条；可编辑时原文一字不改。
        /// 括号由 <see cref="ShortcutConsistency.ButtonTooltip"/> 统一加，这里不再套第二层。
        /// </summary>
        public static string TipWithReason(string baseTip, bool hasClass, bool isPresentationMode,
            bool isArranging)
        {
            return Compose(baseTip, GuardReason(hasClass, isPresentationMode, isArranging));
        }

        /// <summary>
        /// 拼接说明与原因：原因已经出现在说明里就不再重复一遍
        /// （无班级时“请先新建或打开一个班级”既是入口说明也是拦截原因，重复拼接会读成两遍）。
        /// </summary>
        public static string Compose(string baseTip, string reason)
        {
            string head = (baseTip ?? "").Trim();
            string note = (reason ?? "").Trim();
            if (note.Length == 0 || head.Contains(note, StringComparison.Ordinal)) return head;
            return ShortcutConsistency.ButtonTooltip(head, note);
        }

        /// <summary>“清除搜索与筛选”的可用说明与置灰原因（工具栏与右键菜单共用）。</summary>
        public static string ClearFilterReason(bool filtering)
        {
            return filtering ? "清除当前搜索与筛选条件，恢复完整规则列表" : "当前没有搜索或筛选条件需要清除";
        }

        // ==================== 上移 / 下移 ====================

        /// <summary>同级边界处的说明（工具栏悬停与右键菜单置灰原因共用）。</summary>
        public static string MoveBoundaryReason(bool up)
        {
            return up ? "已在同级规则最上方" : "已在同级规则最下方";
        }

        /// <summary>
        /// 上移/下移入口的同一句话：未选中、排序态、同级边界、相邻同级被筛选隐藏四种置灰原因
        /// 与可用说明都从这里出，工具栏按钮与右键菜单不再各写一半（右键菜单原先少了“先清除筛选”的后半句，
        /// 边界禁用时更是完全不给原因）。
        /// </summary>
        public static string MoveReason(bool up, bool hasRule, bool sortedView, string sortMode,
            int index, int count, bool neighbourVisible)
        {
            string action = up ? "上移" : "下移";
            string neighbour = up ? "上一条" : "下一条";
            if (!hasRule) return "请先选择一条规则";
            if (sortedView)
            {
                return "当前" + (sortMode ?? "") + "排序只改变显示顺序；请先切回“按层级”再" + action;
            }
            bool atBoundary = up ? index <= 0 : index < 0 || index >= count - 1;
            if (atBoundary) return MoveBoundaryReason(up);
            if (!neighbourVisible)
            {
                return neighbour + "同级规则已被当前筛选隐藏，" + action
                    + "不会改变可见顺序；请先清除筛选再调整顺序";
            }
            return up ? "上移（与同级上一条规则交换顺序）" : "下移（与同级下一条规则交换顺序）";
        }

        /// <summary>
        /// 已置灰时的点击兜底说明：排序态与筛选隐藏两种情况沿用 <see cref="MoveReason"/> 的同一句话，
        /// 不再另写“请先切换为按层级”这种只出现在一处的版本。
        /// </summary>
        public static string MoveBlockedNote(bool up, bool sortedView, string sortMode, int index,
            int count, bool neighbourVisible)
        {
            if (sortedView)
            {
                return "当前" + (sortMode ?? "") + "排序只改变显示顺序；请先切回“按层级”再"
                    + (up ? "上移" : "下移");
            }
            if (neighbourVisible) return "";
            if (up ? index <= 0 : index < 0 || index >= count - 1) return "";
            return MoveReason(up, true, false, sortMode, index, count, false);
        }

        // ==================== 设为独立生效 ====================

        /// <summary>“设为独立生效”在工具栏与右键菜单共用的一句说明。</summary>
        public static string StandaloneReason(bool hasRule, bool alreadyStandalone)
        {
            if (!hasRule) return "请先选择一条规则";
            return alreadyStandalone ? "当前规则已独立生效" : "把当前规则移出所属规则组，单独生效";
        }

        /// <summary>已经独立生效时的点击兜底说明与置灰原因同一句话（原来一处说“已经是独立规则”、一处说“已独立生效”）。</summary>
        public static string StandaloneBlockedNote(bool alreadyStandalone)
        {
            return alreadyStandalone ? "当前规则已独立生效" : "";
        }

        // ==================== 复制 / 粘贴（含跨班） ====================

        /// <summary>粘贴规则入口的可用说明与置灰原因（更多菜单与规则右键菜单共用）。</summary>
        public static string PasteReason(bool hasClass, bool busy)
        {
            if (!hasClass) return WorkflowText.NoClassStatus;
            if (busy) return "正在粘贴规则，请稍候";
            return "从剪贴板粘贴规则到当前班级";
        }

        /// <summary>跨班复制入口的可用说明与置灰原因（更多菜单与规则右键菜单共用）。</summary>
        public static string CopyTreeReason(bool hasRule)
        {
            return hasRule ? "复制当前规则（含子规则）到剪贴板，供其他班级粘贴" : "请先选择一条规则";
        }

        // ==================== 多选菜单 ====================

        /// <summary>“全选当前显示的规则”置灰原因。</summary>
        public static string SelectAllReason(int visibleCount)
        {
            return visibleCount > 0 ? "勾选当前筛选与排序下显示的全部规则" : "当前没有可勾选的规则";
        }

        /// <summary>“取消全部勾选”置灰原因。</summary>
        public static string ClearCheckedReason(int checkedCount)
        {
            return checkedCount > 0 ? "取消全部已勾选的规则" : "还没有勾选任何规则";
        }

        /// <summary>“批量操作”子菜单的置灰原因（原先灰着不说明）。</summary>
        public static string BatchReason(int checkedCount)
        {
            return checkedCount > 0
                ? "对已勾选的 " + checkedCount + " 条规则批量启用、停用、移动或删除"
                : "请先勾选至少一条规则";
        }

        // ==================== 批量结果只报真改动 ====================

        /// <summary>
        /// 批量启用/停用后的状态：只报真正被改动条数，并说明本来就已是目标值的差额，
        /// 与学生名单第 54 轮“只报真正改动的人数”同一口径。
        /// </summary>
        public static string BatchEnabledStatus(bool enabled, int checkedCount, int changedCount)
        {
            string action = enabled ? "已启用" : "已停用";
            return CountedAction(action, checkedCount, changedCount,
                "条原本已是" + (enabled ? "启用" : "停用"));
        }

        /// <summary>批量启停全部本就处于目标状态时的拒绝说明（与既有说法保持一致）。</summary>
        public static string BatchEnabledUnchangedStatus(bool enabled, int checkedCount)
        {
            return "已勾选的 " + checkedCount + " 条规则已经全部" + (enabled ? "启用" : "停用");
        }

        /// <summary>
        /// 批量移入规则架后的状态：报“真被移动”的条数，并分别交代已在该位置的、
        /// 以及跟随所属规则组不能单独归类的子规则各有多少条。
        /// </summary>
        public static string BatchMoveStatus(string targetName, int checkedCount, int changedCount,
            int skippedChildRules)
        {
            string head = "已将 " + changedCount + " 条规则移动到" + (targetName ?? "");
            List<string> notes = [];
            int already = Math.Max(0, checkedCount - skippedChildRules - changedCount);
            if (already > 0) notes.Add(already + " 条已在该位置");
            if (skippedChildRules > 0)
            {
                notes.Add("另有 " + skippedChildRules
                    + " 条是规则组内的子规则，位置跟随所属规则组，未移动");
            }
            return notes.Count == 0 ? head : head + "（" + string.Join("；", notes.ToArray()) + "）";
        }

        /// <summary>单条规则移入规则架时已经处于目标位置的说明（原来静默返回，什么也不说）。</summary>
        public static string MoveUnchangedStatus(string targetName)
        {
            return "该规则已经在" + (string.IsNullOrEmpty(targetName) ? "根目录" : targetName);
        }

        /// <summary>批量移入规则架时勾选的规则全都已在目标位置的说明。</summary>
        public static string BatchMoveUnchangedStatus(string targetName, int count)
        {
            return "已勾选的 " + count + " 条规则已经在"
                + (string.IsNullOrEmpty(targetName) ? "根目录" : targetName);
        }

        /// <summary>批量移入规则架时勾选的全都是子规则（位置跟随所属规则架内上层规则组）的说明。</summary>
        public static string BatchMoveAllChildrenStatus(int skipped)
        {
            return "已勾选的 " + skipped + " 条规则都是规则组内的子规则，位置跟随所属规则组；"
                + "如需单独归类，请先设为独立生效";
        }

        /// <summary>规则架移动到当前位置的说明（原来静默返回）。</summary>
        public static string FolderMoveUnchangedStatus(string targetName)
        {
            return "规则架已经在" + (string.IsNullOrEmpty(targetName) ? "顶层" : targetName);
        }

        /// <summary>把规则架移进自己或自己的子架会被拒绝（原来静默返回，看不出为什么没动）。</summary>
        public static string FolderMoveCycleStatus(string folderName)
        {
            return "规则架“" + (folderName ?? "") + "”不能放到自己或自己的子规则架里";
        }

        /// <summary>移动规则架后的状态，点名 moved 与去向。</summary>
        public static string FolderMovedStatus(string folderName, string parentName)
        {
            return "已把规则架“" + (folderName ?? "") + "”移到"
                + (string.IsNullOrEmpty(parentName) ? "顶层" : parentName);
        }

        /// <summary>
        /// 计数类动作反馈的通用拼法：先报动作与实际改动条数，再补“本就如此”的差额；
        /// 一条都没改动时也要说出来，避免出现“已启用 0 条规则”这种看上去像失败的说法。
        /// </summary>
        public static string CountedAction(string action, int checkedCount, int changedCount,
            string unchangedNote)
        {
            int isChecked = checkedCount < 0 ? 0 : checkedCount;
            int changed = changedCount < 0 ? 0 : changedCount;
            int unchanged = isChecked - changed;
            string text = (action ?? "") + " " + changed + " 条规则";
            return unchanged > 0 ? text + "（" + unchanged + " " + (unchangedNote ?? "") + "）" : text;
        }

        // ==================== 删除牵连说明 ====================

        /// <summary>删除一条规则会牵连到的子规则去向与上级规则组减员（只读统计，不改数据）。</summary>
        public sealed class RuleDeleteImpact
        {
            /// <summary>被删规则组里此刻仍存在于名单中的子规则条数。</summary>
            public int Children;
            /// <summary>删除后不再属于任何规则组、会改为独立生效继续参与评分的子规则条数。</summary>
            public int BecomingStandalone;
            /// <summary>删除后仍被别的规则组引用的子规则条数。</summary>
            public int StillGrouped;
            /// <summary>删除后没有上级、且原本就已是独立生效的子规则条数（不受影响）。</summary>
            public int AlreadyIndependent;
            /// <summary>被删规则自身作为子规则挂在其下的规则组显示名。</summary>
            public List<string> ParentNames = [];
            /// <summary>删除后会一条子规则都不剩的空规则组显示名。</summary>
            public List<string> EmptiedParentNames = [];
        }

        /// <summary>统计删除某条规则的牵连（不修改传入对象与集合）。</summary>
        public static RuleDeleteImpact AnalyzeRuleDelete(ClassGroup group, SeatingRule rule)
        {
            RuleDeleteImpact impact = new();
            if (group == null || rule == null) return impact;
            List<SeatingRule> rules = group.Rules ?? [];

            if (rule.ChildRuleIds != null)
            {
                HashSet<string> seen = [];
                foreach (string id in rule.ChildRuleIds)
                {
                    if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                    SeatingRule child = RuleTree.Find(rules, id);
                    if (child == null) continue;
                    impact.Children++;
                    // 与删除流程同口径（RuleTree.GetParentGroups + RestoreChildUsage）：
                    // 删完本条规则后没有其它上级、且原本只作为子规则存在的，才会改回独立生效。
                    int otherParents = 0;
                    foreach (SeatingRule candidate in RuleTree.GetParentGroups(rules, child.Id))
                    {
                        if (candidate == null || ReferenceEquals(candidate, rule)) continue;
                        otherParents++;
                    }
                    if (otherParents > 0) impact.StillGrouped++;
                    else if (child.Usage == RuleUsage.SubRuleOnly) impact.BecomingStandalone++;
                    else impact.AlreadyIndependent++;
                }
            }

            foreach (SeatingRule parent in RuleTree.GetParentGroups(rules, rule.Id))
            {
                if (parent == null) continue;
                impact.ParentNames.Add(RuleTree.DisplayName(parent));
                int remaining = 0;
                if (parent.ChildRuleIds != null)
                {
                    foreach (string id in parent.ChildRuleIds)
                    {
                        if (string.IsNullOrEmpty(id) || id == rule.Id) continue;
                        if (RuleTree.Find(rules, id) != null) remaining++;
                    }
                }
                if (remaining == 0) impact.EmptiedParentNames.Add(RuleTree.DisplayName(parent));
            }
            return impact;
        }

        /// <summary>
        /// 删除规则的确认文案：除“可撤销”外，写清组内子规则的去向（不会被连带删除、
        /// 多少条改为独立生效、多少条仍跟着别的规则组）与该规则作为子规则时的上级减员。
        /// </summary>
        public static string DeleteRuleConfirm(string displayName, RuleDeleteImpact impact)
        {
            string text = "确定删除规则“" + (displayName ?? "") + "”吗？此操作可撤销。";
            List<string> notes = [];
            if (impact != null && impact.Children > 0)
            {
                string childNote = "规则组内 " + impact.Children + " 条子规则不会被删除";
                if (impact.BecomingStandalone > 0)
                {
                    childNote += "，" + impact.BecomingStandalone + " 条改为独立生效继续参与评分";
                }
                if (impact.StillGrouped > 0)
                {
                    childNote += (impact.BecomingStandalone > 0 ? "、" : "，") + impact.StillGrouped
                        + " 条仍属于其它规则组";
                }
                if (impact.AlreadyIndependent > 0)
                {
                    childNote += (impact.BecomingStandalone > 0 || impact.StillGrouped > 0 ? "、" : "，")
                        + impact.AlreadyIndependent + " 条原本就独立生效，不受影响";
                }
                notes.Add(childNote);
            }
            if (impact != null && impact.ParentNames.Count > 0)
            {
                string parentNote = "它是规则组" + JoinedNames(impact.ParentNames)
                    + "的子规则，删除后这些规则组各少一条子规则";
                if (impact.EmptiedParentNames.Count > 0)
                {
                    parentNote += "；其中" + JoinedNames(impact.EmptiedParentNames)
                        + "会变成没有子规则的空规则组（不参与评分）";
                }
                notes.Add(parentNote);
            }
            return notes.Count == 0 ? text : text + "\n\n" + string.Join("\n", notes.ToArray());
        }

        /// <summary>批量删除已勾选规则的牵连统计（只读，不改数据）。</summary>
        public sealed class BatchDeleteImpact
        {
            /// <summary>被删规则组里没被一起勾选、删除后改回独立生效的子规则条数。</summary>
            public int DetachedChildren;
            /// <summary>没被勾选、但会因为本次删除少一条子规则的规则组个数。</summary>
            public int ShrunkParents;
            /// <summary>上述规则组里删完就一条子规则都不剩的个数。</summary>
            public int EmptiedGroups;
        }

        /// <summary>
        /// 与批量删除流程同口径地统计牵连：规则组被删时只数“没一起勾选、删完确实没有上级、
        /// 且原本只作子规则生效”的子规则；没勾选的上级规则组按“少掉几条子规则/是否被删空”分开统计，
        /// 一起删掉的规则不算被牵连，避免确认框把删除条数重复报成影响条数。
        /// </summary>
        public static BatchDeleteImpact AnalyzeBatchDelete(ClassGroup group, IEnumerable<SeatingRule> toDelete)
        {
            BatchDeleteImpact impact = new();
            if (group == null || toDelete == null) return impact;
            List<SeatingRule> rules = group.Rules ?? [];
            HashSet<string> deleting = [];
            foreach (SeatingRule rule in toDelete)
                if (rule != null && !string.IsNullOrEmpty(rule.Id)) deleting.Add(rule.Id);
            if (deleting.Count == 0) return impact;
            HashSet<string> counted = [];

            // 与界面上的规则树同口径：只有“规则组”（组合规则）才有子规则牵连。
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || string.IsNullOrEmpty(rule.Id) || rule.ChildRuleIds == null) continue;
                if (!RuleTree.IsCompositeRule(rule)) continue;
                if (!deleting.Contains(rule.Id))
                {
                    // 没被勾选的规则组：只统计本次真的会从它的子规则列表里少掉的条目。
                    int live = 0;
                    bool losesOne = false;
                    HashSet<string> seen = [];
                    foreach (string id in rule.ChildRuleIds)
                    {
                        if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                        if (RuleTree.Find(rules, id) == null) continue;
                        if (deleting.Contains(id)) { losesOne = true; continue; }
                        live++;
                    }
                    if (!losesOne) continue;
                    impact.ShrunkParents++;
                    if (live == 0) impact.EmptiedGroups++;
                    continue;
                }

                // 规则组自身被删除：组内没一起勾选的子规则按删除后的上级情况判断去向。
                foreach (string id in rule.ChildRuleIds)
                {
                    if (string.IsNullOrEmpty(id) || deleting.Contains(id) || !counted.Add(id)) continue;
                    SeatingRule child = RuleTree.Find(rules, id);
                    if (child == null || child.Usage != RuleUsage.SubRuleOnly) continue;
                    int otherParents = 0;
                    foreach (SeatingRule parent in RuleTree.GetParentGroups(rules, id))
                    {
                        if (parent == null || deleting.Contains(parent.Id)) continue;
                        otherParents++;
                    }
                    if (otherParents == 0) impact.DetachedChildren++;
                }
            }
            return impact;
        }

        /// <summary>批量删除确认文案（与 <see cref="AnalyzeBatchDelete"/> 同源）。</summary>
        public static string BatchDeleteConfirm(ClassGroup group, List<SeatingRule> toDelete)
        {
            int count = 0;
            if (toDelete != null)
            {
                foreach (SeatingRule rule in toDelete) if (rule != null) count++;
            }
            BatchDeleteImpact impact = AnalyzeBatchDelete(group, toDelete);
            return BatchDeleteConfirm(count, impact.DetachedChildren, impact.ShrunkParents,
                impact.EmptiedGroups);
        }

        /// <summary>批量删除已勾选规则时的确认文案（同一牵连口径）。</summary>
        public static string BatchDeleteConfirm(int ruleCount, int detachedChildren, int shrunkParents,
            int emptiedGroups)
        {
            string text = "确定删除已勾选的 " + ruleCount + " 条规则吗？此操作可撤销。";
            List<string> notes = [];
            if (detachedChildren > 0)
            {
                notes.Add("未勾选的 " + detachedChildren + " 条子规则不会被删除，会改为独立生效继续参与评分");
            }
            if (shrunkParents > 0)
            {
                string note = "未勾选的 " + shrunkParents + " 个规则组会少掉对应子规则";
                if (emptiedGroups > 0)
                {
                    note += "；其中 " + emptiedGroups + " 个会变成没有子规则的空规则组（不参与评分）";
                }
                notes.Add(note);
            }
            return notes.Count == 0 ? text : text + "\n\n" + string.Join("\n", notes.ToArray());
        }

        /// <summary>
        /// 应用预设“清空后替换”的补充说明：替换只清规则，规则架会原样保留，
        /// 否则用户按“替换”的字面意思以为连规则架一起重建。
        /// </summary>
        public static string PresetReplaceNote(int folderCount)
        {
            if (folderCount <= 0) return "";
            return "\n\n当前有 " + folderCount + " 个规则架：选择“清空后替换”只清空规则，规则架会保留为空架。";
        }

        /// <summary>替换执行后把同一口径回述到状态栏，避免确认框说了、结果反馈却漏了。</summary>
        public static string PresetReplacedStatus(int folderCount)
        {
            return folderCount > 0 ? "（规则架保留 " + folderCount + " 个，已清空其中的规则）" : "";
        }

        // ==================== 规则架计数口径 ====================

        /// <summary>
        /// 规则架行尾的条数：不筛选时沿用“N 条”；筛选时改成“命中 / 共 N 条”，
        /// 与列表上方的“显示 X / 共 Y 条”同一口径，不再让折叠或筛选后的架显得“数对不上”。
        /// </summary>
        public static string FolderCountLabel(int total, int matched, bool filtering)
        {
            return filtering ? matched + " / " + total + " 条" : total + " 条";
        }

        /// <summary>筛选态下规则架条数的补充说明。</summary>
        public static string FolderCountTip(int total, int matched, bool filtering)
        {
            return filtering
                ? "当前筛选命中 " + matched + " 条，该规则架（含子规则架）共 " + total + " 条"
                : "该规则架（含子规则架）共 " + total + " 条";
        }

        /// <summary>把规则组名称拼成「A」「B」的形式，超过三组只列前三条并说明还有几组。</summary>
        private static string JoinedNames(List<string> names)
        {
            if (names == null || names.Count == 0) return "";
            const int cap = 3;
            if (names.Count <= cap)
            {
                List<string> wrapped = [];
                foreach (string name in names) wrapped.Add("「" + (name ?? "") + "」");
                return string.Join("、", wrapped.ToArray());
            }
            List<string> head = [];
            for (int i = 0; i < cap; i++) head.Add("「" + (names[i] ?? "") + "」");
            return string.Join("、", head.ToArray()) + " 等 " + names.Count + " 个";
        }
    }
}
