using System.Collections.Generic;
using ClassSeating.Models;
using ClassSeating.Services;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 座位编辑动作与“固定位置”规则的交叉判断与提醒文案。
    /// 停用座位、顶替座位上的学生都不会自动改写固定位置规则（规则语义与数据保持一致），
    /// 但规则一旦继续指向已停用的座位或换了人，排座就会报冲突，所以确认框与操作结果里
    /// 必须把这一后果说清楚。判定集合取自 RuleEngine.CollectFixedPositionRules，
    /// 与排座诊断“固定座位已停用”的口径完全一致：本类只做判断与拼串，
    /// 不修改规则、评分、优先级、容差与文件语义。
    /// </summary>
    public static class SeatEditFeedback
    {
        /// <summary>
        /// 当前生效的固定位置规则（启用、硬性、非区域选择）。规则数据异常时返回空集，
        /// 与座位图固定缓存的兜底一致：判定失败不能挡住正常的座位编辑。
        /// </summary>
        public static List<SeatingRule> ActiveFixedRules(ClassGroup group)
        {
            List<SeatingRule> result = [];
            try
            {
                if (group == null || group.Classroom == null || group.Students == null || group.Rules == null)
                    return result;
                RuleEngine engine = new(group.Classroom, group.Students, group.Rules);
                foreach (SeatingRule rule in engine.CollectFixedPositionRules())
                    if (rule != null) result.Add(rule);
            }
            catch
            {
                // 保持空集合：按“没有固定规则”处理，不额外弹窗打断操作。
            }
            return result;
        }

        /// <summary>规则是否显式指向该行列；未填排/列号的规则由诊断单独提示，这里不算命中。</summary>
        public static bool RuleTargetsSeat(SeatingRule rule, int row, int column)
        {
            return rule != null && row >= 0 && column >= 0
                && rule.TargetRow == row && rule.TargetColumn == column;
        }

        /// <summary>命中指定座位的固定位置规则（保持规则列表顺序，便于文案稳定）。</summary>
        public static List<SeatingRule> RulesTargetingSeat(IEnumerable<SeatingRule> fixedRules, Seat seat)
        {
            List<SeatingRule> hits = [];
            if (seat == null || fixedRules == null) return hits;
            foreach (SeatingRule rule in fixedRules)
                if (RuleTargetsSeat(rule, seat.Row, seat.Column)) hits.Add(rule);
            return hits;
        }

        /// <summary>该座位是否为某个生效固定位置规则的目标座位。</summary>
        public static bool SeatIsFixedTarget(IEnumerable<SeatingRule> fixedRules, Seat seat)
        {
            return RulesTargetingSeat(fixedRules, seat).Count > 0;
        }

        /// <summary>一组座位里被生效固定位置规则命中的“规则条数”（同一条规则命中多个座位只计一次）。</summary>
        public static int CountFixedRulesOnSeats(IEnumerable<SeatingRule> fixedRules, IEnumerable<Seat> seats)
        {
            if (fixedRules == null || seats == null) return 0;
            List<SeatingRule> hits = [];
            foreach (Seat seat in seats)
            {
                if (seat == null) continue;
                foreach (SeatingRule rule in fixedRules)
                {
                    if (rule == null || !RuleTargetsSeat(rule, seat.Row, seat.Column)) continue;
                    if (!hits.Contains(rule)) hits.Add(rule);
                }
            }
            return hits.Count;
        }

        /// <summary>学生是否被生效固定位置规则点名（安排在其它座位时规则就会与实际不一致）。</summary>
        public static bool StudentHasFixedRule(IEnumerable<SeatingRule> fixedRules, Student student)
        {
            if (fixedRules == null || student == null || string.IsNullOrEmpty(student.Id)) return false;
            foreach (SeatingRule rule in fixedRules)
            {
                if (rule?.StudentIds == null) continue;
                if (rule.StudentIds.Contains(student.Id)) return true;
            }
            return false;
        }

        /// <summary>停用单个座位的确认框补充说明；该座位没有被固定位置规则指向时返回空串。</summary>
        public static string FixedSeatDisableNote(IEnumerable<SeatingRule> fixedRules, Seat seat)
        {
            List<SeatingRule> hits = RulesTargetingSeat(fixedRules, seat);
            if (hits.Count == 0) return "";
            if (hits.Count == 1)
                return "该座位是固定位置规则“" + RuleName(hits[0]) + "”指定的座位，停用后规则仍指向这个座位。";
            return "该座位同时被 " + hits.Count + " 条固定位置规则指定，停用后这些规则仍指向这个座位。";
        }

        /// <summary>停用单个座位的确认框补充说明（直接按班级取生效规则）。</summary>
        public static string FixedSeatDisableNote(ClassGroup group, Seat seat)
        {
            return seat == null ? "" : FixedSeatDisableNote(ActiveFixedRules(group), seat);
        }

        /// <summary>批量停用的确认框补充说明；没有命中固定位置规则时返回空串。</summary>
        public static string FixedRangeDisableNote(IEnumerable<SeatingRule> fixedRules, IEnumerable<Seat> seats)
        {
            int count = CountFixedRulesOnSeats(fixedRules, seats);
            if (count == 0) return "";
            return "其中 " + count + " 条固定位置规则指向这些座位，停用后规则仍会指向已停用座位，排座时会报冲突。";
        }

        /// <summary>
        /// 安排学生成功后的固定位置提醒：被安排的学生本身有固定位置、或该座位是固定位置规则的目标座位时，
        /// 规则与实际座位已不一致，提示用户去规则页确认；两者都没有命中时返回空串。
        /// </summary>
        public static string AssignFixedNote(IEnumerable<SeatingRule> fixedRules, Seat seat, Student chosen)
        {
            List<string> notes = [];
            if (StudentHasFixedRule(fixedRules, chosen)) notes.Add("该学生另有固定位置规则");
            if (SeatIsFixedTarget(fixedRules, seat)) notes.Add("该座位是固定位置规则指定的座位");
            return notes.Count == 0 ? "" : "注意：" + string.Join("，", notes) + "，请确认规则是否仍需保留。";
        }

        /// <summary>安排学生成功后的固定位置提醒（直接按班级取生效规则）。</summary>
        public static string AssignFixedNote(ClassGroup group, Seat seat, Student chosen)
        {
            return AssignFixedNote(ActiveFixedRules(group), seat, chosen);
        }

        /// <summary>规则名兜底，与排座诊断保持同一写法。</summary>
        private static string RuleName(SeatingRule rule)
        {
            return string.IsNullOrEmpty(rule?.Name) ? "未命名规则" : rule.Name;
        }
    }
}
