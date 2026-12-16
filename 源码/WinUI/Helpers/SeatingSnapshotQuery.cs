using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 快照历史列表的纯查询逻辑：关键词/硬约束筛选与时间/名称/质量排序。
    /// 抽离为纯函数便于回归测试，不依赖界面控件。
    /// </summary>
    public static class SeatingSnapshotQuery
    {
        public static List<int> DisplayIndices(IList<SeatingSnapshot> snapshots, string keyword,
            int filter, int sortMode, bool descending)
        {
            List<int> result = [];
            if (snapshots == null) return result;
            keyword = (keyword ?? "").Trim();
            Regex regex = null;
            if (keyword.Length > 0)
            {
                try
                {
                    regex = new Regex(keyword, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(50));
                }
                catch (ArgumentException)
                {
                    regex = null;
                }
            }

            for (int i = 0; i < snapshots.Count; i++)
            {
                SeatingSnapshot snap = snapshots[i];
                if (keyword.Length > 0 && !Matches(snap, keyword, regex)) continue;
                int unmet = HardUnmet(snap);
                if (filter == 1 && unmet <= 0) continue;
                if (filter == 2 && unmet > 0) continue;
                result.Add(i);
            }

            result.Sort((a, b) =>
            {
                SeatingSnapshot sa = snapshots[a];
                SeatingSnapshot sb = snapshots[b];
                if (sortMode == 0)
                {
                    // 快照按新→旧存储：降序保持最新在前，升序反过来。
                    int cmpTime = a.CompareTo(b);
                    return descending ? cmpTime : -cmpTime;
                }
                if (sortMode == 1)
                {
                    int cmpName = string.Compare(sa?.Name, sb?.Name, StringComparison.CurrentCultureIgnoreCase);
                    if (cmpName != 0) return descending ? -cmpName : cmpName;
                    return a.CompareTo(b);
                }
                // 缺少评价统计的快照始终排在最后（无论升序/降序）。
                bool hasA = HasStats(sa);
                bool hasB = HasStats(sb);
                if (hasA != hasB) return hasA ? -1 : 1;
                int qualityCmp = 0;
                if (hasA)
                {
                    // 定义“质量更高”为正：总罚分越低越好、未满足硬约束越少越好、软约束满足率越高越好。
                    if (sortMode == 2)
                        qualityCmp = ScoreRank(sb).CompareTo(ScoreRank(sa));
                    else if (sortMode == 3)
                        qualityCmp = HardUnmet(sb).CompareTo(HardUnmet(sa));
                    else if (sortMode == 4)
                    {
                        // 没有软约束统计的快照（例如只评价过硬约束）在满足率排序中始终置后，
                        // 不能把 SoftRateRank 的 int.MaxValue 当成“满足率最高”。
                        bool softA = sa != null && sa.SoftTotal > 0;
                        bool softB = sb != null && sb.SoftTotal > 0;
                        if (softA != softB) return softA ? -1 : 1;
                        if (softA)
                            qualityCmp = SoftRateRank(sa).CompareTo(SoftRateRank(sb));
                    }
                }
                // qualityCmp > 0 表示 a 的质量更高；降序时应让 a 排在前面（比较器返回负值）。
                if (qualityCmp != 0) return descending ? -qualityCmp : qualityCmp;
                return a.CompareTo(b);
            });
            return result;
        }

        public static bool HasStats(SeatingSnapshot snap)
        {
            return snap != null && snap.HardTotal + snap.SoftTotal > 0;
        }

        public static bool Matches(SeatingSnapshot snap, string keyword, Regex regex)
        {
            string name = snap?.Name ?? "";
            string description = snap?.Description ?? "";
            if (regex != null)
            {
                try
                {
                    return regex.IsMatch(name) || regex.IsMatch(description);
                }
                catch (RegexMatchTimeoutException)
                {
                }
            }
            return name.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0
                || description.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static int HardUnmet(SeatingSnapshot snap)
        {
            if (snap == null || snap.HardTotal <= 0) return 0;
            int unmet = snap.HardTotal - snap.HardSatisfied;
            return unmet < 0 ? 0 : unmet;
        }

        public static int ScoreRank(SeatingSnapshot snap)
        {
            return HasStats(snap) ? snap.TotalScore : int.MaxValue;
        }

        public static int SoftRateRank(SeatingSnapshot snap)
        {
            if (snap == null || snap.SoftTotal <= 0) return int.MaxValue;
            int satisfied = Math.Max(0, Math.Min(snap.SoftTotal, snap.SoftSatisfied));
            return (int)Math.Round(10000.0 * satisfied / snap.SoftTotal);
        }

        /// <summary>
        /// 为预览某个快照构建历史列表：只保留比预览快照更旧（或同时间但位于快照列表更后）且排除自身的快照，
        /// 并按预览布局对最近连续相同布局做前缀去重，避免把自身或更新快照当作“上一次”。
        /// </summary>
        public static List<SeatingSnapshot> BuildPreviewHistory(IList<SeatingSnapshot> snapshots, int previewIndex)
        {
            return BuildHistoryBefore(snapshots, previewIndex);
        }

        /// <summary>
        /// 构建某个锚点快照之前（更旧）的历史列表：排除锚点自身与更新快照，
        /// 以锚点布局为基准跳过最近连续相同布局的快照，保留输入列表的新→旧顺序。
        /// </summary>
        public static List<SeatingSnapshot> BuildHistoryBefore(IList<SeatingSnapshot> snapshots, int anchorIndex)
        {
            List<SeatingSnapshot> history = [];
            if (snapshots == null || anchorIndex < 0 || anchorIndex >= snapshots.Count) return history;
            SeatingSnapshot anchor = snapshots[anchorIndex];
            if (anchor == null) return history;

            DateTime anchorTime = anchor.CreateTime;
            bool contentPrefix = true;
            Dictionary<long, string> anchorPositions = null;
            HashSet<long> matchedPositions = null;
            bool anchorIndexBuilt = false;
            bool anchorIndexValid = false;
            int anchorCount = 0;
            for (int i = 0; i < snapshots.Count; i++)
            {
                if (i == anchorIndex) continue;
                SeatingSnapshot candidate = snapshots[i];
                if (candidate == null || ReferenceEquals(candidate, anchor)) continue;
                bool older = candidate.CreateTime < anchorTime
                    || (candidate.CreateTime == anchorTime && i > anchorIndex);
                if (!older) continue;
                if (contentPrefix)
                {
                    if (!anchorIndexBuilt)
                    {
                        anchorIndexBuilt = true;
                        anchorIndexValid = TryBuildPositionMap(anchor.Assignments, out anchorPositions);
                        if (anchorIndexValid)
                        {
                            anchorCount = anchor.Assignments?.Count ?? 0;
                            matchedPositions = anchorCount > 0 ? new HashSet<long>(anchorCount) : null;
                        }
                    }
                    if (anchorIndexValid
                        && SameLayoutWithPositionIndex(candidate.Assignments, anchorCount,
                            anchorPositions, matchedPositions))
                        continue;
                }
                contentPrefix = false;
                history.Add(candidate);
            }
            return history;
        }

        private static bool TryBuildPositionMap(List<StudentSeatPair> pairs,
            out Dictionary<long, string> positions)
        {
            positions = null;
            if (pairs == null)
            {
                positions = [];
                return true;
            }
            Dictionary<long, string> map = new(pairs.Count);
            foreach (StudentSeatPair pair in pairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!map.TryAdd(key, pair.StudentId)) return false;
            }
            positions = map;
            return true;
        }

        private static bool SameLayoutWithPositionIndex(List<StudentSeatPair> candidatePairs,
            int expectedCount, Dictionary<long, string> anchorPositions, HashSet<long> matchedPositions)
        {
            if ((candidatePairs?.Count ?? 0) != expectedCount) return false;
            if (expectedCount == 0) return true;
            matchedPositions.Clear();
            foreach (StudentSeatPair pair in candidatePairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!anchorPositions.TryGetValue(key, out string studentId)
                    || !string.Equals(studentId, pair.StudentId, StringComparison.Ordinal))
                    return false;
                if (!matchedPositions.Add(key)) return false;
            }
            return true;
        }

        /// <summary>
        /// 比较两个快照的座位布局是否相同（学生与位置逐项对应，忽略记录顺序）。
        /// 用于历史快照前缀去重；含空记录或重复位置时保守返回 false。
        /// </summary>
        public static bool SameLayout(SeatingSnapshot left, SeatingSnapshot right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null) return false;
            List<StudentSeatPair> leftPairs = left.Assignments ?? [];
            List<StudentSeatPair> rightPairs = right.Assignments ?? [];
            if (leftPairs.Count != rightPairs.Count) return false;
            Dictionary<long, string> positions = new(leftPairs.Count);
            foreach (StudentSeatPair pair in leftPairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!positions.TryAdd(key, pair.StudentId)) return false;
            }
            foreach (StudentSeatPair pair in rightPairs)
            {
                if (pair == null) return false;
                long key = ((long)pair.Row << 32) | (uint)pair.Column;
                if (!positions.TryGetValue(key, out string studentId)
                    || !string.Equals(studentId, pair.StudentId, StringComparison.Ordinal))
                    return false;
                positions.Remove(key);
            }
            return positions.Count == 0;
        }
    }
}
