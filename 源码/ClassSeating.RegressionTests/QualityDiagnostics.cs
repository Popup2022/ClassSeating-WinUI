// 只读质量诊断入口（--diagnose-quality）：固定种子、固定 10 场景，不写入用户数据、不改变评分口径。
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;

internal static class SeatingQualityDiagnostics
{
    internal const int FixedSeed = 20261215;

    public static int Run()
    {
        Run("S1-30-vision-3desk", BuildS1());
        Run("S2-40-mixed-2desk", BuildS2());
        Run("S3-45-group-6x8", BuildS3());
        Run("S4-48-separation", BuildS4());
        Run("S5-60-full-8x8", BuildS5());
        Run("S6-36-irregular-nodek", BuildS6());
        Run("S7-24-history", BuildS7());
        Run("S8-40-hard-pairs", BuildS8());
        Run("S9-72-limit-1s", BuildS9());
        Run("S10-30-tight-hard-groups", BuildS10());
        return 0;
    }

    internal sealed class Scenario
    {
        public Classroom Room;
        public List<Student> Students;
        public List<SeatingRule> Rules = [];
        public List<SeatingSnapshot> History = [];
        public SolveStrength Strength = SolveStrength.High;
        public int MaxSeconds = 0;
        public int Randomness = 0;
        public bool Ga = false;
    }

    private static void Run(string name, Scenario sc)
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
        Console.WriteLine("SCN\t" + name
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
            + "\tHash=" + LayoutHash(sc.Room));
        if (r.Violations != null && r.Violations.Count > 0)
        {
            Console.WriteLine("VIO\t" + name + "\t" + string.Join(" ; ", r.Violations.Select(v =>
                v.RuleName + "[" + v.Priority + "]d=" + v.Deviation.ToString("0.###"))));
        }
    }

    internal static string LayoutHash(Classroom room)
    {
        StringBuilder b = new();
        for (int r = 0; r < room.Rows; r++)
            for (int c = 0; c < room.Columns; c++)
            {
                Seat seat = room.Seats[r, c];
                b.Append(!seat.IsActive ? "#" : seat.Student == null ? "-" : seat.Student.Id);
                b.Append(';');
            }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(b.ToString())))[..16];
    }

    private static string Obj(ObjectiveVector o)
    {
        if (o == null) return "-";
        return string.Join(";", o.Levels.Select(l => l.UnmetCount + ":" + l.DeviationSum.ToString("0.####") + ":" + l.WorstDeviation.ToString("0.####")));
    }

    private static List<Student> MakeStudents(int count, int groupCount, bool useGroups = true)
    {
        List<Student> list = [];
        for (int i = 0; i < count; i++)
        {
            Student s = new("学生" + (i + 1)) { Id = "s" + i.ToString("00") };
            s.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            s.Vision = 4.0 + ((i * 7) % 11) * 0.1;
            s.Height = 148 + ((i * 13) % 38);
            s.Grade = 55 + ((i * 11) % 45);
            s.StudentNumber = (i + 1).ToString("000");
            s.IsLeader = i < 4;
            if (useGroups && groupCount > 0)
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
                Name = "诊断历史" + (h + 1),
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

    private static SeatingRule AddRule(Scenario sc, SeatingRule rule, int minSat = 100)
    {
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, minSat.ToString());
        sc.Rules.Add(rule);
        return rule;
    }

    private static SeatingRule GroupRange(Scenario sc, string name, string group, SeatRangeType range, string value, RulePriority priority)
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

    private static SeatingRule LeaderFront(Scenario sc, int rows, RulePriority priority = RulePriority.Hard)
    {
        return AddRule(sc, new SeatingRule(RuleType.MustInSeatRange, "班干部前排")
        {
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "True",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = rows.ToString(),
            Priority = priority
        });
    }

    private static SeatingRule AllRule(Scenario sc, RuleType type, string name, RulePriority priority)
    {
        return AddRule(sc, new SeatingRule(type, name)
        {
            StudentSelector = StudentSelectorType.All,
            Priority = priority
        });
    }

    private static Scenario NewScenario(int rows, int cols, int students, int perDesk, int groups, bool hasDesks = true, bool useGroups = true)
    {
        Classroom room = new(rows, cols)
        {
            StudentsPerDesk = perDesk,
            HasDeskmates = hasDesks
        };
        if (hasDesks) room.ResetDeskmateGroupsToDefault(perDesk);
        var sc = new Scenario { Room = room, Students = MakeStudents(students, groups, useGroups) };
        return sc;
    }

    private static Scenario BuildS1()
    {
        var sc = NewScenario(5, 6, 30, 3, 5);
        GroupRange(sc, "一组左半区", "第1组", SeatRangeType.LeftColumns, "3", RulePriority.Hard);
        GroupRange(sc, "四组右半区", "第4组", SeatRangeType.RightColumns, "3", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        AddRule(sc, new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium }).SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var dh = AddRule(sc, new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium });
        dh.SetParam(SeatingRule.ParamKeys.N, "12");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low });
        dg.SetParam(SeatingRule.ParamKeys.N, "18");
        AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low, HistoryCompareCount = 2 });
        sc.History = MakeHistory(sc.Room, sc.Students);
        return sc;
    }

    private static Scenario BuildS2()
    {
        var sc = NewScenario(8, 5, 40, 2, 4);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "2", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "2", RulePriority.Hard);
        GroupRange(sc, "三组前区", "第3组", SeatRangeType.FrontRows, "4", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "4", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var oc = AllRule(sc, RuleType.AvoidOcclusion, "避免遮挡", RulePriority.Medium); oc.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium, HistoryCompareCount = 2 });
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        sc.History = MakeHistory(sc.Room, sc.Students);
        return sc;
    }

    internal static Scenario BuildS3()
    {
        var sc = NewScenario(8, 6, 45, 2, 4);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "3", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "3", RulePriority.Hard);
        GroupRange(sc, "三组后区", "第3组", SeatRangeType.BackRows, "4", RulePriority.Hard);
        GroupRange(sc, "四组前区", "第4组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.GroupConcentrate, "同组相邻", RulePriority.Medium);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var dh = AddRule(sc, new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dh.SetParam(SeatingRule.ParamKeys.N, "12");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low, HistoryCompareCount = 2 });
        sc.History = MakeHistory(sc.Room, sc.Students);
        return sc;
    }

    private static Scenario BuildS4()
    {
        var sc = NewScenario(6, 8, 48, 2, 4);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "4", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "4", RulePriority.Hard);
        GroupRange(sc, "三组后区", "第3组", SeatRangeType.BackRows, "3", RulePriority.Hard);
        GroupRange(sc, "四组前区", "第4组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        LeaderFront(sc, 2);
        foreach (var pair in new[] { ("s01", "s03"), ("s05", "s07"), ("s13", "s15"), ("s21", "s23"), ("s31", "s33"), ("s39", "s41") })
        {
            AddRule(sc, new SeatingRule(RuleType.DeskmateForbidden, "禁止同桌" + pair.Item1 + pair.Item2)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [pair.Item1, pair.Item2],
                Priority = RulePriority.Hard
            });
        }
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var oc = AllRule(sc, RuleType.AvoidOcclusion, "避免遮挡", RulePriority.Medium); oc.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        AddRule(sc, new SeatingRule(RuleType.NotSameDeskmateAsPrev, "避免连续同桌") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low, HistoryCompareCount = 1 });
        sc.History = MakeHistory(sc.Room, sc.Students);
        return sc;
    }

    internal static Scenario BuildS5()
    {
        var sc = NewScenario(8, 8, 60, 2, 4);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "2", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "2", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var dh = AddRule(sc, new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium }); dh.SetParam(SeatingRule.ParamKeys.N, "12");
        var oc = AllRule(sc, RuleType.AvoidOcclusion, "避免遮挡", RulePriority.Medium); oc.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low, HistoryCompareCount = 2 });
        sc.History = MakeHistory(sc.Room, sc.Students);
        return sc;
    }

    private static Scenario BuildS6()
    {
        var sc = NewScenario(6, 7, 36, 1, 4, hasDesks: false);
        sc.Room.Seats[0, 6].IsActive = false;
        sc.Room.Seats[5, 0].IsActive = false;
        sc.Room.Seats[5, 6].IsActive = false;
        sc.Room.Seats[3, 6].IsActive = false;
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "3", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "2", RulePriority.Hard);
        GroupRange(sc, "三组前区", "第3组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "3", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        AllRule(sc, RuleType.GroupConcentrate, "同组相邻", RulePriority.Medium);
        var oc = AllRule(sc, RuleType.AvoidOcclusion, "避免遮挡", RulePriority.Medium); oc.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var dist = AddRule(sc, new SeatingRule(RuleType.DistanceAtLeast, "保持距离")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s00", "s20"],
            Priority = RulePriority.Low
        }); dist.SetParam(SeatingRule.ParamKeys.Distance, "4");
        return sc;
    }

    private static Scenario BuildS7()
    {
        var sc = NewScenario(4, 6, 24, 2, 4);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "2", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "2", RulePriority.Hard);
        LeaderFront(sc, 2);
        AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium, HistoryCompareCount = 2 });
        AddRule(sc, new SeatingRule(RuleType.NotSameRowAsPrev, "避免连续同排") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium, HistoryCompareCount = 1 });
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        AddRule(sc, new SeatingRule(RuleType.NotSameDeskmateAsPrev, "避免连续同桌") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low, HistoryCompareCount = 1 });
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        sc.History = MakeHistory(sc.Room, sc.Students);
        return sc;
    }

    private static Scenario BuildS8()
    {
        var sc = NewScenario(5, 8, 40, 2, 4);
        GroupRange(sc, "一组前区", "第1组", SeatRangeType.FrontRows, "2", RulePriority.Hard);
        GroupRange(sc, "二组后区", "第2组", SeatRangeType.BackRows, "2", RulePriority.Hard);
        GroupRange(sc, "三组左区", "第3组", SeatRangeType.LeftColumns, "4", RulePriority.Hard);
        GroupRange(sc, "四组右区", "第4组", SeatRangeType.RightColumns, "4", RulePriority.Hard);
        foreach (var pair in new[] { ("s01", "s02"), ("s05", "s07"), ("s11", "s13"), ("s19", "s21") })
        {
            AddRule(sc, new SeatingRule(RuleType.DeskmateForbidden, "禁止同桌" + pair.Item1 + pair.Item2)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [pair.Item1, pair.Item2],
                Priority = RulePriority.Hard
            });
        }
        AddRule(sc, new SeatingRule(RuleType.LeftRightAdjacent, "左右相邻")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s25", "s26"],
            Priority = RulePriority.Hard
        });
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        return sc;
    }

    private static Scenario BuildS9()
    {
        var sc = NewScenario(9, 8, 72, 2, 4);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "2", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "2", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var oc = AllRule(sc, RuleType.AvoidOcclusion, "避免遮挡", RulePriority.Medium); oc.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var dh = AddRule(sc, new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium }); dh.SetParam(SeatingRule.ParamKeys.N, "12");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        AddRule(sc, new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low, HistoryCompareCount = 2 });
        sc.History = MakeHistory(sc.Room, sc.Students);
        sc.Strength = SolveStrength.Balanced;
        sc.MaxSeconds = 1;
        return sc;
    }

    private static Scenario BuildS10()
    {
        var sc = NewScenario(5, 6, 30, 3, 5);
        GroupRange(sc, "一组左区", "第1组", SeatRangeType.LeftColumns, "3", RulePriority.Hard);
        GroupRange(sc, "一组前区", "第1组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        GroupRange(sc, "二组右区", "第2组", SeatRangeType.RightColumns, "3", RulePriority.Hard);
        GroupRange(sc, "二组前区", "第2组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        GroupRange(sc, "三组左区", "第3组", SeatRangeType.LeftColumns, "3", RulePriority.Hard);
        GroupRange(sc, "三组后区", "第3组", SeatRangeType.BackRows, "2", RulePriority.Hard);
        GroupRange(sc, "四组右区", "第4组", SeatRangeType.RightColumns, "3", RulePriority.Hard);
        GroupRange(sc, "四组后区", "第4组", SeatRangeType.BackRows, "2", RulePriority.Hard);
        GroupRange(sc, "五组前区", "第5组", SeatRangeType.FrontRows, "3", RulePriority.Hard);
        LeaderFront(sc, 2);
        AllRule(sc, RuleType.VisionPriority, "视力优先", RulePriority.Medium);
        AllRule(sc, RuleType.HeightSort, "身高排序", RulePriority.Medium);
        var gm = AllRule(sc, RuleType.GenderMix, "男女搭配", RulePriority.Medium); gm.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var dg = AddRule(sc, new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }); dg.SetParam(SeatingRule.ParamKeys.N, "18");
        return sc;
    }
}
