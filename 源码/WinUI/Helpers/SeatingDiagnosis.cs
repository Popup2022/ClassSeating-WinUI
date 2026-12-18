using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 基于可验证矛盾的排座诊断：硬约束报告确定冲突，软约束只提示偏好冲突。
    /// </summary>
    public static class SeatingDiagnosis
    {
        /// <summary>
        /// 单次诊断内的只读缓存：同一规则的学生集合、有效座位满足性、启用座位与学生映射
        /// 在各类冲突检查间复用，避免规则多/班级大时反复扫描全班并重复匹配自定义条件。
        /// </summary>
        private sealed class DiagnosisCache
        {
            public readonly Dictionary<SeatingRule, HashSet<string>> RuleStudentIds = new();
            public readonly Dictionary<SeatingRule, HashSet<string>> FixedStudentIds = new();
            public readonly Dictionary<SeatingRule, HashSet<string>> MatchedPairIds = new();
            public readonly Dictionary<SeatingRule, Dictionary<Seat, bool>> SeatSatisfaction = new();
            public List<Seat> ActiveSeats;
            public Dictionary<string, Seat> SeatByStudentId;
        }

        public static List<string> Build(SeatingResult result, ClassGroup cls, bool timedOut)
        {
            List<string> messages = [];
            if (cls == null || cls.Classroom == null) return messages;
            Classroom room = cls.Classroom;
            List<SeatingRule> rules = cls.Rules ?? [];

            HashSet<SeatingRule> activeRules = CollectActiveRules(rules);
            HashSet<SeatingRule> mandatoryHardRules = CollectMandatoryHardRules(rules);
            DiagnosisCache cache = new();
            CheckRuleInputs(rules, cls, room, activeRules, messages);
            CheckCompositeStructure(rules, activeRules, messages);
            CheckFixedSeatConflicts(rules, cls, room, activeRules, mandatoryHardRules, cache, messages);
            CheckRangeCapacity(rules, cls, room, activeRules, mandatoryHardRules, cache, messages);
            CheckFixedSeatAgainstRequirements(rules, cls, room, activeRules, mandatoryHardRules, cache, messages);
            CheckHardCapacityConflicts(rules, cls, room, activeRules, mandatoryHardRules, cache, messages);
            CheckOppositePairRules(rules, cls, room, activeRules, cache, messages);
            CheckDistanceBounds(rules, cls, activeRules, cache, messages);
            CheckMissingStudents(rules, cls, activeRules, messages);
            CheckDuplicateRules(rules, messages);
            CheckRangeVersusSort(rules, mandatoryHardRules, result, messages);

            bool timeLimit = timedOut
                || (result != null && result.StopReason == SolveStopReason.TimeLimit);
            if (timeLimit)
                messages.Add("计算时间达到上限仍未收敛。可增大“均衡档计算时长”，或暂时降低低优先级规则。");
            else if (result != null && result.StopReason == SolveStopReason.NoImprovement)
                messages.Add("连续多轮尝试都没有找到更好的方案，已提前结束。可尝试更换随机种子或放宽部分软约束。");
            else if (result != null && result.StopReason == SolveStopReason.NoMovableSeats)
                messages.Add("没有可移动的座位（可能所有学生都被固定座位规则固定），只能按当前分配输出。");
            if (result != null && !result.IsSuccess && messages.Count == 0)
                messages.Add("未发现明显的规则矛盾，可能是约束过紧导致无法同时满足。建议先放宽低优先级软规则，再逐步收紧。");

            return messages;
        }

        private static List<SeatingRule> GetTopLevelRules(List<SeatingRule> rules)
        {
            HashSet<string> childIds = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !IsComposite(rule)) continue;
                foreach (string id in RuleTree.CollectDescendantIds(rules, rule))
                    childIds.Add(id);
            }
            List<SeatingRule> result = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !rule.IsEnabled || rule.Usage == RuleUsage.SubRuleOnly) continue;
                if (string.IsNullOrEmpty(rule.Id)) continue;
                if (childIds.Contains(rule.Id)) continue;
                result.Add(rule);
            }
            return result;
        }

        private static Dictionary<string, SeatingRule> BuildRuleMap(List<SeatingRule> rules)
        {
            Dictionary<string, SeatingRule> map = [];
            foreach (SeatingRule rule in rules)
                if (rule != null && !string.IsNullOrEmpty(rule.Id)) map[rule.Id] = rule;
            return map;
        }

        private static bool IsComposite(SeatingRule rule)
        {
            return rule != null && (rule.IsComposite || RuleTree.IsCompositeType(rule.RuleType));
        }

        private static int CountDistinctNonEmptyIds(List<string> ids)
        {
            HashSet<string> set = new(StringComparer.Ordinal);
            if (ids != null)
                foreach (string id in ids)
                    if (!string.IsNullOrWhiteSpace(id)) set.Add(id.Trim());
            return set.Count;
        }

        private static bool IsCustomNote(SeatingRule rule)
        {
            if (rule == null) return false;
            return rule.GetEffectiveType() == RuleType.Custom
                && (rule.StudentSelector != StudentSelectorType.ByCustom
                    || string.IsNullOrWhiteSpace(rule.StudentSelectorValue));
        }

        private static CompositeOperator GetCompositeOperator(SeatingRule rule)
        {
            return RuleTree.OperatorOf(rule);
        }

        private static HashSet<SeatingRule> CollectActiveRules(List<SeatingRule> rules)
        {
            Dictionary<string, SeatingRule> map = BuildRuleMap(rules);
            HashSet<SeatingRule> result = [];
            foreach (SeatingRule rule in GetTopLevelRules(rules))
                CollectActiveRules(rule, map, result, []);
            return result;
        }

        private static void CollectActiveRules(SeatingRule rule, Dictionary<string, SeatingRule> map,
            HashSet<SeatingRule> result, HashSet<SeatingRule> visiting)
        {
            if (rule == null || !rule.IsEnabled || !visiting.Add(rule)) return;
            result.Add(rule);
            if (!IsComposite(rule) || rule.ChildRuleIds == null) return;
            foreach (string childId in rule.ChildRuleIds)
                if (childId != null && map.TryGetValue(childId, out SeatingRule child))
                    CollectActiveRules(child, map, result, visiting);
        }

        private static HashSet<SeatingRule> CollectMandatoryHardRules(List<SeatingRule> rules)
        {
            Dictionary<string, SeatingRule> map = BuildRuleMap(rules);
            HashSet<SeatingRule> result = [];
            foreach (SeatingRule rule in GetTopLevelRules(rules))
            {
                if (rule.Priority != RulePriority.Hard) continue;
                CollectMandatoryHardRules(rule, map, result, []);
            }
            return result;
        }

        private static void CollectMandatoryHardRules(SeatingRule rule, Dictionary<string, SeatingRule> map,
            HashSet<SeatingRule> result, HashSet<SeatingRule> visiting)
        {
            if (rule == null || !rule.IsEnabled || !visiting.Add(rule)) return;
            if (!IsComposite(rule))
            {
                result.Add(rule);
                return;
            }
            if (GetCompositeOperator(rule) != CompositeOperator.And || rule.ChildRuleIds == null) return;
            foreach (string childId in rule.ChildRuleIds)
                if (childId != null && map.TryGetValue(childId, out SeatingRule child))
                    CollectMandatoryHardRules(child, map, result, visiting);
        }

        private static void AddConstraintConflict(List<string> messages, bool mandatoryHard, string detail)
        {
            messages.Add(mandatoryHard
                ? "确定无法同时满足：" + detail
                : "偏好冲突（可能无法同时满足，可调整优先级）：" + detail);
        }

        private static void CheckRuleInputs(List<SeatingRule> rules, ClassGroup cls, Classroom room,
            HashSet<SeatingRule> activeRules, List<string> messages)
        {
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !activeRules.Contains(rule) || IsComposite(rule)) continue;
                if (rule.TypeUnknown || IsCustomNote(rule)) continue;
                RuleType type = rule.GetEffectiveType();
                if (!RuleInput.ValidateSelector(rule, room.Rows, cls.Students, out RuleInputIssue selectorIssue))
                    messages.Add("规则输入有误：" + selectorIssue.Message + "（规则：" + RuleTree.DisplayName(rule) + "）");
                RuleTypeInfo info = RuleCatalog.Get(type);
                if (info != null && info.Subject == RuleSubjectKind.StudentPair
                    && rule.StudentSelector == StudentSelectorType.Individual
                    && CountDistinctNonEmptyIds(rule.StudentIds) < 2)
                {
                    messages.Add("规则输入有误：两人关系规则至少需要 2 名不同学生（规则："
                        + RuleTree.DisplayName(rule) + "）");
                }
                if (!RuleInput.ValidateParams(rule, out string paramIssue))
                    messages.Add("规则输入有误：" + paramIssue + "（规则：" + RuleTree.DisplayName(rule) + "）");
                if (!RuleInput.UsesSeatRange(type)) continue;
                if (!RuleInput.ValidateSeatRange(rule.SeatRange, rule.SeatRangeValue, room.Rows, room.Columns,
                    out string seatRangeIssue))
                    messages.Add("规则输入有误（座位范围）：" + seatRangeIssue
                        + "（规则：" + RuleTree.DisplayName(rule) + "）");
            }
        }

        /// <summary>
        /// 规则组结构诊断：与 RuleEngine.DescribeInvalidRule / 求解预检口径一致，
        /// 检查失效引用、空子规则列表、重复/自引用/缺失/类型未知子规则；不把“子规则全部停用”误报为无效。
        /// </summary>
        private static void CheckCompositeStructure(List<SeatingRule> rules,
            HashSet<SeatingRule> activeRules, List<string> messages)
        {
            Dictionary<string, SeatingRule> map = BuildRuleMap(rules);
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !activeRules.Contains(rule) || !IsComposite(rule)) continue;
                string name = SafeName(rule);
                if (rule.HasInvalidCompositeReferences)
                {
                    messages.Add("规则组“" + name + "”包含无效或缺失的子规则引用，将按未满足处理，请重新勾选子规则。");
                    continue;
                }
                if (rule.ChildRuleIds == null || rule.ChildRuleIds.Count == 0)
                {
                    messages.Add("规则组“" + name + "”还没有子规则，将按未满足处理，请至少勾选一条子规则。");
                    continue;
                }
                List<string> issues = [];
                HashSet<string> seen = new(StringComparer.Ordinal);
                foreach (string childId in rule.ChildRuleIds)
                {
                    if (string.IsNullOrWhiteSpace(childId))
                    {
                        if (!issues.Contains("包含空子规则 ID")) issues.Add("包含空子规则 ID");
                    }
                    else if (childId == rule.Id)
                    {
                        if (!issues.Contains("包含自引用子规则")) issues.Add("包含自引用子规则");
                    }
                    else if (!seen.Add(childId))
                    {
                        issues.Add("包含重复的子规则“" + childId + "”");
                    }
                    else if (!map.TryGetValue(childId, out SeatingRule child))
                    {
                        issues.Add("引用了不存在的子规则（" + childId + "）");
                    }
                    else if (child.TypeUnknown)
                    {
                        issues.Add("包含无法识别类型的子规则“" + SafeName(child) + "”");
                    }
                }
                if (issues.Count > 0)
                {
                    messages.Add("规则组“" + name + "”" + string.Join("；", issues)
                        + "，将按未满足处理，请重新勾选子规则。");
                }
            }
            // 嵌套层级上限与引擎 MaxDepth 失败关闭一致：只对启用且作为顶层入口的规则组报一次，
            // 避免同一棵规则树在每个嵌套节点重复告警。
            foreach (SeatingRule root in GetTopLevelRules(rules))
            {
                if (!IsComposite(root)) continue;
                if (RuleTree.GetSubtreeMaxDepth(rules, root,
                        child => child != null && activeRules.Contains(child) && !IsCustomNote(child))
                    <= RuleTree.MaxDepth) continue;
                messages.Add("规则组“" + SafeName(root) + "”的嵌套超过 " + RuleTree.MaxDepth
                    + " 层，超过部分将按未满足处理，请精简规则链。");
            }
        }

        private static void CheckFixedSeatConflicts(List<SeatingRule> rules, ClassGroup cls,
            Classroom room, HashSet<SeatingRule> activeRules,
            HashSet<SeatingRule> mandatoryHardRules, DiagnosisCache cache, List<string> messages)
        {
            Dictionary<string, HashSet<string>> seatClaims = [];
            Dictionary<string, HashSet<string>> hardSeatClaims = [];
            Dictionary<string, HashSet<string>> studentClaims = [];
            Dictionary<string, HashSet<string>> hardStudentClaims = [];
            Dictionary<string, List<SeatingRule>> seatRules = [];
            Dictionary<string, List<SeatingRule>> studentRules = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !activeRules.Contains(rule)) continue;
                if (rule.GetEffectiveType() != RuleType.FixedPosition) continue;
                bool mandatoryHard = mandatoryHardRules.Contains(rule);
                int row = rule.TargetRow;
                int col = rule.TargetColumn;
                if (row < 0 || col < 0)
                {
                    AddConstraintConflict(messages, mandatoryHard, "固定座位未指定有效的排号或列号：" + SafeName(rule));
                    continue;
                }
                if (row >= room.Rows || col >= room.Columns)
                {
                    AddConstraintConflict(messages, mandatoryHard, "固定座位超出教室范围（第 "
                        + (row + 1) + " 排第 " + (col + 1) + " 列）：" + SafeName(rule));
                    continue;
                }
                Seat target = room.Seats[row, col];
                if (target == null || !target.IsActive)
                {
                    AddConstraintConflict(messages, mandatoryHard, "固定座位已停用（第 "
                        + (row + 1) + " 排第 " + (col + 1) + " 列）：" + SafeName(rule));
                    continue;
                }
                string key = row + ":" + col;
                foreach (string id in GetFixedStudentIds(rule, cls, cache))
                {
                    AddClaim(seatClaims, hardSeatClaims, key, id, mandatoryHard);
                    AddClaim(studentClaims, hardStudentClaims, id, key, mandatoryHard);
                    AddRuleReference(seatRules, key, rule);
                    AddRuleReference(studentRules, id, rule);
                }
            }
            foreach (KeyValuePair<string, HashSet<string>> kv in seatClaims)
            {
                if (kv.Value.Count <= 1) continue;
                string[] parts = kv.Key.Split(':');
                int row = int.Parse(parts[0]);
                int col = int.Parse(parts[1]);
                bool certain = hardSeatClaims.TryGetValue(kv.Key, out HashSet<string> hard)
                    && hard.Count > 1;
                List<string> studentNames = [];
                foreach (string id in kv.Value) studentNames.Add(FindStudentName(cls, id));
                List<SeatingRule> claimedBy = seatRules.TryGetValue(kv.Key, out List<SeatingRule> seatRuleList)
                    ? seatRuleList : [];
                AddConstraintConflict(messages, certain, "多个固定位置规则占用同一座位（第 "
                    + (row + 1) + " 排第 " + (col + 1) + " 列），涉及 " + kv.Value.Count + " 名学生："
                    + JoinLimited(studentNames, 5) + "（规则：" + JoinRuleNames(claimedBy) + "）");
            }
            foreach (KeyValuePair<string, HashSet<string>> kv in studentClaims)
            {
                if (kv.Value.Count <= 1) continue;
                bool certain = hardStudentClaims.TryGetValue(kv.Key, out HashSet<string> hard)
                    && hard.Count > 1;
                List<string> seatTexts = DescribeSeatKeys(kv.Value);
                List<SeatingRule> claimedBy = studentRules.TryGetValue(kv.Key, out List<SeatingRule> studentRuleList)
                    ? studentRuleList : [];
                AddConstraintConflict(messages, certain, "同一名学生“" + FindStudentName(cls, kv.Key)
                    + "”被多条固定位置规则分别固定到 " + string.Join("、", seatTexts)
                    + "（规则：" + JoinRuleNames(claimedBy) + "）");
            }
        }

        private static void AddRuleReference(Dictionary<string, List<SeatingRule>> map, string key,
            SeatingRule rule)
        {
            if (!map.TryGetValue(key, out List<SeatingRule> rules))
            {
                rules = [];
                map[key] = rules;
            }
            if (!rules.Contains(rule)) rules.Add(rule);
        }

        private static List<string> DescribeSeatKeys(IEnumerable<string> keys)
        {
            List<(int Row, int Col)> seats = [];
            foreach (string key in keys)
            {
                string[] parts = key.Split(':');
                if (parts.Length != 2 || !int.TryParse(parts[0], out int row)
                    || !int.TryParse(parts[1], out int col)) continue;
                seats.Add((row, col));
            }
            seats.Sort((a, b) => a.Row != b.Row ? a.Row.CompareTo(b.Row) : a.Col.CompareTo(b.Col));
            List<string> texts = [];
            foreach ((int row, int col) in seats)
                texts.Add("第 " + (row + 1) + " 排第 " + (col + 1) + " 列");
            return texts;
        }

        private static string JoinLimited(List<string> values, int limit)
        {
            if (values == null || values.Count == 0) return "未知";
            int shown = Math.Min(values.Count, Math.Max(1, limit));
            string text = string.Join("、", values.GetRange(0, shown));
            if (values.Count > shown) text += " 等";
            return text;
        }

        private static string JoinRuleNames(List<SeatingRule> rules)
        {
            List<string> names = [];
            if (rules != null)
            {
                foreach (SeatingRule rule in rules)
                {
                    string name = SafeName(rule);
                    if (!names.Contains(name)) names.Add(name);
                }
            }
            return JoinLimited(names, 5);
        }

        private static void AddClaim(Dictionary<string, HashSet<string>> claims,
            Dictionary<string, HashSet<string>> hardClaims, string key, string value, bool mandatoryHard)
        {
            if (!claims.TryGetValue(key, out HashSet<string> values))
            {
                values = [];
                claims[key] = values;
            }
            values.Add(value);
            if (!mandatoryHard) return;
            if (!hardClaims.TryGetValue(key, out HashSet<string> hardValues))
            {
                hardValues = [];
                hardClaims[key] = hardValues;
            }
            hardValues.Add(value);
        }

        private static bool IsSeatConstraintRule(SeatingRule rule)
        {
            if (rule == null) return false;
            RuleType type = rule.GetEffectiveType();
            return type == RuleType.FixedPosition || type == RuleType.NotFixedPosition
                || type == RuleType.MustInSeatRange || type == RuleType.NotInSeatRange
                || type == RuleType.MustBeFrontRow || type == RuleType.MustBeBackRow
                || type == RuleType.NotInFrontRows || type == RuleType.NotInBackRows
                || (type == RuleType.Custom && rule.StudentSelector == StudentSelectorType.ByCustom
                    && !string.IsNullOrWhiteSpace(rule.StudentSelectorValue));
        }

        private static bool SeatSatisfiesRule(SeatingRule rule, Seat seat, Classroom room)
        {
            RuleType type = rule.GetEffectiveType();
            int row = seat.Row;
            int col = seat.Column;
            switch (type)
            {
                case RuleType.FixedPosition:
                    return IsValidTarget(rule, room) && row == rule.TargetRow && col == rule.TargetColumn;
                case RuleType.NotFixedPosition:
                    return IsValidTarget(rule, room) && (row != rule.TargetRow || col != rule.TargetColumn);
                case RuleType.MustBeFrontRow:
                    return row < Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                case RuleType.MustBeBackRow:
                    return row >= room.Rows - Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                case RuleType.NotInFrontRows:
                    return row >= Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                case RuleType.NotInBackRows:
                    return row < room.Rows - Math.Max(1, rule.GetParamInt(SeatingRule.ParamKeys.N, 3));
                case RuleType.MustInSeatRange:
                    return SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        row, col, room.Rows, room.Columns);
                case RuleType.NotInSeatRange:
                    return !SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        row, col, room.Rows, room.Columns);
                case RuleType.Custom:
                    bool inRange = SeatingRule.IsSeatInRange(rule.SeatRange, rule.SeatRangeValue,
                        row, col, room.Rows, room.Columns);
                    return rule.Polarity == RulePolarity.Negative ? !inRange : inRange;
                default:
                    return false;
            }
        }

        private static bool IsValidTarget(SeatingRule rule, Classroom room)
        {
            int row = rule.TargetRow;
            int col = rule.TargetColumn;
            return row >= 0 && row < room.Rows && col >= 0 && col < room.Columns;
        }

        private static HashSet<string> GetExistingStudentIds(ClassGroup cls)
        {
            HashSet<string> existing = [];
            foreach (Student student in cls.Students)
                if (student != null) existing.Add(student.Id);
            return existing;
        }

        private static HashSet<string> GetFixedStudentIds(SeatingRule rule, ClassGroup cls,
            DiagnosisCache cache)
        {
            if (cache.FixedStudentIds.TryGetValue(rule, out HashSet<string> cached)) return cached;
            HashSet<string> existing = GetExistingStudentIds(cls);
            HashSet<string> ids = [];
            if (rule.StudentIds != null)
            {
                foreach (string id in rule.StudentIds)
                    if (!string.IsNullOrEmpty(id) && existing.Contains(id)) ids.Add(id);
            }
            cache.FixedStudentIds[rule] = ids;
            return ids;
        }

        private static HashSet<string> GetRuleStudentIds(SeatingRule rule, ClassGroup cls,
            DiagnosisCache cache)
        {
            if (cache.RuleStudentIds.TryGetValue(rule, out HashSet<string> cached)) return cached;
            HashSet<string> ids = CollectRuleStudentIds(rule, cls, cache);
            cache.RuleStudentIds[rule] = ids;
            return ids;
        }

        private static HashSet<string> CollectRuleStudentIds(SeatingRule rule, ClassGroup cls,
            DiagnosisCache cache)
        {
            // 按所在区域选择器的对象随当前座位动态变化，无法静态展开为全班名单做“确定冲突”证明；
            // 运行期由 RuleEngine 按实际启用座位评价，求解器也不会把动态区域规则写入静态 Hard 允许域。
            if (rule.StudentSelector == StudentSelectorType.ByArea) return [];
            RuleType type = rule.GetEffectiveType();
            bool hasIds = rule.StudentIds != null && rule.StudentIds.Count > 0;
            bool pairExplicitIds = rule.StudentSelector == StudentSelectorType.All
                && rule.StudentIds != null && rule.StudentIds.Count >= 2
                && RuleCatalog.Get(type)?.Subject == RuleSubjectKind.StudentPair;
            // 固定座位始终按显式名单；禁止座位仅在“指定学生”或旧版“所有学生+名单”时按名单，
            // “所有学生排除…”的名单是排除项，不能当成作用对象。
            // 两人关系规则与引擎 GetPairSeats / 求解器同口径：旧版“所有学生+≥2 名单”按显式名单取人。
            if (hasIds && (type == RuleType.FixedPosition
                || pairExplicitIds
                || rule.StudentSelector == StudentSelectorType.Individual
                || (type == RuleType.NotFixedPosition && rule.StudentSelector == StudentSelectorType.All)))
                return GetFixedStudentIds(rule, cls, cache);

            HashSet<string> ids = [];
            foreach (Student student in cls.Students)
                if (student != null && rule.IsStudentMatch(student)) ids.Add(student.Id);
            return ids;
        }

        private static List<Seat> GetActiveSeats(Classroom room, DiagnosisCache cache)
        {
            if (cache.ActiveSeats != null) return cache.ActiveSeats;
            List<Seat> seats = [];
            for (int row = 0; row < room.Rows; row++)
            {
                for (int col = 0; col < room.Columns; col++)
                {
                    Seat seat = room.Seats[row, col];
                    if (seat != null && seat.IsActive) seats.Add(seat);
                }
            }
            cache.ActiveSeats = seats;
            return seats;
        }

        private static bool SeatSatisfiesRuleCached(SeatingRule rule, Seat seat, Classroom room,
            DiagnosisCache cache)
        {
            if (!cache.SeatSatisfaction.TryGetValue(rule, out Dictionary<Seat, bool> map))
            {
                map = [];
                cache.SeatSatisfaction[rule] = map;
            }
            if (map.TryGetValue(seat, out bool result)) return result;
            result = SeatSatisfiesRule(rule, seat, room);
            map[seat] = result;
            return result;
        }

        private static int CountAllowedSeats(SeatingRule rule, Classroom room, DiagnosisCache cache)
        {
            int count = 0;
            foreach (Seat seat in GetActiveSeats(room, cache))
                if (SeatSatisfiesRuleCached(rule, seat, room, cache)) count++;
            return count;
        }

        private static void CheckRangeCapacity(List<SeatingRule> rules, ClassGroup cls,
            Classroom room, HashSet<SeatingRule> activeRules,
            HashSet<SeatingRule> mandatoryHardRules, DiagnosisCache cache, List<string> messages)
        {
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !activeRules.Contains(rule) || !IsSeatConstraintRule(rule)) continue;
                if (rule.GetEffectiveType() == RuleType.FixedPosition) continue;
                int matched = GetRuleStudentIds(rule, cls, cache).Count;
                if (matched == 0) continue;
                int allowed = CountAllowedSeats(rule, room, cache);
                if (matched <= allowed) continue;
                AddConstraintConflict(messages, mandatoryHardRules.Contains(rule),
                    "规则“" + SafeName(rule) + "”涉及 " + matched
                    + " 名学生，但满足其固定/范围限制的有效座位只有 " + allowed + " 个");
            }
        }

        private static void CheckFixedSeatAgainstRequirements(List<SeatingRule> rules, ClassGroup cls,
            Classroom room, HashSet<SeatingRule> activeRules,
            HashSet<SeatingRule> mandatoryHardRules, DiagnosisCache cache, List<string> messages)
        {
            List<(SeatingRule Rule, HashSet<string> Ids)> requirements = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !activeRules.Contains(rule)) continue;
                if (!IsSeatConstraintRule(rule) || rule.GetEffectiveType() == RuleType.FixedPosition) continue;
                requirements.Add((rule, GetRuleStudentIds(rule, cls, cache)));
            }

            foreach (SeatingRule fixedRule in rules)
            {
                if (fixedRule == null || !activeRules.Contains(fixedRule)
                    || fixedRule.GetEffectiveType() != RuleType.FixedPosition) continue;
                int row = fixedRule.TargetRow;
                int col = fixedRule.TargetColumn;
                if (!IsValidTarget(fixedRule, room)) continue;
                Seat target = room.Seats[row, col];
                if (target == null || !target.IsActive) continue;
                bool reported = false;
                foreach (string id in GetFixedStudentIds(fixedRule, cls, cache))
                {
                    foreach ((SeatingRule requirement, HashSet<string> requirementIds) in requirements)
                    {
                        if (!requirementIds.Contains(id)) continue;
                        if (SeatSatisfiesRuleCached(requirement, target, room, cache)) continue;
                        bool certain = mandatoryHardRules.Contains(fixedRule)
                            && mandatoryHardRules.Contains(requirement);
                        AddConstraintConflict(messages, certain, "“" + SafeName(fixedRule) + "”把 "
                            + FindStudentName(cls, id) + " 固定在第 " + (row + 1) + " 排第 "
                            + (col + 1) + " 列，但与“" + SafeName(requirement) + "”冲突");
                        reported = true;
                        break;
                    }
                    if (reported) break;
                }
            }
        }

        private static void CheckHardCapacityConflicts(List<SeatingRule> rules, ClassGroup cls,
            Classroom room, HashSet<SeatingRule> activeRules,
            HashSet<SeatingRule> mandatoryHardRules, DiagnosisCache cache, List<string> messages)
        {
            List<Seat> activeSeats = GetActiveSeats(room, cache);
            List<SeatingRule> hardRules = [];
            foreach (SeatingRule rule in rules)
                if (rule != null && mandatoryHardRules.Contains(rule) && IsSeatConstraintRule(rule))
                    hardRules.Add(rule);

            Dictionary<string, List<Seat>> hardAllowed = BuildAllowedSeatMap(hardRules, cls, room, activeSeats, cache);
            bool hardFeasible = true;
            foreach (KeyValuePair<string, List<Seat>> kv in hardAllowed)
            {
                if (kv.Value.Count != 0) continue;
                hardFeasible = false;
                AddConstraintConflict(messages, true, DescribeNoCommonSeat(kv.Key, hardRules, cls, cache));
            }
            if (hardFeasible && !CanAssignAll(hardAllowed, activeSeats)) hardFeasible = false;
            if (!hardFeasible)
            {
                if (!HasConstraintConflict(messages, "确定无法同时满足"))
                    AddConstraintConflict(messages, true, "硬性固定/范围约束需要为 "
                        + hardAllowed.Count + " 名学生分配座位，但不存在满足全部约束的分配");
                return;
            }

            List<SeatingRule> preferenceRules = [];
            foreach (SeatingRule rule in rules)
                if (rule != null && activeRules.Contains(rule) && IsSeatConstraintRule(rule))
                    preferenceRules.Add(rule);
            Dictionary<string, List<Seat>> preferenceAllowed = BuildAllowedSeatMap(
                preferenceRules, cls, room, activeSeats, cache);
            bool preferencesFeasible = true;
            foreach (KeyValuePair<string, List<Seat>> kv in preferenceAllowed)
            {
                if (kv.Value.Count != 0) continue;
                preferencesFeasible = false;
                AddConstraintConflict(messages, false, DescribeNoCommonSeat(kv.Key, preferenceRules, cls, cache));
            }
            if (preferencesFeasible && !CanAssignAll(preferenceAllowed, activeSeats)) preferencesFeasible = false;
            if (!preferencesFeasible && !HasConstraintConflict(messages, "偏好冲突"))
                AddConstraintConflict(messages, false, "固定/范围偏好需要为 " + preferenceAllowed.Count
                    + " 名学生分配座位，但不存在同时满足这些偏好的分配");
        }

        private static Dictionary<string, List<Seat>> BuildAllowedSeatMap(List<SeatingRule> rules,
            ClassGroup cls, Classroom room, List<Seat> activeSeats, DiagnosisCache cache)
        {
            Dictionary<string, List<SeatingRule>> constraints = [];
            foreach (SeatingRule rule in rules)
            {
                foreach (string id in GetRuleStudentIds(rule, cls, cache))
                {
                    if (!constraints.TryGetValue(id, out List<SeatingRule> list))
                    {
                        list = [];
                        constraints[id] = list;
                    }
                    list.Add(rule);
                }
            }
            Dictionary<string, List<Seat>> allowed = [];
            foreach (KeyValuePair<string, List<SeatingRule>> kv in constraints)
            {
                List<Seat> seats = [];
                foreach (Seat seat in activeSeats)
                {
                    bool matches = true;
                    foreach (SeatingRule rule in kv.Value)
                    {
                        if (SeatSatisfiesRuleCached(rule, seat, room, cache)) continue;
                        matches = false;
                        break;
                    }
                    if (matches) seats.Add(seat);
                }
                allowed[kv.Key] = seats;
            }
            return allowed;
        }

        private static bool CanAssignAll(Dictionary<string, List<Seat>> allowed, List<Seat> activeSeats)
        {
            if (allowed.Count > activeSeats.Count) return false;
            Dictionary<Seat, string> owner = [];
            foreach (string id in allowed.Keys)
            {
                HashSet<Seat> seen = [];
                if (!TryAssign(id, allowed, owner, seen)) return false;
            }
            return true;
        }

        private static bool TryAssign(string id, Dictionary<string, List<Seat>> allowed,
            Dictionary<Seat, string> owner, HashSet<Seat> seen)
        {
            foreach (Seat seat in allowed[id])
            {
                if (!seen.Add(seat)) continue;
                if (!owner.TryGetValue(seat, out string previous) || TryAssign(previous, allowed, owner, seen))
                {
                    owner[seat] = id;
                    return true;
                }
            }
            return false;
        }

        private static string DescribeNoCommonSeat(string id, List<SeatingRule> rules, ClassGroup cls,
            DiagnosisCache cache)
        {
            HashSet<string> names = [];
            foreach (SeatingRule rule in rules)
                if (GetRuleStudentIds(rule, cls, cache).Contains(id)) names.Add(SafeName(rule));
            return "学生“" + FindStudentName(cls, id) + "”同时受到“"
                + string.Join("、", names) + "”等固定/范围约束，但没有共同可坐的有效座位";
        }

        private static bool HasConstraintConflict(List<string> messages, string prefix)
        {
            foreach (string message in messages)
                if (message != null && message.StartsWith(prefix, StringComparison.Ordinal)) return true;
            return false;
        }

        private static string FindStudentName(ClassGroup cls, string id)
        {
            foreach (Student s in cls.Students)
                if (s != null && s.Id == id) return s.Name;
            return "该学生";
        }

        private static void CheckOppositePairRules(List<SeatingRule> rules, ClassGroup cls,
            Classroom room, HashSet<SeatingRule> activeRules, DiagnosisCache cache, List<string> messages)
        {
            string[,] pairs = new string[,]
            {
                { "同排（要求）", "同排（禁止）" },
                { "同列（要求）", "同列（禁止）" },
                { "同桌（要求）", "同桌（禁止）" },
                { "左右相邻（要求）", "左右相邻（禁止）" },
                { "前后相邻（要求）", "前后相邻（禁止）" }
            };
            RuleType[] positive =
            {
                RuleType.SameRowRequired, RuleType.SameColumnRequired, RuleType.DeskmatePair,
                RuleType.LeftRightAdjacent, RuleType.FrontBackAdjacent
            };
            RuleType[] negative =
            {
                RuleType.SameRowForbidden, RuleType.SameColumnForbidden, RuleType.DeskmateForbidden,
                RuleType.NotLeftRightAdjacent, RuleType.NotFrontBackAdjacent
            };

            for (int i = 0; i < positive.Length; i++)
            {
                List<SeatingRule> positives = FindEnabledRules(rules, activeRules, positive[i]);
                List<SeatingRule> negatives = FindEnabledRules(rules, activeRules, negative[i]);
                foreach (SeatingRule pos in positives)
                {
                    HashSet<string> posIds = CollectMatchedStudentIds(pos, cls, room, cache);
                    if (posIds.Count < 2) continue;
                    foreach (SeatingRule neg in negatives)
                    {
                        // 只有两条规则实际共同作用于至少 2 名学生时，同一对学生才会被同时要求与禁止。
                        HashSet<string> negIds = CollectMatchedStudentIds(neg, cls, room, cache);
                        int shared = 0;
                        foreach (string id in posIds)
                        {
                            if (!negIds.Contains(id)) continue;
                            if (++shared >= 2) break;
                        }
                        if (shared < 2) continue;
                        messages.Add("“" + pairs[i, 0] + "”与“" + pairs[i, 1]
                            + "”同时启用，并共同作用于至少 2 名学生，互相矛盾（" + SafeName(pos) + " / "
                            + SafeName(neg) + "）。");
                    }
                }
            }
        }

        private static List<SeatingRule> FindEnabledRules(List<SeatingRule> rules,
            HashSet<SeatingRule> activeRules, RuleType type)
        {
            List<SeatingRule> result = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !rule.IsEnabled || !activeRules.Contains(rule)) continue;
                if (rule.GetEffectiveType() == type) result.Add(rule);
            }
            return result;
        }

        private static HashSet<string> CollectMatchedStudentIds(SeatingRule rule, ClassGroup cls,
            Classroom room, DiagnosisCache cache)
        {
            if (cache.MatchedPairIds.TryGetValue(rule, out HashSet<string> cached)) return cached;
            HashSet<string> ids = [];
            if (rule == null || cls == null || cls.Students == null)
            {
                return ids;
            }
            HashSet<string> existing = GetExistingStudentIds(cls);
            bool explicitIds = rule.StudentIds != null && rule.StudentIds.Count >= 2
                && (rule.StudentSelector == StudentSelectorType.Individual
                    || rule.StudentSelector == StudentSelectorType.All);
            if (explicitIds)
            {
                foreach (string id in rule.StudentIds)
                    if (!string.IsNullOrEmpty(id) && existing.Contains(id)) ids.Add(id);
                cache.MatchedPairIds[rule] = ids;
                return ids;
            }
            foreach (Student student in cls.Students)
            {
                if (student == null || !rule.IsStudentMatch(student)) continue;
                if (rule.StudentSelector == StudentSelectorType.ByArea)
                {
                    Seat seat = FindSeat(room, student.Id, cache);
                    if (seat == null || !seat.IsActive) continue;
                    if (!SeatingRule.TryParseAreaSelectorRows(rule.StudentSelectorValue,
                        room == null ? 0 : room.Rows, out int first, out int last)
                        || seat.Row < first || seat.Row > last) continue;
                }
                ids.Add(student.Id);
            }
            cache.MatchedPairIds[rule] = ids;
            return ids;
        }

        private static Seat FindSeat(Classroom room, string studentId, DiagnosisCache cache)
        {
            if (room == null || room.Seats == null) return null;
            if (cache.SeatByStudentId == null)
            {
                Dictionary<string, Seat> map = [];
                for (int r = 0; r < room.Rows; r++)
                {
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Seat seat = room.Seats[r, c];
                        if (seat != null && seat.Student != null && seat.Student.Id != null
                            && !map.ContainsKey(seat.Student.Id))
                            map[seat.Student.Id] = seat;
                    }
                }
                cache.SeatByStudentId = map;
            }
            if (studentId != null && cache.SeatByStudentId.TryGetValue(studentId, out Seat found))
                return found;
            return null;
        }

        private static void CheckDistanceBounds(List<SeatingRule> rules, ClassGroup cls,
            HashSet<SeatingRule> activeRules, DiagnosisCache cache, List<string> messages)
        {
            List<(SeatingRule Rule, int Bound, string Label, HashSet<string> Ids)> lowerBounds = [];
            List<(SeatingRule Rule, int Bound, string Label, HashSet<string> Ids)> upperBounds = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !rule.IsEnabled || !activeRules.Contains(rule)) continue;
                RuleType type = rule.GetEffectiveType();
                if (type != RuleType.DistanceAtLeast && type != RuleType.DistanceAtMost
                    && type != RuleType.DistanceGreaterThan && type != RuleType.DistanceLessThan)
                    continue;
                int d = rule.GetParamInt(SeatingRule.ParamKeys.Distance, 3);
                HashSet<string> ids = GetRuleStudentIds(rule, cls, cache);
                if (ids.Count < 2) continue;
                // 曼哈顿距离为整数：严格边界换算成等价的闭区间上下限，
                // 例如 > N 等价于 ≥ N+1，< N 等价于 ≤ N-1。
                if (type == RuleType.DistanceAtLeast)
                {
                    int min = d <= 0 ? 1 : d;
                    lowerBounds.Add((rule, min, "距离下限 " + min, ids));
                }
                else if (type == RuleType.DistanceGreaterThan)
                {
                    int min = d + 1;
                    lowerBounds.Add((rule, min, "距离下限 " + min + "（要求 > " + d + "）", ids));
                }
                else if (type == RuleType.DistanceAtMost)
                {
                    int max = d <= 0 ? 1 : d;
                    upperBounds.Add((rule, max, "距离上限 " + max, ids));
                }
                else
                {
                    int max = d - 1;
                    if (max < 1)
                    {
                        // 不同学生至少相隔 1 格，< 1 的下限不存在任何可行座位组合。
                        messages.Add("规则“" + SafeName(rule) + "”要求两人距离 < " + d
                            + " 格，但不同学生无法坐在同一座位，不存在可行组合。");
                        continue;
                    }
                    upperBounds.Add((rule, max, "距离上限 " + max + "（要求 < " + d + "）", ids));
                }
            }
            // 只有两条规则确实约束到同一对学生且都要求“所有两两组合”时才必然矛盾；
            // 不同学生组各自的距离上下限不能直接比较。
            foreach (var lower in lowerBounds)
            {
                foreach (var upper in upperBounds)
                {
                    if (lower.Bound <= upper.Bound) continue;
                    bool lowerAll = lower.Rule.PairAllRequired || lower.Ids.Count <= 2;
                    bool upperAll = upper.Rule.PairAllRequired || upper.Ids.Count <= 2;
                    if (!lowerAll || !upperAll) continue;
                    int shared = 0;
                    foreach (string id in lower.Ids)
                        if (upper.Ids.Contains(id)) shared++;
                    if (shared < 2) continue;
                    messages.Add("规则“" + SafeName(lower.Rule) + "”的" + lower.Label
                        + " 大于规则“" + SafeName(upper.Rule) + "”的" + upper.Label
                        + "，且作用于同一批学生，不存在同时满足的座位组合。");
                    return;
                }
            }
        }

        private static void CheckMissingStudents(List<SeatingRule> rules, ClassGroup cls,
            HashSet<SeatingRule> activeRules, List<string> messages)
        {
            foreach (SeatingRule rule in rules)
            {
                // 只检查当前真正生效的规则：停用的规则组不应再产生矛盾/缺学生提示。
                if (rule == null || !rule.IsEnabled || !activeRules.Contains(rule)) continue;
                if (rule.TypeUnknown || IsCustomNote(rule)) continue;
                if (rule.HasInvalidStudentReferences
                    && (rule.StudentSelector == StudentSelectorType.All
                        || rule.StudentSelector == StudentSelectorType.Individual))
                {
                    messages.Add("规则“" + SafeName(rule) + "”的显式名单包含无效的学生引用，将按未满足处理。");
                    continue;
                }
                bool individual = rule.StudentSelector == StudentSelectorType.Individual;
                bool allExcept = rule.StudentSelector == StudentSelectorType.AllExcept;
                bool legacyAll = rule.StudentSelector == StudentSelectorType.All
                    && rule.StudentIds != null && rule.StudentIds.Count > 0;
                if (!individual && !allExcept && !legacyAll) continue;
                if (rule.StudentIds == null || rule.StudentIds.Count == 0)
                {
                    if (individual)
                        messages.Add("规则“" + SafeName(rule) + "”按名单指定学生，但名单为空。");
                    else if (allExcept)
                        messages.Add("规则“" + SafeName(rule) + "”的排除名单为空。");
                    continue;
                }
                int missing = RuleInput.CountMissingStudentIds(rule.StudentIds, cls.Students);
                if (missing > 0)
                {
                    messages.Add(allExcept
                        ? "规则“" + SafeName(rule) + "”的排除名单引用了 " + missing
                            + " 名已不存在的学生（已忽略），请重新选择学生。"
                        : "规则“" + SafeName(rule) + "”引用了 " + missing
                            + " 名已不存在的学生（可能已删除或跨班复制），请重新选择学生。");
                }
                else if (allExcept && rule.HasInvalidStudentReferences)
                {
                    messages.Add("规则“" + SafeName(rule) + "”的排除名单包含不存在或无效的学生引用（已忽略）。");
                }
            }
        }

        /// <summary>同一判定条件被多条规则重复表达时，会同时满足/同时未满足，提示合并。</summary>
        private static void CheckDuplicateRules(List<SeatingRule> rules, List<string> messages)
        {
            HashSet<SeatingRule> topLevel = [.. GetTopLevelRules(rules)];
            Dictionary<string, List<SeatingRule>> groups = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !rule.IsEnabled || !topLevel.Contains(rule)) continue;
                if (rule.Usage == RuleUsage.SubRuleOnly) continue;
                if (rule.TypeUnknown || IsCustomNote(rule)) continue;
                if (IsComposite(rule) || (rule.ChildRuleIds != null && rule.ChildRuleIds.Count > 0)) continue;
                string signature = rule.GetSemanticSignature();
                if (!groups.TryGetValue(signature, out List<SeatingRule> list))
                {
                    list = [];
                    groups[signature] = list;
                }
                list.Add(rule);
            }
            foreach (List<SeatingRule> list in groups.Values)
            {
                if (list.Count < 2) continue;
                if (list.Count == 2)
                {
                    messages.Add("规则“" + SafeName(list[0]) + "”与“" + SafeName(list[1])
                        + "”的判定条件完全相同，会同时满足或同时未满足；建议保留一条，避免重复统计。");
                    continue;
                }
                List<string> names = [];
                int shown = Math.Min(list.Count, 5);
                for (int i = 0; i < shown; i++) names.Add("“" + SafeName(list[i]) + "”");
                string joined = string.Join("、", names) + (list.Count > shown ? " 等" : "");
                messages.Add("规则" + joined + "（共 " + list.Count
                    + " 条）的判定条件完全相同，会同时满足或同时未满足；建议只保留一条，避免重复统计。");
            }
        }

        /// <summary>
        /// “必须坐前/后 N 排”等硬性范围规则与排序规则优先级冲突时，
        /// 排序规则只能尽量接近，不可能完全满足，需要向用户说明原因。
        /// </summary>
        private static void CheckRangeVersusSort(List<SeatingRule> rules,
            HashSet<SeatingRule> mandatoryHardRules, SeatingResult result, List<string> messages)
        {
            if (result == null || !result.IsSuccess) return;
            if (result.SoftConstraintsSatisfied >= result.SoftConstraintsTotal) return;

            SeatingRule rangeRule = null;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !mandatoryHardRules.Contains(rule)) continue;
                RuleType type = rule.GetEffectiveType();
                bool isFrontBackRange = rule.SeatRange == SeatRangeType.FrontRows
                    || rule.SeatRange == SeatRangeType.BackRows;
                bool isRange = type == RuleType.MustBeFrontRow || type == RuleType.MustBeBackRow
                    || ((type == RuleType.MustInSeatRange
                            || (type == RuleType.Custom
                                && rule.StudentSelector == StudentSelectorType.ByCustom
                                && !string.IsNullOrWhiteSpace(rule.StudentSelectorValue)
                                && rule.Polarity == RulePolarity.Positive))
                        && isFrontBackRange);
                if (!isRange) continue;
                rangeRule = rule;
                break;
            }
            if (rangeRule == null) return;

            SeatingRule sortRule = null;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !rule.IsEnabled) continue;
                RuleType type = rule.GetEffectiveType();
                if (type != RuleType.VisionPriority && type != RuleType.VisionPriorityReversed
                    && type != RuleType.HeightSort) continue;
                if (rule.Priority == RulePriority.Hard) continue;
                if (!IsRuleViolated(rule, result)) continue;
                sortRule = rule;
                break;
            }
            if (sortRule == null) return;

            messages.Add("“" + SafeName(rangeRule) + "”是硬约束，把部分学生固定在教室前/后部；"
                + "而“" + SafeName(sortRule) + "”要求按视力/身高排序。被固定的学生未必在排序上占优，"
                + "排序规则只能尽量接近。若更希望满足排序，可降低“" + SafeName(rangeRule)
                + "”的优先级或缩小其范围。");
        }

        private static bool IsRuleViolated(SeatingRule rule, SeatingResult result)
        {
            if (result.Violations == null) return false;
            foreach (RuleViolation violation in result.Violations)
            {
                if (!string.IsNullOrEmpty(rule.Id) && violation.RuleId == rule.Id) return true;
                if (!string.IsNullOrEmpty(rule.Name) && violation.RuleName == rule.Name) return true;
            }
            return false;
        }

        private static string SafeName(SeatingRule rule)
        {
            return string.IsNullOrEmpty(rule.Name) ? "未命名规则" : rule.Name;
        }
    }
}
