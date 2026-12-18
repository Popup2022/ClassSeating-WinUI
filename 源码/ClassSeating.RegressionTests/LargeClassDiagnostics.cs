// 只读大班级诊断入口（--diagnose-large-class）：固定种子、固定场景，不写入用户数据、不改变评分口径。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using ClassSeating.Models;
using ClassSeating.Services;

internal static class SeatingLargeClassDiagnostics
{
    private const int FixedSeed = 20261215;

    public static int Run(string filter)
    {
        List<(string Name, SeatingQualityDiagnostics.Scenario Scenario)> scenarios =
        [
            ("L1-64-mixed-8x10", BuildL1()),
            ("L2-96-mixed-10x12", BuildL2()),
            ("L3-120-mixed-10x14", BuildL3()),
            ("L4-150-nodek-12x13", BuildL4()),
            ("L5-240-mixed-16x16", BuildL5()),
            ("L6-360-mixed-20x20", BuildL6()),
            ("L7-120-limit-2s", BuildL7()),
            ("L8-240-limit-3s", BuildL8()),
            ("L9-360-limit-5s", BuildL9())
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

    private static void Run(string name, SeatingQualityDiagnostics.Scenario sc)
    {
        var solver = new SeatingSolver(sc.Room, sc.Students, sc.Rules)
        {
            Strength = sc.Strength,
            MaxSeconds = sc.MaxSeconds,
            Seed = FixedSeed,
            SearchRandomness = sc.Randomness,
            UseGeneticAlgorithm = sc.Ga,
            UseParetoPopulation = false
        };
        if (sc.History.Count > 0) solver.SetHistorySnapshots(sc.History);
        Stopwatch sw = Stopwatch.StartNew();
        SeatingResult r = solver.Solve();
        sw.Stop();
        Console.WriteLine("LCN\t" + name
            + "\tN=" + sc.Students.Count
            + "\tR=" + sc.Room.Rows + "x" + sc.Room.Columns
            + "\tActive=" + sc.Room.GetActiveSeats().Count
            + "\tRules=" + sc.Rules.Count
            + "\tStrength=" + sc.Strength
            + "\tMaxSec=" + sc.MaxSeconds
            + "\tSuccess=" + r.IsSuccess
            + "\tHard=" + r.HardConstraintsSatisfied + "/" + r.HardConstraintsTotal
            + "\tStop=" + r.StopReason
            + "\tMs=" + sw.ElapsedMilliseconds
            + "\tEval=" + r.Evaluations
            + "\tFull=" + r.FullEvaluations
            + "\tInc=" + r.IncrementalEvaluations
            + "\tIter=" + r.Iterations
            + "\tRestart=" + r.RestartCount
            + "\tLNS=" + r.LnsAttempts + "/" + r.LnsRebuildCompleted + "/" + r.LnsImprovements
            + "/" + r.LnsBacktrackSearches + "/" + r.LnsRepairMoves + "/" + r.LnsRulesTargeted
            + "\tInit=" + Obj(r.InitialObjective)
            + "\tBest=" + Obj(r.BestObjective)
            + "\tHash=" + SeatingQualityDiagnostics.LayoutHash(sc.Room));
        if (r.Violations != null && r.Violations.Count > 0)
        {
            Console.WriteLine("LVIO\t" + name + "\t" + string.Join(" ; ", r.Violations.Select(v =>
                v.RuleName + "[" + v.Priority + "]d=" + v.Deviation.ToString("0.###"))));
        }
        if (!r.IsSuccess && r.PreflightMessages != null)
        {
            foreach (string message in r.PreflightMessages)
                Console.WriteLine("LPRE\t" + name + "\t" + message);
        }
    }

    private static string Obj(ObjectiveVector o)
    {
        if (o == null) return "-";
        return string.Join(";", o.Levels.Select(l =>
            l.UnmetCount + ":" + l.DeviationSum.ToString("0.####") + ":" + l.WorstDeviation.ToString("0.####")));
    }

    private static List<Student> MakeStudents(int count, int groupCount)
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
            s.IsLeader = i < Math.Min(10, Math.Max(4, count / 16));
            if (groupCount > 0)
            {
                int per = (count + groupCount - 1) / groupCount;
                int g = Math.Min(groupCount - 1, i / per);
                s.Group = "第" + (g + 1) + "组";
            }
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
                Name = "大班诊断历史" + (h + 1),
                CreateTime = new DateTime(2026, 2, 1 + h),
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

    private static SeatingRule AddRule(SeatingQualityDiagnostics.Scenario sc, SeatingRule rule, int minSat = 100)
    {
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, minSat.ToString());
        sc.Rules.Add(rule);
        return rule;
    }

    private static SeatingRule GroupRange(SeatingQualityDiagnostics.Scenario sc, string name, string group,
        SeatRangeType range, string value, RulePriority priority)
    {
        return AddRule(sc, new SeatingRule(RuleType.MustInSeatRange, name)
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = group,
            SeatRange = range,
            SeatRangeValue = value,
            Priority = priority
        });
    }

    private static SeatingRule LeaderFront(SeatingQualityDiagnostics.Scenario sc, int rows)
    {
        return AddRule(sc, new SeatingRule(RuleType.MustInSeatRange, "班干部前排")
        {
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "True",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = rows.ToString(),
            Priority = RulePriority.Hard
        });
    }

    private static SeatingRule AllRule(SeatingQualityDiagnostics.Scenario sc, RuleType type, string name, RulePriority priority)
    {
        return AddRule(sc, new SeatingRule(type, name)
        {
            StudentSelector = StudentSelectorType.All,
            Priority = priority
        });
    }

    private static SeatingRule Fixed(SeatingQualityDiagnostics.Scenario sc, string id, int row, int col)
    {
        return AddRule(sc, new SeatingRule(RuleType.FixedPosition, "固定座位" + id)
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [id],
            TargetRow = row,
            TargetColumn = col,
            Priority = RulePriority.Hard
        });
    }

    private static SeatingRule DeskmateForbidden(SeatingQualityDiagnostics.Scenario sc, string a, string b)
    {
        return AddRule(sc, new SeatingRule(RuleType.DeskmateForbidden, "禁止同桌" + a + b)
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [a, b],
            Priority = RulePriority.Hard
        });
    }

    private static SeatingQualityDiagnostics.Scenario NewScenario(int rows, int cols, int students, int perDesk,
        int groups, bool hasDesks = true)
    {
        Classroom room = new(rows, cols)
        {
            StudentsPerDesk = perDesk,
            HasDeskmates = hasDesks
        };
        if (hasDesks) room.ResetDeskmateGroupsToDefault(perDesk);
        return new SeatingQualityDiagnostics.Scenario { Room = room, Students = MakeStudents(students, groups) };
    }

    private static void AddStandardSoftRules(SeatingQualityDiagnostics.Scenario sc, bool includeAvoidOcclusion,
        bool includeDeskmateHeight, bool includeGradeBalance, bool includeGenderMix, bool includeHistory)
    {
        AllRule(sc, RuleType.GroupConcentrate, "同组相邻", RulePriority.Medium);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        if (includeGenderMix)
        {
            var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium);
            gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        }
        if (includeAvoidOcclusion)
        {
            var oc = AllRule(sc, RuleType.AvoidOcclusion, "避免遮挡", RulePriority.Medium);
            oc.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        }
        if (includeDeskmateHeight)
        {
            var dh = AddRule(sc, new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            });
            dh.SetParam(SeatingRule.ParamKeys.N, "12");
        }
        if (includeGradeBalance)
        {
            var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Low
            });
            dg.SetParam(SeatingRule.ParamKeys.N, "18");
        }
        if (includeHistory)
        {
            AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Low,
                HistoryCompareCount = 2
            });
            AddRule(sc, new SeatingRule(RuleType.NotSameDeskmateAsPrev, "避免连续同桌")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Low,
                HistoryCompareCount = 1
            });
            sc.History = MakeHistory(sc.Room, sc.Students);
        }
    }

    private static SeatingQualityDiagnostics.Scenario BuildL1()
    {
        var sc = NewScenario(8, 10, 64, 2, 4);
        sc.Room.Seats[0, 9].IsActive = false;
        sc.Room.Seats[7, 9].IsActive = false;
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "3", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "3", RulePriority.Hard);
        GroupRange(sc, "三组前区", "第3组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "3", RulePriority.Hard);
        LeaderFront(sc, 2);
        Fixed(sc, "s010", 2, 0);
        Fixed(sc, "s020", 4, 9);
        Fixed(sc, "s040", 0, 4);
        AddRule(sc, new SeatingRule(RuleType.DeskmatePair, "同桌配对")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s021", "s022"],
            Priority = RulePriority.Hard
        });
        DeskmateForbidden(sc, "s031", "s033");
        DeskmateForbidden(sc, "s041", "s043");
        AddStandardSoftRules(sc, includeAvoidOcclusion: true, includeDeskmateHeight: true,
            includeGradeBalance: true, includeGenderMix: true, includeHistory: true);
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL2()
    {
        var sc = NewScenario(10, 12, 96, 2, 4);
        sc.Room.Seats[0, 11].IsActive = false;
        sc.Room.Seats[9, 0].IsActive = false;
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "4", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "4", RulePriority.Hard);
        GroupRange(sc, "三组前区", "第3组", SeatRangeType.FrontRows, "4", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "4", RulePriority.Hard);
        LeaderFront(sc, 2);
        Fixed(sc, "s030", 1, 10);
        Fixed(sc, "s060", 0, 4);
        Fixed(sc, "s072", 9, 6);
        DeskmateForbidden(sc, "s051", "s053");
        DeskmateForbidden(sc, "s061", "s063");
        DeskmateForbidden(sc, "s081", "s083");
        DeskmateForbidden(sc, "s091", "s093");
        AddStandardSoftRules(sc, includeAvoidOcclusion: true, includeDeskmateHeight: true,
            includeGradeBalance: true, includeGenderMix: true, includeHistory: true);
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL3()
    {
        var sc = NewScenario(10, 14, 120, 2, 4);
        sc.Room.Seats[0, 13].IsActive = false;
        sc.Room.Seats[9, 0].IsActive = false;
        sc.Room.Seats[4, 7].IsActive = false;
        sc.Room.Seats[5, 6].IsActive = false;
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "4", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "4", RulePriority.Hard);
        GroupRange(sc, "三组前区", "第3组", SeatRangeType.FrontRows, "4", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "4", RulePriority.Hard);
        LeaderFront(sc, 2);
        Fixed(sc, "s030", 3, 13);
        Fixed(sc, "s060", 1, 3);
        Fixed(sc, "s090", 9, 5);
        DeskmateForbidden(sc, "s071", "s073");
        DeskmateForbidden(sc, "s081", "s083");
        DeskmateForbidden(sc, "s101", "s103");
        DeskmateForbidden(sc, "s111", "s113");
        AddStandardSoftRules(sc, includeAvoidOcclusion: true, includeDeskmateHeight: true,
            includeGradeBalance: true, includeGenderMix: true, includeHistory: true);
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL4()
    {
        var sc = NewScenario(12, 13, 150, 1, 5, hasDesks: false);
        sc.Room.Seats[0, 0].IsActive = false;
        sc.Room.Seats[11, 12].IsActive = false;
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "5", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "4", RulePriority.Hard);
        GroupRange(sc, "三组前区", "第3组", SeatRangeType.FrontRows, "4", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "3", RulePriority.Hard);
        GroupRange(sc, "五组前八排", "第5组", SeatRangeType.FrontRows, "8", RulePriority.Hard);
        LeaderFront(sc, 2);
        Fixed(sc, "s010", 3, 1);
        Fixed(sc, "s040", 1, 11);
        Fixed(sc, "s070", 2, 4);
        Fixed(sc, "s100", 11, 4);
        AddStandardSoftRules(sc, includeAvoidOcclusion: true, includeDeskmateHeight: false,
            includeGradeBalance: false, includeGenderMix: false, includeHistory: true);
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL5()
    {
        var sc = NewScenario(16, 16, 240, 2, 4);
        foreach (var (r, c) in new[] { (0, 0), (0, 15), (15, 0), (15, 15), (7, 8), (8, 7), (3, 12), (12, 3) })
            sc.Room.Seats[r, c].IsActive = false;
        GroupRange(sc, "一组前八排", "第1组", SeatRangeType.FrontRows, "8", RulePriority.Hard);
        GroupRange(sc, "二组后八排", "第2组", SeatRangeType.BackRows, "8", RulePriority.Hard);
        GroupRange(sc, "三组左区", "第3组", SeatRangeType.LeftColumns, "4", RulePriority.Hard);
        GroupRange(sc, "四组右区", "第4组", SeatRangeType.RightColumns, "4", RulePriority.Hard);
        LeaderFront(sc, 3);
        Fixed(sc, "s020", 4, 2);
        Fixed(sc, "s080", 9, 13);
        Fixed(sc, "s140", 4, 1);
        Fixed(sc, "s200", 15, 14);
        DeskmateForbidden(sc, "s101", "s103");
        DeskmateForbidden(sc, "s121", "s123");
        DeskmateForbidden(sc, "s161", "s163");
        DeskmateForbidden(sc, "s201", "s203");
        AddStandardSoftRules(sc, includeAvoidOcclusion: true, includeDeskmateHeight: true,
            includeGradeBalance: true, includeGenderMix: true, includeHistory: true);
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL6()
    {
        var sc = NewScenario(20, 20, 360, 2, 4);
        foreach (var (r, c) in new[]
                 {
                     (0, 0), (0, 19), (19, 0), (19, 19),
                     (0, 7), (0, 12), (19, 7), (19, 12),
                     (5, 0), (5, 19), (14, 0), (14, 19),
                     (9, 9), (9, 10), (10, 9), (10, 10)
                 })
            sc.Room.Seats[r, c].IsActive = false;
        GroupRange(sc, "一组前十二排", "第1组", SeatRangeType.FrontRows, "12", RulePriority.Hard);
        GroupRange(sc, "二组后十二排", "第2组", SeatRangeType.BackRows, "12", RulePriority.Hard);
        GroupRange(sc, "三组左八列", "第3组", SeatRangeType.LeftColumns, "8", RulePriority.Hard);
        GroupRange(sc, "四组右八列", "第4组", SeatRangeType.RightColumns, "8", RulePriority.Hard);
        LeaderFront(sc, 3);
        Fixed(sc, "s030", 4, 2);
        Fixed(sc, "s065", 9, 1);
        Fixed(sc, "s120", 16, 17);
        Fixed(sc, "s155", 16, 18);
        Fixed(sc, "s210", 2, 5);
        Fixed(sc, "s300", 19, 14);
        foreach (var (a, b) in new[]
                 {
                     ("s101", "s103"), ("s131", "s133"), ("s181", "s183"),
                     ("s241", "s243"), ("s281", "s283"), ("s341", "s343")
                 })
            DeskmateForbidden(sc, a, b);
        AddStandardSoftRules(sc, includeAvoidOcclusion: true, includeDeskmateHeight: true,
            includeGradeBalance: true, includeGenderMix: true, includeHistory: true);
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL7()
    {
        var sc = BuildL3();
        sc.Strength = SolveStrength.Balanced;
        sc.MaxSeconds = 2;
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL8()
    {
        var sc = BuildL5();
        sc.Strength = SolveStrength.Balanced;
        sc.MaxSeconds = 3;
        return sc;
    }

    private static SeatingQualityDiagnostics.Scenario BuildL9()
    {
        var sc = BuildL6();
        sc.Strength = SolveStrength.Balanced;
        sc.MaxSeconds = 5;
        return sc;
    }
}
