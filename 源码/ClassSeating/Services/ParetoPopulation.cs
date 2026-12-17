using System;
using System.Collections.Generic;
using System.Linq;
using ClassSeating.Models;

namespace ClassSeating.Services
{
    internal sealed class GenomeEntry
    {
        public int[] Genome;
        public ObjectiveVector Objective;
        public ulong Hash;
    }

    internal sealed class ParetoPopulation
    {
        private readonly int _genomeLength;
        private readonly int _capacity;
        private readonly List<GenomeEntry> _entries = [];
        private int _peak;

        public ParetoPopulation(int genomeLength, int capacity = 24)
        {
            _genomeLength = Math.Max(1, genomeLength);
            _capacity = Math.Max(2, capacity);
        }

        public int Count => _entries.Count;
        public int PeakCount => _peak;

        public bool Add(int[] genome, ObjectiveVector objective, ObjectiveVector globalBest)
        {
            if (!IsValidGenome(genome) || objective == null || !IsCompatible(objective, globalBest))
                return false;

            GenomeEntry candidate = new()
            {
                Genome = (int[])genome.Clone(),
                Objective = objective.Clone(),
                Hash = ComputeHash(genome)
            };

            for (int i = _entries.Count - 1; i >= 0; i--)
            {
                GenomeEntry existing = _entries[i];
                if (SameGenome(existing.Genome, candidate.Genome))
                    return false;
                if (Dominates(existing.Objective, candidate.Objective, FocusLevel(globalBest)))
                {
                    return false;
                }
                if (Dominates(candidate.Objective, existing.Objective, FocusLevel(globalBest)))
                    _entries.RemoveAt(i);
            }

            _entries.Add(candidate);
            _peak = Math.Max(_peak, _entries.Count);
            Prune(globalBest);
            return true;
        }

        public GenomeEntry Best()
        {
            GenomeEntry best = null;
            foreach (GenomeEntry entry in _entries)
            {
                if (best == null || entry.Objective.CompareTo(best.Objective) < 0
                    || (entry.Objective.CompareTo(best.Objective) == 0 && entry.Hash < best.Hash))
                    best = entry;
            }
            return best == null ? null : Clone(best);
        }

        public List<int[]> ToGenomes()
        {
            List<GenomeEntry> ordered = [.. _entries];
            ordered.Sort((a, b) =>
            {
                int compare = a.Objective.CompareTo(b.Objective);
                return compare != 0 ? compare : a.Hash.CompareTo(b.Hash);
            });
            List<int[]> result = [];
            foreach (GenomeEntry entry in ordered)
                result.Add((int[])entry.Genome.Clone());
            return result;
        }

        public (int[] First, int[] Second) SelectParents(Random random, int randomness)
        {
            if (_entries.Count == 0) return (null, null);
            random ??= new Random(0);
            List<GenomeEntry> ordered = [.. _entries];
            ordered.Sort((a, b) =>
            {
                int compare = a.Objective.CompareTo(b.Objective);
                return compare != 0 ? compare : a.Hash.CompareTo(b.Hash);
            });
            if (_entries.Count == 1 || randomness <= 0)
                return ((int[])ordered[0].Genome.Clone(), (int[])ordered[Math.Min(1, ordered.Count - 1)].Genome.Clone());

            GenomeEntry first = Tournament(ordered, random);
            // 只允许一次有界锦标赛；不能靠无界 while 等待另一个不同父代。
            List<GenomeEntry> secondPool = ordered.FindAll(entry => !ReferenceEquals(entry, first));
            GenomeEntry second = secondPool.Count == 0 ? first : Tournament(secondPool, random);
            return ((int[])first.Genome.Clone(), (int[])second.Genome.Clone());
        }

        public void Clear()
        {
            _entries.Clear();
            _peak = 0;
        }

        private GenomeEntry Tournament(List<GenomeEntry> ordered, Random random)
        {
            int size = Math.Min(3, ordered.Count);
            GenomeEntry best = ordered[random.Next(ordered.Count)];
            for (int i = 1; i < size; i++)
            {
                GenomeEntry candidate = ordered[random.Next(ordered.Count)];
                if (candidate.Objective.CompareTo(best.Objective) < 0) best = candidate;
            }
            return best;
        }

        private void Prune(ObjectiveVector globalBest)
        {
            if (_entries.Count <= _capacity) return;
            int focus = FocusLevel(globalBest);
            // 以条目引用为键，避免基因组哈希碰撞时分数互相覆盖。
            Dictionary<GenomeEntry, double> scores = [];
            foreach (GenomeEntry entry in _entries)
            {
                double crowding = Crowding(entry, focus);
                double nearest = 1.0;
                foreach (GenomeEntry other in _entries)
                {
                    if (ReferenceEquals(other, entry)) continue;
                    double distance = Hamming(entry.Genome, other.Genome) / (double)_genomeLength;
                    if (distance < nearest) nearest = distance;
                }
                scores[entry] = crowding + nearest * 0.35;
            }

            GenomeEntry best = Best();
            _entries.Sort((a, b) =>
            {
                int compare = scores[b].CompareTo(scores[a]);
                if (compare != 0) return compare;
                compare = a.Objective.CompareTo(b.Objective);
                return compare != 0 ? compare : a.Hash.CompareTo(b.Hash);
            });
            if (_entries.Count > _capacity) _entries.RemoveRange(_capacity, _entries.Count - _capacity);
            if (best != null && !_entries.Any(entry => SameGenome(entry.Genome, best.Genome)))
                _entries[_entries.Count - 1] = best;
        }

        private double Crowding(GenomeEntry entry, int focus)
        {
            if (_entries.Count <= 2) return 1.0;
            double[] values = [entry.Objective[focus].UnmetCount, entry.Objective[focus].DeviationSum, entry.Objective[focus].WorstDeviation];
            double total = 0;
            for (int metric = 0; metric < values.Length; metric++)
            {
                List<GenomeEntry> sorted = [.. _entries];
                sorted.Sort((a, b) => Metric(a.Objective[focus], metric).CompareTo(Metric(b.Objective[focus], metric)));
                int index = sorted.FindIndex(item => ReferenceEquals(item, entry));
                if (index <= 0 || index >= sorted.Count - 1) { total += 1; continue; }
                double before = Metric(sorted[index - 1].Objective[focus], metric);
                double after = Metric(sorted[index + 1].Objective[focus], metric);
                double min = Metric(sorted[0].Objective[focus], metric);
                double max = Metric(sorted[^1].Objective[focus], metric);
                total += max - min <= 1e-12 ? 0 : (after - before) / (max - min);
            }
            return total / values.Length;
        }

        private static double Metric(ObjectiveLevelSummary level, int index)
        {
            return index switch { 0 => level.UnmetCount, 1 => level.DeviationSum, _ => level.WorstDeviation };
        }

        private bool IsCompatible(ObjectiveVector objective, ObjectiveVector globalBest)
        {
            if (globalBest == null) return true;
            // Hard 层严格精确比较，容差只用于软层同层非支配。
            if (ObjectiveVector.CompareLevelSummariesExact(objective[0], globalBest[0]) > 0) return false;
            int focus = FocusLevel(globalBest);
            for (int level = 0; level < focus; level++)
                if (CompareLevel(objective[level], globalBest[level]) != 0) return false;
            return true;
        }

        private static int FocusLevel(ObjectiveVector best)
        {
            if (best == null) return 0;
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
                if (best[level].UnmetCount > 0) return level;
            return RuleEngine.PriorityLevelCount - 1;
        }

        private static bool Dominates(ObjectiveVector left, ObjectiveVector right, int focus)
        {
            bool better = false;
            for (int metric = 0; metric < 3; metric++)
            {
                int compare = ObjectiveVector.CompareValue(Metric(left[focus], metric), Metric(right[focus], metric));
                if (compare > 0) return false;
                if (compare < 0) better = true;
            }
            return better;
        }

        private static int CompareLevel(ObjectiveLevelSummary left, ObjectiveLevelSummary right)
        {
            return ObjectiveVector.CompareLevelSummaries(left, right);
        }

        private bool IsValidGenome(int[] genome)
        {
            return genome != null && genome.Length == _genomeLength;
        }

        private static GenomeEntry Clone(GenomeEntry entry)
        {
            return new GenomeEntry { Genome = (int[])entry.Genome.Clone(), Objective = entry.Objective.Clone(), Hash = entry.Hash };
        }

        private static int Hamming(int[] left, int[] right)
        {
            int count = 0;
            for (int i = 0; i < Math.Min(left.Length, right.Length); i++)
                if (left[i] != right[i]) count++;
            return count;
        }

        private static bool SameGenome(int[] left, int[] right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Length != right.Length) return false;
            for (int i = 0; i < left.Length; i++)
                if (left[i] != right[i]) return false;
            return true;
        }

        private static ulong ComputeHash(int[] genome)
        {
            ulong hash = 1469598103934665603;
            foreach (int token in genome)
            {
                hash ^= (uint)token;
                hash *= 1099511628211;
            }
            return hash;
        }
    }
}
