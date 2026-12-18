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
            if (snapshot?.Assignments == null) return false;
            foreach (StudentSeatPair pair in snapshot.Assignments)
            {
                if (IsActiveAssignment(snapshot, pair)) return true;
            }
            return false;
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
