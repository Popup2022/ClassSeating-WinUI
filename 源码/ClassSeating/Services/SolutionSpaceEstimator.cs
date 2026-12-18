using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace ClassSeating.Services
{
    /// <summary>硬约束允许域下可行排座方案的数量级估算结果。</summary>
    public sealed class SolutionSpaceEstimate
    {
        public bool Success { get; set; }
        public bool Feasible { get; set; }
        public bool Exact { get; set; }
        public double Log10Count { get; set; }
        public double Log10Upper { get; set; }
        public string Label { get; set; }
        public string Message { get; set; }
    }

    /// <summary>
    /// 估算在“每名学生只能坐允许座位域内”的硬约束下，互不相同的排座方案总数。
    /// 只统计真实学生的不重复落座方式：空座彼此不可区分，不能把空座当作带标签的虚拟学生
    /// 参与排列（否则会多乘 emptySeats!）。等价于二部图完美匹配数再除以空座数的阶乘。
    /// 受限学生的选择乘积较小时精确枚举；否则用 Knuth 随机游走给出无偏估计。
    /// 只统计座位允许域类硬约束（固定座位/座位范围/前后排限制），
    /// 同桌配对等成对硬约束会进一步减少方案数，结果按“上限”理解。
    /// </summary>
    public static class SolutionSpaceEstimator
    {
        private const long ExactProductCap = 200000;
        private const int SampleWalks = 256;

        /// <param name="domains">每名学生的允许座位下标列表（0 ~ seatCount-1）。</param>
        /// <param name="seatCount">有效座位总数。</param>
        public static SolutionSpaceEstimate Estimate(IReadOnlyList<List<int>> domains, int seatCount, Random random)
        {
            return EstimateCore(domains, seatCount, random, false, CancellationToken.None);
        }

        /// <summary>
        /// 调用方保证每个域非空、无重复且下标都在 0 ~ seatCount-1 内时跳过去重清洗，
        /// 避免大教室满座时重复复制千万级下标。
        /// </summary>
        internal static SolutionSpaceEstimate EstimateClean(IReadOnlyList<List<int>> domains, int seatCount, Random random,
            CancellationToken token = default)
        {
            return EstimateCore(domains, seatCount, random, true, token);
        }

        private static SolutionSpaceEstimate EstimateCore(IReadOnlyList<List<int>> domains, int seatCount,
            Random random, bool alreadyClean, CancellationToken token = default)
        {
            SolutionSpaceEstimate estimate = new();
            int n = domains?.Count ?? 0;
            if (n == 0 || seatCount <= 0 || random == null)
            {
                estimate.Success = false;
                return estimate;
            }

            IReadOnlyList<List<int>> cleaned;
            if (alreadyClean)
            {
                cleaned = domains;
                for (int i = 0; i < n; i++)
                {
                    if (cleaned[i] == null || cleaned[i].Count == 0)
                    {
                        estimate.Success = true;
                        estimate.Feasible = false;
                        estimate.Log10Count = double.NegativeInfinity;
                        estimate.Log10Upper = double.NegativeInfinity;
                        estimate.Label = "无解";
                        estimate.Message = "硬约束可行方案估算：0 种——有学生没有任何允许座位，排座必然违反硬约束。";
                        return estimate;
                    }
                }
            }
            else
            {
                List<List<int>> cleanedList = new(capacity: n);
                foreach (List<int> domain in domains)
                {
                    List<int> copy = domain == null ? [] : domain.Distinct().Where(i => i >= 0 && i < seatCount).ToList();
                    if (copy.Count == 0)
                    {
                        estimate.Success = true;
                        estimate.Feasible = false;
                        estimate.Log10Count = double.NegativeInfinity;
                        estimate.Log10Upper = double.NegativeInfinity;
                        estimate.Label = "无解";
                        estimate.Message = "硬约束可行方案估算：0 种——有学生没有任何允许座位，排座必然违反硬约束。";
                        return estimate;
                    }
                    cleanedList.Add(copy);
                }
                cleaned = cleanedList;
            }

            if (seatCount < n)
            {
                estimate.Success = true;
                estimate.Feasible = false;
                estimate.Log10Count = double.NegativeInfinity;
                estimate.Label = "无解";
                estimate.Message = "硬约束可行方案估算：0 种——学生数超过有效座位数。";
                return estimate;
            }

            double log10Upper = 0;
            foreach (List<int> domain in cleaned) log10Upper += Math.Log10(domain.Count);
            estimate.Log10Upper = log10Upper;

            List<int> restrictedIndexes = [];
            // 允许域覆盖全部座位的“灵活学生”人数；空座不计入，否则方案数会被多乘空座数的阶乘。
            int flexibleCount = 0;
            for (int i = 0; i < n; i++)
            {
                if (cleaned[i].Count < seatCount) restrictedIndexes.Add(i);
                else flexibleCount++;
            }
            restrictedIndexes.Sort((a, b) => cleaned[a].Count.CompareTo(cleaned[b].Count));

            double product = 1;
            bool exact = true;
            foreach (int index in restrictedIndexes)
            {
                product *= cleaned[index].Count;
                if (product > ExactProductCap) { exact = false; break; }
            }

            double log10Count;
            if (exact)
            {
                bool[] used = new bool[seatCount];
                log10Count = CountExactLog10(cleaned, restrictedIndexes, 0, used, 0, flexibleCount, seatCount);
            }
            else
            {
                // 大班硬约束域通常按座位下标升序排列：用位图统计可选座位并按位序选择，
                // 保持随机数调用次数/顺序与逐项扫描完全一致，避免 O(样本×人数×域大小) 扫描。
                ulong[][] domainMasks = BuildSortedDomainMasks(cleaned, restrictedIndexes, seatCount);
                // 超大受限图（如数千人同时受硬域限制）降低样本数，避免可行性预检吞掉全部求解限时；
                // 小规模实例保持 256 次采样，确定性诊断与既有测试口径不变。
                int sampleWalks = (long)restrictedIndexes.Count * seatCount > 500000 ? 32 : SampleWalks;
                double logSum = double.NegativeInfinity;
                for (int walk = 0; walk < sampleWalks; walk++)
                {
                    token.ThrowIfCancellationRequested();
                    double sampleLog = domainMasks != null
                        ? SampleKnuthLog10ByMask(domainMasks, flexibleCount, seatCount, random)
                        : SampleKnuthLog10(cleaned, restrictedIndexes, flexibleCount, seatCount, random);
                    // 走不通的随机游走对应 0 个方案，必须计入分母，否则估计值会被系统性高估。
                    if (!double.IsNegativeInfinity(sampleLog))
                        logSum = AddLog10(logSum, sampleLog);
                }
                log10Count = double.IsNegativeInfinity(logSum)
                    ? double.NegativeInfinity
                    : logSum - Math.Log10(sampleWalks);
            }

            estimate.Success = true;
            estimate.Feasible = log10Count > double.NegativeInfinity;
            estimate.Exact = exact;
            estimate.Log10Count = log10Count;
            estimate.Label = DescribeLabel(log10Count);
            estimate.Message = BuildMessage(estimate);
            return estimate;
        }

        private static string DescribeLabel(double log10Count)
        {
            if (double.IsNegativeInfinity(log10Count)) return "无解";
            if (log10Count < 0.7) return "紧张";
            if (log10Count < 2) return "有限";
            if (log10Count < 5) return "中等";
            if (log10Count < 9) return "充足";
            return "非常充足";
        }

        private static string BuildMessage(SolutionSpaceEstimate estimate)
        {
            if (!estimate.Feasible)
                return "硬约束可行方案估算：0 种。允许域匹配虽成功，但组合层面已无可行排座。";
            string countText = FormatCount(estimate.Log10Count);
            string message = "硬约束可行方案" + (estimate.Exact ? "" : "采样估算") + "："
                + countText + "（" + estimate.Label + "）。"
                + "仅按座位允许域类硬约束估算，同桌配对等成对约束会进一步减少方案数。";
            if (estimate.Log10Count < 2)
                message += "当前可行方案较少，多次排座结果可能较为接近；可考虑放宽部分非必要的硬约束。";
            return message;
        }

        private static string FormatCount(double log10Count)
        {
            if (log10Count < 6)
            {
                double value = Math.Pow(10, log10Count);
                if (value < 10) return "约 " + Math.Max(1, (int)Math.Round(value)) + " 种";
                if (value < 1000) return "约 " + Math.Round(value / 10) * 10 + " 种";
                return "约 " + Math.Round(value / 100) * 100 + " 种";
            }
            return "约 10^" + Math.Round(log10Count, 1) + " 种";
        }

        /// <summary>精确枚举受限学生的互不相同落座方式，再统计灵活学生安排到剩余座位的方式数（对数域，避免大班溢出）。</summary>
        private static double CountExactLog10(IReadOnlyList<List<int>> domains, List<int> restricted, int depth,
            bool[] used, int usedCount, int flexibleCount, int seatCount)
        {
            if (depth == restricted.Count)
                return Log10PermutationCount(seatCount - usedCount, flexibleCount);
            double totalLog = double.NegativeInfinity;
            foreach (int seat in domains[restricted[depth]])
            {
                if (used[seat]) continue;
                used[seat] = true;
                double childLog = CountExactLog10(domains, restricted, depth + 1, used, usedCount + 1,
                    flexibleCount, seatCount);
                used[seat] = false;
                totalLog = AddLog10(totalLog, childLog);
            }
            return totalLog;
        }

        /// <summary>log10(P(m, f)) = log10(m! / (m - f)!)，即可选座位数 m 下安排 f 名真实灵活学生的方式数；空座不参与排列。</summary>
        private static double Log10PermutationCount(int availableSeats, int flexibleCount)
        {
            if (flexibleCount > availableSeats) return double.NegativeInfinity;
            double log = 0;
            for (int i = 0; i < flexibleCount; i++) log += Math.Log10(availableSeats - i);
            return log;
        }

        private static double AddLog10(double logA, double logB)
        {
            if (double.IsNegativeInfinity(logA)) return logB;
            if (double.IsNegativeInfinity(logB)) return logA;
            double max = Math.Max(logA, logB);
            double min = Math.Min(logA, logB);
            return max + Math.Log10(1.0 + Math.Pow(10.0, min - max));
        }


        /// <summary>
        /// 为升序排列的受限学生域构建座位位图；仅当全部受限域严格递增时启用快速路径，
        /// 其余（乱序域）仍走原始逐项扫描，保证估算结果与随机序列不变。
        /// </summary>
        private static ulong[][] BuildSortedDomainMasks(IReadOnlyList<List<int>> domains,
            List<int> restricted, int seatCount)
        {
            if (restricted == null || restricted.Count == 0) return null;
            int words = (seatCount + 63) / 64;
            ulong[][] masks = new ulong[restricted.Count][];
            for (int depth = 0; depth < restricted.Count; depth++)
            {
                List<int> domain = domains[restricted[depth]];
                ulong[] mask = new ulong[words];
                int previous = -1;
                foreach (int seat in domain)
                {
                    if (seat <= previous || seat < 0 || seat >= seatCount) return null;
                    previous = seat;
                    mask[seat >> 6] |= 1UL << (seat & 63);
                }
                masks[depth] = mask;
            }
            return masks;
        }

        /// <summary>
        /// 位图版 Knuth 采样：每个深度仍只调用一次 random.Next(available)，选取域顺序中
        /// 第 pickIndex 个未使用座位，和 SampleKnuthLog10 的输出逐位一致。
        /// </summary>
        private static double SampleKnuthLog10ByMask(ulong[][] domainMasks, int flexibleCount,
            int seatCount, Random random)
        {
            int words = (seatCount + 63) / 64;
            ulong[] used = new ulong[words];
            double log = 0;
            for (int depth = 0; depth < domainMasks.Length; depth++)
            {
                ulong[] mask = domainMasks[depth];
                int available = 0;
                for (int w = 0; w < words; w++)
                    available += BitOperations.PopCount(mask[w] & ~used[w]);
                if (available == 0) return double.NegativeInfinity;
                log += Math.Log10(available);
                int pickIndex = random.Next(available);
                int chosen = -1;
                for (int w = 0; w < words; w++)
                {
                    ulong availableBits = mask[w] & ~used[w];
                    int count = BitOperations.PopCount(availableBits);
                    if (pickIndex >= count)
                    {
                        pickIndex -= count;
                        continue;
                    }
                    ulong bits = availableBits;
                    while (pickIndex-- > 0) bits &= bits - 1;
                    chosen = (w << 6) + BitOperations.TrailingZeroCount(bits);
                    break;
                }
                if (chosen < 0) return double.NegativeInfinity;
                used[chosen >> 6] |= 1UL << (chosen & 63);
            }
            double permutationLog = Log10PermutationCount(seatCount - domainMasks.Length, flexibleCount);
            if (double.IsNegativeInfinity(permutationLog)) return double.NegativeInfinity;
            return log + permutationLog;
        }

        /// <summary>
        /// Knuth 随机游走无偏估计（对数域）：只随机采样受限学生的落座分支，
        /// 灵活学生的完成数可由剩余座位直接得出，方差更小。
        /// </summary>
        private static double SampleKnuthLog10(IReadOnlyList<List<int>> domains, List<int> restricted,
            int flexibleCount, int seatCount, Random random)
        {
            bool[] used = new bool[seatCount];
            double log = 0;
            for (int depth = 0; depth < restricted.Count; depth++)
            {
                List<int> domain = domains[restricted[depth]];
                int available = 0;
                foreach (int seat in domain)
                    if (!used[seat]) available++;
                if (available == 0) return double.NegativeInfinity;
                log += Math.Log10(available);
                int pickIndex = random.Next(available);
                int chosen = -1;
                foreach (int seat in domain)
                {
                    if (used[seat]) continue;
                    if (pickIndex == 0)
                    {
                        chosen = seat;
                        break;
                    }
                    pickIndex--;
                }
                used[chosen] = true;
            }
            double permutationLog = Log10PermutationCount(seatCount - restricted.Count, flexibleCount);
            if (double.IsNegativeInfinity(permutationLog)) return double.NegativeInfinity;
            return log + permutationLog;
        }
    }
}
