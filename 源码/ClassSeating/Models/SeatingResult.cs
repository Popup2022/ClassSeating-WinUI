using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>
    /// 违规涉及的单个座位（用于报告定位）
    /// </summary>
    [Serializable]
    public class SeatRef
    {
        public int Row { get; set; }
        public int Column { get; set; }
        public string StudentId { get; set; }
    }

    /// <summary>
    /// 单条规则的违规信息（结构化版本，便于界面展示与筛选）
    /// </summary>
    [Serializable]
    public class RuleViolation
    {
        public string RuleId { get; set; }
        public string RuleName { get; set; }
        public string Description { get; set; }
        public bool IsHard { get; set; }

        /// <summary>规则优先级（用于按高/中/低分组展示）。</summary>
        public RulePriority Priority { get; set; }

        public double Penalty { get; set; }

        /// <summary>违规涉及的座位（可能为空，表示只能做规则级展示）</summary>
        public List<SeatRef> Seats { get; set; }

        /// <summary>偏离度 0（完美）~ 1（最差）</summary>
        public double Deviation { get; set; }

        /// <summary>按加权偏差换算的满足程度百分比。</summary>
        public double SatisfactionPercentage => Math.Round((1.0 - Math.Clamp(Deviation, 0.0, 1.0)) * 100.0, 1);

        /// <summary>违规原因的文字说明</summary>
        public string Reason { get; set; }

        public RuleViolation()
        {
            Seats = [];
        }
    }

    /// <summary>
    /// 排座结果
    /// </summary>
    [Serializable]
    public class SeatingResult
    {
        /// <summary>
        /// 是否成功找到解
        /// </summary>
        public bool IsSuccess { get; set; }

        /// <summary>
        /// 排座结果消息
        /// </summary>
        public string Message { get; set; }

        /// <summary>
        /// 总评分（越低越好）
        /// </summary>
        public int TotalScore { get; set; }

        /// <summary>
        /// 满足的硬约束数量
        /// </summary>
        public int HardConstraintsSatisfied { get; set; }

        /// <summary>
        /// 硬约束总数
        /// </summary>
        public int HardConstraintsTotal { get; set; }

        /// <summary>
        /// 满足的软约束数量
        /// </summary>
        public int SoftConstraintsSatisfied { get; set; }

        /// <summary>
        /// 软约束总数
        /// </summary>
        public int SoftConstraintsTotal { get; set; }

        /// <summary>
        /// 未满足的规则列表
        /// </summary>
        public List<string> ViolatedRules { get; set; }

        /// <summary>
        /// 未满足规则的结构化列表
        /// </summary>
        public List<RuleViolation> Violations { get; set; }

        /// <summary>全部独立可评分规则的量化分析，供报告展示满足程度。</summary>
        public List<RuleAnalysis> RuleAnalyses { get; set; }

        /// <summary>
        /// 排座前的预检提示（规则冲突、条件语法错误等）
        /// </summary>
        public List<string> PreflightMessages { get; set; }

        /// <summary>硬约束可行方案数量级（log10）。double.NegativeInfinity 表示无解，NaN 表示未估算。</summary>
        public double FeasibleSolutionLog10 { get; set; } = double.NaN;

        /// <summary>可行方案数量是否为精确计数（否则为采样估算）。</summary>
        public bool FeasibleSolutionExact { get; set; }

        /// <summary>可行方案数量的完整中文说明，可直接展示。</summary>
        public string FeasibleSolutionSummary { get; set; }

        /// <summary>
        /// 每种规则类型因学生缺字段（Vision 无效 / Group 为空 / Grade 越界 等）而跳过的学生数量。
        /// Key 为规则类型中文名，Value 为跳过人数。
        /// </summary>
        public Dictionary<string, int> SkipStats { get; set; }

        /// <summary>
        /// 排座耗时（毫秒）
        /// </summary>
        public long ElapsedMilliseconds { get; set; }

        /// <summary>
        /// 本次排座是否真的参考了历史快照：既有可用历史快照，又启用了会读取快照的规则
        /// （历史对比类或“连续次数”类）。仅用于报告标注，不参与评分。
        /// </summary>
        public bool UsedHistory { get; set; }

        /// <summary>
        /// 本次排座是否有可用的历史快照（与是否启用历史对比规则无关），用于区分
        /// “没有快照可参考”和“有快照但规则没用”。
        /// </summary>
        public bool HasHistorySnapshots { get; set; }

        /// <summary>
        /// 无解/未收敛时的通俗诊断说明
        /// </summary>
        public string Diagnosis { get; set; }

        /// <summary>
        /// 模拟退火迭代次数（不含 LNS 尝试）
        /// </summary>
        public int Iterations { get; set; }

        public long Evaluations { get; set; }
        public long FullEvaluations { get; set; }
        public long IncrementalEvaluations { get; set; }
        /// <summary>模拟退火重启次数；破坏重建不计入此值。</summary>
        public int RestartCount { get; set; }
        public int ReheatingCount { get; set; }
        /// <summary>大邻域破坏—重建尝试次数。</summary>
        public int LnsAttempts { get; set; }
        /// <summary>破坏后成功完成全部学生重新落座的次数（含未严格改进而被回滚的重建）。</summary>
        public int LnsRebuildCompleted { get; set; }
        /// <summary>大邻域破坏—重建带来的全局目标改进次数。</summary>
        public int LnsImprovements { get; set; }
        /// <summary>轻量回溯/换位修复执行的移动次数。</summary>
        public int LnsRepairMoves { get; set; }
        /// <summary>触发轻量回溯或换位搜索的次数。</summary>
        public int LnsBacktrackSearches { get; set; }
        /// <summary>大邻域搜索实际定向过的违规规则数量。</summary>
        public int LnsRulesTargeted { get; set; }
        public bool UsedGeneticAlgorithm { get; set; }
        public bool UsedParetoPopulation { get; set; }
        public int Randomness { get; set; }
        public int GaGenerations { get; set; }
        public long GaEvaluations { get; set; }
        public int GaImprovements { get; set; }
        public int ParetoPeak { get; set; }
        public ObjectiveVector InitialObjective { get; set; } = new();
        public List<StudentSeatPair> InitialAssignment { get; set; } = [];
        public ObjectiveVector PrefixObjective { get; set; } = new();
        public long PrefixEvaluations { get; set; }
        public double InitialTemperature { get; set; }
        public ObjectiveVector BestObjective { get; set; } = new();

        public List<ObjectiveLevelSummary> ObjectiveLevels
        {
            get { return BestObjective?.Levels; }
            set { BestObjective = new ObjectiveVector(value); }
        }

        /// <summary>
        /// 求解停止原因
        /// </summary>
        public SolveStopReason StopReason { get; set; }

        /// <summary>
        /// 本次求解使用的随机种子（0 表示随机）
        /// </summary>
        public int Seed { get; set; }

        /// <summary>本次求解强度。</summary>
        public SolveStrength Strength { get; set; } = SolveStrength.Balanced;

        /// <summary>按求解强度换算后的实际时间上限（秒）。</summary>
        public int TimeLimitSeconds { get; set; }

        /// <summary>
        /// 是否配置了硬约束
        /// </summary>
        public bool HasHardConstraints { get; set; }

        public SeatingResult()
        {
            StopReason = SolveStopReason.NotStarted;
            ViolatedRules = [];
            Violations = [];
            RuleAnalyses = [];
            PreflightMessages = [];
            SkipStats = [];
        }

        /// <summary>
        /// 停止原因的中文说明
        /// </summary>
        public string GetStopReasonText()
        {
            return StopReason switch
            {
                SolveStopReason.Completed => "计算正常收敛",
                SolveStopReason.TimeLimit => "达到" + (Strength switch
                {
                    SolveStrength.Low => "快速档",
                    SolveStrength.High => "强力档",
                    _ => "均衡档"
                }) + "计算时长上限",
                SolveStopReason.IterationLimit => "达到迭代次数上限",
                SolveStopReason.NoImprovement => "连续多轮没有改进，提前结束",
                SolveStopReason.NoMovableSeats => "没有可移动的座位",
                SolveStopReason.InvalidInput => "输入无效",
                SolveStopReason.InfeasibleCount => "学生数超过有效座位数",
                SolveStopReason.InfeasibleConstraints => "硬约束允许域无可行匹配",
                _ => "尚未开始计算",
            };
        }

        /// <summary>
        /// 获取满意度百分比
        /// </summary>
        public double GetSatisfactionPercentage()
        {
            int total = HardConstraintsTotal + SoftConstraintsTotal;
            if (total == 0) return 100.0;
            int satisfied = HardConstraintsSatisfied + SoftConstraintsSatisfied;
            return (double)satisfied / total * 100.0;
        }

        /// <summary>
        /// 获取结果摘要
        /// </summary>
        public string GetSummary()
        {
            // 没有对应约束时统一显示“无”，避免与统计页/报告卡片的“无”口径混用 0/0。
            string hardCount = HardConstraintsTotal > 0
                ? HardConstraintsSatisfied + " / " + HardConstraintsTotal
                : "无";
            string softCount = SoftConstraintsTotal > 0
                ? SoftConstraintsSatisfied + " / " + SoftConstraintsTotal
                : "无";
            string summary = string.Format(
                "排座{0} | 满意度：{1:F1}% | 总罚分：{2} | 硬约束：{3} | 软约束：{4} | 耗时：{5}ms | 强度：{6} | 上限：{7} | 评估次数：{8}",
                IsSuccess ? "成功" : "未完全成功",
                GetSatisfactionPercentage(),
                TotalScore,
                hardCount,
                softCount,
                ElapsedMilliseconds,
                Strength switch
                {
                    SolveStrength.Low => "快速",
                    SolveStrength.High => "强力",
                    _ => "均衡"
                },
                TimeLimitSeconds > 0 ? TimeLimitSeconds + "秒" : "不限",
                Evaluations
            );
            if (UsedGeneticAlgorithm || UsedParetoPopulation)
            {
                List<string> extra = [];
                if (UsedGeneticAlgorithm)
                    extra.Add("GA：" + GaGenerations + "代/" + GaEvaluations + "评估/" + GaImprovements + "改进");
                if (UsedParetoPopulation) extra.Add("Pareto峰值：" + ParetoPeak);
                extra.Add("随机程度：" + Math.Clamp(Randomness, 0, 100));
                summary += " | " + string.Join(" · ", extra);
            }
            if (LnsAttempts > 0)
                summary += " | LNS：" + LnsAttempts + "次/" + LnsImprovements + "改进/"
                    + LnsRulesTargeted + "规则";
            if (!double.IsNaN(FeasibleSolutionLog10))
            {
                string countText = double.IsNegativeInfinity(FeasibleSolutionLog10)
                    ? "0"
                    : "约10^" + Math.Round(FeasibleSolutionLog10, 1);
                summary += " | 硬约束可行方案：" + countText + (FeasibleSolutionExact ? "（精确）" : "（估算）");
            }
            return summary;
        }
    }
}
