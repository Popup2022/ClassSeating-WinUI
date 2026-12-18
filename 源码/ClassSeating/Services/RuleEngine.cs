using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using ClassSeating.Models;

namespace ClassSeating.Services
{
    /// <summary>
    /// 规则引擎：负责评估规则、给出罚分。
    /// 关键约定：
    /// 1. 组合规则的子规则不再单独参与评价，只随组合规则一起生效（避免同一条规则被算两遍）；
    /// 2. 所有规则都按实际判定结果严格满足，不使用 0.0001 之类的软容差；
    /// 3. 罚分只用于衡量偏差大小，优先级决定冲突时的让步顺序，而不改变规则本身的严格程度；
    /// 4. 视力/身高/性别/小组/成绩等“排序与分布”类规则采用分级罚分（0=完美、1=最差），
    ///    排序类规则带最小差值与量级权重，只有形成实质性颠倒时才计罚；
    /// 5. 视力统一按绝对数值比较（5.0、4.9……）；
    /// 6. 两人关系支持 3 人以上“两两之间”判定。
    /// </summary>
    public class RuleEngine(Classroom classroom, List<Student> students, List<SeatingRule> rules)
    {
        private readonly Classroom _classroom = classroom;
        private readonly List<Student> _students = students ?? [];
        private readonly List<SeatingRule> _rules = rules ?? [];

        // 学生ID -> 座位、规则结果、依赖关系与组合父节点统一由选择性缓存维护。
        private readonly RuleEvaluationCache _evaluationCache = new();

        // 规则图
        private Dictionary<string, SeatingRule> _ruleMap;
        private Dictionary<string, bool> _isChildRule;
        private bool _graphDirty = true;
        private bool _dependenciesDirty = true;
        private readonly List<KeyValuePair<SeatingRule, RuleEvaluation>> _evaluatedRulesBuffer = [];

        // 历史快照（统一按创建时间“新→旧”，避免调用方列表顺序影响“最近 N 轮”）
        private List<SeatingSnapshot> _historySnapshots = [];
        private List<SeatingSnapshot> _historyNewestFirst = [];
        private Dictionary<SeatingRule, List<Student>> _solveMatchedStudents;
        private Dictionary<SeatingRule, HashSet<string>> _solveMatchedIds;
        private List<Student> _solveAllMatchedStudents;
        private HashSet<string> _solveAllMatchedIds;
        private Dictionary<SeatingRule, List<SeatingSnapshot>> _solveRelevantSnapshots;
        private Dictionary<(SeatRangeType Range, string Value), bool[]> _solveRangeMasks;
        private List<List<int>> _solveDeskGroups;
        private List<int>[] _solveDeskGroupByColumn;
        private readonly Dictionary<SeatingSnapshot, Dictionary<string, long>> _historySeatKeyCache = new();
        private readonly Dictionary<SeatingSnapshot, Dictionary<string, string[]>> _historyDeskmateCache = new();
        private readonly List<Student> _sortEligibleStudents = [];
        private readonly List<Seat> _sortEligibleSeats = [];
        private readonly List<bool> _sortEligibleChanged = [];
        private readonly List<Student> _sortChangedEligible = [];
        private readonly List<Seat> _pairSeatsBuffer = [];
        private readonly HashSet<string> _pairSeatIdsSeen = new(StringComparer.Ordinal);
        private int[] _groupHistogramRows = [];
        private int[] _groupHistogramCols = [];

        // 两两判定时的学生上限，控制计算量；界面在“所有学生”两两规则处同步提示该上限。
        private const int MaxPairSubject = 30;

        /// <summary>候选精确评价次数。每次 FastEvaluateByPriority/EvaluateObjective 计一次。</summary>
        public long EvaluationCount { get; private set; }
        /// <summary>必须重算全部规则结果的评价次数。</summary>
        public long FullEvaluationCount { get; private set; }
        /// <summary>至少可复用一条既有规则结果的评价次数。</summary>
        public long IncrementalEvaluationCount { get; private set; }
        /// <summary>开启后把增量结果与强制全量结果逐条核对。</summary>
        public bool VerifyIncremental { get; set; }
        /// <summary>最近一次增量校验错误；发现不一致时会禁用后续增量并回退全量。</summary>
        public string LastVerificationError { get; private set; }

        public void ResetEvaluationStatistics()
        {
            EvaluationCount = 0;
            FullEvaluationCount = 0;
            IncrementalEvaluationCount = 0;
            LastVerificationError = null;
        }

        public void SetHistorySnapshots(List<SeatingSnapshot> snapshots)
        {
            _historySnapshots = snapshots ?? [];
            _historyNewestFirst = [.. _historySnapshots
                .Where(snapshot => snapshot != null)
                .OrderByDescending(snapshot => snapshot.CreateTime)];
            _historySeatKeyCache.Clear();
            _historyDeskmateCache.Clear();
            _evaluationCache.InvalidateResults();
        }

        public void InvalidateCache()
        {
            _evaluationCache.InvalidateResults();
        }

        /// <summary>只失效实际变化座位及其依赖规则；未知依赖会安全回退全量。</summary>
        public void NotifySeatChange(params Seat[] changedSeats)
        {
            _evaluationCache.NotifySeatChange(_classroom, changedSeats);
        }

        public void InvalidateRuleGraph()
        {
            _graphDirty = true;
            _dependenciesDirty = true;
            _solveMatchedStudents = null;
            _solveMatchedIds = null;
            _solveAllMatchedStudents = null;
            _solveAllMatchedIds = null;
            _solveRelevantSnapshots = null;
            _solveRangeMasks = null;
            _solveDeskGroups = null;
            _evaluationCache.InvalidateGraph();
        }

        /// <summary>求解期间学生与规则不可变，缓存不依赖座位的选择器匹配结果。</summary>
        internal void BeginSolveSelectionCache()
        {
            _solveMatchedStudents = new Dictionary<SeatingRule, List<Student>>();
            _solveMatchedIds = new Dictionary<SeatingRule, HashSet<string>>();
            _solveAllMatchedStudents = null;
            _solveAllMatchedIds = null;
            _solveRelevantSnapshots = new Dictionary<SeatingRule, List<SeatingSnapshot>>();
            _solveRangeMasks = new Dictionary<(SeatRangeType Range, string Value), bool[]>();
            _solveDeskGroups = BuildDeskGroups();
            int columns = _classroom?.Columns ?? 0;
            _solveDeskGroupByColumn = new List<int>[Math.Max(0, columns)];
            foreach (List<int> group in _solveDeskGroups)
            {
                if (group == null) continue;
                foreach (int column in group)
                    if (column >= 0 && column < columns) _solveDeskGroupByColumn[column] = group;
            }
        }

        internal void EndSolveSelectionCache()
        {
            _solveMatchedStudents = null;
            _solveMatchedIds = null;
            _solveAllMatchedStudents = null;
            _solveAllMatchedIds = null;
            _solveRelevantSnapshots = null;
            _solveRangeMasks = null;
            _solveDeskGroups = null;
            _solveDeskGroupByColumn = null;
            _historySeatKeyCache.Clear();
            _historyDeskmateCache.Clear();
        }

        private void RebuildCache()
        {
            _evaluationCache.RebuildSeatState(_classroom);
        }

        private void PrepareEvaluation()
        {
            EnsureGraph();
            _evaluationCache.EnsureLayoutCurrent(_classroom);
            if (_evaluationCache.RequiresSeatRebuild) RebuildCache();
        }

        private Seat GetStudentSeatCached(Student student)
        {
            if (student == null) return null;
            if (_evaluationCache.RequiresSeatRebuild) RebuildCache();
            return _evaluationCache.GetStudentSeat(student.Id);
        }

        private Seat GetSeatById(string studentId)
        {
            if (_evaluationCache.RequiresSeatRebuild) RebuildCache();
            return _evaluationCache.GetStudentSeat(studentId);
        }

        /// <summary>
        /// 重建规则图，找出“只作为子规则”的规则
        /// </summary>
        private void RebuildRuleGraph()
        {
            _ruleMap = [];
            _isChildRule = [];
            bool graphValid = true;
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null) continue;
                if (string.IsNullOrEmpty(rule.Id))
                {
                    graphValid = false;
                    continue;
                }
                if (_ruleMap.ContainsKey(rule.Id)) graphValid = false;
                _ruleMap[rule.Id] = rule;
            }

            Dictionary<string, HashSet<string>> parents = [];
            // 递归收集所有层级的子规则：组合规则的子规则还可以是组合规则（规则链 / 规则树），
            // 只标记直接子规则会让更深层的规则被重复当作顶层规则评价。
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !(rule.IsComposite || RuleTree.IsCompositeType(rule.RuleType))) continue;
                foreach (string childId in RuleTree.CollectDescendantIds(_rules, rule))
                    _isChildRule[childId] = true;

                if (rule.ChildRuleIds == null) continue;
                foreach (string childId in rule.ChildRuleIds)
                {
                    if (string.IsNullOrEmpty(childId)) continue;
                    if (!parents.TryGetValue(childId, out HashSet<string> directParents))
                    {
                        directParents = [];
                        parents[childId] = directParents;
                    }
                    directParents.Add(rule.Id);
                }
            }

            _evaluationCache.ConfigureGraph(parents, graphValid);
            _graphDirty = false;
            _dependenciesDirty = true;
        }

        /// <summary>
        /// 该规则是否需要在顶层单独评价
        /// </summary>
        public bool IsStandaloneRule(SeatingRule rule)
        {
            if (rule == null || !rule.IsEnabled || string.IsNullOrEmpty(rule.Id)) return false;
            if (rule.Usage == RuleUsage.SubRuleOnly) return false;
            if (_graphDirty) RebuildRuleGraph();
            if (_isChildRule.ContainsKey(rule.Id)) return false;
            return true;
        }

        public List<SeatingRule> CollectFixedPositionRules()
        {
            return CollectMandatoryHardRules()
                .FindAll(rule => rule.StudentSelector != StudentSelectorType.ByArea
                    && rule.GetEffectiveType() == RuleType.FixedPosition);
        }

        public bool IsCompositeType(RuleType type)
        {
            return RuleTree.IsCompositeType(type);
        }

        private static CompositeOperator ResolveCompositeOperator(SeatingRule rule)
        {
            return RuleTree.OperatorOf(rule);
        }

        /// <summary>
        /// 该规则是否真正参与评分。未知类型和未填写条件的自定义备注只用于记录，不进入满足数/违规数/罚分。
        /// 组合规则只要包含至少一个可评分后代就参与；结构为空或坏引用保持旧的“未满足”语义；
        /// 所有子规则均已停用（或均不参与评分）时，本组视为停用，不产生无法满足的固定罚分。
        /// </summary>
        public bool IsScoredRule(SeatingRule rule)
        {
            return IsScoredRule(rule, []);
        }

        /// <summary>自定义备注：条件为空或未使用自定义选择器时只作文字记录，不参与判定与评分。</summary>
        private static bool IsCustomNote(SeatingRule rule)
        {
            if (rule == null) return false;
            return rule.GetEffectiveType() == RuleType.Custom
                && (rule.StudentSelector != StudentSelectorType.ByCustom
                    || string.IsNullOrWhiteSpace(rule.StudentSelectorValue));
        }

        /// <summary>
        /// 非组合规则使用“自定义条件”选择器但条件为空或无法解析（自定义备注除外）。
        /// 与预检、诊断、规则页描述共用同一失败关闭口径：不能因匹配集为空而静默恒真。
        /// </summary>
        private bool HasInvalidCustomSelection(SeatingRule rule, out string error)
        {
            error = null;
            if (rule == null || rule.IsComposite || IsCompositeType(rule.RuleType)) return false;
            if (rule.StudentSelector != StudentSelectorType.ByCustom) return false;
            if (IsCustomNote(rule)) return false;
            if (StudentCondition.TryParse(rule.StudentSelectorValue,
                out StudentCondition condition, out error) && condition != null)
                return false;
            if (string.IsNullOrEmpty(error)) error = "格式不正确";
            return true;
        }

        private bool IsScoredRule(SeatingRule rule, HashSet<string> visiting)
        {
            if (rule == null || !rule.IsEnabled || rule.TypeUnknown || string.IsNullOrEmpty(rule.Id))
                return false;
            if (rule.GetEffectiveType() == RuleType.Custom)
                // 非空但无法解析的条件也必须进入评分，由精确内核失败关闭。
                return !IsCustomNote(rule);

            bool composite = rule.IsComposite || IsCompositeType(rule.RuleType);
            if (!composite) return true;

            EnsureGraph();
            string key = rule.Id ?? "";
            if (!visiting.Add(key)) return false;

            List<SeatingRule> children = [];
            bool valid = TryGetCompositeChildren(rule, children);
            // 空组/空 ID、坏引用和未知类型子规则都作为“未满足”参与统计，不能被过滤掉。
            if (!valid)
            {
                visiting.Remove(key);
                return true;
            }
            // 有效子规则全部停用时，组合没有可评分后代，不应变成恒定违规。
            if (children.Count == 0)
            {
                visiting.Remove(key);
                return false;
            }
            bool hasScoredChild = false;
            foreach (SeatingRule child in children)
                if (IsScoredRule(child, visiting)) { hasScoredChild = true; break; }
            visiting.Remove(key);
            return hasScoredChild;
        }

        /// <summary>
        /// 返回规则本身无效（引擎会按失败关闭计为未满足）的原因，供统计页与预检/评价口径保持一致。
        /// 自定义备注与结构有效但子规则全部停用的规则返回 null；停用状态由调用方按 IsScoredRule 判断。
        /// </summary>
        public string DescribeInvalidRule(SeatingRule rule)
        {
            if (rule == null) return null;
            if (rule.TypeUnknown) return "规则类型未知，本版本无法识别";

            bool composite = rule.IsComposite || IsCompositeType(rule.RuleType);
            if (composite)
            {
                if (rule.HasInvalidCompositeReferences)
                    return "规则组包含无效或缺失的子规则引用";
                if (rule.ChildRuleIds == null || rule.ChildRuleIds.Count == 0)
                    return "规则组还没有子规则";
                EnsureGraph();
                List<SeatingRule> children = [];
                if (!TryGetCompositeChildren(rule, children))
                    return "规则组包含无效、重复或缺失的子规则";
                return null;
            }

            if (HasInvalidCustomSelection(rule, out string customError))
                return "自定义条件无法解析：" + (customError ?? "格式不正确");

            if (rule.HasInvalidStudentReferences
                && (rule.StudentSelector == StudentSelectorType.Individual
                    || rule.StudentSelector == StudentSelectorType.All))
                return "包含已不存在或无效的学生引用，请重新指定";

            if (rule.StudentSelector == StudentSelectorType.Individual)
            {
                if (rule.StudentIds == null || rule.StudentIds.Count == 0)
                    return "作用对象为空，请重新指定学生";
                if (!AllStudentIdsExist(rule.StudentIds))
                    return "指定的学生已不在名单中，请重新指定";
                RuleTypeInfo info = RuleCatalog.Get(rule.GetEffectiveType());
                if (info != null && info.Subject == RuleSubjectKind.StudentPair
                    && CountDistinctIds(rule.StudentIds) < 2)
                    return "两人关系规则至少需要 2 名不同的学生";
            }
            else if (rule.StudentSelector == StudentSelectorType.All
                && rule.StudentIds != null && rule.StudentIds.Count > 0
                && !AllStudentIdsExist(rule.StudentIds))
            {
                return "包含已不存在或无效的学生引用，请重新指定";
            }
            return null;
        }

        private bool TryGetCompositeChildren(SeatingRule rule, List<SeatingRule> children)
        {
            children.Clear();
            if (rule == null || rule.HasInvalidCompositeReferences
                || rule.ChildRuleIds == null || rule.ChildRuleIds.Count == 0) return false;

            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (string childId in rule.ChildRuleIds)
            {
                if (string.IsNullOrEmpty(childId) || childId == rule.Id || !seen.Add(childId)
                    || !_ruleMap.TryGetValue(childId, out SeatingRule child) || child.TypeUnknown)
                    return false;
                if (child.IsEnabled) children.Add(child);
            }
            return true;
        }

        private bool HasInvalidIndividualSelection(SeatingRule rule)
        {
            if (rule == null) return false;
            // “所有学生 + 显式名单”是旧版兼容写法：名单里出现无效引用时同样失败关闭，
            // 不能只检查剩余有效学生后静默判为满足。
            if (rule.HasInvalidStudentReferences
                && (rule.StudentSelector == StudentSelectorType.Individual
                    || rule.StudentSelector == StudentSelectorType.All))
                return true;
            if (rule.StudentSelector == StudentSelectorType.Individual)
            {
                if (rule.StudentIds == null || rule.StudentIds.Count == 0) return true;
                if (!AllStudentIdsExist(rule.StudentIds)) return true;
                RuleTypeInfo info = RuleCatalog.Get(rule.GetEffectiveType());
                if (info != null && info.Subject == RuleSubjectKind.StudentPair
                    && CountDistinctIds(rule.StudentIds) < 2) return true;
                return false;
            }
            if (rule.StudentSelector == StudentSelectorType.All
                && rule.StudentIds != null && rule.StudentIds.Count > 0)
            {
                if (!AllStudentIdsExist(rule.StudentIds)) return true;
            }
            return false;
        }

        /// <summary>
        /// 名单里每个非空学号都必须存在于当前学生列表。大名单一次建哈希集合，
        /// 避免逐个学号全表扫描造成 O(名单×学生) 比较。
        /// </summary>
        private bool AllStudentIdsExist(List<string> ids)
        {
            if (ids == null) return true;
            if (ids.Count > 8)
            {
                HashSet<string> existing = new(_students.Count, StringComparer.Ordinal);
                foreach (Student student in _students)
                    if (student != null && student.Id != null) existing.Add(student.Id);
                foreach (string studentId in ids)
                    if (string.IsNullOrWhiteSpace(studentId) || !existing.Contains(studentId)) return false;
                return true;
            }
            foreach (string studentId in ids)
                if (string.IsNullOrWhiteSpace(studentId) || !ContainsStudent(studentId)) return false;
            return true;
        }

        private bool ContainsStudent(string studentId)
        {
            foreach (Student student in _students)
                if (student != null && student.Id == studentId) return true;
            return false;
        }

        /// <summary>
        /// 规则在组合规则中的层级路径（用于界面显示“子规则”标记）
        /// </summary>
        public string GetUsageLabel(SeatingRule rule)
        {
            if (rule == null || string.IsNullOrEmpty(rule.Id)) return "";
            if (rule.Usage == RuleUsage.SubRuleOnly) return "仅作子规则";
            if (_graphDirty) RebuildRuleGraph();
            if (_isChildRule.ContainsKey(rule.Id)) return "子规则";
            return "";
        }

        #region 权重与满足阈值

        public static double GetScoreWeight(RulePriority priority)
        {
            return priority switch
            {
                RulePriority.Hard => 100000.0,
                RulePriority.High => 12000.0,
                RulePriority.Medium => 3000.0,
                RulePriority.Low => 800.0,
                _ => 3000.0,
            };
        }

        /// <summary>
        /// 优先级分层数：0=硬约束，1=高，2=中，3=低。
        /// 求解器按层做字典序比较（先高后低），同层内依次比较未满足条数、偏差总和与最坏偏差。
        /// </summary>
        public const int PriorityLevelCount = 4;

        public static int PriorityLevel(RulePriority priority)
        {
            return priority switch
            {
                RulePriority.Hard => 0,
                RulePriority.High => 1,
                RulePriority.Medium => 2,
                _ => 3,
            };
        }

        /// <summary>层内偏差的权重基准，用于把不同优先级的罚分折算到同一量纲（求解器比较用）。</summary>
        public static double NormalizedPenalty(RulePriority priority, double penalty)
        {
            double weight = GetScoreWeight(priority);
            return weight <= 0 ? penalty : penalty / weight;
        }

        #endregion

        #region 对外评价接口

        /// <summary>
        /// 评估所有顶层规则，返回总罚分（越小越好）
        /// </summary>
        public int EvaluateAllRules(out int hardSatisfied, out int hardTotal,
                                    out int softSatisfied, out int softTotal,
                                    out List<string> violatedRules)
        {
            double total = EvaluateAllRulesDouble(out hardSatisfied, out hardTotal,
                out softSatisfied, out softTotal, out violatedRules);
            return (int)Math.Round(total);
        }

        /// <summary>
        /// 评估所有顶层规则，返回 double 罚分（求解器使用）
        /// </summary>
        public double EvaluateAllRulesDouble(out int hardSatisfied, out int hardTotal,
                                             out int softSatisfied, out int softTotal,
                                             out List<string> violatedRules)
        {
            double total = 0;
            hardSatisfied = 0; hardTotal = 0;
            softSatisfied = 0; softTotal = 0;
            violatedRules = [];

            foreach (KeyValuePair<SeatingRule, RuleEvaluation> entry in EvaluateTopLevelRules())
            {
                SeatingRule rule = entry.Key;
                RuleEvaluation result = entry.Value;
                if (rule.Priority == RulePriority.Hard)
                {
                    hardTotal++;
                    if (result.Satisfied) hardSatisfied++;
                    else violatedRules.Add("[硬约束] " + SafeSentence(rule));
                }
                else
                {
                    softTotal++;
                    if (result.Satisfied) softSatisfied++;
                    else violatedRules.Add("[" + PriorityName(rule.Priority) + "] " + SafeSentence(rule));
                }

                total += result.Penalty;
            }
            return total;
        }

        /// <summary>
        /// 快速求总罚分（求解器内循环使用）
        /// </summary>
        public double FastEvaluateScoreDouble()
        {
            double total = 0;
            foreach (KeyValuePair<SeatingRule, RuleEvaluation> entry in EvaluateTopLevelRules())
                total += entry.Value.Penalty;
            return total;
        }

        public int FastEvaluateScore()
        {
            return (int)Math.Round(FastEvaluateScoreDouble());
        }

        /// <summary>
        /// 按优先级分层评估：levelPenalties 返回每层加权罚分合计，
        /// levelViolations 返回未满足规则数。求解器使用未加权偏差与最坏偏差做严格字典序比较。
        /// </summary>
        public void FastEvaluateByPriority(double[] levelPenalties, int[] levelViolations)
        {
            FastEvaluateByPriority(levelPenalties, levelViolations, null, null);
        }

        /// <summary>
        /// 同一精确内核输出加权罚分、未满足数、归一化偏差和及最坏归一化偏差。
        /// </summary>
        public void FastEvaluateByPriority(double[] levelPenalties, int[] levelViolations,
            double[] levelDeviationSums, double[] levelWorstDeviations)
        {
            if (levelPenalties != null) Array.Clear(levelPenalties, 0, levelPenalties.Length);
            if (levelViolations != null) Array.Clear(levelViolations, 0, levelViolations.Length);
            if (levelDeviationSums != null) Array.Clear(levelDeviationSums, 0, levelDeviationSums.Length);
            if (levelWorstDeviations != null) Array.Clear(levelWorstDeviations, 0, levelWorstDeviations.Length);

            foreach (KeyValuePair<SeatingRule, RuleEvaluation> entry in EvaluateTopLevelRules())
            {
                int level = PriorityLevel(entry.Key.Priority);
                RuleEvaluation result = entry.Value;
                if (level >= RuleEngine.PriorityLevelCount) continue;
                if (levelPenalties != null && level < levelPenalties.Length)
                    levelPenalties[level] += result.Penalty;
                if (levelDeviationSums != null && level < levelDeviationSums.Length)
                    levelDeviationSums[level] += result.Deviation;
                if (levelWorstDeviations != null && level < levelWorstDeviations.Length
                    && result.Deviation > levelWorstDeviations[level])
                    levelWorstDeviations[level] = result.Deviation;
                if (levelViolations != null && level < levelViolations.Length && !result.Satisfied)
                    levelViolations[level]++;
            }
        }

        /// <summary>返回 Hard/High/Medium/Low 四层的精确目标向量。</summary>
        public ObjectiveVector EvaluateObjective()
        {
            ObjectiveVector objective = new();
            objective.Levels.Clear();
            foreach (RulePriority priority in new[]
                     { RulePriority.Hard, RulePriority.High, RulePriority.Medium, RulePriority.Low })
            {
                objective.Levels.Add(new ObjectiveLevelSummary
                {
                    Priority = priority,
                    UnmetCount = 0,
                    DeviationSum = 0,
                    WorstDeviation = 0
                });
            }

            foreach (KeyValuePair<SeatingRule, RuleEvaluation> entry in EvaluateTopLevelRules())
            {
                int level = PriorityLevel(entry.Key.Priority);
                if (level < 0 || level >= objective.Levels.Count) continue;
                ObjectiveLevelSummary summary = objective.Levels[level];
                RuleEvaluation result = entry.Value;
                if (!result.Satisfied) summary.UnmetCount++;
                summary.DeviationSum += result.Deviation;
                if (result.Deviation > summary.WorstDeviation)
                    summary.WorstDeviation = result.Deviation;
            }
            return objective;
        }

        /// <summary>
        /// 生成未满足规则的结构化列表
        /// </summary>
        public List<RuleViolation> CollectViolations()
        {
            List<RuleViolation> list = [];
            foreach (KeyValuePair<SeatingRule, RuleEvaluation> entry in EvaluateTopLevelRules())
            {
                SeatingRule rule = entry.Key;
                RuleEvaluation result = entry.Value;
                if (result.Satisfied) continue;
                list.Add(new RuleViolation
                {
                    RuleId = rule.Id,
                    RuleName = RuleTree.DisplayName(rule),
                    Description = SafeSentence(rule),
                    IsHard = rule.Priority == RulePriority.Hard,
                    Priority = rule.Priority,
                    Penalty = result.Penalty,
                    Deviation = result.Deviation
                });
            }
            return list;
        }

        /// <summary>
        /// 生成带座位定位、偏差与原因的违规列表（报告用）。
        /// 对暂未覆盖到座位的规则类型只提供规则级信息，Seats 为空。
        /// </summary>
        public List<RuleViolation> CollectViolationsDetailed()
        {
            List<RuleViolation> list = [];
            foreach (KeyValuePair<SeatingRule, RuleEvaluation> entry in EvaluateTopLevelRules())
            {
                SeatingRule rule = entry.Key;
                RuleEvaluation result = entry.Value;
                if (result.Satisfied) continue;
                RuleViolation v = new()
                {
                    RuleId = rule.Id,
                    RuleName = RuleTree.DisplayName(rule),
                    Description = SafeSentence(rule),
                    IsHard = rule.Priority == RulePriority.Hard,
                    Priority = rule.Priority,
                    Penalty = result.Penalty,
                    Deviation = result.Deviation
                };
                RuleIssue issue = DescribeRuleIssue(rule);
                v.Seats.AddRange(issue.Seats);
                v.Reason = BuildViolationReason(v, issue.Detail);
                list.Add(v);
            }
            return list;
        }

        /// <summary>
        /// 轻量获取某优先级层真正违规的座位（编码 row*1000+col），不生成报告文本。
        /// </summary>
        public HashSet<int> CollectOffenderSeatKeys(int level)
        {
            HashSet<int> keys = [];
            if (level < 0 || level >= PriorityLevelCount) return keys;
            PrepareEvaluation();
            foreach (SeatingRule rule in _rules)
            {
                if (!IsStandaloneRule(rule) || !IsScoredRule(rule)
                    || PriorityLevel(rule.Priority) != level) continue;
                RuleEvaluation result;
                if (!_evaluationCache.TryGet(rule.Id, out result))
                    result = EvaluateRuleExact(rule, [], 0, null);
                if (!result.Satisfied) AddOffenderSeatKeys(rule, keys);
            }
            return keys;
        }

        /// <summary>轻量获取某优先级层真正违规的规则 ID，不生成报告文本。</summary>
        public List<string> GetViolatedRuleIds(int level)
        {
            List<string> ids = [];
            if (level < 0 || level >= PriorityLevelCount) return ids;
            PrepareEvaluation();
            foreach (SeatingRule rule in _rules)
            {
                if (!IsStandaloneRule(rule) || !IsScoredRule(rule)
                    || PriorityLevel(rule.Priority) != level) continue;
                RuleEvaluation result;
                if (!_evaluationCache.TryGet(rule.Id, out result))
                    result = EvaluateRuleExact(rule, [], 0, null);
                if (!result.Satisfied) ids.Add(rule.Id);
            }
            return ids;
        }

        /// <summary>轻量获取指定规则真正违规的座位（编码 row*1000+col），不生成报告文本。</summary>
        public HashSet<int> CollectOffenderSeatKeys(string ruleId)
        {
            HashSet<int> keys = [];
            if (string.IsNullOrEmpty(ruleId)) return keys;
            PrepareEvaluation();
            SeatingRule rule = null;
            foreach (SeatingRule candidate in _rules)
                if (candidate != null && candidate.Id == ruleId) { rule = candidate; break; }
            if (rule == null) return keys;
            RuleEvaluation result;
            if (!_evaluationCache.TryGet(rule.Id, out result))
                result = EvaluateRuleExact(rule, [], 0, null);
            if (!result.Satisfied) AddOffenderSeatKeys(rule, keys);
            return keys;
        }

        private void AddOffenderSeatKeys(SeatingRule rule, HashSet<int> keys)
        {
            RuleIssue issue = DescribeRuleIssue(rule, false);
            foreach (SeatRef seat in issue.Seats)
                keys.Add(seat.Row * 1000 + seat.Column);
        }

        private List<KeyValuePair<SeatingRule, RuleEvaluation>> EvaluateTopLevelRules()
        {
            PrepareEvaluation();
            EnsureDependencies();

            bool incremental = _evaluationCache.BeginEvaluation();
            EvaluationCount++;
            if (incremental) IncrementalEvaluationCount++;
            else FullEvaluationCount++;

            SeatChangeInfo change = incremental ? _evaluationCache.TakePendingChange() : null;
            List<KeyValuePair<SeatingRule, RuleEvaluation>> evaluated = _evaluatedRulesBuffer;
            evaluated.Clear();
            foreach (SeatingRule rule in _rules)
            {
                if (!IsStandaloneRule(rule) || !IsScoredRule(rule)) continue;
                RuleEvaluation result = incremental
                    ? EvaluateRuleIncremental(rule, change, [], 0)
                    : EvaluateRuleExact(rule, [], 0, _evaluationCache);
                evaluated.Add(new KeyValuePair<SeatingRule, RuleEvaluation>(rule, result));
            }

            if (incremental && VerifyIncremental)
            {
                List<KeyValuePair<SeatingRule, RuleEvaluation>> full = EvaluateTopLevelRulesFull();
                string error = FindVerificationDifference(evaluated, full);
                if (error != null)
                {
                    LastVerificationError = error;
                    VerifyIncremental = false;
                    _evaluationCache.InvalidateResults();
                    return full;
                }
                LastVerificationError = null;
            }
            return evaluated;
        }

        private List<KeyValuePair<SeatingRule, RuleEvaluation>> EvaluateTopLevelRulesFull()
        {
            List<KeyValuePair<SeatingRule, RuleEvaluation>> evaluated = [];
            foreach (SeatingRule rule in _rules)
            {
                if (!IsStandaloneRule(rule) || !IsScoredRule(rule)) continue;
                evaluated.Add(new KeyValuePair<SeatingRule, RuleEvaluation>(
                    rule, EvaluateRuleExact(rule, [], 0, null)));
            }
            return evaluated;
        }

        private static string FindVerificationDifference(
            List<KeyValuePair<SeatingRule, RuleEvaluation>> incremental,
            List<KeyValuePair<SeatingRule, RuleEvaluation>> full)
        {
            if (incremental.Count != full.Count)
                return "增量评价与全量评价的顶层规则数量不一致";
            for (int i = 0; i < incremental.Count; i++)
            {
                RuleEvaluation left = incremental[i].Value;
                RuleEvaluation right = full[i].Value;
                if (left.Satisfied != right.Satisfied
                    || double.IsNaN(left.Deviation) || double.IsNaN(right.Deviation)
                    || double.IsNaN(left.Penalty) || double.IsNaN(right.Penalty)
                    || Math.Abs(left.Deviation - right.Deviation) > 1e-9
                    || Math.Abs(left.Penalty - right.Penalty)
                        > 1e-9 * Math.Max(1.0, GetScoreWeight(incremental[i].Key.Priority)))
                {
                    return "规则“" + RuleTree.DisplayName(incremental[i].Key)
                        + "”增量结果与全量结果不一致：增量 deviation=" + left.Deviation
                        + ", penalty=" + left.Penalty + ", comparable=" + left.SortComparable
                        + ", badWeight=" + left.SortBadWeight + "；全量 deviation=" + right.Deviation
                        + ", penalty=" + right.Penalty + ", comparable=" + right.SortComparable
                        + ", badWeight=" + right.SortBadWeight;
                }
            }
            return null;
        }

        private void EnsureDependencies()
        {
            if (!_dependenciesDirty) return;
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null) continue;
                RuleDependency dependency = BuildRuleDependency(rule, [], 0);
                _evaluationCache.SetDependency(rule.Id, dependency);
            }
            _dependenciesDirty = false;
        }

        private RuleDependency BuildRuleDependency(SeatingRule rule, HashSet<string> visiting, int depth)
        {
            RuleDependency dependency = new();
            if (rule == null || !rule.IsEnabled) return dependency;
            if (depth > RuleTree.MaxDepth || string.IsNullOrEmpty(rule.Id) || !visiting.Add(rule.Id))
            {
                dependency.IsValid = false;
                return dependency;
            }

            if (rule.TypeUnknown || rule.HasInvalidCompositeReferences
                || (rule.HasInvalidStudentReferences
                    && (rule.StudentSelector == StudentSelectorType.Individual
                        || rule.StudentSelector == StudentSelectorType.All)))
            {
                dependency.IsValid = false;
                visiting.Remove(rule.Id);
                return dependency;
            }

            if (rule.IsComposite || IsCompositeType(rule.RuleType))
            {
                List<SeatingRule> children = [];
                if (!TryGetCompositeChildren(rule, children))
                {
                    dependency.IsValid = false;
                    visiting.Remove(rule.Id);
                    return dependency;
                }
                foreach (SeatingRule child in children)
                {
                    RuleDependency childDependency = BuildRuleDependency(child, visiting, depth + 1);
                    if (!childDependency.IsValid) dependency.IsValid = false;
                    dependency.AffectedByAnySeatChange |= childDependency.AffectedByAnySeatChange;
                    dependency.StudentIds.UnionWith(childDependency.StudentIds);
                }
                visiting.Remove(rule.Id);
                return dependency;
            }

            List<Student> matched = GetMatchedStudents(rule);
            if (rule.StudentSelector == StudentSelectorType.All)
            {
                HashSet<string> shared = GetMatchedIds(rule, matched);
                bool extra = false;
                if (rule.StudentIds != null)
                    foreach (string studentId in rule.StudentIds)
                        if (!string.IsNullOrEmpty(studentId) && !shared.Contains(studentId))
                        {
                            extra = true;
                            break;
                        }
                if (!extra)
                {
                    dependency.StudentIds = shared;
                }
                else
                {
                    HashSet<string> copy = new(shared);
                    foreach (string studentId in rule.StudentIds)
                        if (!string.IsNullOrEmpty(studentId)) copy.Add(studentId);
                    dependency.StudentIds = copy;
                }
            }
            else
            {
                foreach (Student student in matched)
                    dependency.StudentIds.Add(student.Id);
                // 固定位置等规则可能不按选择器而直接读取显式名单，保守纳入依赖。
                if (rule.StudentIds != null)
                    foreach (string studentId in rule.StudentIds)
                        if (!string.IsNullOrEmpty(studentId)) dependency.StudentIds.Add(studentId);
            }

            RuleType type = rule.GetEffectiveType();
            dependency.AffectedByAnySeatChange = rule.StudentSelector == StudentSelectorType.ByArea
                || type is RuleType.GenderMix or RuleType.GenderAvoidMix or RuleType.AvoidOcclusion
                    or RuleType.SameDeskmateAsPrev or RuleType.NotSameDeskmateAsPrev
                    or RuleType.DeskmateRepeatLimit;
            visiting.Remove(rule.Id);
            return dependency;
        }

        private RuleEvaluation EvaluateRuleIncremental(SeatingRule rule, SeatChangeInfo change,
            HashSet<string> visiting, int depth)
        {
            if (rule == null || !rule.IsEnabled) return new RuleEvaluation { Satisfied = true };
            if (_evaluationCache.TryGet(rule.Id, out RuleEvaluation cached)) return cached;

            if (depth > RuleTree.MaxDepth || string.IsNullOrEmpty(rule.Id) || !visiting.Add(rule.Id)
                || rule.TypeUnknown)
            {
                RuleEvaluation invalid = CreateLeafEvaluation(rule, false, 1,
                    _evaluationCache.GetResultBuffer(rule.Id));
                _evaluationCache.Store(rule.Id, invalid);
                return invalid;
            }

            if (rule.IsComposite || IsCompositeType(rule.RuleType))
            {
                List<SeatingRule> childRules = [];
                if (!TryGetCompositeChildren(rule, childRules))
                {
                    visiting.Remove(rule.Id);
                    RuleEvaluation invalid = CreateLeafEvaluation(rule, false, 1,
                        _evaluationCache.GetResultBuffer(rule.Id));
                    _evaluationCache.Store(rule.Id, invalid);
                    return invalid;
                }
                List<RuleEvaluation> children = [];
                foreach (SeatingRule child in childRules)
                {
                    if (!IsScoredRule(child)) continue;
                    children.Add(EvaluateRuleIncremental(child, change, visiting, depth + 1));
                }
                visiting.Remove(rule.Id);
                if (children.Count == 0)
                {
                    RuleEvaluation inactive = _evaluationCache.GetResultBuffer(rule.Id);
                    inactive.Satisfied = true;
                    _evaluationCache.Store(rule.Id, inactive);
                    return inactive;
                }
                RuleEvaluation result = CombineCompositeEvaluation(rule, children,
                    _evaluationCache.GetResultBuffer(rule.Id));
                _evaluationCache.Store(rule.Id, result);
                return result;
            }

            visiting.Remove(rule.Id);
            if (change != null && change.ChangedStudentIds.Count > 0 && IsSortRuleType(rule.GetEffectiveType())
                && rule.StudentSelector != StudentSelectorType.ByArea
                && change.TryGetPreviousSortResult(rule.Id, out RuleEvaluation previous)
                && TryEvaluateSortDelta(rule, previous, change, out RuleEvaluation delta))
            {
                _evaluationCache.Store(rule.Id, delta);
                return delta;
            }

            RuleEvaluation exact = EvaluateRuleExact(rule, [], depth, _evaluationCache);
            _evaluationCache.Store(rule.Id, exact);
            return exact;
        }

        private static bool IsSortRuleType(RuleType type)
        {
            return type is RuleType.VisionPriority or RuleType.VisionPriorityReversed or RuleType.HeightSort;
        }

        private static bool IsSortReverse(SeatingRule rule, RuleType type)
        {
            return type == RuleType.VisionPriorityReversed
                || (type == RuleType.HeightSort
                    && rule.ChoiceParamIs(SeatingRule.ParamKeys.Direction, "降序"));
        }

        private static bool HasValidSortAttribute(Student student, bool byVision)
        {
            return byVision
                ? double.IsFinite(student.Vision) && student.Vision > 0
                : student.Height > 0;
        }

        private bool SortRowsUnchanged(SeatingRule rule, List<Student> matched, SeatChangeInfo change)
        {
            if (change == null || change.ChangedStudentIds.Count == 0) return true;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);
            foreach (string id in change.ChangedStudentIds)
            {
                if (!matchedIds.Contains(id)) continue;
                bool hadSeat = change.PreviousSeats.TryGetValue(id, out Seat oldSeat) && oldSeat != null;
                Seat newSeat = GetSeatById(id);
                bool hasSeat = newSeat != null;
                if (hadSeat != hasSeat) return false;
                if (hadSeat && oldSeat.Row != newSeat.Row) return false;
            }
            return true;
        }

        private bool TryEvaluateSortDelta(SeatingRule rule, RuleEvaluation previous, SeatChangeInfo change,
            out RuleEvaluation result)
        {
            result = null;
            if (previous.SortComparable < 0 || rule.TypeUnknown
                || HasInvalidIndividualSelection(rule)) return false;
            RuleType type = rule.GetEffectiveType();
            bool byVision = type != RuleType.HeightSort;
            bool reverse = IsSortReverse(rule, type);
            double minGap = GetSortMinGap(rule, byVision);
            double attrScale = byVision ? 1.0 : 30.0;
            int rowScale = Math.Max(1, _classroom.Rows - 1);

            List<Student> matched = GetMatchedStudents(rule);
            // 排序规则只按所在排比较前后；同一排内换座不改变任何学生对贡献，
            // 直接复用变化前结果，避免限时大班级在同一排交换上的无效重算。
            if (SortRowsUnchanged(rule, matched, change))
            {
                RuleEvaluation same = _evaluationCache.GetResultBuffer(rule.Id);
                same.Penalty = previous.Penalty;
                same.Deviation = previous.Deviation;
                same.RawDeviation = previous.RawDeviation;
                same.Satisfied = previous.Satisfied;
                same.SortComparable = previous.SortComparable;
                same.SortBadWeight = previous.SortBadWeight;
                result = same;
                return true;
            }
            List<Student> eligible = _sortEligibleStudents;
            List<Seat> eligibleSeats = _sortEligibleSeats;
            List<bool> eligibleChanged = _sortEligibleChanged;
            List<Student> changedEligible = _sortChangedEligible;
            eligible.Clear();
            eligibleSeats.Clear();
            eligibleChanged.Clear();
            changedEligible.Clear();
            foreach (Student student in matched)
            {
                if (!HasValidSortAttribute(student, byVision)) continue;
                bool isChanged = change.ChangedStudentIds.Contains(student.Id);
                // 使用变化前的匹配对象集合，已离座学生也必须从旧逆序统计中移除。
                if (isChanged) changedEligible.Add(student);
                Seat seat = GetStudentSeatCached(student);
                if (seat == null || !seat.IsActive) continue;
                eligible.Add(student);
                eligibleSeats.Add(seat);
                eligibleChanged.Add(isChanged);
            }

            int comparable = previous.SortComparable;
            decimal badWeight = previous.SortBadWeight;

            // 移除每个变化学生与未变化学生之间的旧贡献。
            foreach (Student changed in changedEligible)
            {
                if (!change.PreviousSeats.TryGetValue(changed.Id, out Seat oldSeat) || oldSeat == null) continue;
                for (int j = 0; j < eligible.Count; j++)
                {
                    Student other = eligible[j];
                    if (other.Id == changed.Id || eligibleChanged[j]) continue;
                    Seat otherSeat = eligibleSeats[j];
                    if (otherSeat != null)
                        SubtractSortPair(changed, other, oldSeat, otherSeat, byVision, reverse,
                            minGap, attrScale, rowScale, ref comparable, ref badWeight);
                }
            }
            // 变化学生之间的旧对只处理一次。
            for (int i = 0; i < changedEligible.Count; i++)
            {
                Student a = changedEligible[i];
                if (!change.PreviousSeats.TryGetValue(a.Id, out Seat oldA) || oldA == null) continue;
                for (int j = i + 1; j < changedEligible.Count; j++)
                {
                    Student b = changedEligible[j];
                    if (change.PreviousSeats.TryGetValue(b.Id, out Seat oldB) && oldB != null)
                        SubtractSortPair(a, b, oldA, oldB, byVision, reverse,
                            minGap, attrScale, rowScale, ref comparable, ref badWeight);
                }
            }

            // 加入新贡献，顺序与移除对称。
            foreach (Student changed in changedEligible)
            {
                Seat newSeat = GetStudentSeatCached(changed);
                if (newSeat == null || !newSeat.IsActive) continue;
                for (int j = 0; j < eligible.Count; j++)
                {
                    Student other = eligible[j];
                    if (other.Id == changed.Id || eligibleChanged[j]) continue;
                    Seat otherSeat = eligibleSeats[j];
                    if (otherSeat != null)
                        AddSortPair(changed, other, newSeat, otherSeat, byVision, reverse,
                            minGap, attrScale, rowScale, ref comparable, ref badWeight);
                }
            }
            for (int i = 0; i < changedEligible.Count; i++)
            {
                Student a = changedEligible[i];
                Seat newA = GetStudentSeatCached(a);
                if (newA == null || !newA.IsActive) continue;
                for (int j = i + 1; j < changedEligible.Count; j++)
                {
                    Student b = changedEligible[j];
                    Seat newB = GetStudentSeatCached(b);
                    if (newB != null && newB.IsActive)
                        AddSortPair(a, b, newA, newB, byVision, reverse,
                            minGap, attrScale, rowScale, ref comparable, ref badWeight);
                }
            }

            if (comparable < 0 || badWeight < -0.000000001m)
            {
                result = null;
                return false;
            }
            if (badWeight < 0) badWeight = 0;
            result = CreateSortEvaluation(rule, comparable, badWeight,
                _evaluationCache.GetResultBuffer(rule.Id));
            return true;
        }

        private static void SubtractSortPair(Student a, Student b, Seat seatA, Seat seatB,
            bool byVision, bool reverse, double minGap, double attrScale, int rowScale,
            ref int comparable, ref decimal badWeight)
        {
            if (TryGetSortPairContribution(a, b, seatA, seatB, byVision, reverse,
                    minGap, attrScale, rowScale, out decimal contribution))
            {
                comparable--;
                badWeight -= contribution;
            }
        }

        private static void AddSortPair(Student a, Student b, Seat seatA, Seat seatB,
            bool byVision, bool reverse, double minGap, double attrScale, int rowScale,
            ref int comparable, ref decimal badWeight)
        {
            if (TryGetSortPairContribution(a, b, seatA, seatB, byVision, reverse,
                    minGap, attrScale, rowScale, out decimal contribution))
            {
                comparable++;
                badWeight += contribution;
            }
        }

        private static bool TryGetSortPairContribution(Student a, Student b, Seat seatA, Seat seatB,
            bool byVision, bool reverse, double minGap, double attrScale, int rowScale,
            out decimal contribution)
        {
            contribution = 0;
            double gap = SortAttribute(a, byVision) - SortAttribute(b, byVision);
            if (Math.Abs(gap) <= minGap + 1e-9) return false;
            bool aFirst = reverse ? gap > 0 : gap < 0;
            Seat ahead = aFirst ? seatA : seatB;
            Seat behind = aFirst ? seatB : seatA;
            int rowGap = ahead.Row - behind.Row;
            // comparable 统计所有超过 MinGap 的属性对；只有逆序对产生 badWeight。
            // 正确顺序和同排对也必须返回 true，否则差量会把 comparable 误当成逆序数。
            if (rowGap <= 0)
            {
                contribution = 0;
                return true;
            }
            double rowWeight = Math.Min(1.0, (double)rowGap / rowScale);
            double attrWeight = Math.Min(1.0, Math.Abs(gap) / attrScale);
            if (attrWeight < 0.25) attrWeight = 0.25;
            contribution = (decimal)(rowWeight * attrWeight);
            return true;
        }

        private static RuleEvaluation CreateSortEvaluation(SeatingRule rule, int comparable, decimal badWeight,
            RuleEvaluation target = null)
        {
            double deviation = comparable == 0
                ? 0
                : Math.Min(1.0, (double)(badWeight / comparable));
            double raw = Math.Clamp(deviation, 0, 1);
            bool satisfied = badWeight <= 0.0000001m;
            if (!satisfied && deviation > 0 && deviation <= GetSatisfactionTolerance(rule))
                satisfied = true;
            if (satisfied) deviation = 0;
            else if (deviation <= 0 || deviation > 1) deviation = 1;
            RuleEvaluation result = target ?? new RuleEvaluation();
            result.Penalty = satisfied ? 0 : GetScoreWeight(rule.Priority) * deviation;
            result.Deviation = deviation;
            result.RawDeviation = raw;
            result.Satisfied = satisfied;
            result.SortComparable = comparable;
            result.SortBadWeight = badWeight;
            return result;
        }

        /// <summary>单条规则的违规定位结果：只登记真正违规的座位，并附一句量化说明。</summary>
        private sealed class RuleIssue
        {
            public readonly List<SeatRef> Seats = [];
            public HashSet<(int Row, int Column, string StudentId)> SeatKeys;
            public string Detail = "";
            public int EvaluatedCount;
            public int IssueCount;
            public string MetricLabel;
            public bool IncludeDetail = true;
        }

        private static string BuildViolationReason(RuleViolation v, string detail)
        {
            int seatCount = v.Seats == null ? 0 : v.Seats.Count;
            if (string.IsNullOrEmpty(detail))
                return seatCount == 0 ? "按整班统计，无法定位到个别座位" : "涉及 " + seatCount + " 个座位";
            return seatCount == 0 ? detail : detail + "（涉及 " + seatCount + " 个座位）";
        }

        private static string SeatText(int row, int column)
        {
            return "第" + (row + 1) + "排第" + (column + 1) + "列";
        }

        private static string NameExamples(List<string> names)
        {
            if (names == null || names.Count == 0) return "";
            int max = names.Count > 3 ? 3 : names.Count;
            string text = max == 1
                ? names[0]
                : max == 2
                    ? names[0] + "、" + names[1]
                    : names[0] + "、" + names[1] + "、" + names[2];
            if (names.Count > max) text += " 等";
            return text;
        }

        private static string SeatStudentName(Seat seat)
        {
            return seat == null || seat.Student == null ? "空座" : seat.Student.Name;
        }

        private void MarkStudentSeat(Student student, RuleIssue issue)
        {
            Seat seat = GetStudentSeatCached(student);
            if (seat == null) return;
            AddSeatRef(issue, new SeatRef
            {
                Row = seat.Row,
                Column = seat.Column,
                StudentId = student.Id
            });
        }

        private static void AddMarkedSeatOnce(Seat seat, RuleIssue issue, HashSet<int> seenSeats)
        {
            if (seat == null) return;
            if (!seenSeats.Add(seat.Row * 1000 + seat.Column)) return;
            issue.Seats.Add(new SeatRef
            {
                Row = seat.Row,
                Column = seat.Column,
                StudentId = seat.Student == null ? null : seat.Student.Id
            });
        }

        private void MarkSeat(Seat seat, RuleIssue issue)
        {
            if (seat == null) return;
            AddSeatRef(issue, new SeatRef
            {
                Row = seat.Row,
                Column = seat.Column,
                StudentId = seat.Student == null ? null : seat.Student.Id
            });
        }

        private static string SortAttrText(Student student, bool byVision)
        {
            return byVision
                ? "视力 " + student.Vision.ToString("0.0")
                : "身高 " + student.Height + " cm";
        }

        /// <summary>
        /// 逐条规则定位“到底哪里违规”，并生成量化说明。
        /// 只登记真正参与违规的学生/座位，不再把规则涉及的全部学生都标红。
        /// </summary>
        private RuleIssue DescribeRuleIssue(SeatingRule rule)
        {
            return DescribeRuleIssue(rule, true);
        }

        private RuleIssue DescribeRuleIssue(SeatingRule rule, bool includeDetail)
        {
            return DescribeRuleIssue(rule, [], 0, includeDetail);
        }

        private RuleIssue DescribeRuleIssue(SeatingRule rule, HashSet<string> visiting, int depth,
            bool includeDetail)
        {
            RuleIssue issue = new() { IncludeDetail = includeDetail };
            if (_classroom == null || rule == null) return issue;

            string key = rule.Id ?? "";
            if (depth > RuleTree.MaxDepth || !visiting.Add(key))
            {
                if (includeDetail) issue.Detail = "规则树存在过深嵌套或循环引用。";
                ApplyRuleIssueFallback(rule, issue);
                return issue;
            }

            if (rule.IsComposite || IsCompositeType(rule.RuleType))
            {
                List<SeatingRule> children = [];
                if (!TryGetCompositeChildren(rule, children))
                {
                    if (includeDetail) issue.Detail = "规则组包含空 ID、缺失子规则、未知类型或无效引用。";
                }
                else
                {
                    List<string> details = [];
                    foreach (SeatingRule child in children)
                    {
                        if (!IsScoredRule(child)) continue;
                        RuleIssue childIssue = DescribeRuleIssue(child, visiting, depth + 1, includeDetail);
                        foreach (SeatRef seat in childIssue.Seats) AddSeatRef(issue, seat);
                        issue.EvaluatedCount += childIssue.EvaluatedCount;
                        issue.IssueCount += childIssue.IssueCount;
                        if (includeDetail && !string.IsNullOrEmpty(childIssue.Detail))
                            details.Add(RuleTree.DisplayName(child) + "：" + childIssue.Detail);
                    }
                    if (includeDetail) issue.Detail = string.Join("；", details);
                }
                visiting.Remove(key);
                ApplyRuleIssueFallback(rule, issue);
                return issue;
            }
            visiting.Remove(key);

            if (rule.TypeUnknown)
            {
                if (includeDetail) issue.Detail = "规则类型无法识别。";
                ApplyRuleIssueFallback(rule, issue);
                return issue;
            }

            switch (rule.GetEffectiveType())
            {
                case RuleType.VisionPriority:
                case RuleType.VisionPriorityReversed:
                case RuleType.HeightSort:
                    DescribeSortIssue(rule, issue);
                    break;
                case RuleType.GenderMix:
                    DescribeGenderMixIssue(rule, issue, true);
                    break;
                case RuleType.GenderAvoidMix:
                    DescribeGenderMixIssue(rule, issue, false);
                    break;
                case RuleType.GroupMix:
                    DescribeGroupIssue(rule, issue, true);
                    break;
                case RuleType.GroupConcentrate:
                    DescribeGroupIssue(rule, issue, false);
                    break;
                case RuleType.LeaderPosition:
                    DescribeLeaderIssue(rule, issue, true);
                    break;
                case RuleType.LeaderAvoidRows:
                    DescribeLeaderIssue(rule, issue, false);
                    break;
                case RuleType.GradeStratification:
                    DescribeGradeIssue(rule, issue);
                    break;
                case RuleType.DeskmateHeightLimit:
                    DescribeDeskmateMetricIssue(rule, issue, true);
                    break;
                case RuleType.DeskmateGradeBalance:
                    DescribeDeskmateMetricIssue(rule, issue, false);
                    break;
                case RuleType.AvoidOcclusion:
                    DescribeOcclusionIssue(rule, issue);
                    break;
                case RuleType.GroupLeaderRequired:
                    DescribeGroupLeaderIssue(rule, issue);
                    break;
                case RuleType.FrontBackBalance:
                    DescribeFrontBackBalanceIssue(rule, issue);
                    break;
                case RuleType.RowCompensation:
                    DescribeRowCompensationIssue(rule, issue);
                    break;
                case RuleType.SameSeatAsPrev:
                case RuleType.NotSameSeatAsPrev:
                case RuleType.SameRowAsPrev:
                case RuleType.NotSameRowAsPrev:
                case RuleType.SameColumnAsPrev:
                case RuleType.NotSameColumnAsPrev:
                case RuleType.SameAreaAsPrev:
                case RuleType.NotSameAreaAsPrev:
                case RuleType.SameDeskmateAsPrev:
                case RuleType.NotSameDeskmateAsPrev:
                case RuleType.SameEdgeAsPrev:
                case RuleType.NotSameEdgeAsPrev:
                case RuleType.SameCornerAsPrev:
                case RuleType.NotSameCornerAsPrev:
                    DescribeHistoryIssue(rule, issue);
                    break;
                case RuleType.NotBackRowConsecutive:
                case RuleType.NotFrontRowConsecutive:
                case RuleType.NotConsecutiveInSeatRange:
                    DescribeConsecutiveIssue(rule, issue);
                    break;
                case RuleType.DeskmateRepeatLimit:
                    DescribeDeskmateRepeatIssue(rule, issue);
                    break;
                case RuleType.SameRowRequired:
                case RuleType.SameRowForbidden:
                case RuleType.SameColumnRequired:
                case RuleType.SameColumnForbidden:
                case RuleType.LeftRightAdjacent:
                case RuleType.NotLeftRightAdjacent:
                case RuleType.FrontBackAdjacent:
                case RuleType.NotFrontBackAdjacent:
                case RuleType.DeskmatePair:
                case RuleType.DeskmateForbidden:
                case RuleType.DistanceLessThan:
                case RuleType.DistanceGreaterThan:
                case RuleType.DistanceAtLeast:
                case RuleType.DistanceAtMost:
                    DescribePairIssue(rule, issue);
                    break;
                case RuleType.MultiSameDesk:
                case RuleType.MultiTogether:
                case RuleType.MultiApart:
                    DescribeMultiIssue(rule, issue);
                    break;
                default:
                    DescribePositionIssue(rule, issue);
                    break;
            }
            ApplyRuleIssueFallback(rule, issue);
            return issue;
        }

        private void ApplyRuleIssueFallback(SeatingRule rule, RuleIssue issue)
        {
            if (issue.Seats.Count == 0)
            {
                RuleEvaluation cached = null;
                bool known = rule != null && !string.IsNullOrEmpty(rule.Id) && _ruleMap != null
                    && _ruleMap.TryGetValue(rule.Id, out SeatingRule mapped)
                    && ReferenceEquals(mapped, rule)
                    && _evaluationCache.TryGet(rule.Id, out cached);
                bool satisfied = known ? cached.Satisfied : EvaluateRuleExact(rule, [], 0, null).Satisfied;
                if (!satisfied)
                    foreach (Student student in GetMatchedStudents(rule)) MarkStudentSeat(student, issue);
            }
            if (!issue.IncludeDetail) issue.Detail = "";
        }

        private void DescribePositionIssue(SeatingRule rule, RuleIssue issue)
        {
            RuleType type = rule.GetEffectiveType();
            int n = GetRuleN(rule);

            if (type == RuleType.FixedPosition)
            {
                if (rule.StudentIds == null || rule.StudentIds.Count == 0) return;
                if (!GetFixedTarget(rule, out int row, out int col)) return;
                List<string> names = [];
                foreach (Student s in GetStudentsByIds(rule.StudentIds))
                {
                    Seat seat = GetStudentSeatCached(s);
                    if (seat == null || !seat.IsActive)
                    {
                        if (issue.IncludeDetail && names.Count < 4) names.Add(s.Name + " 未入座");
                        continue;
                    }
                    if (seat.Row == row && seat.Column == col) continue;
                    AddTargetSeat(rule, issue);
                    MarkStudentSeat(s, issue);
                    if (issue.IncludeDetail && names.Count < 4)
                        names.Add(s.Name + " 在" + SeatText(seat.Row, seat.Column));
                }
                if (issue.IncludeDetail && names.Count > 0)
                    issue.Detail = "应坐" + SeatText(row, col) + "，实际 " + NameExamples(names);
                return;
            }

            if (type == RuleType.NotFixedPosition)
            {
                if (!GetFixedTarget(rule, out int row, out int col)) return;
                List<string> names = [];
                foreach (Student s in GetRuleTargetStudents(rule))
                {
                    Seat seat = GetStudentSeatCached(s);
                    if (seat == null || !seat.IsActive || seat.Row != row || seat.Column != col) continue;
                    MarkStudentSeat(s, issue);
                    if (issue.IncludeDetail && names.Count < 4) names.Add(s.Name);
                }
                if (issue.IncludeDetail && names.Count > 0)
                    issue.Detail = NameExamples(names) + " 坐在禁止的" + SeatText(row, col);
                return;
            }

            if (type == RuleType.MustBeFrontRow || type == RuleType.MustBeBackRow)
            {
                bool front = type == RuleType.MustBeFrontRow;
                List<string> names = [];
                int badCount = 0;
                int placed = 0;
                foreach (Student s in GetRuleTargetStudents(rule))
                {
                    Seat seat = GetStudentSeatCached(s);
                    if (seat == null || !seat.IsActive) continue;
                    placed++;
                    bool ok = front ? seat.Row < n : seat.Row >= _classroom.Rows - n;
                    if (ok) continue;
                    badCount++;
                    MarkStudentSeat(s, issue);
                    if (issue.IncludeDetail && names.Count < 4)
                        names.Add(s.Name + " 在" + SeatText(seat.Row, seat.Column));
                }
                if (issue.IncludeDetail && badCount > 0)
                    issue.Detail = "要求全部坐在" + (front ? "前" : "后") + n + "排，"
                        + badCount + "/" + placed + " 人不在区域（" + NameExamples(names) + "）";
                return;
            }

            if (type == RuleType.NotInFrontRows || type == RuleType.NotInBackRows)
            {
                bool front = type == RuleType.NotInFrontRows;
                List<string> names = [];
                int badCount = 0;
                foreach (Student s in GetRuleTargetStudents(rule))
                {
                    Seat seat = GetStudentSeatCached(s);
                    if (seat == null || !seat.IsActive) continue;
                    bool inArea = front ? seat.Row < n : seat.Row >= _classroom.Rows - n;
                    if (!inArea) continue;
                    badCount++;
                    MarkStudentSeat(s, issue);
                    if (issue.IncludeDetail && names.Count < 4)
                        names.Add(s.Name + " 在" + SeatText(seat.Row, seat.Column));
                }
                if (issue.IncludeDetail && badCount > 0)
                    issue.Detail = "禁止坐在" + (front ? "前" : "后") + n + "排，" + badCount
                        + " 人仍在区域（" + NameExamples(names) + "）";
                return;
            }

            if (type == RuleType.MustInSeatRange || type == RuleType.NotInSeatRange
                || type == RuleType.Custom)
            {
                // 自定义备注（条件为空）不定位座位；按条件筛选的规则与“坐在座位范围”一致。
                if (type == RuleType.Custom
                    && (rule.StudentSelector != StudentSelectorType.ByCustom
                        || string.IsNullOrWhiteSpace(rule.StudentSelectorValue)))
                    return;
                bool forbidden = type == RuleType.NotInSeatRange
                    || (type == RuleType.Custom && rule.Polarity == RulePolarity.Negative);
                List<string> names = [];
                int badCount = 0;
                foreach (Student s in GetRuleTargetStudents(rule))
                {
                    Seat seat = GetStudentSeatCached(s);
                    if (seat == null || !seat.IsActive) continue;
                    bool inRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        seat.Row, seat.Column, _classroom.Rows, _classroom.Columns);
                    if (forbidden ? !inRange : inRange) continue;
                    badCount++;
                    MarkStudentSeat(s, issue);
                    if (issue.IncludeDetail && names.Count < 4)
                        names.Add(s.Name + " 在" + SeatText(seat.Row, seat.Column));
                }
                if (issue.IncludeDetail && badCount > 0)
                    issue.Detail = forbidden
                        ? "禁止进入指定座位范围，" + badCount + " 人仍在范围（" + NameExamples(names) + "）"
                        : "要求坐在指定座位范围，" + badCount + " 人在范围外（" + NameExamples(names) + "）";
                return;
            }
        }

        private void DescribeSortIssue(SeatingRule rule, RuleIssue issue)
        {
            RuleType type = rule.GetEffectiveType();
            bool byVision = type != RuleType.HeightSort;
            bool reverse = type == RuleType.VisionPriorityReversed
                || (type == RuleType.HeightSort
                    && rule.ChoiceParamIs(SeatingRule.ParamKeys.Direction, "降序"));

            List<Student> placed = [];
            List<Seat> seats = [];
            foreach (Student s in GetMatchedStudents(rule))
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                if (byVision)
                {
                    if (!double.IsFinite(s.Vision) || s.Vision <= 0) continue;
                }
                else if (s.Height <= 0)
                {
                    continue;
                }
                placed.Add(s);
                seats.Add(seat);
            }
            if (placed.Count < 2)
            {
                if (issue.IncludeDetail) issue.Detail = "有效入座学生不足 2 人，暂不计算排序满足程度。";
                return;
            }
            double minGap = GetSortMinGap(rule, byVision);
            if (placed.Count > 512 || (!issue.IncludeDetail && placed.Count > 60))
            {
                // 大规模班级：按排聚合 + 排序计数，避免 O(N²) 逆序对与 O(座位²) 线性去重。
                // 求解器热路径只收集违规座位集合，超过 60 人即走等价快速路径；
                // 60 人及以下保持原逐对轨迹，基准与确定性诊断结果不变。
                DescribeSortIssueLarge(placed, seats, byVision, reverse, minGap, issue);
                return;
            }
            double[] sortAttrs = new double[placed.Count];
            for (int i = 0; i < placed.Count; i++) sortAttrs[i] = SortAttribute(placed[i], byVision);
            int comparable = 0, badPairs = 0;
            string firstExample = null;
            HashSet<int> markedSeats = [];
            for (int i = 0; i < placed.Count; i++)
            {
                for (int j = i + 1; j < placed.Count; j++)
                {
                    double gap = sortAttrs[i] - sortAttrs[j];
                    if (Math.Abs(gap) <= minGap + 1e-9) continue;
                    comparable++;

                    bool iFirst = reverse ? gap > 0 : gap < 0;
                    Student ahead = iFirst ? placed[i] : placed[j];
                    Student behind = iFirst ? placed[j] : placed[i];
                    Seat aheadSeat = iFirst ? seats[i] : seats[j];
                    Seat behindSeat = iFirst ? seats[j] : seats[i];
                    if (behindSeat.Row >= aheadSeat.Row) continue; // 同排并列或位置正确

                    badPairs++;
                    AddMarkedSeatOnce(aheadSeat, issue, markedSeats);
                    AddMarkedSeatOnce(behindSeat, issue, markedSeats);
                    if (issue.IncludeDetail && firstExample == null)
                        firstExample = ahead.Name + "（" + SortAttrText(ahead, byVision) + "，"
                            + SeatText(aheadSeat.Row, aheadSeat.Column) + "）却在 "
                            + behind.Name + "（" + SortAttrText(behind, byVision) + "，"
                            + SeatText(behindSeat.Row, behindSeat.Column) + "）之后";
                }
            }
            issue.EvaluatedCount = comparable;
            issue.IssueCount = badPairs;
            issue.MetricLabel = "对比较逆序";
            if (comparable == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有达到“最小差异”的可比学生对，暂不构成排序约束。";
                return;
            }
            if (!issue.IncludeDetail) return;

            double orderRate = (1.0 - (double)badPairs / comparable) * 100.0;
            issue.Detail = (byVision ? "视力" : "身高") + "顺序有 " + badPairs + "/" + comparable
                + " 对比较为逆序，原始顺序率 " + orderRate.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            if (badPairs > 0) issue.Detail += "（如 " + firstExample + "）";
        }

        /// <summary>
        /// 大规模排序规则违规定位：按排维护最高/最低优先级聚合，可在 O(N + R) 内标出所有
        /// 参与逆序对的座位；需要明细时再用排序 + 树状数组在 O(N log N) 统计可比对与逆序对。
        /// 与逐对枚举口径一致（属性差超过 MinGap，高优先级学生在更后排才算逆序）。
        /// </summary>
        private void DescribeSortIssueLarge(List<Student> placed, List<Seat> seats,
            bool byVision, bool reverse, double minGap, RuleIssue issue)
        {
            int count = placed.Count;
            int rows = Math.Max(1, _classroom.Rows);
            double threshold = minGap + 1e-9;
            double[] priority = new double[count];
            for (int i = 0; i < count; i++)
            {
                double attr = SortAttribute(placed[i], byVision);
                priority[i] = reverse ? -attr : attr;
            }

            double[] rowMin = new double[rows];
            double[] rowMax = new double[rows];
            Array.Fill(rowMin, double.PositiveInfinity);
            Array.Fill(rowMax, double.NegativeInfinity);
            for (int i = 0; i < count; i++)
            {
                int row = seats[i].Row;
                if (row < 0 || row >= rows) continue;
                if (priority[i] < rowMin[row]) rowMin[row] = priority[i];
                if (priority[i] > rowMax[row]) rowMax[row] = priority[i];
            }
            double[] maxBefore = new double[rows];
            double[] minAfter = new double[rows];
            double runningMax = double.NegativeInfinity;
            for (int row = 0; row < rows; row++)
            {
                maxBefore[row] = runningMax;
                if (rowMax[row] > runningMax) runningMax = rowMax[row];
            }
            double runningMin = double.PositiveInfinity;
            for (int row = rows - 1; row >= 0; row--)
            {
                minAfter[row] = runningMin;
                if (rowMin[row] < runningMin) runningMin = rowMin[row];
            }

            HashSet<int> seenSeats = [];
            for (int i = 0; i < count; i++)
            {
                int row = seats[i].Row;
                if (row < 0 || row >= rows) continue;
                bool marked = (!double.IsNegativeInfinity(maxBefore[row])
                        && maxBefore[row] - priority[i] > threshold)
                    || (!double.IsPositiveInfinity(minAfter[row])
                        && priority[i] - minAfter[row] > threshold);
                if (!marked) continue;
                Seat seat = seats[i];
                if (!seenSeats.Add(seat.Row * 1000 + seat.Column)) continue;
                issue.Seats.Add(new SeatRef
                {
                    Row = seat.Row,
                    Column = seat.Column,
                    StudentId = placed[i].Id
                });
            }
            if (!issue.IncludeDetail) return;

            List<double> attrs = new(count);
            for (int i = 0; i < count; i++) attrs.Add(SortAttribute(placed[i], byVision));
            attrs.Sort();
            int comparable = 0;
            int start = 0;
            for (int i = 0; i < count; i++)
            {
                while (start < i && attrs[i] - attrs[start] > threshold) start++;
                comparable += start;
            }

            List<(double P, int Row)> byPriority = new(count);
            for (int i = 0; i < count; i++) byPriority.Add((priority[i], seats[i].Row));
            byPriority.Sort((a, b) =>
            {
                int compare = a.P.CompareTo(b.P);
                return compare != 0 ? compare : a.Row.CompareTo(b.Row);
            });
            int[] fenwick = new int[rows + 2];
            int added = 0;
            int badPairs = 0;
            for (int i = 0; i < count; i++)
            {
                while (added < i && byPriority[i].P - byPriority[added].P > threshold)
                {
                    int idx = byPriority[added].Row + 1;
                    for (int x = idx; x < fenwick.Length; x += x & -x) fenwick[x]++;
                    added++;
                }
                int row = byPriority[i].Row;
                int notAfter = 0;
                for (int x = row + 1; x > 0; x -= x & -x) notAfter += fenwick[x];
                badPairs += added - notAfter;
            }

            issue.EvaluatedCount = comparable;
            issue.IssueCount = badPairs;
            issue.MetricLabel = "对比较逆序";
            if (comparable == 0)
            {
                issue.Detail = "没有达到“最小差异”的可比学生对，暂不构成排序约束。";
                return;
            }
            double orderRate = (1.0 - (double)badPairs / comparable) * 100.0;
            issue.Detail = (byVision ? "视力" : "身高") + "顺序有 " + badPairs + "/" + comparable
                + " 对比较为逆序，原始顺序率 " + orderRate.ToString("0.0", CultureInfo.InvariantCulture) + "%";
            if (badPairs > 0)
            {
                string example = null;
                for (int i = 0; i < count && example == null; i++)
                {
                    int behindRow = seats[i].Row;
                    if (behindRow < 0 || behindRow >= rows) continue;
                    if (double.IsPositiveInfinity(minAfter[behindRow])) continue;
                    if (priority[i] - minAfter[behindRow] <= threshold) continue;
                    for (int j = 0; j < count; j++)
                    {
                        if (seats[j].Row <= behindRow) continue;
                        if (priority[i] - priority[j] <= threshold) continue;
                        example = placed[j].Name + "（" + SortAttrText(placed[j], byVision) + "，"
                            + SeatText(seats[j].Row, seats[j].Column) + "）却在 "
                            + placed[i].Name + "（" + SortAttrText(placed[i], byVision) + "，"
                            + SeatText(seats[i].Row, seats[i].Column) + "）之后";
                        break;
                    }
                }
                if (example != null) issue.Detail += "（如 " + example + "）";
            }
        }

        private void DescribeGenderMixIssue(SeatingRule rule, RuleIssue issue, bool requireMixed)
        {
            double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.5);
            if (target <= 0) return;
            if (target > 1) target = 1;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) return;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            int desks = 0, hit = 0;
            List<Student> deskStudents = [];
            List<Student> failingStudents = [];
            List<List<int>> groups = GetDeskGroups();
            for (int r = 0; r < _classroom.Rows; r++)
            {
                foreach (List<int> group in groups)
                {
                    if (group.Count < 2) continue;
                    deskStudents.Clear();
                    bool relevant = false;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive || seat.Student == null) continue;
                        deskStudents.Add(seat.Student);
                        if (matchedIds.Contains(seat.Student.Id)) relevant = true;
                    }
                    if (deskStudents.Count < 2 || !relevant) continue;
                    bool hasUnknown = false;
                    foreach (Student ds in deskStudents)
                        if (!IsBinaryGender(ds.Gender)) { hasUnknown = true; break; }
                    if (hasUnknown) continue;
                    desks++;
                    bool mixed = false;
                    for (int i = 0; i < deskStudents.Count && !mixed; i++)
                        for (int j = i + 1; j < deskStudents.Count; j++)
                            if (deskStudents[i].Gender != deskStudents[j].Gender) { mixed = true; break; }
                    if (requireMixed == mixed) hit++;
                    else failingStudents.AddRange(deskStudents);
                }
            }
            issue.EvaluatedCount = desks;
            issue.IssueCount = hit;
            issue.MetricLabel = "桌达标";
            if (desks == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有可评估的有效同桌，暂不计算搭配满足程度。";
                return;
            }
            int need = (int)Math.Ceiling(target * desks - 1e-9);
            if (issue.IncludeDetail)
                issue.Detail = (requireMixed ? "同桌男女搭配" : "同桌同性搭配") + "达标 " + hit + "/" + desks
                    + " 桌，要求至少 " + need + " 桌";
            if (hit >= need) return;
            foreach (Student s in failingStudents) MarkStudentSeat(s, issue);
        }

        private void DescribeGroupIssue(SeatingRule rule, RuleIssue issue, bool disperse)
        {
            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
            if (target <= 0) target = 1;

            Dictionary<string, List<Seat>> byGroup = [];
            Dictionary<string, List<Student>> studentsByGroup = [];
            foreach (Student s in GetMatchedStudents(rule))
            {
                string g = s.Group ?? "";
                if (g.Length == 0) continue;
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                if (!byGroup.ContainsKey(g))
                {
                    byGroup[g] = [];
                    studentsByGroup[g] = [];
                }
                byGroup[g].Add(seat);
                studentsByGroup[g].Add(s);
            }

            int groups = 0, bad = 0;
            string example = null;
            int rows = _classroom.Rows;
            int columns = _classroom.Columns;
            EnsureGroupHistogramBuffers(rows, columns);
            foreach (KeyValuePair<string, List<Seat>> kv in byGroup)
            {
                int count = kv.Value.Count;
                if (count < 2) continue;
                groups++;
                Array.Clear(_groupHistogramRows, 0, rows);
                Array.Clear(_groupHistogramCols, 0, columns);
                foreach (Seat seat in kv.Value)
                {
                    _groupHistogramRows[seat.Row]++;
                    _groupHistogramCols[seat.Column]++;
                }
                long pairs = (long)count * (count - 1) / 2;
                long distance = ComputeGroupManhattanDistance(rows, columns);
                double avg = pairs == 0 ? 0 : (double)distance / pairs;
                bool ok = disperse ? avg >= target : avg <= target;
                if (ok) continue;
                bad++;
                foreach (Student s in studentsByGroup[kv.Key]) MarkStudentSeat(s, issue);
                if (issue.IncludeDetail && example == null)
                    example = "小组“" + kv.Key + "”平均 " + avg.ToString("0.0") + " 格";
            }
            if (groups == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有可判定的小组（组内不足 2 人或未填写小组），按空规则视为满足";
                return;
            }
            if (bad == 0 || !issue.IncludeDetail) return;
            issue.Detail = bad + "/" + groups + " 个小组未达到"
                + (disperse ? "分散（平均距离 ≥ " : "集中（平均距离 ≤ ")
                + target + " 格）要求（如 " + example + "）";
        }

        private List<Student> GetLeaderTargets(SeatingRule rule)
        {
            List<Student> result = [];
            List<Student> matched = GetMatchedStudents(rule);
            // 只有“所有学生”使用默认干部对象；ByLeader 必须尊重 False（非班干部）等显式选择。
            if (rule.StudentSelector == StudentSelectorType.All)
            {
                foreach (Student s in matched) if (s.IsLeader) result.Add(s);
            }
            else
            {
                result.AddRange(matched);
            }
            return result;
        }

        private void DescribeLeaderIssue(SeatingRule rule, RuleIssue issue, bool front)
        {
            int n = GetRuleN(rule);
            double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.8);
            if (target < 0) target = 0;
            if (target > 1) target = 1;

            List<Student> leaders = GetLeaderTargets(rule);
            if (leaders.Count == 0) return;

            int hit = 0;
            List<string> names = [];
            foreach (Student s in leaders)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                bool ok = front ? seat.Row < n : seat.Row >= n;
                if (ok) { hit++; continue; }
                MarkStudentSeat(s, issue);
                if (issue.IncludeDetail) names.Add(s.Name + " 在" + SeatText(seat.Row, seat.Column));
            }
            int need = (int)Math.Ceiling(target * leaders.Count - 1e-9);
            if (hit >= need || !issue.IncludeDetail) return;
            issue.Detail = leaders.Count + " 名目标学生中 " + hit + " 人"
                + (front ? "在前" : "已离开前") + n + "排，要求至少 " + need
                + " 人（未达标：" + NameExamples(names) + "）";
        }

        private void DescribeGradeIssue(SeatingRule rule, RuleIssue issue)
        {
            int tiers = rule.GetParamInt(SeatingRule.ParamKeys.Tiers, 3);
            tiers = Math.Min(8, Math.Max(2, tiers));

            List<Student> placed = [];
            foreach (Student student in GetMatchedStudents(rule))
            {
                Seat seat = GetStudentSeatCached(student);
                if (seat == null || !seat.IsActive) continue;
                if (student.Grade < 0 || student.Grade > 100) continue;
                placed.Add(student);
            }
            if (placed.Count < 2) return;
            if (tiers > placed.Count) tiers = placed.Count;

            List<Student> sorted = [.. placed];
            sorted.Sort((Student a, Student b) =>
            {
                int gradeOrder = b.Grade.CompareTo(a.Grade);
                return gradeOrder != 0 ? gradeOrder : string.CompareOrdinal(a.Id, b.Id);
            });
            Dictionary<string, int> tierOf = [];
            for (int i = 0; i < sorted.Count; i++)
            {
                int tier = (int)((long)i * tiers / sorted.Count);
                if (tier >= tiers) tier = tiers - 1;
                tierOf[sorted[i].Id] = tier;
            }

            int rowsWithStudents = 0, badRows = 0;
            int worstRow = -1, worstRowCount = 0, worstFloor = 0, worstCeil = 0, worstRemainder = 0;
            int[] worstActual = null;
            double worstDeviation = -1;
            for (int row = 0; row < _classroom.Rows; row++)
            {
                int[] actual = new int[tiers];
                int rowCount = 0;
                for (int column = 0; column < _classroom.Columns; column++)
                {
                    Seat seat = _classroom.Seats[row, column];
                    if (seat == null || !seat.IsActive || seat.Student == null) continue;
                    if (!tierOf.TryGetValue(seat.Student.Id, out int tier)) continue;
                    actual[tier]++;
                    rowCount++;
                }
                if (rowCount == 0) continue;
                rowsWithStudents++;

                int minimumL1 = GetMinimumTierL1(actual, rowCount, tiers,
                    out int floor, out int ceil, out int remainder);
                double rowDeviation = minimumL1 / (2.0 * rowCount);
                if (minimumL1 > 0) badRows++;
                if (rowDeviation <= worstDeviation) continue;
                worstDeviation = rowDeviation;
                worstRow = row;
                worstRowCount = rowCount;
                worstActual = actual;
                worstFloor = floor;
                worstCeil = ceil;
                worstRemainder = remainder;
            }
            issue.EvaluatedCount = rowsWithStudents;
            issue.IssueCount = badRows;
            issue.MetricLabel = "排层分布超出最优范围";
            if (worstRow < 0 || worstActual == null) return;
            if (badRows == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "所有非空排均达到成绩层整数最优均匀分布。";
                return;
            }

            List<string> actualText = [];
            if (issue.IncludeDetail)
                foreach (int count in worstActual) actualText.Add(count.ToString());
            for (int column = 0; column < _classroom.Columns; column++)
            {
                Seat seat = _classroom.Seats[worstRow, column];
                if (seat == null || !seat.IsActive || seat.Student == null) continue;
                if (!tierOf.ContainsKey(seat.Student.Id)) continue;
                MarkSeat(seat, issue);
            }
            if (issue.IncludeDetail)
                issue.Detail = "第" + (worstRow + 1) + "排成绩层分布偏差最大（" + tiers
                    + " 层最优范围 " + worstFloor + "~" + worstCeil + " 人，其中 " + worstRemainder
                    + " 层取 " + worstCeil + "；实际 " + string.Join("/", actualText) + " 人）";
        }

        private void DescribeDeskmateMetricIssue(SeatingRule rule, RuleIssue issue, bool byHeight)
        {
            int limit = rule.GetParamInt(SeatingRule.ParamKeys.N, byHeight ? 10 : 15);
            if (limit < 0) limit = 0;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count < 2) return;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            int desks = 0, bad = 0;
            string example = null;
            List<Seat> deskSeats = [];
            List<List<int>> groups = GetDeskGroups();
            for (int r = 0; r < _classroom.Rows; r++)
            {
                foreach (List<int> group in groups)
                {
                    if (group.Count < 2) continue;
                    deskSeats.Clear();
                    int min = int.MaxValue, max = int.MinValue;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive || seat.Student == null) continue;
                        if (!matchedIds.Contains(seat.Student.Id)) continue;
                        int value = byHeight ? seat.Student.Height : seat.Student.Grade;
                        if (byHeight ? value <= 0 : (value < 0 || value > 100)) continue;
                        deskSeats.Add(seat);
                        if (value < min) min = value;
                        if (value > max) max = value;
                    }
                    if (deskSeats.Count < 2) continue;
                    desks++;
                    int diff = max - min;
                    bool ok = byHeight ? diff <= limit : diff >= limit;
                    if (ok) continue;
                    bad++;
                    foreach (Seat seat in deskSeats) MarkSeat(seat, issue);
                    if (issue.IncludeDetail && example == null && deskSeats.Count > 0)
                        example = SeatText(deskSeats[0].Row, deskSeats[0].Column) + " 差 " + diff
                            + (byHeight ? " cm" : " 分");
                }
            }
            if (desks == 0 || bad == 0 || !issue.IncludeDetail) return;
            issue.Detail = desks + " 张可判定同桌中 " + bad + " 张" + (byHeight ? "身高差超过 " : "成绩差不足 ")
                + limit + (byHeight ? " cm" : " 分") + "（如 " + example + "）";
        }

        private void DescribeOcclusionIssue(SeatingRule rule, RuleIssue issue)
        {
            int gapLimit = rule.GetParamInt(SeatingRule.ParamKeys.MaxHeightGap, 15);
            if (gapLimit < 0) gapLimit = 0;
            int lookBack = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (lookBack < 1) lookBack = 1;
            bool diagonals = rule.ChoiceParamIs(SeatingRule.ParamKeys.OcclusionMode, "含左右斜后方");

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) return;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            int checks = 0, bad = 0;
            string example = null;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    Seat backSeat = _classroom.Seats[r, c];
                    if (backSeat == null || !backSeat.IsActive || backSeat.Student == null) continue;
                    Student back = backSeat.Student;
                    if (!matchedIds.Contains(back.Id) || !back.HasHeight) continue;

                    for (int k = 1; k <= lookBack && r - k >= 0; k++)
                    {
                        int from = diagonals ? Math.Max(0, c - 1) : c;
                        int to = diagonals ? Math.Min(_classroom.Columns - 1, c + 1) : c;
                        for (int fc = from; fc <= to; fc++)
                        {
                            Seat frontSeat = _classroom.Seats[r - k, fc];
                            if (frontSeat == null || !frontSeat.IsActive || frontSeat.Student == null) continue;
                            Student front = frontSeat.Student;
                            if (!front.HasHeight) continue;
                            checks++;
                            int gap = front.Height - back.Height;
                            if (gap <= gapLimit) continue;
                            bad++;
                            MarkSeat(frontSeat, issue);
                            MarkSeat(backSeat, issue);
                            if (issue.IncludeDetail && example == null)
                                example = front.Name + "（" + front.Height + " cm）比 "
                                    + back.Name + "（" + back.Height + " cm）高 " + gap + " cm";
                        }
                    }
                }
            }
            if (bad == 0 || !issue.IncludeDetail) return;
            issue.Detail = "检查 " + checks + " 组前后排，" + bad + " 处前排遮挡后排（如 " + example + "）";
        }

        private sealed class GroupLeaderArea
        {
            public readonly List<Seat> Seats = [];
            public string Label = "";
        }

        private sealed class GroupLeaderAreaResult
        {
            public GroupLeaderArea Area;
            public readonly Dictionary<string, List<Seat>> Members = [];
            public readonly Dictionary<string, int> Leaders = [];
        }

        private sealed class GroupLeaderSummary
        {
            public readonly List<GroupLeaderAreaResult> Areas = [];
            public int EvaluatedCount;
            public int IssueCount;
            public double Deviation;
        }

        private void DescribeGroupLeaderIssue(SeatingRule rule, RuleIssue issue)
        {
            int need = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (need < 1) need = 1;
            GroupLeaderSummary summary = BuildGroupLeaderSummary(rule, issue.IncludeDetail);
            issue.EvaluatedCount = summary.EvaluatedCount;
            issue.IssueCount = summary.IssueCount;
            issue.MetricLabel = "个区域小组";
            if (summary.EvaluatedCount == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "所选座位区域内没有实际入座且填写小组的学生，暂不判定。";
                return;
            }
            if (summary.IssueCount == 0) return;

            List<string> examples = [];
            foreach (GroupLeaderAreaResult area in summary.Areas)
            {
                foreach (KeyValuePair<string, List<Seat>> kv in area.Members)
                {
                    area.Leaders.TryGetValue(kv.Key, out int have);
                    if (have >= need) continue;
                    foreach (Seat seat in kv.Value) MarkSeat(seat, issue);
                    if (issue.IncludeDetail && examples.Count < 4)
                        examples.Add(area.Area.Label + "“" + kv.Key + "”" + have + "/" + need + " 人");
                }
            }
            if (!issue.IncludeDetail) return;
            issue.Detail = summary.EvaluatedCount + " 个区域小组中 " + summary.IssueCount
                + " 个班干部不足（每组需 ≥ " + need + " 人；" + NameExamples(examples) + "）";
        }

        private GroupLeaderSummary BuildGroupLeaderSummary(SeatingRule rule, bool includeLabels = false)
        {
            GroupLeaderSummary summary = new();
            if (rule == null || _classroom == null) return summary;
            int need = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (need < 1) need = 1;

            List<Student> matched = GetMatchedStudents(rule);
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);
            if (matchedIds.Count == 0) return summary;

            double deficit = 0;
            foreach (GroupLeaderArea area in BuildGroupLeaderAreas(rule, includeLabels))
            {
                GroupLeaderAreaResult result = new() { Area = area };
                foreach (Seat seat in area.Seats)
                {
                    Student student = seat.Student;
                    if (student == null || !matchedIds.Contains(student.Id)) continue;
                    string group = student.Group ?? "";
                    if (group.Length == 0) continue;
                    if (!result.Members.ContainsKey(group))
                    {
                        result.Members[group] = [];
                        result.Leaders[group] = 0;
                    }
                    result.Members[group].Add(seat);
                    if (student.IsLeader) result.Leaders[group]++;
                }
                if (result.Members.Count == 0) continue;

                summary.Areas.Add(result);
                foreach (KeyValuePair<string, List<Seat>> kv in result.Members)
                {
                    summary.EvaluatedCount++;
                    result.Leaders.TryGetValue(kv.Key, out int have);
                    if (have >= need) continue;
                    summary.IssueCount++;
                    deficit += Math.Min(1.0, (double)(need - have) / need);
                }
            }
            if (summary.EvaluatedCount > 0) summary.Deviation = deficit / summary.EvaluatedCount;
            return summary;
        }

        private List<GroupLeaderArea> BuildGroupLeaderAreas(SeatingRule rule, bool includeLabels)
        {
            List<GroupLeaderArea> areas = [];
            if (_classroom == null || rule == null) return areas;
            List<Seat> selected = [];
            for (int row = 0; row < _classroom.Rows; row++)
            {
                for (int col = 0; col < _classroom.Columns; col++)
                {
                    Seat seat = _classroom.Seats[row, col];
                    if (seat == null || !seat.IsActive) continue;
                    if (SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        row, col, _classroom.Rows, _classroom.Columns)) selected.Add(seat);
                }
            }
            if (selected.Count == 0) return areas;

            void AddArea(List<Seat> seats)
            {
                if (seats.Count == 0) return;
                areas.Add(new GroupLeaderArea
                {
                    Label = includeLabels ? GetGroupLeaderAreaLabel(rule, seats) : ""
                });
                areas[areas.Count - 1].Seats.AddRange(seats);
            }

            if (rule.SeatRange == SeatRangeType.RowList)
            {
                HashSet<int> rows = [];
                string normalizedRange = RuleInput.NormalizeRangeSyntax(rule.SeatRangeValue);
                foreach (string part in normalizedRange.Split(','))
                    if (RuleInput.TryParseInt(part, out int row) && row >= 1 && row <= _classroom.Rows)
                        rows.Add(row - 1);
                List<int> orderedRows = [.. rows];
                orderedRows.Sort();
                foreach (int row in orderedRows)
                    AddArea(selected.FindAll(seat => seat.Row == row));
                return areas;
            }
            if (rule.SeatRange == SeatRangeType.ColumnList)
            {
                HashSet<int> columns = [];
                string normalizedRange = RuleInput.NormalizeRangeSyntax(rule.SeatRangeValue);
                foreach (string part in normalizedRange.Split(','))
                    if (RuleInput.TryParseInt(part, out int col) && col >= 1 && col <= _classroom.Columns)
                        columns.Add(col - 1);
                List<int> orderedColumns = [.. columns];
                orderedColumns.Sort();
                foreach (int col in orderedColumns)
                    AddArea(selected.FindAll(seat => seat.Column == col));
                return areas;
            }
            if (rule.SeatRange == SeatRangeType.OddRows || rule.SeatRange == SeatRangeType.EvenRows)
            {
                List<int> rows = [];
                foreach (Seat seat in selected)
                    if (!rows.Contains(seat.Row)) rows.Add(seat.Row);
                rows.Sort();
                foreach (int row in rows)
                    AddArea(selected.FindAll(seat => seat.Row == row));
                return areas;
            }
            if (rule.SeatRange == SeatRangeType.OddColumns || rule.SeatRange == SeatRangeType.EvenColumns)
            {
                List<int> columns = [];
                foreach (Seat seat in selected)
                    if (!columns.Contains(seat.Column)) columns.Add(seat.Column);
                columns.Sort();
                foreach (int col in columns)
                    AddArea(selected.FindAll(seat => seat.Column == col));
                return areas;
            }
            // 单排/单列/矩形区域/连续排段（前/后 N 排）与连续列段（左/右 N 列）各作为一个区域；
            // 之前所有落在此分支的范围都被按“行号递增连续”切成碎片，同排多个座位会被拆成多个区域。
            AddArea(selected);
            return areas;
        }

        private static string GetGroupLeaderAreaLabel(SeatingRule rule, List<Seat> seats)
        {
            if (seats.Count == 0) return rule.GetSeatRangeDesc();
            int minRow = seats[0].Row;
            int maxRow = minRow;
            int minColumn = seats[0].Column;
            int maxColumn = minColumn;
            foreach (Seat seat in seats)
            {
                minRow = Math.Min(minRow, seat.Row);
                maxRow = Math.Max(maxRow, seat.Row);
                minColumn = Math.Min(minColumn, seat.Column);
                maxColumn = Math.Max(maxColumn, seat.Column);
            }
            if (rule.SeatRange == SeatRangeType.SingleSeat)
                return SeatText(minRow, minColumn);
            if (rule.SeatRange == SeatRangeType.SingleRow || rule.SeatRange == SeatRangeType.RowList
                || rule.SeatRange == SeatRangeType.OddRows || rule.SeatRange == SeatRangeType.EvenRows)
                return "第" + (minRow + 1) + "排";
            if (rule.SeatRange == SeatRangeType.SingleColumn || rule.SeatRange == SeatRangeType.ColumnList
                || rule.SeatRange == SeatRangeType.OddColumns || rule.SeatRange == SeatRangeType.EvenColumns)
                return "第" + (minColumn + 1) + "列";
            if (rule.SeatRange == SeatRangeType.AreaRange
                || rule.SeatRange == SeatRangeType.FrontRows || rule.SeatRange == SeatRangeType.BackRows
                || rule.SeatRange == SeatRangeType.LeftColumns || rule.SeatRange == SeatRangeType.RightColumns)
                return rule.GetSeatRangeDesc();
            return minRow == maxRow
                ? "第" + (minRow + 1) + "排"
                : "第" + (minRow + 1) + "~" + (maxRow + 1) + "排";
        }

        private void DescribeFrontBackBalanceIssue(SeatingRule rule, RuleIssue issue)
        {
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (n < 1) n = 1;
            int maxDiff = rule.GetParamInt(SeatingRule.ParamKeys.MaxDiff, 1);
            if (maxDiff < 0) maxDiff = 0;
            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            int considered = 0;
            int bad = 0;
            List<string> examples = [];
            foreach (Student student in GetMatchedStudents(rule))
            {
                int front = 0;
                int back = 0;
                int seatedRounds = 0;
                Seat current = GetStudentSeatCached(student);
                if (current != null && current.IsActive)
                {
                    seatedRounds++;
                    if (current.Row <= n - 1) front++;
                    if (current.Row >= Math.Max(0, _classroom.Rows - n)) back++;
                }
                foreach (SeatingSnapshot snapshot in snapshots)
                {
                    StudentSeatPair previous = snapshot.GetStudentSeat(student.Id);
                    int rows = snapshot.Rows > 0 ? snapshot.Rows : _classroom.Rows;
                    if (previous == null || rows <= 0 || previous.Row < 0 || previous.Row >= rows) continue;
                    if (snapshot.IsSeatInactive(previous.Row, previous.Column, _classroom.Columns)) continue;
                    seatedRounds++;
                    if (previous.Row <= n - 1) front++;
                    if (previous.Row >= Math.Max(0, rows - n)) back++;
                }
                if (seatedRounds == 0) continue;
                considered++;
                int diff = Math.Abs(front - back);
                if (diff <= maxDiff) continue;
                bad++;
                MarkStudentSeat(student, issue);
                if (issue.IncludeDetail && examples.Count < 4)
                    examples.Add(student.Name + " 前" + front + "次/后" + back + "次（共" + seatedRounds + "轮）");
            }
            issue.EvaluatedCount = considered;
            issue.IssueCount = bad;
            issue.MetricLabel = "人次数差超限";
            if (considered == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有实际落座的学生，暂不计算前后排次数。";
                return;
            }
            if (!issue.IncludeDetail) return;
            issue.Detail = "已计入当前布局和 " + snapshots.Count + " 份快照；" + considered
                + " 人中 " + bad + " 人次数差超过 " + maxDiff + "（前后排范围重叠时两处都计入）";
            if (bad > 0) issue.Detail += "（如 " + NameExamples(examples) + "）";
        }

        private void DescribeRowCompensationIssue(SeatingRule rule, RuleIssue issue)
        {
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (n < 1) n = 1;
            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            List<Student> matched = GetMatchedStudents(rule);
            int checkedCount = 0;
            int bad = 0;
            List<string> examples = [];
            foreach (SeatingSnapshot snapshot in snapshots)
            {
                int rows = snapshot.Rows > 0 ? snapshot.Rows : _classroom.Rows;
                if (rows <= 0) continue;
                int backStart = Math.Max(0, rows - n);
                foreach (Student student in matched)
                {
                    Seat current = GetStudentSeatCached(student);
                    StudentSeatPair previous = snapshot.GetStudentSeat(student.Id);
                    if (current == null || !current.IsActive || previous == null || previous.Row < backStart
                        || previous.Row < 0 || previous.Row >= rows) continue;
                    if (snapshot.IsSeatInactive(previous.Row, previous.Column, _classroom.Columns)) continue;
                    checkedCount++;
                    if (current.Row < previous.Row) continue;
                    bad++;
                    MarkStudentSeat(student, issue);
                    if (issue.IncludeDetail && examples.Count < 4)
                        examples.Add(student.Name + " 历史第" + (previous.Row + 1) + "排→当前第"
                            + (current.Row + 1) + "排");
                }
            }
            issue.EvaluatedCount = checkedCount;
            issue.IssueCount = bad;
            issue.MetricLabel = "个学生轮次未前移";
            if (checkedCount == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "最近快照中没有需要补偿的后排学生，暂不判定。";
                return;
            }
            if (!issue.IncludeDetail) return;
            issue.Detail = "最近 " + snapshots.Count + " 份快照共检查 " + checkedCount
                + " 个学生轮次，" + bad + " 个未比对应历史轮次前移";
            if (bad > 0) issue.Detail += "（如 " + NameExamples(examples) + "）";
        }

        private void DescribeHistoryIssue(SeatingRule rule, RuleIssue issue)
        {
            HistoryMode mode = GetHistoryMode(rule);
            bool requireSame = IsPositiveHistoryType(rule.GetEffectiveType());
            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) return;

            int considered = 0, bad = 0;
            List<string> examples = [];
            if (snapshots.Count == 0 && requireSame)
            {
                considered = matched.Count;
                bad = matched.Count;
                foreach (Student student in matched)
                {
                    MarkStudentSeat(student, issue);
                    if (issue.IncludeDetail && examples.Count < 3) examples.Add(student.Name + " 缺少历史座位");
                }
            }
            else
            {
                SeatLayoutInfo currentLayout = null;
                Dictionary<SeatingSnapshot, SeatLayoutInfo> snapshotLayouts = null;
                string edgeOption = null, cornerOption = null;
                if (mode == HistoryMode.Edge || mode == HistoryMode.Corner)
                {
                    currentLayout = GetCurrentLayoutInfo();
                    snapshotLayouts = [];
                    foreach (SeatingSnapshot snapshot in snapshots)
                        snapshotLayouts[snapshot] = GetSnapshotLayoutInfo(snapshot);
                    if (mode == HistoryMode.Edge)
                        edgeOption = rule.GetChoiceParam(SeatingRule.ParamKeys.Edges, "左右边");
                    else
                        cornerOption = rule.GetChoiceParam(SeatingRule.ParamKeys.Corners, "四角");
                }

                Dictionary<string, long>[] seatKeyMaps = null;
                Dictionary<string, string[]>[] deskmateMaps = null;
                if (mode == HistoryMode.Seat)
                {
                    seatKeyMaps = new Dictionary<string, long>[snapshots.Count];
                    for (int i = 0; i < snapshots.Count; i++) seatKeyMaps[i] = GetHistorySeatKeys(snapshots[i]);
                }
                else if (mode == HistoryMode.Deskmate)
                {
                    deskmateMaps = new Dictionary<string, string[]>[snapshots.Count];
                    for (int i = 0; i < snapshots.Count; i++) deskmateMaps[i] = GetHistoryDeskmates(snapshots[i]);
                }

                foreach (Student student in matched)
                {
                    Seat current = GetStudentSeatCached(student);
                    if (current == null || !current.IsActive)
                    {
                        if (requireSame) { considered++; bad++; }
                        continue;
                    }
                    considered++;
                    long currentSeatKey = PackSeatKey(current.Row, current.Column);
                    bool allSame = true, anySame = false, allDifferent = true, anyDifferent = false;
                    for (int snapshotIndex = 0; snapshotIndex < snapshots.Count; snapshotIndex++)
                    {
                        SeatingSnapshot snapshot = snapshots[snapshotIndex];
                        bool same;
                        if (mode == HistoryMode.Seat)
                        {
                            Dictionary<string, long> seatKeys = seatKeyMaps[snapshotIndex];
                            same = seatKeys != null && seatKeys.TryGetValue(student.Id, out long previousSeatKey)
                                && previousSeatKey == currentSeatKey;
                        }
                        else if (mode == HistoryMode.Deskmate)
                        {
                            Dictionary<string, string[]> deskmates = deskmateMaps[snapshotIndex];
                            same = deskmates != null && deskmates.TryGetValue(student.Id, out string[] previousMates)
                                && SameDeskmateAsSnapshotFast(student.Id, current, previousMates);
                        }
                        else
                        {
                            StudentSeatPair previous = snapshot.GetStudentSeat(student.Id);
                            same = IsSameHistoryState(rule, mode, snapshot, student, current, previous,
                                currentLayout, snapshotLayouts?[snapshot], edgeOption, cornerOption);
                        }
                        if (same) anySame = true; else allSame = false;
                        if (!same) anyDifferent = true; else allDifferent = false;
                    }
                    bool satisfied = requireSame
                        ? (rule.HistoryCompareAll ? allSame : anySame)
                        : (rule.HistoryCompareAll ? allDifferent : anyDifferent);
                    if (satisfied) continue;
                    bad++;
                    MarkStudentSeat(student, issue);
                    if (issue.IncludeDetail && examples.Count < 3)
                        examples.Add(student.Name + " 在" + SeatText(current.Row, current.Column));
                }
            }

            issue.EvaluatedCount = considered;
            issue.IssueCount = bad;
            issue.MetricLabel = "人历史对比未达标";
            if (considered == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有实际落座的学生，暂不计算历史对比。";
                return;
            }
            if (!issue.IncludeDetail) return;
            issue.Detail = "已比较 " + snapshots.Count + " 份快照；" + considered + " 人中 " + bad
                + " 人未达到历史要求";
            if (bad > 0) issue.Detail += "（如 " + NameExamples(examples) + "）";
        }

        private void DescribeConsecutiveIssue(SeatingRule rule, RuleIssue issue)
        {
            RuleType type = rule.GetEffectiveType();
            bool frontRow = type == RuleType.NotFrontRowConsecutive;
            bool seatRange = type == RuleType.NotConsecutiveInSeatRange;
            int limit = rule.GetParamInt(seatRange ? SeatingRule.ParamKeys.Count : SeatingRule.ParamKeys.N, 3);
            if (limit <= 0) limit = 1;

            int considered = 0, bad = 0;
            List<string> examples = [];
            foreach (Student student in GetMatchedStudents(rule))
            {
                Seat current = GetStudentSeatCached(student);
                if (current == null || !current.IsActive) continue;
                considered++;
                bool inTarget = seatRange
                    ? SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        current.Row, current.Column, _classroom.Rows, _classroom.Columns)
                    : frontRow ? current.Row == 0 : current.Row >= _classroom.Rows - 1;
                if (!inTarget) continue;

                int consecutive = 1;
                foreach (SeatingSnapshot snapshot in _historyNewestFirst)
                {
                    StudentSeatPair previous = snapshot.GetStudentSeat(student.Id);
                    if (previous == null) break;
                    if (snapshot.IsSeatInactive(previous.Row, previous.Column, _classroom.Columns)) break;
                    bool previousInTarget;
                    if (seatRange)
                    {
                        int rows = snapshot.Rows > 0 ? snapshot.Rows : _classroom.Rows;
                        int columns = snapshot.Columns > 0 ? snapshot.Columns : _classroom.Columns;
                        previousInTarget = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                            previous.Row, previous.Column, rows, columns);
                    }
                    else
                    {
                        int rows = snapshot.Rows > 0 ? snapshot.Rows : _classroom.Rows;
                        previousInTarget = frontRow ? previous.Row == 0 : previous.Row >= rows - 1;
                    }
                    if (!previousInTarget) break;
                    consecutive++;
                    if (consecutive > limit) break;
                }
                if (consecutive <= limit) continue;
                bad++;
                MarkStudentSeat(student, issue);
                if (issue.IncludeDetail && examples.Count < 3)
                    examples.Add(student.Name + " 已连续 " + consecutive + " 次");
            }

            issue.EvaluatedCount = considered;
            issue.IssueCount = bad;
            issue.MetricLabel = "人连续次数超限";
            if (considered == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有实际入座的学生，暂不计算连续次数。";
                return;
            }
            if (!issue.IncludeDetail) return;
            issue.Detail = considered + " 人中 " + bad + " 人超过连续 " + limit + " 次上限";
            if (bad > 0) issue.Detail += "（如 " + NameExamples(examples) + "）";
        }

        private void DescribeDeskmateRepeatIssue(SeatingRule rule, RuleIssue issue)
        {
            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            if (snapshots.Count == 0) return;
            int maxRepeat = rule.GetParamInt(SeatingRule.ParamKeys.MaxRepeat, 2);
            if (maxRepeat < 1) maxRepeat = 1;
            if (maxRepeat > snapshots.Count) maxRepeat = snapshots.Count;

            int considered = 0, bad = 0;
            List<string> examples = [];
            foreach (Student student in GetMatchedStudents(rule))
            {
                Seat current = GetStudentSeatCached(student);
                if (current == null || !current.IsActive) continue;
                considered++;
                int repeat = GetMaxDeskmateRepeat(snapshots, student, current);
                if (repeat <= maxRepeat) continue;

                bad++;
                MarkStudentSeat(student, issue);
                if (_classroom.HasDeskmates)
                    foreach (int column in _classroom.GetDeskmateGroup(current.Column))
                    {
                        if (column < 0 || column >= _classroom.Columns) continue;
                        MarkSeat(_classroom.Seats[current.Row, column], issue);
                    }
                if (issue.IncludeDetail && examples.Count < 3)
                    examples.Add(student.Name + " 与同一人同桌 " + repeat + " 次");
            }

            issue.EvaluatedCount = considered;
            issue.IssueCount = bad;
            issue.MetricLabel = "人同桌重复超限";
            if (considered == 0)
            {
                if (issue.IncludeDetail) issue.Detail = "没有实际落座的学生，暂不计算同桌重复。";
                return;
            }
            if (!issue.IncludeDetail) return;
            issue.Detail = considered + " 人中 " + bad + " 人在最近 " + snapshots.Count
                + " 份快照内与同一人同桌超过 " + maxRepeat + " 次";
            if (bad > 0) issue.Detail += "（如 " + NameExamples(examples) + "）";
        }

        private void DescribePairIssue(SeatingRule rule, RuleIssue issue)
        {
            RuleType type = rule.GetEffectiveType();
            List<Seat> seats = GetPairSeats(rule);
            if (seats.Count < 2)
            {
                int targetCount = GetPairTargetCount(rule);
                if (issue.IncludeDetail && targetCount >= 2)
                    issue.Detail = "涉及 " + targetCount + " 名学生，但只有 " + seats.Count
                        + " 人已入座，无法完成两两判定";
                return;
            }

            int pairs = 0, badPairs = 0;
            string firstExample = null;
            for (int i = 0; i < seats.Count; i++)
            {
                for (int j = i + 1; j < seats.Count; j++)
                {
                    pairs++;
                    bool ok;
                    string description = null;
                    switch (type)
                    {
                        case RuleType.DistanceLessThan:
                        {
                            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
                            int dist = Math.Abs(seats[i].Row - seats[j].Row)
                                     + Math.Abs(seats[i].Column - seats[j].Column);
                            ok = dist < target;
                            if (issue.IncludeDetail && firstExample == null)
                                description = "相隔 " + dist + " 格（要求 < " + target + " 格）";
                            break;
                        }
                        case RuleType.DistanceGreaterThan:
                        {
                            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
                            int dist = Math.Abs(seats[i].Row - seats[j].Row)
                                     + Math.Abs(seats[i].Column - seats[j].Column);
                            ok = dist > target;
                            if (issue.IncludeDetail && firstExample == null)
                                description = "相隔 " + dist + " 格（要求 > " + target + " 格）";
                            break;
                        }
                        case RuleType.DistanceAtLeast:
                        {
                            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
                            if (target <= 0) target = 1;
                            int dist = Math.Abs(seats[i].Row - seats[j].Row)
                                     + Math.Abs(seats[i].Column - seats[j].Column);
                            ok = dist >= target;
                            if (issue.IncludeDetail && firstExample == null)
                                description = "相隔 " + dist + " 格（要求 ≥ " + target + " 格）";
                            break;
                        }
                        case RuleType.DistanceAtMost:
                        {
                            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
                            if (target <= 0) target = 1;
                            int dist = Math.Abs(seats[i].Row - seats[j].Row)
                                     + Math.Abs(seats[i].Column - seats[j].Column);
                            ok = dist <= target;
                            if (issue.IncludeDetail && firstExample == null)
                                description = "相隔 " + dist + " 格（要求 ≤ " + target + " 格）";
                            break;
                        }
                        default:
                        {
                            PairRelation? relation = ResolvePairRelation(type);
                            if (relation == null) return;
                            ok = CheckPair(seats[i], seats[j], relation.Value, out _);
                            if (issue.IncludeDetail && firstExample == null)
                                description = RelationDescription(relation.Value, seats[i], seats[j]);
                            break;
                        }
                    }
                    if (ok) continue;
                    badPairs++;
                    MarkSeat(seats[i], issue);
                    MarkSeat(seats[j], issue);
                    if (issue.IncludeDetail && firstExample == null)
                        firstExample = SeatStudentName(seats[i]) + " 与 " + SeatStudentName(seats[j])
                            + " " + description;
                }
            }
            if (badPairs == 0 || !issue.IncludeDetail) return;
            if (rule.PairAllRequired)
                issue.Detail = badPairs + "/" + pairs + " 对不满足（如 " + firstExample + "）";
            else if (badPairs >= pairs)
                issue.Detail = "要求至少一对满足，" + pairs + " 对均不满足（如 " + firstExample + "）";
        }

        private static PairRelation? ResolvePairRelation(RuleType type)
        {
            return type switch
            {
                RuleType.SameRowRequired => PairRelation.SameRow,
                RuleType.SameRowForbidden => PairRelation.NotSameRow,
                RuleType.SameColumnRequired => PairRelation.SameColumn,
                RuleType.SameColumnForbidden => PairRelation.NotSameColumn,
                RuleType.LeftRightAdjacent => PairRelation.LeftRightAdjacent,
                RuleType.NotLeftRightAdjacent => PairRelation.NotLeftRightAdjacent,
                RuleType.FrontBackAdjacent => PairRelation.FrontBackAdjacent,
                RuleType.NotFrontBackAdjacent => PairRelation.NotFrontBackAdjacent,
                RuleType.DeskmatePair => PairRelation.Deskmate,
                RuleType.DeskmateForbidden => PairRelation.NotDeskmate,
                _ => null,
            };
        }

        private string RelationDescription(PairRelation relation, Seat a, Seat b)
        {
            string pa = SeatText(a.Row, a.Column), pb = SeatText(b.Row, b.Column);
            return relation switch
            {
                PairRelation.SameRow => "分处" + pa + "与" + pb + "（要求同排）",
                PairRelation.NotSameRow => "都在第" + (a.Row + 1) + "排（要求不同排）",
                PairRelation.SameColumn => "分处" + pa + "与" + pb + "（要求同列）",
                PairRelation.NotSameColumn => "都在第" + (a.Column + 1) + "列（要求不同列）",
                PairRelation.LeftRightAdjacent => "分处" + pa + "与" + pb + "（要求左右相邻）",
                PairRelation.NotLeftRightAdjacent => "在" + pa + "与" + pb + "左右相邻（要求不相邻）",
                PairRelation.FrontBackAdjacent => "分处" + pa + "与" + pb + "（要求前后相邻）",
                PairRelation.NotFrontBackAdjacent => "在" + pa + "与" + pb + "前后相邻（要求不相邻）",
                PairRelation.Deskmate => "分处" + pa + "与" + pb + "（要求同桌）",
                PairRelation.NotDeskmate => "在" + pa + "与" + pb + "同桌（要求不是同桌）",
                _ => "",
            };
        }

        private void DescribeMultiIssue(SeatingRule rule, RuleIssue issue)
        {
            RuleType type = rule.GetEffectiveType();
            List<Seat> seats = GetPairSeats(rule);
            if (seats.Count < 2)
            {
                int targetCount = GetPairTargetCount(rule);
                if (issue.IncludeDetail && targetCount >= 2)
                    issue.Detail = "涉及 " + targetCount + " 名学生，但只有 " + seats.Count
                        + " 人已入座，无法完成两两判定";
                return;
            }

            int targetDistance = rule.GetParamInt(SeatingRule.ParamKeys.Distance,
                type == RuleType.MultiTogether ? 3 : 2);
            if (targetDistance <= 0) targetDistance = 1;

            int pairs = 0, badPairs = 0;
            string firstExample = null;
            for (int i = 0; i < seats.Count; i++)
            {
                for (int j = i + 1; j < seats.Count; j++)
                {
                    pairs++;
                    Seat a = seats[i], b = seats[j];
                    bool ok;
                    string description = null;
                    if (type == RuleType.MultiSameDesk)
                    {
                        ok = a.Row == b.Row && _classroom.AreDeskmates(a.Column, b.Column);
                        if (issue.IncludeDetail && firstExample == null)
                            description = "分处" + SeatText(a.Row, a.Column) + "与"
                                + SeatText(b.Row, b.Column) + "（要求同桌）";
                    }
                    else
                    {
                        int dist = Math.Abs(a.Row - b.Row) + Math.Abs(a.Column - b.Column);
                        bool together = type == RuleType.MultiTogether;
                        ok = together ? dist <= targetDistance : dist >= targetDistance;
                        if (issue.IncludeDetail && firstExample == null)
                            description = "相隔 " + dist + " 格（要求 " + (together ? "≤ " : "≥ ")
                                + targetDistance + " 格）";
                    }
                    if (ok) continue;
                    badPairs++;
                    MarkSeat(a, issue);
                    MarkSeat(b, issue);
                    if (issue.IncludeDetail && firstExample == null)
                        firstExample = SeatStudentName(a) + " 与 " + SeatStudentName(b) + " " + description;
                }
            }
            if (badPairs == 0 || !issue.IncludeDetail) return;
            if (rule.PairAllRequired)
                issue.Detail = badPairs + "/" + pairs + " 对不满足（如 " + firstExample + "）";
            else if (badPairs >= pairs)
                issue.Detail = "要求至少一对满足，" + pairs + " 对均不满足（如 " + firstExample + "）";
        }

        /// <summary>只有“男/女”才参与同桌性别类规则；其他或未填写视为未知。</summary>
        private static bool IsBinaryGender(Gender gender)
        {
            return gender == Gender.Male || gender == Gender.Female;
        }

        private bool GetFixedTarget(SeatingRule rule, out int row, out int col)
        {
            row = rule.TargetRow;
            col = rule.TargetColumn;
            return _classroom != null && row >= 0 && row < _classroom.Rows
                && col >= 0 && col < _classroom.Columns;
        }

        private void AddTargetSeat(SeatingRule rule, RuleIssue issue)
        {
            if (!GetFixedTarget(rule, out int row, out int col)) return;
            SeatRef r = new()
            {
                Row = row,
                Column = col
            };
            AddSeatRef(issue, r);
        }

        private static int GetRuleN(SeatingRule rule)
        {
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
            return n > 0 ? n : 1;
        }

        /// <summary>规则实际作用的学生：显式名单优先，否则按选择器匹配。</summary>
        private List<Student> GetRuleTargetStudents(SeatingRule rule)
        {
            bool hasIds = rule.StudentIds != null && rule.StudentIds.Count > 0;
            if (hasIds && rule.StudentSelector == StudentSelectorType.Individual)
                return GetStudentsByIds(rule.StudentIds);
            // 兼容旧文件中“所有学生 + 显式名单”的固定位置规则；
            // 其他选择器（尤其“所有学生排除…”）必须按选择器匹配，不能把排除名单当成目标名单。
            if (hasIds && rule.StudentSelector == StudentSelectorType.All)
            {
                RuleType type = rule.GetEffectiveType();
                if (type == RuleType.FixedPosition || type == RuleType.NotFixedPosition)
                    return GetStudentsByIds(rule.StudentIds);
            }
            return GetMatchedStudents(rule);
        }

        private void AddSeatRef(RuleIssue issue, SeatRef item)
        {
            if (issue.SeatKeys != null)
            {
                if (!issue.SeatKeys.Add((item.Row, item.Column, item.StudentId))) return;
                issue.Seats.Add(item);
                return;
            }
            List<SeatRef> seats = issue.Seats;
            if (seats.Count <= 16)
            {
                foreach (SeatRef existing in seats)
                {
                    if (existing.Row == item.Row && existing.Column == item.Column
                        && existing.StudentId == item.StudentId) return;
                }
                seats.Add(item);
                return;
            }
            int capacityHint = Math.Min(512, Math.Max(32, _students.Count + 2));
            HashSet<(int Row, int Column, string StudentId)> keys = new(capacityHint);
            foreach (SeatRef existing in seats)
                keys.Add((existing.Row, existing.Column, existing.StudentId));
            if (!keys.Add((item.Row, item.Column, item.StudentId))) return;
            issue.SeatKeys = keys;
            seats.Add(item);
        }
        /// <summary>
        /// 当前实际参与评价的规则集合：顶层规则及启用规则组可达的子规则。
        /// 已停用规则组内的子规则、未被引用的“仅作子规则”规则不参与预检，避免对无效分支报警。
        /// </summary>
        private HashSet<SeatingRule> CollectActiveRulesForPreflight()
        {
            HashSet<SeatingRule> active = [];
            HashSet<string> visited = new(StringComparer.Ordinal);
            void Mark(SeatingRule rule)
            {
                if (rule == null || !rule.IsEnabled) return;
                string key = rule.Id ?? "";
                if (key.Length > 0 && !visited.Add(key)) return;
                active.Add(rule);
                if (!(rule.IsComposite || IsCompositeType(rule.RuleType))) return;
                if (rule.ChildRuleIds == null) return;
                foreach (string childId in rule.ChildRuleIds)
                {
                    if (!string.IsNullOrEmpty(childId) && _ruleMap.TryGetValue(childId, out SeatingRule child))
                        Mark(child);
                }
            }

            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !rule.IsEnabled) continue;
                if (string.IsNullOrEmpty(rule.Id))
                {
                    active.Add(rule);
                    continue;
                }
                if (IsStandaloneRule(rule)) Mark(rule);
            }
            return active;
        }

        public List<string> CollectPreflightMessages()
        {
            PrepareEvaluation();
            List<string> messages = [];
            Dictionary<string, HashSet<string>> seatClaims = [];
            Dictionary<string, HashSet<string>> studentSeats = [];
            Dictionary<string, HashSet<string>> movableSeatClaims = [];
            Dictionary<string, HashSet<string>> movableStudentSeats = [];
            Dictionary<string, List<SeatingRule>> hardSeatRulesByKey = [];
            Dictionary<string, List<SeatingRule>> hardStudentRulesById = [];
            Dictionary<string, List<SeatingRule>> movableSeatRulesByKey = [];
            Dictionary<string, List<SeatingRule>> movableStudentRulesById = [];
            HashSet<string> mandatoryHardIds = [];
            foreach (SeatingRule rule in CollectMandatoryHardRules()) mandatoryHardIds.Add(rule.Id);

            EnsureGraph();
            HashSet<SeatingRule> activeRules = CollectActiveRulesForPreflight();
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !IsStandaloneRule(rule) || !RuleTree.IsCompositeRule(rule)) continue;
                if (RuleTree.GetSubtreeMaxDepth(_rules, rule, child => child != null && IsScoredRule(child))
                    > RuleTree.MaxDepth)
                {
                    messages.Add("规则组“" + SafeSentence(rule) + "”的嵌套超过 " + RuleTree.MaxDepth
                        + " 层，超过部分将按未满足处理，请精简规则链。");
                }
            }
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !activeRules.Contains(rule)) continue;
                RuleType type = rule.GetEffectiveType();

                if (string.IsNullOrEmpty(rule.Id))
                {
                    messages.Add("规则 ID 为空，将被忽略且不参与评分：" + SafeSentence(rule));
                    continue;
                }
                if (rule.TypeUnknown)
                {
                    messages.Add(IsStandaloneRule(rule)
                        ? "规则类型无法识别，将不参与评分：" + SafeSentence(rule)
                        : "规则类型无法识别，所在规则组将按未满足处理：" + SafeSentence(rule));
                    continue;
                }

                bool composite = rule.IsComposite || IsCompositeType(rule.RuleType);
                if (!composite && !rule.TypeUnknown && IsCustomNote(rule))
                    continue;

                if (!composite && rule.StudentSelector == StudentSelectorType.ByCustom)
                {
                    if (!StudentCondition.TryParse(rule.StudentSelectorValue, out _, out string error))
                        messages.Add("自定义条件无法解析：" + error + "（规则：" + SafeSentence(rule) + "）");
                }
                else if (!composite)
                {
                    string selectorProblem = GetSelectorFormatProblem(rule);
                    if (selectorProblem != null)
                        messages.Add(selectorProblem + "：" + SafeSentence(rule));
                }

                if (!composite && RuleInput.UsesSeatRange(type))
                {
                    if (!RuleInput.ValidateSeatRange(rule.SeatRange, rule.SeatRangeValue,
                        _classroom == null ? 0 : _classroom.Rows,
                        _classroom == null ? 0 : _classroom.Columns, out string seatRangeProblem))
                    {
                        messages.Add("座位范围输入有误（" + seatRangeProblem + "）：" + SafeSentence(rule));
                    }
                }
                if (!composite && !RuleInput.ValidateParams(rule, out string paramProblem))
                    messages.Add("规则参数输入有误（" + paramProblem + "）：" + SafeSentence(rule));

                if (rule.StudentSelector == StudentSelectorType.Individual)
                {
                    if (rule.StudentIds == null || rule.StudentIds.Count == 0)
                        messages.Add("按名单指定学生的规则名单为空，将按未满足处理：" + SafeSentence(rule));
                    else
                    {
                        int missing = RuleInput.CountMissingStudentIds(rule.StudentIds, _students);
                        if (missing > 0 || rule.HasInvalidStudentReferences)
                            messages.Add("规则“" + SafeSentence(rule) + "”包含不存在或无效的学生引用，将按未满足处理。");
                    }
                }
                else if (rule.StudentSelector == StudentSelectorType.AllExcept)
                {
                    if (rule.StudentIds == null || rule.StudentIds.Count == 0)
                        messages.Add("“所有学生（排除指定）”的排除名单为空：" + SafeSentence(rule));
                    else
                    {
                        int missing = RuleInput.CountMissingStudentIds(rule.StudentIds, _students);
                        if (missing > 0 || rule.HasInvalidStudentReferences)
                            messages.Add("规则“" + SafeSentence(rule) + "”的排除名单包含不存在或无效的学生引用（已忽略）："
                                + SafeSentence(rule));
                    }
                }
                else if (rule.StudentSelector == StudentSelectorType.All
                    && ((rule.StudentIds != null && rule.StudentIds.Count > 0)
                        || (!composite && rule.HasInvalidStudentReferences)))
                {
                    int missing = rule.StudentIds == null ? 0
                        : RuleInput.CountMissingStudentIds(rule.StudentIds, _students);
                    if (missing > 0 || rule.HasInvalidStudentReferences)
                        messages.Add("规则“" + SafeSentence(rule) + "”的显式名单包含不存在或无效的学生引用，将按未满足处理。");
                }
                if (composite)
                {
                    if (rule.HasInvalidCompositeReferences)
                        messages.Add("规则组“" + SafeSentence(rule) + "”加载时清理过无效子规则，将按未满足处理。");
                    if (rule.ChildRuleIds == null || rule.ChildRuleIds.Count == 0)
                        messages.Add("规则组没有任何子规则：" + SafeSentence(rule));
                    else
                    {
                        HashSet<string> seenChildren = new(StringComparer.Ordinal);
                        foreach (string childId in rule.ChildRuleIds)
                        {
                            if (string.IsNullOrEmpty(childId))
                                messages.Add("规则组“" + SafeSentence(rule) + "”包含空子规则 ID，将按未满足处理。");
                            else if (!seenChildren.Add(childId) || childId == rule.Id)
                                messages.Add("规则组“" + SafeSentence(rule) + "”包含重复或自引用的子规则，将按未满足处理。");
                            else if (!_ruleMap.TryGetValue(childId, out SeatingRule child))
                                messages.Add("规则组“" + SafeSentence(rule) + "”引用了不存在的子规则（" + childId + "），将按未满足处理。");
                            else if (child.TypeUnknown)
                                messages.Add("规则组“" + SafeSentence(rule) + "”包含无法识别类型的子规则（" + childId + "），将按未满足处理。");
                        }
                    }
                }

                RuleTypeInfo info = RuleCatalog.Get(type);
                if (info != null && info.Subject == RuleSubjectKind.StudentPair
                    && rule.StudentSelector == StudentSelectorType.Individual
                    && CountDistinctIds(rule.StudentIds) < 2)
                {
                    messages.Add("两人关系规则至少需要 2 名学生：" + SafeSentence(rule));
                }

                if (type == RuleType.FixedPosition
                    && rule.StudentSelector != StudentSelectorType.Individual
                    && !rule.HasInvalidStudentReferences
                    && CountDistinctIds(rule.StudentIds) == 0)
                {
                    messages.Add("固定座位规则没有指定学生，将被忽略：" + SafeSentence(rule));
                }

                if (type != RuleType.FixedPosition || _classroom == null) continue;
                int row = rule.TargetRow;
                int col = rule.TargetColumn;
                if (row < 0 || col < 0)
                {
                    string scope = mandatoryHardIds.Contains(rule.Id) ? "硬约束" : "软约束或非必经分支";
                    messages.Add(scope + "固定座位未指定有效的排号或列号：" + SafeSentence(rule));
                    continue;
                }
                if (row >= _classroom.Rows || col >= _classroom.Columns)
                {
                    string scope = mandatoryHardIds.Contains(rule.Id) ? "硬约束" : "软约束或非必经分支";
                    messages.Add(scope + "固定座位超出教室范围（第" + (row + 1) + "排第" + (col + 1) + "列）：" + SafeSentence(rule));
                    continue;
                }
                Seat target = _classroom.Seats[row, col];
                if (target == null || !target.IsActive)
                {
                    string scope = mandatoryHardIds.Contains(rule.Id) ? "硬约束" : "软约束或非必经分支";
                    messages.Add(scope + "固定座位已停用（第" + (row + 1) + "排第" + (col + 1) + "列）：" + SafeSentence(rule));
                    continue;
                }
                if (rule.StudentIds == null) continue;
                bool mandatory = mandatoryHardIds.Contains(rule.Id);
                Dictionary<string, HashSet<string>> claims = mandatory ? seatClaims : movableSeatClaims;
                Dictionary<string, HashSet<string>> studentClaims = mandatory ? studentSeats : movableStudentSeats;
                Dictionary<string, List<SeatingRule>> claimRules = mandatory ? hardSeatRulesByKey : movableSeatRulesByKey;
                Dictionary<string, List<SeatingRule>> studentClaimRules = mandatory
                    ? hardStudentRulesById : movableStudentRulesById;
                string seatKey = row + ":" + col;
                if (!claims.TryGetValue(seatKey, out HashSet<string> claimed))
                {
                    claimed = new HashSet<string>(StringComparer.Ordinal);
                    claims[seatKey] = claimed;
                }
                foreach (string id in rule.StudentIds)
                {
                    if (string.IsNullOrEmpty(id)) continue;
                    claimed.Add(id);
                    AddPreflightRuleReference(claimRules, seatKey, rule);
                    if (!studentClaims.TryGetValue(id, out HashSet<string> seatsForStudent))
                    {
                        seatsForStudent = new HashSet<string>(StringComparer.Ordinal);
                        studentClaims[id] = seatsForStudent;
                    }
                    seatsForStudent.Add(seatKey);
                    AddPreflightRuleReference(studentClaimRules, id, rule);
                }
            }

            foreach (KeyValuePair<string, HashSet<string>> kv in seatClaims)
            {
                if (kv.Value.Count <= 1) continue;
                List<string> studentNames = [];
                foreach (string id in kv.Value) studentNames.Add(FindStudentDisplayName(id));
                messages.Add("硬约束同一个座位被多名学生固定（" + DescribeSeatKey(kv.Key) + "）："
                    + NameExamples(studentNames) + "（规则："
                    + DescribePreflightRules(hardSeatRulesByKey, kv.Key) + "），无法同时满足。");
            }
            foreach (KeyValuePair<string, HashSet<string>> kv in studentSeats)
            {
                if (kv.Value.Count <= 1) continue;
                messages.Add("同一名学生“" + FindStudentDisplayName(kv.Key)
                    + "”被多条硬性固定位置规则同时固定到 " + DescribeSeatKeys(kv.Value)
                    + "（规则：" + DescribePreflightRules(hardStudentRulesById, kv.Key)
                    + "），无法同时满足，请只保留一条。");
            }
            foreach (KeyValuePair<string, HashSet<string>> kv in movableSeatClaims)
            {
                if (kv.Value.Count <= 1) continue;
                List<string> studentNames = [];
                foreach (string id in kv.Value) studentNames.Add(FindStudentDisplayName(id));
                messages.Add("软约束或非必经分支的多个固定位置规则共用" + DescribeSeatKey(kv.Key) + "："
                    + NameExamples(studentNames) + "（规则："
                    + DescribePreflightRules(movableSeatRulesByKey, kv.Key) + "）；学生仍可移动，不会锁定可行域，仅影响评分。");
            }
            foreach (KeyValuePair<string, HashSet<string>> kv in movableStudentSeats)
            {
                if (kv.Value.Count <= 1) continue;
                messages.Add("同一名学生“" + FindStudentDisplayName(kv.Key)
                    + "”存在多条软约束或非必经分支的固定位置规则，分别固定到 " + DescribeSeatKeys(kv.Value)
                    + "（规则：" + DescribePreflightRules(movableStudentRulesById, kv.Key)
                    + "）；学生仍可移动，仅影响评分。");
            }

            List<Seat> preflightActiveSeats = [];
            if (_classroom != null)
            {
                for (int row = 0; row < _classroom.Rows; row++)
                {
                    for (int col = 0; col < _classroom.Columns; col++)
                    {
                        Seat seat = _classroom.Seats[row, col];
                        if (seat != null && seat.IsActive) preflightActiveSeats.Add(seat);
                    }
                }
            }

            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !activeRules.Contains(rule) || !IsScoredRule(rule)) continue;
                RuleType type = rule.GetEffectiveType();
                bool positiveConstraint = type == RuleType.MustInSeatRange
                    || type == RuleType.MustBeFrontRow || type == RuleType.MustBeBackRow;
                bool negativeConstraint = type == RuleType.NotInSeatRange
                    || type == RuleType.NotInFrontRows || type == RuleType.NotInBackRows
                    || type == RuleType.NotFixedPosition;
                bool customRange = type == RuleType.Custom
                    && rule.StudentSelector == StudentSelectorType.ByCustom
                    && !string.IsNullOrWhiteSpace(rule.StudentSelectorValue);
                if (customRange)
                {
                    if (rule.Polarity == RulePolarity.Negative) negativeConstraint = true;
                    else positiveConstraint = true;
                }
                if (!positiveConstraint && !negativeConstraint) continue;
                // “按所在区域”选择器的对象由最终座位布局动态决定，不能用排座前的当前座位
                // 统计目标人数并推断容量冲突，否则可能误报“无法同时满足”；与诊断静态冲突口径一致跳过。
                if (rule.StudentSelector == StudentSelectorType.ByArea) continue;
                int matched = GetRuleTargetStudents(rule).Count;
                if (matched == 0 || _classroom == null) continue;
                int frontBackN = type == RuleType.MustBeFrontRow || type == RuleType.NotInFrontRows
                    || type == RuleType.MustBeBackRow || type == RuleType.NotInBackRows
                    ? Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3)) : 0;
                int targetRow = rule.TargetRow;
                int targetCol = rule.TargetColumn;
                bool validTarget = targetRow >= 0 && targetRow < _classroom.Rows
                    && targetCol >= 0 && targetCol < _classroom.Columns;
                int active = 0;
                foreach (Seat seat in preflightActiveSeats)
                {
                    int row = seat.Row;
                    int col = seat.Column;
                    bool allowed;
                    if (type == RuleType.MustInSeatRange || type == RuleType.NotInSeatRange
                        || type == RuleType.Custom)
                    {
                        bool inRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                            row, col, _classroom.Rows, _classroom.Columns);
                        bool forbiddenSeat = type == RuleType.NotInSeatRange
                            || (type == RuleType.Custom && rule.Polarity == RulePolarity.Negative);
                        allowed = forbiddenSeat ? !inRange : inRange;
                    }
                    else if (type == RuleType.MustBeFrontRow || type == RuleType.NotInFrontRows)
                    {
                        bool inRange = row < frontBackN;
                        allowed = type == RuleType.MustBeFrontRow ? inRange : !inRange;
                    }
                    else if (type == RuleType.MustBeBackRow || type == RuleType.NotInBackRows)
                    {
                        bool inRange = row >= _classroom.Rows - frontBackN;
                        allowed = type == RuleType.MustBeBackRow ? inRange : !inRange;
                    }
                    else
                    {
                        allowed = validTarget && (row != targetRow || col != targetCol);
                    }
                    if (allowed) active++;
                }
                if (matched <= active) continue;
                string scope = mandatoryHardIds.Contains(rule.Id) ? "硬约束" : "软约束或非必经分支";
                if (positiveConstraint)
                {
                    if (mandatoryHardIds.Contains(rule.Id))
                    {
                        messages.Add("硬约束“" + SafeSentence(rule) + "”要求 " + matched
                            + " 名学生进入范围，但有效座位只有 " + active + " 个，无法同时满足。");
                    }
                    else
                    {
                        messages.Add("软约束或非必经分支“" + SafeSentence(rule) + "”涉及 " + matched
                            + " 名学生，但有效座位只有 " + active + " 个；不会限制可行域，将作为评分偏差处理。");
                    }
                }
                else if (mandatoryHardIds.Contains(rule.Id))
                {
                    messages.Add("硬约束“" + SafeSentence(rule) + "”涉及 " + matched
                        + " 名学生，但满足限制的有效座位只有 " + active + " 个，无法同时满足。");
                }
                else
                {
                    messages.Add(scope + "“" + SafeSentence(rule) + "”涉及 " + matched
                        + " 名学生，但满足限制的有效座位只有 " + active + " 个；不会限制可行域，将作为评分偏差处理。");
                }
            }

            Dictionary<string, List<SeatingRule>> duplicateGroups = [];
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !IsStandaloneRule(rule) || !IsScoredRule(rule)
                    || rule.IsComposite || IsCompositeType(rule.RuleType)) continue;
                string signature = GetRuleSignature(rule);
                if (!duplicateGroups.TryGetValue(signature, out List<SeatingRule> group))
                {
                    group = [];
                    duplicateGroups[signature] = group;
                }
                group.Add(rule);
            }
            foreach (List<SeatingRule> group in duplicateGroups.Values)
            {
                if (group.Count < 2) continue;
                if (group.Count == 2)
                {
                    messages.Add("规则“" + RuleTree.DisplayName(group[0]) + "”与“"
                        + RuleTree.DisplayName(group[1])
                        + "”的判定条件完全相同，会同时满足或同时未满足；已保留全部规则，请确认是否需要重复统计。");
                    continue;
                }
                List<string> names = [];
                int shown = Math.Min(group.Count, 5);
                for (int i = 0; i < shown; i++) names.Add("“" + RuleTree.DisplayName(group[i]) + "”");
                string joined = string.Join("、", names) + (group.Count > shown ? " 等" : "");
                messages.Add("规则" + joined + "（共 " + group.Count
                    + " 条）的判定条件完全相同，会同时满足或同时未满足；已保留全部规则，请确认是否需要重复统计。");
            }

            // 同桌性别搭配：仅在规则覆盖全体学生且没有未知性别时，按当前座位结构估算不可行提示。
            // 子集选择器会被同桌上的其他学生影响（例如只选男生，仍可能与未选中的女生同桌），
            // 按所选子集人数下“永远无法达到”的结论可能误报；按区域选择器还会随座位位置变化。
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !activeRules.Contains(rule) || RuleTree.IsCompositeRule(rule)) continue;
                if (rule.GetEffectiveType() != RuleType.GenderMix) continue;
                double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.5);
                if (target <= 0) continue;
                if (target > 1) target = 1;
                List<Student> matched = GetMatchedStudents(rule);
                HashSet<string> matchedIds = [];
                foreach (Student student in matched)
                    if (student != null) matchedIds.Add(student.Id);
                if (rule.StudentSelector == StudentSelectorType.ByArea
                    || matchedIds.Count != _students.Count || _students.Count == 0)
                    continue;

                int boys = 0, girls = 0;
                bool hasNonBinary = false;
                foreach (Student student in _students)
                {
                    if (student == null) { hasNonBinary = true; break; }
                    if (!IsBinaryGender(student.Gender)) { hasNonBinary = true; break; }
                    if (student.Gender == Gender.Male) boys++;
                    else girls++;
                }
                // 未填/其他性别的同桌会被跳过整桌，可能让比例自动达标，无法给出可靠上限。
                if (hasNonBinary || boys + girls == 0) continue;

                int minCountedDesks = EstimateMinimumCountedDesksForGenderMix(boys + girls);
                // 可把学生分散到单人桌/空桌而不形成任何计入统计的同桌时，规则会直接视为满足。
                if (minCountedDesks <= 0) continue;
                if (boys == 0 || girls == 0)
                {
                    messages.Add("规则“" + SafeSentence(rule) + "”要求同桌异性搭配，但所选学生只有单一性别，"
                        + "按当前座位结构至少会形成 " + minCountedDesks + " 张同桌，该比例永远无法达到；"
                        + "请调整比例或改用其他规则。");
                    continue;
                }
                double achievable = Math.Min(1.0, (double)Math.Min(boys, girls) / minCountedDesks);
                if (target > achievable + 1e-9)
                {
                    messages.Add("规则“" + SafeSentence(rule) + "”的目标比例为 "
                        + (int)Math.Round(target * 100) + "%，但按当前男（" + boys + "）/女（" + girls
                        + "）人数与当前座位结构（至少 " + minCountedDesks + " 张同桌），比例最高约能达到 "
                        + (int)Math.Round(achievable * 100)
                        + "%；目标可能永远无法完全满足，可适当调低比例。");
                }
            }

            // 两两关系规则人数较多时不再截断（避免漏判硬约束），但预检提示计算量较大。
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !activeRules.Contains(rule)) continue;
                RuleTypeInfo info = RuleCatalog.Get(rule.GetEffectiveType());
                if (info == null || info.Subject != RuleSubjectKind.StudentPair) continue;
                int matched = GetPairTargetCount(rule);
                if (matched > MaxPairSubject)
                {
                    messages.Add("规则“" + SafeSentence(rule) + "”涉及 " + matched
                        + " 人，将完整检查全部两两组合（计算量较大）。");
                }
            }
            return messages;
        }

        private static void AddPreflightRuleReference(Dictionary<string, List<SeatingRule>> map,
            string key, SeatingRule rule)
        {
            if (!map.TryGetValue(key, out List<SeatingRule> rules))
            {
                rules = [];
                map[key] = rules;
            }
            if (!rules.Contains(rule)) rules.Add(rule);
        }

        private string FindStudentDisplayName(string studentId)
        {
            if (!string.IsNullOrEmpty(studentId) && _students != null)
            {
                foreach (Student student in _students)
                {
                    if (student == null || student.Id != studentId) continue;
                    return string.IsNullOrWhiteSpace(student.Name) ? studentId : student.Name;
                }
            }
            return string.IsNullOrEmpty(studentId) ? "未知学生" : studentId;
        }

        private static string DescribeSeatKey(string key)
        {
            string[] parts = (key ?? "").Split(':');
            if (parts.Length == 2 && int.TryParse(parts[0], out int row)
                && int.TryParse(parts[1], out int col))
                return SeatText(row, col);
            return key ?? "";
        }

        private static string DescribeSeatKeys(IEnumerable<string> keys)
        {
            List<(int Row, int Col)> seats = [];
            foreach (string key in keys)
            {
                string[] parts = (key ?? "").Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int row)
                    || !int.TryParse(parts[1], out int col)) continue;
                seats.Add((row, col));
            }
            seats.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));
            List<string> texts = [];
            foreach ((int row, int col) in seats) texts.Add(SeatText(row, col));
            return string.Join("、", texts);
        }

        private static string DescribePreflightRules(Dictionary<string, List<SeatingRule>> map, string key)
        {
            if (!map.TryGetValue(key, out List<SeatingRule> rules) || rules.Count == 0) return "未命名规则";
            List<string> names = [];
            foreach (SeatingRule rule in rules)
            {
                string name = RuleTree.DisplayName(rule);
                if (string.IsNullOrWhiteSpace(name)) name = "未命名规则";
                if (!names.Contains(name)) names.Add(name);
            }
            return NameExamples(names);
        }

        /// <summary>
        /// 在“每桌可只坐 1 人而不计入性别搭配统计”的前提下，估算全班人数至少会形成多少张
        /// 计入统计的同桌（每桌 ≥ 2 人）。优先把多余学生塞进容量最大的桌以尽量减少桌数，
        /// 结果只作为不可行预检的保守分母，不会低估实际同桌数。
        /// </summary>
        private int EstimateMinimumCountedDesksForGenderMix(int studentCount)
        {
            if (_classroom == null || studentCount <= 0) return 0;
            int activeSeats = _classroom.GetActiveSeatCount();
            List<List<int>> groups = GetDeskGroups();
            List<int> extraCapacities = [];
            int totalGroupSeats = 0;
            int uncountedSeats = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                HashSet<int> usedColumns = [];
                foreach (List<int> group in groups)
                {
                    if (group == null) continue;
                    int cap = 0;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns || usedColumns.Contains(c)) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive) continue;
                        usedColumns.Add(c);
                        cap++;
                    }
                    totalGroupSeats += cap;
                    if (cap >= 2) extraCapacities.Add(cap - 1);
                    else if (cap == 1) uncountedSeats++;
                }
            }
            if (activeSeats > totalGroupSeats) uncountedSeats += activeSeats - totalGroupSeats;
            // 每张同桌先免费容纳 1 人；剩余学生必须进入计入统计的同桌，每桌最多再容纳 cap-1 人。
            int freeSeats = uncountedSeats + extraCapacities.Count;
            int remaining = studentCount - freeSeats;
            if (remaining <= 0) return 0;
            extraCapacities.Sort((a, b) => b.CompareTo(a));
            int countedDesks = 0;
            foreach (int extra in extraCapacities)
            {
                if (remaining <= 0) break;
                remaining -= extra;
                countedDesks++;
            }
            return countedDesks;
        }

        public List<SeatingRule> CollectMandatoryHardRules()
        {
            List<SeatingRule> result = [];
            Dictionary<string, SeatingRule> map = [];
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || string.IsNullOrEmpty(rule.Id)) continue;
                map[rule.Id] = rule;
            }
            HashSet<string> collected = [];
            foreach (SeatingRule rule in _rules)
            {
                if (rule == null || !IsStandaloneRule(rule)) continue;
                CollectMandatoryHardRules(rule, map, result, collected, [],
                    rule.Priority == RulePriority.Hard);
            }
            return result;
        }

        private void CollectMandatoryHardRules(SeatingRule rule, Dictionary<string, SeatingRule> map,
            List<SeatingRule> result, HashSet<string> collected, HashSet<string> visited,
            bool effectiveHard)
        {
            if (rule == null || !rule.IsEnabled || !effectiveHard) return;
            string key = rule.Id ?? "";
            if (!visited.Add(key)) return;
            bool composite = rule.IsComposite || IsCompositeType(rule.RuleType);
            if (!composite)
            {
                if (collected.Add(key)) result.Add(rule);
                return;
            }
            CompositeOperator op = ResolveCompositeOperator(rule);
            if (op != CompositeOperator.And || rule.ChildRuleIds == null) return;
            foreach (string childId in rule.ChildRuleIds)
            {
                if (childId != null && map.TryGetValue(childId, out SeatingRule child))
                    CollectMandatoryHardRules(child, map, result, collected, visited, effectiveHard);
            }
        }

        private string GetRuleSignature(SeatingRule rule)
        {
            return rule.GetSemanticSignature();
        }

        /// <summary>
        /// 预检：按规则类型统计因学生缺字段而会被跳过的人数。
        /// 返回字典 Key 为规则类型中文名，Value 为跳过学生数量（多条规则同类型会累加）。
        /// </summary>
        public Dictionary<string, int> CollectMissingFieldStats()
        {
            Dictionary<string, int> stats = [];
            if (_rules == null) return stats;
            PrepareEvaluation();

            HashSet<SeatingRule> visited = [];
            foreach (SeatingRule rule in _rules)
            {
                if (!IsStandaloneRule(rule) || !IsScoredRule(rule)) continue;
                CollectMissingFieldStats(rule, stats, visited);
            }
            return stats;
        }

        private void CollectMissingFieldStats(SeatingRule rule, Dictionary<string, int> stats,
            HashSet<SeatingRule> visited)
        {
            if (rule == null || !rule.IsEnabled || rule.TypeUnknown || !visited.Add(rule)) return;
            if (rule.IsComposite || IsCompositeType(rule.RuleType))
            {
                if (rule.ChildRuleIds == null) return;
                foreach (string childId in rule.ChildRuleIds)
                    if (!string.IsNullOrEmpty(childId) && _ruleMap.TryGetValue(childId, out SeatingRule child))
                        CollectMissingFieldStats(child, stats, visited);
                return;
            }

            RuleType type = rule.GetEffectiveType();
            List<Student> matched = GetMatchedStudents(rule);
            int skipped = 0;
            string key = null;
            switch (type)
            {
                case RuleType.VisionPriority:
                case RuleType.VisionPriorityReversed:
                    key = "视力排序";
                    foreach (Student student in matched)
                        if (!double.IsFinite(student.Vision) || student.Vision <= 0) skipped++;
                    break;
                case RuleType.GenderMix:
                case RuleType.GenderAvoidMix:
                    key = "男女搭配";
                    foreach (Student student in matched)
                        if (!IsBinaryGender(student.Gender)) skipped++;
                    break;
                case RuleType.GroupMix:
                case RuleType.GroupConcentrate:
                case RuleType.GroupLeaderRequired:
                    key = "小组规则";
                    foreach (Student student in matched)
                        if (string.IsNullOrEmpty(student.Group)) skipped++;
                    break;
                case RuleType.DeskmateGradeBalance:
                case RuleType.GradeStratification:
                    key = "成绩规则";
                    foreach (Student student in matched)
                        if (student.Grade < 0 || student.Grade > 100) skipped++;
                    break;
                case RuleType.HeightSort:
                case RuleType.DeskmateHeightLimit:
                case RuleType.AvoidOcclusion:
                    key = "身高规则";
                    foreach (Student student in matched)
                        if (!student.HasHeight) skipped++;
                    break;
            }

            if (key == null || skipped == 0) return;
            stats.TryGetValue(key, out int existing);
            stats[key] = existing + skipped;
        }

        /// <summary>
        /// 判断单条规则是否满足（界面里显示“是否满足”用；组合规则会递归判断子规则）
        /// </summary>
        public bool EvaluateRule(SeatingRule rule)
        {
            if (rule == null) return true;
            PrepareEvaluation();
            return EvaluateRuleExact(rule, [], 0, null).Satisfied;
        }

        /// <summary>解析单条规则的量化满足程度；严格规则仍保留二值达标判定。</summary>
        public RuleAnalysis AnalyzeRule(SeatingRule rule)
        {
            return AnalyzeRuleCore(rule, false);
        }

        /// <summary>
        /// 求解收尾复用刚完成的顶层规则评价缓存，避免对大型排序规则再重复一次全量 O(N²) 评价；
        /// 仅用于同一布局刚完成 EvaluateAllRules 之后，公开 AnalyzeRule 仍保持重新求值语义。
        /// </summary>
        internal RuleAnalysis AnalyzeRuleUsingCache(SeatingRule rule)
        {
            return AnalyzeRuleCore(rule, true);
        }

        private RuleAnalysis AnalyzeRuleCore(SeatingRule rule, bool allowCache)
        {
            RuleAnalysis analysis = new()
            {
                RuleId = rule?.Id,
                RuleName = rule == null ? "" : RuleTree.DisplayName(rule),
                Description = rule == null ? "" : SafeSentence(rule),
                Priority = rule?.Priority ?? RulePriority.Medium,
                IsHard = rule?.Priority == RulePriority.Hard,
                IsScored = rule != null && IsScoredRule(rule)
            };
            if (rule == null || !analysis.IsScored) return analysis;

            PrepareEvaluation();
            RuleEvaluation result;
            bool cacheable = allowCache && !string.IsNullOrEmpty(rule.Id)
                && _ruleMap.TryGetValue(rule.Id, out SeatingRule mapped)
                && ReferenceEquals(mapped, rule);
            if (!cacheable || !_evaluationCache.TryGet(rule.Id, out result))
                result = EvaluateRuleExact(rule, [], 0, null);
            analysis.IsSatisfied = result.Satisfied;
            bool composite = rule.IsComposite || IsCompositeType(rule.RuleType);
            analysis.IsGraded = !composite && IsGradedRuleType(rule.GetEffectiveType());
            // 展示用真实偏差：阈值达标时 Deviation 已归零，但满足程度不应显示虚假的 100%。
            analysis.Deviation = result.RawDeviation >= 0 ? result.RawDeviation : result.Deviation;

            RuleIssue issue = DescribeRuleIssue(rule);
            analysis.Seats = issue.Seats;
            analysis.EvaluatedCount = issue.EvaluatedCount;
            analysis.IssueCount = issue.IssueCount;
            analysis.MetricLabel = issue.MetricLabel;
            analysis.Explanation = issue.Detail;
            if (string.IsNullOrEmpty(analysis.Explanation))
            {
                analysis.Explanation = analysis.IsSatisfied
                    ? "当前布局满足该规则的全部判定条件。"
                    : "当前布局存在偏差，可查看涉及座位与违规原因。";
            }
            return analysis;
        }

        private static bool IsGradedRuleType(RuleType type)
        {
            // 单一事实来源：规则目录的 Graded 标记（排序/分布/历史等宽泛类型）。
            return RuleCatalog.IsBroadType(type);
        }

        /// <summary>
        /// 单条规则的罚分（供界面展示“偏离程度”）
        /// </summary>
        public double GetRulePenalty(SeatingRule rule)
        {
            if (rule == null) return 0;
            PrepareEvaluation();
            return EvaluateRuleExact(rule, [], 0, null).Penalty;
        }

        private static string PriorityName(RulePriority p)
        {
            return p switch
            {
                RulePriority.Hard => "硬约束",
                RulePriority.High => "高",
                RulePriority.Medium => "中",
                _ => "低",
            };
        }

        private string SafeSentence(SeatingRule rule)
        {
            try
            {
                return rule.GetFriendlyDescription(_students);
            }
            catch
            {
                return RuleTree.DisplayName(rule);
            }
        }

        private void EnsureGraph()
        {
            if (_graphDirty) RebuildRuleGraph();
        }

        /// <summary>由同一精确内核判断是否满足，避免组合规则口径分叉。</summary>
        private bool IsRuleSatisfied(SeatingRule rule, double penalty)
        {
            return rule == null || EvaluateRuleExact(rule, [], 0, null).Satisfied;
        }

        #endregion

        #region 罚分计算（核心）

        private double EvaluateRulePenaltyInternal(SeatingRule rule, HashSet<string> visiting, int depth)
        {
            return EvaluateRuleExact(rule, visiting, depth, null).Penalty;
        }

        /// <summary>唯一的精确规则内核：全量与增量组合规则都复用同一叶子语义和组合语义。</summary>
        private RuleEvaluation EvaluateRuleExact(SeatingRule rule, HashSet<string> visiting, int depth,
            RuleEvaluationCache cache)
        {
            if (rule == null || !rule.IsEnabled)
                return new RuleEvaluation { Satisfied = true };

            double weight = GetScoreWeight(rule.Priority);
            if (depth > RuleTree.MaxDepth || string.IsNullOrEmpty(rule.Id) || !visiting.Add(rule.Id)
                || rule.TypeUnknown)
            {
                RuleEvaluation invalid = cache != null ? cache.GetResultBuffer(rule.Id) : new RuleEvaluation();
                invalid.Penalty = weight;
                invalid.Deviation = 1;
                invalid.Satisfied = false;
                cache?.Store(rule.Id, invalid);
                return invalid;
            }

            if (rule.IsComposite || IsCompositeType(rule.RuleType))
            {
                List<SeatingRule> childRules = [];
                if (!TryGetCompositeChildren(rule, childRules))
                {
                    visiting.Remove(rule.Id);
                    RuleEvaluation invalid = cache != null ? cache.GetResultBuffer(rule.Id) : new RuleEvaluation();
                    invalid.Penalty = weight;
                    invalid.Deviation = 1;
                    invalid.Satisfied = false;
                    cache?.Store(rule.Id, invalid);
                    return invalid;
                }
                List<RuleEvaluation> children = [];
                foreach (SeatingRule child in childRules)
                {
                    if (!IsScoredRule(child)) continue;
                    children.Add(EvaluateRuleExact(child, visiting, depth + 1, cache));
                }
                visiting.Remove(rule.Id);
                if (children.Count == 0)
                {
                    RuleEvaluation inactive = cache != null ? cache.GetResultBuffer(rule.Id) : new RuleEvaluation();
                    inactive.Satisfied = true;
                    cache?.Store(rule.Id, inactive);
                    return inactive;
                }
                RuleEvaluation composite = CombineCompositeEvaluation(rule, children,
                    cache?.GetResultBuffer(rule.Id));
                cache?.Store(rule.Id, composite);
                return composite;
            }

            visiting.Remove(rule.Id);
            if (IsCustomNote(rule))
            {
                RuleEvaluation note = cache != null ? cache.GetResultBuffer(rule.Id) : new RuleEvaluation();
                note.Satisfied = true;
                cache?.Store(rule.Id, note);
                return note;
            }
            if (HasInvalidIndividualSelection(rule))
            {
                RuleEvaluation invalid = CreateLeafEvaluation(rule, false, 1,
                    cache?.GetResultBuffer(rule.Id));
                cache?.Store(rule.Id, invalid);
                return invalid;
            }
            if (HasInvalidCustomSelection(rule, out _))
            {
                RuleEvaluation invalid = CreateLeafEvaluation(rule, false, 1,
                    cache?.GetResultBuffer(rule.Id));
                cache?.Store(rule.Id, invalid);
                return invalid;
            }

            RuleEvaluation result;
            RuleType type = rule.GetEffectiveType();
            if (IsSortRuleType(type))
            {
                bool byVision = type != RuleType.HeightSort;
                bool satisfied = EvalSortRule(rule, byVision, out double deviation, IsSortReverse(rule, type),
                    out int comparable, out decimal badWeight);
                result = CreateSortEvaluation(rule, comparable, badWeight, cache?.GetResultBuffer(rule.Id));
                if (satisfied) result.Satisfied = true;
            }
            else
            {
                bool satisfied = EvaluateSingleRule(rule, out double deviation);
                result = CreateLeafEvaluation(rule, satisfied, deviation, cache?.GetResultBuffer(rule.Id));
            }
            cache?.Store(rule.Id, result);
            return result;
        }

        /// <summary>软约束默认最低满足度（%）：偏差不超过 10% 即视为达标。硬约束不受影响。</summary>
        internal const int DefaultMinSatisfaction = 90;

        /// <summary>
        /// 宽泛规则的满足容差：偏差 ≤ (100−最低满足度)/100 即视为达标。
        /// 仅适用于排序/分布/历史类宽泛规则——它们很难严格 100% 达标，
        /// 全有全无判定会让结果统计永远显示“未满足”。固定座位、指定同桌、
        /// 座位范围等精确规则始终严格判定（容差 0），不允许阈值吞掉真实违规。
        /// 宽泛规则即使设为硬约束也按最低满足度判定：硬性宽泛规则同样几乎
        /// 不可能 100% 达标，用户设定的预期值就是它的达标线。
        /// </summary>
        internal static double GetSatisfactionTolerance(SeatingRule rule)
        {
            if (rule == null || !IsGradedRuleType(rule.GetEffectiveType())) return 0;
            int percent = rule.GetParamInt(SeatingRule.ParamKeys.MinSatisfaction, DefaultMinSatisfaction);
            if (percent < 1) percent = 1;
            if (percent > 100) percent = 100;
            return (100 - percent) / 100.0;
        }

        private static RuleEvaluation CreateLeafEvaluation(SeatingRule rule, bool satisfied, double deviation,
            RuleEvaluation target = null)
        {
            double raw = Math.Clamp(deviation, 0, 1);
            if (!satisfied && deviation > 0 && deviation <= GetSatisfactionTolerance(rule))
                satisfied = true;
            if (satisfied) deviation = 0;
            else if (deviation <= 0 || deviation > 1) deviation = 1;
            RuleEvaluation result = target ?? new RuleEvaluation();
            result.Penalty = satisfied ? 0 : GetScoreWeight(rule.Priority) * deviation;
            result.Deviation = deviation;
            result.RawDeviation = raw;
            result.Satisfied = satisfied;
            result.SortComparable = -1;
            result.SortBadWeight = 0;
            return result;
        }

        private static RuleEvaluation CombineCompositeEvaluation(SeatingRule rule,
            List<RuleEvaluation> children, RuleEvaluation target = null)
        {
            double weight = GetScoreWeight(rule.Priority);
            if (children.Count == 0)
            {
                RuleEvaluation empty = target ?? new RuleEvaluation();
                empty.Penalty = weight;
                empty.Deviation = 1;
                empty.Satisfied = false;
                empty.RawDeviation = -1;
                empty.SortComparable = -1;
                empty.SortBadWeight = 0;
                return empty;
            }

            int satisfiedCount = 0;
            double deviationSum = 0;
            double maxDeviation = 0;
            foreach (RuleEvaluation child in children)
            {
                if (child.Satisfied) satisfiedCount++;
                deviationSum += child.Deviation;
                if (child.Deviation > maxDeviation) maxDeviation = child.Deviation;
            }

            CompositeOperator op = ResolveCompositeOperator(rule);
            bool satisfied = op switch
            {
                CompositeOperator.And => satisfiedCount == children.Count,
                CompositeOperator.Or => satisfiedCount > 0,
                CompositeOperator.Xor => satisfiedCount == 1,
                CompositeOperator.Not => satisfiedCount == 0,
                _ => satisfiedCount == children.Count
            };

            double deviation = op switch
            {
                CompositeOperator.And => satisfied ? 0 : deviationSum / children.Count,
                CompositeOperator.Or => satisfied ? 0 : maxDeviation,
                CompositeOperator.Xor => satisfied
                    ? 0
                    : Math.Min(1.0, deviationSum / children.Count
                        + Math.Max(0, satisfiedCount - 1) / (double)children.Count),
                CompositeOperator.Not => satisfied ? 0 : 1,
                _ => satisfied ? 0 : deviationSum / children.Count
            };
            if (!satisfied && deviation <= 0) deviation = 1;
            deviation = Math.Clamp(deviation, 0, 1);
            // 组合规则只按根优先级加权；子规则优先级不能污染父规则的罚分。
            double penalty = satisfied ? 0 : weight * deviation;
            RuleEvaluation result = target ?? new RuleEvaluation();
            result.Penalty = penalty;
            result.Deviation = deviation;
            result.Satisfied = satisfied;
            result.RawDeviation = -1;
            result.SortComparable = -1;
            result.SortBadWeight = 0;
            return result;
        }

        #endregion

        #region 各类规则的具体判定

        /// <summary>
        /// 单条规则判定：satisfied 是否满足；deviation 偏离度（0 完美 ~ 1 最差）
        /// </summary>
        private bool EvaluateSingleRule(SeatingRule rule, out double deviation)
        {
            deviation = 1.0;
            RuleType type = rule.GetEffectiveType();

            if (IsCustomNote(rule)) { deviation = 0; return true; }

            // 指定学生为空或包含悬空 ID 时规则不应静默恒真，否则违规永不被发现。
            if (HasInvalidIndividualSelection(rule)) return false;

            switch (type)
            {
                case RuleType.FixedPosition: return EvalFixedPosition(rule, out deviation);
                case RuleType.MustBeFrontRow: return EvalFrontBackRow(rule, true, out deviation);
                case RuleType.MustBeBackRow: return EvalFrontBackRow(rule, false, out deviation);
                case RuleType.MustInSeatRange: return EvalSeatRangeConstraint(rule, false, out deviation);
                case RuleType.NotInSeatRange: return EvalSeatRangeConstraint(rule, true, out deviation);
                case RuleType.DistanceLessThan: return EvalDistance(rule, true, out deviation);
                case RuleType.DistanceGreaterThan: return EvalDistance(rule, false, out deviation);
                case RuleType.SameRowRequired: return EvalPairRelation(rule, PairRelation.SameRow, out deviation);
                case RuleType.SameRowForbidden: return EvalPairRelation(rule, PairRelation.NotSameRow, out deviation);
                case RuleType.SameColumnRequired: return EvalPairRelation(rule, PairRelation.SameColumn, out deviation);
                case RuleType.SameColumnForbidden: return EvalPairRelation(rule, PairRelation.NotSameColumn, out deviation);
                case RuleType.LeftRightAdjacent: return EvalPairRelation(rule, PairRelation.LeftRightAdjacent, out deviation);
                case RuleType.NotLeftRightAdjacent: return EvalPairRelation(rule, PairRelation.NotLeftRightAdjacent, out deviation);
                case RuleType.FrontBackAdjacent: return EvalPairRelation(rule, PairRelation.FrontBackAdjacent, out deviation);
                case RuleType.DeskmatePair: return EvalPairRelation(rule, PairRelation.Deskmate, out deviation);
                case RuleType.DeskmateForbidden: return EvalPairRelation(rule, PairRelation.NotDeskmate, out deviation);
                case RuleType.NotFixedPosition: return EvalFixedPositionForbidden(rule, out deviation);
                case RuleType.NotInFrontRows: return EvalFrontBackRowExclude(rule, true, out deviation);
                case RuleType.NotInBackRows: return EvalFrontBackRowExclude(rule, false, out deviation);
                case RuleType.NotFrontBackAdjacent: return EvalPairRelation(rule, PairRelation.NotFrontBackAdjacent, out deviation);
                case RuleType.DistanceAtLeast: return EvalDistanceBound(rule, true, out deviation);
                case RuleType.DistanceAtMost: return EvalDistanceBound(rule, false, out deviation);
                case RuleType.GenderAvoidMix: return EvalGenderAvoidMix(rule, out deviation);
                case RuleType.GroupConcentrate: return EvalGroupConcentrate(rule, out deviation);
                case RuleType.LeaderAvoidRows: return EvalLeaderAvoidRows(rule, out deviation);
                case RuleType.VisionPriorityReversed: return EvalSortRule(rule, true, out deviation, true);
                case RuleType.DeskmateHeightLimit: return EvalDeskmateHeightLimit(rule, out deviation);
                case RuleType.AvoidOcclusion: return EvalAvoidOcclusion(rule, out deviation);
                case RuleType.DeskmateGradeBalance: return EvalDeskmateGradeBalance(rule, out deviation);
                case RuleType.GroupLeaderRequired: return EvalGroupLeaderRequired(rule, out deviation);
                case RuleType.VisionPriority: return EvalSortRule(rule, true, out deviation, false);
                case RuleType.HeightSort:
                    return EvalSortRule(rule, false, out deviation,
                        rule.ChoiceParamIs(SeatingRule.ParamKeys.Direction, "降序"));
                case RuleType.GenderMix: return EvalGenderMix(rule, out deviation);
                case RuleType.GroupMix: return EvalGroupMix(rule, out deviation);
                case RuleType.LeaderPosition: return EvalLeaderPosition(rule, out deviation);
                case RuleType.GradeStratification: return EvalGradeStratification(rule, out deviation);
                case RuleType.SameSeatAsPrev: return EvalHistory(rule, HistoryMode.Seat, true, out deviation);
                case RuleType.SameRowAsPrev: return EvalHistory(rule, HistoryMode.Row, true, out deviation);
                case RuleType.SameColumnAsPrev: return EvalHistory(rule, HistoryMode.Column, true, out deviation);
                case RuleType.SameAreaAsPrev: return EvalHistory(rule, HistoryMode.Area, true, out deviation);
                case RuleType.SameDeskmateAsPrev: return EvalHistory(rule, HistoryMode.Deskmate, true, out deviation);
                case RuleType.SameEdgeAsPrev: return EvalHistory(rule, HistoryMode.Edge, true, out deviation);
                case RuleType.SameCornerAsPrev: return EvalHistory(rule, HistoryMode.Corner, true, out deviation);
                case RuleType.NotSameEdgeAsPrev: return EvalHistory(rule, HistoryMode.Edge, false, out deviation);
                case RuleType.NotSameCornerAsPrev: return EvalHistory(rule, HistoryMode.Corner, false, out deviation);
                case RuleType.MultiSameDesk: return EvalMultiRelation(rule, MultiMode.SameDesk, out deviation);
                case RuleType.MultiTogether: return EvalMultiRelation(rule, MultiMode.Together, out deviation);
                case RuleType.MultiApart: return EvalMultiRelation(rule, MultiMode.Apart, out deviation);
                case RuleType.NotSameSeatAsPrev: return EvalHistory(rule, HistoryMode.Seat, false, out deviation);
                case RuleType.NotSameRowAsPrev: return EvalHistory(rule, HistoryMode.Row, false, out deviation);
                case RuleType.NotSameColumnAsPrev: return EvalHistory(rule, HistoryMode.Column, false, out deviation);
                case RuleType.NotSameAreaAsPrev: return EvalHistory(rule, HistoryMode.Area, false, out deviation);
                case RuleType.NotSameDeskmateAsPrev: return EvalHistory(rule, HistoryMode.Deskmate, false, out deviation);
                case RuleType.NotBackRowConsecutive: return EvalConsecutiveRow(rule, false, out deviation);
                case RuleType.NotFrontRowConsecutive: return EvalConsecutiveRow(rule, true, out deviation);
                case RuleType.NotConsecutiveInSeatRange: return EvalConsecutiveSeatRange(rule, out deviation);
                case RuleType.DeskmateRepeatLimit: return EvalDeskmateRepeat(rule, out deviation);
                case RuleType.FrontBackBalance: return EvalFrontBackBalance(rule, out deviation);
                case RuleType.RowCompensation: return EvalRowCompensation(rule, out deviation);
                case RuleType.Custom:
                    // 只有“自定义条件”选择器 + 非空条件才作为座位范围约束评分；
                    // 条件无法解析时失败关闭，不能被空匹配集合静默当成满足。
                    if (rule.StudentSelector == StudentSelectorType.ByCustom
                        && !string.IsNullOrWhiteSpace(rule.StudentSelectorValue))
                    {
                        if (!StudentCondition.TryParse(rule.StudentSelectorValue,
                            out StudentCondition condition, out _) || condition == null)
                            return false;
                        return EvalSeatRangeConstraint(rule, rule.Polarity == RulePolarity.Negative, out deviation);
                    }
                    deviation = 0;
                    return true;
                default:
                    deviation = 0;
                    return true;
            }
        }

        /// <summary>
        /// 取规则作用的学生（按选择器 + 显式名单）
        /// </summary>
        private HashSet<string> GetMatchedIds(SeatingRule rule, List<Student> matched)
        {
            if (_solveMatchedIds != null && rule != null
                && rule.StudentSelector == StudentSelectorType.All)
            {
                if (_solveAllMatchedIds == null)
                {
                    HashSet<string> all = new(matched.Count);
                    foreach (Student s in matched) all.Add(s.Id);
                    _solveAllMatchedIds = all;
                }
                return _solveAllMatchedIds;
            }
            if (_solveMatchedIds != null && rule != null
                && rule.StudentSelector != StudentSelectorType.ByArea)
            {
                if (_solveMatchedIds.TryGetValue(rule, out HashSet<string> cached)) return cached;
                HashSet<string> built = new(matched.Count);
                foreach (Student s in matched) built.Add(s.Id);
                _solveMatchedIds[rule] = built;
                return built;
            }
            HashSet<string> ids = new(matched.Count);
            foreach (Student s in matched) ids.Add(s.Id);
            return ids;
        }

        private List<Student> GetMatchedStudents(SeatingRule rule)
        {
            bool cacheable = _solveMatchedStudents != null && rule != null
                && rule.StudentSelector != StudentSelectorType.ByArea;
            if (cacheable && rule.StudentSelector == StudentSelectorType.All)
            {
                if (_solveAllMatchedStudents == null)
                {
                    List<Student> all = new(_students.Count);
                    foreach (Student s in _students)
                        if (rule.IsStudentMatch(s)) all.Add(s);
                    _solveAllMatchedStudents = all;
                }
                return _solveAllMatchedStudents;
            }
            if (cacheable && _solveMatchedStudents.TryGetValue(rule, out List<Student> cached))
                return cached;
            List<Student> list = rule.StudentSelector == StudentSelectorType.All
                ? new List<Student>(_students.Count) : [];
            bool byArea = rule.StudentSelector == StudentSelectorType.ByArea;
            HashSet<string> individualIds = null;
            if (rule.StudentSelector == StudentSelectorType.Individual && rule.StudentIds != null)
                individualIds = new HashSet<string>(rule.StudentIds, StringComparer.Ordinal);
            foreach (Student s in _students)
            {
                if (rule.StudentSelector == StudentSelectorType.Individual)
                {
                    if (individualIds != null && individualIds.Contains(s.Id)) list.Add(s);
                }
                else if (rule.IsStudentMatch(s))
                {
                    if (byArea)
                    {
                        Seat seat = GetStudentSeatCached(s);
                        if (seat == null || !seat.IsActive || !IsRowInArea(rule.StudentSelectorValue, seat.Row))
                            continue;
                    }
                    list.Add(s);
                }
            }
            if (cacheable) _solveMatchedStudents[rule] = list;
            return list;
        }

        /// <summary>
        /// 按显式学号列表取学生（保持名单顺序，忽略重复与已删除的学号）。
        /// </summary>
        private List<Student> GetStudentsByIds(List<string> ids)
        {
            List<Student> list = [];
            if (ids == null) return list;
            List<string> wanted = [];
            HashSet<string> wantedSet = new(StringComparer.Ordinal);
            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id) || !wantedSet.Add(id)) continue;
                wanted.Add(id);
            }
            if (wanted.Count == 0) return list;
            // 显式名单通常只有 1~3 人：直接按学号线性查找，避免为每次评价/明细构建整班字典。
            if (wanted.Count <= 8)
            {
                foreach (string id in wanted)
                {
                    foreach (Student s in _students)
                    {
                        if (s == null || string.IsNullOrEmpty(s.Id)) continue;
                        if (s.Id == id)
                        {
                            list.Add(s);
                            break;
                        }
                    }
                }
                return list;
            }
            Dictionary<string, Student> byId = new(StringComparer.Ordinal);
            foreach (Student s in _students)
            {
                if (s == null || string.IsNullOrEmpty(s.Id)) continue;
                if (!byId.ContainsKey(s.Id)) byId[s.Id] = s;
            }
            foreach (string id in wanted)
                if (byId.TryGetValue(id, out Student match)) list.Add(match);
            return list;
        }

        private static int CountDistinctIds(List<string> ids)
        {
            if (ids == null) return 0;
            HashSet<string> seen = new(StringComparer.Ordinal);
            foreach (string id in ids)
                if (!string.IsNullOrEmpty(id)) seen.Add(id);
            return seen.Count;
        }

        /// <summary>
        /// “按所在区域”选择器的区域解析：前N排 / 后N排 / 第a-b排
        /// </summary>
        private bool IsRowInArea(string value, int row)
        {
            if (_classroom == null) return false;
            return SeatingRule.TryParseAreaSelectorRows(value, _classroom.Rows, out int first, out int last)
                && row >= first && row <= last;
        }

        /// <summary>
        /// 非自定义选择器的取值格式检查：格式错误时规则会匹配不到任何学生，
        /// 预检提前提示，避免“看起来满足实则失效”。
        /// </summary>
        private string GetSelectorFormatProblem(SeatingRule rule)
        {
            if (rule == null) return null;
            int rows = _classroom == null ? 0 : _classroom.Rows;
            return RuleInput.ValidateSelector(rule, rows, _students, out RuleInputIssue issue)
                ? null : issue.Message;
        }

        private bool EvalFixedPosition(SeatingRule rule, out double deviation)
        {
            deviation = 1.0;
            int row = rule.TargetRow;
            int col = rule.TargetColumn;

            if (_classroom == null || row < 0 || row >= _classroom.Rows || col < 0 || col >= _classroom.Columns)
            {
                deviation = 1; return false;
            }

            Seat target = _classroom.Seats[row, col];
            if (target == null || !target.IsActive) { deviation = 1; return false; }

            // 优先使用显式名单：选择器为“所有学生”时不能把全班都要求坐到同一个座位。
            List<Student> students = rule.StudentIds != null && rule.StudentIds.Count > 0
                ? GetStudentsByIds(rule.StudentIds)
                : null;
            // 没有显式名单说明规则没法确定“固定谁”（界面已强制单选 1 人）；
            // 旧文件里的此类规则按“不产生约束”处理，由预检提示用户补全。
            if (students == null) { deviation = 0; return true; }
            if (students.Count == 0) { deviation = 1; return false; }

            foreach (Student s in students)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) { deviation = 1; return false; }
                if (seat.Row != row || seat.Column != col)
                {
                    // 偏离度：距离目标座位越远越差
                    int dist = Math.Abs(seat.Row - row) + Math.Abs(seat.Column - col);
                    int maxDist = _classroom.Rows + _classroom.Columns;
                    deviation = Math.Min(1.0, (double)dist / Math.Max(1, maxDist / 3.0));
                    return false;
                }
            }
            deviation = 0;
            return true;
        }

        private bool EvalFrontBackRow(SeatingRule rule, bool front, out double deviation)
        {
            // 旧“坐前/后N排”特例折叠后与 MustInSeatRange 使用同一评价与偏差口径。
            int n = GetLegacyFrontBackN(rule);
            return EvalSeatRangeCore(rule, front ? SeatRangeType.FrontRows : SeatRangeType.BackRows,
                n.ToString(System.Globalization.CultureInfo.InvariantCulture), false, out deviation);
        }

        private static int GetLegacyFrontBackN(SeatingRule rule)
        {
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
            return n > 0 ? n : 1;
        }

        private bool EvalSeatRangeConstraint(SeatingRule rule, bool forbidden, out double deviation)
        {
            return EvalSeatRangeCore(rule, rule.SeatRange, rule.SeatRangeValue, forbidden, out deviation);
        }

        private bool IsSeatInRuleRange(SeatRangeType range, string rangeValue, int row, int column)
        {
            if (_solveRangeMasks != null && _classroom != null)
            {
                var key = (range, rangeValue);
                if (!_solveRangeMasks.TryGetValue(key, out bool[] mask))
                {
                    int rows = _classroom.Rows;
                    int cols = _classroom.Columns;
                    mask = new bool[Math.Max(0, rows) * Math.Max(0, cols)];
                    for (int r = 0; r < rows; r++)
                        for (int c = 0; c < cols; c++)
                            mask[r * cols + c] = SeatingRule.IsSeatInRange(range, rangeValue,
                                r, c, rows, cols);
                    _solveRangeMasks[key] = mask;
                }
                if (row >= 0 && row < _classroom.Rows && column >= 0 && column < _classroom.Columns)
                    return mask[row * _classroom.Columns + column];
            }
            return SeatingRule.IsSeatInRange(range, rangeValue,
                row, column, _classroom.Rows, _classroom.Columns);
        }

        private bool EvalSeatRangeCore(SeatingRule rule, SeatRangeType range, string rangeValue,
            bool forbidden, out double deviation)
        {
            deviation = 0;
            List<Student> students = GetMatchedStudents(rule);
            if (students.Count == 0) { deviation = 0; return true; }

            int placed = 0, badCount = 0;
            foreach (Student s in students)
            {
                Seat seat = GetStudentSeatCached(s);
                // 未入座的学生不构成“坐在/不坐在某范围”的违规，分母只统计已入座者，
                // 避免部分入座时偏差被未入座人数稀释。
                if (seat == null || !seat.IsActive) continue;
                placed++;
                bool inRange = IsSeatInRuleRange(range, rangeValue, seat.Row, seat.Column);
                bool satisfied = forbidden ? !inRange : inRange;
                if (!satisfied) badCount++;
            }
            deviation = placed == 0 ? 0 : (double)badCount / placed;
            return badCount == 0;
        }

        /// <summary>
        /// 统一距离边界的二值判定与违规梯度。严格边界相等也是违规，但只给小正偏差，
        /// 避免 CreateLeafEvaluation 把零偏差放大成 1；包容边界相等仍然满足。
        /// </summary>
        private static bool TryGetDistanceDeviation(int distance, int target, bool strict,
            bool lowerBound, out double deviation)
        {
            bool satisfied = strict
                ? (lowerBound ? distance > target : distance < target)
                : (lowerBound ? distance >= target : distance <= target);
            if (satisfied)
            {
                deviation = 0;
                return true;
            }

            double scale = Math.Max(1.0, target);
            deviation = distance == target
                ? 0.5 / scale
                : Math.Min(1.0, Math.Abs(distance - target) / scale);
            return false;
        }

        private bool EvalDistance(SeatingRule rule, bool lessThan, out double deviation)
        {
            deviation = 1.0;
            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);

            List<Seat> seats = GetPairSeats(rule);
            int targetCount = GetPairTargetCount(rule);
            if (seats.Count < 2)
            {
                if (lessThan && targetCount >= 2) { deviation = 1; return false; }
                deviation = 0;
                return true;
            }

            double badSum = 0;
            int pairs = 0, badPairs = 0;
            for (int i = 0; i < seats.Count; i++)
            {
                for (int j = i + 1; j < seats.Count; j++)
                {
                    pairs++;
                    int dist = Math.Abs(seats[i].Row - seats[j].Row) + Math.Abs(seats[i].Column - seats[j].Column);
                    if (!TryGetDistanceDeviation(dist, target, true, !lessThan, out double pairDeviation))
                    {
                        badPairs++;
                        badSum += pairDeviation;
                    }
                }
            }
            deviation = pairs == 0 ? 0 : badSum / pairs;
            if (rule.PairAllRequired) return badPairs == 0;
            return badPairs < pairs; // 任意一对满足即可
        }

        private enum PairRelation
        {
            SameRow, NotSameRow, SameColumn, NotSameColumn,
            LeftRightAdjacent, NotLeftRightAdjacent,
            FrontBackAdjacent, NotFrontBackAdjacent,
            Deskmate, NotDeskmate
        }

        private enum MultiMode { SameDesk, Together, Apart }

        /// <summary>
        /// 多人关系：所有勾选学生必须同时满足同组/就近/分散。
        /// </summary>
        private bool EvalMultiRelation(SeatingRule rule, MultiMode mode, out double deviation)
        {
            deviation = 1.0;
            List<Seat> seats = GetPairSeats(rule);
            if (seats.Count < 2)
            {
                int target = GetPairTargetCount(rule);
                if (target >= 2) { deviation = 1; return false; }
                deviation = 0;
                return true;
            }

            int targetDistance = rule.GetParamInt(SeatingRule.ParamKeys.Distance, mode == MultiMode.Together ? 3 : 2);
            if (targetDistance <= 0) targetDistance = 1;

            double badSum = 0;
            int pairs = 0, badPairs = 0;
            for (int i = 0; i < seats.Count; i++)
            {
                for (int j = i + 1; j < seats.Count; j++)
                {
                    pairs++;
                    Seat a = seats[i], b = seats[j];
                    bool ok;
                    double pairDev;
                    switch (mode)
                    {
                        case MultiMode.SameDesk:
                            ok = a.Row == b.Row && _classroom.AreDeskmates(a.Column, b.Column);
                            pairDev = ok ? 0 : (a.Row != b.Row ? 1.0 : 0.6);
                            break;
                        case MultiMode.Together:
                            {
                                int dist = Math.Abs(a.Row - b.Row) + Math.Abs(a.Column - b.Column);
                                ok = dist <= targetDistance;
                                pairDev = ok ? 0 : Math.Min(1.0, (dist - targetDistance) / (double)Math.Max(1, targetDistance));
                                break;
                            }
                        default:
                            {
                                int dist = Math.Abs(a.Row - b.Row) + Math.Abs(a.Column - b.Column);
                                ok = dist >= targetDistance;
                                pairDev = ok ? 0 : Math.Min(1.0, (targetDistance - dist) / (double)Math.Max(1, targetDistance));
                                break;
                            }
                    }
                    if (!ok) { badPairs++; badSum += pairDev; }
                }
            }
            deviation = pairs == 0 ? 0 : badSum / pairs;
            if (rule.PairAllRequired) return badPairs == 0;
            return badPairs < pairs;
        }

        /// <summary>
        /// 某个布局下的实际边界。边和角都按“启用座位”计算：
        /// 最前排/最后一排取有座位的排，左右边取该排最左/最右的可坐座位。
        /// 不规则教室（缺角、整排停用）因此不会再把停用位置当成角落，也不会让空排变成“前排”。
        /// </summary>
        private sealed class SeatLayoutInfo
        {
            private readonly int[] _rowLeft;
            private readonly int[] _rowRight;
            private readonly int _rows;
            private readonly int _frontRow;
            private readonly int _backRow;

            private SeatLayoutInfo(int rows, int[] rowLeft, int[] rowRight, int frontRow, int backRow)
            {
                _rows = rows;
                _rowLeft = rowLeft;
                _rowRight = rowRight;
                _frontRow = frontRow;
                _backRow = backRow;
            }

            public static SeatLayoutInfo Build(int rows, int cols, HashSet<int> inactive)
            {
                if (rows <= 0 || cols <= 0)
                    return new SeatLayoutInfo(0, [], [], -1, -1);

                int[] rowLeft = new int[rows];
                int[] rowRight = new int[rows];
                int frontRow = -1, backRow = -1;
                for (int r = 0; r < rows; r++)
                {
                    int left = -1, right = -1;
                    for (int c = 0; c < cols; c++)
                    {
                        if (inactive != null && inactive.Contains(r * cols + c)) continue;
                        if (left < 0) left = c;
                        right = c;
                    }
                    rowLeft[r] = left;
                    rowRight[r] = right;
                    if (left >= 0)
                    {
                        if (frontRow < 0) frontRow = r;
                        backRow = r;
                    }
                }
                return new SeatLayoutInfo(rows, rowLeft, rowRight, frontRow, backRow);
            }

            private bool IsLeftEdge(int row, int col)
                => row >= 0 && row < _rows && _rowLeft[row] >= 0 && col == _rowLeft[row];

            private bool IsRightEdge(int row, int col)
                => row >= 0 && row < _rows && _rowRight[row] >= 0 && col == _rowRight[row];

            public bool IsSelectedEdge(int row, int col, string option)
            {
                bool left = IsLeftEdge(row, col), right = IsRightEdge(row, col);
                bool front = row == _frontRow && _frontRow >= 0;
                bool back = row == _backRow && _backRow >= 0;
                return option switch
                {
                    "前后排" => front || back,
                    "四条边" => left || right || front || back,
                    "左边" => left,
                    "右边" => right,
                    "前排" => front,
                    "后排" => back,
                    _ => left || right,
                };
            }

            public bool IsSelectedCorner(int row, int col, string option)
            {
                bool front = row == _frontRow && _frontRow >= 0;
                bool back = row == _backRow && _backRow >= 0;
                bool left = IsLeftEdge(row, col), right = IsRightEdge(row, col);
                bool topLeft = front && left, topRight = front && right;
                bool bottomLeft = back && left, bottomRight = back && right;
                return option switch
                {
                    "左上" => topLeft,
                    "右上" => topRight,
                    "左下" => bottomLeft,
                    "右下" => bottomRight,
                    "左列两角" => topLeft || bottomLeft,
                    "右列两角" => topRight || bottomRight,
                    "前排两角" => topLeft || topRight,
                    "后排两角" => bottomLeft || bottomRight,
                    _ => topLeft || topRight || bottomLeft || bottomRight,
                };
            }
        }

        private SeatLayoutInfo GetCurrentLayoutInfo()
        {
            if (_classroom == null || _classroom.Seats == null)
                return SeatLayoutInfo.Build(0, 0, null);

            HashSet<int> inactive = null;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    Seat seat = _classroom.Seats[r, c];
                    if (seat != null && seat.IsActive) continue;
                    inactive ??= [];
                    inactive.Add(r * _classroom.Columns + c);
                }
            }
            return SeatLayoutInfo.Build(_classroom.Rows, _classroom.Columns, inactive);
        }

        private SeatLayoutInfo GetSnapshotLayoutInfo(SeatingSnapshot snap)
        {
            bool hasLayout = snap.Rows > 0 && snap.Columns > 0;
            int rows = hasLayout ? snap.Rows : _classroom?.Rows ?? 0;
            int cols = hasLayout ? snap.Columns : _classroom?.Columns ?? 0;
            // 旧快照没有记录停用座位时按全部启用处理，与旧版矩形判定保持一致。
            HashSet<int> inactive = hasLayout && snap.InactiveSeats != null && snap.InactiveSeats.Count > 0
                ? new HashSet<int>(snap.InactiveSeats)
                : null;
            return SeatLayoutInfo.Build(rows, cols, inactive);
        }

        private bool EvalPairRelation(SeatingRule rule, PairRelation relation, out double deviation)
        {
            deviation = 1.0;

            List<Seat> seats = GetPairSeats(rule);
            if (seats.Count < 2)
            {
                bool positiveRelation = relation == PairRelation.SameRow
                    || relation == PairRelation.SameColumn
                    || relation == PairRelation.LeftRightAdjacent
                    || relation == PairRelation.FrontBackAdjacent
                    || relation == PairRelation.Deskmate;
                int targetCount = GetPairTargetCount(rule);
                if (positiveRelation && targetCount >= 2) { deviation = 1; return false; }
                deviation = 0;
                return true;
            }

            double badSum = 0;
            int pairs = 0, badPairs = 0;
            bool pairOk;
            for (int i = 0; i < seats.Count; i++)
            {
                for (int j = i + 1; j < seats.Count; j++)
                {
                    pairs++;
                    pairOk = CheckPair(seats[i], seats[j], relation, out double pairDev);
                    if (!pairOk) { badPairs++; badSum += pairDev; }
                }
            }
            deviation = pairs == 0 ? 0 : badSum / pairs;

            if (rule.PairAllRequired) return badPairs == 0;
            return badPairs < pairs;  // 任意一对满足即可
        }

        private bool CheckPair(Seat a, Seat b, PairRelation relation, out double deviation)
        {
            deviation = 1.0;
            bool ok;
            switch (relation)
            {
                case PairRelation.SameRow:
                    ok = a.Row == b.Row;
                    deviation = ok ? 0 : Math.Min(1.0, Math.Abs(a.Row - b.Row) / 2.0);
                    break;
                case PairRelation.NotSameRow:
                    ok = a.Row != b.Row;
                    deviation = ok ? 0 : 0.3;
                    break;
                case PairRelation.SameColumn:
                    ok = a.Column == b.Column;
                    deviation = ok ? 0 : Math.Min(1.0, Math.Abs(a.Column - b.Column) / 2.0);
                    break;
                case PairRelation.NotSameColumn:
                    ok = a.Column != b.Column;
                    deviation = ok ? 0 : 0.3;
                    break;
                case PairRelation.LeftRightAdjacent:
                    ok = a.Row == b.Row && Math.Abs(a.Column - b.Column) == 1;
                    deviation = ok ? 0 : (a.Row != b.Row ? 1.0 : 0.4);
                    break;
                case PairRelation.NotLeftRightAdjacent:
                    ok = !(a.Row == b.Row && Math.Abs(a.Column - b.Column) == 1);
                    deviation = ok ? 0 : 1.0;
                    break;
                case PairRelation.FrontBackAdjacent:
                    ok = a.Column == b.Column && Math.Abs(a.Row - b.Row) == 1;
                    deviation = ok ? 0 : (a.Column != b.Column ? 1.0 : 0.4);
                    break;
                case PairRelation.NotFrontBackAdjacent:
                    ok = !(a.Column == b.Column && Math.Abs(a.Row - b.Row) == 1);
                    deviation = ok ? 0 : 1.0;
                    break;
                case PairRelation.Deskmate:
                    // 统一按同桌分组判定：相邻列但分属两张桌子不算同桌，单人桌模式下也没有同桌。
                    ok = a.Row == b.Row && _classroom.AreDeskmates(a.Column, b.Column);
                    deviation = ok ? 0 : (a.Row != b.Row ? 1.0 : 0.5);
                    break;
                case PairRelation.NotDeskmate:
                    ok = !(a.Row == b.Row && _classroom.AreDeskmates(a.Column, b.Column));
                    deviation = ok ? 0 : 1.0;
                    break;
                default:
                    ok = true; deviation = 0; break;
            }
            return ok;
        }

        /// <summary>
        /// 两人/多人/距离规则的实际目标学生数：只有“指定学生”或旧版“所有学生+显式名单”
        /// 才把 StudentIds 当目标名单；“所有学生排除…”的 StudentIds 是排除名单，不能计入目标人数。
        /// </summary>
        private int GetPairTargetCount(SeatingRule rule)
        {
            if (rule.StudentIds != null && rule.StudentIds.Count >= 2
                && (rule.StudentSelector == StudentSelectorType.Individual
                    || rule.StudentSelector == StudentSelectorType.All))
                return CountDistinctIds(rule.StudentIds);
            return GetMatchedStudents(rule).Count;
        }

        /// <summary>
        /// 取“两人关系”规则涉及到的座位
        /// </summary>
        private List<Seat> GetPairSeats(SeatingRule rule)
        {
            // 明确名单优先（支持两人以上两两判定）；不得截断名单，否则可能漏判硬约束。
            if (rule.StudentIds != null && rule.StudentIds.Count >= 2
                && (rule.StudentSelector == StudentSelectorType.Individual
                    || rule.StudentSelector == StudentSelectorType.All))
            {
                return GetSeatsForIds(rule.StudentIds);
            }

            List<Student> matched = GetMatchedStudents(rule);
            return GetSeatsFor(matched);
        }

        private List<Seat> GetSeatsFor(List<Student> students)
        {
            List<Seat> seats = _pairSeatsBuffer;
            seats.Clear();
            foreach (Student s in students)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat != null && seat.IsActive) seats.Add(seat);
            }
            return seats;
        }

        private List<Seat> GetSeatsForIds(List<string> ids)
        {
            List<Seat> seats = _pairSeatsBuffer;
            seats.Clear();
            if (ids == null) return seats;
            // 显式名单必须完整参与两两检查，不能截断后漏报后面的硬约束违规；重复学号只计一次。
            HashSet<string> seen = _pairSeatIdsSeen;
            seen.Clear();
            foreach (string id in ids)
            {
                if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                Seat seat = GetSeatById(id);
                if (seat != null && seat.IsActive) seats.Add(seat);
            }
            return seats;
        }

        /// <summary>
        /// 排序类规则（视力/身高）的判定口径：
        /// 1. 只有属性差达到“最小差异”（MinGap）的两名学生之间才有先后要求，差得很少的视为相当，可同排或任意前后；
        /// 2. 属性更优先的学生（视力更差 / 更矮 / 反向时更优）必须坐在对方同排或更靠前，
        ///    坐到对方更后排即为一次逆序；同排永远不算逆序；
        /// 3. 所有比较对都无逆序才算满足；偏差按逆序对的“排差 × 属性差”加权比例计算（0~1），
        ///    供求解器逐步优化。优先级不改变判定口径，只改变该规则在冲突中的取舍顺序。
        /// </summary>
        private bool EvalSortRule(SeatingRule rule, bool byVision, out double deviation, bool reverse)
        {
            return EvalSortRule(rule, byVision, out deviation, reverse, out _, out _);
        }

        private bool EvalSortRule(SeatingRule rule, bool byVision, out double deviation, bool reverse,
            out int comparable, out decimal badWeight)
        {
            deviation = 0;
            comparable = 0;
            badWeight = 0;
            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count < 2) return true;

            // 未入座的学生不参与排序判定，避免部分入座时把“没安排座位”误报成逆序。
            // 视力为 NaN 或身高 <=0 的学生（缺字段/非法值）跳过，不参与排序约束。
            // 预缓存属性与所在排，避免 O(N²) 内层循环反复读取学生属性与座位对象；
            // 按学生原顺序填充并保持 i<j 的十进制累加顺序，判定结果与固定基准指纹不变。
            double[] attrs = new double[matched.Count];
            int[] seatRows = new int[matched.Count];
            int eligibleCount = 0;
            foreach (Student s in matched)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                double attr;
                if (byVision)
                {
                    attr = s.Vision;
                    if (!double.IsFinite(attr) || attr <= 0) continue;
                }
                else
                {
                    attr = s.Height;
                    if (attr <= 0) continue;
                }
                attrs[eligibleCount] = attr;
                seatRows[eligibleCount] = seat.Row;
                eligibleCount++;
            }
            if (eligibleCount < 2) return true;

            double minGap = GetSortMinGap(rule, byVision);
            double gapThreshold = minGap + 1e-9;
            double attrScale = byVision ? 1.0 : 30.0;      // 视力差 1.0 / 身高差 30cm 视为最大权重
            double rowScale = Math.Max(1, _classroom.Rows - 1);
            if (rowScale < 1) rowScale = 1;

            for (int i = 0; i < eligibleCount; i++)
            {
                double ai = attrs[i];
                int rowI = seatRows[i];
                for (int j = i + 1; j < eligibleCount; j++)
                {
                    double gap = ai - attrs[j];
                    // 属性差不足“最小差异”的两名学生视为相当，不制造顺序要求
                    if (Math.Abs(gap) <= gapThreshold) continue;

                    // 判定谁应该在前：默认属性小者在前，反向规则属性大者在前
                    bool iFirst = reverse ? gap > 0 : gap < 0;
                    int aheadRow = iFirst ? rowI : seatRows[j];
                    int behindRow = iFirst ? seatRows[j] : rowI;
                    comparable++;

                    int rowGap = aheadRow - behindRow;
                    if (rowGap <= 0) continue; // 同排并列或已在正确位置

                    double rowWeight = Math.Min(1.0, (double)rowGap / rowScale);
                    double attrWeight = Math.Min(1.0, Math.Abs(gap) / attrScale);
                    if (attrWeight < 0.25) attrWeight = 0.25;
                    badWeight += (decimal)(rowWeight * attrWeight);
                }
            }

            RuleEvaluation evaluation = CreateSortEvaluation(rule, comparable, badWeight);
            deviation = evaluation.Deviation;
            return evaluation.Satisfied;
        }

        /// <summary>排序规则的最小差异：低于该差值的学生视为“相当”，不再互相要求前后顺序。</summary>
        private static double GetSortMinGap(SeatingRule rule, bool byVision)
        {
            double defaultValue = byVision ? 0.1 : 3.0;
            double gap = rule.GetParamDouble(SeatingRule.ParamKeys.MinGap, defaultValue);
            if (gap < 0) gap = 0;
            return gap;
        }

        private static double SortAttribute(Student student, bool byVision)
        {
            return byVision ? student.Vision : student.Height;
        }

        private bool EvalGenderMix(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.5);
            if (target <= 0) { deviation = 0; return true; }
            if (target > 1) target = 1;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) { deviation = 0; return true; }
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            int desks = 0, mixed = 0;
            List<List<int>> groups = GetDeskGroups();
            for (int r = 0; r < _classroom.Rows; r++)
            {
                foreach (List<int> group in groups)
                {
                    if (group.Count < 2) continue;
                    int count = 0;
                    bool relevant = false;
                    bool hasUnknown = false;
                    bool hasMixed = false;
                    Gender? firstGender = null;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive || seat.Student == null) continue;
                        Student deskStudent = seat.Student;
                        count++;
                        if (matchedIds.Contains(deskStudent.Id)) relevant = true;
                        // 同桌中有“其他”或未填写性别的同学时跳过该桌，不参与男女混合约束。
                        if (!IsBinaryGender(deskStudent.Gender)) { hasUnknown = true; continue; }
                        if (firstGender == null) firstGender = deskStudent.Gender;
                        else if (firstGender.Value != deskStudent.Gender) hasMixed = true;
                    }
                    if (count < 2 || !relevant || hasUnknown) continue;
                    desks++;
                    // 同桌内存在不同性别即视为“混合”（支持三人以上大桌）
                    if (hasMixed) mixed++;
                }
            }

            if (desks == 0) { deviation = 0; return true; }
            double achieved = (double)mixed / desks;
            if (achieved >= target) { deviation = 0; return true; }
            deviation = (target - achieved) / target;
            return false;
        }

        private List<List<int>> GetDeskGroups()
        {
            if (_solveDeskGroups != null) return _solveDeskGroups;
            return BuildDeskGroups();
        }

        private List<List<int>> BuildDeskGroups()
        {
            List<List<int>> groups = [];
            // 无教室（边界输入返回 InvalidInput 前的选择缓存初始化）或单人桌模式下没有“同桌”。
            if (_classroom == null || !_classroom.HasDeskmates) return groups;
            if (_classroom.DeskmateGroups != null && _classroom.DeskmateGroups.Count > 0)
            {
                foreach (List<int> g in _classroom.DeskmateGroups)
                    if (g != null) groups.Add(g);
            }
            else
            {
                for (int c = 0; c < _classroom.Columns; c += 2)
                {
                    List<int> g = [c];
                    if (c + 1 < _classroom.Columns) g.Add(c + 1);
                    groups.Add(g);
                }
            }
            return groups;
        }

        private bool EvalGroupMix(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            double target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
            if (target <= 0) target = 1;

            // 按小组名分组，计算组内平均距离
            Dictionary<string, List<Seat>> byGroup = [];
            List<Student> matched = GetMatchedStudents(rule);
            foreach (Student s in matched)
            {
                string g = s.Group ?? "";
                if (g.Length == 0) continue;
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                if (!byGroup.ContainsKey(g)) byGroup[g] = [];
                byGroup[g].Add(seat);
            }

            int badGroups = 0;
            int groups = 0;
            foreach (KeyValuePair<string, List<Seat>> kv in byGroup)
            {
                if (kv.Value.Count < 2) continue;
                double distSum = 0;
                int pairs = 0;
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    for (int j = i + 1; j < kv.Value.Count; j++)
                    {
                        distSum += Math.Abs(kv.Value[i].Row - kv.Value[j].Row)
                                 + Math.Abs(kv.Value[i].Column - kv.Value[j].Column);
                        pairs++;
                    }
                }
                double avg = pairs == 0 ? 0 : distSum / pairs;
                groups++;
                if (avg < target) badGroups++;
            }

            // 没有至少 2 名同组成员的“可判定小组”时与排序/同桌等规则一致：
            // 空规则视为满足；部分学生未填小组或单人小组不构成可比较的组内距离。
            if (groups == 0)
            {
                deviation = 0;
                return true;
            }
            deviation = (double)badGroups / groups;
            return badGroups == 0;
        }

        private bool EvalLeaderPosition(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
            if (n <= 0) n = 1;
            double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.8);
            if (target < 0) target = 0;
            if (target > 1) target = 1;

            List<Student> leaders = GetLeaderTargets(rule);
            if (leaders.Count == 0) { deviation = 0; return true; }

            int ok = 0;
            foreach (Student s in leaders)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat != null && seat.IsActive && seat.Row < n) ok++;
            }
            double achieved = (double)ok / leaders.Count;
            if (achieved >= target) { deviation = 0; return true; }
            deviation = (target - achieved) / Math.Max(0.01, target);
            return false;
        }

        private bool EvalGradeStratification(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int tiers = rule.GetParamInt(SeatingRule.ParamKeys.Tiers, 3);
            tiers = Math.Min(8, Math.Max(2, tiers));

            List<Student> placed = [];
            foreach (Student student in GetMatchedStudents(rule))
            {
                Seat seat = GetStudentSeatCached(student);
                if (seat == null || !seat.IsActive) continue;
                // Grade 超出有效范围视为缺字段，跳过。
                if (student.Grade < 0 || student.Grade > 100) continue;
                placed.Add(student);
            }
            if (placed.Count < 2) return true;
            if (tiers > placed.Count) tiers = placed.Count;

            List<Student> sorted = [.. placed];
            sorted.Sort((Student a, Student b) =>
            {
                int gradeOrder = b.Grade.CompareTo(a.Grade);
                return gradeOrder != 0 ? gradeOrder : string.CompareOrdinal(a.Id, b.Id);
            });
            Dictionary<string, int> tierOf = [];
            for (int i = 0; i < sorted.Count; i++)
            {
                int tier = (int)((long)i * tiers / sorted.Count);
                if (tier >= tiers) tier = tiers - 1;
                tierOf[sorted[i].Id] = tier;
            }

            double totalDeviation = 0;
            int rowsWithStudents = 0;
            int badRows = 0;
            for (int row = 0; row < _classroom.Rows; row++)
            {
                int[] actual = new int[tiers];
                int rowCount = 0;
                for (int column = 0; column < _classroom.Columns; column++)
                {
                    Seat seat = _classroom.Seats[row, column];
                    if (seat == null || !seat.IsActive || seat.Student == null) continue;
                    if (!tierOf.TryGetValue(seat.Student.Id, out int tier)) continue;
                    actual[tier]++;
                    rowCount++;
                }
                if (rowCount == 0) continue;
                rowsWithStudents++;

                int minimumL1 = GetMinimumTierL1(actual, rowCount, tiers, out _, out _, out _);
                if (minimumL1 > 0) badRows++;
                totalDeviation += minimumL1 / (2.0 * rowCount);
            }

            if (rowsWithStudents == 0) return true;
            deviation = totalDeviation / rowsWithStudents;
            return badRows == 0;
        }

        /// <summary>
        /// 各层人数只能取 floor(rowCount/tiers) 或 ceil(rowCount/tiers)，且恰有余数个层取 ceil。
        /// 返回实际人数到最近最优整数分布的最小 L1；为 0 表示该排已经达到整数最优均匀分布。
        /// </summary>
        private static int GetMinimumTierL1(int[] actual, int rowCount, int tiers,
            out int floor, out int ceil, out int remainder)
        {
            floor = rowCount / tiers;
            ceil = (rowCount + tiers - 1) / tiers;
            remainder = rowCount % tiers;
            int best = int.MaxValue;
            int combinations = 1 << tiers;
            for (int mask = 0; mask < combinations; mask++)
            {
                int upgraded = 0;
                for (int tier = 0; tier < tiers; tier++)
                    if ((mask & (1 << tier)) != 0) upgraded++;
                if (upgraded != remainder) continue;

                int l1 = 0;
                for (int tier = 0; tier < tiers; tier++)
                {
                    int target = floor + ((mask & (1 << tier)) != 0 ? 1 : 0);
                    l1 += Math.Abs(actual[tier] - target);
                }
                best = Math.Min(best, l1);
            }
            return best == int.MaxValue ? 0 : best;
        }

        private enum HistoryMode { Seat, Row, Column, Area, Deskmate, Edge, Corner }

        /// <summary>
        /// 当前同桌是否与快照中的同桌是同一人（“同排”不等于“同桌”）
        /// </summary>
        private static long PackSeatKey(int row, int column)
        {
            return ((long)row << 32) | (uint)column;
        }

        private List<int> GetCurrentDeskGroup(int column)
        {
            if (_classroom == null) return [];
            if (_solveDeskGroupByColumn != null && column >= 0 && column < _solveDeskGroupByColumn.Length)
                return _solveDeskGroupByColumn[column] ?? [];
            return FindDeskmateGroup(column, _classroom.DeskmateGroups);
        }

        /// <summary>
        /// 历史快照逐学生座位键（row/column 打包；快照中停用或不存在的座位记为 -1）。
        /// 历史快照内容在一次求解内固定，首次使用时预计算，避免每次历史评价重复索引与停用判定。
        /// </summary>
        private Dictionary<string, long> GetHistorySeatKeys(SeatingSnapshot snapshot)
        {
            if (snapshot == null) return null;
            if (_historySeatKeyCache.TryGetValue(snapshot, out Dictionary<string, long> cached)) return cached;
            Dictionary<string, long> map = new(StringComparer.Ordinal);
            int fallbackColumns = _classroom?.Columns ?? snapshot.Columns;
            if (snapshot.Assignments != null)
            {
                foreach (StudentSeatPair pair in snapshot.Assignments)
                {
                    if (pair == null || pair.StudentId == null || map.ContainsKey(pair.StudentId)) continue;
                    map[pair.StudentId] = snapshot.IsSeatInactive(pair.Row, pair.Column, fallbackColumns)
                        ? -1
                        : PackSeatKey(pair.Row, pair.Column);
                }
            }
            _historySeatKeyCache[snapshot] = map;
            return map;
        }

        /// <summary>
        /// 历史快照中每名学生的同桌学生 Id 集合；与 SameDeskmateAsSnapshot 使用同一口径，
        /// 首次使用预计算，避免每次评价逐学生对快照座位做重复索引与分组查找。
        /// </summary>
        private Dictionary<string, string[]> GetHistoryDeskmates(SeatingSnapshot snapshot)
        {
            if (snapshot == null) return null;
            if (_historyDeskmateCache.TryGetValue(snapshot, out Dictionary<string, string[]> cached)) return cached;
            Dictionary<string, string[]> map = new(StringComparer.Ordinal);
            if (_classroom == null)
            {
                _historyDeskmateCache[snapshot] = map;
                return map;
            }
            bool hasRecordedLayout = snapshot.Rows > 0 && snapshot.Columns > 0;
            bool snapshotHasDeskmates = hasRecordedLayout ? snapshot.HasDeskmates : _classroom.HasDeskmates;
            if (!snapshotHasDeskmates || !_classroom.HasDeskmates)
            {
                _historyDeskmateCache[snapshot] = map;
                return map;
            }
            List<List<int>> groups = snapshot.DeskmateGroups ?? _classroom.DeskmateGroups;
            int snapshotColumns = snapshot.Columns > 0 ? snapshot.Columns : _classroom.Columns;
            Dictionary<string, StudentSeatPair> firstPairs = new(StringComparer.Ordinal);
            if (snapshot.Assignments != null)
            {
                foreach (StudentSeatPair pair in snapshot.Assignments)
                {
                    if (pair == null || string.IsNullOrEmpty(pair.StudentId) || firstPairs.ContainsKey(pair.StudentId))
                        continue;
                    firstPairs[pair.StudentId] = pair;
                }
            }
            foreach (KeyValuePair<string, StudentSeatPair> entry in firstPairs)
            {
                StudentSeatPair prev = entry.Value;
                if (snapshot.IsSeatInactive(prev.Row, prev.Column, _classroom.Columns))
                {
                    map[entry.Key] = [];
                    continue;
                }
                List<int> prevGroup = FindDeskmateGroup(prev.Column, groups);
                if (prevGroup.Count < 2)
                {
                    map[entry.Key] = [];
                    continue;
                }
                List<string> mates = [];
                foreach (int prevCol in prevGroup)
                {
                    if (prevCol == prev.Column || prevCol < 0 || prevCol >= snapshotColumns) continue;
                    if (snapshot.IsSeatInactive(prev.Row, prevCol, _classroom.Columns)) continue;
                    StudentSeatPair matePair = snapshot.FindStudentSeatAt(prev.Row, prevCol);
                    if (matePair != null && !string.IsNullOrEmpty(matePair.StudentId)
                        && matePair.StudentId != prev.StudentId)
                        mates.Add(matePair.StudentId);
                }
                map[entry.Key] = mates.Count == 0 ? [] : mates.ToArray();
            }
            _historyDeskmateCache[snapshot] = map;
            return map;
        }

        private bool SameDeskmateAsSnapshotFast(string studentId, Seat currentSeat, string[] previousMates)
        {
            if (_classroom == null || !_classroom.HasDeskmates || currentSeat == null || !currentSeat.IsActive
                || currentSeat.Row < 0 || currentSeat.Row >= _classroom.Rows)
                return false;
            if (previousMates == null || previousMates.Length == 0) return false;
            List<int> currentGroup = GetCurrentDeskGroup(currentSeat.Column);
            if (currentGroup.Count < 2) return false;
            foreach (int col in currentGroup)
            {
                if (col == currentSeat.Column || col < 0 || col >= _classroom.Columns) continue;
                Seat mate = _classroom.Seats[currentSeat.Row, col];
                if (mate == null || !mate.IsActive || mate.Student == null) continue;
                string mateId = mate.Student.Id;
                if (string.IsNullOrEmpty(mateId) || mateId == studentId) continue;
                foreach (string previousId in previousMates)
                    if (previousId == mateId) return true;
            }
            return false;
        }

        private bool SameDeskmateAsSnapshot(SeatingSnapshot snap, Student student, Seat currentSeat)
        {
            if (snap == null || student == null || _classroom == null || currentSeat == null) return false;
            if (!_classroom.HasDeskmates) return false;
            if (!currentSeat.IsActive || currentSeat.Row < 0 || currentSeat.Row >= _classroom.Rows)
                return false;

            StudentSeatPair prev = snap.GetStudentSeat(student.Id);
            if (prev == null) return false;
            bool hasRecordedLayout = snap.Rows > 0 && snap.Columns > 0;
            bool snapshotHasDeskmates = hasRecordedLayout ? snap.HasDeskmates : _classroom.HasDeskmates;
            if (!snapshotHasDeskmates) return false;
            if (hasRecordedLayout && snap.IsSeatInactive(prev.Row, prev.Column, _classroom.Columns))
                return false;
            List<int> prevGroup = FindDeskmateGroup(prev.Column,
                snap.DeskmateGroups ?? _classroom.DeskmateGroups);
            if (prevGroup.Count < 2) return false;
            List<int> currentGroup = FindDeskmateGroup(currentSeat.Column, _classroom.DeskmateGroups);
            if (currentGroup.Count < 2) return false;
            int snapshotColumns = snap.Columns > 0 ? snap.Columns : _classroom.Columns;
            foreach (int col in currentGroup)
            {
                if (col == currentSeat.Column) continue;
                if (col < 0 || col >= _classroom.Columns) continue;
                Seat mate = _classroom.Seats[currentSeat.Row, col];
                if (mate == null || !mate.IsActive || mate.Student == null) continue;
                string mateId = mate.Student.Id;
                if (mateId == student.Id || string.IsNullOrEmpty(mateId)) continue;
                foreach (int prevCol in prevGroup)
                {
                    if (prevCol == prev.Column) continue;
                    if (prevCol < 0 || prevCol >= snapshotColumns) continue;
                    if (snap.IsSeatInactive(prev.Row, prevCol, _classroom.Columns)) continue;
                    StudentSeatPair matePair = snap.FindStudentSeatAt(prev.Row, prevCol);
                    if (matePair != null && !string.IsNullOrEmpty(matePair.StudentId)
                        && matePair.StudentId != prev.StudentId && matePair.StudentId == mateId)
                        return true;
                }
            }
            return false;
        }

        /// <summary>当前布局下与学生同桌的其他学生 Id（支持一桌 3 人以上，取自当前同桌分组）。</summary>
        private HashSet<string> GetCurrentDeskmateIds(Student student, Seat currentSeat)
        {
            HashSet<string> ids = [];
            if (student == null || currentSeat == null || !currentSeat.IsActive
                || _classroom == null || !_classroom.HasDeskmates)
                return ids;
            if (currentSeat.Row < 0 || currentSeat.Row >= _classroom.Rows) return ids;
            List<int> currentGroup = FindDeskmateGroup(currentSeat.Column, _classroom.DeskmateGroups);
            if (currentGroup.Count < 2) return ids;
            foreach (int col in currentGroup)
            {
                if (col == currentSeat.Column) continue;
                if (col < 0 || col >= _classroom.Columns) continue;
                Seat mate = _classroom.Seats[currentSeat.Row, col];
                if (mate == null || !mate.IsActive || mate.Student == null) continue;
                if (mate.Student.Id == student.Id) continue;
                ids.Add(mate.Student.Id);
            }
            return ids;
        }

        /// <summary>快照布局下与指定快照座位同桌的其他学生 Id（按快照当时的同桌分组和列数）。</summary>
        private HashSet<string> GetSnapshotDeskmateIds(SeatingSnapshot snap, StudentSeatPair prev)
        {
            HashSet<string> ids = [];
            if (snap == null || prev == null || _classroom == null) return ids;
            bool hasRecordedLayout = snap.Rows > 0 && snap.Columns > 0;
            bool snapshotHasDeskmates = hasRecordedLayout ? snap.HasDeskmates : _classroom.HasDeskmates;
            if (!snapshotHasDeskmates) return ids;
            if (snap.Rows > 0 && snap.Columns > 0
                && snap.IsSeatInactive(prev.Row, prev.Column, _classroom.Columns))
                return ids;
            List<List<int>> groups = snap.DeskmateGroups ?? _classroom.DeskmateGroups;
            List<int> prevGroup = FindDeskmateGroup(prev.Column, groups);
            if (prevGroup.Count < 2) return ids;
            int snapshotColumns = snap.Columns > 0 ? snap.Columns : _classroom.Columns;
            foreach (int col in prevGroup)
            {
                if (col == prev.Column) continue;
                if (col < 0 || col >= snapshotColumns) continue;
                if (snap.IsSeatInactive(prev.Row, col, _classroom.Columns)) continue;
                StudentSeatPair mate = FindSnapshotSeat(snap, prev.Row, col);
                if (mate != null && !string.IsNullOrEmpty(mate.StudentId)
                    && mate.StudentId != prev.StudentId)
                    ids.Add(mate.StudentId);
            }
            return ids;
        }

        /// <summary>
        /// 统计最近若干快照中，当前每名同桌分别与该学生同桌的次数，返回最大值。
        /// 两人桌时与“有没有同桌重复”一致；多人桌时不同同桌不会互相累加。
        /// </summary>
        private int GetMaxDeskmateRepeat(List<SeatingSnapshot> snapshots, Student student, Seat currentSeat)
        {
            if (snapshots == null || snapshots.Count == 0 || student == null || currentSeat == null
                || _classroom == null || !_classroom.HasDeskmates)
                return 0;
            HashSet<string> currentIds = GetCurrentDeskmateIds(student, currentSeat);
            if (currentIds.Count == 0) return 0;

            Dictionary<string, int> counts = [];
            int maxRepeat = 0;
            foreach (SeatingSnapshot snap in snapshots)
            {
                if (snap == null) continue;
                StudentSeatPair prev = snap.GetStudentSeat(student.Id);
                if (prev == null) continue;
                HashSet<string> prevIds = GetSnapshotDeskmateIds(snap, prev);
                if (prevIds.Count == 0) continue;
                foreach (string id in currentIds)
                {
                    if (!prevIds.Contains(id)) continue;
                    counts.TryGetValue(id, out int count);
                    count++;
                    counts[id] = count;
                    if (count > maxRepeat) maxRepeat = count;
                }
            }
            return maxRepeat;
        }

        private List<int> FindDeskmateGroup(int column, List<List<int>> groups)
        {
            List<int> empty = [];
            if (_classroom == null) return empty;
            List<List<int>> source = groups ?? _classroom.DeskmateGroups;
            if (source == null) return empty;
            foreach (List<int> group in source)
            {
                if (group != null && group.Contains(column)) return group;
            }
            return empty;
        }

        private static StudentSeatPair FindSnapshotSeat(SeatingSnapshot snap, int row, int column)
        {
            return snap?.FindStudentSeatAt(row, column);
        }

        private static HistoryMode GetHistoryMode(SeatingRule rule)
        {
            return rule.GetEffectiveType() switch
            {
                RuleType.SameSeatAsPrev or RuleType.NotSameSeatAsPrev => HistoryMode.Seat,
                RuleType.SameRowAsPrev or RuleType.NotSameRowAsPrev => HistoryMode.Row,
                RuleType.SameColumnAsPrev or RuleType.NotSameColumnAsPrev => HistoryMode.Column,
                RuleType.SameAreaAsPrev or RuleType.NotSameAreaAsPrev => HistoryMode.Area,
                RuleType.SameDeskmateAsPrev or RuleType.NotSameDeskmateAsPrev => HistoryMode.Deskmate,
                RuleType.SameEdgeAsPrev or RuleType.NotSameEdgeAsPrev => HistoryMode.Edge,
                _ => HistoryMode.Corner
            };
        }

        private static bool IsPositiveHistoryType(RuleType type)
        {
            return type is RuleType.SameSeatAsPrev or RuleType.SameRowAsPrev
                or RuleType.SameColumnAsPrev or RuleType.SameAreaAsPrev
                or RuleType.SameDeskmateAsPrev or RuleType.SameEdgeAsPrev
                or RuleType.SameCornerAsPrev;
        }

        private bool IsSameHistoryState(SeatingRule rule, HistoryMode mode, SeatingSnapshot snapshot,
            Student student, Seat current, StudentSeatPair previous, SeatLayoutInfo currentLayout,
            SeatLayoutInfo snapshotLayout, string edgeOption, string cornerOption)
        {
            if (previous == null) return false;
            if (_classroom != null && snapshot != null
                && snapshot.IsSeatInactive(previous.Row, previous.Column, _classroom.Columns))
                return false;
            switch (mode)
            {
                case HistoryMode.Seat:
                    return previous.Row == current.Row && previous.Column == current.Column;
                case HistoryMode.Row:
                    return previous.Row == current.Row;
                case HistoryMode.Column:
                    return previous.Column == current.Column;
                case HistoryMode.Area:
                    int radius = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
                    if (radius <= 0) radius = 1;
                    int distance = Math.Abs(previous.Row - current.Row)
                        + Math.Abs(previous.Column - current.Column);
                    return distance <= radius;
                case HistoryMode.Deskmate:
                    return SameDeskmateAsSnapshot(snapshot, student, current);
                case HistoryMode.Edge:
                    return snapshotLayout.IsSelectedEdge(previous.Row, previous.Column, edgeOption)
                        && currentLayout.IsSelectedEdge(current.Row, current.Column, edgeOption);
                case HistoryMode.Corner:
                    return snapshotLayout.IsSelectedCorner(previous.Row, previous.Column, cornerOption)
                        && currentLayout.IsSelectedCorner(current.Row, current.Column, cornerOption);
                default:
                    return false;
            }
        }

        private bool EvalHistory(SeatingRule rule, HistoryMode mode, bool requireSame,
            out double deviation)
        {
            deviation = 0;
            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) return true;

            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            if (snapshots.Count == 0)
            {
                // “不得与历史相同”在没有历史时自然满足；“必须与历史相同”则无依据可满足。
                deviation = requireSame ? 1 : 0;
                return !requireSame;
            }

            // 边/角按各自布局的实际启用座位预先算好，避免每个学生重复扫描座位表。
            SeatLayoutInfo currentLayout = null;
            Dictionary<SeatingSnapshot, SeatLayoutInfo> snapshotLayouts = null;
            string edgeOption = null, cornerOption = null;
            if (mode == HistoryMode.Edge || mode == HistoryMode.Corner)
            {
                currentLayout = GetCurrentLayoutInfo();
                snapshotLayouts = [];
                foreach (SeatingSnapshot snap in snapshots)
                    snapshotLayouts[snap] = GetSnapshotLayoutInfo(snap);
                if (mode == HistoryMode.Edge)
                    edgeOption = rule.GetChoiceParam(SeatingRule.ParamKeys.Edges, "左右边");
                else
                    cornerOption = rule.GetChoiceParam(SeatingRule.ParamKeys.Corners, "四角");
            }

            Dictionary<string, long>[] seatKeyMaps = null;
            Dictionary<string, string[]>[] deskmateMaps = null;
            if (mode == HistoryMode.Seat)
            {
                seatKeyMaps = new Dictionary<string, long>[snapshots.Count];
                for (int i = 0; i < snapshots.Count; i++) seatKeyMaps[i] = GetHistorySeatKeys(snapshots[i]);
            }
            else if (mode == HistoryMode.Deskmate)
            {
                deskmateMaps = new Dictionary<string, string[]>[snapshots.Count];
                for (int i = 0; i < snapshots.Count; i++) deskmateMaps[i] = GetHistoryDeskmates(snapshots[i]);
            }

            int badCount = 0;
            int considered = 0;
            foreach (Student s in matched)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive)
                {
                    if (requireSame) { considered++; badCount++; }
                    continue;
                }
                considered++;
                long currentSeatKey = PackSeatKey(seat.Row, seat.Column);

                bool allSame = true;
                bool anySame = false;
                bool allDifferent = true;
                bool anyDifferent = false;
                for (int snapshotIndex = 0; snapshotIndex < snapshots.Count; snapshotIndex++)
                {
                    SeatingSnapshot snap = snapshots[snapshotIndex];
                    bool same;
                    if (mode == HistoryMode.Seat)
                    {
                        Dictionary<string, long> seatKeys = seatKeyMaps[snapshotIndex];
                        same = seatKeys != null && seatKeys.TryGetValue(s.Id, out long previousSeatKey)
                            && previousSeatKey == currentSeatKey;
                    }
                    else if (mode == HistoryMode.Deskmate)
                    {
                        Dictionary<string, string[]> deskmates = deskmateMaps[snapshotIndex];
                        same = deskmates != null && deskmates.TryGetValue(s.Id, out string[] previousMates)
                            && SameDeskmateAsSnapshotFast(s.Id, seat, previousMates);
                    }
                    else
                    {
                        StudentSeatPair prev = snap.GetStudentSeat(s.Id);
                        same = IsSameHistoryState(rule, mode, snap, s, seat, prev,
                            currentLayout, snapshotLayouts?[snap], edgeOption, cornerOption);
                    }

                    if (same) anySame = true;
                    else allSame = false;
                    if (!same) anyDifferent = true;
                    else allDifferent = false;
                }

                bool satisfied = requireSame
                    ? (rule.HistoryCompareAll ? allSame : anySame)
                    : (rule.HistoryCompareAll ? allDifferent : anyDifferent);
                if (!satisfied) badCount++;
            }

            deviation = considered == 0 ? 0 : (double)badCount / considered;
            return badCount == 0;
        }

        private List<SeatingSnapshot> GetRelevantSnapshots(SeatingRule rule)
        {
            if (_solveRelevantSnapshots != null && rule != null
                && _solveRelevantSnapshots.TryGetValue(rule, out List<SeatingSnapshot> cached))
                return cached;
            List<SeatingSnapshot> list = [];
            if (rule == null) return list;
            int count = rule.GetParamInt(SeatingRule.ParamKeys.Count, 0);
            if (count <= 0) count = rule.HistoryCompareCount;
            if (count <= 0) count = 1;

            // SetHistorySnapshots 已统一按创建时间“新→旧”排序，避免上游列表顺序变化时“最近 N 轮”取错。
            foreach (SeatingSnapshot snapshot in _historyNewestFirst)
            {
                list.Add(snapshot);
                if (list.Count >= count) break;
            }
            if (_solveRelevantSnapshots != null && rule != null) _solveRelevantSnapshots[rule] = list;
            return list;
        }

        /// <summary>
        /// 最近若干轮内，与同一人同桌的次数不超过上限。
        /// </summary>
        private bool EvalDeskmateRepeat(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0 || _classroom == null) return true;

            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            if (snapshots.Count == 0) return true;

            int maxRepeat = rule.GetParamInt(SeatingRule.ParamKeys.MaxRepeat, 2);
            if (maxRepeat < 1) maxRepeat = 1;
            if (maxRepeat > snapshots.Count) maxRepeat = snapshots.Count;

            int badCount = 0;
            int considered = 0;
            double sumDeviation = 0;
            foreach (Student s in matched)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                considered++;

                // 多人同桌时按“与同一名同桌”分别累计，不能把不同同桌的轮次混在一起算作重复。
                int repeat = GetMaxDeskmateRepeat(snapshots, s, seat);
                if (repeat <= maxRepeat) continue;

                badCount++;
                double d = (double)(repeat - maxRepeat) / snapshots.Count;
                if (d > 1) d = 1;
                sumDeviation += d;
            }

            if (considered == 0) { deviation = 0; return true; }
            deviation = sumDeviation / considered;
            return badCount == 0;
        }

        /// <summary>
        /// 当前候选布局与最近若干轮一起计数，每位学生坐前排与坐后排的次数差不超过上限。
        /// </summary>
        private bool EvalFrontBackBalance(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0 || _classroom == null) return true;

            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (n < 1) n = 1;
            int maxDiff = rule.GetParamInt(SeatingRule.ParamKeys.MaxDiff, 1);
            if (maxDiff < 0) maxDiff = 0;

            int badCount = 0;
            int considered = 0;
            double sumDeviation = 0;
            foreach (Student s in matched)
            {
                int front = 0;
                int back = 0;
                int seatedRounds = 0;
                Seat current = GetStudentSeatCached(s);
                if (current != null && current.IsActive)
                {
                    seatedRounds++;
                    if (current.Row <= n - 1) front++;
                    if (current.Row >= Math.Max(0, _classroom.Rows - n)) back++;
                }
                foreach (SeatingSnapshot snap in snapshots)
                {
                    StudentSeatPair prev = snap.GetStudentSeat(s.Id);
                    if (prev == null) continue;
                    int rows = snap.Rows > 0 ? snap.Rows : _classroom.Rows;
                    if (rows <= 0 || prev.Row < 0 || prev.Row >= rows) continue;
                    if (snap.IsSeatInactive(prev.Row, prev.Column, _classroom.Columns)) continue;
                    seatedRounds++;
                    if (prev.Row <= n - 1) front++;
                    if (prev.Row >= Math.Max(0, rows - n)) back++;
                }
                if (seatedRounds == 0) continue;
                considered++;

                int diff = Math.Abs(front - back);
                if (diff <= maxDiff) continue;

                badCount++;
                double d = (double)(diff - maxDiff) / seatedRounds;
                if (d > 1) d = 1;
                sumDeviation += d;
            }

            if (considered == 0) { deviation = 0; return true; }
            deviation = sumDeviation / considered;
            return badCount == 0;
        }

        /// <summary>
        /// 最近 N 份快照逐轮判断：该轮坐在最后 N 排的学生，本轮应比该轮更靠前。
        /// </summary>
        private bool EvalRowCompensation(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0 || _classroom == null) return true;

            List<SeatingSnapshot> snapshots = GetRelevantSnapshots(rule);
            if (snapshots.Count == 0) return true;
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (n < 1) n = 1;

            int checkedCount = 0;
            int badCount = 0;
            foreach (SeatingSnapshot snapshot in snapshots)
            {
                int rows = snapshot.Rows > 0 ? snapshot.Rows : _classroom.Rows;
                if (rows <= 0) continue;
                int backStart = Math.Max(0, rows - n);
                foreach (Student s in matched)
                {
                    Seat seat = GetStudentSeatCached(s);
                    if (seat == null || !seat.IsActive) continue;
                    StudentSeatPair before = snapshot.GetStudentSeat(s.Id);
                    if (before == null || before.Row < backStart || before.Row < 0 || before.Row >= rows) continue;
                    if (snapshot.IsSeatInactive(before.Row, before.Column, _classroom.Columns)) continue;
                    checkedCount++;
                    if (seat.Row >= before.Row) badCount++;
                }
            }

            if (checkedCount == 0) { deviation = 0; return true; }
            deviation = (double)badCount / checkedCount;
            return badCount == 0;
        }

        private bool EvalConsecutiveRow(SeatingRule rule, bool frontRow, out double deviation)
        {
            deviation = 0;
            int limit = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
            if (limit <= 0) limit = 1;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0 || _classroom == null) { deviation = 0; return true; }

            int maxRow = _classroom.Rows - 1;
            int badCount = 0;
            int considered = 0;
            foreach (Student s in matched)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                considered++;

                bool inRow = frontRow ? (seat.Row == 0) : (seat.Row >= maxRow);
                if (!inRow) continue;

                // N 表示“允许的最长连续次数”，连续 N+1 次才违规；
                // 没有任何历史时当前这次也算一次，不应被判定为违规。
                int consecutive = 1;
                foreach (SeatingSnapshot snap in _historyNewestFirst)
                {
                    StudentSeatPair prev = snap.GetStudentSeat(s.Id);
                    if (prev == null) break;
                    int snapshotRows = snap.Rows > 0 ? snap.Rows : _classroom.Rows;
                    bool prevInRow = frontRow ? (prev.Row == 0) : (prev.Row >= snapshotRows - 1);
                    if (!prevInRow) break;
                    if (snap.IsSeatInactive(prev.Row, prev.Column, _classroom.Columns)) break;
                    consecutive++;
                    if (consecutive > limit) break;
                }

                if (consecutive > limit) badCount++;
            }

            deviation = considered == 0 ? 0 : (double)badCount / considered;
            return badCount == 0;
        }

        private bool EvalConsecutiveSeatRange(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int limit = rule.GetParamInt(SeatingRule.ParamKeys.Count, 3);
            if (limit <= 0) limit = 1;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) { deviation = 0; return true; }

            int badCount = 0;
            int considered = 0;
            foreach (Student s in matched)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                considered++;
                bool inRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                    seat.Row, seat.Column, _classroom.Rows, _classroom.Columns);
                if (!inRange) continue;

                // 与“不连续坐后排/前排”一致：N 为允许的最长连续次数。
                int consecutive = 1;
                foreach (SeatingSnapshot snap in _historyNewestFirst)
                {
                    StudentSeatPair prev = snap.GetStudentSeat(s.Id);
                    if (prev == null) break;
                    int snapshotRows = snap.Rows > 0 ? snap.Rows : _classroom.Rows;
                    int snapshotColumns = snap.Columns > 0 ? snap.Columns : _classroom.Columns;
                    if (snap.IsSeatInactive(prev.Row, prev.Column, _classroom.Columns)) break;
                    bool prevInRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        prev.Row, prev.Column, snapshotRows, snapshotColumns);
                    if (!prevInRange) break;
                    consecutive++;
                    if (consecutive > limit) break;
                }
                if (consecutive > limit) badCount++;
            }

            deviation = considered == 0 ? 0 : (double)badCount / considered;
            return badCount == 0;
        }

        #endregion

        #region 扩展规则（反向与原创）

        private bool EvalFixedPositionForbidden(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int row = rule.TargetRow;
            int col = rule.TargetColumn;
            if (_classroom == null || row < 0 || row >= _classroom.Rows || col < 0 || col >= _classroom.Columns)
            {
                deviation = 1;
                return false;
            }

            List<Student> students = GetRuleTargetStudents(rule);
            if (students.Count == 0) return true;

            int placed = 0, bad = 0;
            foreach (Student s in students)
            {
                Seat seat = GetStudentSeatCached(s);
                // 未入座的学生不构成“坐在指定座位”的违规，分母只统计已入座者。
                if (seat == null || !seat.IsActive) continue;
                placed++;
                if (seat.Row == row && seat.Column == col) bad++;
            }
            deviation = placed == 0 ? 0 : (double)bad / placed;
            return bad == 0;
        }

        private bool EvalFrontBackRowExclude(SeatingRule rule, bool front, out double deviation)
        {
            int n = GetLegacyFrontBackN(rule);
            return EvalSeatRangeCore(rule, front ? SeatRangeType.FrontRows : SeatRangeType.BackRows,
                n.ToString(System.Globalization.CultureInfo.InvariantCulture), true, out deviation);
        }

        private bool EvalDistanceBound(SeatingRule rule, bool atLeast, out double deviation)
        {
            deviation = 1.0;
            int target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
            if (target <= 0) target = 1;

            List<Seat> seats = GetPairSeats(rule);
            int targetCount = GetPairTargetCount(rule);
            if (seats.Count < 2)
            {
                if (atLeast && targetCount >= 2) { deviation = 1; return false; }
                deviation = 0;
                return true;
            }

            double badSum = 0;
            int pairs = 0, badPairs = 0;
            for (int i = 0; i < seats.Count; i++)
            {
                for (int j = i + 1; j < seats.Count; j++)
                {
                    pairs++;
                    int dist = Math.Abs(seats[i].Row - seats[j].Row) + Math.Abs(seats[i].Column - seats[j].Column);
                    if (!TryGetDistanceDeviation(dist, target, false, atLeast, out double pairDeviation))
                    {
                        badPairs++;
                        badSum += pairDeviation;
                    }
                }
            }
            deviation = pairs == 0 ? 0 : badSum / pairs;
            if (rule.PairAllRequired) return badPairs == 0;
            return badPairs < pairs;
        }

        private bool EvalGenderAvoidMix(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.5);
            if (target <= 0) return true;
            if (target > 1) target = 1;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) return true;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            List<List<int>> groups = GetDeskGroups();
            int desks = 0, sameGender = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                foreach (List<int> group in groups)
                {
                    if (group.Count < 2) continue;
                    int count = 0;
                    bool relevant = false;
                    bool hasUnknown = false;
                    bool hasMixed = false;
                    Gender? firstGender = null;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive || seat.Student == null) continue;
                        Student deskStudent = seat.Student;
                        count++;
                        if (matchedIds.Contains(deskStudent.Id)) relevant = true;
                        // 同桌中有“其他”或未填写性别的同学时跳过该桌，不参与同性优先约束。
                        if (!IsBinaryGender(deskStudent.Gender)) { hasUnknown = true; continue; }
                        if (firstGender == null) firstGender = deskStudent.Gender;
                        else if (firstGender.Value != deskStudent.Gender) hasMixed = true;
                    }
                    if (count < 2 || !relevant || hasUnknown) continue;
                    desks++;
                    if (!hasMixed) sameGender++;
                }
            }
            if (desks == 0) return true;

            double achieved = (double)sameGender / desks;
            if (achieved >= target) { deviation = 0; return true; }
            deviation = (target - achieved) / target;
            return false;
        }

        private void EnsureGroupHistogramBuffers(int rows, int columns)
        {
            if (_groupHistogramRows.Length < rows)
                _groupHistogramRows = new int[rows];
            if (_groupHistogramCols.Length < columns)
                _groupHistogramCols = new int[columns];
        }

        /// <summary>
        /// 根据当前行/列直方图计算同组所有两两曼哈顿距离之和（结果与逐对枚举完全一致）。
        /// </summary>
        private long ComputeGroupManhattanDistance(int rows, int columns)
        {
            long rowDistance = 0;
            long prefixCount = 0;
            long prefixSum = 0;
            for (int r = 0; r < rows; r++)
            {
                int count = _groupHistogramRows[r];
                if (count == 0) continue;
                rowDistance += count * (r * prefixCount - prefixSum);
                prefixCount += count;
                prefixSum += (long)r * count;
            }
            long colDistance = 0;
            prefixCount = 0;
            prefixSum = 0;
            for (int c = 0; c < columns; c++)
            {
                int count = _groupHistogramCols[c];
                if (count == 0) continue;
                colDistance += count * (c * prefixCount - prefixSum);
                prefixCount += count;
                prefixSum += (long)c * count;
            }
            return rowDistance + colDistance;
        }

        private bool EvalGroupConcentrate(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            double target = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
            if (target <= 0) target = 1;

            Dictionary<string, List<Seat>> byGroup = [];
            List<Student> matched = GetMatchedStudents(rule);
            foreach (Student s in matched)
            {
                string g = s.Group ?? "";
                if (g.Length == 0) continue;
                Seat seat = GetStudentSeatCached(s);
                if (seat == null || !seat.IsActive) continue;
                if (!byGroup.ContainsKey(g)) byGroup[g] = [];
                byGroup[g].Add(seat);
            }

            int badGroups = 0;
            int groups = 0;
            int rows = _classroom.Rows;
            int columns = _classroom.Columns;
            EnsureGroupHistogramBuffers(rows, columns);
            foreach (KeyValuePair<string, List<Seat>> kv in byGroup)
            {
                int count = kv.Value.Count;
                if (count < 2) continue;
                // 成对曼哈顿距离可在 O(同组人数 + 行数 + 列数) 内求出：
                // 先统计行/列直方图，再按前缀人数与前缀坐标和累加绝对差；
                // 结果为整数且与逐对求和完全一致，避免大班同组规则每次评价 O(k²)。
                Array.Clear(_groupHistogramRows, 0, rows);
                Array.Clear(_groupHistogramCols, 0, columns);
                foreach (Seat seat in kv.Value)
                {
                    _groupHistogramRows[seat.Row]++;
                    _groupHistogramCols[seat.Column]++;
                }
                long pairs = (long)count * (count - 1) / 2;
                long distance = ComputeGroupManhattanDistance(rows, columns);
                double avg = pairs == 0 ? 0 : (double)distance / pairs;
                groups++;
                if (avg > target) badGroups++;
            }

            if (groups == 0)
            {
                deviation = 0;
                return true;
            }
            deviation = (double)badGroups / groups;
            return badGroups == 0;
        }

        private bool EvalLeaderAvoidRows(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int n = rule.GetParamInt(SeatingRule.ParamKeys.N, 3);
            if (n <= 0) n = 1;
            double target = rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.8);
            if (target < 0) target = 0;
            if (target > 1) target = 1;

            List<Student> leaders = GetLeaderTargets(rule);
            if (leaders.Count == 0) return true;

            int ok = 0;
            foreach (Student s in leaders)
            {
                Seat seat = GetStudentSeatCached(s);
                if (seat != null && seat.IsActive && seat.Row >= n) ok++;
            }
            double achieved = (double)ok / leaders.Count;
            if (achieved >= target) { deviation = 0; return true; }
            deviation = (target - achieved) / Math.Max(0.01, target);
            return false;
        }

        private bool EvalDeskmateHeightLimit(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int limit = rule.GetParamInt(SeatingRule.ParamKeys.N, 10);
            if (limit < 0) limit = 0;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count < 2) return true;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            List<List<int>> groups = GetDeskGroups();
            int desks = 0;
            int badDesks = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                foreach (List<int> group in groups)
                {
                    int minH = int.MaxValue, maxH = int.MinValue, count = 0;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive || seat.Student == null) continue;
                        if (!matchedIds.Contains(seat.Student.Id)) continue;
                        int h = seat.Student.Height;
                        // Height <=0 视为缺字段，跳过该学生，避免未填写者被当作最矮。
                        if (h <= 0) continue;
                        if (h < minH) minH = h;
                        if (h > maxH) maxH = h;
                        count++;
                    }
                    if (count < 2) continue;
                    desks++;
                    int diff = maxH - minH;
                    if (diff > limit) badDesks++;
                }
            }
            if (desks == 0) return true;
            deviation = (double)badDesks / desks;
            return badDesks == 0;
        }

        private bool EvalAvoidOcclusion(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int gapLimit = rule.GetParamInt(SeatingRule.ParamKeys.MaxHeightGap, 15);
            if (gapLimit < 0) gapLimit = 0;
            int lookBack = rule.GetParamInt(SeatingRule.ParamKeys.N, 1);
            if (lookBack < 1) lookBack = 1;
            bool diagonals = rule.ChoiceParamIs(SeatingRule.ParamKeys.OcclusionMode, "含左右斜后方");

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count == 0) return true;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            int checks = 0, bad = 0;
            double sumExcess = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                for (int c = 0; c < _classroom.Columns; c++)
                {
                    Seat backSeat = _classroom.Seats[r, c];
                    if (backSeat == null || !backSeat.IsActive || backSeat.Student == null) continue;
                    Student back = backSeat.Student;
                    if (!matchedIds.Contains(back.Id) || !back.HasHeight) continue;

                    for (int k = 1; k <= lookBack && r - k >= 0; k++)
                    {
                        int from = diagonals ? Math.Max(0, c - 1) : c;
                        int to = diagonals ? Math.Min(_classroom.Columns - 1, c + 1) : c;
                        for (int fc = from; fc <= to; fc++)
                        {
                            Seat frontSeat = _classroom.Seats[r - k, fc];
                            if (frontSeat == null || !frontSeat.IsActive || frontSeat.Student == null) continue;
                            Student front = frontSeat.Student;
                            // 缺身高无法比较，直接跳过；避免未填写者被当成“不会挡人”。
                            if (!front.HasHeight) continue;
                            checks++;
                            int gap = front.Height - back.Height;
                            if (gap > gapLimit)
                            {
                                bad++;
                                sumExcess += Math.Min(1.0, (double)(gap - gapLimit) / Math.Max(1, gapLimit));
                            }
                        }
                    }
                }
            }
            if (checks == 0) return true;
            deviation = Math.Min(1.0, (bad + sumExcess) / checks);
            return bad == 0;
        }

        private bool EvalDeskmateGradeBalance(SeatingRule rule, out double deviation)
        {
            deviation = 0;
            int need = rule.GetParamInt(SeatingRule.ParamKeys.N, 15);
            if (need < 0) need = 0;

            List<Student> matched = GetMatchedStudents(rule);
            if (matched.Count < 2) return true;
            HashSet<string> matchedIds = GetMatchedIds(rule, matched);

            List<List<int>> groups = GetDeskGroups();
            int desks = 0;
            int badDesks = 0;
            for (int r = 0; r < _classroom.Rows; r++)
            {
                foreach (List<int> group in groups)
                {
                    int minG = int.MaxValue, maxG = int.MinValue, count = 0;
                    foreach (int c in group)
                    {
                        if (c < 0 || c >= _classroom.Columns) continue;
                        Seat seat = _classroom.Seats[r, c];
                        if (seat == null || !seat.IsActive || seat.Student == null) continue;
                        if (!matchedIds.Contains(seat.Student.Id)) continue;
                        int g = seat.Student.Grade;
                        // Grade 超出有效范围视为缺字段，跳过该学生。
                        if (g < 0 || g > 100) continue;
                        if (g < minG) minG = g;
                        if (g > maxG) maxG = g;
                        count++;
                    }
                    if (count < 2) continue;
                    desks++;
                    int diff = maxG - minG;
                    if (need > 0 && diff < need) badDesks++;
                }
            }
            if (desks == 0) return true;
            deviation = (double)badDesks / desks;
            return badDesks == 0;
        }

        private bool EvalGroupLeaderRequired(SeatingRule rule, out double deviation)
        {
            GroupLeaderSummary summary = BuildGroupLeaderSummary(rule);
            deviation = summary.Deviation;
            return summary.IssueCount == 0;
        }

        #endregion
    }
}
