using System;
using System.Collections.Generic;
using System.Text;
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

        /// <summary>规则语义签名：忽略名称、说明、规则架与启停状态，仅比较实际约束条件。</summary>
        public static string Signature(SeatingRule rule)
        {
            if (rule == null) return "";
            StringBuilder sb = new();
            sb.Append((int)rule.RuleType).Append('|')
              .Append((int)rule.Priority).Append('|')
              .Append((int)rule.Polarity).Append('|')
              .Append((int)rule.StudentSelector).Append('|')
              .Append(rule.StudentSelectorValue ?? "").Append('|')
              .Append((int)rule.SeatRange).Append('|')
              .Append(rule.SeatRangeValue ?? "").Append('|')
              .Append(rule.IsComposite ? 1 : 0).Append('|')
              .Append((int)rule.CompositeOp).Append('|')
              .Append(rule.PairAllRequired ? 1 : 0).Append('|')
              .Append(rule.TypeUnknown ? (rule.OriginalTypeName ?? "") : "");
            AppendIds(sb, rule.StudentIds);
            sb.Append('|');
            AppendIds(sb, rule.ChildRuleIds);
            sb.Append('|');
            if (rule.Parameters != null && rule.Parameters.Count > 0)
            {
                List<string> keys = [.. rule.Parameters.Keys];
                keys.Sort(StringComparer.Ordinal);
                foreach (string key in keys)
                    sb.Append(key).Append('=').Append(rule.Parameters[key] ?? "").Append('\u001e');
            }
            return sb.ToString();
        }

        private static void AppendIds(StringBuilder sb, List<string> ids)
        {
            if (ids == null || ids.Count == 0) return;
            List<string> sorted = [.. ids];
            sorted.Sort(StringComparer.Ordinal);
            foreach (string id in sorted) sb.Append(id ?? "").Append('\u001f');
        }
    }
}
