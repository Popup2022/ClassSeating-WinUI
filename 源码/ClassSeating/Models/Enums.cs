using System;

namespace ClassSeating.Models
{
    /// <summary>
    /// 性别枚举
    /// </summary>
    public enum Gender
    {
        Male,
        Female,
        Other,
        // 未填写：导入或手动新增时没提供性别，保持为空而不是默认成男生。
        Unspecified = 3
    }

    /// <summary>
    /// 教室方向（讲台在哪面墙）
    /// North=上方, South=下方, East=右方, West=左方
    /// </summary>
    public enum ClassroomDirection
    {
        North = 0,  // 上方
        South = 1,  // 下方
        East = 2,   // 右方
        West = 3    // 左方
    }

    /// <summary>
    /// 规则类型
    /// </summary>
    /// <remarks>
    /// 所有成员显式赋值以保证向后兼容。
    /// 移除的规则类型（如 NearItem=16, AwayFromItem=17）保留序号空位，
    /// 避免旧文件加载时枚举值错乱。
    /// </remarks>
    public enum RuleType
    {
        DistanceLessThan = 0,       // 两人距离必须小于N
        DistanceGreaterThan = 1,    // 两人距离必须大于N
        SameRowForbidden = 2,       // 两人不能同排
        SameRowRequired = 3,        // 两人必须同排
        SameColumnForbidden = 4,    // 两人不能同列
        SameColumnRequired = 5,     // 两人必须同列
        LeftRightAdjacent = 6,      // 两人必须左右相邻
        FrontBackAdjacent = 7,      // 两人必须前后相邻
        FixedPosition = 8,          // 固定坐在某位置
        MustBeFrontRow = 9,         // 必须坐在前N排
        MustBeBackRow = 10,         // 必须坐在后N排
        VisionPriority = 11,        // 视力差优先坐前排
        HeightSort = 12,            // 身高矮坐前排
        GenderMix = 13,             // 男女搭配
        DeskmatePair = 14,          // 指定同桌
        DeskmateForbidden = 15,     // 禁止成为同桌
        // NearItem = 16,           // 靠近某物品（已移除）
        // AwayFromItem = 17,       // 远离某物品（已移除）
        GroupMix = 18,              // 小组混合（同组学生分散坐）
        LeaderPosition = 19,        // 班干部位置（班干部坐前排）
        GradeStratification = 20,   // 成绩分层（成绩好的均匀分布）
        NotSameSeatAsPrev = 21,     // 不能与上一次同一座位（历史对比）
        NotSameRowAsPrev = 22,      // 不能与上一次同一排（历史对比）
        NotSameColumnAsPrev = 23,   // 不能与上一次同一列（历史对比）
        NotSameAreaAsPrev = 24,     // 不能与上一次同一区域（距离小于N，历史对比）
        NotBackRowConsecutive = 25, // 不能连续N次坐最后一排（旧类型，加载时迁移为 NotConsecutiveInSeatRange 后1排）
        NotSameDeskmateAsPrev = 26, // 不能与上一次是同桌（历史对比）
        NotFrontRowConsecutive = 27,// 不能连续N次坐第一排（旧类型，加载时迁移为 NotConsecutiveInSeatRange 前1排）
        NotInSeatRange = 28,        // 某些学生不能坐在某范围座位
        MustInSeatRange = 29,       // 某些学生必须坐在某范围座位
        NotConsecutiveInSeatRange = 30, // 某些学生不能连续N次坐某范围座位（通用历史对比）
        CompositeAnd = 31,          // 组合规则：且（所有子规则都要满足）
        CompositeOr = 32,           // 组合规则：或（至少一个子规则满足）
        CompositeXor = 33,          // 组合规则：异或（有且仅有一个子规则满足）
        Custom = 34,                // 自定义规则
        NotLeftRightAdjacent = 35,  // 两人不能左右相邻（与 LeftRightAdjacent 构成正/反向）
        CompositeNot = 36,          // 组合规则：非（子规则取反）

        // ===== 新增规则（只追加，既有编号保持不变） =====
        NotFixedPosition = 38,       // 不能坐在指定座位（FixedPosition 的反向）
        NotInFrontRows = 39,         // 不能坐在前N排（MustBeFrontRow 的反向）
        NotInBackRows = 40,          // 不能坐在后N排（MustBeBackRow 的反向）
        NotFrontBackAdjacent = 41,   // 不能前后相邻（FrontBackAdjacent 的反向）
        DistanceAtLeast = 42,        // 两人距离至少N（DistanceLessThan 的反向）
        DistanceAtMost = 43,         // 两人距离至多N（DistanceGreaterThan 的反向）
        GenderAvoidMix = 44,         // 同桌尽量同性（GenderMix 的反向）
        GroupConcentrate = 45,       // 同组尽量连坐（GroupMix 的反向）
        LeaderAvoidRows = 46,        // 班干部避开某排（LeaderPosition 的反向）
        VisionPriorityReversed = 47, // 视力较好优先坐前排（VisionPriority 的反向）
        DeskmateHeightLimit = 48,    // 同桌身高差不超过N厘米
        DeskmateGradeBalance = 49,   // 同桌成绩差至少N分（互补搭配）
        GroupLeaderRequired = 50,    // 每组至少一名班干部
        DeskmateRepeatLimit = 51,    // 最近N轮内与同一人同桌次数不超过M次
        FrontBackBalance = 52,       // 前后排累计次数差不超过D
        RowCompensation = 53,        // 上轮坐后排的学生本轮应前移

        // ===== 正向历史动作（旧 NotSame* 的反向对应，只追加） =====
        SameSeatAsPrev = 54,         // 与上次同一座位
        SameRowAsPrev = 55,          // 与上次同一排
        SameColumnAsPrev = 56,       // 与上次同一列
        SameAreaAsPrev = 57,         // 与上次同一区域
        SameDeskmateAsPrev = 58,     // 与上次同一同桌

        // ===== 历史边角与多人关系（只追加） =====
        SameEdgeAsPrev = 59,         // 与上次同处边（可选左右边/前后排/四边）
        SameCornerAsPrev = 60,       // 与上次同处角（可选四角或指定角）
        MultiSameDesk = 61,          // 多人同坐一张桌子（支持每桌 2 人以上）
        MultiTogether = 62,          // 多人相互靠近（两两距离不超过N）
        MultiApart = 63,             // 多人相互分散（两两距离至少N）
        NotSameEdgeAsPrev = 64,      // 不连续待在指定的边上（SameEdgeAsPrev 的反向）
        NotSameCornerAsPrev = 65,    // 不连续待在角落（SameCornerAsPrev 的反向）
        AvoidOcclusion = 66          // 避免遮挡：前排学生不能比后排高出太多
    }

    /// <summary>
    /// 规则优先级
    /// </summary>
    /// <summary>排座求解强度：同时决定时间预算与搜索尝试次数。</summary>
    public enum SolveStrength
    {
        Low = 0,
        Balanced = 1,
        High = 2
    }

    public static class SolveStrengthExtensions
    {
        public static SolveStrength Parse(string value, SolveStrength fallback = SolveStrength.Balanced)
        {
            return Enum.TryParse(value, true, out SolveStrength strength) && Enum.IsDefined(strength)
                ? strength : fallback;
        }
    }

    public enum RulePriority
    {
        Hard = 0,   // 硬性约束，必须满足
        High = 1,   // 高优先级
        Medium = 2, // 中优先级
        Low = 3     // 低优先级
    }

    /// <summary>
    /// 学生选择器类型 - 指定规则作用于哪些学生
    /// </summary>
    public enum StudentSelectorType
    {
        All = 0,            // 所有学生
        Individual = 1,     // 手动指定学生列表
        ByGender = 2,       // 按性别
        ByGroup = 3,        // 按小组
        ByLeader = 4,       // 按班干部身份
        ByGradeRange = 6,   // 按成绩范围
        ByHeightRange = 7,  // 按身高范围
        ByVisionRange = 8,  // 按视力范围（如 4.6-4.9）
        ByNotLeader = 9,    // 非班干部
        ByCustom = 10,      // 自定义条件（属性=值）
        ByArea = 11,        // 按当前所在区域（前N排/后N排/第X-Y排）
        AllExcept = 12      // 所有学生，但排除勾选的学生
    }

    /// <summary>
    /// 座位范围类型 - 指定规则作用于哪些座位/排/列
    /// </summary>
    public enum SeatRangeType
    {
        SingleSeat = 0,     // 单个座位
        SingleRow = 1,      // 某一排
        RowList = 2,        // 多排列表
        SingleColumn = 3,   // 某一列
        ColumnList = 4,     // 多列列表
        FrontRows = 5,      // 前N排
        BackRows = 6,       // 后N排
        LeftColumns = 7,    // 左N列
        RightColumns = 8,   // 右N列
        OddRows = 9,        // 奇数排
        EvenRows = 10,      // 偶数排
        OddColumns = 11,    // 奇数列
        EvenColumns = 12,   // 偶数列
        AreaRange = 13      // 矩形区域
    }

    /// <summary>
    /// 组合规则运算符
    /// </summary>
    public enum CompositeOperator
    {
        And = 0,    // 且：所有子规则都满足
        Or = 1,     // 或：至少一个子规则满足
        Xor = 2,    // 异或：有且仅有一个子规则满足
        Not = 3     // 非：子规则不满足
    }

    /// <summary>
    /// 规则极性：同一条动作的“正向/反向”子选项
    /// 例如“坐在某座位范围”+Negative 即“不能坐在某座位范围”
    /// </summary>
    public enum RulePolarity
    {
        Positive = 0,   // 正向：必须
        Negative = 1    // 反向：禁止
    }

    /// <summary>
    /// 规则参与方式
    /// </summary>
    public enum RuleUsage
    {
        Standalone = 0,      // 独立生效
        SubRuleOnly = 1      // 仅作为某组合规则的子规则生效，不单独参与评价
    }

    /// <summary>
    /// 规则作用对象的种类
    /// </summary>
    public enum RuleSubjectKind
    {
        None = 0,          // 无对象（全局/纯座位规则）
        StudentSet = 1,    // 学生集合（一人或多人）
        StudentPair = 2,   // 学生关系（可以是两人，也可以是多人两两关系）
        SeatRange = 3      // 座位范围
    }

    /// <summary>
    /// 参数值类型（决定规则编辑器里生成什么输入控件）
    /// </summary>
    public enum ParamValueType
    {
        Int = 0,        // 整数
        Double = 1,     // 小数
        Bool = 2,       // 是/否
        Text = 3,       // 文本
        IntList = 4,    // 整数列表，如 1,3,5
        Range = 5,      // 范围，如 4.6-4.9
        Enum = 6        // 枚举（Options 给出可选项）
    }

    /// <summary>
    /// 求解停止原因（用于报告与诊断，避免按耗时猜测）
    /// </summary>
    public enum SolveStopReason
    {
        NotStarted = 0,     // 未开始求解
        Completed = 1,      // 正常收敛（温度降至下限）
        TimeLimit = 2,      // 达到时间上限
        IterationLimit = 3, // 达到迭代上限
        NoImprovement = 4,  // 长时间无改进
        NoMovableSeats = 5, // 没有可移动的座位
        InvalidInput = 6,   // 输入无效（如教室为空）
        InfeasibleCount = 7, // 学生数超过有效座位数
        InfeasibleConstraints = 8 // Hard 允许域增广匹配失败
    }
}
