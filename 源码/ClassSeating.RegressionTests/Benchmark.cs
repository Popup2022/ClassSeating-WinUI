using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;

internal sealed class BenchmarkMetrics
{
    public string Scenario { get; set; }
    public bool IsSuccess { get; set; }
    public ObjectiveVector BestObjective { get; set; }
    public long Evaluations { get; set; }
    public long FullEvaluations { get; set; }
    public long IncrementalEvaluations { get; set; }
    public int Iterations { get; set; }
    public int LnsAttempts { get; set; }
    public int LnsRebuildCompleted { get; set; }
    public int LnsImprovements { get; set; }
    public int LnsBacktrackSearches { get; set; }
    public int LnsRepairMoves { get; set; }
    public long ElapsedMilliseconds { get; set; }
    public string LayoutHash { get; set; }

    public string DeterministicKey =>
        string.Join("|",
            Evaluations, FullEvaluations, IncrementalEvaluations, Iterations,
            LnsAttempts, LnsRebuildCompleted, LnsImprovements, LnsBacktrackSearches,
            LnsRepairMoves, LayoutHash,
            string.Join(",", BestObjective.Levels.Select(level =>
                level.UnmetCount + ":" + level.DeviationSum.ToString("R") + ":"
                + level.WorstDeviation.ToString("R"))));
}

/// <summary>
/// 跨机器可复现的排座基准：固定数据集、固定种子、随机度 0、不设墙钟截止。
/// 主要比较评估次数、SA 迭代次数、LNS 尝试/成功/回溯步数等算法指标，
/// 耗时仅作本机参考，不参与回归断言。
/// </summary>
internal static class SeatingBenchmark
{
    public const string FixedScenarioName = "fixed-high-30";
    public const int FixedSeed = 20261215;

    public static int RunCli(string[] args)
    {
        BenchmarkMetrics metrics = RunFixedScenario();
        PrintMetrics(metrics);
        BenchmarkMetrics tight = RunTightOverlapScenario();
        PrintMetrics(tight);
        return 0;
    }

    private static void PrintMetrics(BenchmarkMetrics metrics)
    {
        Console.WriteLine("=== 班级排座固定基准（" + metrics.Scenario + "）===");
        Console.WriteLine(metrics.Scenario == "tight-overlap-16"
            ? "配置：4×4 教室，16 名学生（满座），2 人同桌，10 条规则（4 条窄域重叠硬约束），Strength=High，"
                + "Seed=" + FixedSeed + "，SearchRandomness=0，MaxSeconds=0（无墙钟截止）"
            : "配置：5×6 教室，30 名学生（满座），3 人同桌，12 条规则，Strength=High，"
                + "Seed=" + FixedSeed + "，SearchRandomness=0，MaxSeconds=0（无墙钟截止）");
        Console.WriteLine("是否满足全部硬约束：" + metrics.IsSuccess);
        Console.WriteLine("最终目标(硬/高/中/低)：");
        for (int level = 0; level < metrics.BestObjective.Levels.Count; level++)
        {
            ObjectiveLevelSummary summary = metrics.BestObjective.Levels[level];
            Console.WriteLine("  [" + level + "] 未满足=" + summary.UnmetCount
                + " 偏差和=" + summary.DeviationSum.ToString("0.######")
                + " 最坏偏差=" + summary.WorstDeviation.ToString("0.######"));
        }
        Console.WriteLine("评估次数(Evaluations)=" + metrics.Evaluations
            + "（全量=" + metrics.FullEvaluations + "，增量=" + metrics.IncrementalEvaluations + "）");
        Console.WriteLine("SA迭代次数(Iterations)=" + metrics.Iterations);
        Console.WriteLine("LNS尝试(LnsAttempts)=" + metrics.LnsAttempts
            + "，重建完成(LnsRebuildCompleted)=" + metrics.LnsRebuildCompleted
            + "，改进(LnsImprovements)=" + metrics.LnsImprovements);
        double rebuildRate = metrics.LnsAttempts > 0
            ? (double)metrics.LnsRebuildCompleted / metrics.LnsAttempts : 0;
        double improveRate = metrics.LnsAttempts > 0
            ? (double)metrics.LnsImprovements / metrics.LnsAttempts : 0;
        Console.WriteLine("LNS重建完成率=" + rebuildRate.ToString("P1")
            + "，LNS改进率=" + improveRate.ToString("P1"));
        Console.WriteLine("LNS轻量回溯搜索(LnsBacktrackSearches)=" + metrics.LnsBacktrackSearches
            + "，回溯/换位移动(LnsRepairMoves)=" + metrics.LnsRepairMoves);
        Console.WriteLine("布局指纹(LayoutHash)=" + metrics.LayoutHash);
        Console.WriteLine("本机参考耗时=" + metrics.ElapsedMilliseconds + " ms（仅参考，不用于跨机器比较）");
        Console.WriteLine();
    }

    public static int RunFull60Cli()
    {
        var room = new Classroom(60, 60);
        List<Student> students = new(3600);
        for (int i = 0; i < 3600; i++)
        {
            Student student = new("满座" + i) { Id = "f" + i };
            student.Height = 150 + i % 40;
            students.Add(student);
        }
        var heightSort = new SeatingRule(RuleType.HeightSort, "身高梯度")
        {
            Id = "boundary-full-height",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        heightSort.ApplyCatalogDefaults();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Process process = Process.GetCurrentProcess();
        process.Refresh();
        long wsBefore = process.WorkingSet64;
        long managedBefore = GC.GetTotalMemory(true);
        long allocatedBefore = GC.GetTotalAllocatedBytes(true);

        var solver = new SeatingSolver(room, students, [heightSort])
        {
            MaxSeconds = 1,
            Seed = FixedSeed
        };
        Stopwatch watch = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        watch.Stop();

        process.Refresh();
        long peakWorkingSet = process.PeakWorkingSet64;
        long allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
        long managedAfterSolve = GC.GetTotalMemory(false);
        long managedRetained = GC.GetTotalMemory(true);

        StringBuilder builder = new();
        for (int r = 0; r < room.Rows; r++)
            for (int c = 0; c < room.Columns; c++)
            {
                builder.Append(room.Seats[r, c].Student == null ? "-" : room.Seats[r, c].Student.Id);
                builder.Append(';');
            }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..16];

        Console.WriteLine("=== 班级排座 60×60 满座实测（full-60x60）===");
        Console.WriteLine("配置：60×60 教室，3600 名学生（满座），HeightSort=Medium，Strength=Balanced，Seed="
            + FixedSeed + "，MaxSeconds=1");
        Console.WriteLine("是否满足全部硬约束：" + result.IsSuccess);
        Console.WriteLine("停止原因：" + result.StopReason);
        Console.WriteLine("目标(硬/高/中/低)：");
        for (int level = 0; level < result.BestObjective.Levels.Count; level++)
        {
            ObjectiveLevelSummary summary = result.BestObjective.Levels[level];
            Console.WriteLine("  [" + level + "] 未满足=" + summary.UnmetCount
                + " 偏差和=" + summary.DeviationSum.ToString("0.######")
                + " 最坏偏差=" + summary.WorstDeviation.ToString("0.######"));
        }
        Console.WriteLine("评估次数(Evaluations)=" + result.Evaluations
            + "（全量=" + result.FullEvaluations + "，增量=" + result.IncrementalEvaluations + "）");
        Console.WriteLine("SA迭代次数(Iterations)=" + result.Iterations);
        Console.WriteLine("LNS尝试(LnsAttempts)=" + result.LnsAttempts
            + "，重建完成=" + result.LnsRebuildCompleted + "，改进=" + result.LnsImprovements);
        Console.WriteLine("布局指纹(LayoutHash)=" + hash);
        Console.WriteLine("本机耗时=" + watch.ElapsedMilliseconds + " ms（仅参考，不用于跨机器比较）");
        Console.WriteLine("托管堆(求解前)=" + (managedBefore / 1024 / 1024) + " MB"
            + "，求解中近似托管堆=" + (managedAfterSolve / 1024 / 1024) + " MB"
            + "，回收后保留=" + (managedRetained / 1024 / 1024) + " MB");
        Console.WriteLine("进程工作集(求解前)=" + (wsBefore / 1024 / 1024) + " MB"
            + "，进程峰值工作集=" + (peakWorkingSet / 1024 / 1024) + " MB"
            + "，峰值增量≈" + ((peakWorkingSet - wsBefore) / 1024 / 1024) + " MB");
        Console.WriteLine("本次求解累计托管分配=" + (allocated / 1024 / 1024) + " MB");
        return 0;
    }

    public static int RunSortRuleProfileCli()
    {
        (Classroom room, List<Student> students, SeatingRule rule) Build()
        {
            var r = new Classroom(60, 60);
            List<Student> list = new(3600);
            for (int i = 0; i < 3600; i++)
            {
                Student student = new("满座" + i) { Id = "f" + i };
                student.Height = 150 + i % 40;
                list.Add(student);
            }
            var h = new SeatingRule(RuleType.HeightSort, "身高梯度")
            {
                Id = "boundary-full-height",
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            h.ApplyCatalogDefaults();
            return (r, list, h);
        }

        double MeasureEvalMs(Classroom room, List<Student> students, SeatingRule rule, int iterations)
        {
            var engine = new RuleEngine(room, students, [rule]);
            engine.EvaluateAllRules(out _, out _, out _, out _, out _);
            double totalMs = 0;
            for (int i = 0; i < iterations; i++)
            {
                engine.InvalidateCache();
                Stopwatch sw = Stopwatch.StartNew();
                engine.EvaluateAllRules(out _, out _, out _, out _, out _);
                sw.Stop();
                totalMs += sw.Elapsed.TotalMilliseconds;
            }
            return totalMs / Math.Max(1, iterations);
        }

        // 预热 JIT，不计入测量。
        var warm = Build();
        new SeatingSolver(warm.room, warm.students, [warm.rule])
        {
            MaxSeconds = 1, Seed = FixedSeed
        }.Solve();

        double solveTotalMs = 0;
        SeatingResult lastResult = null;
        Classroom lastRoom = null;
        List<Student> lastStudents = null;
        SeatingRule lastRule = null;
        const int SolveRuns = 3;
        for (int run = 0; run < SolveRuns; run++)
        {
            var scenario = Build();
            var solver = new SeatingSolver(scenario.room, scenario.students, [scenario.rule])
            {
                MaxSeconds = 1, Seed = FixedSeed
            };
            Stopwatch sw = Stopwatch.StartNew();
            SeatingResult result = solver.Solve();
            sw.Stop();
            if (run == 0)
            {
                lastResult = result;
                lastRoom = scenario.room;
                lastStudents = scenario.students;
                lastRule = scenario.rule;
            }
            solveTotalMs += sw.Elapsed.TotalMilliseconds;
            Console.WriteLine("  第 " + (run + 1) + " 次求解耗时=" + sw.ElapsedMilliseconds + " ms，停止原因=" + result.StopReason
                + "，评估=" + result.Evaluations + "（全量=" + result.FullEvaluations
                + "，增量=" + result.IncrementalEvaluations + "）");
        }
        solveTotalMs /= SolveRuns;

        double finalEvalMs = MeasureEvalMs(lastRoom, lastStudents, lastRule, 5);
        // 再测一次初始行优先满座布局（未排序状态）的全量排序评价耗时，作为占比范围上限参考。
        var initial = Build();
        for (int i = 0; i < initial.students.Count; i++)
            initial.room.Seats[i / 60, i % 60].Student = initial.students[i];
        double initialEvalMs = MeasureEvalMs(initial.room, initial.students, initial.rule, 5);
        int fullEvals = lastResult == null ? 0 : (int)lastResult.FullEvaluations;
        double finalSortShare = solveTotalMs <= 0 ? 0 : finalEvalMs * fullEvals / solveTotalMs;
        double initialSortShare = solveTotalMs <= 0 ? 0 : initialEvalMs * fullEvals / solveTotalMs;
        double mixedSortShare = solveTotalMs <= 0 || fullEvals <= 0 ? 0
            : (initialEvalMs + (fullEvals - 1) * finalEvalMs) / solveTotalMs;

        Console.WriteLine("=== EvalSortRule 60×60 占比测量 ===");
        Console.WriteLine("求解平均耗时=" + solveTotalMs.ToString("0.0") + " ms（" + SolveRuns + " 次预热后平均，MaxSeconds=1，仅本机参考）");
        Console.WriteLine("最近一次全量评估次数=" + fullEvals + "，总评估次数=" + (lastResult?.Evaluations ?? 0));
        Console.WriteLine("单次全量排序评价平均耗时：最终布局=" + finalEvalMs.ToString("0.0")
            + " ms，初始行优先布局=" + initialEvalMs.ToString("0.0") + " ms");
        Console.WriteLine("排序评价占求解总耗时估算：约 " + (mixedSortShare * 100).ToString("0.0")
            + "%（按首次初始布局 + 其余最终布局粗估；下界最终布局=" + (finalSortShare * 100).ToString("0.0")
            + "%，上界初始布局=" + (initialSortShare * 100).ToString("0.0") + "%）");
        return 0;
    }

    /// <summary>
    /// 60×60 大班级交互相关热点实测（纯数据/纯计算部分，不启动 WinUI 窗口）：
    /// 座位图裁剪窗口、固定规则重复扫描、结果历史快照克隆内存。
    /// </summary>
    public static int RunUiScaleProfileCli()
    {
        const int Rows = 60, Cols = 60, Count = 3600;
        Classroom room = new(Rows, Cols);
        List<Student> students = new(Count);
        for (int i = 0; i < Count; i++)
        {
            Student s = new("学生" + i) { Id = "s" + i, StudentNumber = i.ToString("0000"), Group = "第" + (i % 8) + "组" };
            s.CustomProperties["座位号"] = i.ToString();
            students.Add(s);
            room.Seats[i / Cols, i % Cols].Student = s;
        }
        SeatingRule fixedRule = new(RuleType.FixedPosition, "固定")
        {
            Id = "fixed-0", Priority = RulePriority.Hard,
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"]
        };
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, 1);
        fixedRule.SetParam(SeatingRule.ParamKeys.Column, 1);

        // 座位图视口裁剪：1000×600 视口，36×30 座位，间距 8。
        SeatViewportWindow.TryComputeRange(Rows, 68, 30, 8, 0, 600, 60, out int r0, out int r1);
        SeatViewportWindow.TryComputeRange(Cols, 44, 36, 8, 0, 1000, 72, out int c0, out int c1);
        int windowed = (r1 - r0) * (c1 - c0);
        Console.WriteLine("=== 60×60 大班级交互热点静态/纯计算实测 ===");
        Console.WriteLine("座位图：全量 3600 个座位卡片 → 视口裁剪窗口 " + windowed + " 个（"
            + (windowed * 100.0 / Count).ToString("0.0") + "%），减少约 "
            + ((Count - windowed) / (double)Math.Max(1, windowed)).ToString("0.0") + " 倍");

        // 旧实现每个学生座位卡创建 1 次 RuleEngine（且固定标记检查 2 次），3600 座约 7200 次固定规则收集。
        Stopwatch sw = Stopwatch.StartNew();
        for (int i = 0; i < Count * 2; i++)
        {
            RuleEngine engine = new(room, students, [fixedRule]);
            foreach (SeatingRule rule in engine.CollectFixedPositionRules())
                _ = rule.StudentIds?.Contains("s0");
        }
        sw.Stop();
        double perSeatMs = sw.Elapsed.TotalMilliseconds;
        sw.Restart();
        RuleEngine cachedEngine = new(room, students, [fixedRule]);
        List<SeatingRule> fixedRules = cachedEngine.CollectFixedPositionRules();
        sw.Stop();
        double onceMs = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine("固定位置规则扫描：旧逐卡重建 7200 次耗时=" + perSeatMs.ToString("0.0")
            + " ms；新每次 Rebuild 只收集 1 次耗时=" + onceMs.ToString("0.000")
            + " ms（命中规则 " + fixedRules.Count + " 条，本机参考）");

        // 结果历史快照克隆：与 AppState.CloneClassForReport 相同结构（学生+自定义属性+教室座位+规则）。
        static Student CloneStudent(Student src)
        {
            Student copy = new()
            {
                Id = src.Id, Name = src.Name, Gender = src.Gender, Height = src.Height,
                Vision = src.Vision, StudentNumber = src.StudentNumber, Notes = src.Notes,
                Group = src.Group, IsLeader = src.IsLeader, Grade = src.Grade
            };
            foreach (KeyValuePair<string, string> kv in src.CustomProperties)
                copy.CustomProperties[kv.Key] = kv.Value;
            return copy;
        }
        static Classroom CloneRoom(Classroom src, Dictionary<string, Student> map)
        {
            Classroom copy = new(src.Rows, src.Columns)
            {
                Name = src.Name, Direction = src.Direction, PodiumWidth = src.PodiumWidth,
                HasDeskmates = src.HasDeskmates, StudentsPerDesk = src.StudentsPerDesk
            };
            for (int r = 0; r < src.Rows; r++)
            {
                for (int c = 0; c < src.Columns; c++)
                {
                    Student s = src.Seats[r, c].Student;
                    if (s != null && map.TryGetValue(s.Id, out Student live))
                        copy.Seats[r, c].Student = live;
                }
            }
            return copy;
        }
        object CloneSnapshot()
        {
            Dictionary<string, Student> map = [];
            List<Student> clones = new(Count);
            foreach (Student s in students)
            {
                Student copy = CloneStudent(s);
                clones.Add(copy);
                map[copy.Id] = copy;
            }
            return new object[] { clones, CloneRoom(room, map) };
        }

        // 预热
        for (int i = 0; i < 3; i++) _ = CloneSnapshot();
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetTotalMemory(true);
        sw.Restart();
        List<object> oldHistory = [];
        for (int i = 0; i < 20; i++) oldHistory.Add(CloneSnapshot());
        sw.Stop();
        double elapsed20 = sw.Elapsed.TotalMilliseconds;
        long after20 = GC.GetTotalMemory(true);
        long retained20 = after20 - before;
        sw.Restart();
        List<object> newHistory = [];
        for (int i = 0; i < 3; i++) newHistory.Add(CloneSnapshot());
        sw.Stop();
        double elapsed3 = sw.Elapsed.TotalMilliseconds;
        long after3 = GC.GetTotalMemory(true);
        long retained3 = after3 - after20;
        Console.WriteLine("结果历史快照克隆（本地等价结构：3600 学生+自定义属性+3600 座位布局）：");
        Console.WriteLine("  旧固定 20 条：克隆耗时=" + elapsed20.ToString("0.0")
            + " ms · 保留托管堆≈" + (retained20 / 1024.0 / 1024.0).ToString("0.00")
            + " MB（" + (retained20 / 1024 / Math.Max(1, 20)) + " KB/条）");
        Console.WriteLine("  新自适应 3 条：克隆耗时=" + elapsed3.ToString("0.0")
            + " ms · 保留托管堆≈" + (retained3 / 1024.0 / 1024.0).ToString("0.00")
            + " MB，较 20 条减少≈" + ((retained20 - retained3) / 1024.0 / 1024.0).ToString("0.00") + " MB");
        GC.KeepAlive(oldHistory);
        GC.KeepAlive(newHistory);
        return 0;
    }

    public static BenchmarkMetrics RunFixedScenario()
    {
        Classroom room = new(5, 6)
        {
            StudentsPerDesk = 3,
            HasDeskmates = true
        };
        room.ResetDeskmateGroupsToDefault();
        List<Student> students = BuildStudents();
        List<SeatingSnapshot> history = BuildHistory(room, students);
        List<SeatingRule> rules = BuildRules();
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.High,
            MaxSeconds = 0,
            Seed = FixedSeed,
            SearchRandomness = 0,
            UseGeneticAlgorithm = false,
            UseParetoPopulation = false
        };
        solver.SetHistorySnapshots(history);
        Stopwatch watch = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        watch.Stop();

        StringBuilder builder = new();
        for (int r = 0; r < room.Rows; r++)
        {
            for (int c = 0; c < room.Columns; c++)
            {
                builder.Append(room.Seats[r, c].Student == null ? "-" : room.Seats[r, c].Student.Id);
                builder.Append(';');
            }
        }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..16];
        return new BenchmarkMetrics
        {
            Scenario = FixedScenarioName,
            IsSuccess = result.IsSuccess,
            BestObjective = result.BestObjective,
            Evaluations = result.Evaluations,
            FullEvaluations = result.FullEvaluations,
            IncrementalEvaluations = result.IncrementalEvaluations,
            Iterations = result.Iterations,
            LnsAttempts = result.LnsAttempts,
            LnsRebuildCompleted = result.LnsRebuildCompleted,
            LnsImprovements = result.LnsImprovements,
            LnsBacktrackSearches = result.LnsBacktrackSearches,
            LnsRepairMoves = result.LnsRepairMoves,
            ElapsedMilliseconds = watch.ElapsedMilliseconds,
            LayoutHash = hash
        };
    }

    /// <summary>
    /// 窄硬域重叠场景：16 人满座，四组学生各自限制在 8 个座位的区域且区域互相重叠，
    /// 用于检验 LNS 贪婪重建遇到死路时的轻量回溯/换位修复能力。
    /// </summary>
    public static BenchmarkMetrics RunTightOverlapScenario()
    {
        Classroom room = new(4, 4)
        {
            StudentsPerDesk = 2,
            HasDeskmates = true
        };
        room.ResetDeskmateGroupsToDefault();
        List<Student> students = [];
        for (int i = 0; i < 16; i++)
        {
            Student student = new("学生" + (i + 1)) { Id = "t" + i.ToString("00") };
            student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            student.Vision = 4.0 + ((i * 5) % 9) * 0.1;
            student.Height = 150 + ((i * 7) % 30);
            student.Grade = 60 + ((i * 9) % 38);
            student.Group = i < 4 ? "甲组" : i < 8 ? "乙组" : i < 12 ? "丙组" : "丁组";
            students.Add(student);
        }
        List<SeatingRule> rules = [];
        void Add(SeatingRule rule)
        {
            rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
            rules.Add(rule);
        }
        Add(new SeatingRule(RuleType.MustInSeatRange, "甲组前排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "甲组",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "乙组左半区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "乙组",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "丙组后排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "丙组",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "丁组右半区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "丁组",
            SeatRange = SeatRangeType.RightColumns,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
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
        var mix = new SeatingRule(RuleType.GenderMix, "男女搭配")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        mix.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        Add(mix);
        var deskHeight = new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        deskHeight.SetParam(SeatingRule.ParamKeys.N, "12");
        Add(deskHeight);
        var occlusion = new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        occlusion.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        Add(occlusion);
        Add(new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 1
        });

        List<SeatingSnapshot> history = [];
        SeatingSnapshot snapshot = new()
        {
            Name = "紧域历史",
            CreateTime = new DateTime(2026, 2, 1),
            Rows = room.Rows,
            Columns = room.Columns,
            HasDeskmates = room.HasDeskmates,
            DeskmateGroups = room.DeskmateGroups.Select(group => new List<int>(group)).ToList()
        };
        for (int i = 0; i < students.Count; i++)
        {
            snapshot.Assignments.Add(new StudentSeatPair
            {
                StudentId = students[i].Id,
                Row = i / room.Columns,
                Column = i % room.Columns
            });
        }
        history.Add(snapshot);

        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.High,
            MaxSeconds = 0,
            Seed = FixedSeed,
            SearchRandomness = 0,
            UseGeneticAlgorithm = false,
            UseParetoPopulation = false
        };
        solver.SetHistorySnapshots(history);
        Stopwatch watch = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        watch.Stop();
        StringBuilder builder = new();
        for (int r = 0; r < room.Rows; r++)
        {
            for (int c = 0; c < room.Columns; c++)
            {
                builder.Append(room.Seats[r, c].Student == null ? "-" : room.Seats[r, c].Student.Id);
                builder.Append(';');
            }
        }
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())))[..16];
        return new BenchmarkMetrics
        {
            Scenario = "tight-overlap-16",
            IsSuccess = result.IsSuccess,
            BestObjective = result.BestObjective,
            Evaluations = result.Evaluations,
            FullEvaluations = result.FullEvaluations,
            IncrementalEvaluations = result.IncrementalEvaluations,
            Iterations = result.Iterations,
            LnsAttempts = result.LnsAttempts,
            LnsRebuildCompleted = result.LnsRebuildCompleted,
            LnsImprovements = result.LnsImprovements,
            LnsBacktrackSearches = result.LnsBacktrackSearches,
            LnsRepairMoves = result.LnsRepairMoves,
            ElapsedMilliseconds = watch.ElapsedMilliseconds,
            LayoutHash = hash
        };
    }

    private static List<Student> BuildStudents()
    {
        List<Student> students = [];
        for (int i = 0; i < 30; i++)
        {
            Student student = new("学生" + (i + 1)) { Id = "s" + i.ToString("00") };
            student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            student.Vision = 4.0 + ((i * 7) % 11) * 0.1;
            student.Height = 148 + ((i * 13) % 38);
            student.Grade = 55 + ((i * 11) % 45);
            student.StudentNumber = (i + 1).ToString("000");
            student.Group = i < 6 ? "一组"
                : i < 12 ? "二组"
                : i < 18 ? "三组"
                : i < 24 ? "四组"
                : null;
            student.IsLeader = i < 3;
            students.Add(student);
        }
        return students;
    }

    private static List<SeatingSnapshot> BuildHistory(Classroom room, List<Student> students)
    {
        List<SeatingSnapshot> history = [];
        for (int h = 0; h < 2; h++)
        {
            SeatingSnapshot snapshot = new()
            {
                Name = "基准历史" + (h + 1),
                CreateTime = new DateTime(2026, 1, 10 + h),
                Rows = room.Rows,
                Columns = room.Columns,
                HasDeskmates = room.HasDeskmates,
                StudentsPerDesk = room.StudentsPerDesk,
                DeskmateGroups = room.DeskmateGroups.Select(group => new List<int>(group)).ToList()
            };
            for (int i = 0; i < students.Count; i++)
            {
                int position = h == 0 ? i : students.Count - 1 - i;
                int row = position / room.Columns;
                int col = position % room.Columns;
                if (h == 1) col = room.Columns - 1 - col;
                snapshot.Assignments.Add(new StudentSeatPair
                {
                    StudentId = students[i].Id,
                    Row = row,
                    Column = col
                });
            }
            history.Add(snapshot);
        }
        return history;
    }

    private static List<SeatingRule> BuildRules()
    {
        List<SeatingRule> rules = [];
        SeatingRule Add(SeatingRule rule, int minSatisfaction = 100)
        {
            rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, minSatisfaction.ToString());
            rules.Add(rule);
            return rule;
        }

        Add(new SeatingRule(RuleType.MustInSeatRange, "一组左半区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "一组",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = "3",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "二组前排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "二组",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "3",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "三组后排")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "三组",
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "四组右半区")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "四组",
            SeatRange = SeatRangeType.RightColumns,
            SeatRangeValue = "3",
            Priority = RulePriority.Hard
        });
        Add(new SeatingRule(RuleType.MustInSeatRange, "班干部前排")
        {
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "True",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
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
        var genderMix = Add(new SeatingRule(RuleType.GenderMix, "男女搭配")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        genderMix.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var occlusion = Add(new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        occlusion.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var deskHeight = Add(new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        });
        deskHeight.SetParam(SeatingRule.ParamKeys.N, "12");
        var deskGrade = Add(new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        });
        deskGrade.SetParam(SeatingRule.ParamKeys.N, "18");
        Add(new SeatingRule(RuleType.NotSameSeatAsPrev, "避免连续同座")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium,
            HistoryCompareCount = 2
        });
        var distance = Add(new SeatingRule(RuleType.DistanceAtLeast, "两人保持距离")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s05", "s29"],
            Priority = RulePriority.Low
        });
        distance.SetParam(SeatingRule.ParamKeys.Distance, "4");
        return rules;
    }
}
