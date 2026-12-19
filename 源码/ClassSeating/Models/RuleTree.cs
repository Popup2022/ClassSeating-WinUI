using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>
    /// 规则层级 / 规则链的公共工具。
    /// 规则通过 ChildRuleIds 可以任意层级嵌套（组合规则的子规则还可以是组合规则），
    /// 本类统一处理“组合类型判断、父子关系、环路检测、层级路径”，供规则引擎与编辑界面共用。
    /// </summary>
    public static class RuleTree
    {
        /// <summary>组合规则允许的最大嵌套深度，超过后按未满足处理。</summary>
        public const int MaxDepth = 8;

        /// <summary>
        /// 是否为组合（规则组）类型
        /// </summary>
        public static bool IsCompositeType(RuleType type)
        {
            return type == RuleType.CompositeAnd || type == RuleType.CompositeOr
                || type == RuleType.CompositeXor || type == RuleType.CompositeNot;
        }

        /// <summary>
        /// 是否按规则组处理：兼容仅设置了组合类型而未同步 IsComposite 标志的旧/手工构造对象，
        /// 与引擎、诊断、剪贴板导入的判断口径保持一致。
        /// </summary>
        public static bool IsCompositeRule(SeatingRule rule)
        {
            return rule != null && (rule.IsComposite || IsCompositeType(rule.RuleType));
        }

        /// <summary>
        /// 组合类型 -> 组合运算符
        /// </summary>
        public static CompositeOperator OperatorOf(RuleType type)
        {
            switch (type)
            {
                case RuleType.CompositeOr: return CompositeOperator.Or;
                case RuleType.CompositeXor: return CompositeOperator.Xor;
                case RuleType.CompositeNot: return CompositeOperator.Not;
                default: return CompositeOperator.And;
            }
        }

        /// <summary>
        /// 规则实际参与判定的组合运算符：与引擎一致，已标记组合优先取 CompositeOp，
        /// 仅设置组合类型而未同步标志的旧/手工对象回退按 RuleType 解析。
        /// </summary>
        public static CompositeOperator OperatorOf(SeatingRule rule)
        {
            if (rule == null) return CompositeOperator.And;
            return rule.IsComposite ? rule.CompositeOp : OperatorOf(rule.RuleType);
        }

        /// <summary>
        /// 按 Id 查找规则
        /// </summary>
        public static SeatingRule Find(List<SeatingRule> rules, string id)
        {
            if (rules == null || string.IsNullOrEmpty(id)) return null;
            foreach (SeatingRule rule in rules)
            {
                if (rule != null && rule.Id == id) return rule;
            }
            return null;
        }

        /// <summary>
        /// candidate 是否（间接）包含 targetId（用于阻止 A→B→A 的循环嵌套）
        /// </summary>
        public static bool IsDescendant(List<SeatingRule> rules, SeatingRule candidate, string targetId)
        {
            if (candidate == null || string.IsNullOrEmpty(targetId)) return false;
            return ContainsId(rules, candidate, targetId, []);
        }

        private static bool ContainsId(List<SeatingRule> rules, SeatingRule node, string targetId,
            HashSet<string> visited)
        {
            if (node == null || node.ChildRuleIds == null) return false;
            if (!visited.Add(node.Id)) return false;
            foreach (string childId in node.ChildRuleIds)
            {
                if (string.IsNullOrEmpty(childId)) continue;
                if (childId == targetId) return true;
                SeatingRule child = Find(rules, childId);
                if (child != null && (child.IsComposite || IsCompositeType(child.RuleType))
                    && ContainsId(rules, child, targetId, visited)) return true;
            }
            return false;
        }

        /// <summary>
        /// 收集所有层级的后代规则 Id（环安全，不包含自身）
        /// </summary>
        public static HashSet<string> CollectDescendantIds(List<SeatingRule> rules, SeatingRule root)
        {
            HashSet<string> result = [];
            if (root == null) return result;
            Collect(rules, root, root.Id, result);
            return result;
        }

        private static void Collect(List<SeatingRule> rules, SeatingRule node, string rootId,
            HashSet<string> result)
        {
            if (node.ChildRuleIds == null) return;
            foreach (string childId in node.ChildRuleIds)
            {
                if (string.IsNullOrEmpty(childId)) continue;
                // 数据异常形成环时，根规则自身不是自己的“后代”，不能把根也标记成子规则。
                if (!string.IsNullOrEmpty(rootId) && childId == rootId) continue;
                if (!result.Add(childId)) continue;
                SeatingRule child = Find(rules, childId);
                if (child != null) Collect(rules, child, rootId, result);
            }
        }

        /// <summary>
        /// 直接引用该规则的组合规则（可能不止一个）
        /// </summary>
        public static List<SeatingRule> GetParentGroups(List<SeatingRule> rules, string ruleId)
        {
            List<SeatingRule> parents = [];
            if (rules == null || string.IsNullOrEmpty(ruleId)) return parents;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null) continue;
                if (!(rule.IsComposite || IsCompositeType(rule.RuleType)) || rule.ChildRuleIds == null) continue;
                if (rule.Id == ruleId) continue;
                if (rule.ChildRuleIds.Contains(ruleId)) parents.Add(rule);
            }
            return parents;
        }

        /// <summary>
        /// 规则在“按层级”列表中的同级规则（用于上移/下移）：
        /// 子规则按所属规则组 ChildRuleIds 的顺序；顶层规则按规则列表原始顺序，
        /// 并且只包含与当前规则处于同一规则架范围（含失效规则架归入根目录）的顶层规则。
        /// 规则架排序只改变显示顺序，不改变这里的同级顺序。
        /// </summary>
        public static List<SeatingRule> GetSiblings(List<SeatingRule> rules, IReadOnlyList<RuleFolder> folders,
            SeatingRule rule)
        {
            List<SeatingRule> siblings = [];
            if (rules == null || rule == null) return siblings;
            List<SeatingRule> parents = GetParentGroups(rules, rule.Id);
            if (parents.Count > 0)
            {
                SeatingRule parent = parents[0];
                if (parent.ChildRuleIds == null) return siblings;
                HashSet<string> seen = new(StringComparer.Ordinal);
                foreach (string id in parent.ChildRuleIds)
                {
                    if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                    SeatingRule child = Find(rules, id);
                    if (child != null) siblings.Add(child);
                }
                return siblings;
            }

            HashSet<string> childIds = [];
            foreach (SeatingRule candidate in rules)
            {
                if (candidate == null || !(candidate.IsComposite || IsCompositeType(candidate.RuleType))
                    || candidate.ChildRuleIds == null) continue;
                foreach (string id in candidate.ChildRuleIds)
                    if (!string.IsNullOrEmpty(id)) childIds.Add(id);
            }
            string folderId = ResolveFolderId(folders, rule.FolderId);
            foreach (SeatingRule candidate in rules)
            {
                if (candidate == null || childIds.Contains(candidate.Id)) continue;
                if (!string.Equals(ResolveFolderId(folders, candidate.FolderId), folderId, StringComparison.Ordinal))
                    continue;
                siblings.Add(candidate);
            }
            return siblings;
        }

        private static string ResolveFolderId(IReadOnlyList<RuleFolder> folders, string folderId)
        {
            if (string.IsNullOrEmpty(folderId) || folders == null) return "";
            for (int i = 0; i < folders.Count; i++)
            {
                RuleFolder folder = folders[i];
                if (folder != null && folder.Id == folderId) return folderId;
            }
            return "";
        }

        /// <summary>
        /// 在“按层级”视图的同级范围内上移/下移一条规则（offset = -1 / +1）：
        /// 子规则交换所属规则组 ChildRuleIds 中的位置，顶层规则交换规则列表中对应两条规则的原始位置。
        /// </summary>
        public static bool CanMoveSibling(List<SeatingRule> rules, IReadOnlyList<RuleFolder> folders,
            SeatingRule rule, int offset)
        {
            if (rules == null || rule == null || (offset != -1 && offset != 1)) return false;
            List<SeatingRule> siblings = GetSiblings(rules, folders, rule);
            int index = siblings.IndexOf(rule);
            int targetIndex = index + offset;
            if (index < 0 || targetIndex < 0 || targetIndex >= siblings.Count) return false;
            SeatingRule target = siblings[targetIndex];
            List<SeatingRule> parents = GetParentGroups(rules, rule.Id);
            if (parents.Count > 0)
            {
                SeatingRule parent = parents[0];
                if (parent.ChildRuleIds == null) return false;
                return parent.ChildRuleIds.IndexOf(rule.Id) >= 0
                    && parent.ChildRuleIds.IndexOf(target.Id) >= 0;
            }
            return rules.IndexOf(rule) >= 0 && rules.IndexOf(target) >= 0;
        }

        public static bool MoveSibling(List<SeatingRule> rules, IReadOnlyList<RuleFolder> folders,
            SeatingRule rule, int offset)
        {
            if (!CanMoveSibling(rules, folders, rule, offset)) return false;
            List<SeatingRule> siblings = GetSiblings(rules, folders, rule);
            int index = siblings.IndexOf(rule);
            SeatingRule target = siblings[index + offset];
            List<SeatingRule> parents = GetParentGroups(rules, rule.Id);
            if (parents.Count > 0)
            {
                SeatingRule parent = parents[0];
                int from = parent.ChildRuleIds.IndexOf(rule.Id);
                int to = parent.ChildRuleIds.IndexOf(target.Id);
                (parent.ChildRuleIds[from], parent.ChildRuleIds[to]) =
                    (parent.ChildRuleIds[to], parent.ChildRuleIds[from]);
                return true;
            }
            int ruleIndex = rules.IndexOf(rule);
            int targetRuleIndex = rules.IndexOf(target);
            (rules[ruleIndex], rules[targetRuleIndex]) = (rules[targetRuleIndex], rules[ruleIndex]);
            return true;
        }

        /// <summary>
        /// 层级深度：0 = 顶层规则
        /// </summary>
        public static int GetDepth(List<SeatingRule> rules, string ruleId)
        {
            if (rules == null || string.IsNullOrEmpty(ruleId)) return 0;
            int depth = 0;
            HashSet<string> visited = [];
            visited.Add(ruleId);
            string current = ruleId;
            while (depth < 32)
            {
                List<SeatingRule> parents = GetParentGroups(rules, current);
                if (parents.Count == 0) break;
                SeatingRule parent = parents[0];
                if (!visited.Add(parent.Id)) break;
                current = parent.Id;
                depth++;
            }
            return depth;
        }

        /// <summary>
        /// 规则子树的最大嵌套深度（root 自身深度为 0），用于与引擎的 MaxDepth 失败关闭口径对齐。
        /// includeChild 为空时只沿启用子规则递归；环安全。
        /// </summary>
        public static int GetSubtreeMaxDepth(List<SeatingRule> rules, SeatingRule root,
            Func<SeatingRule, bool> includeChild = null)
        {
            if (root == null) return 0;
            return SubtreeMaxDepth(rules, root, includeChild, [], 0);
        }

        private static int SubtreeMaxDepth(List<SeatingRule> rules, SeatingRule node,
            Func<SeatingRule, bool> includeChild, HashSet<SeatingRule> path, int depth)
        {
            if (node == null) return depth;
            if (depth >= 64 || !path.Add(node)) return depth;
            int max = depth;
            if (IsCompositeRule(node) && node.ChildRuleIds != null)
            {
                foreach (string childId in node.ChildRuleIds)
                {
                    if (string.IsNullOrEmpty(childId)) continue;
                    SeatingRule child = Find(rules, childId);
                    if (child == null) continue;
                    if (includeChild != null ? !includeChild(child) : !child.IsEnabled) continue;
                    int childDepth = SubtreeMaxDepth(rules, child, includeChild, path, depth + 1);
                    if (childDepth > max) max = childDepth;
                }
            }
            path.Remove(node);
            return max;
        }

        /// <summary>
        /// 规则到最远顶层祖先的层数（顶层规则为 0，多条父链时取最大值），环安全。
        /// </summary>
        public static int GetMaxAncestorDepth(List<SeatingRule> rules, string ruleId)
        {
            if (rules == null || string.IsNullOrEmpty(ruleId)) return 0;
            return MaxAncestorDepth(rules, ruleId, [], 0);
        }

        private static int MaxAncestorDepth(List<SeatingRule> rules, string currentId,
            HashSet<SeatingRule> path, int depth)
        {
            if (depth >= 64) return depth;
            int max = depth;
            foreach (SeatingRule parent in GetParentGroups(rules, currentId))
            {
                if (parent == null || !path.Add(parent)) continue;
                int parentDepth = MaxAncestorDepth(rules, parent.Id, path, depth + 1);
                path.Remove(parent);
                if (parentDepth > max) max = parentDepth;
            }
            return max;
        }

        /// <summary>
        /// 把 candidateId 挂到正在编辑的规则组下后，整条规则链的最深节点是否会超过 MaxDepth。
        /// editingTopLevel 为 true 表示保存后本组不隶属任何上级规则组（深度从 0 计算）。
        /// </summary>
        public static bool WouldExceedMaxDepth(List<SeatingRule> rules, string editingId,
            bool editingTopLevel, string candidateId)
        {
            SeatingRule candidate = Find(rules, candidateId);
            if (candidate == null) return false;
            int editingDepth = editingTopLevel || string.IsNullOrEmpty(editingId)
                ? 0 : GetMaxAncestorDepth(rules, editingId);
            int candidateSubtree = GetSubtreeMaxDepth(rules, candidate);
            return editingDepth + 1 + candidateSubtree > MaxDepth;
        }

        /// <summary>
        /// 祖先路径文本，如“规则组A / 规则组B”；顶层规则返回空字符串
        /// </summary>
        public static string GetPathLabel(List<SeatingRule> rules, string ruleId)
        {
            List<string> names = [];
            if (rules == null || string.IsNullOrEmpty(ruleId)) return "";
            HashSet<string> visited = [];
            visited.Add(ruleId);
            string current = ruleId;
            while (names.Count < 32)
            {
                List<SeatingRule> parents = GetParentGroups(rules, current);
                if (parents.Count == 0) break;
                SeatingRule parent = parents[0];
                if (!visited.Add(parent.Id)) break;
                names.Insert(0, DisplayName(parent));
                current = parent.Id;
            }
            return string.Join(" / ", names);
        }

        /// <summary>
        /// 规则显示名：自定义名称原样保留；目录自动名称统一显示为正向动作 + 方向
        /// </summary>
        public static string DisplayName(SeatingRule rule)
        {
            if (rule == null) return "";
            RuleTypeInfo display = RuleCatalog.Get(rule.GetDisplayType());
            string actionName = display != null ? display.Name : RuleCatalog.GetActionName(rule.RuleType);
            string suffix = rule.IsNegativeDirection ? "（禁止出现）" : "";
            if (string.IsNullOrEmpty(rule.Name))
                return (actionName ?? rule.RuleType.ToString()) + suffix;
            return rule.Name;
        }

        /// <summary>
        /// 深拷贝一条规则及其可达子规则：每条规则分配新 Id，并重建父子引用；
        /// 返回列表第一项为根规则副本，其余为子规则副本（环安全）。
        /// </summary>
        public static List<SeatingRule> CloneSubtree(List<SeatingRule> rules, SeatingRule source)
        {
            List<SeatingRule> result = [];
            if (source == null) return result;
            Dictionary<string, SeatingRule> idMap = new(StringComparer.Ordinal);
            List<KeyValuePair<SeatingRule, SeatingRule>> pairs = [];

            void Collect(SeatingRule src)
            {
                if (src == null) return;
                string sourceId = src.Id ?? "";
                if (sourceId.Length > 0 && idMap.ContainsKey(sourceId)) return;
                SeatingRule copy = CloneRule(src);
                copy.Id = Guid.NewGuid().ToString("N");
                if (sourceId.Length > 0) idMap[sourceId] = copy;
                pairs.Add(new KeyValuePair<SeatingRule, SeatingRule>(src, copy));
                if (!IsCompositeRule(src) || src.ChildRuleIds == null) return;
                foreach (string childId in src.ChildRuleIds)
                {
                    if (string.IsNullOrEmpty(childId)) continue;
                    SeatingRule child = Find(rules, childId);
                    if (child != null) Collect(child);
                }
            }

            Collect(source);
            if (pairs.Count == 0) return result;

            foreach (KeyValuePair<SeatingRule, SeatingRule> pair in pairs)
            {
                SeatingRule src = pair.Key;
                SeatingRule copy = pair.Value;
                if (IsCompositeRule(src) && src.ChildRuleIds != null)
                {
                    List<string> mapped = [];
                    foreach (string childId in src.ChildRuleIds)
                    {
                        if (string.IsNullOrEmpty(childId)) continue;
                        SeatingRule child = Find(rules, childId);
                        if (child != null && idMap.TryGetValue(child.Id ?? "", out SeatingRule childCopy))
                            mapped.Add(childCopy.Id);
                    }
                    copy.ChildRuleIds = mapped;
                }
                result.Add(copy);
            }

            // 克隆出的子规则只随新的规则组生效；根副本始终独立可用。
            for (int i = 1; i < result.Count; i++) result[i].Usage = RuleUsage.SubRuleOnly;
            if (result[0].Usage == RuleUsage.SubRuleOnly) result[0].Usage = RuleUsage.Standalone;
            result[0].Name = (string.IsNullOrEmpty(source.Name)
                ? RuleCatalog.GetActionName(source.RuleType) ?? source.RuleType.ToString()
                : source.Name) + " 副本";
            return result;
        }

        /// <summary>复制规则的字段与参数集合，不保留原 Id 和子规则引用（由 CloneSubtree 重新映射）。</summary>
        public static SeatingRule CloneRule(SeatingRule src)
        {
            if (src == null) return null;
            SeatingRule copy = new()
            {
                Id = src.Id,
                RuleType = src.RuleType,
                Name = src.Name,
                FolderId = src.FolderId,
                Description = src.Description,
                Priority = src.Priority,
                StudentIds = src.StudentIds == null ? [] : [.. src.StudentIds],
                IsEnabled = src.IsEnabled,
                StudentSelector = src.StudentSelector,
                StudentSelectorValue = src.StudentSelectorValue,
                SeatRange = src.SeatRange,
                SeatRangeValue = src.SeatRangeValue,
                PairAllRequired = src.PairAllRequired,
                IsComposite = src.IsComposite,
                ChildRuleIds = src.ChildRuleIds == null ? [] : [.. src.ChildRuleIds],
                CompositeOp = src.CompositeOp,
                Parameters = []
            };
            if (src.Parameters != null)
                foreach (KeyValuePair<string, string> kv in src.Parameters) copy.Parameters[kv.Key] = kv.Value;
            copy.Polarity = src.Polarity;
            copy.Usage = src.Usage;
            copy.HasInvalidStudentReferences = src.HasInvalidStudentReferences;
            copy.HasInvalidCompositeReferences = src.HasInvalidCompositeReferences;
            copy.TypeUnknown = src.TypeUnknown;
            copy.OriginalTypeName = src.OriginalTypeName;
            return copy;
        }
    }
}
