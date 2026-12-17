using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using ClassSeating.Models;

namespace ClassSeating.Services
{
    internal sealed class GeneticSearchResult
    {
        public int[] BestGenome;
        public ObjectiveVector BestObjective;
        public int Generations;
        public long Evaluations;
        public int Improvements;
        public int ParetoPeak;
    }

    internal static class GeneticSeatingSearch
    {
        public static GeneticSearchResult Run(
            int activeSeatCount,
            int studentCount,
            IReadOnlyList<int[]> seeds,
            ObjectiveVector globalBest,
            Func<int[], ObjectiveVector> evaluateGenome,
            Func<int[], bool> isGenomeValid,
            Func<IReadOnlyCollection<int>> getOffenderSeatIndices,
            Func<int, IReadOnlyList<int>> getCandidateTargets,
            int randomness,
            Random random,
            int maxGenerations,
            long maxEvaluations,
            Func<bool> canContinue,
            Action<string, int, int> progress,
            CancellationToken token)
        {
            if (activeSeatCount < studentCount || studentCount <= 0 || evaluateGenome == null || isGenomeValid == null)
                return new GeneticSearchResult { BestObjective = globalBest?.Clone() ?? new ObjectiveVector() };

            random ??= new Random(0);
            randomness = Math.Clamp(randomness, 0, 100);
            int populationSize = activeSeatCount > 240 ? 12 : 16;
            maxGenerations = Math.Clamp(maxGenerations, 0, activeSeatCount > 240 ? 4 : 8);
            maxEvaluations = Math.Max(0, maxEvaluations);
            ParetoPopulation population = new(activeSeatCount, populationSize);
            GeneticSearchResult result = new()
            {
                BestObjective = globalBest?.Clone() ?? new ObjectiveVector(),
                Evaluations = 0
            };

            ObjectiveVector Evaluate(int[] genome)
            {
                if (result.Evaluations >= maxEvaluations || (canContinue != null && !canContinue())) return null;
                token.ThrowIfCancellationRequested();
                if (!IsPermutation(genome, activeSeatCount, studentCount) || !isGenomeValid(genome)) return null;
                result.Evaluations++;
                ObjectiveVector objective = evaluateGenome(genome);
                if (objective == null || !IsHardNotWorse(objective, result.BestObjective)) return null;
                population.Add(genome, objective, result.BestObjective);
                if (result.BestObjective == null || objective.CompareTo(result.BestObjective) < 0)
                {
                    result.BestObjective = objective.Clone();
                    result.BestGenome = (int[])genome.Clone();
                    result.Improvements++;
                }
                return objective;
            }

            if (seeds != null)
            {
                foreach (int[] seed in seeds)
                {
                    if (result.Evaluations >= maxEvaluations || (canContinue != null && !canContinue())) break;
                    if (seed != null) Evaluate(seed);
                }
            }

            progress?.Invoke("遗传搜索", 0, population.Count);
            for (int generation = 1; generation <= maxGenerations && result.Evaluations < maxEvaluations
                && (canContinue == null || canContinue()); generation++)
            {
                token.ThrowIfCancellationRequested();
                result.Generations = generation;
                (int[] first, int[] second) = population.SelectParents(random, randomness);
                if (first == null || second == null) break;

                int[] child = Crossover(first, second, random, randomness);
                if (!IsPermutation(child, activeSeatCount, studentCount) || !isGenomeValid(child))
                    child = (int[])first.Clone();
                if (randomness > 0 && Chance(random, 0.55, randomness))
                    child = Mutate(child, studentCount, getOffenderSeatIndices, getCandidateTargets,
                        isGenomeValid, random, randomness);

                ObjectiveVector childObjective = Evaluate(child);
                if (childObjective != null && result.Evaluations < maxEvaluations)
                {
                    int[] champion = (int[])child.Clone();
                    for (int polish = 0; polish < 4 && result.Evaluations < maxEvaluations
                        && (canContinue == null || canContinue()); polish++)
                    {
                        token.ThrowIfCancellationRequested();
                        if (randomness <= 0 || !Chance(random, 0.85, randomness)) break;
                        int[] trial = Mutate(champion, studentCount, getOffenderSeatIndices,
                            getCandidateTargets, isGenomeValid, random, randomness);
                        if (trial == null) break;
                        ObjectiveVector trialObjective = Evaluate(trial);
                        if (trialObjective != null && trialObjective.CompareTo(childObjective) < 0)
                        {
                            champion = trial;
                            childObjective = trialObjective;
                        }
                    }
                }

                result.ParetoPeak = Math.Max(result.ParetoPeak, population.PeakCount);
                progress?.Invoke("遗传搜索", generation, population.Count);
                if ((generation & 1) == 0) token.ThrowIfCancellationRequested();
            }

            result.ParetoPeak = Math.Max(result.ParetoPeak, population.PeakCount);
            return result;
        }

        private static int[] Crossover(int[] first, int[] second, Random random, int randomness)
        {
            int length = first.Length;
            int left = randomness <= 0 ? length / 3 : random.Next(length);
            int right = randomness <= 0 ? length * 2 / 3 : random.Next(length);
            if (left > right) (left, right) = (right, left);
            if (left == right) right = Math.Min(length - 1, right + 1);

            int[] child = new int[length];
            Array.Fill(child, -1);
            bool[] used = new bool[length];
            for (int i = left; i <= right; i++)
            {
                child[i] = first[i];
                used[first[i]] = true;
            }

            int write = (right + 1) % length;
            int read = (right + 1) % length;
            for (int count = 0; count < length; count++)
            {
                int token = second[read];
                read = (read + 1) % length;
                if (used[token]) continue;
                while (child[write] != -1) write = (write + 1) % length;
                child[write] = token;
                used[token] = true;
                write = (write + 1) % length;
            }
            return child;
        }

        private static int[] Mutate(
            int[] genome,
            int studentCount,
            Func<IReadOnlyCollection<int>> getOffenderSeatIndices,
            Func<int, IReadOnlyList<int>> getCandidateTargets,
            Func<int[], bool> isGenomeValid,
            Random random,
            int randomness)
        {
            if (genome == null || genome.Length < 2) return null;
            IReadOnlyCollection<int> offenders = getOffenderSeatIndices?.Invoke();
            List<int> sources = offenders != null && offenders.Count > 0 ? offenders.ToList() : null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                int source = sources != null && sources.Count > 0 && Chance(random, 0.84, randomness)
                    ? sources[random.Next(sources.Count)]
                    : random.Next(genome.Length);
                if (source < 0 || source >= genome.Length) continue;
                IReadOnlyList<int> targets = getCandidateTargets?.Invoke(source);
                if (targets == null || targets.Count == 0) continue;
                int target = targets[random.Next(targets.Count)];
                if (target < 0 || target >= genome.Length || target == source) continue;

                int[] trial = (int[])genome.Clone();
                if (trial.Length >= 3 && Chance(random, 0.18, randomness))
                {
                    int third = random.Next(trial.Length);
                    if (third == source || third == target) continue;
                    (trial[source], trial[third], trial[target]) = (trial[target], trial[source], trial[third]);
                }
                else
                {
                    (trial[source], trial[target]) = (trial[target], trial[source]);
                }
                if (isGenomeValid(trial)) return trial;
            }
            return null;
        }

        private static bool IsPermutation(int[] genome, int seatCount, int studentCount)
        {
            if (genome == null || genome.Length != seatCount) return false;
            bool[] seen = new bool[seatCount];
            foreach (int token in genome)
            {
                if (token < 0 || token >= seatCount || seen[token]) return false;
                seen[token] = true;
            }
            for (int student = 0; student < studentCount; student++)
                if (!seen[student]) return false;
            return true;
        }

        private static bool IsHardNotWorse(ObjectiveVector candidate, ObjectiveVector best)
        {
            if (best == null) return true;
            // Hard 层精确比较：不允许以小于 ComparisonTolerance 的偏差劣化进入 GA 最佳候选。
            return ObjectiveVector.CompareLevelSummariesExact(candidate[0], best[0]) <= 0;
        }

        private static bool Chance(Random random, double probability, int randomness)
        {
            return randomness > 0 && random.NextDouble() < probability * randomness / 100.0;
        }
    }
}
