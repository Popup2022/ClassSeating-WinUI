using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    [Serializable]
    public class ObjectiveLevelSummary
    {
        public RulePriority Priority { get; set; }
        public int UnmetCount { get; set; }
        public double DeviationSum { get; set; }
        public double WorstDeviation { get; set; }

        public ObjectiveLevelSummary Clone()
        {
            return new ObjectiveLevelSummary
            {
                Priority = Priority,
                UnmetCount = UnmetCount,
                DeviationSum = DeviationSum,
                WorstDeviation = WorstDeviation
            };
        }
    }

    [Serializable]
    public class ObjectiveVector : IComparable<ObjectiveVector>
    {
        /// <summary>同层偏差比较容差；未满足规则数始终严格比较。</summary>
        public const double ComparisonTolerance = 0.001;

        private static readonly RulePriority[] PriorityOrder =
        [
            RulePriority.Hard, RulePriority.High, RulePriority.Medium, RulePriority.Low
        ];

        public List<ObjectiveLevelSummary> Levels { get; set; }

        public ObjectiveVector()
        {
            Levels =
            [
                new ObjectiveLevelSummary { Priority = RulePriority.Hard },
                new ObjectiveLevelSummary { Priority = RulePriority.High },
                new ObjectiveLevelSummary { Priority = RulePriority.Medium },
                new ObjectiveLevelSummary { Priority = RulePriority.Low }
            ];
        }

        public ObjectiveVector(IEnumerable<ObjectiveLevelSummary> levels) : this()
        {
            if (levels == null) return;
            foreach (ObjectiveLevelSummary level in levels)
            {
                if (level == null) continue;
                int index = (int)level.Priority;
                if (index < 0 || index >= Levels.Count) continue;
                Levels[index] = level.Clone();
            }
        }

        public ObjectiveLevelSummary this[int index]
        {
            get { return Levels[index]; }
            set { Levels[index] = value; }
        }

        public ObjectiveLevelSummary this[RulePriority priority]
        {
            get { return Levels[(int)priority]; }
            set { Levels[(int)priority] = value; }
        }

        public ObjectiveVector Clone()
        {
            return new ObjectiveVector(Levels);
        }

        public int CompareTo(ObjectiveVector other)
        {
            if (ReferenceEquals(this, other)) return 0;
            if (other == null) return 1;
            // Hard 层必须与求解器 CompareScoreWithSoftTiebreak 一致按精确字典序比较，
            // 不能被软层的容差规则反向压过；软层仍使用容差比较并用精确比较防止中性漂移。
            int hard = CompareLevelSummariesExact(
                FindLevel(this, RulePriority.Hard), FindLevel(other, RulePriority.Hard));
            if (hard != 0) return hard;
            int deferredSign = 0;
            foreach (RulePriority priority in PriorityOrder)
            {
                if (priority == RulePriority.Hard) continue;
                ObjectiveLevelSummary left = FindLevel(this, priority);
                ObjectiveLevelSummary right = FindLevel(other, priority);
                int result = CompareLevelSummaries(left, right);
                if (result != 0) return result;
                int exact = CompareLevelSummariesExact(left, right);
                if (exact != 0 && deferredSign == 0) deferredSign = exact;
            }
            return deferredSign;
        }

        private static ObjectiveLevelSummary FindLevel(ObjectiveVector vector, RulePriority priority)
        {
            if (vector?.Levels == null) return null;
            foreach (ObjectiveLevelSummary level in vector.Levels)
                if (level != null && level.Priority == priority) return level;
            return null;
        }

        /// <summary>按未满足数、偏差和、最坏偏差依次比较同一优先级层。</summary>
        public static int CompareLevelSummaries(ObjectiveLevelSummary left, ObjectiveLevelSummary right)
        {
            int comparison = (left?.UnmetCount ?? 0).CompareTo(right?.UnmetCount ?? 0);
            if (comparison != 0) return comparison;
            comparison = CompareValue(left?.DeviationSum ?? 0, right?.DeviationSum ?? 0);
            if (comparison != 0) return comparison;
            return CompareValue(left?.WorstDeviation ?? 0, right?.WorstDeviation ?? 0);
        }

        /// <summary>不做容差折扣的层比较，仅在所有层都无实质差异时防止中性漂移。</summary>
        public static int CompareLevelSummariesExact(ObjectiveLevelSummary left, ObjectiveLevelSummary right)
        {
            int comparison = (left?.UnmetCount ?? 0).CompareTo(right?.UnmetCount ?? 0);
            if (comparison != 0) return comparison;
            comparison = CompareExactValue(left?.DeviationSum ?? 0, right?.DeviationSum ?? 0);
            return comparison != 0 ? comparison : CompareExactValue(left?.WorstDeviation ?? 0, right?.WorstDeviation ?? 0);
        }

        private static int CompareExactValue(double left, double right)
        {
            if (left == right) return 0;
            if (double.IsNaN(left)) return double.IsNaN(right) ? 0 : 1;
            if (double.IsNaN(right)) return -1;
            return left < right ? -1 : 1;
        }

        /// <summary>求解器、Pareto 与 GA 共用的偏差比较口径。</summary>
        public static int CompareValue(double left, double right)
        {
            if (left == right) return 0;
            if (double.IsNaN(left)) return double.IsNaN(right) ? 0 : 1;
            if (double.IsNaN(right)) return -1;
            if (Math.Abs(left - right) < ComparisonTolerance) return 0;
            return left < right ? -1 : 1;
        }
    }

    [Serializable]
    public class SolveProgress
    {
        public string Stage { get; set; }
        public int Iterations { get; set; }
        public long Evaluations { get; set; }
        public int GaGenerations { get; set; }
        public int ParetoSize { get; set; }
        public int Randomness { get; set; }
        public double Temperature { get; set; }
        public long ElapsedMilliseconds { get; set; }
        public int HardUnmet { get; set; }
        public int HighUnmet { get; set; }
        public int MediumUnmet { get; set; }
        public int LowUnmet { get; set; }
        public string Message { get; set; }
    }
}
