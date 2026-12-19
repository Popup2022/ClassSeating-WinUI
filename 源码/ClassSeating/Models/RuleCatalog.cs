using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>
    /// 单个参数的说明（用来自动生成规则编辑器的输入控件与提示文字）
    /// </summary>
    public class RuleParamSpec
    {
        public string Key;
        public string Label;      // 显示名，如“距离”“排数”
        public ParamValueType Type;
        public string DefaultValue;
        public double Min;
        public double Max;
        public double Step;
        public string Unit;       // 单位，如“格”“排”“次”
        public string Help;       // 取值说明（新手直接照此填写）
        public string[] Options;  // 枚举可选值

        public RuleParamSpec(string key, string label, ParamValueType type, string defaultValue,
            double min, double max, double step, string unit, string help)
        {
            Key = key; Label = label; Type = type; DefaultValue = defaultValue;
            Min = min; Max = max; Step = step; Unit = unit; Help = help;
        }

        public RuleParamSpec(string key, string label, ParamValueType type, string defaultValue,
            string[] options, string help)
        {
            Key = key; Label = label; Type = type; DefaultValue = defaultValue;
            Min = 0; Max = 0; Step = 0; Unit = ""; Help = help; Options = options;
        }
    }

    /// <summary>
    /// 一种规则（动作）的元数据
    /// </summary>
    public class RuleTypeInfo
    {
        public RuleType Type;
        public string Name;            // 动作名，如“坐在座位范围”
        public string Category;        // 分类
        public RuleSubjectKind Subject;
        public bool Graded;            // 是否为“排序/分布”类（可渐进优化）
        public bool SupportsPolarity;  // 是否支持“正向/反向”
        public RuleType? NegativeEquivalent; // 反向时等价的动作
        public List<RuleParamSpec> Params = [];
        public string Help;            // 规则用途说明
        public string Example;         // 示例句子
        public string Criteria;        // 判定口径：更具体的“怎样算满足”说明（留空则按分类使用统一口径）

        public RuleTypeInfo(RuleType type, string name, string category,
            RuleSubjectKind subject, string help, string example)
        {
            Type = type; Name = name; Category = category; Subject = subject;
            Help = help; Example = example;
        }

        public RuleTypeInfo Add(RuleParamSpec spec)
        {
            Params.Add(spec);
            return this;
        }

        /// <summary>
        /// 声明正向动作在“禁止出现”方向下等价的反向类型。
        /// 只允许从正向条目指向反向别名，反向条目不要再指回来：
        /// 双向指向会让正向动作也被判定成“反向别名”，在分类列表中被隐藏，
        /// 并在编辑器里把“固定/座位范围”等正向规则误显示成“禁止出现”。
        /// </summary>
        public RuleTypeInfo WithPolarity(RuleType negative)
        {
            SupportsPolarity = true;
            NegativeEquivalent = negative;
            return this;
        }

        public RuleTypeInfo AsGraded()
        {
            Graded = true;
            return this;
        }

        public RuleTypeInfo WithCriteria(string criteria)
        {
            Criteria = criteria;
            return this;
        }

        public override string ToString()
        {
            return Name;
        }
    }

    /// <summary>
    /// 规则目录：集中维护每种规则的动作名、作用对象、参数含义与示例。
    /// 规则编辑器和新手帮助都从这里取信息，避免“参数值”说不清楚。
    /// </summary>
    public static class RuleCatalog
    {
        public const string CatSeat = "座位位置";
        public const string CatPair = "两人关系";
        public const string CatMulti = "多人关系";
        public const string CatSort = "排序梯度";
        public const string CatDeskmate = "同桌搭配";
        public const string CatDistribution = "分布与管理";
        public const string CatHistory = "历史对比";
        public const string CatComposite = "规则组合";
        public const string CatOther = "其他";

        private static Dictionary<RuleType, RuleTypeInfo> _map;
        private static List<RuleTypeInfo> _all;

        static RuleCatalog()
        {
            Build();
        }

        private static void Build()
        {
            _map = new Dictionary<RuleType, RuleTypeInfo>();
            _all = [];

            // ============ 座位位置 ============
            Add(new RuleTypeInfo(RuleType.FixedPosition, "固定在某个座位", CatSeat,
                RuleSubjectKind.StudentSet,
                "把指定学生钉在某一排某一列，排/列都从 1 开始数。",
                "张三 · 固定在某个座位 第1排第3列")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Row, "排号", ParamValueType.Int, "1", 1, 30, 1, "排",
                    "从讲台一侧往后的第几排，1 表示最靠近讲台。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Column, "列号", ParamValueType.Int, "1", 1, 30, 1, "列",
                    "从左往右第几列，1 表示最左边。"))
                .WithPolarity(RuleType.NotFixedPosition));

            Add(new RuleTypeInfo(RuleType.MustInSeatRange, "坐在座位范围", CatSeat,
                RuleSubjectKind.StudentSet,
                "要求某些学生只能坐在指定范围内（如前三排、某几列、某个矩形区域）。方向选“禁止出现”就变成禁止坐进该范围。",
                "所有学生 · 坐在座位范围 前2排")
                .WithPolarity(RuleType.NotInSeatRange));

            Add(new RuleTypeInfo(RuleType.MustBeFrontRow, "坐在前N排", CatSeat,
                RuleSubjectKind.StudentSet,
                "要求某些学生必须待在最靠近讲台的前 N 排内。N 为排数，1 表示只有第一排。",
                "视力 4.6-4.9 的学生 · 坐在前N排 前2排")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "排数N", ParamValueType.Int, "2", 1, 20, 1, "排",
                    "允许的最大排号，例如填 3 表示第1~3排都可以。"))
                .WithPolarity(RuleType.NotInFrontRows));

            Add(new RuleTypeInfo(RuleType.MustBeBackRow, "坐在后N排", CatSeat,
                RuleSubjectKind.StudentSet,
                "要求某些学生必须待在后 N 排。N 为排数，1 表示最后一排。",
                "身高 175-190cm 的学生 · 坐在后N排 后2排")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "排数N", ParamValueType.Int, "2", 1, 20, 1, "排",
                    "允许的最小排号，例如填 2 表示倒数第1~2排都可以。"))
                .WithPolarity(RuleType.NotInBackRows));

            // ============ 两人关系 ============
            RuleTypeInfo sameRow = new RuleTypeInfo(RuleType.SameRowRequired, "同排", CatPair,
                RuleSubjectKind.StudentPair,
                "让两个（或一组）学生坐在同一排。方向选“禁止出现”表示不能同排。",
                "张三 与 李四 · 同排").WithPolarity(RuleType.SameRowForbidden);
            Add(sameRow);
            Add(new RuleTypeInfo(RuleType.SameRowForbidden, "不同排", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生不能坐在同一排。",
                "张三 与 李四 · 不同排"));

            RuleTypeInfo sameCol = new RuleTypeInfo(RuleType.SameColumnRequired, "同列", CatPair,
                RuleSubjectKind.StudentPair,
                "让两个学生坐在同一列（前后方向对齐）。方向选“禁止出现”表示不能同列。",
                "张三 与 李四 · 同列").WithPolarity(RuleType.SameColumnForbidden);
            Add(sameCol);
            Add(new RuleTypeInfo(RuleType.SameColumnForbidden, "不同列", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生不能坐在同一列。",
                "张三 与 李四 · 不同列"));

            RuleTypeInfo adjacent = new RuleTypeInfo(RuleType.LeftRightAdjacent, "左右相邻", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生必须紧挨着坐（同一排、列号相差 1），通常就是“同桌”。方向选“禁止出现”表示不能左右相邻。",
                "张三 与 李四 · 左右相邻").WithPolarity(RuleType.NotLeftRightAdjacent);
            Add(adjacent);
            Add(new RuleTypeInfo(RuleType.NotLeftRightAdjacent, "不能左右相邻", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生不能紧挨着坐。",
                "张三 与 李四 · 不能左右相邻"));

            Add(new RuleTypeInfo(RuleType.FrontBackAdjacent, "前后相邻", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生必须前后紧邻（同一列、排号相差 1）。",
                "张三 与 李四 · 前后相邻")
                .WithPolarity(RuleType.NotFrontBackAdjacent));

            Add(new RuleTypeInfo(RuleType.DeskmatePair, "成为同桌", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生必须坐在同一张桌子（由教室设置里的同桌分组决定）。方向选“禁止出现”表示禁止成为同桌。",
                "张三 与 李四 · 成为同桌").WithPolarity(RuleType.DeskmateForbidden));

            Add(new RuleTypeInfo(RuleType.DeskmateForbidden, "不能成为同桌", CatPair,
                RuleSubjectKind.StudentPair,
                "两个学生不能坐在同一张桌子。",
                "张三 与 李四 · 不能成为同桌"));

            Add(new RuleTypeInfo(RuleType.DistanceLessThan, "两人距离小于N", CatPair,
                RuleSubjectKind.StudentPair,
                "两人座位之间的曼哈顿距离（排差 + 列差）必须小于 N。相邻座位距离为 1。",
                "张三 与 李四 · 两人距离小于N 2格")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "距离上限N", ParamValueType.Int, "2", 1, 20, 1, "格",
                    "按“排差 + 列差”计算：同桌相邻 = 1，隔一列 = 2。填 2 表示必须挨着或斜对角。"))
                .WithPolarity(RuleType.DistanceAtLeast));

            Add(new RuleTypeInfo(RuleType.DistanceGreaterThan, "两人距离大于N", CatPair,
                RuleSubjectKind.StudentPair,
                "两人座位之间的曼哈顿距离必须大于 N，用来把爱讲话的学生分开。",
                "张三 与 李四 · 两人距离大于N 2格")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "距离下限N", ParamValueType.Int, "2", 1, 20, 1, "格",
                    "按“排差 + 列差”计算，填 2 表示至少隔一列或隔一排。"))
                .WithPolarity(RuleType.DistanceAtMost));

            // ============ 多人关系 ============
            Add(new RuleTypeInfo(RuleType.MultiSameDesk, "多人同桌", CatMulti,
                RuleSubjectKind.StudentPair,
                "让勾选的多名学生全部坐在同一张桌子。每桌人数由教室设置决定，支持每桌 2 人以上的大桌。",
                "甲、乙、丙 · 多人同桌")
                .AsGraded()
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "每桌上限", ParamValueType.Int, "4", 2, 6, 1, "人",
                    "用于提示该桌子最多能容纳几人；实际以教室的同桌分组为准。")));

            Add(new RuleTypeInfo(RuleType.MultiTogether, "多人就近", CatMulti,
                RuleSubjectKind.StudentPair,
                "让勾选的多名学生相互靠近，任意两人的座位距离都不超过 N 格。适合学习小组或需要互相照看的学生。",
                "甲、乙、丙 · 多人就近 3格")
                .AsGraded()
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "最大相距", ParamValueType.Int, "3", 1, 20, 1, "格",
                    "按“排差 + 列差”计算，任意两人的距离都不超过该值。")));

            Add(new RuleTypeInfo(RuleType.MultiApart, "多人分散", CatMulti,
                RuleSubjectKind.StudentPair,
                "让勾选的多名学生彼此远离，任意两人的座位距离都不少于 N 格。适合把爱讲话的小团体拆开。",
                "甲、乙、丙 · 多人分散 3格")
                .AsGraded()
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "最小相距", ParamValueType.Int, "3", 1, 20, 1, "格",
                    "按“排差 + 列差”计算，任意两人的距离都不少于该值。")));

            // ============ 排序与分布 ============
            // 判定口径统一为“存在逆序即未满足”：优先级只决定冲突时的取舍顺序，不再改变判定宽严。
            RuleTypeInfo vision = new RuleTypeInfo(RuleType.VisionPriority, "视力优先坐前排", CatSort,
                RuleSubjectKind.StudentSet,
                "把入座学生按视力从差到好排序，视力越差越靠讲台。视力差在“最小差异”以内的学生视为相当，不要求先后。",
                "所有学生 · 视力优先坐前排")
                .AsGraded()
                .WithPolarity(RuleType.VisionPriorityReversed)
                .WithCriteria("按视力排序后逐对检查：视力差在“最小差异”以内的学生视为相当，不要求先后；其余每对中视力更差的学生必须坐在视力更好者的同排或更靠前，存在相反配对会计入原始偏差，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.MinGap, "最小差异", ParamValueType.Double, "0.1", 0, 2, 0.1, "",
                    "视力差小于或等于该值的学生视为“相当”，互相之间不要求前后顺序；填 0 表示任何差异都要排序。"));
            Add(vision);

            RuleTypeInfo height = new RuleTypeInfo(RuleType.HeightSort, "身高矮坐前排", CatSort,
                RuleSubjectKind.StudentSet,
                "按身高从矮到高排序，矮的坐前排、高的坐后排，避免挡视线。身高差在“最小差异”以内的学生视为相当。",
                "所有学生 · 身高矮坐前排")
                .AsGraded()
                .WithCriteria("按身高排序后逐对检查：身高差在“最小差异”以内的学生视为相当，不要求先后；其余每对中更矮的学生必须坐在更高者的同排或更靠前，存在相反配对会计入原始偏差，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Direction, "排序方向", ParamValueType.Enum, "升序",
                    new string[] { "升序", "降序" },
                    "升序=矮的坐前排（默认）；降序=高的坐前排。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.MinGap, "最小差异", ParamValueType.Double, "3", 0, 50, 1, "cm",
                    "身高差小于或等于该值的学生视为“相当”，互相之间不要求前后顺序；填 0 表示差 1cm 也要排。"));
            Add(height);

            Add(new RuleTypeInfo(RuleType.AvoidOcclusion, "避免遮挡（前排不挡后排）", CatSort,
                RuleSubjectKind.StudentSet,
                "按身高检查前后排视线：前排学生比后方学生高出较多时视为挡住视线。可调整允许身高差、向后检查的排数，以及是否把左右斜后方也算进来。未填写身高的学生跳过，不参与判定。",
                "所有学生 · 避免遮挡（前排不挡后排） 前排比后排高出 ≤ 15 cm（向后检查 1 排，仅正后方）")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.MaxHeightGap, "允许身高差", ParamValueType.Int, "15", 0, 80, 5, "cm",
                    "前排学生比后排高出超过该值时判为遮挡；0 表示前后排身高必须一致（通常太严）。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "向后检查", ParamValueType.Int, "1", 1, 5, 1, "排",
                    "1=只看紧邻后排；2=连带隔一排一起检查，数值越大检查范围越广、计算越慢。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.OcclusionMode, "检查范围", ParamValueType.Enum, "仅正后方",
                    new string[] { "仅正后方", "含左右斜后方" },
                    "仅正后方=同一列正对；含左右斜后方=邻列的斜对座位也算遮挡。"))
                .AsGraded()
                .WithCriteria("逐组比较后排与其前方同学的身高；前排比后排高出允许值会计入原始偏差，最终按“最低满足度”判定是否达标。"));

            Add(new RuleTypeInfo(RuleType.GenderMix, "同桌男女搭配", CatDeskmate,
                RuleSubjectKind.StudentSet,
                "让同桌尽量是一男一女；比例表示希望达到的搭配比例，1.0 表示每桌都要男女搭配。",
                "所有学生 · 同桌男女搭配")
                .AsGraded()
                .WithPolarity(RuleType.GenderAvoidMix)
                .WithCriteria("逐张同桌判定是否男女混合，统计达标比例；达到“搭配比例”作为原始达标线，最终按“最低满足度”判定是否达标（比例 1.0 表示每桌都要混合）。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Ratio, "搭配比例", ParamValueType.Double, "0.5", 0, 1, 0.05, "",
                    "0~1 之间的小数：0.5 表示同桌中一半左右是男女搭配，1.0 表示尽量全部搭配。")));

            Add(new RuleTypeInfo(RuleType.GroupMix, "小组分散就坐", CatDistribution,
                RuleSubjectKind.StudentSet,
                "同一小组的学生不要挤在一起，平均距离越大越分散。距离用“排差 + 列差”衡量。",
                "所有学生 · 小组分散就坐")
                .AsGraded()
                .WithPolarity(RuleType.GroupConcentrate)
                .WithCriteria("逐个小组计算组内两两座位平均距离；达到目标距离作为原始达标线，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "目标平均距离", ParamValueType.Int, "3", 1, 15, 1, "格",
                    "同组成员的平均座位距离希望达到的格数，越大越分散。")));

            Add(new RuleTypeInfo(RuleType.LeaderPosition, "班干部坐前排", CatDistribution,
                RuleSubjectKind.StudentSet,
                "让班干部尽量坐在前 N 排，方便管理；覆盖率为希望达到的比例。",
                "班干部 · 班干部坐前排")
                .AsGraded()
                .WithPolarity(RuleType.LeaderAvoidRows)
                .WithCriteria("统计目标学生（默认班干部）落在指定范围内的比例；达到“覆盖率”作为原始达标线，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "前N排", ParamValueType.Int, "2", 1, 20, 1, "排",
                    "班干部希望落在第1~N排内。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Ratio, "覆盖率", ParamValueType.Double, "0.8", 0, 1, 0.05, "",
                    "希望多少比例的班干部满足前排要求，1.0 表示全部。")));

            Add(new RuleTypeInfo(RuleType.GradeStratification, "成绩分层均匀分布", CatDistribution,
                RuleSubjectKind.StudentSet,
                "把学生按成绩分成若干层，让每一排（或每个区域）都有不同层次的学生，避免好学生扎堆。",
                "所有学生 · 成绩分层均匀分布")
                .AsGraded()
                .WithCriteria("按成绩从高到低切成若干层；每一排各层的最优整数人数为 rowCount/tiers 的向下或向上取整，实际 L1 偏差计入原始偏差，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Tiers, "分层数", ParamValueType.Int, "3", 2, 8, 1, "层",
                    "把成绩从高到低切成几层，例如 3 表示好/中/弱三层。")));

            // ============ 历史对比 ============
            // 正向动作是默认入口；下面的 Not* 旧类型作为“禁止出现”的反向别名保留，旧文件仍按原语义读取。
            Add(new RuleTypeInfo(RuleType.SameSeatAsPrev, "与上次同座位", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生与上次坐在同一座位；方向选“禁止出现”时即轮换座位。",
                "所有学生 · 与上次同座位")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameSeatAsPrev));

            Add(new RuleTypeInfo(RuleType.SameRowAsPrev, "与上次同排", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生与上次坐在同一排；方向选“禁止出现”时即换排。",
                "所有学生 · 与上次同排")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameRowAsPrev));

            Add(new RuleTypeInfo(RuleType.SameColumnAsPrev, "与上次同列", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生与上次坐在同一列；方向选“禁止出现”时即换列。",
                "所有学生 · 与上次同列")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameColumnAsPrev));

            Add(new RuleTypeInfo(RuleType.SameAreaAsPrev, "与上次同区域", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生仍在与上次座位相近的区域内；方向选“禁止出现”时即离开该区域。",
                "所有学生 · 与上次同区域")
                .Add(HistoryCountSpec())
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "区域半径N", ParamValueType.Int, "1", 1, 10, 1, "格",
                    "与上次座位距离不超过 N 就视为“同一区域”，填 1 表示连隔壁都算。"))
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameAreaAsPrev));

            Add(new RuleTypeInfo(RuleType.SameDeskmateAsPrev, "与上次同桌", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生与上次的同桌组合；方向选“禁止出现”时即更换同桌。",
                "所有学生 · 与上次同桌")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameDeskmateAsPrev));

            Add(new RuleTypeInfo(RuleType.SameEdgeAsPrev, "与上次同处边", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生这次和上次都在指定的边上。方向选“禁止出现”即可避免连续多周被安排在边上。",
                "所有学生 · 与上次同处边（左右边）")
                .Add(HistoryCountSpec())
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Edges, "边的范围", ParamValueType.Enum, "左右边",
                    new string[] { "左右边", "前后排", "四条边", "左边", "右边", "前排", "后排" },
                    "边按实际启用的座位计算：左右边=每排最左/最右的可坐座位；前后排=最前/最后有座位的排；四条边=以上全部。"))
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameEdgeAsPrev));

            Add(new RuleTypeInfo(RuleType.NotSameEdgeAsPrev, "不连续坐边", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，学生不应连续待在指定的边上。可视作“与上次同处边”的反向规则。",
                "所有学生 · 不连续坐边（左右边）")
                .Add(HistoryCountSpec())
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Edges, "边的范围", ParamValueType.Enum, "左右边",
                    new string[] { "左右边", "前后排", "四条边", "左边", "右边", "前排", "后排" },
                    "选择需要轮换的边（按实际启用座位计算）：左右边=每排最左/最右的可坐座位；前后排=最前/最后有座位的排。"))
                .Add(HistoryAllSpec()));

            Add(new RuleTypeInfo(RuleType.SameCornerAsPrev, "与上次同处角", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，要求该学生这次和上次都坐在教室角落。方向选“禁止出现”即可避免连续多周被安排在角落。",
                "所有学生 · 与上次同处角（四角）")
                .Add(HistoryCountSpec())
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Corners, "角的位置", ParamValueType.Enum, "四角",
                    new string[] { "四角", "左上", "右上", "左下", "右下", "左列两角", "右列两角", "前排两角", "后排两角" },
                    "角落按实际启用的座位计算（最前排与最后一排各自的最左/最右可坐座位）；选择“四角”表示任一角落都算。"))
                .Add(HistoryAllSpec())
                .WithPolarity(RuleType.NotSameCornerAsPrev));

            Add(new RuleTypeInfo(RuleType.NotSameCornerAsPrev, "不连续坐角", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，学生不应连续坐在角落。可视作“与上次同处角”的反向规则。",
                "所有学生 · 不连续坐角（四角）")
                .Add(HistoryCountSpec())
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Corners, "角的位置", ParamValueType.Enum, "四角",
                    new string[] { "四角", "左上", "右上", "左下", "右下", "左列两角", "右列两角", "前排两角", "后排两角" },
                    "选择需要轮换的角落（按实际启用的座位计算）；选择“四角”表示任一角落都算。"))
                .Add(HistoryAllSpec()));

            RuleTypeInfo historyCount = new RuleTypeInfo(RuleType.NotSameSeatAsPrev, "不坐上次同一座位", CatHistory,
                RuleSubjectKind.StudentSet,
                "和最近几次快照比较，同一个学生不能重复坐同一个座位，用于轮换。",
                "所有学生 · 不坐上次同一座位")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec());
            Add(historyCount);

            Add(new RuleTypeInfo(RuleType.NotSameRowAsPrev, "不坐上次同一排", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，学生不能停留在同一排，促使前后轮换。",
                "所有学生 · 不坐上次同一排")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec()));

            Add(new RuleTypeInfo(RuleType.NotSameColumnAsPrev, "不坐上次同一列", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，学生不能停留在同一列。",
                "所有学生 · 不坐上次同一列")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec()));

            Add(new RuleTypeInfo(RuleType.NotSameAreaAsPrev, "不坐上次同一区域", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，不能停留在上次座位附近的区域。距离按“排差 + 列差”计算。",
                "所有学生 · 不坐上次同一区域")
                .Add(HistoryCountSpec())
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "区域半径N", ParamValueType.Int, "1", 1, 10, 1, "格",
                    "与上次座位距离不超过 N 就视为“同一区域”，填 1 表示连隔壁都算。"))
                .Add(HistoryAllSpec()));

            Add(new RuleTypeInfo(RuleType.NotConsecutiveInSeatRange, "座位范围连续次数上限", CatHistory,
                RuleSubjectKind.StudentSet,
                "控制学生连续坐在指定座位范围的轮数：范围选“后1排”就是最后一排连续次数上限，选“前1排”就是第一排连续次数上限，也可设为后2排、左1列等任意范围；超过上限时扣分。",
                "所有学生 · 座位范围连续 后1排 上限2次")
                .AsGraded()
                .WithCriteria("逐人统计当前布局及最近快照中连续坐在所选座位范围的次数；连续次数超过上限计入原始偏差，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Count, "连续次数", ParamValueType.Int, "2", 1, 10, 1, "次",
                    "允许的最长连续次数，填 2 表示最多连着两次。")));

            Add(new RuleTypeInfo(RuleType.NotSameDeskmateAsPrev, "不坐上次同一同桌", CatHistory,
                RuleSubjectKind.StudentSet,
                "与最近几次快照比较，同桌组合要换，不要一直是同一对同桌。",
                "所有学生 · 不坐上次同一同桌")
                .Add(HistoryCountSpec())
                .Add(HistoryAllSpec()));

            Add(new RuleTypeInfo(RuleType.DeskmateRepeatLimit, "同桌重复次数上限", CatHistory,
                RuleSubjectKind.StudentSet,
                "统计最近若干份快照，控制同一对学生成为同桌的累计次数，用于长期轮换。",
                "所有学生 · 同桌重复 上限3轮2次")
                .AsGraded()
                .WithCriteria("取最近若干份快照，按当前同桌逐人统计与同一人同桌的累计次数；任一同桌组合次数超过“最大重复次数”计入该学生原始偏差，偏差按超出次数占统计轮数的比例累计，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Count, "统计轮数", ParamValueType.Int, "3", 1, 20, 1, "轮",
                    "往前统计多少份快照，默认 3 轮。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.MaxRepeat, "最大重复次数", ParamValueType.Int, "2", 1, 10, 1, "次",
                    "允许与同一人在统计区间内同桌的最多次数，超出部分产生罚分。")));

            Add(new RuleTypeInfo(RuleType.FrontBackBalance, "前后排次数均衡", CatHistory,
                RuleSubjectKind.StudentSet,
                "把当前候选布局与最近若干份快照一起计数，让每位学生坐前排与坐后排的次数大致均衡。只计算该学生实际有座位的轮数；没有历史时，当前已落座也可评价。前后排范围重叠时，同一轮在前后两处都计入。",
                "所有学生 · 前后排次数差 ≤ 1")
                .AsGraded()
                .WithCriteria("对每位已落座学生，把当前候选布局与最近若干份快照逐轮计数；分母仅为其实际有座位的轮数。前排与后排范围重叠时同一轮两处都计入，次数差超过上限计入原始偏差，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "前后各N排", ParamValueType.Int, "1", 1, 10, 1, "排",
                    "把最靠讲台的 N 排视为前排，最后 N 排视为后排；范围重叠时同一轮两处都计数。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.MaxDiff, "次数差上限", ParamValueType.Int, "1", 0, 10, 1, "次",
                    "前排次数与后排次数之差的允许上限，0 表示必须完全相等。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Count, "统计轮数", ParamValueType.Int, "5", 1, 20, 1, "轮",
                    "往前统计多少份快照，默认 5 轮；当前候选布局另计一轮。")));

            Add(new RuleTypeInfo(RuleType.RowCompensation, "最近N轮后排补偿前移", CatHistory,
                RuleSubjectKind.StudentSet,
                "按最近 N 份快照逐轮判断：该轮坐在最后 N 排的学生，本轮座位必须比该轮更靠前。每一轮都参与判定，不是只比较上一轮。",
                "所有学生 · 最近3轮中每轮坐后1排的学生本轮均应前移")
                .AsGraded()
                .WithCriteria("取最近 N 份快照逐轮检查；学生在某一快照中坐在该轮最后 N 排，则其当前排号必须小于该快照中的排号。未满足轮次计入原始偏差，最终按“最低满足度”判定是否达标；无历史或没有需要补偿的学生时视为满足。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "后排排数N", ParamValueType.Int, "1", 1, 10, 1, "排",
                    "把每轮最后 N 排视为需要补偿的后排。"))
                .Add(HistoryCountSpec()));

            // ============ 规则组合 ============
            Add(new RuleTypeInfo(RuleType.CompositeAnd, "规则组（且）", CatComposite,
                RuleSubjectKind.None,
                "把多条子规则组合成“全部满足”的规则。组内的子规则不再单独参与评价，只通过本组生效。",
                "规则组：子规则A 且 子规则B 且 …"));
            Add(new RuleTypeInfo(RuleType.CompositeOr, "规则组（或）", CatComposite,
                RuleSubjectKind.None,
                "把多条子规则组合成“至少一条满足”的规则。组内的子规则不再单独参与评价。",
                "规则组：子规则A 或 子规则B"));
            Add(new RuleTypeInfo(RuleType.CompositeXor, "规则组（异或）", CatComposite,
                RuleSubjectKind.None,
                "子规则中恰好一条满足。组内的子规则不再单独参与评价。",
                "规则组：子规则A 异或 子规则B"));
            Add(new RuleTypeInfo(RuleType.CompositeNot, "规则组（非）", CatComposite,
                RuleSubjectKind.None,
                "对子规则取反：子规则不满足时本组才满足。组内的子规则不再单独参与评价。",
                "规则组：非（子规则A）"));

            // ============ 自定义 ============
            // 自定义条件真正参与评分：满足条件的学生必须坐在“座位范围”内；
            // 条件留空时退回旧版行为，仅作文字备注、不计分。
            RuleTypeInfo customRule = new RuleTypeInfo(RuleType.Custom, "自定义条件 + 座位要求", CatSeat,
                RuleSubjectKind.StudentSet,
                "填写自定义条件（如 Grade >= 90 或 (Grade >= 80 || IsLeader = 是)），满足条件的学生必须坐在下方座位范围；方向选“禁止出现”则不得进入该范围。"
                + "支持括号分组（优先级：括号 > 且 > 或）、全角/中英文标点混排与引号取值；条件留空时只作备注，不参与自动评分。",
                "Grade >= 90 的学生 · 坐在座位范围 前2排");
            customRule.SupportsPolarity = true;
            Add(customRule);

            Add(new RuleTypeInfo(RuleType.NotInSeatRange, "不能坐在座位范围", CatSeat,
                RuleSubjectKind.StudentSet,
                "禁止某些学生坐进指定范围（“坐在座位范围”的反向写法，一般由正向规则切换得到）。",
                "所有学生 · 不能坐在座位范围 后2排"));

            // ============ 扩展的反向规则 ============
            // 以下只作为旧文件的兼容别名，不再自己声明 WithPolarity（原因见 RuleTypeInfo.WithPolarity 注释）。
            Add(new RuleTypeInfo(RuleType.NotFixedPosition, "不能坐在指定座位", CatSeat,
                RuleSubjectKind.StudentSet,
                "“固定在某个座位”的反向写法：指定学生不能坐在该座位。",
                "张三 · 不能坐在指定座位 第1排第3列")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Row, "排号", ParamValueType.Int, "1", 1, 30, 1, "排",
                    "从讲台一侧往后的第几排，1 表示最靠近讲台。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Column, "列号", ParamValueType.Int, "1", 1, 30, 1, "列",
                    "从左往右第几列，1 表示最左边。")));

            Add(new RuleTypeInfo(RuleType.NotInFrontRows, "不能坐在前N排", CatSeat,
                RuleSubjectKind.StudentSet,
                "“坐在前N排”的反向写法：指定学生不能待在最靠近讲台的前 N 排。",
                "高个学生 · 不能坐在前N排 前2排")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "排数N", ParamValueType.Int, "2", 1, 20, 1, "排",
                    "禁止落入的排数，填 2 表示不能坐在第1~2排。")));

            Add(new RuleTypeInfo(RuleType.NotInBackRows, "不能坐在后N排", CatSeat,
                RuleSubjectKind.StudentSet,
                "“坐在后N排”的反向写法：指定学生不能待在后 N 排。",
                "视力需关照的学生 · 不能坐在后N排 后2排")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "排数N", ParamValueType.Int, "2", 1, 20, 1, "排",
                    "禁止落入的排数，填 2 表示不能坐在最后 2 排。")));

            Add(new RuleTypeInfo(RuleType.NotFrontBackAdjacent, "不能前后相邻", CatPair,
                RuleSubjectKind.StudentPair,
                "“前后相邻”的反向写法：两个学生不能前后紧邻。",
                "张三 与 李四 · 不能前后相邻"));

            Add(new RuleTypeInfo(RuleType.DistanceAtLeast, "两人距离至少N", CatPair,
                RuleSubjectKind.StudentPair,
                "“两人距离小于N”的反向写法：两人座位距离必须大于等于 N。",
                "张三 与 李四 · 两人距离至少N 2格")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "距离下限N", ParamValueType.Int, "2", 1, 20, 1, "格",
                    "按“排差 + 列差”计算，填 2 表示至少隔一列或隔一排。")));

            Add(new RuleTypeInfo(RuleType.DistanceAtMost, "两人距离至多N", CatPair,
                RuleSubjectKind.StudentPair,
                "“两人距离大于N”的反向写法：两人座位距离必须小于等于 N。",
                "张三 与 李四 · 两人距离至多N 2格")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "距离上限N", ParamValueType.Int, "2", 1, 20, 1, "格",
                    "按“排差 + 列差”计算，填 2 表示最多隔一列或隔一排。")));

            Add(new RuleTypeInfo(RuleType.GenderAvoidMix, "同桌同性优先", CatDeskmate,
                RuleSubjectKind.StudentSet,
                "“同桌男女搭配”的反向写法：同桌尽量为同一性别，比例表示希望达到的同性同桌比例。",
                "所有学生 · 同桌同性优先")
                .AsGraded()
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Ratio, "同性比例", ParamValueType.Double, "0.5", 0, 1, 0.05, "",
                    "0~1 之间的小数：0.5 表示一半左右同桌为同性，1.0 表示尽量全部同性。")));

            Add(new RuleTypeInfo(RuleType.GroupConcentrate, "同组连坐", CatDistribution,
                RuleSubjectKind.StudentSet,
                "“小组分散就坐”的反向写法：同一小组尽量坐在一起，组内平均距离越小越好。",
                "所有学生 · 同组连坐")
                .AsGraded()
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Distance, "目标平均距离", ParamValueType.Int, "3", 1, 15, 1, "格",
                    "同组成员的平均座位距离希望不超过的格数，越小越集中。")));

            Add(new RuleTypeInfo(RuleType.LeaderAvoidRows, "班干部避开前排", CatDistribution,
                RuleSubjectKind.StudentSet,
                "“班干部坐前排”的反向写法：班干部尽量不坐在前 N 排。",
                "班干部 · 班干部避开前排")
                .AsGraded()
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "前N排", ParamValueType.Int, "2", 1, 20, 1, "排",
                    "班干部希望避开第1~N排。"))
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.Ratio, "覆盖率", ParamValueType.Double, "0.8", 0, 1, 0.05, "",
                    "希望多少比例的班干部避开前排，1.0 表示全部。")));

            Add(new RuleTypeInfo(RuleType.VisionPriorityReversed, "视力较好坐前排", CatSort,
                RuleSubjectKind.StudentSet,
                "“视力优先坐前排”的反向写法：视力越好越靠讲台。视力差在“最小差异”以内的学生视为相当，不要求先后。",
                "所有学生 · 视力较好坐前排")
                .AsGraded()
                .WithCriteria("按视力排序后逐对检查：视力差在“最小差异”以内的学生视为相当，不要求先后；其余每对中视力更好的学生必须坐在视力更差者的同排或更靠前，存在相反配对会计入原始偏差，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.MinGap, "最小差异", ParamValueType.Double, "0.1", 0, 2, 0.1, "",
                    "视力差小于或等于该值的学生视为“相当”，互相之间不要求前后顺序；填 0 表示任何差异都要排序。")));

            // ============ 原创补充规则 ============
            Add(new RuleTypeInfo(RuleType.DeskmateHeightLimit, "同桌身高差不超过", CatDeskmate,
                RuleSubjectKind.StudentSet,
                "同一张桌子的身高差不超过设定值，避免高矮悬殊影响视线或交流。",
                "所有学生 · 同桌身高差不超过 10cm")
                .AsGraded()
                .WithCriteria("逐张同桌比较已入座且填写身高的同桌学生身高差；每张同桌的最大身高差不超过“最大身高差”作为原始达标线，未填写身高者跳过；偏差为不达标同桌数占有效同桌数的比例，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "最大身高差", ParamValueType.Int, "10", 0, 50, 1, "cm",
                    "同桌之间允许的最大身高差，填 10 表示相差不超过 10 厘米。")));

            Add(new RuleTypeInfo(RuleType.DeskmateGradeBalance, "同桌成绩互补", CatDeskmate,
                RuleSubjectKind.StudentSet,
                "让同桌之间的成绩保持一定差距，便于以强带弱、互补互助。",
                "所有学生 · 同桌成绩互补 15分")
                .AsGraded()
                .WithCriteria("逐张同桌比较已填写成绩的同桌学生成绩差；每张同桌的最大与最小成绩差达到“最小成绩差”作为原始达标线，未填写成绩者跳过；偏差为不达标同桌数占有效同桌数的比例，最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "最小成绩差", ParamValueType.Int, "15", 0, 100, 1, "分",
                    "同桌之间希望达到的最小成绩差，填 15 表示至少相差 15 分。")));

            Add(new RuleTypeInfo(RuleType.GroupLeaderRequired, "座位区域内小组干部配置", CatDistribution,
                RuleSubjectKind.SeatRange,
                "按所选座位区域检查小组干部配置。单排、单列、矩形区域、连续排段分别作为一个区域；多排列表逐排判断，多列列表逐列判断。每个区域只统计实际入座且填写小组的学生，干部数达到 N 才满足；未入座或未填写小组者跳过。",
                "前2排 · 座位区域内小组干部配置 每个实际有成员的小组至少有 1 名班干部")
                .AsGraded()
                .WithCriteria("按当前座位把所选范围划分为区域：单排/单列/矩形/连续排段各一个区域，RowList 按每一行、ColumnList 按每一列分别判断。每个区域对实际有成员的小组统计其中干部数，达到 N 才原始达标；没有成员的小组不参与，缺小组或未落座学生跳过；最终按“最低满足度”判定是否达标。")
                .Add(new RuleParamSpec(SeatingRule.ParamKeys.N, "最少干部数", ParamValueType.Int, "1", 1, 5, 1, "名",
                    "每个区域内的每个实际有成员小组至少需要的班干部人数，默认 1。")));

            // 软约束“最低满足度”通用参数：只有宽泛规则（排序/分布/历史类）适用——
            // 它们很难严格 100% 达标；固定座位、指定同桌等精确规则始终严格判定，
            // 编辑器里也不显示该参数，避免误导。
            foreach (RuleTypeInfo info in _all)
            {
                if (!info.Graded) continue;
                info.Params.Add(new RuleParamSpec(SeatingRule.ParamKeys.MinSatisfaction, "最低满足度",
                    ParamValueType.Int, "90", 1, 100, 1, "%",
                    "该规则达到该满足度即视为达标，默认 90%；填 100 表示必须完全满足。宽泛规则即使设为硬约束也按此满足度判定；固定座位、指定同桌等精确规则始终严格判定。"));
            }
        }

        private static RuleParamSpec HistoryCountSpec()
        {
            return new RuleParamSpec(SeatingRule.ParamKeys.Count, "对比次数", ParamValueType.Int, "1", 1, 20, 1, "次",
                "往前对比几份快照：1 表示只看上一次，3 表示最近三次都参与对比。");
        }

        private static RuleParamSpec HistoryAllSpec()
        {
            return new RuleParamSpec(SeatingRule.ParamKeys.All, "比较方式", ParamValueType.Bool, "True", 0, 1, 1, "",
                "True=每次对比都要满足；False=只要任意一次满足即可。");
        }

        private static void Add(RuleTypeInfo info)
        {
            _map[info.Type] = info;
            _all.Add(info);
        }

        public static RuleTypeInfo Get(RuleType type)
        {
            if (_map == null) Build();
            if (_map.ContainsKey(type)) return _map[type];
            return null;
        }

        /// <summary>
        /// 取动作名（规则没有自定义名称时的统一兜底）。旧版“连续坐最后一排/第一排”
        /// 只在读取时兼容、不在目录里登记，这里按其迁移后的目录动作返回，
        /// 避免规则列表、句子化描述与报告把这些旧类型显示成英文枚举名。
        /// </summary>
        public static string GetActionName(RuleType type)
        {
            RuleTypeInfo info = Get(type);
            if (info != null) return info.Name;
            if (type == RuleType.NotBackRowConsecutive || type == RuleType.NotFrontRowConsecutive)
            {
                RuleTypeInfo migrated = Get(RuleType.NotConsecutiveInSeatRange);
                if (migrated != null) return migrated.Name;
            }
            return null;
        }

        /// <summary>
        /// 该动作是否使用规则的“座位范围”选择器（编辑、校验、签名、规则引擎共用同一口径）。
        /// 仅表示 SeatRange/SeatRangeValue 字段有意义；具体规则是否把范围当作唯一对象由调用方结合 Subject 判断。
        /// </summary>
        public static bool UsesSeatRange(RuleType type)
        {
            return type == RuleType.MustInSeatRange || type == RuleType.NotInSeatRange
                || type == RuleType.Custom || type == RuleType.GroupLeaderRequired
                || type == RuleType.NotConsecutiveInSeatRange;
        }

        /// <summary>
        /// 是否为“宽泛/排序分布”类规则：可渐进优化，适用“最低满足度”阈值判定。
        /// 固定座位、指定同桌、座位范围等精确规则返回 false，始终严格判定。
        /// </summary>
        public static bool IsBroadType(RuleType type)
        {
            RuleTypeInfo info = Get(type);
            return info != null && info.Graded;
        }

        private static HashSet<RuleType> _historyTypes;

        /// <summary>
        /// 该规则类型评定时是否需要读取历史快照（“历史对比”分类全部动作，以及旧版
        /// “连续坐前/后排”两个已迁移类型）。不能用 ByCategory 取分类：它会剔除反向等价
        /// 与已折叠的历史特例，那些动作同样要读快照。仅用于报告标注与诊断，不参与评分判定。
        /// </summary>
        public static bool UsesHistorySnapshots(RuleType type)
        {
            if (_historyTypes == null)
            {
                HashSet<RuleType> set = [];
                foreach (RuleTypeInfo info in All)
                {
                    if (info != null && info.Category == CatHistory) set.Add(info.Type);
                }
                // 这两个旧类型不在规则目录里（加载时迁移为“座位范围连续次数上限”），
                // 但历史对象仍可能被直接构造，按同样口径计入“需要历史快照”。
                set.Add(RuleType.NotBackRowConsecutive);
                set.Add(RuleType.NotFrontRowConsecutive);
                _historyTypes = set;
            }
            return _historyTypes.Contains(type);
        }

        /// <summary>
        /// 启用的规则里是否存在会读取历史快照的规则：与引擎“独立生效的顶层规则 + 组合规则里
        /// 启用的子规则”口径一致（停用规则、类型无法识别、仅作子规则挂接或引用损坏的组合不参与）。
        /// 仅用于“本次排座是否真的参考了历史快照”的报告标注，不改变任何评分口径。
        /// </summary>
        public static bool AnyRuleUsesHistory(List<SeatingRule> rules)
        {
            if (rules == null || rules.Count == 0) return false;
            Dictionary<string, SeatingRule> byId = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || string.IsNullOrEmpty(rule.Id)) continue;
                if (!byId.ContainsKey(rule.Id)) byId[rule.Id] = rule;
            }

            HashSet<string> childIds = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !(rule.IsComposite || RuleTree.IsCompositeType(rule.RuleType))) continue;
                foreach (string childId in RuleTree.CollectDescendantIds(rules, rule))
                    if (!string.IsNullOrEmpty(childId)) childIds.Add(childId);
            }

            HashSet<string> visited = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !rule.IsEnabled) continue;
                // 没有 Id 的规则无法被组合引用，按独立规则处理（与引擎一致）。
                if (!string.IsNullOrEmpty(rule.Id))
                {
                    if (childIds.Contains(rule.Id)) continue;
                    if (rule.Usage == RuleUsage.SubRuleOnly) continue;
                }
                if (RuleReferencesHistory(rule, byId, visited)) return true;
            }
            return false;
        }

        private static bool RuleReferencesHistory(SeatingRule rule, Dictionary<string, SeatingRule> byId,
            HashSet<string> visited)
        {
            if (rule == null || !rule.IsEnabled || rule.TypeUnknown) return false;
            if (UsesHistorySnapshots(rule.GetEffectiveType())) return true;
            if (!RuleTree.IsCompositeRule(rule) || rule.HasInvalidCompositeReferences
                || rule.ChildRuleIds == null) return false;
            // 规则链可能互相引用，用 Id 记录已展开的组合规则，避免环路让递归不收敛。
            if (!string.IsNullOrEmpty(rule.Id) && !visited.Add(rule.Id)) return false;
            foreach (string childId in rule.ChildRuleIds)
            {
                if (string.IsNullOrEmpty(childId) || !byId.TryGetValue(childId, out SeatingRule child))
                    continue;
                if (RuleReferencesHistory(child, byId, visited)) return true;
            }
            return false;
        }

        public static List<RuleTypeInfo> All
        {
            get
            {
                if (_all == null) Build();
                return _all;
            }
        }

        /// <summary>
        /// 所有分类（编辑器里的分类下拉；“其他”仅用于读取旧文件，不再出现在可选分类中）
        /// </summary>
        public static string[] Categories()
        {
            return new string[]
            {
                CatSeat, CatPair, CatMulti, CatSort, CatDeskmate, CatDistribution, CatHistory, CatComposite
            };
        }

        /// <summary>
        /// 某个分类下可作为“动作”的全部规则（供规则编辑器使用）
        /// </summary>
        public static List<RuleTypeInfo> ByCategory(string category)
        {
            List<RuleTypeInfo> list = [];
            foreach (RuleTypeInfo info in All)
            {
                // 反向等价类型与已折叠的历史特例不作为独立动作重复出现
                if (IsNegativeOnlyType(info.Type) || IsLegacySpecialType(info.Type)) continue;
                if (category == null || info.Category == category)
                    list.Add(info);
            }
            return list;
        }

        /// <summary>
        /// 规则统一判定口径：优先使用规则自带的更具体口径，否则按分类给出标准说明。
        /// 规则编辑器、提示与报告共用这段文字，保证同一条规则在界面和报告里说法一致。
        /// </summary>
        public static string GetCriteria(RuleTypeInfo info)
        {
            if (info == null) return "";
            string text;
            if (!string.IsNullOrEmpty(info.Criteria)) text = info.Criteria;
            else
            {
                text = info.Category switch
                {
                    CatSeat => "位置类：逐人检查是否落在要求的排、列或座位范围内；所有涉及学生都满足才算满足，不做“部分满足”折算。",
                    CatPair => "关系类：把涉及的学生两两配对检查；勾选“全部满足”时任意一对不合格即未满足，否则至少一对合格才算满足。",
                    CatMulti => "多人关系：对勾选学生两两检查；勾选“全部满足”时所有比较对都要合格，否则至少一对合格作为原始达标线；最终按“最低满足度”判定是否达标。",
                    CatSort => "排序类：按属性排出理想顺序，逐对比较实际排号；存在逆序时计入逆序比例与加权满足程度，最终按“最低满足度”判定是否达标。",
                    CatDeskmate => "同桌搭配：按同桌逐桌判定，比例参数表示希望达标的同桌比例，达到比例作为原始达标线，最终按“最低满足度”判定是否达标。",
                    CatDistribution => "分布类：按排或小组统计分布指标，达到参数要求（覆盖率、平均距离、分层均匀度等）作为原始达标线，最终按“最低满足度”判定是否达标。",
                    CatHistory => "历史对比：与最近若干次快照逐人比较，按“全部/任一”参数判定该学生是否达标；所有涉及学生达标才算满足。",
                    CatComposite => "组合规则：按“全部满足 / 至少一条满足 / 恰好一条满足 / 全部不满足”的结构判定，不按罚分是否接近零判断。规则组最多嵌套 8 层，超出部分按未满足处理；硬/软与计分只由最外层规则组优先级决定，子规则自身优先级仅在独立生效时使用。",
                    _ => "按规则参数给出的明确条件判定：所有涉及对象都满足才算满足。",
                };
            }
            // 宽泛规则的达标线统一由“最低满足度”决定；若后续新增宽泛类型漏写说明，这里兜底补齐口径。
            if (info.Graded && text.IndexOf("最低满足度", StringComparison.Ordinal) < 0)
                text += " 最终按“最低满足度”判定是否达标。";
            return text;
        }

        /// <summary>
        /// 已折叠进通用动作/子预设的历史特例类型（如坐在前N排/后N排、历史同处边/角）。
        /// 目录条目与评价逻辑继续保留用于旧 .seat 读取兼容，但不再作为顶级可选动作显示。
        /// </summary>
        public static bool IsLegacySpecialType(RuleType type)
        {
            return type == RuleType.MustBeFrontRow || type == RuleType.MustBeBackRow
                || type == RuleType.SameEdgeAsPrev || type == RuleType.SameCornerAsPrev;
        }

        /// <summary>
        /// 该类型是否只是“反向动作”的别名（如 NotInSeatRange、NotLeftRightAdjacent）
        /// </summary>
        public static bool IsNegativeOnlyType(RuleType type)
        {
            // 自己声明了反向等价类型的就是正向动作，必须始终可选；
            // 即使有人误加了反向声明，也不能把正向动作隐藏掉。
            RuleTypeInfo self = Get(type);
            if (self != null && self.SupportsPolarity && self.NegativeEquivalent != null)
                return false;

            // 凡是某个正向动作的 NegativeEquivalent 指向的类型，都是“反向别名”
            foreach (RuleTypeInfo info in All)
            {
                if (info.NegativeEquivalent != null && info.NegativeEquivalent.Value == type)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// 反向别名对应的正向动作；不是别名或没有对应正向动作时返回 null。
        /// </summary>
        public static RuleType? GetPositiveEquivalent(RuleType negativeOnly)
        {
            foreach (RuleTypeInfo info in All)
            {
                if (info.NegativeEquivalent != null && info.NegativeEquivalent.Value == negativeOnly)
                    return info.Type;
            }
            return null;
        }

        /// <summary>
        /// 生成参数说明文本（用于规则编辑器的提示区）
        /// </summary>
        public static string BuildParamHelp(RuleType type)
        {
            RuleTypeInfo info = Get(type);
            if (info == null) return "";

            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(info.Help);
            if (info.Params.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("参数说明：");
                foreach (RuleParamSpec spec in info.Params)
                {
                    sb.Append("· ").Append(spec.Label);
                    if (!string.IsNullOrEmpty(spec.Unit)) sb.Append("（单位：").Append(spec.Unit).Append("）");
                    sb.Append("：");
                    if (spec.Type == ParamValueType.Int || spec.Type == ParamValueType.Double)
                        sb.Append("取值范围 ").Append(FormatNum(spec.Min)).Append("~").Append(FormatNum(spec.Max))
                          .Append("，默认 ").Append(spec.DefaultValue).Append("。");
                    else if (spec.Type == ParamValueType.Bool)
                        sb.Append("True/False，默认 ").Append(spec.DefaultValue).Append("。");
                    else if (spec.Type == ParamValueType.Enum && spec.Options != null)
                        sb.Append(string.Join(" / ", spec.Options)).Append("。");
                    sb.Append(" ").Append(spec.Help);
                    sb.AppendLine();
                }
            }
            if (!string.IsNullOrEmpty(info.Example))
            {
                sb.Append("示例：").Append(info.Example);
            }
            return sb.ToString();
        }

        private static string FormatNum(double v)
        {
            if (Math.Abs(v - Math.Round(v)) < 0.0001) return ((int)Math.Round(v)).ToString();
            return v.ToString("0.##");
        }

        /// <summary>
        /// 座位范围类型的取值说明（用于座位范围输入框的提示）
        /// </summary>
        public static string SeatRangeFormatHint(SeatRangeType type)
        {
            switch (type)
            {
                case SeatRangeType.SingleSeat: return "格式：排,列（都从 1 开始），如 2,3";
                case SeatRangeType.SingleRow: return "填 1 个排号，如 3（从 1 开始）";
                case SeatRangeType.RowList: return "填多个排号，用逗号分隔，如 1,3,5";
                case SeatRangeType.SingleColumn: return "填 1 个列号，如 2（从 1 开始）";
                case SeatRangeType.ColumnList: return "填多个列号，用逗号分隔，如 2,4";
                case SeatRangeType.FrontRows: return "填排数 N，如 2 表示前 2 排";
                case SeatRangeType.BackRows: return "填排数 N，如 2 表示最后 2 排";
                case SeatRangeType.LeftColumns: return "填列数 N，如 2 表示最左 2 列";
                case SeatRangeType.RightColumns: return "填列数 N，如 2 表示最右 2 列";
                case SeatRangeType.OddRows: return "无需填写（第 1、3、5… 排）";
                case SeatRangeType.EvenRows: return "无需填写（第 2、4、6… 排）";
                case SeatRangeType.OddColumns: return "无需填写（第 1、3、5… 列）";
                case SeatRangeType.EvenColumns: return "无需填写（第 2、4、6… 列）";
                case SeatRangeType.AreaRange: return "格式：起始排,起始列-结束排,结束列，如 1,1-3,4";
                default: return "";
            }
        }

        public static string SeatRangeTypeName(SeatRangeType type)
        {
            switch (type)
            {
                case SeatRangeType.SingleSeat: return "单个座位";
                case SeatRangeType.SingleRow: return "某一排";
                case SeatRangeType.RowList: return "多排列表";
                case SeatRangeType.SingleColumn: return "某一列";
                case SeatRangeType.ColumnList: return "多列列表";
                case SeatRangeType.FrontRows: return "前N排";
                case SeatRangeType.BackRows: return "后N排";
                case SeatRangeType.LeftColumns: return "左N列";
                case SeatRangeType.RightColumns: return "右N列";
                case SeatRangeType.OddRows: return "奇数排";
                case SeatRangeType.EvenRows: return "偶数排";
                case SeatRangeType.OddColumns: return "奇数列";
                case SeatRangeType.EvenColumns: return "偶数列";
                case SeatRangeType.AreaRange: return "矩形区域";
                default: return "未知";
            }
        }

        /// <summary>
        /// 学生选择器类型名称
        /// </summary>
        public static string SelectorName(StudentSelectorType type)
        {
            switch (type)
            {
                case StudentSelectorType.All: return "所有学生";
                case StudentSelectorType.Individual: return "手动指定学生";
                case StudentSelectorType.ByGender: return "按性别";
                case StudentSelectorType.ByGroup: return "按小组";
                case StudentSelectorType.ByLeader: return "按班干部身份";
                case StudentSelectorType.ByVisionRange: return "按视力范围";
                case StudentSelectorType.ByGradeRange: return "按成绩范围";
                case StudentSelectorType.ByHeightRange: return "按身高范围";
                case StudentSelectorType.ByNotLeader: return "按非班干部";
                case StudentSelectorType.ByCustom: return "自定义条件";
                case StudentSelectorType.ByArea: return "按所在区域";
                case StudentSelectorType.AllExcept: return "所有学生（排除指定）";
                default: return "所有学生";
            }
        }

        /// <summary>
        /// 学生选择器的“第二级选择”提示：选择按性别后该填什么
        /// </summary>
        public static string SelectorValueHint(StudentSelectorType type)
        {
            switch (type)
            {
                case StudentSelectorType.All:
                    return "无需填写，作用于全部学生。";
                case StudentSelectorType.Individual:
                    return "在下方学生列表中勾选（可多选，支持 3 人以上两两关系）。";
                case StudentSelectorType.ByGender:
                    return "选择：男 / 女 / 其他";
                case StudentSelectorType.ByGroup:
                    return "填写小组名称，必须与学生信息里的“小组”完全一致，如 第一组。";
                case StudentSelectorType.ByLeader:
                    return "选择：是（班干部）/ 否（非班干部）";
                case StudentSelectorType.ByVisionRange:
                    return "填写视力数值范围（标准对数视力，如 4.6-4.9、4.9、4.3-4.7）。";
                case StudentSelectorType.ByGradeRange:
                    return "填写成绩范围（0-100），如 60-80。";
                case StudentSelectorType.ByHeightRange:
                    return "填写身高范围（厘米），如 155-170。";
                case StudentSelectorType.ByNotLeader:
                    return "无需填写，作用于所有非班干部。";
                case StudentSelectorType.ByCustom:
                    return "支持 = == != > < >= <= ~ !~；用 ; 或 && 表示“且”，用 || 表示“或”，可用 () 分组（括号 > 且 > 或）。"
                        + "支持全角标点与引号取值，~ 与 !~ 右侧为正则（区分大小写）。"
                        + "例如 Grade >= 80 && Group ~ ^第[一二三]组$；条件最长 2048 字符、最多 256 项、括号最多 32 层。";
                case StudentSelectorType.ByArea:
                    return "选择区域：前N排 / 后N排 / 第X-Y排（按“当前座位”判断，未入座的学生不算）。";
                case StudentSelectorType.AllExcept:
                    return "在下方勾选需要排除的学生，其余学生全部参与本规则。";
                default:
                    return "";
            }
        }

        /// <summary>
        /// 学生选择器可选值（枚举型直接给出下拉，文本型返回 null）
        /// </summary>
        public static string[] SelectorValueOptions(StudentSelectorType type)
        {
            switch (type)
            {
                case StudentSelectorType.ByGender:
                    return new string[] { "Male", "Female", "Other" };
                case StudentSelectorType.ByLeader:
                    return new string[] { "True", "False" };
                case StudentSelectorType.ByArea:
                    return new string[] { "前1排", "前2排", "前3排", "后1排", "后2排", "后3排", "第1-3排", "第4-6排" };
                default:
                    return null;
            }
        }
    }
}
