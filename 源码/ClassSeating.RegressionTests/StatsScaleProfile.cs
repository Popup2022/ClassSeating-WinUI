// 只读统计规模性能分析入口（--profile-stats-scale）：固定种子/固定构造数据，
// 不启动 GUI、不写用户数据目录、不改变统计口径与数值。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Services;

internal static class StatsScaleProfile
{
    public static int Run(string filter)
    {
        List<(string Name, Scenario Sc)> scenarios =
        [
            ("T1-120-10x12-21s-30r", Build(120, 10, 12, 20, 30)),
            ("T2-240-16x15-41s-40r", Build(240, 16, 15, 40, 40)),
            ("T3-360-20x18-61s-50r", Build(360, 20, 18, 60, 50))
        ];
        foreach (var entry in scenarios)
        {
            if (!string.IsNullOrEmpty(filter)
                && entry.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            Profile(entry.Name, entry.Sc);
        }
        return 0;
    }

    internal sealed class Scenario
    {
        public Classroom Room;
        public Classroom MidRoom;
        public Classroom LastRoom;
        public List<Student> Students;
        public List<SeatingRule> Rules;
        public List<SeatingSnapshot> Snapshots;
    }

    private static void Profile(string name, Scenario sc)
    {
        List<SeatingSnapshot> history = SeatingSnapshotQuery.BuildHistoryForCurrentState(
            sc.Snapshots, 0, sc.Room);
        List<SeatingSnapshot> historyMid = SeatingSnapshotQuery.BuildHistoryForCurrentState(
            sc.Snapshots, sc.Snapshots.Count / 2, sc.MidRoom);
        List<SeatingSnapshot> historyLast = SeatingSnapshotQuery.BuildHistoryForCurrentState(
            sc.Snapshots, sc.Snapshots.Count - 1, sc.LastRoom);

        var historyM = Measure(() =>
        {
            List<SeatingSnapshot> h = SeatingSnapshotQuery.BuildHistoryForCurrentState(
                sc.Snapshots, 0, sc.Room);
            return h.Count + ":" + SnapshotHash(h);
        });
        var switchM = Measure(() =>
        {
            List<SeatingSnapshot> a = SeatingSnapshotQuery.BuildHistoryForCurrentState(
                sc.Snapshots, 0, sc.Room);
            List<SeatingSnapshot> b = SeatingSnapshotQuery.BuildHistoryForCurrentState(
                sc.Snapshots, sc.Snapshots.Count / 2, sc.MidRoom);
            List<SeatingSnapshot> c = SeatingSnapshotQuery.BuildHistoryForCurrentState(
                sc.Snapshots, sc.Snapshots.Count - 1, sc.LastRoom);
            return SnapshotHash(a) + "|" + SnapshotHash(b) + "|" + SnapshotHash(c);
        });
        var breakdownM = Measure(() =>
        {
            StatsSeatBreakdown b = StatsSeatBreakdown.Build(sc.Room, sc.Students);
            return BreakdownSignature(b);
        });
        var evalOnlyM = Measure(() =>
        {
            RuleEngine engine = new(sc.Room, sc.Students, sc.Rules);
            engine.SetHistorySnapshots(history);
            engine.BeginSolveSelectionCache();
            try
            {
                int score = engine.EvaluateAllRules(out int hardOk, out int hardTotal,
                    out int softOk, out int softTotal, out _);
                return score + "|" + hardOk + "/" + hardTotal + "|" + softOk + "/" + softTotal;
            }
            finally
            {
                engine.EndSolveSelectionCache();
            }
        });
        var rulesM = Measure(() =>
        {
            RuleEngine engine = new(sc.Room, sc.Students, sc.Rules);
            engine.SetHistorySnapshots(history);
            engine.BeginSolveSelectionCache();
            try
            {
                int score = engine.EvaluateAllRules(out int hardOk, out int hardTotal,
                    out int softOk, out int softTotal, out _);
                List<StatsRuleDisplayEntry> entries = StatsRuleDisplay.Build(engine, sc.Rules);
                StringBuilder sb = new();
                sb.Append(score).Append('|').Append(hardOk).Append('/').Append(hardTotal)
                    .Append('|').Append(softOk).Append('/').Append(softTotal);
                foreach (StatsRuleDisplayEntry entry in entries)
                {
                    sb.Append('|').Append(entry.Rule.Id).Append(':');
                    sb.Append(entry.InvalidReason ?? "-").Append(':');
                    sb.Append(entry.Scored ? '1' : '0').Append(':');
                    RuleAnalysis a = entry.Analysis;
                    if (a != null)
                    {
                        sb.Append(a.IsSatisfied ? '1' : '0').Append(':');
                        sb.Append(a.Deviation.ToString("R", CultureInfo.InvariantCulture)).Append(':');
                        sb.Append(a.IssueCount).Append(':').Append(a.EvaluatedCount);
                    }
                }
                return sb.ToString();
            }
            finally
            {
                engine.EndSolveSelectionCache();
            }
        });
        var fairnessM = Measure(() =>
        {
            List<StudentFairness> list = FairnessAnalyzer.Analyze(sc.Room, sc.Students, history);
            FairnessAnalyzer.SortForDisplay(list);
            StringBuilder sb = new();
            int eligible = 0;
            foreach (StudentFairness f in list)
            {
                if (f.Samples == 0 && f.AvgRow <= 0) continue;
                eligible++;
                sb.Append(f.StudentId).Append('|').Append(f.Samples).Append('|')
                    .Append(f.FrontCount).Append('|').Append(f.BackCount).Append('|')
                    .Append((f.AvgRow * 1000000.0).ToString("0", CultureInfo.InvariantCulture)).Append('|')
                    .Append(f.SeatRepeatCount).Append('|').Append(f.DeskmateRepeatCount).Append('|')
                    .Append(f.ConsecutiveFront).Append('|').Append(f.ConsecutiveBack).Append(';');
            }
            sb.Append("E=").Append(eligible);
            return sb.ToString();
        });
        var diffM = Measure(() =>
        {
            SnapshotDiff d = FairnessAnalyzer.Diff(sc.Room, sc.Students, history[0]);
            StringBuilder sb = new();
            sb.Append(d.SnapshotName).Append('|').Append(d.CurrentSeated).Append('|')
                .Append(d.Unchanged).Append('|').Append(d.Moved).Append('|')
                .Append(d.Forward).Append('|').Append(d.Backward).Append('|')
                .Append(d.Sideways).Append('|').Append(d.Added).Append('|')
                .Append(d.Removed).Append('|').Append(d.DeskmateChanged).Append('|')
                .Append(d.AvgRowDelta.ToString("R", CultureInfo.InvariantCulture)).Append('|')
                .Append(d.Moves.Count);
            foreach (StudentMove m in d.Moves)
            {
                sb.Append(';').Append(m.Name).Append(',').Append(m.FromRow).Append(',')
                    .Append(m.FromColumn).Append(',').Append(m.ToRow).Append(',')
                    .Append(m.ToColumn).Append(',').Append(m.DeltaRow).Append(',')
                    .Append(m.DeskmateChanged ? '1' : '0');
            }
            return sb.ToString();
        });
        var metricsM = Measure(() => MetricsSignature(sc, sc.Snapshots));
        var csvM = Measure(() => MetricCsvSignature(sc, sc.Snapshots));
        var pipelineM = Measure(() => PipelineSignature(sc, history));

        Console.WriteLine("SSP\t" + name
            + "\tN=" + sc.Students.Count
            + "\tR=" + sc.Room.Rows + "x" + sc.Room.Columns
            + "\tRules=" + sc.Rules.Count
            + "\tSnaps=" + sc.Snapshots.Count
            + "\tHistory=" + history.Count
            + "\tHistoryMs=" + Fmt(historyM.Ms)
            + "\tHistoryAllocKB=" + Fmt(historyM.AllocKB)
            + "\tSwitchMs=" + Fmt(switchM.Ms)
            + "\tSwitchAllocKB=" + Fmt(switchM.AllocKB)
            + "\tBreakdownMs=" + Fmt(breakdownM.Ms)
            + "\tBreakdownAllocKB=" + Fmt(breakdownM.AllocKB)
            + "\tEvalOnlyMs=" + Fmt(evalOnlyM.Ms)
            + "\tEvalOnlyAllocKB=" + Fmt(evalOnlyM.AllocKB)
            + "\tRulesMs=" + Fmt(rulesM.Ms)
            + "\tRulesAllocKB=" + Fmt(rulesM.AllocKB)
            + "\tFairnessMs=" + Fmt(fairnessM.Ms)
            + "\tFairnessAllocKB=" + Fmt(fairnessM.AllocKB)
            + "\tDiffMs=" + Fmt(diffM.Ms)
            + "\tDiffAllocKB=" + Fmt(diffM.AllocKB)
            + "\tMetricsMs=" + Fmt(metricsM.Ms)
            + "\tMetricsAllocKB=" + Fmt(metricsM.AllocKB)
            + "\tCsvMs=" + Fmt(csvM.Ms)
            + "\tCsvAllocKB=" + Fmt(csvM.AllocKB)
            + "\tPipelineMs=" + Fmt(pipelineM.Ms)
            + "\tPipelineAllocKB=" + Fmt(pipelineM.AllocKB)
            + "\tHistSig=" + Fnv(historyM.Value)
            + "\tSwitchSig=" + Fnv(switchM.Value)
            + "\tBreakSig=" + Fnv(breakdownM.Value)
            + "\tRulesSig=" + Fnv(rulesM.Value)
            + "\tEvalOnlySig=" + Fnv(evalOnlyM.Value)
            + "\tFairSig=" + Fnv(fairnessM.Value)
            + "\tDiffSig=" + Fnv(diffM.Value)
            + "\tMetricsSig=" + Fnv(metricsM.Value)
            + "\tCsvSig=" + Fnv(csvM.Value)
            + "\tPipeSig=" + Fnv(pipelineM.Value)
            + "\tHeapMB=" + (GC.GetTotalMemory(false) / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture)
            + "\tPeakWSMB=" + (Process.GetCurrentProcess().PeakWorkingSet64 / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture));
    }

    private static string Fmt(double value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }

    private static string MetricsSignature(Scenario sc, List<SeatingSnapshot> snapshots)
    {
        List<SeatingSnapshot> metricSnapshots = [];
        foreach (SeatingSnapshot snap in snapshots)
        {
            if (snap == null || !StatsSnapshotMetrics.HasAnyActiveAssignment(snap)) continue;
            metricSnapshots.Add(snap);
        }
        metricSnapshots.Reverse();
        string anchorId = sc.Students[0].Id;
        string singleId = sc.Students[1].Id;
        StringBuilder sb = new();
        SnapshotMetricKind[] kinds =
        [
            SnapshotMetricKind.RowNo, SnapshotMetricKind.ColumnNo,
            SnapshotMetricKind.DistanceTo, SnapshotMetricKind.RowGapTo, SnapshotMetricKind.ColumnGapTo
        ];
        foreach (SnapshotMetricKind metric in kinds)
        {
            bool needsAnchor = metric != SnapshotMetricKind.RowNo && metric != SnapshotMetricKind.ColumnNo;
            string useAnchor = needsAnchor ? anchorId : "";
            // 折线序列：全班平均 + 单个学生，复用统计页同一批量序列实现。
            foreach (string subject in new[] { "", singleId })
            {
                double[] series = StatsSnapshotMetrics.ComputeSeries(
                    metricSnapshots, subject, useAnchor, metric);
                List<double> values = [];
                foreach (double v in series)
                    if (!double.IsNaN(v)) values.Add(v);
                sb.Append(metric).Append('|').Append(subject).Append('|').Append(values.Count);
                if (values.Count > 0)
                {
                    double mean = StatsSnapshotMetrics.Mean(values);
                    double median = StatsSnapshotMetrics.Median(values);
                    double min = values[0], max = values[0];
                    foreach (double v in values)
                    {
                        if (v < min) min = v;
                        if (v > max) max = v;
                    }
                    double change = values[values.Count - 1] - values[0];
                    sb.Append('|').Append(mean.ToString("R", CultureInfo.InvariantCulture))
                        .Append('|').Append(median.ToString("R", CultureInfo.InvariantCulture))
                        .Append('|').Append(min.ToString("R", CultureInfo.InvariantCulture))
                        .Append('|').Append(max.ToString("R", CultureInfo.InvariantCulture))
                        .Append('|').Append(change.ToString("R", CultureInfo.InvariantCulture));
                }
                sb.Append(';');
            }

            // 全班平均表格：复用统计页同一摘要实现并按均值降序、姓名排序。
            List<StatsSnapshotMetrics.StudentMetricSummary> rows =
                StatsSnapshotMetrics.BuildStudentSummaries(metricSnapshots, sc.Students, useAnchor, metric, needsAnchor);
            rows.Sort((a, b) =>
            {
                int cmp = b.Mean.CompareTo(a.Mean);
                if (cmp != 0) return cmp;
                return string.Compare(a.Student.Name, b.Student.Name, StringComparison.CurrentCulture);
            });
            sb.Append("TABLE=").Append(rows.Count).Append(':');
            int shown = 0;
            foreach (var row in rows)
            {
                sb.Append(row.Student.Id).Append(',').Append(row.Samples).Append(',')
                    .Append(row.Mean.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.Median.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.Min.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.Max.ToString("R", CultureInfo.InvariantCulture)).Append(',')
                    .Append(row.Change.ToString("R", CultureInfo.InvariantCulture)).Append(';');
                if (++shown >= 60) break;
            }
            sb.Append('\n');
        }
        return sb.ToString();
    }

    private static string MetricCsvSignature(Scenario sc, List<SeatingSnapshot> snapshots)
    {
        List<SeatingSnapshot> metricSnapshots = [];
        foreach (SeatingSnapshot snap in snapshots)
        {
            if (snap == null || !StatsSnapshotMetrics.HasAnyActiveAssignment(snap)) continue;
            metricSnapshots.Add(snap);
        }
        metricSnapshots.Reverse();
        string subjectId = "";
        string anchorId = sc.Students[0].Id;
        SnapshotMetricKind metric = SnapshotMetricKind.DistanceTo;
        double[] series = StatsSnapshotMetrics.ComputeSeries(metricSnapshots, subjectId, anchorId, metric);
        List<double> valid = [];
        foreach (double value in series)
        {
            if (!double.IsNaN(value)) valid.Add(value);
        }
        int sampleCount = metricSnapshots.Count;
        StringBuilder sb = new();
        sb.Append("指标,与参照同学的距离\n参照同学,").Append(sc.Students[0].Name)
            .Append("\n统计对象,全班平均\n有效样本,").Append(valid.Count)
            .Append(" / ").Append(sampleCount).Append('\n');
        if (valid.Count > 0)
        {
            double min = valid[0], max = valid[0];
            foreach (double v in valid)
            {
                if (v < min) min = v;
                if (v > max) max = v;
            }
            sb.Append("平均,").Append(StatsDisplayFormatter.MetricTwoDecimals(StatsSnapshotMetrics.Mean(valid))).Append('\n');
            sb.Append("中位数,").Append(StatsDisplayFormatter.MetricTwoDecimals(StatsSnapshotMetrics.Median(valid))).Append('\n');
            sb.Append("最低,").Append(StatsDisplayFormatter.MetricTwoDecimals(min)).Append('\n');
            sb.Append("最高,").Append(StatsDisplayFormatter.MetricTwoDecimals(max)).Append('\n');
            sb.Append("变化（最新−最早）,").Append(StatsDisplayFormatter.MetricChange(valid[valid.Count - 1] - valid[0])).Append('\n');
        }
        sb.Append("快照,时间,数值,状态\n");
        for (int i = 0; i < sampleCount && i < series.Length; i++)
        {
            SeatingSnapshot snap = metricSnapshots[i];
            bool ok = !double.IsNaN(series[i]);
            sb.Append('#').Append(i + 1).Append(',')
                .Append(snap.CreateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)).Append(',')
                .Append(StatsDisplayFormatter.MetricValue(ok ? series[i] : double.NaN)).Append(',')
                .Append(ok ? "有效" : "未入座或停用").Append('\n');
        }
        return sb.ToString();
    }

    // 统计页刷新数据管线：座位分布 + 历史选择 + 规则评价 + 公平性 + 指标 + 对比 + 报告关键文本。
    private static string PipelineSignature(Scenario sc, List<SeatingSnapshot> history)
    {
        StatsSeatBreakdown b = StatsSeatBreakdown.Build(sc.Room, sc.Students);
        StringBuilder report = new();
        report.AppendLine("学生 " + b.Occupancy.StudentCount + " · 已入座 " + b.Occupancy.Seated
            + " · 空座 " + b.Occupancy.Empty);
        RuleEngine engine = new(sc.Room, sc.Students, sc.Rules);
        engine.SetHistorySnapshots(history);
        engine.BeginSolveSelectionCache();
        int score = engine.EvaluateAllRules(out int hardOk, out int hardTotal,
            out int softOk, out int softTotal, out _);
        List<StatsRuleDisplayEntry> entries = StatsRuleDisplay.Build(engine, sc.Rules);
        foreach (StatsRuleDisplayEntry entry in entries)
        {
            report.Append(entry.Rule.Id).Append(':').Append(entry.Scored ? '1' : '0').Append(':');
            if (entry.Analysis != null)
                report.Append(entry.Analysis.Deviation.ToString("R", CultureInfo.InvariantCulture))
                    .Append(':').Append(entry.Analysis.IssueCount);
            report.Append('\n');
        }
        engine.EndSolveSelectionCache();
        List<StudentFairness> fairness = FairnessAnalyzer.Analyze(sc.Room, sc.Students, history);
        FairnessAnalyzer.SortForDisplay(fairness);
        int shownFair = 0;
        foreach (StudentFairness f in fairness)
        {
            if (f.Samples == 0 && f.AvgRow <= 0) continue;
            report.AppendLine(StatsDisplayFormatter.FairnessReportLine(f));
            if (++shownFair >= 60) break;
        }
        SnapshotDiff diff = FairnessAnalyzer.Diff(sc.Room, sc.Students, history[0]);
        report.AppendLine("diff:" + diff.Unchanged + "/" + diff.Moved + "/" + diff.Added + "/"
            + diff.Removed + "/" + diff.DeskmateChanged + "/"
            + diff.AvgRowDelta.ToString("R", CultureInfo.InvariantCulture));
        report.Append(MetricsSignature(sc, sc.Snapshots));
        return score + "|" + hardOk + "/" + hardTotal + "|" + softOk + "/" + softTotal
            + "|" + Fnv(report.ToString());
    }

    private static string BreakdownSignature(StatsSeatBreakdown b)
    {
        StringBuilder sb = new();
        sb.Append(b.Occupancy.StudentCount).Append('|').Append(b.Occupancy.Seated).Append('|')
            .Append(b.Occupancy.Empty).Append('|').Append(b.Occupancy.Capacity).Append('|')
            .Append(b.Occupancy.Unseated);
        for (int i = 0; i < b.RowSeated.Length; i++)
            sb.Append('|').Append(b.RowSeated[i]).Append(',').Append(b.RowCapacity[i]);
        foreach (string g in b.GroupOrder)
            sb.Append('|').Append(g).Append('=').Append(b.GroupTotal[g]).Append('/').Append(b.GroupSeated[g]);
        sb.Append('|').Append(b.Male).Append(',').Append(b.Female).Append(',').Append(b.Other)
            .Append(',').Append(b.UnknownGender).Append('|').Append(b.VisionCounted);
        foreach (int n in b.VisionBands) sb.Append(',').Append(n);
        sb.Append('|').Append(b.HeightCounted);
        foreach (int n in b.HeightBuckets) sb.Append(',').Append(n);
        return sb.ToString();
    }

    private static string SnapshotHash(List<SeatingSnapshot> list)
    {
        StringBuilder sb = new();
        foreach (SeatingSnapshot snap in list)
            sb.Append(snap?.Name).Append(',');
        return sb.ToString();
    }

    private static (double Ms, double AllocKB, string Value) Measure(Func<string> action)
    {
        action();
        double best = double.MaxValue;
        double allocKB = 0;
        string value = "";
        for (int i = 0; i < 3; i++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch sw = Stopwatch.StartNew();
            string current = action();
            sw.Stop();
            long after = GC.GetAllocatedBytesForCurrentThread();
            double ms = sw.Elapsed.TotalMilliseconds;
            if (ms < best)
            {
                best = ms;
                value = current;
                allocKB = (after - before) / 1024.0;
            }
        }
        return (best, allocKB, value);
    }

    private static string Fnv(string text)
    {
        ulong hash = 1469598103934665603UL;
        byte[] bytes = Encoding.UTF8.GetBytes(text ?? "");
        foreach (byte b in bytes)
        {
            hash ^= b;
            hash *= 1099511628211UL;
        }
        return hash.ToString("X16", CultureInfo.InvariantCulture);
    }

    internal static Scenario Build(int count, int rows, int cols, int snapshotCount, int ruleCount)
    {
        Classroom room = new(rows, cols)
        {
            StudentsPerDesk = 2,
            HasDeskmates = true
        };
        room.ResetDeskmateGroupsToDefault(2);
        List<Student> students = MakeStudents(count);
        List<Seat> seats = room.GetActiveSeats();
        List<SeatingSnapshot> snapshots = [];
        // 含当前布局共 snapshotCount + 1 份快照（最终以场景输出的 Snaps/History 为准）。
        int total = snapshotCount + 1;
        for (int h = 0; h < total; h++)
        {
            SeatingSnapshot snap = new()
            {
                Name = "统计性能快照" + (h + 1),
                CreateTime = new DateTime(2026, 12, 19, 8, 0, 0).AddHours(-h),
                Rows = room.Rows,
                Columns = room.Columns,
                HasDeskmates = room.HasDeskmates,
                StudentsPerDesk = room.StudentsPerDesk,
                DeskmateGroups = room.DeskmateGroups.Select(g => new List<int>(g)).ToList()
            };
            for (int i = 0; i < students.Count && i < seats.Count; i++)
            {
                int pos = (i * (2 * ((h % 3) + 1) - 1) + h * 7) % count;
                if (pos < 0) pos += count;
                snap.Assignments.Add(new StudentSeatPair
                {
                    StudentId = students[i].Id,
                    Row = seats[pos].Row,
                    Column = seats[pos].Column
                });
            }
            snapshots.Add(snap);
        }
        ApplyLayout(room, students, seats, snapshots[0]);
        Classroom midRoom = MakeRoomForSnapshot(room, students, snapshots, snapshots.Count / 2);
        Classroom lastRoom = MakeRoomForSnapshot(room, students, snapshots, snapshots.Count - 1);

        List<SeatingRule> rules = MakeRules(students, rows, cols, ruleCount);
        return new Scenario
        {
            Room = room,
            MidRoom = midRoom,
            LastRoom = lastRoom,
            Students = students,
            Rules = rules,
            Snapshots = snapshots
        };
    }

    private static Classroom MakeRoomForSnapshot(Classroom template, List<Student> students,
        List<SeatingSnapshot> snapshots, int index)
    {
        Classroom room = new(template.Rows, template.Columns)
        {
            StudentsPerDesk = template.StudentsPerDesk,
            HasDeskmates = template.HasDeskmates
        };
        room.ResetDeskmateGroupsToDefault(template.StudentsPerDesk);
        Dictionary<string, Student> byId = students.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (StudentSeatPair pair in snapshots[index].Assignments)
        {
            if (pair == null || !byId.TryGetValue(pair.StudentId ?? "", out Student student)) continue;
            if (pair.Row < 0 || pair.Row >= room.Rows || pair.Column < 0 || pair.Column >= room.Columns) continue;
            room.Seats[pair.Row, pair.Column].Student = student;
        }
        return room;
    }

    private static void ApplyLayout(Classroom room, List<Student> students, List<Seat> seats,
        SeatingSnapshot snapshot)
    {
        foreach (Seat seat in seats) seat.Student = null;
        Dictionary<string, Student> byId = students.ToDictionary(s => s.Id, StringComparer.Ordinal);
        foreach (StudentSeatPair pair in snapshot.Assignments)
        {
            if (pair == null || !byId.TryGetValue(pair.StudentId ?? "", out Student student)) continue;
            if (pair.Row < 0 || pair.Row >= room.Rows || pair.Column < 0 || pair.Column >= room.Columns) continue;
            room.Seats[pair.Row, pair.Column].Student = student;
        }
    }

    private static List<Student> MakeStudents(int count)
    {
        List<Student> list = [];
        for (int i = 0; i < count; i++)
        {
            Student s = new("学生" + (i + 1)) { Id = "s" + i.ToString("000") };
            s.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            s.Vision = 4.0 + ((i * 7) % 11) * 0.1;
            s.Height = 148 + ((i * 13) % 38);
            s.Grade = 55 + ((i * 11) % 45);
            s.StudentNumber = (i + 1).ToString("000");
            s.Notes = i % 5 == 0 ? "靠前需关注" : "普通";
            s.IsLeader = i < Math.Min(10, Math.Max(4, count / 16));
            int groupCount = 4;
            int per = (count + groupCount - 1) / groupCount;
            int g = Math.Min(groupCount - 1, i / per);
            s.Group = "第" + (g + 1) + "组";
            s.CustomProperties["MathScore"] = (50 + ((i * 17) % 51)).ToString(CultureInfo.InvariantCulture);
            s.CustomProperties["家庭住址"] = i % 3 == 0 ? "海淀区" : "朝阳区";
            list.Add(s);
        }
        return list;
    }

    private static List<SeatingRule> MakeRules(List<Student> students, int rows, int cols, int target)
    {
        List<SeatingRule> rules = [];
        int seq = 0;
        SeatingRule Add(SeatingRule rule, int minSat = 100)
        {
            if (rules.Count >= target) return rule;
            rule.Id = "p" + (++seq).ToString("000");
            rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, minSat.ToString(CultureInfo.InvariantCulture));
            rules.Add(rule);
            return rule;
        }
        string Id(int index) => students[Math.Min(students.Count - 1, Math.Max(0, index))].Id;
        int third = Math.Max(1, rows / 3);
        int quarterCols = Math.Max(1, cols / 4);
        Add(new SeatingRule(RuleType.MustInSeatRange, "一组前排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第1组",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = third.ToString(CultureInfo.InvariantCulture),
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "二组后排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第2组",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = third.ToString(CultureInfo.InvariantCulture),
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "三组左区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第3组",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = quarterCols.ToString(CultureInfo.InvariantCulture),
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "四组右区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第4组",
            SeatRange = SeatRangeType.RightColumns,
            SeatRangeValue = quarterCols.ToString(CultureInfo.InvariantCulture),
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "班干部前排")
        {
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "True",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "成绩范围前排")
        {
            StudentSelector = StudentSelectorType.ByGradeRange,
            StudentSelectorValue = "60-100",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "3",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "身高范围后排")
        {
            StudentSelector = StudentSelectorType.ByHeightRange,
            StudentSelectorValue = "150-185",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "3",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "视力范围左侧")
        {
            StudentSelector = StudentSelectorType.ByVisionRange,
            StudentSelectorValue = "4.0-4.7",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = "2",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.FixedPosition, "固定座位甲")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(3)],
            TargetRow = 0,
            TargetColumn = 0,
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.FixedPosition, "固定座位乙")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(17)],
            TargetRow = rows - 1,
            TargetColumn = cols - 1,
            Priority = RulePriority.Hard
        });
        for (int k = 0; k < 3; k++)
        {
            Add(new SeatingRule(RuleType.DeskmateForbidden, "禁止同桌" + k)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [Id(11 + k * 7), Id(13 + k * 7)],
                Priority = RulePriority.Hard
            });
        }
        Add(new SeatingRule(RuleType.DeskmatePair, "指定同桌")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(21), Id(22)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.SameRowRequired, "同排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(25), Id(26)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.SameColumnForbidden, "不同列")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(27), Id(28)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.LeftRightAdjacent, "左右相邻")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(31), Id(32)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.FrontBackAdjacent, "前后相邻")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(33), Id(34)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.DistanceLessThan, "距离小于")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(35), Id(36)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.DistanceGreaterThan, "距离大于")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(37), Id(38)],
            Priority = RulePriority.Medium
        });
        for (int k = 0; k < 2; k++)
        {
            SeatingRule atLeast = Add(new SeatingRule(RuleType.DistanceAtLeast, "距离至少" + k)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [Id(41 + k * 4), Id(42 + k * 4)],
                Priority = RulePriority.Low
            });
            atLeast.SetParam(SeatingRule.ParamKeys.Distance, (3 + k).ToString(CultureInfo.InvariantCulture));
            SeatingRule atMost = Add(new SeatingRule(RuleType.DistanceAtMost, "距离至多" + k)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [Id(45 + k * 4), Id(46 + k * 4)],
                Priority = RulePriority.Low
            });
            atMost.SetParam(SeatingRule.ParamKeys.Distance, (6 + k).ToString(CultureInfo.InvariantCulture));
        }
        Add(new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 2
        });
        Add(new SeatingRule(RuleType.NotSameDeskmateAsPrev, "避免连续同桌")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 1
        });
        Add(new SeatingRule(RuleType.SameRowAsPrev, "尽量同排")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 1
        });
        Add(new SeatingRule(RuleType.SameSeatAsPrev, "尽量同座")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 1
        });
        Add(new SeatingRule(RuleType.NotSameRowAsPrev, "避免连续同排")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 2
        });
        Add(new SeatingRule(RuleType.GroupConcentrate, "同组相邻")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MultiTogether, "多人相邻")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(50), Id(51), Id(52), Id(53)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.HeightSort, "身高排序")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        SeatingRule genderMix = Add(new SeatingRule(RuleType.GenderMix, "男女搭配")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        genderMix.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        SeatingRule occlusion = Add(new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        occlusion.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        SeatingRule deskmateHeight = Add(new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        deskmateHeight.SetParam(SeatingRule.ParamKeys.N, "12");
        SeatingRule deskmateGrade = Add(new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        });
        deskmateGrade.SetParam(SeatingRule.ParamKeys.N, "18");
        Add(new SeatingRule(RuleType.GradeStratification, "成绩分层")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        });
        Add(new SeatingRule(RuleType.GroupMix, "同组分散")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        });
        int customIndex = 0;
        while (rules.Count < target)
        {
            customIndex++;
            Add(new SeatingRule(RuleType.MustInSeatRange, "补充范围" + customIndex)
            {
                StudentSelector = StudentSelectorType.All,
                SeatRange = customIndex % 2 == 0 ? SeatRangeType.FrontRows : SeatRangeType.BackRows,
                SeatRangeValue = (1 + (customIndex % Math.Max(1, third))).ToString(CultureInfo.InvariantCulture),
                Priority = RulePriority.Low
            });
        }
        return rules;
    }
}
