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
            string actionName = display != null ? display.Name : null;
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
            result[0].Name = (string.IsNullOrEmpty(source.Name) ? source.RuleType.ToString() : source.Name) + " 副本";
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
