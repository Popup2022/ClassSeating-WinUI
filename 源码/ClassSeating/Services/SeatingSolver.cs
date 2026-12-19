using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using System.Threading;
using ClassSeating.Models;

namespace ClassSeating.Services
{
    /// <summary>
    /// 排座求解器：先按启发式做初始分配（视力/身高/固定位置），再用模拟退火持续优化。
    /// 优化目标按优先级分层（硬 → 高 → 中 → 低）：
    ///   1. 先减少高优先级层未满足的规则条数；
    ///   2. 同层条数相同时，依次降低归一化偏差总和、最坏归一化偏差；
    ///   3. 高优先级层的任何改进都优先于低优先级层（严格字典序），
    ///      因此软约束在能完全满足时不会被轻易忽略，冲突时则按优先级让步。
    /// Boltzmann 只计算最高发生变化层内部的能量差，不做跨层加权。
    /// </summary>
    public class SeatingSolver
    {
        /// <summary>未满足数严格比较；同层偏差小于该容差时视为持平。</summary>
        public const double ComparisonTolerance = ObjectiveVector.ComparisonTolerance;

        private readonly Classroom _classroom;
        private readonly List<Student> _students;
        private readonly List<SeatingRule> _rules;
        private Random _random;
        private int _seed;
        private readonly RuleEngine _ruleEngine;

        private double _initialTemperature = 1.0;
        private readonly double _defaultCoolingRate = 0.995;
        private double _minTemperature = 0.01;
        private Dictionary<string, AllowedSeatDomain> _hardAllowedSeats = [];
        private string _hardMatchingDiagnostic = "";
        private readonly Dictionary<string, int> _repairTabu = [];
        private int _repairMoveClock;
        private StudentSeatPair[] _balancedPrefixAssignment;
        private StudentSeatPair[] _hardFeasibleAssignment;
        private List<int> _gaOffenderIndices = [];
        private Dictionary<Seat, int> _gaSeatIndices = [];
        private ParetoPopulation _paretoPopulation;
        private int _gaGenerations;
        private long _gaEvaluations;
        private int _gaImprovements;
        private int _paretoPeak;
        private int _lnsAttempts;
        private int _lnsRebuildCompleted;
        private int _lnsImprovements;
        private int _lnsRepairMoves;
        private int _lnsBacktrackSearches;
        private int _lnsAttemptsSinceImprovement;
        private int _lnsLevelAttempts;
        private int _lnsTargetLevel = -1;
        private string _lnsTargetRuleId = "";
        // 收尾“补刀—修复交替”的尝试与采纳次数，仅供回归测试核对接受口径，不进入结果与诊断输出。
        private int _alternateRepairAttempts;
        private int _alternateRepairAccepted;
        private readonly HashSet<string> _lnsTargetedRuleIds = new(StringComparer.Ordinal);
        private long _temperatureProbeDeadlineMs = long.MaxValue;
        private List<Seat> _activeSeats;
        private Dictionary<string, int> _studentTokenIndex;
        private Dictionary<string, Student> _studentLookup;
        private bool? _initiallyAllSeated;

        // 分层精确目标缓存：0=硬约束，1=高，2=中，3=低。
        private readonly double[] _curPenalties = new double[RuleEngine.PriorityLevelCount];
        private readonly int[] _curViolations = new int[RuleEngine.PriorityLevelCount];
        private readonly double[] _curDeviationSums = new double[RuleEngine.PriorityLevelCount];
        private readonly double[] _curWorstDeviations = new double[RuleEngine.PriorityLevelCount];
        private readonly double[] _newPenalties = new double[RuleEngine.PriorityLevelCount];
        private readonly int[] _newViolations = new int[RuleEngine.PriorityLevelCount];
        private readonly double[] _newDeviationSums = new double[RuleEngine.PriorityLevelCount];
        private readonly double[] _newWorstDeviations = new double[RuleEngine.PriorityLevelCount];
        private readonly double[] _bestPenalties = new double[RuleEngine.PriorityLevelCount];
        private readonly int[] _bestViolations = new int[RuleEngine.PriorityLevelCount];
        private readonly double[] _bestDeviationSums = new double[RuleEngine.PriorityLevelCount];
        private readonly double[] _bestWorstDeviations = new double[RuleEngine.PriorityLevelCount];

        private long _lastProgressReportMilliseconds;
        private string _lastProgressStage = "";
        private int _repairProgressIterations;
        private double _repairProgressTemperature;

        /// <summary>
        /// 均衡档计算时长（秒）。0 或负数表示不限制；其他档位按强度换算。
        /// </summary>
        public int MaxSeconds
        {
            get;
            set { field = value <= 0 ? 0 : Math.Min(value, 120); }
        } = 0;

        /// <summary>求解强度。强力档允许更长时间和更多搜索，通常更有利于满足软约束。</summary>
        public SolveStrength Strength { get; set; } = SolveStrength.Balanced;
        public bool UseGeneticAlgorithm { get; set; }
        public bool UseParetoPopulation { get; set; }
        private int _searchRandomness = 100;
        public int SearchRandomness
        {
            get => _searchRandomness;
            set => _searchRandomness = Math.Clamp(value, 0, 100);
        }

        private double RandomFactor => SearchRandomness / 100.0;

        private int TimeLimitSeconds => ResolveMaxSeconds(MaxSeconds, Strength);
        // High 的核心前段必须逐字继承 Balanced 的搜索参数；额外预算只用于后续破坏—重建。
        private int IterationLimit => Strength switch
        {
            SolveStrength.Low => 20000,
            _ => 40000
        };
        private int NoImprovementLimit => Strength switch
        {
            SolveStrength.Low => 5000,
            _ => 15000
        };
        private int RestartLimit => Strength switch
        {
            SolveStrength.Low => 0,
            _ => 2
        };
        private int BaseIterationsPerTemperature => Strength switch
        {
            SolveStrength.Low => 40,
            _ => 60
        };
        private int InitialRepairBudgetMs => Strength switch
        {
            SolveStrength.Low => 400,
            _ => 1200
        };
        private int FinalRepairBudgetMs => Strength switch
        {
            SolveStrength.Low => 250,
            _ => 600
        };
        private int CycleSourceLimit => Strength switch
        {
            SolveStrength.Low => 0,
            _ => 7
        };
        // 多场景固定种子诊断显示确定性核心的 LNS 改进均在前 120 次内出现，继续空转只增加评估与耗时。
        private const int DeterministicLnsAttemptLimit = 120;
        private const int GaMinimumSliceMs = 120;
        private const int GaMaximumSliceMs = 750;
        private const double LnsBudgetRatio = 0.20;
        private const int LnsLevelRoundAttempts = 8;
        // 确定性 LNS 的 Low 层聚焦阈值：主要规则偏差达到 50% 且空座充足时集中突破。
        private const double LnsMajorRuleDeviation = 0.5;
        private const int LnsLowFocusMinimumEmptySeats = 4;
        private const int PolishCycleEvaluationCap = 3000;
        private const int PolishChainEvaluationCap = 6000;
        private const int PolishTripleEvaluationCap = 8000;
        // 收尾“补刀—修复交替”的陡降修复评估预算：只在专项补刀触发时执行一次，用于接住补刀重排后新出现的修复机会。
        private const int AlternateRepairEvaluations = 1500;

        public static int ResolveMaxSeconds(int balancedSeconds, SolveStrength strength)
        {
            if (balancedSeconds <= 0) return 0;
            int seconds = Math.Clamp(balancedSeconds, 1, 120);
            return strength switch
            {
                SolveStrength.Low => Math.Max(1, (seconds + 1) / 2),
                SolveStrength.High => Math.Min(120, seconds * 2),
                _ => seconds
            };
        }

        internal const int DeterministicMaxStudents = 60;
        internal const int DeterministicMaxRules = 20;
        internal const int DefaultPolishPassLimit = 3;
        internal const int TimedPolishPassLimit = 512;

        /// <summary>小规模实例走确定性核心：不受墙钟阶段截止影响，只受固定评估/迭代上限约束。</summary>
        internal static bool IsDeterministicInstance(int studentCount, int ruleCount)
        {
            return studentCount <= DeterministicMaxStudents && ruleCount <= DeterministicMaxRules;
        }

        /// <summary>
        /// 补偿修复轮次上限：限时非确定性实例在冷却结束得早时用剩余阶段预算继续做优先修复补刀，
        /// 直到连续无改进或到达阶段截止；确定性核心与不限时路径保持固定 3 轮。
        /// </summary>
        internal static int ResolvePolishPassLimit(bool deterministicCore, int timeLimitSeconds)
        {
            return !deterministicCore && timeLimitSeconds > 0
                ? TimedPolishPassLimit
                : DefaultPolishPassLimit;
        }

        /// <summary>
        /// 汇总最终停止原因：非确定性核心受总限时约束；任何已经到达的阶段截止都记为超时，
        /// 否则沿用核心阶段自己的停止原因。确定性核心不因墙钟超过限时而误报超时。
        /// </summary>
        internal static SolveStopReason ResolveStopReason(SolveStopReason coreStopReason,
            long elapsedMs, int timeLimitSeconds, bool reachedStageDeadline, bool deterministicCore)
        {
            if (!deterministicCore && timeLimitSeconds > 0 && elapsedMs >= timeLimitSeconds * 1000L)
                return SolveStopReason.TimeLimit;
            if (reachedStageDeadline)
                return SolveStopReason.TimeLimit;
            return coreStopReason;
        }

        /// <summary>
        /// 随机种子（大于 0 时同样输入可得到可复现的结果）
        /// </summary>
        public int Seed
        {
            get { return _seed; }
            set
            {
                _seed = value;
                if (value > 0) _random = new Random(value);
            }
        }

        public void SetHistorySnapshots(List<SeatingSnapshot> snapshots)
        {
            _ruleEngine.SetHistorySnapshots(snapshots);
        }

        public SeatingSolver(Classroom classroom, List<Student> students, List<SeatingRule> rules)
        {
            _classroom = classroom;
            _students = students ?? [];
            _rules = rules ?? [];
            _random = new Random(Guid.NewGuid().GetHashCode());
            _seed = 0;
            _ruleEngine = new RuleEngine(classroom, _students, _rules);
        }

        /// <summary>按最多约 150ms 一次报告初始化、退火、重启、修复和完成阶段。</summary>
        public IProgress<SolveProgress> Progress { get; set; }

        public long EvaluationCount => _ruleEngine.EvaluationCount;
        public long FullEvaluationCount => _ruleEngine.FullEvaluationCount;
        public long IncrementalEvaluationCount => _ruleEngine.IncrementalEvaluationCount;
        public bool VerifyIncremental
        {
            get => _ruleEngine.VerifyIncremental;
            set => _ruleEngine.VerifyIncremental = value;
        }
        public string LastVerificationError => _ruleEngine.LastVerificationError;

        /// <summary>
        /// 根据强度换算后的时间上限计算冷却率：短时快速走完周期，长时慢慢探索。
        /// 保证同样参数得到同样值（确定性），不引入新随机源。
        /// </summary>
        private double ComputeCoolingRate(int seconds)
        {
            if (seconds <= 0) return _defaultCoolingRate; // 不限时，默认值
            if (seconds <= 2) return 0.90;                 // 极短时快速走完
            if (seconds <= 5) return 0.94;
            if (seconds <= 10) return 0.965;
            if (seconds >= 30) return 0.985;               // 长时冷却慢
            // 5~30 秒之间线性插值：0.94 -> 0.985
            double t = (seconds - 5.0) / 25.0;
            return 0.94 + t * (0.985 - 0.94);
        }

        /// <summary>
        /// 根据当前温度动态决定每温度迭代次数。
        /// 高温（广覆盖）→ 2.0 倍；低温（精调）→ 0.5 倍；中间线性插值。
        /// </summary>
        private int ComputeIterationsPerTemperature(double temperature)
        {
            double ratio = temperature / _initialTemperature;
            // 温度占初始温度的比例越大，迭代越多
            double factor = Math.Max(0.5, Math.Min(2.0, 0.5 + 1.5 * ratio));
            return Math.Max(15, (int)Math.Round(BaseIterationsPerTemperature * factor));
        }

        public SeatingResult Solve(CancellationToken token = default)
        {
            _activeSeats = null;
            _studentTokenIndex = null;
            _studentLookup = null;
            try
            {
                _ruleEngine.BeginSolveSelectionCache();
                return SolveCore(token);
            }
            finally
            {
                _ruleEngine.EndSolveSelectionCache();
                _activeSeats = null;
                _studentTokenIndex = null;
                _studentLookup = null;
            }
        }

        private SeatingResult SolveCore(CancellationToken token)
        {
            Stopwatch sw = Stopwatch.StartNew();
            SeatingResult result = new() { Strength = Strength, TimeLimitSeconds = TimeLimitSeconds };
            _ruleEngine.ResetEvaluationStatistics();
            Array.Clear(_curPenalties); Array.Clear(_curViolations);
            Array.Clear(_curDeviationSums); Array.Clear(_curWorstDeviations);
            Array.Clear(_newPenalties); Array.Clear(_newViolations);
            Array.Clear(_newDeviationSums); Array.Clear(_newWorstDeviations);
            Array.Clear(_bestPenalties); Array.Clear(_bestViolations);
            Array.Clear(_bestDeviationSums); Array.Clear(_bestWorstDeviations);
            _hardAllowedSeats = [];
            _hardMatchingDiagnostic = "";
            _balancedPrefixAssignment = null;
            _hardFeasibleAssignment = null;
            _gaOffenderIndices = [];
            _gaSeatIndices = [];
            _paretoPopulation = null;
            _gaGenerations = 0;
            _gaEvaluations = 0;
            _gaImprovements = 0;
            _paretoPeak = 0;
            _lnsAttempts = 0;
            _lnsRebuildCompleted = 0;
            _lnsImprovements = 0;
            _lnsRepairMoves = 0;
            _lnsBacktrackSearches = 0;
            _lnsAttemptsSinceImprovement = 0;
            _lnsLevelAttempts = 0;
            _lnsTargetLevel = -1;
            _lnsTargetRuleId = "";
            _lnsTargetedRuleIds.Clear();
            _alternateRepairAttempts = 0;
            _alternateRepairAccepted = 0;
            _temperatureProbeDeadlineMs = long.MaxValue;
            _initialTemperature = 1.0;
            _minTemperature = 0.01;
            _repairTabu.Clear();
            _repairMoveClock = 0;
            _lastProgressReportMilliseconds = 0;
            _lastProgressStage = "";
            _initiallyAllSeated = null;
            ReportProgress("初始化", 0, 0, sw, true, "准备座位与学生");
            token.ThrowIfCancellationRequested();
            if (_seed > 0) _random = new Random(_seed);

            if (_classroom == null)
            {
                result.Message = "教室为空，无法排座";
                result.StopReason = SolveStopReason.InvalidInput;
                result.Seed = _seed;
                result.Randomness = SearchRandomness;
                sw.Stop();
                result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
                ReportProgress("完成", 0, 0, sw, true, result.Message);
                return result;
            }

            List<Seat> activeSeats = GetActiveSeatsCached();
            if (_students.Count > activeSeats.Count)
            {
                result.IsSuccess = false;
                result.Message = string.Format("学生数量({0})超过有效座位数量({1})", _students.Count, activeSeats.Count);
                result.StopReason = SolveStopReason.InfeasibleCount;
                result.Seed = _seed;
                // 座位不足时不保留旧布局或停用座位上的残留学生引用，
                // 确保边界规则评价与“没有任何有效分配”的口径一致。
                _classroom.ClearAllAssignments();
                _ruleEngine.InvalidateCache();
                FillBoundaryRuleEvaluation(result);
                sw.Stop();
                result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
                ReportProgress("完成", 0, 0, sw, true, result.Message);
                return result;
            }

            if (_students.Count == 0)
            {
                // 学生列表为空时座位网格可能残留已移除学生的旧引用；先清理再做边界规则评价。
                _classroom.ClearAllAssignments();
                _ruleEngine.InvalidateCache();
                result.Message = "班级里还没有学生";
                result.StopReason = SolveStopReason.Completed;
                result.Seed = _seed;
                FillBoundaryRuleEvaluation(result);
                result.IsSuccess = result.HardConstraintsSatisfied == result.HardConstraintsTotal;
                sw.Stop();
                result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
                ReportProgress("完成", 0, 0, sw, true, result.Message);
                return result;
            }

            result.PreflightMessages = _ruleEngine.CollectPreflightMessages();
            ReportProgress("初始化", 0, 0, sw, false, "规则预检完成");
            _classroom.ClearAllAssignments();
            _ruleEngine.InvalidateCache();

            // 所有 Hard 单学生允许域共同参与增广路匹配，空座也作为右侧匹配点。
            token.ThrowIfCancellationRequested();
            bool hardMatched = TryInitializeHardFeasible(out string matchingDiagnostic, token);
            if (!hardMatched)
            {
                result.PreflightMessages.Add(matchingDiagnostic);
                AssignAllStudentsForDiagnostics();
                _ruleEngine.InvalidateCache();
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                return FinalizeResult(result, sw, SaveAssignment(), 0, 0, 0, 0,
                    SolveStopReason.InfeasibleConstraints, matchingDiagnostic);
            }
            // TryInitializeHardFeasible 成功即每名学生都已落在有效座位上（学生数超过有效座位数已提前返回失败），
            // 不再做一次 O(N·R·C) 的全员座位扫描；直接反射调用私有重建入口时仍由 LNS 惰性计算兜底。
            _initiallyAllSeated = true;
            ReportProgress("初始化", 0, 0, sw, false, "Hard允许域增广匹配完成");
            AddFeasibleSolutionEstimate(result, token);
            ReportProgress("初始化", 0, 0, sw, false, "可行解估算完成");
            AddPairHardPreflightWarnings(result);

            // 先划出完整阶段预算，再让初始化修复使用其中的一小段，避免初始化吞掉独立 GA 时间片。
            List<Seat> movableSeats = CollectMovableSeats();
            bool gaPlanned = UseGeneticAlgorithm && movableSeats.Count >= 2;
            bool deterministicRepair = IsDeterministicInstance(_students.Count, _rules.Count);
            bool deterministicCore = deterministicRepair && Strength != SolveStrength.Low && !gaPlanned;
            int baseSeconds = MaxSeconds;
            int coreSeconds = Strength == SolveStrength.Low ? TimeLimitSeconds : baseSeconds;
            long phaseDeadlineMs = coreSeconds > 0 ? coreSeconds * 1000L : long.MaxValue;
            long finalizationReserveMs = coreSeconds > 0
                ? Math.Min(150, Math.Max(50, coreSeconds * 50L))
                : 0;
            long overallDeadlineMs = TimeLimitSeconds > 0 ? TimeLimitSeconds * 1000L : long.MaxValue;
            long lnsEndDeadlineMs = long.MaxValue;
            long finalPhaseDeadlineMs = phaseDeadlineMs == long.MaxValue
                ? long.MaxValue
                : Math.Max(0, phaseDeadlineMs - finalizationReserveMs);
            if (Strength == SolveStrength.High && overallDeadlineMs != long.MaxValue)
            {
                long lnsBudgetMs = Math.Max(1, (long)Math.Round(overallDeadlineMs * LnsBudgetRatio));
                lnsEndDeadlineMs = Math.Max(0, overallDeadlineMs - finalizationReserveMs - FinalRepairBudgetMs);
                long reservedLnsStartMs = Math.Max(0, lnsEndDeadlineMs - lnsBudgetMs);
                long normalLnsStartMs = Math.Max(0, phaseDeadlineMs - finalizationReserveMs);
                finalPhaseDeadlineMs = Math.Min(normalLnsStartMs, reservedLnsStartMs);
            }

            long gaDeadlineMs = finalPhaseDeadlineMs;
            long prefixDeadlineMs = finalPhaseDeadlineMs;
            long coreDeadlineMs = finalPhaseDeadlineMs;
            if (finalPhaseDeadlineMs != long.MaxValue)
            {
                gaDeadlineMs = Math.Max(0, finalPhaseDeadlineMs - FinalRepairBudgetMs);
                if (gaPlanned)
                {
                    int gaSliceMs = (int)Math.Clamp(phaseDeadlineMs / 20L,
                        GaMinimumSliceMs, GaMaximumSliceMs);
                    gaSliceMs = (int)Math.Min(gaSliceMs, gaDeadlineMs);
                    prefixDeadlineMs = Math.Max(0, gaDeadlineMs - gaSliceMs);
                    coreDeadlineMs = Math.Max(0, prefixDeadlineMs - FinalRepairBudgetMs);
                }
                else
                {
                    coreDeadlineMs = Math.Max(0, finalPhaseDeadlineMs - FinalRepairBudgetMs);
                }
            }
            if (deterministicCore)
            {
                coreDeadlineMs = long.MaxValue;
                prefixDeadlineMs = long.MaxValue;
                finalPhaseDeadlineMs = long.MaxValue;
                lnsEndDeadlineMs = long.MaxValue;
            }
            int coreIterationLimit = deterministicCore ? Math.Min(IterationLimit, 2000) : IterationLimit;

            _repairProgressIterations = 0;
            _repairProgressTemperature = 0;
            long initialRepairDeadlineMs = gaPlanned ? prefixDeadlineMs : coreDeadlineMs;
            RepairByPriorityUntil(sw, token, 0, InitialRepairBudgetMs, 10, CycleSourceLimit,
                initialRepairDeadlineMs, deterministicRepair, 2000);
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            RememberHardFeasibleAssignment();
            Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
            result.InitialObjective = CreateObjectiveVector(_curViolations, _curDeviationSums, _curWorstDeviations);
            int iterations = 0;
            StudentSeatPair[] bestAssignment = SaveAssignment();
            result.InitialAssignment = bestAssignment.Select(pair => new StudentSeatPair
            {
                StudentId = pair.StudentId,
                Row = pair.Row,
                Column = pair.Column
            }).ToList();
            if (UseParetoPopulation && UseGeneticAlgorithm)
            {
                _paretoPopulation = new ParetoPopulation(activeSeats.Count);
                AdmitBestToPareto();
            }

            double coolingRate = ComputeCoolingRate(coreSeconds);
            _temperatureProbeDeadlineMs = Math.Min(coreDeadlineMs, prefixDeadlineMs);
            // 初始修复已达成全部层级最优时退火循环不会执行，跳过温度探针，避免无意义评估与耗时。
            _initialTemperature = IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations)
                ? 1.0
                : EstimateTemperatureScale(sw, token, movableSeats, activeSeats);
            result.InitialTemperature = _initialTemperature;
            _minTemperature = Math.Max(0.001, _initialTemperature * 0.0025);
            double temperature = _initialTemperature;
            bool reachedStageDeadline = false;
            int totalNoImprove = 0;
            int restartCount = 0;
            int reheatingCount = 0;
            HashSet<int> offenderSeats = [];

            while (temperature > _minTemperature && iterations < coreIterationLimit
                && totalNoImprove < NoImprovementLimit
                && !IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations)
                && sw.ElapsedMilliseconds < coreDeadlineMs)
            {
                token.ThrowIfCancellationRequested();
                int offenderLevel = FirstViolatedLevel(_curViolations);
                offenderSeats = offenderLevel < 0 ? [] : CollectOffenderSeats(offenderLevel);
                int lowerOffenderLevel = NextViolatedLevel(_curViolations, offenderLevel + 1);
                HashSet<int> lowerOffenderSeats = lowerOffenderLevel < 0 ? [] : CollectOffenderSeats(lowerOffenderLevel);
                int improvedCount = 0;
                int executedThisTemp = 0;
                int itersThisTemp = ComputeIterationsPerTemperature(temperature);

                for (int i = 0; i < itersThisTemp; i++)
                {
                    token.ThrowIfCancellationRequested();
                    if (sw.ElapsedMilliseconds >= coreDeadlineMs) break;
                    if (iterations >= coreIterationLimit) break;
                    iterations++;
                    executedThisTemp++;
                    ReportProgress("退火", iterations, temperature, sw);

                    if (movableSeats.Count < 2) break;

                    int roll = SearchRandomness <= 0 ? (iterations * 37) % 100 : _random.Next(100);
                    HashSet<int> moveOffenderSeats = offenderSeats;
                    if (lowerOffenderSeats.Count > 0 && Chance(0.35))
                        moveOffenderSeats = lowerOffenderSeats;
                    Seat source = SelectRuleAwareSource(movableSeats, moveOffenderSeats);
                    if (source == null) continue;
                    bool useMove = movableSeats.Count < activeSeats.Count && roll < 10;

                    if (roll >= 92 && movableSeats.Count >= 3)
                    {
                        Seat second = SelectRuleAwareTarget(source, movableSeats, activeSeats, moveOffenderSeats);
                        Seat third = movableSeats[RandomIndex(movableSeats.Count)];
                        if (second == null || third == null || second == source || third == source || third == second)
                            continue;
                        Student a = source.Student, b = second.Student, c = third.Student;
                        if (!IsHardCycleValid(source, second, third)) continue;
                        source.Student = c; second.Student = a; third.Student = b;
                        _ruleEngine.NotifySeatChange(source, second, third);
                        if (!TryAccept(temperature, ref bestAssignment, ref improvedCount))
                        {
                            source.Student = a; second.Student = b; third.Student = c;
                            _ruleEngine.NotifySeatChange(source, second, third);
                        }
                    }
                    else if (useMove)
                    {
                        Seat target = GetRandomEmptySeat();
                        if (target == null || !IsHardMoveValid(source.Student, target)) continue;
                        Student student = source.Student;
                        source.Student = null; target.Student = student;
                        _ruleEngine.NotifySeatChange(source, target);
                        if (!TryAccept(temperature, ref bestAssignment, ref improvedCount))
                        {
                            source.Student = student; target.Student = null;
                            _ruleEngine.NotifySeatChange(source, target);
                        }
                    }
                    else
                    {
                        Seat target = SelectRuleAwareTarget(source, movableSeats, activeSeats, moveOffenderSeats);
                        if (target == null || target == source || !IsHardSwapValid(source, target)) continue;
                        (source.Student, target.Student) = (target.Student, source.Student);
                        _ruleEngine.NotifySeatChange(source, target);
                        if (!TryAccept(temperature, ref bestAssignment, ref improvedCount))
                        {
                            (source.Student, target.Student) = (target.Student, source.Student);
                            _ruleEngine.NotifySeatChange(source, target);
                        }
                    }
                }

                if (improvedCount == 0) totalNoImprove += executedThisTemp;
                else totalNoImprove = 0;
                temperature *= coolingRate;

                bool restartReady = restartCount < RestartLimit
                    && totalNoImprove >= 1500
                    && (temperature < _minTemperature * 3 || totalNoImprove >= 4500)
                    && iterations < coreIterationLimit - 2000
                    && sw.ElapsedMilliseconds < coreDeadlineMs;
                if (restartReady)
                {
                    restartCount++;
                    reheatingCount++;
                    ReportProgress("重启", iterations, temperature, sw, false, "恢复最优解并重热");
                    RestoreAssignment(bestAssignment);
                    _ruleEngine.InvalidateCache();
                    Array.Copy(_bestPenalties, _curPenalties, RuleEngine.PriorityLevelCount);
                    Array.Copy(_bestViolations, _curViolations, RuleEngine.PriorityLevelCount);
                    Array.Copy(_bestDeviationSums, _curDeviationSums, RuleEngine.PriorityLevelCount);
                    Array.Copy(_bestWorstDeviations, _curWorstDeviations, RuleEngine.PriorityLevelCount);

                    int kicks = Math.Max(0, (int)Math.Round(3 * RandomFactor));
                    for (int i = 0; i < kicks && movableSeats.Count >= 2; i++)
                    {
                        Seat a = SelectRuleAwareSource(movableSeats, offenderSeats);
                        Seat b = a == null ? null : SelectRuleAwareTarget(a, movableSeats, activeSeats, offenderSeats);
                        if (a == null || b == null || a == b || !IsHardSwapValid(a, b)) continue;
                        (a.Student, b.Student) = (b.Student, a.Student);
                        _ruleEngine.NotifySeatChange(a, b);
                    }
                    _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                        _curDeviationSums, _curWorstDeviations);
                    temperature = Math.Max(_minTemperature * 4, _initialTemperature * 0.35);
                    coolingRate = Math.Max(0.92, coolingRate - 0.01);
                    totalNoImprove = 0;
                    offenderSeats = [];
                }
            }

            // 循环正常退出后也再确认一次：若已取消，丢弃结果而不是返回半成品。
            token.ThrowIfCancellationRequested();

            SolveStopReason coreStopReason;
            if (IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations))
                coreStopReason = SolveStopReason.Completed;
            else if (iterations >= coreIterationLimit)
                coreStopReason = SolveStopReason.IterationLimit;
            else if (totalNoImprove >= NoImprovementLimit)
                coreStopReason = SolveStopReason.NoImprovement;
            else if (movableSeats.Count < 2)
                coreStopReason = SolveStopReason.NoMovableSeats;
            else if (sw.ElapsedMilliseconds >= coreDeadlineMs)
            {
                coreStopReason = SolveStopReason.TimeLimit;
                reachedStageDeadline = true;
            }
            else
                coreStopReason = SolveStopReason.Completed;

            RestoreAssignment(bestAssignment);
            _ruleEngine.InvalidateCache();

            // Balanced 前缀与 High 前段都在相同基础时刻结束，并执行相同的最终修复预算。
            ReportProgress("修复", iterations, temperature, sw, false, "核心退火结束，执行均衡前缀修复");
            _repairProgressIterations = iterations;
            _repairProgressTemperature = temperature;
            RepairByPriorityUntil(sw, token, RuleEngine.PriorityLevelCount - 1, FinalRepairBudgetMs,
                10, CycleSourceLimit, prefixDeadlineMs, deterministicRepair, 2000);
            CaptureCurrentIfBetter(ref bestAssignment);
            // 限时非确定性实例若提前完成冷却且仍有阶段预算，持续用剩余时间做优先修复补刀；
            // 每轮预算/截止不变，直到连续无改进或到达阶段截止，确定性核心与不限时路径保持 3 轮。
            int polishPassLimit = ResolvePolishPassLimit(deterministicCore, TimeLimitSeconds);
            for (int polishPass = 0; polishPass < polishPassLimit && sw.ElapsedMilliseconds < prefixDeadlineMs; polishPass++)
            {
                bool improved = RepairByPriorityUntil(sw, token, RuleEngine.PriorityLevelCount - 1,
                    (int)Math.Min(250, Math.Max(0, prefixDeadlineMs - sw.ElapsedMilliseconds)),
                    10, CycleSourceLimit, prefixDeadlineMs, deterministicRepair, 500);
                CaptureCurrentIfBetter(ref bestAssignment);
                if (!improved) break;
            }
            _balancedPrefixAssignment = (StudentSeatPair[])bestAssignment.Clone();
            RestoreAssignment(_balancedPrefixAssignment);
            _ruleEngine.InvalidateCache();
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
            result.PrefixObjective = _ruleEngine.EvaluateObjective();
            result.PrefixEvaluations = EvaluationCount;
            if (!gaPlanned && prefixDeadlineMs != long.MaxValue && sw.ElapsedMilliseconds >= prefixDeadlineMs
                && !IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations))
                reachedStageDeadline = true;

            if (gaPlanned && !IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations)
                && sw.ElapsedMilliseconds < gaDeadlineMs)
            {
                RunGeneticSearch(sw, token, activeSeats, movableSeats, gaDeadlineMs,
                    ref bestAssignment, ref iterations);
                ReportProgress("修复", iterations, temperature, sw, false, "遗传搜索结束，执行现有优先修复");
                _repairProgressIterations = iterations;
                RepairByPriorityUntil(sw, token, RuleEngine.PriorityLevelCount - 1,
                    FinalRepairBudgetMs, 12, CycleSourceLimit, finalPhaseDeadlineMs);
                CaptureCurrentIfBetterExact(ref bestAssignment);
                if (finalPhaseDeadlineMs != long.MaxValue && sw.ElapsedMilliseconds >= finalPhaseDeadlineMs)
                    reachedStageDeadline = true;
            }
            else if (gaPlanned && gaDeadlineMs != long.MaxValue && sw.ElapsedMilliseconds >= gaDeadlineMs)
            {
                reachedStageDeadline = true;
            }

            if (Strength == SolveStrength.High && movableSeats.Count >= 3
                && !IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations))
            {
                int lnsLegacyIterations = 0;
                int lnsLegacyRestarts = 0;
                RunLargeNeighborhoodSearch(sw, token, movableSeats, lnsEndDeadlineMs,
                    TimeLimitSeconds > 0 && !deterministicCore ? int.MaxValue : DeterministicLnsAttemptLimit, ref bestAssignment,
                    ref lnsLegacyIterations, ref lnsLegacyRestarts);
                if (lnsEndDeadlineMs != long.MaxValue && sw.ElapsedMilliseconds >= lnsEndDeadlineMs)
                    reachedStageDeadline = true;
                CaptureCurrentIfBetterExact(ref bestAssignment);

                ReportProgress("修复", iterations, temperature, sw, false, "破坏重建结束，执行最终补刀");
                _repairProgressIterations = iterations;
                long finalRepairDeadlineMs = deterministicCore || overallDeadlineMs == long.MaxValue
                    ? long.MaxValue
                    : Math.Max(0, overallDeadlineMs - finalizationReserveMs);
                // 多场景固定种子诊断显示 3000 次后最终补刀仍能持续降低 Medium/Low 偏差和，确定性核心放宽到 4000 次。
                RepairByPriorityUntil(sw, token, RuleEngine.PriorityLevelCount - 1,
                    FinalRepairBudgetMs, 10, CycleSourceLimit, finalRepairDeadlineMs,
                    deterministicRepair, 4000);
                CaptureCurrentIfBetterExact(ref bestAssignment);
                // 仅在“同桌成绩互补”仍为显著低优先级偏差（Low 层偏差和 ≥0.5）时做一次确定性首次改进补刀：
                // 该指标按不达标同桌比例计偏差、缺少幅度梯度，单步陡降容易停在局部最优；
                // 固定基准与低偏差尾部场景保持原有评估轨迹与评估次数不变。
                bool ranGradeBalancePolish = deterministicRepair && HasActiveDeskmateGradeBalanceRule()
                    && _curDeviationSums[RuleEngine.PriorityLevelCount - 1] >= 0.5;
                if (ranGradeBalancePolish)
                {
                    PolishFirstImprovement(token, 20000, ref bestAssignment);
                    // 三桌整桌重排一旦带来逐层不劣化的改善且 Low 层偏差和仍不低于 0.5，
                    // 说明仍有协同调整空间；追加一轮有限预算补刀（最多两轮），避免无收益场景空转。
                    if (_lastPolishTripleImproved
                        && _curDeviationSums[RuleEngine.PriorityLevelCount - 1] >= 0.5)
                        PolishFirstImprovement(token, 4096, ref bestAssignment);
                    CaptureCurrentIfBetterExact(ref bestAssignment);
                    // 严格逐项补刀后若仍只剩单个 Low 规则且偏差和大于 0.5（存在空座时布局弹性更大），
                    // 再按与评分一致的“层内未满足数→偏差和→最坏偏差（含容差）”口径补刀：
                    // 只在每一层官方比较均不劣化时接受，使容差内已视为同分的轻微波动可让位于 Low 层改善。
                    if (_curViolations[RuleEngine.PriorityLevelCount - 1] == 1
                        && _curDeviationSums[RuleEngine.PriorityLevelCount - 1] > 0.5
                        && activeSeats.Count > _students.Count)
                    {
                        _polishLayerwiseAcceptance = true;
                        try
                        {
                            PolishFirstImprovement(token, 2000, ref bestAssignment);
                            if (_lastPolishTripleImproved
                                && _curDeviationSums[RuleEngine.PriorityLevelCount - 1] > 0.5)
                                PolishFirstImprovement(token, 4096, ref bestAssignment);
                        }
                        finally
                        {
                            _polishLayerwiseAcceptance = false;
                        }
                        CaptureCurrentIfBetterExact(ref bestAssignment);
                    }
                    // 补刀会整桌重排学生，改变涉事座位的排序、遮挡与同桌指标，从而打开补刀前陡降修复未曾覆盖的改进空间；
                    // 收尾处先追加一轮有限预算陡降修复，只有它真正多满足了一条规则且任何层都未多出未满足规则时才保留，
                    // 并紧接一次严格逐项补刀尽量回收被让出的低层偏差；否则整体回到交替前的布局与目标。
                    if (TryAlternateRepairAfterPolish(sw, token, ref bestAssignment))
                    {
                        PolishFirstImprovement(token, 12000, ref bestAssignment);
                        CaptureCurrentIfBetterExact(ref bestAssignment);
                    }
                }
                // 有空座且未触发“同桌成绩互补”专项补刀的确定性实例（例如无同桌、未配置该规则），
                // 既有补刀阶段不会执行；追加一次普通首次改进补刀并尝试三名学生依次让位到空座，
                // 仍以逐层逐项不劣化为接受条件，不改变已执行专项补刀场景与所有满座基准的轨迹和评估数。
                if (deterministicRepair && activeSeats.Count > _students.Count && !ranGradeBalancePolish)
                {
                    PolishFirstImprovement(token, 20000, ref bestAssignment);
                    if (TryPolishTripleShiftToEmpty(token, ref bestAssignment))
                        PolishFirstImprovement(token, 20000, ref bestAssignment);
                    CaptureCurrentIfBetterExact(ref bestAssignment);
                }
                if (finalRepairDeadlineMs != long.MaxValue && sw.ElapsedMilliseconds >= finalRepairDeadlineMs)
                    reachedStageDeadline = true;
            }

            token.ThrowIfCancellationRequested();
            long elapsedAtStopMs = TimeLimitSeconds > 0 ? sw.ElapsedMilliseconds : 0;
            SolveStopReason stopReason = ResolveStopReason(coreStopReason, elapsedAtStopMs,
                TimeLimitSeconds, reachedStageDeadline, deterministicCore);

            return FinalizeResult(result, sw, bestAssignment, iterations, restartCount,
                reheatingCount, temperature, stopReason);
        }

        /// <summary>
        /// 边界输入提前返回前补齐与正常收尾一致的规则统计、预检、违规与量化分析，
        /// 避免结果报告显示“0/0、无违规、100% 满意”而统计页按同一布局给出不同口径。
        /// 不改变 IsSuccess 与停止原因，由调用方保留边界语义。
        /// </summary>
        private void FillBoundaryRuleEvaluation(SeatingResult result)
        {
            if (result == null || _classroom == null) return;
            result.Randomness = SearchRandomness;
            _ruleEngine.InvalidateCache();
            result.PreflightMessages = _ruleEngine.CollectPreflightMessages();
            result.TotalScore = _ruleEngine.EvaluateAllRules(
                out int hardSat, out int hardTotal, out int softSat, out int softTotal,
                out List<string> violatedRules);
            result.HardConstraintsSatisfied = hardSat;
            result.HardConstraintsTotal = hardTotal;
            result.SoftConstraintsSatisfied = softSat;
            result.SoftConstraintsTotal = softTotal;
            result.ViolatedRules = violatedRules;
            result.Violations = _ruleEngine.CollectViolationsDetailed();
            result.RuleAnalyses = [];
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !_ruleEngine.IsStandaloneRule(rule) || !_ruleEngine.IsScoredRule(rule)) continue;
                result.RuleAnalyses.Add(_ruleEngine.AnalyzeRuleUsingCache(rule));
            }
            result.BestObjective = _ruleEngine.EvaluateObjective();
            result.SkipStats = _ruleEngine.CollectMissingFieldStats();
            result.HasHardConstraints = hardTotal > 0;
            result.Evaluations = _ruleEngine.EvaluationCount;
            result.FullEvaluations = _ruleEngine.FullEvaluationCount;
            result.IncrementalEvaluations = _ruleEngine.IncrementalEvaluationCount;
        }

        private SeatingResult FinalizeResult(SeatingResult result, Stopwatch sw, StudentSeatPair[] assignment,
            int iterations, int restartCount, int reheatingCount, double temperature,
            SolveStopReason stopReason, string messageOverride = null)
        {
            RestoreAssignment(assignment);
            _ruleEngine.InvalidateCache();
            ReportProgress("修复", iterations, temperature, sw, false, "生成最终评价");
            int finalScore = _ruleEngine.EvaluateAllRules(out int hardSat, out int hardTotal,
                out int softSat, out int softTotal, out List<string> violatedRules);
            if (hardSat < hardTotal && _hardFeasibleAssignment != null)
            {
                RestoreAssignment(_hardFeasibleAssignment);
                _ruleEngine.InvalidateCache();
                finalScore = _ruleEngine.EvaluateAllRules(out hardSat, out hardTotal,
                    out softSat, out softTotal, out violatedRules);
            }
            result.BestObjective = _ruleEngine.EvaluateObjective();

            result.IsSuccess = hardSat == hardTotal;
            result.TotalScore = finalScore;
            result.HardConstraintsSatisfied = hardSat;
            result.HardConstraintsTotal = hardTotal;
            result.SoftConstraintsSatisfied = softSat;
            result.SoftConstraintsTotal = softTotal;
            result.ViolatedRules = violatedRules;
            result.Violations = _ruleEngine.CollectViolationsDetailed();
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !_ruleEngine.IsStandaloneRule(rule) || !_ruleEngine.IsScoredRule(rule)) continue;
                result.RuleAnalyses.Add(_ruleEngine.AnalyzeRuleUsingCache(rule));
            }
            // 跳过字段统计必须基于最终布局（尤其按区域选择器会随座位变化），
            // 不能沿用排座前旧座位上的匹配对象。
            result.SkipStats = _ruleEngine.CollectMissingFieldStats();
            sw.Stop();
            result.ElapsedMilliseconds = sw.ElapsedMilliseconds;
            result.Iterations = iterations;
            result.Evaluations = EvaluationCount;
            result.FullEvaluations = FullEvaluationCount;
            result.IncrementalEvaluations = IncrementalEvaluationCount;
            result.RestartCount = restartCount;
            result.ReheatingCount = reheatingCount;
            result.LnsAttempts = _lnsAttempts;
            result.LnsRebuildCompleted = _lnsRebuildCompleted;
            result.LnsImprovements = _lnsImprovements;
            result.LnsRepairMoves = _lnsRepairMoves;
            result.LnsBacktrackSearches = _lnsBacktrackSearches;
            result.LnsRulesTargeted = _lnsTargetedRuleIds.Count;
            result.UsedGeneticAlgorithm = UseGeneticAlgorithm && (_gaGenerations > 0 || _gaEvaluations > 0);
            result.UsedParetoPopulation = UseParetoPopulation && UseGeneticAlgorithm && _paretoPopulation != null;
            result.Randomness = SearchRandomness;
            result.GaGenerations = _gaGenerations;
            result.GaEvaluations = _gaEvaluations;
            result.GaImprovements = _gaImprovements;
            result.ParetoPeak = Math.Max(_paretoPeak, _paretoPopulation?.PeakCount ?? 0);
            result.StopReason = stopReason;
            result.Seed = _seed;
            result.HasHardConstraints = hardTotal > 0;
            result.Message = messageOverride ?? (result.IsSuccess
                ? hardTotal == 0 ? "排座完成（当前没有硬约束）" : "排座成功，所有硬约束均已满足"
                : string.Format("排座完成，但有 {0} 个硬约束未满足", hardTotal - hardSat));
            ReportProgress("完成", iterations, temperature, sw, true, result.Message);
            return result;
        }

        private void RememberHardFeasibleAssignment()
        {
            if (_curViolations[0] == 0 && (_hardFeasibleAssignment == null || _bestViolations[0] > 0))
                _hardFeasibleAssignment = SaveAssignment();
        }

        private void CaptureCurrentIfBetter(ref StudentSeatPair[] bestAssignment)
        {
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            RememberHardFeasibleAssignment();
            int comparison = CompareScoreWithSoftTiebreak(_curViolations, _curDeviationSums, _curWorstDeviations,
                _bestViolations, _bestDeviationSums, _bestWorstDeviations);
            if (comparison >= 0) return;
            Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
            bestAssignment = SaveAssignment();
            if (_bestViolations[0] == 0) _hardFeasibleAssignment = bestAssignment;
            AdmitBestToPareto();
        }

        private void CaptureCurrentIfBetterExact(ref StudentSeatPair[] bestAssignment)
        {
            StudentSeatPair[] current = SaveAssignment();
            RestoreAssignment(bestAssignment);
            _ruleEngine.InvalidateCache();
            ObjectiveVector bestObjective = _ruleEngine.EvaluateObjective();
            RestoreAssignment(current);
            _ruleEngine.InvalidateCache();
            ObjectiveVector currentObjective = _ruleEngine.EvaluateObjective();
            if (currentObjective.CompareTo(bestObjective) < 0)
                bestAssignment = current;

            RestoreAssignment(bestAssignment);
            _ruleEngine.InvalidateCache();
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
            RememberHardFeasibleAssignment();
            if (_bestViolations[0] == 0) _hardFeasibleAssignment = bestAssignment;
            AdmitBestToPareto();
        }

        /// <summary>
        /// 补刀—修复交替：回到最佳快照后追加一轮有限预算的按层陡降修复。
        /// 只有当修复让某一优先级层的未满足规则数严格减少、且任何层的未满足规则数都不增加时才保留结果，
        /// 否则把布局与目标整体回滚到交替之前；被让出的较低层偏差和由调用方的严格补刀尽量回收。
        /// 不改变任何层的比较口径与接受阈值，纯粹是在收尾阶段多给一次定向搜索机会。
        /// </summary>
        private bool TryAlternateRepairAfterPolish(Stopwatch sw, CancellationToken token,
            ref StudentSeatPair[] bestAssignment)
        {
            StudentSeatPair[] priorBest = bestAssignment;
            int[] priorViolations = (int[])_curViolations.Clone();
            _alternateRepairAttempts++;
            RepairByPriorityUntil(sw, token, RuleEngine.PriorityLevelCount - 1,
                FinalRepairBudgetMs, 10, CycleSourceLimit, long.MaxValue, true, AlternateRepairEvaluations);
            CaptureCurrentIfBetterExact(ref bestAssignment);
            bool fewerUnmet = false;
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
            {
                if (_curViolations[level] > priorViolations[level])
                {
                    RestoreAssignment(priorBest);
                    bestAssignment = priorBest;
                    CaptureCurrentIfBetterExact(ref bestAssignment);
                    return false;
                }
                if (_curViolations[level] < priorViolations[level]) fewerUnmet = true;
            }
            if (!fewerUnmet)
            {
                RestoreAssignment(priorBest);
                bestAssignment = priorBest;
                CaptureCurrentIfBetterExact(ref bestAssignment);
                return false;
            }
            _alternateRepairAccepted++;
            return true;
        }

        private void ReportProgress(string stage, int iterations, double temperature, Stopwatch sw,
            bool force = false, string message = "")
        {
            IProgress<SolveProgress> progress = Progress;
            if (progress == null) return;
            long elapsed = sw.ElapsedMilliseconds;
            if (!force && stage == _lastProgressStage
                && elapsed - _lastProgressReportMilliseconds < 150)
                return;

            _lastProgressReportMilliseconds = elapsed;
            _lastProgressStage = stage;
            progress.Report(new SolveProgress
            {
                Stage = stage,
                Iterations = iterations,
                Evaluations = EvaluationCount,
                Temperature = temperature,
                ElapsedMilliseconds = elapsed,
                HardUnmet = _curViolations[0],
                HighUnmet = _curViolations[1],
                MediumUnmet = _curViolations[2],
                LowUnmet = _curViolations[3],
                GaGenerations = _gaGenerations,
                ParetoSize = _paretoPopulation?.Count ?? 0,
                Randomness = SearchRandomness,
                Message = message ?? ""
            });
        }

        private static ObjectiveVector CreateObjectiveVector(int[] violations,
            double[] deviationSums, double[] worstDeviations)
        {
            ObjectiveVector objective = new();
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
            {
                objective.Levels[level].UnmetCount = violations[level];
                objective.Levels[level].DeviationSum = deviationSums[level];
                objective.Levels[level].WorstDeviation = worstDeviations[level];
            }
            return objective;
        }

        /// <summary>
        /// 可移动座位：Hard 必经路径上固定位置的学生不参与移动
        /// </summary>
        private List<Seat> CollectMovableSeats()
        {
            HashSet<string> fixedIds = [];
            foreach (SeatingRule rule in CollectFixedPositionRules())
            {
                if (rule.StudentIds == null) continue;
                foreach (string id in rule.StudentIds) fixedIds.Add(id);
            }

            List<Seat> list = [];
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    Seat seat = _classroom.Seats[r, c];
                    if (seat == null || !seat.IsActive || seat.Student == null) continue;
                    if (fixedIds.Contains(seat.Student.Id)) continue;
                    list.Add(seat);
                }
            }
            return list;
        }

        private List<SeatingRule> CollectFixedPositionRules()
        {
            return _ruleEngine.CollectFixedPositionRules();
        }

        /// <summary>
        /// 严格 Hard 优先：已有 Hard=0 最优解时拒绝任何 Hard&gt;0 候选；
        /// Hard&gt;0 时只比较 Hard 层。Hard=0 后软层按未满足数→偏差和→最坏偏差的字典序比较。
        /// Boltzmann 只使用最高发生变化层内部的能量差，绝不跨层加权。
        /// </summary>
        private bool TryAccept(double temperature, ref StudentSeatPair[] bestAssignment,
            ref int improvedCount)
        {
            _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                _newDeviationSums, _newWorstDeviations);
            if (_newViolations[0] == 0 && (_hardFeasibleAssignment == null || _bestViolations[0] > 0))
                _hardFeasibleAssignment = SaveAssignment();

            if (_bestViolations[0] == 0 && _newViolations[0] > 0)
                return false;

            bool hardOnly = _curViolations[0] > 0 || _newViolations[0] > 0;
            int compare = CompareScoreWithSoftTiebreak(_newViolations, _newDeviationSums, _newWorstDeviations,
                _curViolations, _curDeviationSums, _curWorstDeviations);

            bool accepted = compare <= 0;
            if (!accepted)
            {
                int changedLevel = HighestChangedLevel(_newViolations, _newDeviationSums, _newWorstDeviations,
                    _curViolations, _curDeviationSums, _curWorstDeviations, hardOnly ? 1 : RuleEngine.PriorityLevelCount);
                if (changedLevel < 0) changedLevel = 0;
                double delta = LayerEnergy(changedLevel, _newViolations, _newDeviationSums)
                             - LayerEnergy(changedLevel, _curViolations, _curDeviationSums);
                accepted = delta <= 0
                    || (SearchRandomness > 0 && _random.NextDouble()
                        < RandomFactor * Math.Exp(-delta / Math.Max(1e-12, temperature)));
            }
            if (!accepted) return false;

            Array.Copy(_newPenalties, _curPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_newViolations, _curViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_newDeviationSums, _curDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_newWorstDeviations, _curWorstDeviations, RuleEngine.PriorityLevelCount);
            AdmitCurrentToPareto();

            int bestCompare = CompareScoreWithSoftTiebreak(_curViolations, _curDeviationSums, _curWorstDeviations,
                _bestViolations, _bestDeviationSums, _bestWorstDeviations);
            if (bestCompare < 0)
            {
                Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
                Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
                Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
                Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
                bestAssignment = SaveAssignment();
                if (_bestViolations[0] == 0) _hardFeasibleAssignment = bestAssignment;
                AdmitBestToPareto();
                improvedCount++;
            }
            else if (bestCompare == 0 && Chance(0.5))
            {
                // 同等分数下随机采纳新布局：规则都能满足时避免每次都输出同一套座次。
                bestAssignment = SaveAssignment();
                if (_bestViolations[0] == 0) _hardFeasibleAssignment = bestAssignment;
                AdmitCurrentToPareto();
            }
            return true;
        }

        /// <summary>层内严格字典序：未满足数 → 归一化偏差和 → 最坏归一化偏差。</summary>
        private static int CompareLevel(int level, int[] leftViolations, double[] leftDeviationSums,
            double[] leftWorstDeviations, int[] rightViolations, double[] rightDeviationSums,
            double[] rightWorstDeviations)
        {
            if (leftViolations[level] != rightViolations[level])
                return leftViolations[level] < rightViolations[level] ? -1 : 1;
            int comparison = CompareValue(leftDeviationSums[level], rightDeviationSums[level]);
            if (comparison != 0) return comparison;
            return CompareValue(leftWorstDeviations[level], rightWorstDeviations[level]);
        }

        private static int CompareLevelExact(int level, int[] leftViolations, double[] leftDeviationSums,
            double[] leftWorstDeviations, int[] rightViolations, double[] rightDeviationSums,
            double[] rightWorstDeviations)
        {
            if (leftViolations[level] != rightViolations[level])
                return leftViolations[level] < rightViolations[level] ? -1 : 1;
            int comparison = CompareExactValue(leftDeviationSums[level], rightDeviationSums[level]);
            return comparison != 0 ? comparison : CompareExactValue(leftWorstDeviations[level], rightWorstDeviations[level]);
        }

        private static int CompareExactValue(double left, double right)
        {
            if (left == right) return 0;
            if (double.IsNaN(left)) return double.IsNaN(right) ? 0 : 1;
            if (double.IsNaN(right)) return -1;
            return left < right ? -1 : 1;
        }

        /// <summary>
        /// 先严格比较硬层；硬层完全同分时继续比较软层。
        /// 旧逻辑在硬约束未满足时只看硬层，软规则完全失去优化方向，
        /// 硬约束事实上无解时整个求解退化为任意的硬层游走。
        /// </summary>
        private static int CompareScoreWithSoftTiebreak(int[] leftViolations, double[] leftDeviationSums,
            double[] leftWorstDeviations, int[] rightViolations, double[] rightDeviationSums,
            double[] rightWorstDeviations)
        {
            int hard = CompareLevelExact(0, leftViolations, leftDeviationSums, leftWorstDeviations,
                rightViolations, rightDeviationSums, rightWorstDeviations);
            if (hard != 0) return hard;
            int deferredSign = 0;
            for (int level = 1; level < RuleEngine.PriorityLevelCount; level++)
            {
                int comparison = CompareLevel(level, leftViolations, leftDeviationSums, leftWorstDeviations,
                    rightViolations, rightDeviationSums, rightWorstDeviations);
                if (comparison != 0) return comparison;
                int exact = CompareLevelExact(level, leftViolations, leftDeviationSums, leftWorstDeviations,
                    rightViolations, rightDeviationSums, rightWorstDeviations);
                if (exact != 0 && deferredSign == 0) deferredSign = exact;
            }
            return deferredSign;
        }

        private int CompareRepairScore(int[] newViolations, double[] newDeviationSums,
            double[] newWorstDeviations, int[] bestViolations, double[] bestDeviationSums,
            double[] bestWorstDeviations)
        {
            return CompareScoreWithSoftTiebreak(newViolations, newDeviationSums, newWorstDeviations,
                bestViolations, bestDeviationSums, bestWorstDeviations);
        }

        private bool IsHardMoveValid(Student student, Seat destination)
        {
            if (student == null) return true;
            if (_hardAllowedSeats.Count == 0) return true;
            return destination != null && destination.IsActive
                && _hardAllowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain)
                && domain.Contains(SeatKey(destination));
        }

        private bool IsHardSwapValid(Seat a, Seat b)
        {
            return a != null && b != null && a != b
                && IsHardMoveValid(a.Student, b) && IsHardMoveValid(b.Student, a);
        }

        /// <summary>把硬约束允许域下的可行方案数量级估算写入预检提示与结果。</summary>
        private void AddFeasibleSolutionEstimate(SeatingResult result, CancellationToken token = default)
        {
            List<Seat> activeSeats = GetActiveSeatsCached();
            if (_students.Count == 0 || activeSeats.Count == 0) return;
            Dictionary<int, int> seatIndex = [];
            for (int i = 0; i < activeSeats.Count; i++) seatIndex[SeatKey(activeSeats[i])] = i;
            List<List<int>> domains = new(capacity: _students.Count);
            List<int> allIndices = null;
            foreach (Student student in _students)
            {
                if (!_hardAllowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain))
                {
                    domains.Add([]);
                    continue;
                }
                if (domain.Count == activeSeats.Count)
                {
                    if (allIndices == null)
                    {
                        allIndices = new List<int>(activeSeats.Count);
                        for (int i = 0; i < activeSeats.Count; i++) allIndices.Add(i);
                    }
                    domains.Add(allIndices);
                    continue;
                }
                List<int> indices = [];
                foreach (int key in domain)
                    if (seatIndex.TryGetValue(key, out int index)) indices.Add(index);
                domains.Add(indices);
            }
            Random estimatorRandom = _seed > 0 ? new Random(_seed ^ 0x51F3E2) : new Random(Guid.NewGuid().GetHashCode());
            SolutionSpaceEstimate estimate = SolutionSpaceEstimator.EstimateClean(domains, activeSeats.Count, estimatorRandom, token);
            if (estimate == null || !estimate.Success || string.IsNullOrEmpty(estimate.Message)) return;
            result.FeasibleSolutionLog10 = estimate.Feasible ? estimate.Log10Count : double.NegativeInfinity;
            result.FeasibleSolutionExact = estimate.Exact;
            result.FeasibleSolutionSummary = estimate.Message;
            result.PreflightMessages.Add(estimate.Message);
        }

        /// <summary>
        /// 成对类硬约束不参与允许域增广匹配，两个学生的允许域之间若不存在任何
        /// 满足关系的座位组合，硬约束必然落空——在预检阶段直接告知用户。
        /// </summary>
        private void AddPairHardPreflightWarnings(SeatingResult result)
        {
            if (_students.Count < 2) return;
            foreach (SeatingRule rule in _ruleEngine.CollectMandatoryHardRules())
            {
                RuleType type = rule.GetEffectiveType();
                if (!IsPairFeasibilityType(type)) continue;
                List<Student> students = GetRuleStudents(rule);
                if (students.Count != 2) continue;
                AllowedSeatDomain domainA = _hardAllowedSeats.TryGetValue(students[0].Id, out AllowedSeatDomain a) ? a : null;
                AllowedSeatDomain domainB = _hardAllowedSeats.TryGetValue(students[1].Id, out AllowedSeatDomain b) ? b : null;
                if (domainA == null || domainB == null) continue;
                if (PairRelationFeasible(domainA, domainB, type, rule)) continue;
                result.PreflightMessages.Add("硬约束“" + rule.Name + "”要求 “" + students[0].Name + "”与“"
                    + students[1].Name + "”满足位置关系，但两人的允许座位内不存在任何可行组合，"
                    + "该规则无法满足，请检查固定座位、范围或禁止约束是否冲突。");
            }
        }

        private static bool IsPairFeasibilityType(RuleType type)
        {
            return type is RuleType.DeskmatePair or RuleType.SameRowRequired or RuleType.SameColumnRequired
                or RuleType.LeftRightAdjacent or RuleType.FrontBackAdjacent
                or RuleType.DistanceLessThan or RuleType.DistanceAtMost
                or RuleType.DistanceGreaterThan or RuleType.DistanceAtLeast;
        }

        private bool PairRelationFeasible(AllowedSeatDomain domainA, AllowedSeatDomain domainB, RuleType type, SeatingRule rule)
        {
            int rawDistance = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
            // 与 RuleEngine.EvalDistanceBound 同口径：AtLeast/AtMost 的 0/负数下限按 1 处理。
            int boundedDistance = Math.Max(1, rawDistance);
            foreach (int keyA in domainA)
            {
                Seat a = SeatByKey(keyA);
                if (a == null || !a.IsActive) continue;
                foreach (int keyB in domainB)
                {
                    if (keyB == keyA) continue;
                    Seat b = SeatByKey(keyB);
                    if (b == null || !b.IsActive) continue;
                    int rowGap = Math.Abs(a.Row - b.Row);
                    int colGap = Math.Abs(a.Column - b.Column);
                    bool ok = type switch
                    {
                        RuleType.DeskmatePair => rowGap == 0 && _classroom.AreDeskmates(a.Column, b.Column),
                        RuleType.SameRowRequired => rowGap == 0,
                        RuleType.SameColumnRequired => colGap == 0,
                        RuleType.LeftRightAdjacent => rowGap == 0 && colGap == 1,
                        RuleType.FrontBackAdjacent => colGap == 0 && rowGap == 1,
                        RuleType.DistanceLessThan => rowGap + colGap < rawDistance,
                        RuleType.DistanceAtMost => rowGap + colGap <= boundedDistance,
                        RuleType.DistanceGreaterThan => rowGap + colGap > rawDistance,
                        RuleType.DistanceAtLeast => rowGap + colGap >= boundedDistance,
                        _ => true,
                    };
                    if (ok) return true;
                }
            }
            return false;
        }

        private bool IsHardCycleValid(Seat a, Seat b, Seat c)
        {
            // 调用方移动方向：a 的学生 -> b，b 的学生 -> c，c 的学生 -> a（原实现误校验了相反方向）。
            return a != null && b != null && c != null
                && a != b && b != c && a != c
                && IsHardMoveValid(a.Student, b) && IsHardMoveValid(b.Student, c)
                && IsHardMoveValid(c.Student, a);
        }

        private bool IsHardRotationValid(List<Seat> seats, int start, int end)
        {
            if (seats == null || start < 0 || end >= seats.Count || start >= end) return false;
            for (int i = start; i <= end; i++)
            {
                Seat destination = seats[i == end ? start : i + 1];
                if (!IsHardMoveValid(seats[i].Student, destination)) return false;
            }
            return true;
        }

        private bool IsSeatAllowed(Student student, Seat seat)
        {
            return student != null && seat != null && seat.IsActive
                && _hardAllowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain)
                && domain.Contains(SeatKey(seat));
        }

        private static string RepairMoveKey(Student student, Seat destination)
        {
            return student.Id + ">" + SeatKey(destination);
        }

        private bool IsRepairMoveTabu(Seat a, Seat b)
        {
            return IsRepairMoveTabu(a.Student, b, b.Student, a);
        }

        private bool IsRepairMoveTabu(Student a, Seat destinationA, Student b, Seat destinationB)
        {
            return a != null && b != null
                && (IsTabu(RepairMoveKey(a, destinationA)) || IsTabu(RepairMoveKey(b, destinationB)));
        }

        private bool IsTabu(string key)
        {
            return _repairTabu.TryGetValue(key, out int expiry) && expiry > _repairMoveClock;
        }

        private void MarkRepairMoveTabu(Seat a, Seat b)
        {
            _repairMoveClock++;
            if (a.Student == null || b.Student == null) return;
            _repairTabu[RepairMoveKey(a.Student, b)] = _repairMoveClock + 3;
            _repairTabu[RepairMoveKey(b.Student, a)] = _repairMoveClock + 3;
        }

        private bool Chance(double probability)
        {
            return SearchRandomness > 0 && _random.NextDouble() < probability * RandomFactor;
        }

        private int RandomIndex(int count)
        {
            return count <= 0 ? 0 : SearchRandomness <= 0 ? 0 : _random.Next(count);
        }

        private static int StableTie(string id)
        {
            unchecked
            {
                uint hash = 2166136261;
                foreach (char c in id ?? "") hash = (hash ^ c) * 16777619;
                return (int)(hash % 1000000);
            }
        }

        private Seat SelectRuleAwareSource(List<Seat> movable, HashSet<int> offenderSeats)
        {
            if (movable == null || movable.Count == 0) return null;
            if (SearchRandomness <= 0)
            {
                foreach (Seat candidate in movable)
                    if (offenderSeats.Contains(SeatKey(candidate))) return candidate;
                return movable[0];
            }
            if (offenderSeats.Count > 0 && Chance(0.84))
            {
                for (int i = 0; i < 12; i++)
                {
                    Seat candidate = movable[RandomIndex(movable.Count)];
                    if (offenderSeats.Contains(SeatKey(candidate))) return candidate;
                }
                foreach (Seat candidate in movable)
                    if (offenderSeats.Contains(SeatKey(candidate))) return candidate;
            }
            return movable[RandomIndex(movable.Count)];
        }

        private Seat SelectRuleAwareTarget(Seat source, List<Seat> movable, List<Seat> activeSeats,
            HashSet<int> offenderSeats = null)
        {
            if (source == null || activeSeats == null || activeSeats.Count == 0) return null;
            if (SearchRandomness > 0 && Chance(0.18))
            {
                for (int attempt = 0; attempt < activeSeats.Count; attempt++)
                {
                    Seat candidate = activeSeats[RandomIndex(activeSeats.Count)];
                    if (candidate != source) return candidate;
                }
            }
            List<Seat> candidates = [];
            HashSet<Seat> seen = [];
            void Add(Seat seat)
            {
                if (seat != null && seat != source && seat.IsActive && seen.Add(seat)) candidates.Add(seat);
            }

            foreach (Seat seat in activeSeats)
            {
                if (seat.Row == source.Row || seat.Column == source.Column
                    || Math.Abs(seat.Row - source.Row) == 1) Add(seat);
            }
            foreach (Seat deskmate in _classroom.GetDeskmateSeats(source)) Add(deskmate);
            if (offenderSeats != null && offenderSeats.Count > 0)
            {
                List<int> keys = [.. offenderSeats];
                keys.Sort();
                if (SearchRandomness > 0) Shuffle(keys);
                for (int i = 0; i < Math.Min(8, keys.Count); i++) Add(SeatByKey(keys[i]));
            }
            for (int i = 0; i < 2; i++) Add(GetRandomEmptySeat());
            if (source.Student != null && _hardAllowedSeats.TryGetValue(source.Student.Id, out AllowedSeatDomain domain)
                && domain.Count > 0)
            {
                List<int> allowed = [.. domain];
                allowed.Sort();
                if (SearchRandomness > 0) Shuffle(allowed);
                for (int i = 0; i < Math.Min(2, allowed.Count); i++) Add(SeatByKey(allowed[i]));
            }
            Add(activeSeats[RandomIndex(activeSeats.Count)]);
            Add(activeSeats[RandomIndex(activeSeats.Count)]);
            if (SearchRandomness <= 0)
                candidates.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Column.CompareTo(b.Column));
            return candidates.Count == 0 ? null : candidates[RandomIndex(candidates.Count)];
        }

        private double EstimateTemperatureScale(Stopwatch sw, CancellationToken token,
            List<Seat> movable, List<Seat> activeSeats)
        {
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            bool deterministic = IsDeterministicInstance(_students.Count, _rules.Count);
            if (movable.Count < 2 || (!deterministic && sw.ElapsedMilliseconds >= _temperatureProbeDeadlineMs)) return 0.25;
            int level = FirstViolatedLevel(_curViolations);
            HashSet<int> offenders = level < 0 ? [] : CollectOffenderSeats(level);
            List<double> positiveDeltas = [];
            for (int sample = 0; sample < 20; sample++)
            {
                token.ThrowIfCancellationRequested();
                if (!deterministic && sw.ElapsedMilliseconds >= _temperatureProbeDeadlineMs) break;
                Seat a = SelectRuleAwareSource(movable, offenders);
                Seat b = a == null ? null : SelectRuleAwareTarget(a, movable, activeSeats, offenders);
                if (a == null || b == null || a == b || !IsHardSwapValid(a, b)) continue;
                Student sa = a.Student, sb = b.Student;
                (a.Student, b.Student) = (b.Student, a.Student);
                _ruleEngine.NotifySeatChange(a, b);
                _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                    _newDeviationSums, _newWorstDeviations);
                bool hardOnly = _curViolations[0] > 0 || _newViolations[0] > 0;
                int comparison = CompareScoreWithSoftTiebreak(_newViolations, _newDeviationSums, _newWorstDeviations,
                    _curViolations, _curDeviationSums, _curWorstDeviations);
                if (comparison > 0)
                {
                    int changed = HighestChangedLevel(_newViolations, _newDeviationSums, _newWorstDeviations,
                        _curViolations, _curDeviationSums, _curWorstDeviations, hardOnly ? 1 : RuleEngine.PriorityLevelCount);
                    if (changed >= 0)
                    {
                        double delta = LayerEnergy(changed, _newViolations, _newDeviationSums)
                            - LayerEnergy(changed, _curViolations, _curDeviationSums);
                        if (delta > 1e-9 && !double.IsInfinity(delta)) positiveDeltas.Add(delta);
                    }
                }
                (a.Student, b.Student) = (sa, sb);
                _ruleEngine.NotifySeatChange(a, b);
            }
            // 回滚变化仍由增量缓存跟踪；这里重新求值一次，确保后续搜索从原始布局的精确基线开始。
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            if (positiveDeltas.Count == 0) return 0.25;
            positiveDeltas.Sort();
            double scale = positiveDeltas[Math.Min(positiveDeltas.Count - 1, positiveDeltas.Count * 3 / 4)];
            return Math.Clamp(scale, 0.05, 4.0);
        }

        private static int CompareValue(double left, double right)
        {
            return ObjectiveVector.CompareValue(left, right);
        }

        private static int HighestChangedLevel(int[] leftViolations, double[] leftDeviationSums,
            double[] leftWorstDeviations, int[] rightViolations, double[] rightDeviationSums,
            double[] rightWorstDeviations, int levelCount)
        {
            for (int level = 0; level < levelCount; level++)
            {
                if (CompareLevel(level, leftViolations, leftDeviationSums, leftWorstDeviations,
                        rightViolations, rightDeviationSums, rightWorstDeviations) != 0)
                    return level;
            }
            return -1;
        }

        /// <summary>单层 Boltzmann 能量；规则数增量优先于同层最大可能偏差变化。</summary>
        private double LayerEnergy(int level, int[] violations, double[] deviationSums)
        {
            return violations[level] * Math.Max(2.0, _rules.Count + 1.0) + deviationSums[level];
        }

        /// <summary>
        /// 分层定向修复：穷举“可移动座位 × 所有有效座位”的两两交换（含换到空座），
        /// 每一步都按分层字典序判断是否更优——只改善当前最靠前的未满足优先级层，
        /// 且绝不牺牲更高优先级层。固定位置的学生不参与交换。
        /// 用于补上初始化/退火结果里的硬约束漏洞，并把仍在违规的软规则压到局部最优。
        /// </summary>
        private bool RepairByPriority(Stopwatch sw, CancellationToken token, int maxLevel,
            int budgetCapMs, int maxRounds = 10, int cycleSourceLimit = 0)
        {
            return RepairByPriorityUntil(sw, token, maxLevel, budgetCapMs, maxRounds,
                cycleSourceLimit, null);
        }

        private bool RepairByPriorityUntil(Stopwatch sw, CancellationToken token, int maxLevel,
            int budgetCapMs, int maxRounds, int cycleSourceLimit, long? deadlineOverride,
            bool deterministic = false, int maxEvaluations = 0)
        {
            long budgetMs = TimeLimitSeconds > 0
                ? Math.Max(0, TimeLimitSeconds * 1000L - sw.ElapsedMilliseconds)
                : budgetCapMs;
            budgetMs = Math.Min(budgetMs, budgetCapMs);
            if (deadlineOverride.HasValue)
                budgetMs = Math.Min(budgetMs, Math.Max(0, deadlineOverride.Value - sw.ElapsedMilliseconds));
            if (!deterministic && budgetMs <= 0) return false;
            long deadline = deterministic
                ? deadlineOverride ?? long.MaxValue
                : sw.ElapsedMilliseconds + budgetMs;
            int totalEvaluated = 0;
            bool BudgetExhausted() => sw.ElapsedMilliseconds >= deadline
                || (deterministic && maxEvaluations > 0 && totalEvaluated >= maxEvaluations);

            _ruleEngine.InvalidateCache();
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            ReportProgress("修复", _repairProgressIterations, _repairProgressTemperature, sw);
            if (_curViolations[0] > 0) maxLevel = 0;
            int firstLevel = FirstViolatedLevel(_curViolations);
            if (firstLevel < 0 || firstLevel > maxLevel) return false;

            List<Seat> movable = CollectMovableSeats();
            if (movable.Count == 0) return false;
            HashSet<string> movableIds = [];
            foreach (Seat seat in movable) movableIds.Add(seat.Student.Id);
            Dictionary<Seat, int> movableIndex = [];
            for (int i = 0; i < movable.Count; i++) movableIndex[movable[i]] = i;
            List<Seat> allSeats = GetActiveSeatsCached();

            double[] bestPenalties = new double[RuleEngine.PriorityLevelCount];
            int[] bestViolations = new int[RuleEngine.PriorityLevelCount];
            double[] bestDeviationSums = new double[RuleEngine.PriorityLevelCount];
            double[] bestWorstDeviations = new double[RuleEngine.PriorityLevelCount];
            bool changed = false;
            int scanLevel = -1;
            for (int round = 0; round < maxRounds; round++)
            {
                token.ThrowIfCancellationRequested();
                if (BudgetExhausted()) break;
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                ReportProgress("修复", _repairProgressIterations, _repairProgressTemperature, sw);
                int topLevel = FirstViolatedLevel(_curViolations);
                if (topLevel < 0) break;
                // 每次改善后从最高未满足层重新开始；最高层已无提升时，
                // 在不恶化它的前提下继续尝试改善下一层（例如身高排序）。
                if (scanLevel < topLevel || _curViolations[scanLevel] == 0) scanLevel = topLevel;

                // 只扫描“违规座位”作为交换起点，显著减少大班级里的无效评估。
                HashSet<int> offenderSeats = CollectOffenderSeats(scanLevel);
                List<Seat> sources = [];
                foreach (Seat seat in movable)
                {
                    if (offenderSeats.Count == 0 || offenderSeats.Contains(seat.Row * 1000 + seat.Column))
                        sources.Add(seat);
                }
                if (sources.Count == 0)
                {
                    int nextViolatedLevel = NextViolatedLevel(_curViolations, scanLevel + 1);
                    if (nextViolatedLevel < 0 || nextViolatedLevel > maxLevel) break;
                    scanLevel = nextViolatedLevel;
                    continue;
                }

                // 每层扫描都有独立截止；高成本层超时后不能吞掉较低优先级的修复机会。
                long levelDeadline = deterministic
                    ? long.MaxValue
                    : scanLevel < maxLevel
                        ? Math.Min(deadline, sw.ElapsedMilliseconds + 300)
                        : deadline;
                bool LevelExhausted() => BudgetExhausted()
                    || (!deterministic && sw.ElapsedMilliseconds >= levelDeadline);
                Array.Copy(_curPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                Array.Copy(_curViolations, bestViolations, RuleEngine.PriorityLevelCount);
                Array.Copy(_curDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                Array.Copy(_curWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                Seat bestA = null, bestB = null;
                bool pickedEarly = false;
                bool foundImprovement = false;

                int evaluated = 0;
                foreach (Seat a in sources)
                {
                    Student sourceStudent = a.Student;
                    Seat previous = null;
                    Student previousOriginal = null;
                    foreach (Seat b in allSeats)
                    {
                        if (ReferenceEquals(a, b)) continue;
                        Student originalB = b.Student;
                        if (originalB != null && !movableIds.Contains(originalB.Id)) continue;
                        if (_hardAllowedSeats.Count > 0
                            && (!IsSeatAllowed(sourceStudent, b) || (originalB != null && !IsSeatAllowed(originalB, a))))
                            continue;
                        evaluated++;
                        totalEvaluated++;
                        if ((evaluated & 15) == 0 && LevelExhausted()) break;
                        if ((evaluated & 15) == 0) token.ThrowIfCancellationRequested();
                        if ((evaluated & 15) == 0) ReportProgress("修复", _repairProgressIterations, _repairProgressTemperature, sw);

                        bool hardAspiration = _curViolations[0] > 0;
                        bool tabuFree = hardAspiration || !IsRepairMoveTabu(sourceStudent, b, originalB, a);
                        if (previous == null)
                        {
                            a.Student = originalB;
                            b.Student = sourceStudent;
                            _ruleEngine.NotifySeatChange(a, b);
                        }
                        else
                        {
                            previous.Student = previousOriginal;
                            a.Student = originalB;
                            b.Student = sourceStudent;
                            _ruleEngine.NotifySeatChange(previous, a, b);
                        }
                        _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                            _newDeviationSums, _newWorstDeviations);

                        hardAspiration = _curViolations[0] > 0
                            && _newViolations[0] < _curViolations[0];
                        if (hardAspiration || tabuFree)
                        {
                            int comparison = CompareRepairScore(_newViolations, _newDeviationSums, _newWorstDeviations,
                                bestViolations, bestDeviationSums, bestWorstDeviations);
                            if (comparison < 0)
                            {
                                foundImprovement = true;
                                Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                                Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                                Array.Copy(_newDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                                Array.Copy(_newWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                                bestA = a;
                                bestB = b;
                                // 随机性：硬约束无违规时，以一定概率立即采纳这条改善移动，
                                // 避免最陡下降每次都把不同初始化吸回同一局部最优。
                                if (SearchRandomness > 0 && _curViolations[0] == 0 && Chance(0.5))
                                {
                                    a.Student = sourceStudent;
                                    b.Student = originalB;
                                    _ruleEngine.NotifySeatChange(a, b);
                                    pickedEarly = true;
                                    break;
                                }
                            }
                            else if (comparison == 0 && foundImprovement && SearchRandomness > 0 && Chance(0.5))
                            {
                                // 容差内完全平局的候选随机替换，制造等价结果之间的多样性。
                                Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                                Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                                Array.Copy(_newDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                                Array.Copy(_newWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                                bestA = a;
                                bestB = b;
                            }
                        }

                        previous = b;
                        previousOriginal = originalB;
                    }
                    if (previous != null)
                    {
                        previous.Student = previousOriginal;
                        a.Student = sourceStudent;
                        _ruleEngine.NotifySeatChange(previous, a);
                    }
                    if (pickedEarly || LevelExhausted()) break;
                }

                bool levelTimedOut = LevelExhausted() && !pickedEarly;
                if (bestA == null)
                {
                    if (levelTimedOut)
                    {
                        int nextViolatedLevel = NextViolatedLevel(_curViolations, scanLevel + 1);
                        if (nextViolatedLevel < 0 || nextViolatedLevel > maxLevel) break;
                        scanLevel = nextViolatedLevel;
                        continue;
                    }

                    // 先尝试区段旋转：一次移动多个座位，成本低于枚举三循环，也更容易改善排序类规则。
                    if (TryImproveByRotation(sw, token, sources, movable, movableIndex,
                        cycleSourceLimit, levelDeadline, bestPenalties, bestViolations,
                        bestDeviationSums, bestWorstDeviations))
                    {
                        changed = true;
                        if (sw.ElapsedMilliseconds >= levelDeadline)
                        {
                            int nextViolatedLevel = NextViolatedLevel(_curViolations, scanLevel + 1);
                            if (nextViolatedLevel < 0 || nextViolatedLevel > maxLevel) break;
                            scanLevel = nextViolatedLevel;
                        }
                        else
                        {
                            scanLevel = -1;
                        }
                        continue;
                    }

                    // 两两交换和区段旋转都无改进时，再用少量三循环。
                    if (cycleSourceLimit > 0 && sources.Count >= 3 && sw.ElapsedMilliseconds < levelDeadline)
                    {
                        _ruleEngine.InvalidateCache();
                        int sourceCount = Math.Min(sources.Count, cycleSourceLimit);
                        Seat cycleA = null, cycleB = null, cycleC = null;
                        bool cycleTaken = false;
                        bool cycleFoundImprovement = false;
                        int cycleEvaluated = 0;
                        cycleScan:
                        for (int i = 0; i < sourceCount; i++)
                        {
                            Seat a = sources[i];
                            for (int j = i + 1; j < sourceCount; j++)
                            {
                                Seat b = sources[j];
                                foreach (Seat c in allSeats)
                                {
                                    if (c == a || c == b || c.Student == null || !movableIds.Contains(c.Student.Id))
                                        continue;
                                    if (!IsHardCycleValid(a, b, c)) continue;
                                    if ((++cycleEvaluated & 7) == 0 && sw.ElapsedMilliseconds >= levelDeadline) break;
                                    if ((cycleEvaluated & 63) == 0) token.ThrowIfCancellationRequested();
                                    if ((cycleEvaluated & 7) == 0) ReportProgress("修复", _repairProgressIterations, _repairProgressTemperature, sw);

                                    Student sa = a.Student, sb = b.Student, sc = c.Student;
                                    a.Student = sc; b.Student = sa; c.Student = sb;
                                    _ruleEngine.NotifySeatChange(a, b, c);
                                    _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                                        _newDeviationSums, _newWorstDeviations);
                                    int comparison = CompareRepairScore(_newViolations, _newDeviationSums, _newWorstDeviations,
                                        bestViolations, bestDeviationSums, bestWorstDeviations);
                                    if (comparison < 0)
                                    {
                                        cycleFoundImprovement = true;
                                        Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                                        Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                                        Array.Copy(_newDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                                        Array.Copy(_newWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                                        cycleA = a; cycleB = b; cycleC = c;
                                        if (SearchRandomness > 0 && _curViolations[0] == 0 && Chance(0.5))
                                            cycleTaken = true;
                                    }
                                    else if (comparison == 0 && cycleFoundImprovement
                                        && SearchRandomness > 0 && Chance(0.5))
                                    {
                                        Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                                        Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                                        Array.Copy(_newDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                                        Array.Copy(_newWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                                        cycleA = a; cycleB = b; cycleC = c;
                                    }
                                    a.Student = sa; b.Student = sb; c.Student = sc;
                                    _ruleEngine.NotifySeatChange(a, b, c);
                                    if (cycleTaken) break cycleScan;
                                }
                                if (cycleTaken || sw.ElapsedMilliseconds >= levelDeadline) break;
                            }
                            if (cycleTaken || sw.ElapsedMilliseconds >= levelDeadline) break;
                        }

                        if (cycleA != null)
                        {
                            Student sa = cycleA.Student, sb = cycleB.Student, sc = cycleC.Student;
                            cycleA.Student = sc; cycleB.Student = sa; cycleC.Student = sb;
                            _ruleEngine.NotifySeatChange(cycleA, cycleB, cycleC);
                            changed = true;
                            if (sw.ElapsedMilliseconds >= levelDeadline)
                            {
                                int nextViolatedLevel = NextViolatedLevel(_curViolations, scanLevel + 1);
                                if (nextViolatedLevel < 0 || nextViolatedLevel > maxLevel) break;
                                scanLevel = nextViolatedLevel;
                            }
                            else
                            {
                                scanLevel = -1;
                            }
                            continue;
                        }
                    }

                    // 本层已到局部最优，转向下一个仍有违规的较低层，且不得恶化更高层。
                    int followingViolatedLevel = NextViolatedLevel(_curViolations, scanLevel + 1);
                    if (followingViolatedLevel < 0 || followingViolatedLevel > maxLevel) break;
                    scanLevel = followingViolatedLevel;
                    continue;
                }
                MarkRepairMoveTabu(bestA, bestB);
                (bestA.Student, bestB.Student) = (bestB.Student, bestA.Student);
                _ruleEngine.NotifySeatChange(bestA, bestB);
                changed = true;
                if (levelTimedOut)
                {
                    // 已找到的最佳移动先落地；随后直接尝试更低层，避免在超时层反复重扫。
                    int timeoutFallbackLevel = NextViolatedLevel(_curViolations, scanLevel + 1);
                    if (timeoutFallbackLevel < 0 || timeoutFallbackLevel > maxLevel) break;
                    scanLevel = timeoutFallbackLevel;
                }
                else
                {
                    scanLevel = -1; // 下一轮从最高未满足层重新检查
                }
            }
            return changed;
        }

        /// <summary>读取指定违规规则的当前偏差（满足时返回 0），复用规则评价缓存。</summary>
        private double GetRuleDeviation(string ruleId)
        {
            if (string.IsNullOrEmpty(ruleId)) return 0;
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || rule.Id != ruleId) continue;
                RuleAnalysis analysis = _ruleEngine.AnalyzeRuleUsingCache(rule);
                return analysis.IsSatisfied ? 0 : analysis.Deviation;
            }
            return 0;
        }

        private bool HasActiveDeskmateGradeBalanceRule()
        {
            foreach (SeatingRule rule in _rules)
            {
                if (!_ruleEngine.IsStandaloneRule(rule) || !_ruleEngine.IsScoredRule(rule)) continue;
                if (rule.GetEffectiveType() == RuleType.DeskmateGradeBalance) return true;
            }
            return false;
        }

        private bool _lastPolishTripleImproved;
        private bool _polishLayerwiseAcceptance;

        /// <summary>
        /// 确定性首次改进补刀：按座位顺序枚举可移动学生与所有有效座位的两两交换，
        /// 仅接受“所有优先级层均不劣化且至少一项严格改善”的移动（不引入容差折扣），
        /// 用于跳出粗粒度同桌指标（成绩互补按不达标同桌比例计偏差）的局部最优平台。
        /// 两两交换、双桌全排列、三桌链式双交换和三循环均无改进后，再尝试三桌 5–6 座全排列。
        /// </summary>
        private void PolishFirstImprovement(CancellationToken token, int maxEvaluations,
            ref StudentSeatPair[] bestAssignment)
        {
            _lastPolishTripleImproved = false;
            if (maxEvaluations <= 0) return;
            List<Seat> movable = CollectMovableSeats();
            if (movable.Count < 2) return;
            HashSet<string> movableIds = [];
            foreach (Seat seat in movable) movableIds.Add(seat.Student.Id);
            List<Seat> allSeats = GetActiveSeatsCached();
            if (allSeats.Count < 2) return;

            int evaluated = 0;
            while (evaluated < maxEvaluations)
            {
                token.ThrowIfCancellationRequested();
                bool moved = false;
                foreach (Seat a in movable)
                {
                    Student studentA = a.Student;
                    if (studentA == null) continue;
                    foreach (Seat b in allSeats)
                    {
                        if (ReferenceEquals(a, b)) continue;
                        Student studentB = b.Student;
                        if (studentB != null && !movableIds.Contains(studentB.Id)) continue;
                        if (_hardAllowedSeats.Count > 0
                            && (!IsSeatAllowed(studentA, b)
                                || (studentB != null && !IsSeatAllowed(studentB, a))))
                            continue;
                        evaluated++;
                        if ((evaluated & 15) == 0) token.ThrowIfCancellationRequested();
                        a.Student = studentB;
                        b.Student = studentA;
                        _ruleEngine.NotifySeatChange(a, b);
                        _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                            _newDeviationSums, _newWorstDeviations);
                        if (CompareComponentwiseImprovement(_newViolations, _newDeviationSums, _newWorstDeviations,
                                _curViolations, _curDeviationSums, _curWorstDeviations) < 0)
                        {
                            AcceptPolishMove(ref bestAssignment);
                            moved = true;
                            break;
                        }
                        a.Student = studentA;
                        b.Student = studentB;
                        _ruleEngine.NotifySeatChange(a, b);
                        if (evaluated >= maxEvaluations) break;
                    }
                    if (moved || evaluated >= maxEvaluations) break;
                }

                // 两两交换无改进时，按 Low 层违规座位优先尝试“两张同桌之间重新分配学生”
                // （两桌共 4 座的全部排列，覆盖双交换/四循环等单步交换无法表达的协同改善）。
                if (!moved && evaluated < maxEvaluations && movable.Count >= 4)
                {
                    moved = TryPolishDeskPairPermutations(token, movable, ref evaluated, maxEvaluations, ref bestAssignment);
                }
                // 再尝试三张同桌的链式双交换（中间桌分别与另两桌各交换 1 人），
                // 处理需要跨 3 张同桌协同调整才能在不劣化其它层的前提下减少 Low 偏差的情况。
                if (!moved && evaluated < maxEvaluations && movable.Count >= 6)
                {
                    int chainCap = Math.Min(maxEvaluations, evaluated + PolishChainEvaluationCap);
                    moved = TryPolishDeskChainSwaps(token, movable, ref evaluated, chainCap, ref bestAssignment);
                }
                // 两两交换、整桌重排和链式双交换都无改进时，再尝试三循环（含正反两个方向），
                // 处理需要三方轮换才能同时改善多个同桌/排序指标的局部最优平台。
                if (!moved && evaluated < maxEvaluations && movable.Count >= 3)
                {
                    int cycleCap = Math.Min(maxEvaluations, evaluated + PolishCycleEvaluationCap);
                    int count = movable.Count;
                    for (int i = 0; i < count && !moved && evaluated < cycleCap; i++)
                    {
                        for (int j = i + 1; j < count && !moved && evaluated < cycleCap; j++)
                        {
                            for (int k = j + 1; k < count && !moved && evaluated < cycleCap; k++)
                            {
                                Seat a = movable[i], b = movable[j], c = movable[k];
                                if (TryPolishCycle(token, a, b, c, ref evaluated, cycleCap, ref bestAssignment))
                                {
                                    moved = true;
                                    break;
                                }
                                if (evaluated >= cycleCap) break;
                                if (TryPolishCycle(token, a, c, b, ref evaluated, cycleCap, ref bestAssignment))
                                {
                                    moved = true;
                                    break;
                                }
                            }
                        }
                    }
                }
                // 两两交换、整桌重排、链式双交换与三循环都无改进时，再尝试三张同桌的 5–6 座全排列，
                // 覆盖需要三桌同时重新分配学生、单桌/双桌/三循环无法表达且不劣化其它层的协同改善。
                if (!moved && evaluated < maxEvaluations && movable.Count >= 6)
                {
                    int tripleCap = Math.Min(maxEvaluations, evaluated + PolishTripleEvaluationCap);
                    moved = TryPolishDeskTriplePermutations(token, movable, ref evaluated, tripleCap,
                        ref bestAssignment);
                    if (moved) _lastPolishTripleImproved = true;
                }
                if (!moved) break;
            }
        }

        private List<List<Seat>> CollectPolishDesks(List<Seat> movable)
        {
            HashSet<Seat> movableSet = [.. movable];
            HashSet<Seat> used = [];
            List<List<Seat>> desks = [];
            foreach (Seat seat in movable)
            {
                if (!used.Add(seat)) continue;
                List<Seat> group = [seat];
                foreach (Seat deskmate in _classroom.GetDeskmateSeats(seat))
                {
                    if (deskmate != null && deskmate.IsActive && deskmate.Student != null
                        && movableSet.Contains(deskmate) && used.Add(deskmate))
                        group.Add(deskmate);
                }
                if (group.Count >= 2) desks.Add(group);
            }
            return desks;
        }

        private List<List<Seat>> CollectLowOffenderDesks(List<List<Seat>> desks)
        {
            HashSet<int> offenderKeys = CollectOffenderSeats(RuleEngine.PriorityLevelCount - 1);
            List<List<Seat>> offenderDesks = [];
            if (offenderKeys.Count == 0) return offenderDesks;
            foreach (List<Seat> desk in desks)
            {
                foreach (Seat seat in desk)
                {
                    if (offenderKeys.Contains(seat.Row * 1000 + seat.Column))
                    {
                        offenderDesks.Add(desk);
                        break;
                    }
                }
            }
            return offenderDesks;
        }

        /// <summary>三名学生依次让位到空座（a → b，b → c，c → 空座）的首次改进补刀。</summary>
        private bool TryPolishTripleShiftToEmpty(CancellationToken token, ref StudentSeatPair[] bestAssignment)
        {
            List<Seat> allSeats = GetActiveSeatsCached();
            List<Seat> movable = CollectMovableSeats();
            List<Seat> emptySeats = [];
            foreach (Seat seat in allSeats)
                if (seat.IsActive && seat.Student == null) emptySeats.Add(seat);
            if (movable.Count < 3 || emptySeats.Count == 0) return false;

            const int cap = 12000;
            int evaluated = 0;
            for (int i = 0; i < movable.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                Seat a = movable[i];
                Student studentA = a.Student;
                if (studentA == null) continue;
                for (int j = 0; j < movable.Count; j++)
                {
                    if (j == i) continue;
                    Seat b = movable[j];
                    Student studentB = b.Student;
                    if (studentB == null) continue;
                    if (_hardAllowedSeats.Count > 0 && !IsSeatAllowed(studentA, b)) continue;
                    for (int k = 0; k < movable.Count; k++)
                    {
                        if (k == i || k == j) continue;
                        Seat c = movable[k];
                        Student studentC = c.Student;
                        if (studentC == null) continue;
                        if (_hardAllowedSeats.Count > 0 && !IsSeatAllowed(studentB, c)) continue;
                        foreach (Seat empty in emptySeats)
                        {
                            if (_hardAllowedSeats.Count > 0 && !IsSeatAllowed(studentC, empty)) continue;
                            if (evaluated >= cap) return false;
                            a.Student = null;
                            b.Student = studentA;
                            c.Student = studentB;
                            empty.Student = studentC;
                            _ruleEngine.NotifySeatChange(new[] { a, b, c, empty });
                            _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                                _newDeviationSums, _newWorstDeviations);
                            evaluated++;
                            if (CompareComponentwiseImprovement(_newViolations, _newDeviationSums,
                                    _newWorstDeviations, _curViolations, _curDeviationSums,
                                    _curWorstDeviations) < 0)
                            {
                                AcceptPolishMove(ref bestAssignment);
                                return true;
                            }
                            a.Student = studentA;
                            b.Student = studentB;
                            c.Student = studentC;
                            empty.Student = null;
                            _ruleEngine.NotifySeatChange(new[] { a, b, c, empty });
                        }
                    }
                }
            }
            return false;
        }

        private bool TryPolishDeskPairPermutations(CancellationToken token, List<Seat> movable, ref int evaluated,
            int maxEvaluations, ref StudentSeatPair[] bestAssignment)
        {
            List<List<Seat>> desks = CollectPolishDesks(movable);
            if (desks.Count < 2) return false;
            // Low 层违规座位所在的同桌优先参与重排，再用剩余同桌补足扫描范围。
            List<List<Seat>> offenderDesks = CollectLowOffenderDesks(desks);
            List<List<Seat>> orderedDesks = [.. offenderDesks];
            foreach (List<Seat> desk in desks)
                if (!orderedDesks.Contains(desk)) orderedDesks.Add(desk);

            int deskCount = orderedDesks.Count;
            for (int i = 0; i < deskCount && evaluated < maxEvaluations; i++)
            {
                token.ThrowIfCancellationRequested();
                for (int j = i + 1; j < deskCount && evaluated < maxEvaluations; j++)
                {
                    token.ThrowIfCancellationRequested();
                    List<Seat> seats = [.. orderedDesks[i], .. orderedDesks[j]];
                    int count = seats.Count;
                    if (count < 3 || count > 4) continue;
                    Student[] original = new Student[count];
                    for (int s = 0; s < count; s++) original[s] = seats[s].Student;

                    int[] perm = new int[count];
                    for (int s = 0; s < count; s++) perm[s] = s;
                    if (TryPolishPermutations(token, seats, original, perm, 0, ref evaluated, maxEvaluations,
                            ref bestAssignment))
                        return true;
                }
            }
            return false;
        }

        private bool TryPolishDeskTriplePermutations(CancellationToken token, List<Seat> movable,
            ref int evaluated, int maxEvaluations, ref StudentSeatPair[] bestAssignment)
        {
            List<List<Seat>> allDesks = CollectPolishDesks(movable);
            if (allDesks.Count < 3) return false;
            List<List<Seat>> offenderDesks = CollectLowOffenderDesks(allDesks);
            List<List<Seat>> desks = [.. offenderDesks];
            foreach (List<Seat> desk in allDesks)
                if (!desks.Contains(desk)) desks.Add(desk);
            int deskCount = desks.Count;
            for (int i = 0; i < deskCount && evaluated < maxEvaluations; i++)
            {
                for (int j = i + 1; j < deskCount && evaluated < maxEvaluations; j++)
                {
                    for (int k = j + 1; k < deskCount && evaluated < maxEvaluations; k++)
                    {
                        token.ThrowIfCancellationRequested();
                        List<Seat> seats = [.. desks[i], .. desks[j], .. desks[k]];
                        int count = seats.Count;
                        if (count < 5 || count > 6) continue;
                        Student[] original = new Student[count];
                        for (int s = 0; s < count; s++) original[s] = seats[s].Student;
                        int[] perm = new int[count];
                        for (int s = 0; s < count; s++) perm[s] = s;
                        if (TryPolishPermutations(token, seats, original, perm, 0, ref evaluated, maxEvaluations,
                                ref bestAssignment))
                            return true;
                    }
                }
            }
            return false;
        }

        private bool TryPolishDeskChainSwaps(CancellationToken token, List<Seat> movable, ref int evaluated,
            int maxEvaluations, ref StudentSeatPair[] bestAssignment)
        {
            List<List<Seat>> desks = CollectLowOffenderDesks(CollectPolishDesks(movable));
            if (desks.Count < 3) return false;
            int deskCount = desks.Count;
            for (int i = 0; i < deskCount && evaluated < maxEvaluations; i++)
            {
                token.ThrowIfCancellationRequested();
                for (int j = i + 1; j < deskCount && evaluated < maxEvaluations; j++)
                {
                    token.ThrowIfCancellationRequested();
                    for (int k = j + 1; k < deskCount && evaluated < maxEvaluations; k++)
                    {
                        token.ThrowIfCancellationRequested();
                        List<Seat>[] triple = [desks[i], desks[j], desks[k]];
                        for (int shared = 0; shared < 3; shared++)
                        {
                            List<Seat> sharedDesk = triple[shared];
                            List<Seat> otherA = triple[(shared + 1) % 3];
                            List<Seat> otherB = triple[(shared + 2) % 3];
                            for (int a = 0; a < sharedDesk.Count && evaluated < maxEvaluations; a++)
                            {
                                for (int b = 0; b < sharedDesk.Count && evaluated < maxEvaluations; b++)
                                {
                                    if (a == b) continue;
                                    Seat s1 = sharedDesk[a], s2 = sharedDesk[b];
                                    foreach (Seat o1 in otherA)
                                    {
                                        if (evaluated >= maxEvaluations) break;
                                        foreach (Seat o2 in otherB)
                                        {
                                            if (evaluated >= maxEvaluations) break;
                                            if (_hardAllowedSeats.Count > 0
                                                && (!IsSeatAllowed(s1.Student, o1)
                                                    || !IsSeatAllowed(o1.Student, s1)
                                                    || !IsSeatAllowed(s2.Student, o2)
                                                    || !IsSeatAllowed(o2.Student, s2)))
                                                continue;
                                            Student a1 = s1.Student, b1 = o1.Student;
                                            Student a2 = s2.Student, b2 = o2.Student;
                                            s1.Student = b1; o1.Student = a1;
                                            s2.Student = b2; o2.Student = a2;
                                            _ruleEngine.NotifySeatChange(new[] { s1, o1, s2, o2 });
                                            _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                                                _newDeviationSums, _newWorstDeviations);
                                            evaluated++;
                                            if (CompareComponentwiseImprovement(_newViolations, _newDeviationSums,
                                                    _newWorstDeviations, _curViolations, _curDeviationSums,
                                                    _curWorstDeviations) < 0)
                                            {
                                                AcceptPolishMove(ref bestAssignment);
                                                return true;
                                            }
                                            s1.Student = a1; o1.Student = b1;
                                            s2.Student = a2; o2.Student = b2;
                                            _ruleEngine.NotifySeatChange(new[] { s1, o1, s2, o2 });
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            return false;
        }

        private bool TryPolishPermutations(CancellationToken token, List<Seat> seats, Student[] original,
            int[] perm, int position, ref int evaluated, int maxEvaluations,
            ref StudentSeatPair[] bestAssignment)
        {
            token.ThrowIfCancellationRequested();
            if (evaluated >= maxEvaluations) return false;
            int count = perm.Length;
            if (position == count)
            {
                bool identity = true;
                for (int s = 0; s < count; s++)
                {
                    if (perm[s] != s) { identity = false; break; }
                }
                if (identity) return false;
                for (int s = 0; s < count; s++) seats[s].Student = original[perm[s]];
                _ruleEngine.NotifySeatChange(seats.ToArray());
                _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                    _newDeviationSums, _newWorstDeviations);
                evaluated++;
                if (CompareComponentwiseImprovement(_newViolations, _newDeviationSums, _newWorstDeviations,
                        _curViolations, _curDeviationSums, _curWorstDeviations) < 0)
                {
                    AcceptPolishMove(ref bestAssignment);
                    return true;
                }
                for (int s = 0; s < count; s++) seats[s].Student = original[s];
                _ruleEngine.NotifySeatChange(seats.ToArray());
                return false;
            }
            for (int i = position; i < count; i++)
            {
                (perm[position], perm[i]) = (perm[i], perm[position]);
                // 硬允许域在分配每个座位时就提前剪枝：只跳过硬域不合法的分支，合法排列的评估顺序不变。
                if (_hardAllowedSeats.Count == 0 || IsSeatAllowed(original[perm[position]], seats[position]))
                {
                    if (TryPolishPermutations(token, seats, original, perm, position + 1, ref evaluated,
                            maxEvaluations, ref bestAssignment))
                        return true;
                }
                (perm[position], perm[i]) = (perm[i], perm[position]);
            }
            return false;
        }

        private bool TryPolishCycle(CancellationToken token, Seat a, Seat b, Seat c, ref int evaluated,
            int maxEvaluations, ref StudentSeatPair[] bestAssignment)
        {
            token.ThrowIfCancellationRequested();
            if (!IsHardCycleValid(a, b, c) || evaluated >= maxEvaluations) return false;
            Student sa = a.Student, sb = b.Student, sc = c.Student;
            // 循环方向与 IsHardCycleValid 一致：a 的学生 -> b，b 的学生 -> c，c 的学生 -> a。
            a.Student = sc;
            b.Student = sa;
            c.Student = sb;
            _ruleEngine.NotifySeatChange(a, b, c);
            _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                _newDeviationSums, _newWorstDeviations);
            evaluated++;
            if (CompareComponentwiseImprovement(_newViolations, _newDeviationSums, _newWorstDeviations,
                    _curViolations, _curDeviationSums, _curWorstDeviations) < 0)
            {
                AcceptPolishMove(ref bestAssignment);
                return true;
            }
            a.Student = sa;
            b.Student = sb;
            c.Student = sc;
            _ruleEngine.NotifySeatChange(a, b, c);
            return false;
        }

        private void AcceptPolishMove(ref StudentSeatPair[] bestAssignment)
        {
            Array.Copy(_newPenalties, _curPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_newViolations, _curViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_newDeviationSums, _curDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_newWorstDeviations, _curWorstDeviations, RuleEngine.PriorityLevelCount);
            if (CompareExactScore(_curViolations, _curDeviationSums, _curWorstDeviations,
                    _bestViolations, _bestDeviationSums, _bestWorstDeviations) < 0)
            {
                Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
                Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
                Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
                Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
                bestAssignment = SaveAssignment();
            }
        }

        private static int CompareExactScore(int[] leftViolations, double[] leftDeviationSums,
            double[] leftWorstDeviations, int[] rightViolations, double[] rightDeviationSums,
            double[] rightWorstDeviations)
        {
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
            {
                int comparison = CompareLevelExact(level, leftViolations, leftDeviationSums,
                    leftWorstDeviations, rightViolations, rightDeviationSums, rightWorstDeviations);
                if (comparison != 0) return comparison;
            }
            return 0;
        }

        /// <summary>
        /// 逐层逐项（未满足数、偏差和、最坏偏差）比较：默认任一项变差即拒绝，至少一项严格改善才接受。
        /// 逐层口径补刀模式下改用评分同款层内比较（含 0.001 容差），只要求每一层的官方层比较均不劣化。
        /// </summary>
        private int CompareComponentwiseImprovement(int[] leftViolations, double[] leftDeviationSums,
            double[] leftWorstDeviations, int[] rightViolations, double[] rightDeviationSums,
            double[] rightWorstDeviations)
        {
            if (_polishLayerwiseAcceptance)
            {
                bool layerBetter = false;
                for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
                {
                    int comparison = CompareLevel(level, leftViolations, leftDeviationSums,
                        leftWorstDeviations, rightViolations, rightDeviationSums, rightWorstDeviations);
                    if (comparison > 0) return 1;
                    if (comparison < 0) layerBetter = true;
                }
                return layerBetter ? -1 : 0;
            }
            bool anyBetter = false;
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
            {
                if (leftViolations[level] > rightViolations[level]) return 1;
                if (leftViolations[level] < rightViolations[level]) anyBetter = true;
                int sumComparison = CompareExactValue(leftDeviationSums[level], rightDeviationSums[level]);
                if (sumComparison > 0) return 1;
                if (sumComparison < 0) anyBetter = true;
                int worstComparison = CompareExactValue(leftWorstDeviations[level], rightWorstDeviations[level]);
                if (worstComparison > 0) return 1;
                if (worstComparison < 0) anyBetter = true;
            }
            return anyBetter ? -1 : 0;
        }

        private bool TryImproveByRotation(Stopwatch sw, CancellationToken token,
            List<Seat> sources, List<Seat> movable, Dictionary<Seat, int> movableIndex,
            int sourceLimit, long deadline, double[] bestPenalties, int[] bestViolations,
            double[] bestDeviationSums, double[] bestWorstDeviations)
        {
            if (sourceLimit <= 0 || sources.Count == 0 || movable.Count < 2) return false;
            int sourceCount = Math.Min(sources.Count, sourceLimit);
            Student[] buffer = new Student[movable.Count];
            int bestStart = -1, bestEnd = -1;
            bool foundImprovement = false;
            int evaluated = 0;

            for (int i = 0; i < sourceCount; i++)
            {
                Seat source = sources[i];
                if (!movableIndex.TryGetValue(source, out int sourceIndex)) continue;
                foreach (Seat target in movable)
                {
                    if (target == source || !movableIndex.TryGetValue(target, out int targetIndex)) continue;
                    if ((++evaluated & 7) == 0 && sw.ElapsedMilliseconds >= deadline) break;
                    if ((evaluated & 63) == 0) token.ThrowIfCancellationRequested();
                    if ((evaluated & 7) == 0) ReportProgress("修复", _repairProgressIterations, _repairProgressTemperature, sw);

                    int start = Math.Min(sourceIndex, targetIndex);
                    int end = Math.Max(sourceIndex, targetIndex);
                    if (!IsHardRotationValid(movable, start, end)) continue;
                    RotateSegment(movable, start, end, buffer);
                    NotifySegmentChange(movable, start, end);
                    _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                        _newDeviationSums, _newWorstDeviations);
                    int comparison = CompareRepairScore(_newViolations, _newDeviationSums, _newWorstDeviations,
                        bestViolations, bestDeviationSums, bestWorstDeviations);
                    RestoreSegment(movable, start, end, buffer);
                    NotifySegmentChange(movable, start, end);

                    if (comparison < 0)
                    {
                        foundImprovement = true;
                        Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                        bestStart = start;
                        bestEnd = end;
                        if (SearchRandomness > 0 && _curViolations[0] == 0 && Chance(0.5))
                        {
                            RotateSegment(movable, start, end, buffer);
                            NotifySegmentChange(movable, start, end);
                            return true;
                        }
                    }
                    else if (comparison == 0 && foundImprovement && SearchRandomness > 0 && Chance(0.5))
                    {
                        Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newDeviationSums, bestDeviationSums, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newWorstDeviations, bestWorstDeviations, RuleEngine.PriorityLevelCount);
                        bestStart = start;
                        bestEnd = end;
                    }
                }
                if (sw.ElapsedMilliseconds >= deadline) break;
            }

            if (bestStart < 0) return false;
            RotateSegment(movable, bestStart, bestEnd, buffer);
            NotifySegmentChange(movable, bestStart, bestEnd);
            return true;
        }

        private static void RotateSegment(List<Seat> seats, int start, int end, Student[] buffer)
        {
            int length = end - start + 1;
            for (int i = 0; i < length; i++) buffer[i] = seats[start + i].Student;
            for (int i = length - 1; i > 0; i--) seats[start + i].Student = buffer[i - 1];
            seats[start].Student = buffer[length - 1];
        }

        private static void RestoreSegment(List<Seat> seats, int start, int end, Student[] buffer)
        {
            for (int i = 0; i <= end - start; i++) seats[start + i].Student = buffer[i];
        }

        private void NotifySegmentChange(List<Seat> seats, int start, int end)
        {
            int length = end - start + 1;
            Seat[] changed = new Seat[length];
            for (int i = 0; i < length; i++) changed[i] = seats[start + i];
            _ruleEngine.NotifySeatChange(changed);
        }

        /// <summary>当前层级违规涉及的座位（编码 row*1000+col）；无座位级信息时返回空集。</summary>
        private HashSet<int> CollectOffenderSeats(int level)
        {
            return _ruleEngine.CollectOffenderSeatKeys(level);
        }

        private static int NextViolatedLevel(int[] violations, int startLevel)
        {
            for (int level = Math.Max(0, startLevel); level < RuleEngine.PriorityLevelCount; level++)
            {
                if (violations[level] > 0) return level;
            }
            return -1;
        }

        private static int FirstViolatedLevel(int[] violations)
        {
            return NextViolatedLevel(violations, 0);
        }

        private static bool IsPerfectObjective(int[] violations, double[] deviationSums,
            double[] worstDeviations)
        {
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
                if (violations[level] != 0 || deviationSums[level] != 0 || worstDeviations[level] != 0)
                    return false;
            return true;
        }

        private List<Seat> GetActiveSeatsCached()
        {
            return _activeSeats ??= _classroom.GetActiveSeats();
        }

        /// <summary>
        /// 返回随机空座。两遍行优先扫描避免每次调用分配 List；
        /// 没有任何空座时直接返回 null，且不消耗随机数，保持原有随机序列。
        /// </summary>
        private Seat GetRandomEmptySeat()
        {
            int emptyCount = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    Seat seat = _classroom.Seats[r, c];
                    if (seat.IsActive && seat.Student == null) emptyCount++;
                }
            }
            if (emptyCount == 0) return null;
            int target = RandomIndex(emptyCount);
            int seen = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    Seat seat = _classroom.Seats[r, c];
                    if (!seat.IsActive || seat.Student != null) continue;
                    if (seen == target) return seat;
                    seen++;
                }
            }
            return null;
        }

        private void AdmitCurrentToPareto()
        {
            if (_paretoPopulation == null) return;
            List<Seat> seats = GetActiveSeatsCached();
            _paretoPopulation.Add(CreateGenome(seats),
                CreateObjectiveVector(_curViolations, _curDeviationSums, _curWorstDeviations),
                CreateObjectiveVector(_bestViolations, _bestDeviationSums, _bestWorstDeviations));
            _paretoPeak = Math.Max(_paretoPeak, _paretoPopulation.PeakCount);
        }

        private void AdmitBestToPareto()
        {
            if (_paretoPopulation == null) return;
            List<Seat> seats = GetActiveSeatsCached();
            _paretoPopulation.Add(CreateGenome(seats),
                CreateObjectiveVector(_bestViolations, _bestDeviationSums, _bestWorstDeviations),
                CreateObjectiveVector(_bestViolations, _bestDeviationSums, _bestWorstDeviations));
            _paretoPeak = Math.Max(_paretoPeak, _paretoPopulation.PeakCount);
        }

        private int[] CreateGenome(IReadOnlyList<Seat> seats)
        {
            Dictionary<string, int> studentTokens = _studentTokenIndex;
            if (studentTokens == null)
            {
                studentTokens = new Dictionary<string, int>(_students.Count);
                for (int i = 0; i < _students.Count; i++) studentTokens[_students[i].Id] = i;
                _studentTokenIndex = studentTokens;
            }
            int[] genome = new int[seats.Count];
            int dummy = _students.Count;
            for (int i = 0; i < seats.Count; i++)
            {
                Student student = seats[i].Student;
                genome[i] = student != null && studentTokens.TryGetValue(student.Id, out int token)
                    ? token : dummy++;
            }
            return genome;
        }

        private void ApplyGenome(int[] genome)
        {
            List<Seat> seats = GetActiveSeatsCached();
            List<Seat> changed = [];
            for (int i = 0; i < seats.Count && i < genome.Length; i++)
            {
                int token = genome[i];
                Student desired = token >= 0 && token < _students.Count ? _students[token] : null;
                if (ReferenceEquals(seats[i].Student, desired)) continue;
                seats[i].Student = desired;
                changed.Add(seats[i]);
            }
            if (changed.Count > 0) _ruleEngine.NotifySeatChange(changed.ToArray());
        }

        private bool IsGenomeValid(int[] genome)
        {
            List<Seat> seats = GetActiveSeatsCached();
            if (genome == null || genome.Length != seats.Count) return false;
            bool[] seen = new bool[seats.Count];
            for (int i = 0; i < seats.Count; i++)
            {
                int token = genome[i];
                if (token < 0 || token >= seats.Count || seen[token]) return false;
                seen[token] = true;
                if (token < _students.Count && !IsHardMoveValid(_students[token], seats[i])) return false;
            }
            for (int student = 0; student < _students.Count; student++)
                if (!seen[student]) return false;
            return true;
        }

        private void UpdateGaOffenderIndices(List<Seat> activeSeats)
        {
            _gaOffenderIndices = [];
            int level = FirstViolatedLevel(_curViolations);
            if (level < 0) return;
            HashSet<int> keys = CollectOffenderSeats(level);
            for (int i = 0; i < activeSeats.Count; i++)
                if (keys.Contains(SeatKey(activeSeats[i]))) _gaOffenderIndices.Add(i);
        }

        private List<int> BuildGaTargets(Seat source, List<Seat> activeSeats)
        {
            List<int> targets = [];
            HashSet<int> seen = [];
            _gaSeatIndices.TryGetValue(source, out int sourceIndex);
            void Add(Seat seat)
            {
                if (seat == null || seat == source || !seat.IsActive) return;
                if (_gaSeatIndices.TryGetValue(seat, out int index) && index != sourceIndex && seen.Add(index))
                    targets.Add(index);
            }
            foreach (Seat seat in activeSeats)
                if (seat.Row == source.Row || seat.Column == source.Column
                    || Math.Abs(seat.Row - source.Row) == 1) Add(seat);
            foreach (Seat deskmate in _classroom.GetDeskmateSeats(source)) Add(deskmate);
            foreach (int index in _gaOffenderIndices) Add(activeSeats[index]);
            foreach (Seat seat in activeSeats.Where(seat => seat.Student == null)) Add(seat);
            if (source.Student != null && _hardAllowedSeats.TryGetValue(source.Student.Id, out AllowedSeatDomain domain))
                foreach (Seat seat in activeSeats.Where(seat => domain.Contains(SeatKey(seat)))) Add(seat);
            targets.Sort((a, b) =>
            {
                int compare = activeSeats[a].Row.CompareTo(activeSeats[b].Row);
                return compare != 0 ? compare : activeSeats[a].Column.CompareTo(activeSeats[b].Column);
            });
            if (targets.Count > 32) targets.RemoveRange(32, targets.Count - 32);
            return targets;
        }

        private void RunGeneticSearch(Stopwatch sw, CancellationToken token, List<Seat> activeSeats,
            List<Seat> movable, long deadlineMs, ref StudentSeatPair[] bestAssignment, ref int iterations)
        {
            RestoreAssignment(bestAssignment);
            _ruleEngine.InvalidateCache();
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            _gaSeatIndices = [];
            for (int i = 0; i < activeSeats.Count; i++) _gaSeatIndices[activeSeats[i]] = i;
            UpdateGaOffenderIndices(activeSeats);
            List<int[]> seeds = [CreateGenome(activeSeats)];
            // 外部 Pareto 只由 GA 读取为种子；SA、修复和 LNS 不读取种群。
            if (_paretoPopulation != null)
                foreach (int[] genome in _paretoPopulation.ToGenomes()) seeds.Add(genome);

            int generations = Strength == SolveStrength.Low ? 1 : Strength == SolveStrength.High ? 4 : 3;
            long evaluations = Strength == SolveStrength.Low ? 24 : Strength == SolveStrength.High ? 64 : 48;
            int iterationBase = iterations;
            ObjectiveVector gaBestObjective = CreateObjectiveVector(_bestViolations, _bestDeviationSums, _bestWorstDeviations);
            GeneticSearchResult search = GeneticSeatingSearch.Run(
                activeSeats.Count, _students.Count, seeds,
                CreateObjectiveVector(_bestViolations, _bestDeviationSums, _bestWorstDeviations),
                genome =>
                {
                    ApplyGenome(genome);
                    _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                        _curDeviationSums, _curWorstDeviations);
                    RememberHardFeasibleAssignment();
                    ObjectiveVector objective = CreateObjectiveVector(_curViolations, _curDeviationSums, _curWorstDeviations);
                    if (objective.CompareTo(gaBestObjective) < 0)
                    {
                        gaBestObjective = objective;
                        UpdateGaOffenderIndices(activeSeats);
                    }
                    return objective;
                },
                IsGenomeValid,
                () => _gaOffenderIndices,
                sourceIndex => sourceIndex >= 0 && sourceIndex < activeSeats.Count
                    ? BuildGaTargets(activeSeats[sourceIndex], activeSeats) : [],
                SearchRandomness, new Random(unchecked(_seed + 104729)), generations, evaluations,
                () => sw.ElapsedMilliseconds < deadlineMs,
                (stage, generation, size) =>
                {
                    _gaGenerations = generation;
                    _paretoPeak = Math.Max(_paretoPeak, size);
                    ReportProgress(stage, iterationBase + generation, _initialTemperature, sw, false,
                        "第 " + generation + " 代 · Pareto " + size);
                }, token);

            _gaGenerations = search.Generations;
            _gaEvaluations = search.Evaluations;
            _gaImprovements = search.Improvements;
            _paretoPeak = Math.Max(_paretoPeak, search.ParetoPeak);
            if (search.BestGenome != null)
            {
                ApplyGenome(search.BestGenome);
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                CaptureCurrentIfBetter(ref bestAssignment);
            }
            else
            {
                RestoreAssignment(bestAssignment);
                _ruleEngine.InvalidateCache();
            }
            // Pareto 以“当前物理布局 + 目标向量”成对记录；收尾统一恢复到 bestAssignment 并重算目标，
            // 避免 GA 最佳基因组与 best 比较容差/平局不一致时写入错配条目。
            RestoreAssignment(bestAssignment);
            _ruleEngine.InvalidateCache();
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            Array.Copy(_curPenalties, _bestPenalties, RuleEngine.PriorityLevelCount);
            Array.Copy(_curViolations, _bestViolations, RuleEngine.PriorityLevelCount);
            Array.Copy(_curDeviationSums, _bestDeviationSums, RuleEngine.PriorityLevelCount);
            Array.Copy(_curWorstDeviations, _bestWorstDeviations, RuleEngine.PriorityLevelCount);
            RememberHardFeasibleAssignment();
            if (_bestViolations[0] == 0) _hardFeasibleAssignment = bestAssignment;
            AdmitBestToPareto();
        }

        private void RunLargeNeighborhoodSearch(Stopwatch sw, CancellationToken token,
            List<Seat> movable, long deadlineMs, int maxAttempts, ref StudentSeatPair[] bestAssignment,
            ref int iterations, ref int restartCount)
        {
            // 两个 ref 参数保留旧反射入口的“尝试计数”语义；Solve 用独立局部变量接收，
            // 因此 SeatingResult.Iterations/RestartCount 仍然只统计 SA。
            if (movable == null || movable.Count < 3
                || IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations))
                return;

            _lnsAttempts = 0;
            _lnsRebuildCompleted = 0;
            _lnsImprovements = 0;
            _lnsRepairMoves = 0;
            _lnsBacktrackSearches = 0;
            _lnsAttemptsSinceImprovement = 0;
            _lnsLevelAttempts = 0;
            _lnsTargetLevel = FirstViolatedLevel(_bestViolations);
            _lnsTargetRuleId = "";
            _lnsTargetedRuleIds.Clear();
            int attempts = 0;
            while (attempts < maxAttempts && sw.ElapsedMilliseconds < deadlineMs
                && !IsPerfectObjective(_bestViolations, _bestDeviationSums, _bestWorstDeviations))
            {
                token.ThrowIfCancellationRequested();
                attempts++;
                iterations++;
                restartCount++;
                _lnsAttempts = attempts;
                _lnsLevelAttempts++;
                ReportProgress("破坏重建", _repairProgressIterations, _initialTemperature, sw, false,
                    "LNS 第 " + attempts + " 次 · 目标层 " + _lnsTargetLevel);
                if (attempts == 1)
                {
                    // 首次进入 LNS 时同步当前最佳布局与目标缓存；后续每次尝试收尾已恢复并重算，
                    // 无需在开头重复一次全量评价。
                    RestoreAssignment(bestAssignment);
                    _ruleEngine.InvalidateCache();
                    _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                        _curDeviationSums, _curWorstDeviations);
                    Array.Copy(_bestPenalties, _curPenalties, RuleEngine.PriorityLevelCount);
                    Array.Copy(_bestViolations, _curViolations, RuleEngine.PriorityLevelCount);
                    Array.Copy(_bestDeviationSums, _curDeviationSums, RuleEngine.PriorityLevelCount);
                    Array.Copy(_bestWorstDeviations, _curWorstDeviations, RuleEngine.PriorityLevelCount);
                }
                List<string> targetRules = _ruleEngine.GetViolatedRuleIds(_lnsTargetLevel);
                if (targetRules.Count == 0)
                {
                    _lnsTargetRuleId = "";
                }
                else
                {
                    string roundRobinId = targetRules[(attempts - 1) % targetRules.Count];
                    _lnsTargetRuleId = roundRobinId;
                    // 确定性模式下空座充足且 Low 层同时存在多条违规规则时，
                    // 若某条规则偏差已达到 50%，优先聚焦偏差最大者而不是轮转，集中预算突破主要残余。
                    if (SearchRandomness <= 0 && targetRules.Count > 1
                        && _lnsTargetLevel == RuleEngine.PriorityLevelCount - 1
                        && GetActiveSeatsCached().Count - _students.Count >= LnsLowFocusMinimumEmptySeats)
                    {
                        double largestDeviation = 0;
                        foreach (string ruleId in targetRules)
                        {
                            double deviation = GetRuleDeviation(ruleId);
                            if (deviation > largestDeviation + 1e-12)
                            {
                                largestDeviation = deviation;
                                _lnsTargetRuleId = ruleId;
                            }
                        }
                        if (largestDeviation < LnsMajorRuleDeviation)
                            _lnsTargetRuleId = roundRobinId;
                    }
                }
                if (!string.IsNullOrEmpty(_lnsTargetRuleId))
                    _lnsTargetedRuleIds.Add(_lnsTargetRuleId);
                bool improved = false;
                try
                {
                    improved = TryDestroyAndRebuildOnce(sw, movable, token, deadlineMs);
                    if (improved)
                    {
                        CaptureCurrentIfBetter(ref bestAssignment);
                        _lnsImprovements++;
                        _lnsAttemptsSinceImprovement = 0;
                        _lnsLevelAttempts = 0;
                        _lnsTargetLevel = FirstViolatedLevel(_bestViolations);
                        _lnsTargetRuleId = "";
                    }
                }
                catch
                {
                    RestoreAssignment(bestAssignment);
                    _ruleEngine.InvalidateCache();
                    throw;
                }
                RestoreAssignmentIncremental(bestAssignment);
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                Array.Copy(_bestPenalties, _curPenalties, RuleEngine.PriorityLevelCount);
                Array.Copy(_bestViolations, _curViolations, RuleEngine.PriorityLevelCount);
                Array.Copy(_bestDeviationSums, _curDeviationSums, RuleEngine.PriorityLevelCount);
                Array.Copy(_bestWorstDeviations, _curWorstDeviations, RuleEngine.PriorityLevelCount);
                if (!improved)
                {
                    _lnsAttemptsSinceImprovement++;
                    // 同一层完整一轮都无改善后才降层；一旦改善就重新优先最高违规层。
                    if (_lnsLevelAttempts >= LnsLevelRoundAttempts)
                    {
                        int nextViolatedLevel = NextViolatedLevel(_bestViolations, _lnsTargetLevel + 1);
                        _lnsTargetLevel = nextViolatedLevel >= 0 ? nextViolatedLevel : FirstViolatedLevel(_bestViolations);
                        _lnsLevelAttempts = 0;
                        _lnsTargetRuleId = "";
                    }
                }
            }
            _lnsTargetLevel = -1;
            _lnsTargetRuleId = "";
        }

        /// <summary>一次完整破坏—重建；只有按精确优先级严格更优才保留，否则恢复原最佳快照。</summary>
        private bool TryDestroyAndRebuildOnce(Stopwatch sw, List<Seat> movable,
            CancellationToken token, long deadlineMs)
        {
            if (movable == null || movable.Count < 3) return false;
            // 重建只移动本次被破坏的学生：若进入重建前所有学生都已落座，
            // 重建完成后完整性等价于“本次被移除的学生全部重新安置”。
            _initiallyAllSeated ??= _students.All(student => _classroom.GetStudentSeat(student) != null);
            StudentSeatPair[] original = SaveAssignment();
            int highestLevel = FirstViolatedLevel(_curViolations);
            if (highestLevel < 0) return false;
            int targetLevel = _lnsTargetLevel >= 0 ? _lnsTargetLevel : highestLevel;
            if (targetLevel < 0 || _curViolations[targetLevel] == 0) targetLevel = highestLevel;
            HashSet<int> offenders = string.IsNullOrEmpty(_lnsTargetRuleId)
                ? []
                : _ruleEngine.CollectOffenderSeatKeys(_lnsTargetRuleId);
            if (offenders.Count == 0)
                offenders = targetLevel < 0 ? [] : CollectOffenderSeats(targetLevel);
            int stagnation = Math.Min(_lnsAttemptsSinceImprovement, 24);
            int minimumCount = Math.Min(movable.Count, Math.Max(3, 3 + stagnation / 4));
            int maximumCount = Math.Min(movable.Count, Math.Max(minimumCount, 8 + stagnation / 2));
            int count = SearchRandomness <= 0
                ? Math.Min(movable.Count, Math.Max(5, 5 + stagnation / 3))
                : _random.Next(minimumCount, maximumCount + 1);
            int mode = SearchRandomness <= 0
                ? Math.Max(0, _lnsAttempts - 1) % 4
                : _random.Next(4);
            List<Seat> selected = [];
            HashSet<Seat> seen = [];
            Seat seed = SelectRuleAwareSource(movable, offenders);
            void Add(Seat seat)
            {
                if (seat != null && seen.Add(seat)) selected.Add(seat);
            }

            if (seed != null && mode == 0)
            {
                List<Seat> rowSeats = movable.Where(seat => seat.Row == seed.Row).ToList();
                Shuffle(rowSeats);
                foreach (Seat seat in rowSeats) Add(seat);
            }
            else if (seed != null && mode == 1)
            {
                List<Seat> columnSeats = movable.Where(seat => seat.Column == seed.Column).ToList();
                Shuffle(columnSeats);
                foreach (Seat seat in columnSeats) Add(seat);
            }
            else if (seed != null && mode == 2)
            {
                HashSet<Seat> seedDeskmates = new(_classroom.GetDeskmateSeats(seed));
                List<Seat> cluster = movable.Where(seat =>
                    seat.Row == seed.Row || seat.Column == seed.Column
                    || Math.Abs(seat.Row - seed.Row) + Math.Abs(seat.Column - seed.Column) <= 2
                    || seedDeskmates.Contains(seat)).ToList();
                cluster.Sort((a, b) =>
                {
                    int da = Math.Abs(a.Row - seed.Row) + Math.Abs(a.Column - seed.Column);
                    int db = Math.Abs(b.Row - seed.Row) + Math.Abs(b.Column - seed.Column);
                    int comparison = da.CompareTo(db);
                    return comparison != 0 ? comparison : SeatKey(a).CompareTo(SeatKey(b));
                });
                foreach (Seat seat in cluster) Add(seat);
            }
            else if (SearchRandomness <= 0 && _lnsTargetLevel == RuleEngine.PriorityLevelCount - 1
                && offenders.Count > 0 && GetActiveSeatsCached().Count > _students.Count
                && GetRuleDeviation(_lnsTargetRuleId) >= LnsMajorRuleDeviation)
            {
                // 确定性模式 Low 层主要规则偏差≥50% 且存在空座时，破坏邻域优先选取该规则的违规座位，
                // 而不是退化为按座位顺序前缀取样，便于覆盖分散的违规同桌/小组。
                foreach (Seat seat in movable)
                    if (offenders.Contains(SeatKey(seat))) Add(seat);
            }
            else
            {
                List<Seat> randomSeats = [.. movable];
                Shuffle(randomSeats);
                foreach (Seat seat in randomSeats) Add(seat);
            }

            int fillStart = RandomIndex(movable.Count);
            for (int attempt = 0; attempt < movable.Count * 2 && selected.Count < count; attempt++)
            {
                int index = SearchRandomness <= 0
                    ? (fillStart + attempt) % movable.Count
                    : _random.Next(movable.Count);
                Add(movable[index]);
            }
            if (selected.Count > count) selected.RemoveRange(count, selected.Count - count);

            Dictionary<Student, Seat> originalSeats = [];
            List<Student> removed = [];
            foreach (Seat seat in selected)
            {
                if (seat.Student == null) continue;
                removed.Add(seat.Student);
                originalSeats[seat.Student] = seat;
                seat.Student = null;
            }
            if (removed.Count < 3)
            {
                RestoreAssignment(original);
                _ruleEngine.InvalidateCache();
                return false;
            }
            _ruleEngine.NotifySeatChange(selected.ToArray());
            _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                _curDeviationSums, _curWorstDeviations);
            Shuffle(removed);
            // 优先安置允许域更小的学生，避免无约束学生占走受限学生的空座导致整次重建作废；
            // OrderBy 稳定，同域学生仍保留上面洗牌后的随机顺序。
            removed = removed.OrderBy(student =>
                _hardAllowedSeats.TryGetValue(student.Id, out AllowedSeatDomain studentDomain)
                    ? studentDomain.Count
                    : int.MaxValue).ToList();

            HashSet<Student> placedInRebuild = [];
            foreach (Student student in removed)
            {
                token.ThrowIfCancellationRequested();
                if (sw.ElapsedMilliseconds >= deadlineMs) break;
                List<Seat> empty = GetActiveSeatsCached().Where(seat => seat.Student == null).ToList();
                if (!_hardAllowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain)) break;
                List<Seat> candidates = empty.Where(seat => domain.Contains(SeatKey(seat))).ToList();
                if (mode <= 1 && originalSeats.TryGetValue(student, out Seat source) && Chance(0.75))
                {
                    List<Seat> local = candidates.Where(seat => mode == 0
                        ? seat.Row == source.Row
                        : seat.Column == source.Column).ToList();
                    if (local.Count > 0) candidates = local;
                }
                Shuffle(candidates);
                Seat bestSeat = null;
                double[] bestPenalties = (double[])_curPenalties.Clone();
                int[] bestViolations = (int[])_curViolations.Clone();
                double[] bestSums = (double[])_curDeviationSums.Clone();
                double[] bestWorst = (double[])_curWorstDeviations.Clone();
                int bestComparison = int.MaxValue;
                Seat probeSeat = null;
                foreach (Seat candidate in candidates)
                {
                    token.ThrowIfCancellationRequested();
                    if (sw.ElapsedMilliseconds >= deadlineMs) break;
                    if (probeSeat != null) probeSeat.Student = null;
                    candidate.Student = student;
                    if (probeSeat == null) _ruleEngine.NotifySeatChange(candidate);
                    else _ruleEngine.NotifySeatChange(probeSeat, candidate);
                    _ruleEngine.FastEvaluateByPriority(_newPenalties, _newViolations,
                        _newDeviationSums, _newWorstDeviations);
                    int comparison = CompareScoreWithSoftTiebreak(_newViolations, _newDeviationSums, _newWorstDeviations,
                        _curViolations, _curDeviationSums, _curWorstDeviations);
                    if (comparison < bestComparison || (comparison == 0 && Chance(0.12)))
                    {
                        bestComparison = comparison;
                        bestSeat = candidate;
                        Array.Copy(_newPenalties, bestPenalties, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newViolations, bestViolations, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newDeviationSums, bestSums, RuleEngine.PriorityLevelCount);
                        Array.Copy(_newWorstDeviations, bestWorst, RuleEngine.PriorityLevelCount);
                    }
                    probeSeat = candidate;
                }
                if (bestSeat == null)
                {
                    if (probeSeat != null)
                    {
                        probeSeat.Student = null;
                        _ruleEngine.NotifySeatChange(probeSeat);
                    }
                    if (sw.ElapsedMilliseconds >= deadlineMs) break;
                    // 轻量回溯：当前学生没有直接空座时，沿“已安置的本次被破坏学生”
                    // 寻找一条到空座的换位链（BFS 增广路），做少量交换修复而不是整次放弃。
                    _lnsBacktrackSearches++;
                    if (!TryRelocateForUnplaced(student, placedInRebuild, sw, token, deadlineMs,
                            out List<(Student Student, Seat From, Seat To)> relocations))
                        break;
                    HashSet<Seat> changedSeats = [];
                    foreach ((Student mover, Seat from, Seat to) in relocations)
                    {
                        if (from != null)
                        {
                            from.Student = null;
                            changedSeats.Add(from);
                        }
                        to.Student = mover;
                        changedSeats.Add(to);
                    }
                    _ruleEngine.NotifySeatChange(changedSeats.ToArray());
                    _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                        _curDeviationSums, _curWorstDeviations);
                    _lnsRepairMoves += relocations.Count;
                    placedInRebuild.Add(student);
                    continue;
                }
                if (probeSeat != bestSeat)
                {
                    probeSeat.Student = null;
                    bestSeat.Student = student;
                    _ruleEngine.NotifySeatChange(probeSeat, bestSeat);
                }
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                Array.Copy(bestPenalties, _curPenalties, RuleEngine.PriorityLevelCount);
                Array.Copy(bestViolations, _curViolations, RuleEngine.PriorityLevelCount);
                Array.Copy(bestSums, _curDeviationSums, RuleEngine.PriorityLevelCount);
                Array.Copy(bestWorst, _curWorstDeviations, RuleEngine.PriorityLevelCount);
                placedInRebuild.Add(student);
            }

            token.ThrowIfCancellationRequested();
            bool complete = _initiallyAllSeated == true && placedInRebuild.Count == removed.Count;
            if (complete) _lnsRebuildCompleted++;
            if (!complete || sw.ElapsedMilliseconds >= deadlineMs)
            {
                // 增量恢复原布局并同步缓存；调用方随后只做一次增量最佳状态同步，避免重复全量评价。
                RestoreAssignmentIncremental(original);
                return false;
            }
            // 重建循环每次落座都已通过 NotifySeatChange 增量更新缓存并把结果写入 _cur，
            // 这里直接使用当前增量结果与 _best 比较，无需再整表失效重算。
            int finalComparison = CompareScoreWithSoftTiebreak(_curViolations, _curDeviationSums, _curWorstDeviations,
                _bestViolations, _bestDeviationSums, _bestWorstDeviations);
            if (finalComparison < 0) return true;
            RestoreAssignmentIncremental(original);
            return false;
        }

        /// <summary>
        /// LNS 重建的轻量回溯：为无处可放的 root 在“本次被破坏且已重新安置”的学生中
        /// 搜索一条换位链，链尾落到一个空座上。只移动本次重建涉及的学生，保证固定座位不被破坏。
        /// </summary>
        private bool TryRelocateForUnplaced(Student root, HashSet<Student> placedInRebuild,
            Stopwatch sw, CancellationToken token, long deadlineMs,
            out List<(Student Student, Seat From, Seat To)> moves)
        {
            moves = [];
            if (root == null || placedInRebuild == null || placedInRebuild.Count == 0) return false;
            if (!_hardAllowedSeats.TryGetValue(root.Id, out AllowedSeatDomain rootDomain)) return false;
            List<Seat> activeSeats = GetActiveSeatsCached();
            Queue<Student> queue = new();
            queue.Enqueue(root);
            HashSet<Student> visited = [root];
            Dictionary<Student, Student> parent = [];
            Dictionary<Student, Seat> viaSeat = [];
            Student found = null;
            Seat foundEmpty = null;

            while (queue.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                if (sw.ElapsedMilliseconds >= deadlineMs) return false;
                Student current = queue.Dequeue();
                if (!_hardAllowedSeats.TryGetValue(current.Id, out AllowedSeatDomain domain)) continue;
                foreach (Seat seat in activeSeats)
                {
                    if (!domain.Contains(SeatKey(seat))) continue;
                    if (seat.Student == null)
                    {
                        found = current;
                        foundEmpty = seat;
                        break;
                    }
                    Student occupant = seat.Student;
                    if (!placedInRebuild.Contains(occupant)) continue;
                    if (!visited.Add(occupant)) continue;
                    parent[occupant] = current;
                    viaSeat[occupant] = seat;
                    queue.Enqueue(occupant);
                }
                if (found != null) break;
            }
            if (found == null || foundEmpty == null) return false;

            Student mover = found;
            Seat target = foundEmpty;
            while (true)
            {
                Seat from = viaSeat.TryGetValue(mover, out Seat occupiedSeat) ? occupiedSeat : null;
                moves.Add((mover, from, target));
                if (!parent.TryGetValue(mover, out Student upper)) break;
                target = from;
                mover = upper;
            }
            return moves.Count > 0;
        }

        private void Shuffle<T>(IList<T> items)
        {
            if (SearchRandomness <= 0) return;
            for (int i = items.Count - 1; i > 0; i--)
            {
                int j = _random.Next(i + 1);
                (items[i], items[j]) = (items[j], items[i]);
            }
        }

        private void GreedyInitialization()
        {
            if (!TryInitializeHardFeasible(out string diagnostic, CancellationToken.None))
            {
                _hardMatchingDiagnostic = diagnostic;
                _classroom.ClearAllAssignments();
                _ruleEngine.InvalidateCache();
                LegacyGreedyInitialization();
            }
        }

        /// <summary>
        /// 先锁定单元素允许域，再以增广路为其余学生共同匹配全部有效座位（包括最终留空的座位）。
        /// 匹配失败时返回具体学生、允许域和本次增广可达冲突，不把它伪装成“全局无解”。
        /// </summary>
        private bool TryInitializeHardFeasible(out string diagnostic, CancellationToken token = default)
        {
            diagnostic = "";
            _hardMatchingDiagnostic = "";
            _classroom.ClearAllAssignments();
            CollectRowConstraintTargets(out _, out _, out Dictionary<string, AllowedSeatDomain> allowedSeats, token);
            _hardAllowedSeats = allowedSeats;
            List<SeatingRule> sortRules = CollectActiveSortRules();
            Dictionary<string, double> tieBreak = [];
            foreach (Student student in _students)
                tieBreak[student.Id] = SearchRandomness <= 0 ? StableTie(student.Id) : _random.NextDouble();

            int CompareStudents(Student a, Student b)
            {
                int aCount = allowedSeats.TryGetValue(a.Id, out AllowedSeatDomain ad) ? ad.Count : 0;
                int bCount = allowedSeats.TryGetValue(b.Id, out AllowedSeatDomain bd) ? bd.Count : 0;
                int comparison = aCount.CompareTo(bCount);
                if (comparison != 0) return comparison;
                comparison = CompareBySortRules(a, b, sortRules);
                if (comparison != 0) return comparison;
                if (sortRules.Count == 0)
                {
                    double va = double.IsNaN(a.Vision) ? 99 : a.Vision;
                    double vb = double.IsNaN(b.Vision) ? 99 : b.Vision;
                    comparison = va.CompareTo(vb);
                    if (comparison != 0) return comparison;
                }
                comparison = tieBreak[a.Id].CompareTo(tieBreak[b.Id]);
                return comparison != 0 ? comparison : string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            }

            List<Student> remaining = [.. _students];
            remaining.Sort(CompareStudents);
            List<Seat> activeSeats = GetActiveSeatsCached();
            Dictionary<Seat, Student> owner = [];
            Dictionary<Student, Seat> assigned = [];
            int processed = 0;
            foreach (Student student in remaining)
            {
                if ((++processed & 63) == 0) token.ThrowIfCancellationRequested();
                AllowedSeatDomain domain = allowedSeats[student.Id];
                if (domain.Count == 0)
                {
                    diagnostic = "Hard允许座位增广匹配失败：" + student.Name + " 的允许座位为空（固定/范围/禁止约束相交为空）。";
                    return false;
                }
                if (domain.Count != 1) continue;
                Seat only = SeatByKey(domain.First());
                if (only == null || !only.IsActive || owner.ContainsKey(only))
                {
                    diagnostic = "Hard允许座位增广匹配失败：" + student.Name + " 只能坐第"
                        + (only?.Row + 1) + "排第" + (only?.Column + 1) + "列，但该允许座位不可用或被另一名学生占用。";
                    return false;
                }
                only.Student = student;
                owner[only] = student;
                assigned[student] = only;
            }
            remaining.RemoveAll(student => assigned.ContainsKey(student));

            // 无域限制学生按原排序偏好填剩余座位；只有真实受限学生需要参与增广路。
            // 一次线性划分替代 List.FindAll + RemoveAll(Contains) 的 O(N²) 扫描。
            List<Student> flexible = new(remaining.Count);
            List<Student> constrained = [];
            foreach (Student student in remaining)
            {
                if (allowedSeats[student.Id].Count == activeSeats.Count) flexible.Add(student);
                else constrained.Add(student);
            }
            remaining = constrained;

            HashSet<Student> visitedStudents = [];
            HashSet<Seat> reachableSeats = [];
            // 大规模非确定性实例优先“空座直达”增广：先在允许域内找空座，只有无处直达时才沿增广路换位。
            // 小规模确定性实例保留原增广顺序，确保固定基准与确定性诊断的初始布局不变。
            bool fastMatching = !IsDeterministicInstance(_students.Count, _rules.Count);
            int augmentVisited = 0;
            bool Augment(Student student, HashSet<Student> visited, HashSet<Seat> reachable)
            {
                if ((++augmentVisited & 255) == 0) token.ThrowIfCancellationRequested();
                if (!visited.Add(student)) return false;
                AllowedSeatDomain domain = allowedSeats[student.Id];
                if (fastMatching)
                {
                    // AllowedSeatDomain 按有效座位行优先顺序枚举（activeKeys 来自 Classroom.GetActiveSeats），
                    // 与原 OrderBy(Row).ThenBy(Column) 顺序一致。
                    foreach (int key in domain)
                    {
                        Seat seat = SeatByKey(key);
                        if (seat == null || !seat.IsActive) continue;
                        reachable.Add(seat);
                        if (!owner.ContainsKey(seat))
                        {
                            owner[seat] = student;
                            assigned[student] = seat;
                            return true;
                        }
                    }
                    foreach (int key in domain)
                    {
                        Seat seat = SeatByKey(key);
                        if (seat == null || !seat.IsActive) continue;
                        reachable.Add(seat);
                        if (!owner.TryGetValue(seat, out Student previous)) continue;
                        if (Augment(previous, visited, reachable))
                        {
                            owner[seat] = student;
                            assigned[student] = seat;
                            return true;
                        }
                    }
                    return false;
                }
                List<Seat> options = domain
                    .Select(SeatByKey)
                    .Where(seat => seat != null && seat.IsActive)
                    .OrderBy(seat => seat.Row)
                    .ThenBy(seat => seat.Column)
                    .ToList();
                foreach (Seat seat in options)
                {
                    reachable.Add(seat);
                    if (!owner.TryGetValue(seat, out Student previous))
                    {
                        owner[seat] = student;
                        assigned[student] = seat;
                        return true;
                    }
                    if (Augment(previous, visited, reachable))
                    {
                        owner[seat] = student;
                        assigned[student] = seat;
                        return true;
                    }
                }
                return false;
            }

            foreach (Student student in remaining)
            {
                token.ThrowIfCancellationRequested();
                visitedStudents.Clear();
                reachableSeats.Clear();
                if (Augment(student, visitedStudents, reachableSeats)) continue;
                string allowed = string.Join("、", allowedSeats[student.Id].Take(8).Select(key =>
                {
                    Seat seat = SeatByKey(key);
                    return seat == null ? "无效座位" : "第" + (seat.Row + 1) + "排第" + (seat.Column + 1) + "列";
                }));
                string conflict = string.Join("、", visitedStudents.Select(s => s.Name));
                diagnostic = "Hard允许座位增广匹配失败：" + student.Name + "；允许座位：" + allowed
                    + "；本次增广可达冲突学生：" + conflict + "。请检查固定座位、范围或禁止约束是否互相冲突。";
                return false;
            }

            List<Seat> freeSeats = activeSeats.Where(seat => !owner.ContainsKey(seat))
                .OrderBy(seat => seat.Row).ThenBy(seat => seat.Column).ToList();
            int freeIndex = 0;
            foreach (Student student in flexible)
            {
                if (freeIndex >= freeSeats.Count)
                {
                    diagnostic = "Hard允许座位增广匹配失败：匹配受限学生后没有足够空座分配给 " + student.Name + "。";
                    return false;
                }
                Seat seat = freeSeats[freeIndex++];
                seat.Student = student;
                owner[seat] = student;
                assigned[student] = seat;
            }

            foreach (KeyValuePair<Student, Seat> pair in assigned) pair.Value.Student = pair.Key;
            if (HasStandaloneRule(RuleType.GenderMix) && _classroom.HasDeskmates)
            {
                HashSet<string> placeableIds = [.. _students.Select(s => s.Id)];
                BalanceDeskmatesWithinRows(placeableIds, allowedSeats);
            }
            return true;
        }

        private void AssignAllStudentsForDiagnostics()
        {
            _classroom.ClearAllAssignments();
            _ruleEngine.InvalidateCache();
            LegacyGreedyInitialization();
            List<Seat> empty = GetActiveSeatsCached().Where(seat => seat.Student == null).ToList();
            foreach (Student student in _students)
            {
                if (_classroom.GetStudentSeat(student) != null) continue;
                if (empty.Count == 0) break;
                empty[0].Student = student;
                empty.RemoveAt(0);
            }
        }

        /// <summary>
        /// 启发式初始化：v0.2.2 增强版
        /// 阶段 1：Hard 必经路径上的固定位置
        /// 阶段 2：Hard 必经路径上的前后排/座位范围允许集合
        /// 阶段 3：按"视力差 → 身高矮 → 班干部 → 成绩分层"排序从前排往后排落座
        /// 阶段 4：在落座时尽力满足简单性别平衡
        /// 这样初始解就已经满足了硬约束和大部分软约束，求解器不需要从"几乎随机"的起点开始爬山。
        /// </summary>
        private void LegacyGreedyInitialization()
        {
            List<Seat> availableSeats = [.. GetActiveSeatsCached()];
            List<Student> unassigned = [.. _students];

            // === 阶段 1：固定位置 ===
            foreach (SeatingRule rule in CollectFixedPositionRules())
            {
                if (rule.StudentIds == null || rule.StudentIds.Count == 0) continue;

                int row = rule.TargetRow;
                int col = rule.TargetColumn;

                if (row < 0 || row >= _classroom.Rows || col < 0 || col >= _classroom.Columns) continue;
                Seat seat = _classroom.Seats[row, col];
                if (!seat.IsActive) continue;

                foreach (string id in rule.StudentIds)
                {
                    Student target = null;
                    foreach (Student s in unassigned)
                    {
                        if (s.Id == id) { target = s; break; }
                    }
                    if (target == null) continue;
                    if (seat.Student == null)
                    {
                        seat.Student = target;
                        unassigned.Remove(target);
                        availableSeats.Remove(seat);
                    }
                }
            }

            // === 阶段 2：硬性前后排约束 ===
            CollectRowConstraintTargets(out List<Student> mustFront, out List<Student> mustBack,
                out Dictionary<string, AllowedSeatDomain> allowedSeats);

            // 排序键按规则优先级排列（高优先级先比较），而不是固定“先视力后身高”。
            List<SeatingRule> sortRules = CollectActiveSortRules();

            // 先给"必须在前 N 排"的学生分配前 N 排的空位
            if (mustFront.Count > 0)
            {
                List<Seat> frontSeats = availableSeats
                    .OrderBy(s => s.Row * 100 + s.Column)
                    .ToList();
                mustFront.Sort((Student a, Student b) =>
                {
                    int cmp = CompareBySortRules(a, b, sortRules);
                    if (cmp != 0) return cmp;
                    // 没有排序规则时，仍把视力较差的学生放在最前面。
                    if (sortRules.Count == 0)
                    {
                        double va = double.IsNaN(a.Vision) ? 99 : a.Vision;
                        double vb = double.IsNaN(b.Vision) ? 99 : b.Vision;
                        cmp = va.CompareTo(vb);
                        if (cmp != 0) return cmp;
                    }
                    return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
                });
                AssignByPriority(mustFront, frontSeats, unassigned, availableSeats, allowedSeats);
            }

            if (mustBack.Count > 0)
            {
                List<Seat> backSeats = availableSeats
                    .OrderBy(s => s.Row * 100 + s.Column)
                    .ToList();
                AssignByPriority(mustBack, backSeats, unassigned, availableSeats, allowedSeats);
            }

            // === 阶段 3：排序 ===
            bool hasLeaderRule = HasStandaloneRule(RuleType.LeaderPosition);
            bool hasGradeRule = HasStandaloneRule(RuleType.GradeStratification);

            // 同等条件下随机打散，避免所有规则都已满足时每次都输出完全相同的座次。
            Dictionary<string, double> tieBreak = [];
            foreach (Student s in unassigned)
                tieBreak[s.Id] = SearchRandomness <= 0 ? StableTie(s.Id) : _random.NextDouble();
            unassigned.Sort((Student a, Student b) =>
            {
                allowedSeats.TryGetValue(a.Id, out AllowedSeatDomain aDomain);
                allowedSeats.TryGetValue(b.Id, out AllowedSeatDomain bDomain);
                int aCount = aDomain?.Count ?? 0;
                int bCount = bDomain?.Count ?? 0;
                if (aCount != bCount) return aCount.CompareTo(bCount);

                int cmpSort = CompareBySortRules(a, b, sortRules);
                if (cmpSort != 0) return cmpSort;

                if (hasLeaderRule)
                {
                    if (a.IsLeader && !b.IsLeader) return -1;
                    if (!a.IsLeader && b.IsLeader) return 1;
                }
                if (hasGradeRule)
                {
                    double ga = a.Grade < 0 ? 0 : a.Grade;
                    double gb = b.Grade < 0 ? 0 : b.Grade;
                    // 成绩分层：假设成绩好的在前
                    int cmpGrade = gb.CompareTo(ga);
                    if (cmpGrade != 0) return cmpGrade;
                }
                int byTie = tieBreak[a.Id].CompareTo(tieBreak[b.Id]);
                if (byTie != 0) return byTie;
                return string.Compare(a.Name, b.Name, StringComparison.Ordinal);
            });

            // === 阶段 4：逐排落座（保持阶段 3 的排序），再在行内做性别同桌配对 ===
            // 旧实现按“每排最佳同桌性别”逐人找座，会把视力/身高排序打乱；
            // 这里先按排序顺序填满每一排，再只在同一排内互换，排序口径不被破坏。
            bool hasGenderMix = HasStandaloneRule(RuleType.GenderMix);
            availableSeats.Sort((Seat a, Seat b) =>
            {
                if (a.Row != b.Row) return a.Row.CompareTo(b.Row);
                return a.Column.CompareTo(b.Column);
            });

            AssignRowMajor(unassigned, availableSeats, allowedSeats);
            if (hasGenderMix && _classroom.HasDeskmates)
            {
                HashSet<string> placeableIds = [];
                foreach (Student s in unassigned) placeableIds.Add(s.Id);
                BalanceDeskmatesWithinRows(placeableIds, allowedSeats);
            }
        }

        /// <summary>
        /// 收集 Hard 必经路径上的前后排/座位范围约束，并形成每名学生的允许座位集合。
        /// </summary>
        private void CollectRowConstraintTargets(
            out List<Student> mustFront, out List<Student> mustBack,
            out Dictionary<string, AllowedSeatDomain> allowedSeats,
            CancellationToken token = default)
        {
            mustFront = [];
            mustBack = [];
            Dictionary<string, AllowedSeatDomain> domains = [];
            HashSet<string> frontIds = [];
            HashSet<string> backIds = [];
            List<Seat> activeSeats = GetActiveSeatsCached();
            AllowedSeatDomain fullDomain = AllowedSeatDomain.CreateFull(activeSeats,
                _classroom.Rows, _classroom.Columns);
            foreach (Student student in _students)
                domains[student.Id] = fullDomain;

            void Restrict(SeatingRule rule, Func<Seat, bool> isAllowed)
            {
                List<Student> targets = GetRuleStudents(rule);
                if (targets.Count == 0) return;
                bool anyTarget = false;
                foreach (Student student in targets)
                {
                    if (domains.ContainsKey(student.Id))
                    {
                        anyTarget = true;
                        break;
                    }
                }
                if (!anyTarget) return;
                ulong[] mask = new ulong[fullDomain.WordCount];
                int columns = _classroom.Columns;
                foreach (Seat seat in activeSeats)
                {
                    if (!isAllowed(seat)) continue;
                    int bit = seat.Row * columns + seat.Column;
                    mask[bit >> 6] |= 1UL << (bit & 63);
                }
                Dictionary<AllowedSeatDomain, AllowedSeatDomain> intersections = [];
                int processedTargets = 0;
                foreach (Student student in targets)
                {
                    if ((++processedTargets & 255) == 0) token.ThrowIfCancellationRequested();
                    if (!domains.TryGetValue(student.Id, out AllowedSeatDomain domain)) continue;
                    if (!intersections.TryGetValue(domain, out AllowedSeatDomain restricted))
                    {
                        restricted = domain.Intersect(mask);
                        intersections[domain] = restricted;
                    }
                    domains[student.Id] = restricted;
                }
            }

            foreach (SeatingRule rule in _ruleEngine.CollectMandatoryHardRules())
            {
                token.ThrowIfCancellationRequested();
                // ByArea 的作用对象随当前座位变化，不能冻结成静态 Hard 允许域。
                if (rule.StudentSelector == StudentSelectorType.ByArea) continue;
                RuleType type = rule.GetEffectiveType();
                if (type == RuleType.MustBeFrontRow)
                {
                    foreach (Student student in GetRuleStudents(rule))
                        if (frontIds.Add(student.Id)) mustFront.Add(student);
                    int n = Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                    Restrict(rule, seat => seat.Row < n);
                }
                else if (type == RuleType.MustBeBackRow)
                {
                    foreach (Student student in GetRuleStudents(rule))
                        if (backIds.Add(student.Id)) mustBack.Add(student);
                    int n = Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                    Restrict(rule, seat => seat.Row >= _classroom.Rows - n);
                }
                else if (type == RuleType.NotInFrontRows)
                {
                    int n = Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                    Restrict(rule, seat => seat.Row >= n);
                }
                else if (type == RuleType.NotInBackRows)
                {
                    int n = Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                    Restrict(rule, seat => seat.Row < _classroom.Rows - n);
                }
                else if (type == RuleType.MustInSeatRange || type == RuleType.NotInSeatRange)
                {
                    bool forbidden = type == RuleType.NotInSeatRange;
                    Restrict(rule, seat =>
                    {
                        bool inRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                            seat.Row, seat.Column, _classroom.Rows, _classroom.Columns);
                        return forbidden ? !inRange : inRange;
                    });
                }
                else if (type == RuleType.Custom
                    && rule.StudentSelector == StudentSelectorType.ByCustom
                    && !string.IsNullOrWhiteSpace(rule.StudentSelectorValue))
                {
                    bool forbidden = rule.Polarity == RulePolarity.Negative;
                    Restrict(rule, seat =>
                    {
                        bool inRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                            seat.Row, seat.Column, _classroom.Rows, _classroom.Columns);
                        return forbidden ? !inRange : inRange;
                    });
                }
                else if (type == RuleType.NotFixedPosition
                    || (type == RuleType.FixedPosition
                        && rule.StudentIds != null && rule.StudentIds.Count > 0))
                {
                    int row = rule.TargetRow;
                    int col = rule.TargetColumn;
                    bool valid = row >= 0 && row < _classroom.Rows && col >= 0 && col < _classroom.Columns;
                    bool forbidden = type == RuleType.NotFixedPosition;
                    Restrict(rule, seat => valid && (forbidden
                        ? seat.Row != row || seat.Column != col
                        : seat.Row == row && seat.Column == col));
                }
            }
            allowedSeats = domains;
        }

        /// <summary>
        /// 精简的硬约束允许座位域：以座位网格位图存储，全校共享一份“全允许”实例，
        /// 受限学生按规则掩码相交复制。枚举顺序保持有效座位行优先顺序，与原 HashSet
        /// 插入顺序一致，确保搜索与随机抽取顺序不变。
        /// </summary>
        internal sealed class AllowedSeatDomain : IEnumerable<int>
        {
            private readonly int[] _activeKeys;
            private readonly int _rows;
            private readonly int _columns;
            private readonly ulong[] _bits;

            public int Count { get; }
            public int WordCount => _bits.Length;

            private AllowedSeatDomain(int[] activeKeys, int rows, int columns, ulong[] bits, int count)
            {
                _activeKeys = activeKeys;
                _rows = rows;
                _columns = columns;
                _bits = bits;
                Count = count;
            }

            public static AllowedSeatDomain CreateFull(List<Seat> activeSeats, int rows, int columns)
            {
                int[] keys = new int[activeSeats.Count];
                ulong[] bits = new ulong[(rows * columns + 63) / 64];
                for (int i = 0; i < activeSeats.Count; i++)
                {
                    Seat seat = activeSeats[i];
                    keys[i] = seat.Row * 1000 + seat.Column;
                    int bit = seat.Row * columns + seat.Column;
                    bits[bit >> 6] |= 1UL << (bit & 63);
                }
                return new AllowedSeatDomain(keys, rows, columns, bits, keys.Length);
            }

            public AllowedSeatDomain Intersect(ulong[] mask)
            {
                ulong[] bits = new ulong[_bits.Length];
                int count = 0;
                bool same = true;
                for (int i = 0; i < bits.Length; i++)
                {
                    ulong word = _bits[i] & mask[i];
                    bits[i] = word;
                    if (word != _bits[i]) same = false;
                    count += BitOperations.PopCount(word);
                }
                if (same) return this;
                return new AllowedSeatDomain(_activeKeys, _rows, _columns, bits, count);
            }

            public bool Contains(int key)
            {
                int row = key / 1000;
                int col = key % 1000;
                if (row < 0 || row >= _rows || col < 0 || col >= _columns) return false;
                int bit = row * _columns + col;
                return (_bits[bit >> 6] & (1UL << (bit & 63))) != 0;
            }

            public IEnumerator<int> GetEnumerator()
            {
                for (int i = 0; i < _activeKeys.Length; i++)
                {
                    if (Contains(_activeKeys[i])) yield return _activeKeys[i];
                }
            }

            IEnumerator IEnumerable.GetEnumerator()
            {
                return GetEnumerator();
            }
        }

        private static int SeatKey(Seat seat)
        {
            return seat.Row * 1000 + seat.Column;
        }

        private Seat SeatByKey(int key)
        {
            int row = key / 1000;
            int col = key % 1000;
            return row >= 0 && row < _classroom.Rows && col >= 0 && col < _classroom.Columns
                ? _classroom.Seats[row, col]
                : null;
        }

        private Dictionary<string, Student> GetStudentLookup()
        {
            if (_studentLookup != null) return _studentLookup;
            Dictionary<string, Student> lookup = new(_students.Count, StringComparer.Ordinal);
            foreach (Student student in _students)
            {
                if (student != null && !string.IsNullOrEmpty(student.Id))
                    lookup.TryAdd(student.Id, student);
            }
            _studentLookup = lookup;
            return lookup;
        }

        private List<Student> GetRuleStudents(SeatingRule rule)
        {
            List<Student> list = [];
            // 动态区域选择器只用于精确评价，不生成静态允许域。
            if (rule.StudentSelector == StudentSelectorType.ByArea) return list;
            RuleType type = rule.GetEffectiveType();
            bool hasIds = rule.StudentIds != null && rule.StudentIds.Count > 0;
            // 固定座位按显式名单；禁止座位仅在“指定学生”或旧版“所有学生+名单”时按名单，
            // “所有学生排除…”的名单是排除项，不能限制被排除的学生。
            // 两人/多人关系与引擎 GetPairSeats 同口径：旧版“所有学生+至少 2 个名单”按显式名单取人。
            bool pairExplicitIds = rule.StudentSelector == StudentSelectorType.All
                && rule.StudentIds != null && rule.StudentIds.Count >= 2
                && RuleCatalog.Get(type)?.Subject == RuleSubjectKind.StudentPair;
            bool explicitIds = hasIds && (type == RuleType.FixedPosition
                || pairExplicitIds
                || rule.StudentSelector == StudentSelectorType.Individual
                || (type == RuleType.NotFixedPosition && rule.StudentSelector == StudentSelectorType.All));
            if (explicitIds)
            {
                HashSet<string> seenIds = new(StringComparer.Ordinal);
                if (rule.StudentIds.Count > 8)
                {
                    Dictionary<string, Student> lookup = GetStudentLookup();
                    foreach (string id in rule.StudentIds)
                    {
                        if (string.IsNullOrEmpty(id) || !seenIds.Add(id)) continue;
                        if (lookup.TryGetValue(id, out Student match)) list.Add(match);
                    }
                    return list;
                }
                foreach (string id in rule.StudentIds)
                {
                    if (string.IsNullOrEmpty(id) || !seenIds.Add(id)) continue;
                    foreach (Student s in _students)
                        if (s != null && s.Id == id) { list.Add(s); break; }
                }
                return list;
            }
            foreach (Student s in _students)
                if (rule.IsStudentMatch(s)) list.Add(s);
            return list;
        }

        private int FindRowConstraintN(RuleType type)
        {
            foreach (SeatingRule rule in _ruleEngine.CollectMandatoryHardRules())
            {
                if (rule.GetEffectiveType() == type)
                {
                    int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
                    return n > 0 ? n : 1;
                }
            }
            return 1;
        }

        /// <summary>初始化用的“必须在前 N 排”范围：只统计 Hard 必经规则，并取较大值。</summary>
        private int FindFrontRowsN()
        {
            int n = 0;
            foreach (SeatingRule rule in _ruleEngine.CollectMandatoryHardRules())
            {
                RuleType type = rule.GetEffectiveType();
                if (type == RuleType.MustBeFrontRow)
                {
                    int v = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
                    if (v > n) n = v;
                }
                else if (type == RuleType.MustInSeatRange && rule.SeatRange == SeatRangeType.FrontRows
                    && RuleInput.TryParseInt(rule.SeatRangeValue, out int v2) && v2 > n)
                {
                    n = v2;
                }
            }
            return n > 0 ? n : 1;
        }

        /// <summary>初始化用的“必须在后 N 排”范围：只统计 Hard 必经规则。</summary>
        private int FindBackRowsN()
        {
            int n = 0;
            foreach (SeatingRule rule in _ruleEngine.CollectMandatoryHardRules())
            {
                RuleType type = rule.GetEffectiveType();
                if (type == RuleType.MustBeBackRow)
                {
                    int v = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
                    if (v > n) n = v;
                }
                else if (type == RuleType.MustInSeatRange && rule.SeatRange == SeatRangeType.BackRows
                    && RuleInput.TryParseInt(rule.SeatRangeValue, out int v2) && v2 > n)
                {
                    n = v2;
                }
            }
            return n > 0 ? n : 1;
        }

        private static void AssignByPriority(List<Student> students, List<Seat> seats,
            List<Student> unassigned, List<Seat> availableSeats,
            Dictionary<string, AllowedSeatDomain> allowedSeats)
        {
            int idx = 0;
            foreach (Seat seat in seats)
            {
                while (idx < students.Count && !unassigned.Contains(students[idx])) idx++;
                if (idx >= students.Count) break;
                if (seat.Student != null) continue;

                int pick = -1;
                for (int i = idx; i < students.Count; i++)
                {
                    Student student = students[i];
                    if (!unassigned.Contains(student)) continue;
                    if (allowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain)
                        && !domain.Contains(SeatKey(seat))) continue;
                    pick = i;
                    break;
                }
                if (pick < 0) continue;
                seat.Student = students[pick];
                unassigned.Remove(students[pick]);
                availableSeats.Remove(seat);
            }
        }

        /// <summary>
        /// 按阶段 3 排好的顺序从前往后、从左到右逐张落座，只使用每名学生的 Hard 允许座位集合。
        /// </summary>
        private void AssignRowMajor(List<Student> unassigned, List<Seat> availableSeats,
            Dictionary<string, AllowedSeatDomain> allowedSeats)
        {
            int idx = 0;
            foreach (Seat seat in availableSeats)
            {
                if (idx >= unassigned.Count) break;
                if (seat.Student != null) continue;

                int pick = -1;
                for (int i = idx; i < unassigned.Count; i++)
                {
                    Student student = unassigned[i];
                    if (allowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain)
                        && !domain.Contains(SeatKey(seat))) continue;
                    pick = i;
                    break;
                }
                if (pick < 0) continue;
                if (pick != idx)
                    (unassigned[idx], unassigned[pick]) = (unassigned[pick], unassigned[idx]);
                seat.Student = unassigned[idx];
                idx++;
            }

            // 只有 Hard 允许集合之间确实冲突时才放宽兜底，尽量让后续修复看到完整布局。
            for (int i = idx; i < unassigned.Count; i++)
            {
                Student student = unassigned[i];
                Seat empty = null;
                foreach (Seat seat in availableSeats)
                {
                    if (seat.Student != null) continue;
                    if (empty == null) empty = seat;
                    if (allowedSeats.TryGetValue(student.Id, out AllowedSeatDomain domain)
                        && domain.Contains(SeatKey(seat)))
                    {
                        empty = seat;
                        break;
                    }
                }
                if (empty == null) break;
                empty.Student = student;
            }
        }

        /// <summary>
        /// 同桌性别平衡：只在同一排内互换学生（不跨排），
        /// 因此不会破坏阶段 3 已经建立的视力/身高前后顺序。
        /// 每张同桌尽量安排一男一女，其次才放任同性同桌。
        /// </summary>
        private void BalanceDeskmatesWithinRows(HashSet<string> placeableIds,
            Dictionary<string, AllowedSeatDomain> allowedSeats)
        {
            bool hasHardRules = _rules.Any(rule => _ruleEngine.IsStandaloneRule(rule)
                && rule.Priority == RulePriority.Hard);
            StudentSeatPair[] beforeAssignment = hasHardRules ? SaveAssignment() : null;
            int beforeHardUnmet = 0;
            double beforeHardSum = 0;
            double beforeHardWorst = 0;
            bool layoutChanged = false;
            if (hasHardRules)
            {
                _ruleEngine.InvalidateCache();
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                beforeHardUnmet = _curViolations[0];
                beforeHardSum = _curDeviationSums[0];
                beforeHardWorst = _curWorstDeviations[0];
            }

            for (int row = 0; row < _classroom.Rows; row++)
            {
                List<List<Seat>> desks = [];
                bool[] visitedCols = new bool[_classroom.Columns];
                for (int col = 0; col < _classroom.Columns; col++)
                {
                    if (visitedCols[col]) continue;
                    List<int> group = _classroom.GetDeskmateGroup(col);
                    if (group == null || group.Count == 0) group = [col];
                    foreach (int member in group)
                    {
                        if (member >= 0 && member < _classroom.Columns) visitedCols[member] = true;
                    }
                    if (group.Count < 2) continue;
                    List<Seat> desk = [];
                    foreach (int member in group)
                    {
                        Seat seat = FindSeat(row, member);
                        if (seat != null && seat.IsActive) desk.Add(seat);
                    }
                    if (desk.Count >= 2) desks.Add(desk);
                }

                // 只有整桌学生都来自本阶段落座的学生时才参与互换（固定座位不动）。
                List<Seat> targetSeats = [];
                List<List<Seat>> targetDesks = [];
                List<Student> males = [];
                List<Student> females = [];
                List<Student> others = [];
                foreach (List<Seat> desk in desks)
                {
                    bool placeable = true;
                    for (int i = 0; i < desk.Count; i++)
                    {
                        if (!IsPlaceable(desk[i], placeableIds)) { placeable = false; break; }
                    }
                    if (!placeable) continue;
                    targetDesks.Add(desk);
                    foreach (Seat seat in desk)
                    {
                        targetSeats.Add(seat);
                        Student s = seat.Student;
                        if (s.Gender == Gender.Male) males.Add(s);
                        else if (s.Gender == Gender.Female) females.Add(s);
                        else others.Add(s);
                    }
                }
                if (targetSeats.Count < 2) continue;

                // 整桌一起轮换：每张桌内男女交替，保证两人桌和 3～6 人桌都尽量混合。
                List<Student> ordered = [];
                int mi = 0, fi = 0, oi = 0;
                foreach (List<Seat> desk in targetDesks)
                {
                    Gender? last = null;
                    for (int slot = 0; slot < desk.Count; slot++)
                    {
                        Student pick;
                        if (mi < males.Count && fi < females.Count)
                        {
                            Gender wanted = last == null
                                ? (males.Count - mi >= females.Count - fi ? Gender.Male : Gender.Female)
                                : (last == Gender.Male ? Gender.Female : Gender.Male);
                            pick = wanted == Gender.Male ? males[mi++] : females[fi++];
                        }
                        else if (mi < males.Count) pick = males[mi++];
                        else if (fi < females.Count) pick = females[fi++];
                        else pick = others[oi++];
                        ordered.Add(pick);
                        if (pick.Gender == Gender.Male || pick.Gender == Gender.Female)
                            last = pick.Gender;
                    }
                }
                if (ordered.Count != targetSeats.Count) continue;

                List<Student> original = [];
                foreach (Seat seat in targetSeats) original.Add(seat.Student);
                for (int i = 0; i < targetSeats.Count; i++)
                    targetSeats[i].Student = ordered[i];
                for (int i = 0; i < targetSeats.Count; i++)
                    if (!ReferenceEquals(targetSeats[i].Student, original[i])) layoutChanged = true;
                bool valid = true;
                for (int i = 0; i < targetSeats.Count; i++)
                {
                    if (allowedSeats.TryGetValue(ordered[i].Id, out AllowedSeatDomain domain)
                        && !domain.Contains(SeatKey(targetSeats[i])))
                    {
                        valid = false;
                        break;
                    }
                }
                if (!valid)
                    for (int i = 0; i < targetSeats.Count; i++)
                        targetSeats[i].Student = original[i];
            }

            if (hasHardRules && layoutChanged)
            {
                // 初始化允许域无法覆盖所有 Hard 语义；性别平衡后再用精确 Hard 目标门禁一次。
                _ruleEngine.InvalidateCache();
                _ruleEngine.FastEvaluateByPriority(_curPenalties, _curViolations,
                    _curDeviationSums, _curWorstDeviations);
                int hardComparison = _curViolations[0].CompareTo(beforeHardUnmet);
                if (hardComparison == 0)
                    hardComparison = CompareValue(_curDeviationSums[0], beforeHardSum);
                if (hardComparison == 0)
                    hardComparison = CompareValue(_curWorstDeviations[0], beforeHardWorst);
                if (hardComparison > 0)
                {
                    RestoreAssignment(beforeAssignment);
                    _ruleEngine.InvalidateCache();
                }
            }
        }

        private static bool IsPlaceable(Seat seat, HashSet<string> placeableIds)
        {
            return seat.Student != null && placeableIds.Contains(seat.Student.Id);
        }

        private Seat FindSeat(int row, int col)
        {
            if (row < 0 || row >= _classroom.Rows) return null;
            if (col < 0 || col >= _classroom.Columns) return null;
            return _classroom.Seats[row, col];
        }

        private bool HasStandaloneRule(RuleType type)
        {
            foreach (SeatingRule rule in _rules)
            {
                if (_ruleEngine.IsStandaloneRule(rule) && rule.GetEffectiveType() == type) return true;
            }
            return false;
        }

        /// <summary>影响落座顺序的规则，按优先级从高到低排列（OrderBy 稳定，同优先级保持规则顺序）。</summary>
        private List<SeatingRule> CollectActiveSortRules()
        {
            List<SeatingRule> list = [];
            foreach (SeatingRule rule in _rules)
            {
                if (!_ruleEngine.IsStandaloneRule(rule)) continue;
                RuleType type = rule.GetEffectiveType();
                if (type == RuleType.VisionPriority || type == RuleType.VisionPriorityReversed
                    || type == RuleType.HeightSort || type == RuleType.AvoidOcclusion)
                    list.Add(rule);
            }
            return list.OrderBy(r => (int)r.Priority).ToList();
        }

        /// <summary>按排序规则链比较两名学生：负值表示 a 应更靠前。</summary>
        private static int CompareBySortRules(Student a, Student b, List<SeatingRule> sortRules)
        {
            foreach (SeatingRule rule in sortRules)
            {
                RuleType type = rule.GetEffectiveType();
                if (type == RuleType.VisionPriority || type == RuleType.VisionPriorityReversed)
                {
                    double va = double.IsNaN(a.Vision) || a.Vision <= 0 ? 99 : a.Vision;
                    double vb = double.IsNaN(b.Vision) || b.Vision <= 0 ? 99 : b.Vision;
                    double minGap = Math.Max(0, rule.GetParamDouble(SeatingRule.ParamKeys.MinGap, 0.1));
                    if (Math.Abs(va - vb) <= minGap + 1e-9) continue;
                    int cmp = va.CompareTo(vb);
                    if (type == RuleType.VisionPriorityReversed) cmp = -cmp;
                    if (cmp != 0) return cmp;
                }
                else
                {
                    double ha = a.Height <= 0 ? 1000 : a.Height;
                    double hb = b.Height <= 0 ? 1000 : b.Height;
                    double minGap = Math.Max(0, rule.GetParamDouble(SeatingRule.ParamKeys.MinGap, 3.0));
                    if (Math.Abs(ha - hb) <= minGap + 1e-9) continue;
                    int cmp = ha.CompareTo(hb);
                    if (type == RuleType.HeightSort
                        && rule.ChoiceParamIs(SeatingRule.ParamKeys.Direction, "降序"))
                        cmp = -cmp;
                    if (cmp != 0) return cmp;
                }
            }
            return 0;
        }

        private StudentSeatPair[] SaveAssignment()
        {
            List<StudentSeatPair> pairs = [];
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    if (_classroom.Seats[r, c].Student != null)
                    {
                        pairs.Add(new StudentSeatPair
                        {
                            StudentId = _classroom.Seats[r, c].Student.Id,
                            Row = r,
                            Column = c
                        });
                    }
                }
            }
            return pairs.ToArray();
        }

        private void RestoreAssignment(StudentSeatPair[] assignment)
        {
            _classroom.ClearAllAssignments();
            if (assignment == null) return;

            Dictionary<string, Student> studentDict = [];
            foreach (Student s in _students) studentDict[s.Id] = s;

            foreach (StudentSeatPair pair in assignment)
            {
                if (pair.Row >= 0 && pair.Row < _classroom.Rows &&
                    pair.Column >= 0 && pair.Column < _classroom.Columns &&
                    studentDict.ContainsKey(pair.StudentId))
                {
                    _classroom.Seats[pair.Row, pair.Column].Student = studentDict[pair.StudentId];
                }
            }
        }

        /// <summary>
        /// 恢复到目标分配，只对实际变化的座位通知评价缓存失效；用于 LNS 尝试之间同步最佳布局，
        /// 避免每次尝试都整表失效并全量重算规则。
        /// </summary>
        private void RestoreAssignmentIncremental(StudentSeatPair[] assignment)
        {
            Dictionary<string, Student> studentDict = [];
            foreach (Student s in _students) studentDict[s.Id] = s;
            Dictionary<int, Student> targets = [];
            if (assignment != null)
            {
                int cols = _classroom.Columns;
                foreach (StudentSeatPair pair in assignment)
                {
                    if (pair == null || pair.Row < 0 || pair.Row >= _classroom.Rows
                        || pair.Column < 0 || pair.Column >= cols
                        || string.IsNullOrEmpty(pair.StudentId)
                        || !studentDict.TryGetValue(pair.StudentId, out Student target)) continue;
                    targets[pair.Row * cols + pair.Column] = target;
                }
            }
            List<Seat> changed = [];
            int rows = _classroom.Rows;
            int columns = _classroom.Columns;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < columns; c++)
                {
                    Seat seat = _classroom.Seats[r, c];
                    targets.TryGetValue(r * columns + c, out Student desired);
                    if (ReferenceEquals(seat.Student, desired)) continue;
                    seat.Student = desired;
                    changed.Add(seat);
                }
            }
            if (changed.Count > 0) _ruleEngine.NotifySeatChange(changed.ToArray());
        }
    }
}
