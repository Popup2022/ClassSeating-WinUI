using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 规则预设应用辅助：预设规则每次应用都深拷贝并分配新 Id，
    /// 追加时跳过语义相同的已有规则，避免重复点击预设产生重复规则或共享对象引用。
    /// </summary>
    public static class RulePresetApplicator
    {
        public static List<SeatingRule> Instantiate(List<SeatingRule> presetRules,
            List<SeatingRule> existingRules, bool replaceExisting, out int skippedDuplicates)
        {
            List<SeatingRule> result = [];
            skippedDuplicates = 0;
            if (presetRules == null) return result;
            HashSet<string> existingSignatures = new(StringComparer.Ordinal);
            if (!replaceExisting && existingRules != null)
            {
                foreach (SeatingRule rule in existingRules)
                    if (rule != null) existingSignatures.Add(Signature(rule));
            }
            HashSet<string> seenInPreset = new(StringComparer.Ordinal);
            foreach (SeatingRule source in presetRules)
            {
                if (source == null) continue;
                string signature = Signature(source);
                if (!seenInPreset.Add(signature)) { skippedDuplicates++; continue; }
                if (!replaceExisting && existingSignatures.Contains(signature))
                {
                    skippedDuplicates++;
                    continue;
                }
                SeatingRule copy = RuleTree.CloneRule(source);
                if (copy == null) continue;
                copy.Id = Guid.NewGuid().ToString("N");
                copy.FolderId = "";
                copy.IsComposite = false;
                copy.ChildRuleIds = [];
                copy.Usage = RuleUsage.Standalone;
                result.Add(copy);
            }
            return result;
        }

        /// <summary>
        /// 规则语义签名：复用规则模型口径，忽略名称、说明、规则架、启停状态、优先级
        /// 和目录之外的旧字段，并规范化目录默认参数，仅比较实际约束条件。
        /// </summary>
        public static string Signature(SeatingRule rule)
        {
            return rule == null ? "" : rule.GetSemanticSignature();
        }
    }
}
