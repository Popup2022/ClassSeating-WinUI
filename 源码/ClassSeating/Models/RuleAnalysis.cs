using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>单条规则的量化评价结果，用于区分严格达标与宽泛规则的实际满足程度。</summary>
    [Serializable]
    public class RuleAnalysis
    {
        public string RuleId { get; set; }
        public string RuleName { get; set; }
        public string Description { get; set; }
        public RulePriority Priority { get; set; }
        public bool IsHard { get; set; }
        public bool IsScored { get; set; }
        public bool IsSatisfied { get; set; }
        public bool IsGraded { get; set; }
        public double Deviation { get; set; }
        public double SatisfactionPercentage => Math.Round((1.0 - Math.Clamp(Deviation, 0.0, 1.0)) * 100.0, 1);
        public int EvaluatedCount { get; set; }
        public int IssueCount { get; set; }
        public string MetricLabel { get; set; }
        public string Explanation { get; set; }
        public List<SeatRef> Seats { get; set; } = [];

        public string GetMetricText()
        {
            return EvaluatedCount > 0
                ? IssueCount + "/" + EvaluatedCount + " " + (MetricLabel ?? "")
                : "";
        }
    }
}
