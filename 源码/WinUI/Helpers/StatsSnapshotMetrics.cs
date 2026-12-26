using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>跨快照指标类型（排号 1 为靠讲台第一排，列号 1 为最左列）。</summary>
    public enum SnapshotMetricKind
    {
        RowNo,
        ColumnNo,
        DistanceTo,
        RowGapTo,
        ColumnGapTo
    }

    /// <summary>
    /// 跨快照指标计算（纯函数）：与公平统计/规则引擎口径一致，快照中停在用座位上的
    /// 学生记录视为未入座，不参与排号、列号、距离与全班平均计算。
    /// </summary>
    public static class StatsSnapshotMetrics
    {
        public static bool IsActiveAssignment(SeatingSnapshot snapshot, StudentSeatPair pair)
        {
            if (snapshot == null || pair == null) return false;
            return !snapshot.IsSeatInactive(pair.Row, pair.Column, snapshot.Columns);
        }

        /// <summary>快照是否至少有一条有效入座记录；只有停用座位记录或空快照不算“有人入座”。</summary>
        public static bool HasAnyActiveAssignment(SeatingSnapshot snapshot)
        {
            return CountActiveAssignments(snapshot) > 0;
        }

        /// <summary>
        /// 快照里停在用座位上的记录条数（与 <see cref="HasAnyActiveAssignment"/> 共用同一判定）：
        /// 供「与上一快照对比」说清“无人可比”出在哪一侧，而不是只报一句没有变动。
        /// </summary>
        public static int CountActiveAssignments(SeatingSnapshot snapshot)
        {
            if (snapshot?.Assignments == null) return 0;
            int count = 0;
            foreach (StudentSeatPair pair in snapshot.Assignments)
            {
                if (IsActiveAssignment(snapshot, pair)) count++;
            }
            return count;
        }

        public static double Compute(SeatingSnapshot snapshot, string subjectId, string anchorId,
            SnapshotMetricKind metric)
        {
            if (snapshot == null) return double.NaN;
            if (metric == SnapshotMetricKind.RowNo || metric == SnapshotMetricKind.ColumnNo)
            {
                if (!string.IsNullOrEmpty(subjectId))
                {
                    StudentSeatPair pair = snapshot.GetStudentSeat(subjectId);
                    if (!IsActiveAssignment(snapshot, pair)) return double.NaN;
                    return metric == SnapshotMetricKind.RowNo ? pair.Row + 1 : pair.Column + 1;
                }
                double sum = 0;
                int count = 0;
                if (snapshot.Assignments != null)
                {
                    foreach (StudentSeatPair pair in snapshot.Assignments)
                    {
                        if (!IsActiveAssignment(snapshot, pair)) continue;
                        sum += metric == SnapshotMetricKind.RowNo ? pair.Row + 1 : pair.Column + 1;
                        count++;
                    }
                }
                return count == 0 ? double.NaN : sum / count;
            }

            if (string.IsNullOrEmpty(anchorId)) return double.NaN;
            StudentSeatPair anchor = snapshot.GetStudentSeat(anchorId);
            if (!IsActiveAssignment(snapshot, anchor)) return double.NaN;

            if (!string.IsNullOrEmpty(subjectId))
            {
                StudentSeatPair pair = snapshot.GetStudentSeat(subjectId);
                if (!IsActiveAssignment(snapshot, pair)) return double.NaN;
                return Gap(pair, anchor, metric);
            }

            double gapSum = 0;
            int gapCount = 0;
            if (snapshot.Assignments != null)
            {
                foreach (StudentSeatPair pair in snapshot.Assignments)
                {
                    if (!IsActiveAssignment(snapshot, pair) || pair.StudentId == anchorId) continue;
                    gapSum += Gap(pair, anchor, metric);
                    gapCount++;
                }
            }
            return gapCount == 0 ? double.NaN : gapSum / gapCount;
        }

        /// <summary>
        /// 一次计算全部快照的趋势序列（与逐份调用 Compute 的取值和顺序完全一致），
        /// 供统计页趋势图与复制指标复用，减少重复方法调用与锚点判定。
        /// </summary>
        public static double[] ComputeSeries(IList<SeatingSnapshot> snapshots,
            string subjectId, string anchorId, SnapshotMetricKind metric)
        {
            if (snapshots == null) return [];
            double[] results = new double[snapshots.Count];
            bool rowOrColumn = metric == SnapshotMetricKind.RowNo || metric == SnapshotMetricKind.ColumnNo;
            bool hasSubject = !string.IsNullOrEmpty(subjectId);
            bool anchorMissing = !rowOrColumn && string.IsNullOrEmpty(anchorId);
            for (int i = 0; i < snapshots.Count; i++)
            {
                SeatingSnapshot snap = snapshots[i];
                if (snap == null)
                {
                    results[i] = double.NaN;
                    continue;
                }
                if (rowOrColumn)
                {
                    if (hasSubject)
                    {
                        StudentSeatPair pair = snap.GetStudentSeat(subjectId);
                        if (!IsActiveAssignment(snap, pair))
                        {
                            results[i] = double.NaN;
                            continue;
                        }
                        results[i] = metric == SnapshotMetricKind.RowNo ? pair.Row + 1 : pair.Column + 1;
                        continue;
                    }
                    double sum = 0;
                    int count = 0;
                    if (snap.Assignments != null)
                    {
                        foreach (StudentSeatPair pair in snap.Assignments)
                        {
                            if (!IsActiveAssignment(snap, pair)) continue;
                            sum += metric == SnapshotMetricKind.RowNo ? pair.Row + 1 : pair.Column + 1;
                            count++;
                        }
                    }
                    results[i] = count == 0 ? double.NaN : sum / count;
                    continue;
                }

                if (anchorMissing)
                {
                    results[i] = double.NaN;
                    continue;
                }
                StudentSeatPair anchor = snap.GetStudentSeat(anchorId);
                if (!IsActiveAssignment(snap, anchor))
                {
                    results[i] = double.NaN;
                    continue;
                }
                if (hasSubject)
                {
                    StudentSeatPair pair = snap.GetStudentSeat(subjectId);
                    results[i] = IsActiveAssignment(snap, pair) ? Gap(pair, anchor, metric) : double.NaN;
                    continue;
                }
                double gapSum = 0;
                int gapCount = 0;
                if (snap.Assignments != null)
                {
                    foreach (StudentSeatPair pair in snap.Assignments)
                    {
                        if (!IsActiveAssignment(snap, pair) || pair.StudentId == anchorId) continue;
                        gapSum += Gap(pair, anchor, metric);
                        gapCount++;
                    }
                }
                results[i] = gapCount == 0 ? double.NaN : gapSum / gapCount;
            }
            return results;
        }

        public static double Gap(StudentSeatPair pair, StudentSeatPair anchor, SnapshotMetricKind metric)
        {
            if (pair == null || anchor == null) return double.NaN;
            int rowGap = Math.Abs(pair.Row - anchor.Row);
            int columnGap = Math.Abs(pair.Column - anchor.Column);
            return metric switch
            {
                SnapshotMetricKind.DistanceTo => rowGap + columnGap,
                SnapshotMetricKind.RowGapTo => rowGap,
                _ => columnGap,
            };
        }

        /// <summary>跨快照指标“全班平均”表格的单个学生汇总（字段含义与统计页逐学生表格一致）。</summary>
        public sealed class StudentMetricSummary
        {
            public Student Student { get; set; }
            public int Samples { get; set; }
            public double Mean { get; set; }
            public double Median { get; set; }
            public double Min { get; set; }
            public double Max { get; set; }
            public double Change { get; set; }
        }

        /// <summary>
        /// 一次遍历快照构建全班平均表格（替代逐学生×逐快照重复查参照同学与停用判定）。
        /// 统计口径、取值顺序与逐项调用 Compute 完全一致：逐学生按快照顺序收集有效值，
        /// 平均值按同一顺序累加，中位数使用同一排序规则，参照同学仅在 needsAnchor 时排除。
        /// </summary>
        public static List<StudentMetricSummary> BuildStudentSummaries(
            IList<SeatingSnapshot> snapshots, IList<Student> students, string anchorId,
            SnapshotMetricKind metric, bool needsAnchor)
        {
            List<StudentMetricSummary> rows = [];
            if (snapshots == null || students == null || snapshots.Count == 0) return rows;

            bool distanceMetric = metric == SnapshotMetricKind.DistanceTo
                || metric == SnapshotMetricKind.RowGapTo
                || metric == SnapshotMetricKind.ColumnGapTo;
            StudentSeatPair[] anchorPairs = null;
            bool[] anchorValid = null;
            bool anchorMissing = distanceMetric && string.IsNullOrEmpty(anchorId);
            if (distanceMetric)
            {
                anchorPairs = new StudentSeatPair[snapshots.Count];
                anchorValid = new bool[snapshots.Count];
                if (!anchorMissing)
                {
                    for (int i = 0; i < snapshots.Count; i++)
                    {
                        SeatingSnapshot snap = snapshots[i];
                        if (snap == null) continue;
                        StudentSeatPair anchor = snap.GetStudentSeat(anchorId);
                        anchorPairs[i] = anchor;
                        anchorValid[i] = IsActiveAssignment(snap, anchor);
                    }
                }
            }

            List<double> values = new(Math.Max(1, snapshots.Count));
            for (int si = 0; si < students.Count; si++)
            {
                Student s = students[si];
                if (s == null) continue;
                if (needsAnchor && s.Id == anchorId) continue;

                values.Clear();
                double sum = 0;
                double min = 0, max = 0, first = 0, last = 0;
                int count = 0;
                for (int i = 0; i < snapshots.Count; i++)
                {
                    SeatingSnapshot snap = snapshots[i];
                    if (snap == null) continue;
                    StudentSeatPair pair = snap.GetStudentSeat(s.Id);
                    if (!IsActiveAssignment(snap, pair)) continue;

                    double value;
                    if (distanceMetric)
                    {
                        if (anchorMissing || !anchorValid[i]) continue;
                        value = Gap(pair, anchorPairs[i], metric);
                    }
                    else
                    {
                        value = metric == SnapshotMetricKind.RowNo ? pair.Row + 1 : pair.Column + 1;
                    }

                    values.Add(value);
                    sum += value;
                    if (count == 0)
                    {
                        first = value;
                        min = value;
                        max = value;
                    }
                    else
                    {
                        if (value < min) min = value;
                        if (value > max) max = value;
                    }
                    last = value;
                    count++;
                }
                if (count == 0) continue;

                values.Sort();
                int mid = count / 2;
                double median = count % 2 == 1 ? values[mid] : (values[mid - 1] + values[mid]) / 2.0;
                rows.Add(new StudentMetricSummary
                {
                    Student = s,
                    Samples = count,
                    Mean = sum / count,
                    Median = median,
                    Min = min,
                    Max = max,
                    Change = count >= 2 ? last - first : 0
                });
            }
            return rows;
        }

        public static double Mean(IReadOnlyList<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            double sum = 0;
            for (int i = 0; i < values.Count; i++) sum += values[i];
            return sum / values.Count;
        }

        public static double Median(IReadOnlyList<double> values)
        {
            if (values == null || values.Count == 0) return double.NaN;
            List<double> sorted = [.. values];
            sorted.Sort();
            int mid = sorted.Count / 2;
            return sorted.Count % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
        }
    }
}
