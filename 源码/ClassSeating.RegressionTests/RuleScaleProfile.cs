// 只读规则规模性能分析入口（--profile-rule-scale）：固定种子/固定场景，不写入用户数据、不改变评分口径。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;

internal static class RuleScaleProfile
{
    public static int Run(string filter)
    {
        List<(string Name, ProfileScenario Scenario)> scenarios =
        [
            ("P1-60-6x10", Build(60, 6, 10)),
            ("P2-120-10x12", Build(120, 10, 12)),
            ("P3-240-16x15", Build(240, 16, 15)),
            ("P4-360-20x18", Build(360, 20, 18))
        ];
        foreach (var entry in scenarios)
        {
            if (!string.IsNullOrEmpty(filter)
                && entry.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                continue;
            Run(entry.Name, entry.Scenario);
        }
        return 0;
    }

    private sealed class ProfileScenario
    {
        public Classroom Room;
        public List<Student> Students;
        public List<SeatingRule> Rules;
        public List<SeatingSnapshot> History;
    }

    private static void Run(string name, ProfileScenario sc)
    {
        int customCount = sc.Rules.Count(r => r.StudentSelector == StudentSelectorType.ByCustom);
        var eval = Measure(() =>
        {
            RuleEngine engine = NewEngine(sc);
            List<RuleViolation> violations = engine.CollectViolations();
            return EvalSignature(violations, engine, sc);
        });
        var pre = Measure(() =>
        {
            RuleEngine engine = NewEngine(sc);
            List<string> messages = engine.CollectPreflightMessages();
            return messages.Count + ":" + HashLines(messages);
        });
        var diag = Measure(() =>
        {
            ClassGroup cls = BuildClass(sc);
            var result = new SeatingResult { IsSuccess = true, StopReason = SolveStopReason.Completed };
            List<string> messages = SeatingDiagnosis.Build(result, cls, false);
            return messages.Count + ":" + HashLines(messages);
        });
        var stats = Measure(() =>
        {
            RuleEngine engine = NewEngine(sc);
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
        var rules = Measure(() =>
        {
            RuleEngine engine = NewEngine(sc);
            engine.BeginSolveSelectionCache();
            try
            {
                _ = engine.CollectViolations();
                StringBuilder sb = new();
                int analyzed = 0;
                foreach (SeatingRule rule in sc.Rules)
                {
                    if (!engine.IsStandaloneRule(rule)) continue;
                    string reason = engine.DescribeInvalidRule(rule);
                    sb.Append(rule.Id).Append(':').Append(reason ?? "-").Append(':');
                    bool scored = engine.IsScoredRule(rule);
                    sb.Append(scored ? '1' : '0');
                    if (reason == null && scored)
                    {
                        RuleAnalysis a = engine.AnalyzeRuleUsingCache(rule);
                        analyzed++;
                        sb.Append(':').Append(a.IsSatisfied ? '1' : '0').Append(':');
                        sb.Append(a.Deviation.ToString("R", CultureInfo.InvariantCulture)).Append(':');
                        sb.Append(a.IssueCount).Append(':').Append(a.EvaluatedCount);
                    }
                    sb.Append('|');
                }
                sb.Append("N=").Append(analyzed);
                return sb.ToString();
            }
            finally
            {
                engine.EndSolveSelectionCache();
            }
        });
        Console.WriteLine("RSP\t" + name
            + "\tN=" + sc.Students.Count
            + "\tR=" + sc.Room.Rows + "x" + sc.Room.Columns
            + "\tRules=" + sc.Rules.Count
            + "\tCustom=" + customCount
            + "\tEvalMs=" + eval.Ms.ToString("0.00", CultureInfo.InvariantCulture)
            + "\tPreMs=" + pre.Ms.ToString("0.00", CultureInfo.InvariantCulture)
            + "\tDiagMs=" + diag.Ms.ToString("0.00", CultureInfo.InvariantCulture)
            + "\tStatsMs=" + stats.Ms.ToString("0.00", CultureInfo.InvariantCulture)
            + "\tRulesMs=" + rules.Ms.ToString("0.00", CultureInfo.InvariantCulture)
            + "\tEvalSig=" + Fnv(eval.Value)
            + "\tPreSig=" + Fnv(pre.Value)
            + "\tDiagSig=" + Fnv(diag.Value)
            + "\tStatsSig=" + Fnv(stats.Value)
            + "\tRulesSig=" + Fnv(rules.Value));
    }

    private static (double Ms, string Value) Measure(Func<string> action)
    {
        action();
        double best = double.MaxValue;
        string value = "";
        for (int i = 0; i < 3; i++)
        {
            Stopwatch sw = Stopwatch.StartNew();
            value = action();
            sw.Stop();
            double ms = sw.Elapsed.TotalMilliseconds;
            if (ms < best) best = ms;
        }
        return (best, value);
    }

    private static RuleEngine NewEngine(ProfileScenario sc)
    {
        RuleEngine engine = new(sc.Room, sc.Students, sc.Rules);
        engine.SetHistorySnapshots(sc.History);
        return engine;
    }

    private static ClassGroup BuildClass(ProfileScenario sc)
    {
        ClassGroup cls = new()
        {
            Name = "规则规模分析",
            Classroom = sc.Room,
            Students = [.. sc.Students],
            Rules = [.. sc.Rules],
            Snapshots = [.. sc.History]
        };
        return cls;
    }

    private static string EvalSignature(List<RuleViolation> violations, RuleEngine engine, ProfileScenario sc)
    {
        StringBuilder sb = new();
        foreach (RuleViolation v in violations)
        {
            sb.Append(v.RuleId).Append(':').Append(v.Priority).Append(':');
            sb.Append(v.Penalty.ToString("R", CultureInfo.InvariantCulture)).Append(':');
            sb.Append(v.Deviation.ToString("R", CultureInfo.InvariantCulture)).Append('|');
        }
        sb.Append("N=").Append(violations.Count);
        foreach (SeatingRule rule in sc.Rules)
        {
            if (!engine.IsStandaloneRule(rule)) continue;
            sb.Append('|').Append(rule.Id).Append(':');
            sb.Append(engine.EvaluateRule(rule) ? '1' : '0');
        }
        return sb.ToString();
    }

    private static string HashLines(List<string> lines)
    {
        return Fnv(string.Join("\n", lines));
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

    private static ProfileScenario Build(int count, int rows, int cols)
    {
        Classroom room = new(rows, cols)
        {
            StudentsPerDesk = 2,
            HasDeskmates = true
        };
        room.ResetDeskmateGroupsToDefault(2);
        List<Student> students = MakeStudents(count);
        List<Seat> seats = room.GetActiveSeats();
        for (int i = 0; i < students.Count && i < seats.Count; i++)
            seats[i].Student = students[i];
        List<SeatingSnapshot> history = MakeHistory(room, students);

        List<SeatingRule> rules = [];
        int seq = 0;
        SeatingRule Add(SeatingRule rule, int minSat = 100)
        {
            rule.Id = "p" + (++seq).ToString("000");
            rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, minSat.ToString(CultureInfo.InvariantCulture));
            rules.Add(rule);
            return rule;
        }
        string Id(int index) => students[Math.Min(count - 1, Math.Max(0, index))].Id;

        int third = Math.Max(1, rows / 3);
        int quarterCols = Math.Max(1, cols / 4);
        Add(new SeatingRule(RuleType.MustInSeatRange, "一组前排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第1组",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = third.ToString(),
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "二组后排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第2组",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = third.ToString(),
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "三组左区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第3组",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = quarterCols.ToString(),
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "四组右区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第4组",
            SeatRange = SeatRangeType.RightColumns,
            SeatRangeValue = quarterCols.ToString(),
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
        Add(new SeatingRule(RuleType.MustBeFrontRow, "自定义条件前排")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >= 90",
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
        int multiBase = Math.Min(count - 4, 50);
        Add(new SeatingRule(RuleType.MultiTogether, "多人相邻")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(multiBase), Id(multiBase + 1), Id(multiBase + 2), Id(multiBase + 3)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MultiApart, "多人分散")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(multiBase), Id(multiBase + 1), Id(multiBase + 2), Id(multiBase + 3)],
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MultiSameDesk, "多人同桌")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [Id(multiBase), Id(multiBase + 1)],
            Priority = RulePriority.Low
        });
        Add(new SeatingRule(RuleType.GroupConcentrate, "同组相邻")
        {
            StudentSelector = StudentSelectorType.All,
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

        // 自定义条件规则仅使用新旧解析器语义完全一致的语法，便于前后性能/结果同口径对比。
        Add(new SeatingRule(RuleType.MustInSeatRange, "自定义条件组1")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >= 80 && Group ~ ^第[12]组$",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "4",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.Custom, "自定义条件复合")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >= 70;IsLeader = 是 || Height > 160",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "4",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.Custom, "自定义条件正则")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "姓名 ~ ^学生[0-9]$ && 性别 = 女",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = "3",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "自定义属性条件")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "MathScore >= 70 || Notes ~ 靠",
            SeatRange = SeatRangeType.RightColumns,
            SeatRangeValue = "3",
            Priority = RulePriority.Medium
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "自定义多条件")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >= 60 && MathScore >= 60 && IsLeader != 是",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "5",
            Priority = RulePriority.Low
        });
        Add(new SeatingRule(RuleType.Custom, "自定义或条件")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Gender = 女 && Vision <= 4.6 || Height >= 175",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "3",
            Priority = RulePriority.Low
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "自定义备注条件")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Notes ~ 靠 || Group ~ 组$",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "3",
            Priority = RulePriority.Low
        });
        Add(new SeatingRule(RuleType.NotInSeatRange, "自定义否定")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade < 60 || Height < 155",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Low
        });
        return new ProfileScenario
        {
            Room = room,
            Students = students,
            Rules = rules,
            History = history
        };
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

    private static List<SeatingSnapshot> MakeHistory(Classroom room, List<Student> students, int count = 2)
    {
        List<SeatingSnapshot> history = [];
        List<Seat> seats = room.GetActiveSeats();
        for (int h = 0; h < count; h++)
        {
            SeatingSnapshot snap = new()
            {
                Name = "规则性能历史" + (h + 1),
                CreateTime = new DateTime(2026, 3, 1 + h),
                Rows = room.Rows,
                Columns = room.Columns,
                HasDeskmates = room.HasDeskmates,
                StudentsPerDesk = room.StudentsPerDesk,
                DeskmateGroups = room.DeskmateGroups.Select(g => new List<int>(g)).ToList()
            };
            for (int i = 0; i < students.Count && i < seats.Count; i++)
            {
                int pos = h == 0 ? i : students.Count - 1 - i;
                if (pos < 0 || pos >= seats.Count) pos = i % seats.Count;
                snap.Assignments.Add(new StudentSeatPair
                {
                    StudentId = students[i].Id,
                    Row = seats[pos].Row,
                    Column = seats[pos].Column
                });
            }
            history.Add(snap);
        }
        return history;
    }
}
