using System.Collections.Generic;
using ClassSeating.Models;
using ClassSeating.Services;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 统计页规则满足情况、复制统计报告与“结果详情”共用的独立规则分类顺序：
    /// 只保留启用且独立生效的顶层规则，按规则列表原顺序区分无效/不参与评分/参与评分。
    /// </summary>
    public sealed class StatsRuleDisplayEntry
    {
        public SeatingRule Rule { get; set; }
        public string InvalidReason { get; set; }
        public bool Scored { get; set; }
        public RuleAnalysis Analysis { get; set; }
    }

    public static class StatsRuleDisplay
    {
        public static List<StatsRuleDisplayEntry> Build(RuleEngine engine, IList<SeatingRule> rules)
        {
            List<StatsRuleDisplayEntry> entries = [];
            if (engine == null || rules == null) return entries;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !engine.IsStandaloneRule(rule)) continue;
                string invalidReason = engine.DescribeInvalidRule(rule);
                if (invalidReason != null)
                {
                    entries.Add(new StatsRuleDisplayEntry
                    {
                        Rule = rule,
                        InvalidReason = invalidReason,
                        Scored = false
                    });
                    continue;
                }
                if (!engine.IsScoredRule(rule))
                {
                    entries.Add(new StatsRuleDisplayEntry
                    {
                        Rule = rule,
                        Scored = false
                    });
                    continue;
                }
                entries.Add(new StatsRuleDisplayEntry
                {
                    Rule = rule,
                    Scored = true,
                    Analysis = engine.AnalyzeRuleUsingCache(rule)
                });
            }
            return entries;
        }
    }
}
