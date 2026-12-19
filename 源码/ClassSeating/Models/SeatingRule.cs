using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ClassSeating.Models
{
    /// <summary>
    /// 排座规则模型
    /// 一条规则由“作用对象 + 动作 + 运算/参数 + 值”组成，可以像句子一样被添加与保存；
    /// 规则既可以独立生效，也可以只作为组合规则（规则树）的子规则生效。
    /// </summary>
    [Serializable]
    public class SeatingRule
    {
        /// <summary>
        /// 参数键名常量
        /// </summary>
        public static class ParamKeys
        {
            public const string N = "N";                  // 通用数量：排数/列数/次数
            public const string Distance = "Distance";    // 座位距离（格）
            public const string Count = "Count";          // 历史对比次数
            public const string Ratio = "Ratio";          // 比例 0-1
            public const string Edges = "Edges";          // 边范围：左右边/前后排/四条边等
            public const string Corners = "Corners";      // 角范围：四角/指定角
            public const string Tiers = "Tiers";          // 分层数
            public const string Row = "Row";              // 排（1 起）
            public const string Column = "Column";        // 列（1 起）
            public const string All = "All";              // 是否全部满足
            public const string Direction = "Direction";  // 排序方向：升序/降序
            public const string MaxRepeat = "MaxRepeat";  // 同桌重复上限
            public const string MaxDiff = "MaxDiff";      // 前后排次数差上限
            public const string MaxHeightGap = "MaxHeightGap"; // 遮挡判定：允许的前后排身高差（cm）
            public const string MinGap = "MinGap";        // 排序判定：视为“明显不同”的最小属性差
            public const string OcclusionMode = "OcclusionMode"; // 遮挡判定范围：仅正后方/含左右斜后方
            public const string MinSatisfaction = "MinSatisfaction"; // 软约束最低满足度（%），达到即视为达标
        }

        /// <summary>
        /// 规则唯一标识
        /// </summary>
        public string Id { get; set; }

        /// <summary>
        /// 规则类型（动作）
        /// </summary>
        public RuleType RuleType { get; set; }

        /// <summary>
        /// 规则名称
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 规则描述
        /// </summary>
        public string Description { get; set; }

        /// <summary>
        /// 优先级
        /// </summary>
        public RulePriority Priority { get; set; }

        /// <summary>
        /// 涉及的学生ID列表（可以多于两人：此时表示这些学生两两之间都要满足该关系）
        /// </summary>
        public List<string> StudentIds { get; set; }

        /// <summary>
        /// 所属规则架 Id；空字符串表示直接在根目录。
        /// </summary>
        public string FolderId { get; set; }

        /// <summary>
        /// 目标行（用于固定位置规则，0 起）。Row 参数是唯一存储来源。
        /// </summary>
        public int TargetRow
        {
            get { return HasParam(ParamKeys.Row) ? GetParamInt(ParamKeys.Row, 1) - 1 : -1; }
            set { if (value >= 0) SetParam(ParamKeys.Row, value + 1); else SetParam(ParamKeys.Row, (string)null); }
        }

        /// <summary>
        /// 目标列（用于固定位置规则，0 起）。Column 参数是唯一存储来源。
        /// </summary>
        public int TargetColumn
        {
            get { return HasParam(ParamKeys.Column) ? GetParamInt(ParamKeys.Column, 1) - 1 : -1; }
            set { if (value >= 0) SetParam(ParamKeys.Column, value + 1); else SetParam(ParamKeys.Column, (string)null); }
        }

        /// <summary>
        /// 是否启用
        /// </summary>
        public bool IsEnabled { get; set; }

        /// <summary>
        /// 历史对比次数（用于历史对比类规则，对比前N次快照）。
        /// </summary>
        public int HistoryCompareCount
        {
            get { return GetParamInt(ParamKeys.Count, 1); }
            set { SetParam(ParamKeys.Count, value); }
        }

        /// <summary>
        /// 历史对比模式：true=所有对比都要满足, false=任一满足即可。
        /// </summary>
        public bool HistoryCompareAll
        {
            get { return GetParamBool(ParamKeys.All, true); }
            set { SetParam(ParamKeys.All, value); }
        }

        // ====== 学生选择器 ======
        /// <summary>
        /// 学生选择器类型 - 指定规则作用于哪些学生
        /// </summary>
        public StudentSelectorType StudentSelector { get; set; }

        /// <summary>
        /// 学生选择器值 - 存储选择条件（性别值/小组名/视力范围等）
        /// </summary>
        public string StudentSelectorValue { get; set; }

        // ====== 座位范围选择器 ======
        /// <summary>
        /// 座位范围类型 - 指定规则作用于哪些座位/排/列
        /// </summary>
        public SeatRangeType SeatRange { get; set; }

        /// <summary>
        /// 座位范围值 - 存储范围条件（排、列均从 1 开始）
        /// </summary>
        public string SeatRangeValue { get; set; }

        // ====== 组合规则 ======
        /// <summary>
        /// 是否是组合规则
        /// </summary>
        public bool IsComposite { get; set; }

        /// <summary>
        /// 子规则ID列表（可以嵌套组合规则，构成规则树）
        /// </summary>
        public List<string> ChildRuleIds { get; set; }

        /// <summary>
        /// 组合运算符
        /// </summary>
        public CompositeOperator CompositeOp { get; set; }

        /// <summary>
        /// 读取时遇到当前版本无法识别的规则类型；界面按不可评分规则提示。
        /// </summary>
        public bool TypeUnknown { get; set; }

        /// <summary>
        /// 未知规则的原始 Type 文本；重新保存时优先写回，避免被当前版本的回退类型覆盖。
        /// </summary>
        public string OriginalTypeName { get; set; }

        /// <summary>
        /// 加载文件时清理过不存在或重复的学生引用。保留该标记，避免清理后规则静默变成满足。
        /// 仅用于本次加载对象；文本文件重新保存时以清理后的名单为准。
        /// </summary>
        public bool HasInvalidStudentReferences { get; set; }

        /// <summary>
        /// 加载文件时清理过不存在、重复或自引用的子规则。组合规则必须失败关闭，不能悄悄删掉坏分支。
        /// 仅用于本次加载对象；文本文件重新保存时以清理后的规则树为准。
        /// </summary>
        public bool HasInvalidCompositeReferences { get; set; }

        // ====== 句子化/多参数/极性 ======
        /// <summary>
        /// 命名参数字典：一条规则可以包含多个参数，键名见 ParamKeys
        /// </summary>
        public Dictionary<string, string> Parameters { get; set; }

        /// <summary>
        /// 规则极性：正向（必须）/ 反向（禁止）
        /// </summary>
        public RulePolarity Polarity { get; set; }

        /// <summary>
        /// 规则参与方式：独立生效 / 仅作为子规则生效
        /// </summary>
        public RuleUsage Usage { get; set; }

        /// <summary>
        /// 多人对象的判定方式：true=全部两两满足, false=任意一对满足即可
        /// </summary>
        public bool PairAllRequired { get; set; }

        // 自定义条件解析结果缓存（瞬态，不参与序列化）
        [NonSerialized]
        private StudentCondition _conditionCache;
        [NonSerialized]
        private string _conditionCacheText;

        // 学生选择器解析缓存（瞬态，按键值与选择器类型复用；仅保存不可变解析结果）
        [NonSerialized]
        private ParsedSelectorInfo _selectorCache;

        private sealed class ParsedSelectorInfo
        {
            public StudentSelectorType Selector;
            public string RawValue;
            public string Normalized = "";
            public bool HasFixRange;
            public int FixMin;
            public int FixMax;
            public bool HasDoubleRange;
            public double DoubleMin;
            public double DoubleMax;
            public bool HasGender;
            public Gender GenderValue;
            public bool IsLeaderBool;
            public bool LeaderValue;
            public int LeaderMode; // 0=无效 1=布尔值 2=肯定语义 3=否定语义
        }

        private ParsedSelectorInfo GetSelectorCache()
        {
            ParsedSelectorInfo cache = _selectorCache;
            string raw = StudentSelectorValue;
            StudentSelectorType selector = StudentSelector;
            if (cache != null && cache.Selector == selector
                && (ReferenceEquals(cache.RawValue, raw) || string.Equals(cache.RawValue, raw, StringComparison.Ordinal)))
                return cache;

            cache = new ParsedSelectorInfo { Selector = selector, RawValue = raw };
            cache.Normalized = RuleInput.NormalizeSyntax(raw);
            switch (selector)
            {
                case StudentSelectorType.ByGender:
                    if (Enum.TryParse(cache.Normalized, true, out Gender g) && Enum.IsDefined(typeof(Gender), g))
                    {
                        cache.HasGender = true;
                        cache.GenderValue = g;
                    }
                    else if (cache.Normalized == "男" || cache.Normalized == "男生")
                    {
                        cache.HasGender = true;
                        cache.GenderValue = Gender.Male;
                    }
                    else if (cache.Normalized == "女" || cache.Normalized == "女生")
                    {
                        cache.HasGender = true;
                        cache.GenderValue = Gender.Female;
                    }
                    else if (cache.Normalized == "其他")
                    {
                        cache.HasGender = true;
                        cache.GenderValue = Gender.Other;
                    }
                    break;
                case StudentSelectorType.ByLeader:
                    if (bool.TryParse(raw, out bool isLeader))
                    {
                        cache.LeaderMode = 1;
                        cache.IsLeaderBool = true;
                        cache.LeaderValue = isLeader;
                    }
                    else if (cache.Normalized == "是" || cache.Normalized == "班干部")
                    {
                        cache.LeaderMode = 2;
                    }
                    else if (cache.Normalized == "否" || cache.Normalized == "非班干部")
                    {
                        cache.LeaderMode = 3;
                    }
                    break;
                case StudentSelectorType.ByVisionRange:
                    if (VisionHelper.TryParseRange(raw, out double vmin, out double vmax))
                    {
                        cache.HasDoubleRange = true;
                        cache.DoubleMin = vmin;
                        cache.DoubleMax = vmax;
                    }
                    break;
                case StudentSelectorType.ByGradeRange:
                case StudentSelectorType.ByHeightRange:
                    if (TryParseIntRange(raw, out int imin, out int imax))
                    {
                        cache.HasFixRange = true;
                        cache.FixMin = imin;
                        cache.FixMax = imax;
                    }
                    break;
            }
            _selectorCache = cache;
            return cache;
        }

        public SeatingRule()
        {
            Id = Guid.NewGuid().ToString();
            StudentIds = [];
            Priority = RulePriority.Medium;
            IsEnabled = true;

            StudentSelector = StudentSelectorType.All;
            StudentSelectorValue = "";

            SeatRange = SeatRangeType.BackRows;
            SeatRangeValue = "1";

            IsComposite = false;
            ChildRuleIds = [];
            CompositeOp = CompositeOperator.And;

            Parameters = [];
            Polarity = RulePolarity.Positive;
            Usage = RuleUsage.Standalone;
            PairAllRequired = true;
        }

        public SeatingRule(RuleType type, string name) : this()
        {
            RuleType = type;
            Name = name;
            ApplyCatalogDefaults();
        }

        #region 参数读写

        /// <summary>
        /// 写入参数
        /// </summary>
        public void SetParam(string key, string value)
        {
            Parameters ??= [];
            if (value == null) Parameters.Remove(key);
            else Parameters[key] = value;
        }

        public void SetParam(string key, int value)
        {
            SetParam(key, value.ToString(CultureInfo.InvariantCulture));
        }

        public void SetParam(string key, double value)
        {
            if (!double.IsFinite(value))
                throw new ArgumentOutOfRangeException(nameof(value), "规则参数必须是有限数值。");
            SetParam(key, value.ToString("0.###", CultureInfo.InvariantCulture));
        }

        public void SetParam(string key, bool value)
        {
            SetParam(key, value ? "True" : "False");
        }

        public string GetParamString(string key, string fallback)
        {
            if (key == ParamKeys.N) NormalizeLegacyParameters();
            if (Parameters != null && Parameters.ContainsKey(key))
            {
                string v = Parameters[key];
                if (v != null && v.Length > 0) return v;
            }
            return fallback;
        }

        /// <summary>
        /// 读取枚举/选项类参数：与 RuleInput.ValidateParams 一样按去空白后的文本参与判定与展示，
        /// 避免“ 降序 ”这类通过校验的值在比较时被当成默认选项。
        /// </summary>
        public string GetChoiceParam(string key, string fallback)
        {
            string v = GetParamString(key, null);
            if (string.IsNullOrWhiteSpace(v)) return fallback;
            return v.Trim();
        }

        public bool ChoiceParamIs(string key, string choice)
        {
            string v = GetParamString(key, null);
            return !string.IsNullOrWhiteSpace(v)
                && string.Equals(v.Trim(), choice, StringComparison.OrdinalIgnoreCase);
        }

        public int GetParamInt(string key, int fallback)
        {
            string v = GetParamString(key, null);
            if (v != null && int.TryParse(v.Trim(), NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int result)) return result;
            if (string.IsNullOrWhiteSpace(v)) return GetCatalogDefaultInt(key, fallback);
            return fallback;
        }

        public double GetParamDouble(string key, double fallback)
        {
            string v = GetParamString(key, null);
            if (v != null && double.TryParse(v.Trim(), NumberStyles.Float,
                CultureInfo.InvariantCulture, out double result) && double.IsFinite(result)) return result;
            if (string.IsNullOrWhiteSpace(v)) return GetCatalogDefaultDouble(key, fallback);
            return fallback;
        }

        public bool GetParamBool(string key, bool fallback)
        {
            string v = GetParamString(key, null);
            if (v != null && bool.TryParse(v.Trim(), out bool result)) return result;
            if (string.IsNullOrWhiteSpace(v)) return GetCatalogDefaultBool(key, fallback);
            return fallback;
        }

        private RuleParamSpec FindCatalogParamSpec(string key)
        {
            RuleTypeInfo info = RuleCatalog.Get(GetEffectiveType()) ?? RuleCatalog.Get(RuleType);
            if (info?.Params == null) return null;
            foreach (RuleParamSpec spec in info.Params)
                if (spec != null && spec.Key == key) return spec;
            return null;
        }

        private int GetCatalogDefaultInt(string key, int fallback)
        {
            string raw = FindCatalogParamSpec(key)?.DefaultValue;
            return int.TryParse(raw?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                out int value) ? value : fallback;
        }

        private double GetCatalogDefaultDouble(string key, double fallback)
        {
            string raw = FindCatalogParamSpec(key)?.DefaultValue;
            return double.TryParse(raw?.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture,
                out double value) && double.IsFinite(value) ? value : fallback;
        }

        private bool GetCatalogDefaultBool(string key, bool fallback)
        {
            string raw = FindCatalogParamSpec(key)?.DefaultValue;
            return bool.TryParse(raw?.Trim(), out bool value) ? value : fallback;
        }

        /// <summary>
        /// 按规则类型补齐默认参数（创建新规则时调用）
        /// </summary>
        public void ApplyCatalogDefaults()
        {
            NormalizeLegacyParameters();
            RuleTypeInfo info = RuleCatalog.Get(RuleType);
            if (info == null) return;
            foreach (RuleParamSpec spec in info.Params)
            {
                if (!HasParam(spec.Key))
                    SetParam(spec.Key, spec.DefaultValue);
            }
        }

        public void NormalizeLegacyParameters()
        {
            if (RuleType != RuleType.NotBackRowConsecutive
                && RuleType != RuleType.NotFrontRowConsecutive) return;
            Parameters ??= [];
            if (!Parameters.TryGetValue(ParamKeys.Count, out string countText)) return;
            if (!int.TryParse(countText?.Trim(), out int count) || count <= 0) return;

            // 命名参数优先：显式 N（包括默认值 3）不得再被旧 Count 覆盖。
            Parameters.TryGetValue(ParamKeys.N, out string nText);
            bool hasNamedN = int.TryParse(nText?.Trim(), out int currentN) && currentN > 0;
            if (!hasNamedN) SetParam(ParamKeys.N, count);

            // 迁移完成后删除旧字段，避免后续补默认值时反复读取 Count，导致 N 漂移。
            Parameters.Remove(ParamKeys.Count);
        }

        public bool HasParam(string key)
        {
            // 旧文件补齐默认值时会先探测 N，在此迁移可避免默认值覆盖旧 Count。
            if (key == ParamKeys.N) NormalizeLegacyParameters();
            return Parameters != null && Parameters.ContainsKey(key)
                && Parameters[key] != null && Parameters[key].Length > 0;
        }

        /// <endregion>

        #endregion

        /// <summary>
        /// 实际生效的规则类型（应用“正向/反向”极性后）
        /// </summary>
        public RuleType GetEffectiveType()
        {
            RuleType type = RuleType;
            if (Polarity == RulePolarity.Negative)
            {
                RuleTypeInfo info = RuleCatalog.Get(type);
                if (info != null && info.NegativeEquivalent != null)
                    return info.NegativeEquivalent.Value;
            }
            return type;
        }

        /// <summary>
        /// 返回只描述判定语义的稳定签名，供重复规则检测、求解器预重和诊断复用。
        /// 名称、描述、规则架、参与方式、优先级以及目录之外的旧字段都不参与签名。
        /// </summary>
        public string GetSemanticSignature()
        {
            NormalizeLegacyParameters();
            StringBuilder signature = new();

            void Add(string key, string value)
            {
                string text = value ?? "";
                signature.Append(key).Append('=').Append(text.Length).Append(':')
                    .Append(text).Append(';');
            }

            RuleType effectiveType = GetEffectiveType();
            Add("type", effectiveType.ToString());
            Add("unknown", TypeUnknown ? "1" : "0");
            Add("invalidStudents", HasInvalidStudentReferences ? "1" : "0");

            bool composite = IsComposite || RuleTree.IsCompositeType(RuleType);
            Add("composite", composite ? "1" : "0");
            if (composite)
            {
                CompositeOperator op = IsComposite ? CompositeOp : RuleTree.OperatorOf(RuleType);
                Add("op", op.ToString());
                Add("children", string.Join("\u001f", GetSortedDistinctIds(ChildRuleIds)));
                Add("invalidChildren", HasInvalidCompositeReferences ? "1" : "0");
                return signature.ToString();
            }

            Add("selector", StudentSelector.ToString());
            Add("selectorValue", CanonicalSelectorValue(StudentSelector, StudentSelectorValue));
            Add("students", string.Join("\u001f", GetSortedDistinctIds(StudentIds)));

            RuleTypeInfo info = RuleCatalog.Get(effectiveType);
            if (info != null)
            {
                foreach (RuleParamSpec spec in info.Params)
                    Add("param:" + spec.Key, GetCanonicalParameterValue(spec));
                if (info.Subject == RuleSubjectKind.StudentPair)
                    Add("pairAll", PairAllRequired ? "1" : "0");
            }

            bool seatRangeRelevant = RuleCatalog.UsesSeatRange(effectiveType)
                && (effectiveType != RuleType.Custom
                    || (StudentSelector == StudentSelectorType.ByCustom
                        && !string.IsNullOrWhiteSpace(StudentSelectorValue)));
            if (seatRangeRelevant)
            {
                Add("seatRange", SeatRange.ToString());
                Add("seatRangeValue", CanonicalSeatRangeValue(SeatRange, SeatRangeValue));
            }
            Add("polarity", IsNegativeDirection ? RulePolarity.Negative.ToString()
                : RulePolarity.Positive.ToString());
            return signature.ToString();
        }

        /// <summary>
        /// 选择器取值的语义规范化：与 IsStudentMatch/校验共用全角、大小写与别名口径，
        /// 用于语义签名/判重，避免“男”与“Male”、“１７５～１５０”与“150-175”被误判为不同规则。
        /// </summary>
        private static string CanonicalSelectorValue(StudentSelectorType selector, string raw)
        {
            switch (selector)
            {
                case StudentSelectorType.All:
                case StudentSelectorType.Individual:
                case StudentSelectorType.AllExcept:
                case StudentSelectorType.ByNotLeader:
                    return "";
                case StudentSelectorType.ByGender:
                    {
                        string value = RuleInput.NormalizeSyntax(raw);
                        if (Enum.TryParse(value, true, out Gender gender) && Enum.IsDefined(typeof(Gender), gender))
                            return gender.ToString();
                        if (value == "男" || value == "男生") return Gender.Male.ToString();
                        if (value == "女" || value == "女生") return Gender.Female.ToString();
                        if (value == "其他") return Gender.Other.ToString();
                        return value;
                    }
                case StudentSelectorType.ByGroup:
                    return RuleInput.NormalizeSyntax(raw);
                case StudentSelectorType.ByLeader:
                    {
                        if (bool.TryParse(raw, out bool parsedLeader))
                            return parsedLeader ? "True" : "False";
                        string value = RuleInput.NormalizeSyntax(raw);
                        if (value == "是" || value == "班干部") return "True";
                        if (value == "否" || value == "非班干部") return "False";
                        return value;
                    }
                case StudentSelectorType.ByVisionRange:
                    {
                        if (VisionHelper.TryParseRange(raw, out double min, out double max))
                            return min.ToString("R", CultureInfo.InvariantCulture) + "-"
                                + max.ToString("R", CultureInfo.InvariantCulture);
                        return RuleInput.NormalizeRangeSyntax(raw);
                    }
                case StudentSelectorType.ByGradeRange:
                case StudentSelectorType.ByHeightRange:
                    {
                        if (TryParseIntRange(raw, out int min, out int max))
                            return min.ToString(CultureInfo.InvariantCulture) + "-"
                                + max.ToString(CultureInfo.InvariantCulture);
                        return RuleInput.NormalizeRangeSyntax(raw);
                    }
                case StudentSelectorType.ByCustom:
                    {
                        string rawText = (raw ?? "").Trim();
                        if (rawText.Length == 0) return "";
                        if (StudentCondition.TryParse(rawText, out StudentCondition condition, out _))
                            return condition.GetCanonicalSignature();
                        return rawText;
                    }
                case StudentSelectorType.ByArea:
                    {
                        string value = RuleInput.NormalizeRangeSyntax(raw).Replace(" ", "");
                        if (value.StartsWith("前") || value.StartsWith("后"))
                        {
                            string body = value[1..];
                            if (body.EndsWith("排")) body = body[..^1];
                            if (RuleInput.TryParseInt(body, out int n) && n > 0)
                                return value[0] + n.ToString(CultureInfo.InvariantCulture) + "排";
                            return value;
                        }
                        if (value.StartsWith("第"))
                        {
                            string body = value[1..];
                            if (body.EndsWith("排")) body = body[..^1];
                            string[] parts = body.Split('-');
                            if (parts.Length == 2
                                && RuleInput.TryParseInt(parts[0], out int a) && a > 0
                                && RuleInput.TryParseInt(parts[1], out int b) && b > 0)
                                return "第" + Math.Min(a, b).ToString(CultureInfo.InvariantCulture)
                                    + "-" + Math.Max(a, b).ToString(CultureInfo.InvariantCulture) + "排";
                            return value;
                        }
                        return value;
                    }
                default:
                    return (raw ?? "").Trim();
            }
        }

        /// <summary>
        /// 座位范围取值的语义规范化：与 IsSeatInRange/校验共用全角、空白、倒序与列表集合口径，
        /// 用于语义签名/判重；可选奇偶范围不读取取值，统一为空串。
        /// </summary>
        private static string CanonicalSeatRangeValue(SeatRangeType range, string raw)
        {
            if (RuleInput.IsSeatRangeOptional(range)) return "";
            string text = RuleInput.NormalizeRangeSyntax(raw);
            if (text.Length == 0) return "";
            switch (range)
            {
                case SeatRangeType.SingleSeat:
                    {
                        string[] parts = text.Split(',');
                        if (parts.Length == 2 && RuleInput.TryParseInt(parts[0], out int row)
                            && RuleInput.TryParseInt(parts[1], out int col) && row > 0 && col > 0)
                            return row.ToString(CultureInfo.InvariantCulture) + ","
                                + col.ToString(CultureInfo.InvariantCulture);
                        return text.Replace(" ", "");
                    }
                case SeatRangeType.SingleRow:
                case SeatRangeType.SingleColumn:
                case SeatRangeType.FrontRows:
                case SeatRangeType.BackRows:
                case SeatRangeType.LeftColumns:
                case SeatRangeType.RightColumns:
                    if (RuleInput.TryParseInt(text, out int single) && single > 0)
                        return single.ToString(CultureInfo.InvariantCulture);
                    return text.Replace(" ", "");
                case SeatRangeType.RowList:
                case SeatRangeType.ColumnList:
                    {
                        List<int> values = [];
                        foreach (string part in text.Split(','))
                        {
                            if (RuleInput.TryParseInt(part, out int value) && value > 0)
                                values.Add(value);
                        }
                        if (values.Count == 0) return text.Replace(" ", "");
                        values.Sort();
                        for (int i = values.Count - 2; i >= 0; i--)
                            if (values[i] == values[i + 1]) values.RemoveAt(i + 1);
                        return string.Join(",", values.ConvertAll(v => v.ToString(CultureInfo.InvariantCulture)));
                    }
                case SeatRangeType.AreaRange:
                    {
                        string[] halves = text.Split('-');
                        if (halves.Length == 2)
                        {
                            string[] start = halves[0].Split(',');
                            string[] end = halves[1].Split(',');
                            if (start.Length == 2 && end.Length == 2
                                && RuleInput.TryParseInt(start[0], out int sr)
                                && RuleInput.TryParseInt(start[1], out int sc)
                                && RuleInput.TryParseInt(end[0], out int er)
                                && RuleInput.TryParseInt(end[1], out int ec)
                                && sr > 0 && sc > 0 && er > 0 && ec > 0)
                                return Math.Min(sr, er).ToString(CultureInfo.InvariantCulture) + ","
                                    + Math.Min(sc, ec).ToString(CultureInfo.InvariantCulture) + "-"
                                    + Math.Max(sr, er).ToString(CultureInfo.InvariantCulture) + ","
                                    + Math.Max(sc, ec).ToString(CultureInfo.InvariantCulture);
                        }
                        return text.Replace(" ", "");
                    }
                default:
                    return text.Replace(" ", "");
            }
        }

        private static List<string> GetSortedDistinctIds(List<string> ids)
        {
            List<string> result = [];
            if (ids == null) return result;
            foreach (string id in ids)
                if (!string.IsNullOrEmpty(id)) result.Add(id);
            result.Sort(StringComparer.Ordinal);
            for (int i = result.Count - 2; i >= 0; i--)
                if (result[i] == result[i + 1]) result.RemoveAt(i + 1);
            return result;
        }

        private string GetCanonicalParameterValue(RuleParamSpec spec)
        {
            string fallback = spec.DefaultValue ?? "";
            string value = GetParamString(spec.Key, fallback);
            switch (spec.Type)
            {
                case ParamValueType.Int:
                    int intFallback = int.TryParse(fallback, NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out int parsedFallback) ? parsedFallback : 0;
                    return GetParamInt(spec.Key, intFallback).ToString(CultureInfo.InvariantCulture);
                case ParamValueType.Double:
                    double doubleFallback = double.TryParse(fallback, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out double parsedDouble) && double.IsFinite(parsedDouble)
                        ? parsedDouble : 0;
                    return GetParamDouble(spec.Key, doubleFallback).ToString("R", CultureInfo.InvariantCulture);
                case ParamValueType.Bool:
                    return GetParamBool(spec.Key, bool.TryParse(fallback, out bool parsedBool) && parsedBool)
                        ? "True" : "False";
                default:
                    return value.Trim();
            }
        }

        /// <summary>
        /// 展示用的正向规则类型：反向类型统一还原成对应的正向动作，方向由 <see cref="IsNegativeDirection"/> 表达。
        /// </summary>
        public RuleType GetDisplayType()
        {
            RuleType effective = GetEffectiveType();
            if (RuleCatalog.IsNegativeOnlyType(effective))
                return RuleCatalog.GetPositiveEquivalent(effective) ?? effective;
            return effective;
        }

        /// <summary>规则方向是否为“禁止出现”（由正反向取反后的实际类型判断；无反向类型的规则直接看 Polarity）。</summary>
        public bool IsNegativeDirection
        {
            get
            {
                if (RuleCatalog.IsNegativeOnlyType(GetEffectiveType()))
                    return true;
                RuleTypeInfo info = RuleCatalog.Get(RuleType);
                return info != null && info.NegativeEquivalent == null && info.SupportsPolarity
                    && Polarity == RulePolarity.Negative;
            }
        }

        /// <summary>
        /// 自定义备注：规则是“自定义条件 + 座位要求”却没有可用的自定义条件时，
        /// 只作文字记录，不参与判定与评分。预检、诊断、规则页与统计共用这一口径。
        /// </summary>
        public bool IsCustomNote()
        {
            return GetEffectiveType() == RuleType.Custom
                && (StudentSelector != StudentSelectorType.ByCustom
                    || string.IsNullOrWhiteSpace(StudentSelectorValue));
        }

        /// <summary>
        /// 判断学生是否符合本规则的学生选择器条件
        /// </summary>
        public bool IsStudentMatch(Student student)
        {
            switch (StudentSelector)
            {
                case StudentSelectorType.All:
                    return true;
                case StudentSelectorType.Individual:
                    return StudentIds != null && StudentIds.Contains(student.Id);
                case StudentSelectorType.ByGender:
                    {
                        ParsedSelectorInfo info = GetSelectorCache();
                        return info.HasGender && student.Gender == info.GenderValue;
                    }
                case StudentSelectorType.ByGroup:
                    {
                        // 未填写小组名时不能匹配“小组也为空”的学生，否则会误命中整班无分组学生。
                        string wantedGroup = GetSelectorCache().Normalized;
                        if (wantedGroup.Length == 0) return false;
                        return RuleInput.NormalizeSyntax(student.Group) == wantedGroup;
                    }
                case StudentSelectorType.ByLeader:
                    {
                        ParsedSelectorInfo info = GetSelectorCache();
                        if (info.LeaderMode == 1) return student.IsLeader == info.LeaderValue;
                        if (info.LeaderMode == 2) return student.IsLeader;
                        if (info.LeaderMode == 3) return !student.IsLeader;
                        return false;
                    }
                case StudentSelectorType.ByNotLeader:
                    return !student.IsLeader;
                case StudentSelectorType.ByVisionRange:
                    {
                        ParsedSelectorInfo info = GetSelectorCache();
                        if (info.HasDoubleRange)
                            return student.Vision >= info.DoubleMin && student.Vision <= info.DoubleMax;
                        return false;
                    }
                case StudentSelectorType.ByGradeRange:
                    {
                        // 未填写成绩（-1）的学生不参与成绩区间筛选，避免 0/负数区间误命中。
                        if (!student.HasGrade) return false;
                        ParsedSelectorInfo info = GetSelectorCache();
                        if (info.HasFixRange)
                            return student.Grade >= info.FixMin && student.Grade <= info.FixMax;
                        return false;
                    }
                case StudentSelectorType.ByHeightRange:
                    {
                        // 未填写身高（0）的学生不参与身高区间筛选。
                        if (!student.HasHeight) return false;
                        ParsedSelectorInfo info = GetSelectorCache();
                        if (info.HasFixRange)
                            return student.Height >= info.FixMin && student.Height <= info.FixMax;
                        return false;
                    }
                case StudentSelectorType.ByCustom:
                    {
                        // 支持比较运算与正则，例如 "Grade>=80;Group~第.组"
                        string text = (StudentSelectorValue ?? "").Trim();
                        if (text.Length == 0) return false;
                        if (_conditionCache == null || _conditionCacheText != text)
                        {
                            if (StudentCondition.TryParse(text, out StudentCondition parsed, out _))
                            {
                                _conditionCache = parsed;
                            }
                            else
                            {
                                _conditionCache = null;
                            }
                            _conditionCacheText = text;
                        }
                        return _conditionCache != null && _conditionCache.IsMatch(student);
                    }
                case StudentSelectorType.ByArea:
                    // 区域依赖座位位置，先全部通过，由 RuleEngine 按当前座位再筛一遍
                    return true;
                case StudentSelectorType.AllExcept:
                    return StudentIds == null || !StudentIds.Contains(student.Id);
                default:
                    return true;
            }
        }

        /// <summary>解析 "150-175" 或 "160" 形式的整数范围（统一规范化全角/空格/倒序）。</summary>
        public static bool TryParseIntRange(string text, out int min, out int max)
        {
            return RuleInput.TryParseIntRange(text, out min, out max);
        }

        /// <summary>
        /// 判断座位是否在本规则的座位范围内（排、列均从 1 开始，与界面一致）
        /// </summary>
        public bool IsSeatInRange(int row, int col, int totalRows, int totalCols)
        {
            return IsSeatInRange(SeatRange, SeatRangeValue, row, col, totalRows, totalCols);
        }

        /// <summary>已解析的座位范围断言（只读、可并发复用），避免每个学生/座位重复拆分与规范化文本。</summary>
        private sealed class ParsedSeatRange
        {
            public int A;
            public int B;
            public int C;
            public int D;
            public HashSet<int> Values;

            public bool Matches(SeatRangeType range, int row, int col, int totalRows, int totalCols,
                bool isValid)
            {
                if (range == SeatRangeType.OddRows) return (row + 1) % 2 == 1;
                if (range == SeatRangeType.EvenRows) return (row + 1) % 2 == 0;
                if (range == SeatRangeType.OddColumns) return (col + 1) % 2 == 1;
                if (range == SeatRangeType.EvenColumns) return (col + 1) % 2 == 0;
                if (!isValid) return false;
                switch (range)
                {
                    case SeatRangeType.SingleSeat: return row == A && col == B;
                    case SeatRangeType.SingleRow: return row == A;
                    case SeatRangeType.RowList: return Values != null && Values.Contains(row);
                    case SeatRangeType.SingleColumn: return col == A;
                    case SeatRangeType.ColumnList: return Values != null && Values.Contains(col);
                    case SeatRangeType.FrontRows: return row < A;
                    case SeatRangeType.BackRows: return row >= totalRows - A;
                    case SeatRangeType.LeftColumns: return col < A;
                    case SeatRangeType.RightColumns: return col >= totalCols - A;
                    case SeatRangeType.AreaRange:
                        return row >= A && row <= B && col >= C && col <= D;
                    default: return false;
                }
            }
        }

        private static readonly ConcurrentDictionary<(SeatRangeType Range, string Value), ParsedSeatRange>
            SeatRangeCache = new();
        private const int MaxCachedSeatRanges = 256;

        private static ParsedSeatRange ParseSeatRange(SeatRangeType range, string value)
        {
            string text = RuleInput.NormalizeRangeSyntax(value);
            ParsedSeatRange parsed = new();
            switch (range)
            {
                case SeatRangeType.SingleSeat:
                    {
                        string[] rc = text.Split(',');
                        if (rc.Length == 2
                            && RuleInput.TryParseInt(rc[0], out int r) && RuleInput.TryParseInt(rc[1], out int c))
                        {
                            parsed.A = r - 1;
                            parsed.B = c - 1;
                            parsed.Values = new HashSet<int>();
                        }
                        return parsed;
                    }
                case SeatRangeType.SingleRow:
                    if (RuleInput.TryParseInt(text, out int r1))
                    {
                        parsed.A = r1 - 1;
                        parsed.Values = new HashSet<int>();
                    }
                    return parsed;
                case SeatRangeType.RowList:
                    {
                        parsed.Values = new HashSet<int>();
                        foreach (string rs in text.Split(','))
                            if (RuleInput.TryParseInt(rs, out int rv)) parsed.Values.Add(rv - 1);
                        return parsed;
                    }
                case SeatRangeType.SingleColumn:
                    if (RuleInput.TryParseInt(text, out int c1))
                    {
                        parsed.A = c1 - 1;
                        parsed.Values = new HashSet<int>();
                    }
                    return parsed;
                case SeatRangeType.ColumnList:
                    {
                        parsed.Values = new HashSet<int>();
                        foreach (string cs in text.Split(','))
                            if (RuleInput.TryParseInt(cs, out int cv)) parsed.Values.Add(cv - 1);
                        return parsed;
                    }
                case SeatRangeType.FrontRows:
                case SeatRangeType.BackRows:
                case SeatRangeType.LeftColumns:
                case SeatRangeType.RightColumns:
                    if (RuleInput.TryParseInt(text, out int n))
                    {
                        parsed.A = n;
                        parsed.Values = new HashSet<int>();
                    }
                    return parsed;
                case SeatRangeType.AreaRange:
                    {
                        string[] areaParts = text.Split('-');
                        if (areaParts.Length == 2)
                        {
                            string[] start = areaParts[0].Split(',');
                            string[] end = areaParts[1].Split(',');
                            if (start.Length == 2 && end.Length == 2
                                && RuleInput.TryParseInt(start[0], out int sr)
                                && RuleInput.TryParseInt(start[1], out int sc)
                                && RuleInput.TryParseInt(end[0], out int er)
                                && RuleInput.TryParseInt(end[1], out int ec))
                            {
                                // 起止排/列写反时与“第 a-b 排”选择器保持一致，自动按区间规范化。
                                parsed.A = Math.Min(sr, er) - 1;
                                parsed.B = Math.Max(sr, er) - 1;
                                parsed.C = Math.Min(sc, ec) - 1;
                                parsed.D = Math.Max(sc, ec) - 1;
                                parsed.Values = new HashSet<int>();
                            }
                        }
                        return parsed;
                    }
                default:
                    return parsed;
            }
        }

        /// <summary>
        /// 静态版本：判断座位是否在指定范围内（排、列从 1 开始）
        /// </summary>
        public static bool IsSeatInRange(SeatRangeType range, string value, int row, int col,
            int totalRows, int totalCols)
        {
            if (range == SeatRangeType.OddRows) return (row + 1) % 2 == 1;
            if (range == SeatRangeType.EvenRows) return (row + 1) % 2 == 0;
            if (range == SeatRangeType.OddColumns) return (col + 1) % 2 == 1;
            if (range == SeatRangeType.EvenColumns) return (col + 1) % 2 == 0;
            var key = (range, value ?? "");
            if (!SeatRangeCache.TryGetValue(key, out ParsedSeatRange parsed))
            {
                parsed = ParseSeatRange(range, value);
                if (SeatRangeCache.Count >= MaxCachedSeatRanges) SeatRangeCache.Clear();
                SeatRangeCache[key] = parsed;
            }
            return parsed.Matches(range, row, col, totalRows, totalCols, parsed.Values != null);
        }

        /// <summary>
        /// 解析“按所在区域”选择器：前N排 / 后N排 / 第a-b排（排号 1 起）。
        /// 成功返回 0 起的闭区间 [firstRow, lastRow]；格式错误返回 false，避免误作用于全班。
        /// </summary>
        public static bool TryParseAreaSelectorRows(string value, int totalRows,
            out int firstRow, out int lastRow)
        {
            firstRow = -1; lastRow = -1;
            string v = RuleInput.NormalizeRangeSyntax(value);
            if (v.Length == 0) return false;
            if (v.StartsWith("前") || v.StartsWith("后"))
            {
                string body = v[1..].Trim();
                if (body.EndsWith("排")) body = body[..^1].Trim();
                if (!RuleInput.TryParseInt(body, out int n) || n <= 0) return false;
                if (totalRows > 0 && n > totalRows) return false;
                if (v.StartsWith("前"))
                {
                    firstRow = 0;
                    lastRow = n - 1;
                }
                else
                {
                    firstRow = totalRows - n;
                    lastRow = totalRows - 1;
                }
                return true;
            }
            if (v.StartsWith("第"))
            {
                string body = v[1..].Trim();
                if (body.EndsWith("排")) body = body[..^1].Trim();
                int dash = body.IndexOf('-');
                if (dash <= 0 || dash >= body.Length - 1) return false;
                if (!RuleInput.TryParseInt(body[..dash], out int a) || a <= 0) return false;
                if (!RuleInput.TryParseInt(body[(dash + 1)..], out int b) || b <= 0) return false;
                if (totalRows > 0 && Math.Max(a, b) > totalRows) return false;
                firstRow = Math.Min(a, b) - 1;
                lastRow = Math.Max(a, b) - 1;
                return true;
            }
            return false;
        }

        /// <summary>检查“按所在区域”选择器格式是否有效（编辑校验与预检共用）。</summary>
        public static bool IsValidAreaSelectorValue(string value)
        {
            return TryParseAreaSelectorRows(value, 0, out _, out _);
        }

        /// <summary>
        /// 结合教室实际总排数校验“按所在区域”选择器；超界时返回 false 并给出预检提示原因。
        /// </summary>
        public static bool ValidateAreaSelector(string value, int totalRows, out string problem)
        {
            problem = null;
            if (!TryParseAreaSelectorRows(value, 0, out _, out _))
            {
                problem = "按所在区域选择器的区域格式无法识别，将匹配不到任何学生";
                return false;
            }
            if (totalRows > 0 && !TryParseAreaSelectorRows(value, totalRows, out _, out _))
            {
                problem = "按所在区域选择器超出教室实际总排数（共 " + totalRows + " 排），将匹配不到任何学生";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 取规则的主数量参数（优先命名参数，缺省为 3）
        /// </summary>
        public int GetMainCount()
        {
            int v = GetParamInt(ParamKeys.N, 0);
            if (v > 0) return v;
            v = GetParamInt(ParamKeys.Count, 0);
            if (v > 0) return v;
            v = GetParamInt(ParamKeys.Distance, 0);
            if (v > 0) return v;
            return 3;
        }

        /// <endregion>

        #region 句子化描述

        /// <summary>
        /// 以“主语 + 动作 + 宾语/运算”的句子形式描述规则
        /// </summary>
        public string GetSentence(List<Student> students)
        {
            RuleTypeInfo info = RuleCatalog.Get(GetDisplayType());
            StringBuilder sb = new();

            // 1. 作用对象（主语）
            string subject = GetSubjectSentence(students);
            if (!string.IsNullOrEmpty(subject))
                sb.Append(subject).Append(" · ");

            // 2. 动作（谓语，始终保持正向）
            string action = info != null ? info.Name
                : !string.IsNullOrEmpty(Name) ? Name
                : RuleCatalog.GetActionName(RuleType) ?? RuleType.ToString();
            sb.Append(action);

            // 3. 方向：正向动作 + 必须满足 / 禁止出现
            if (IsNegativeDirection)
                sb.Append("（禁止出现）");

            // 4. 宾语/参数
            string tail = GetObjectSentence();
            if (!string.IsNullOrEmpty(tail))
                sb.Append(" ").Append(tail);

            return sb.ToString();
        }

        /// <summary>
        /// 主语描述
        /// </summary>
        public string GetSubjectSentence(List<Student> students)
        {
            if (RuleTree.IsCompositeRule(this))
                return "";

            switch (GetEffectiveType())
            {
                case RuleType.VisionPriority:
                case RuleType.HeightSort:
                case RuleType.GenderMix:
                case RuleType.GradeStratification:
                case RuleType.GroupMix:
                    return GetStudentSelectorDesc();
                case RuleType.GroupLeaderRequired:
                    return GetSeatRangeDesc();
                case RuleType.DistanceLessThan:
                case RuleType.DistanceGreaterThan:
                case RuleType.SameRowForbidden:
                case RuleType.SameRowRequired:
                case RuleType.SameColumnForbidden:
                case RuleType.SameColumnRequired:
                case RuleType.LeftRightAdjacent:
                case RuleType.FrontBackAdjacent:
                case RuleType.DeskmatePair:
                case RuleType.DeskmateForbidden:
                case RuleType.NotLeftRightAdjacent:
                    return GetPairSubjectDesc(students);
                case RuleType.Custom:
                    return string.IsNullOrWhiteSpace(StudentSelectorValue)
                        ? ""
                        : GetStudentSelectorDesc();
                default:
                    if (IsPairSubject())
                        return GetPairSubjectDesc(students);
                    return GetStudentSelectorDesc();
            }
        }

        private bool IsPairSubject()
        {
            RuleTypeInfo info = RuleCatalog.Get(GetEffectiveType());
            return info != null && info.Subject == RuleSubjectKind.StudentPair;
        }

        private string GetPairSubjectDesc(List<Student> students)
        {
            if (StudentSelector != StudentSelectorType.Individual && StudentSelector != StudentSelectorType.All)
                return GetStudentSelectorDesc();

            if (StudentIds == null || StudentIds.Count == 0)
                return StudentSelector == StudentSelectorType.All ? "所有学生（两两之间）" : "学生A 与 学生B";

            if (IsMultiRelationType(GetEffectiveType()))
                return string.Format("指定{0}名学生（多人关系）", StudentIds.Count);

            if (StudentIds.Count == 2)
            {
                string a = GetStudentName(students, StudentIds[0]);
                string b = GetStudentName(students, StudentIds[1]);
                return a + " 与 " + b;
            }

            return string.Format("指定{0}名学生（两两之间）", StudentIds.Count);
        }

        public static bool IsMultiRelationType(RuleType type)
        {
            return type == RuleType.MultiSameDesk
                || type == RuleType.MultiTogether
                || type == RuleType.MultiApart;
        }

        /// <summary>
        /// 宾语/运算部分
        /// </summary>
        private string GetObjectSentence()
        {
            int n = GetMainCount();

            // 统一按正向动作描述参数；反向语义由“（禁止出现）”表达。
            return GetDisplayType() switch
            {
                RuleType.DistanceLessThan => "距离 < " + GetParamInt(ParamKeys.Distance, 3) + " 格",
                RuleType.DistanceGreaterThan => "距离 > " + GetParamInt(ParamKeys.Distance, 3) + " 格",
                RuleType.FixedPosition => TargetRow >= 0 && TargetColumn >= 0
                    ? "第" + (TargetRow + 1) + "排第" + (TargetColumn + 1) + "列"
                    : "未指定座位",
                RuleType.MustBeFrontRow => "前" + n + "排",
                RuleType.MustBeBackRow => "后" + n + "排",
                RuleType.VisionPriority => "按视力从差到好、由前排向后排安排",
                RuleType.HeightSort => ChoiceParamIs(ParamKeys.Direction, "降序")
                                        ? "按身高从高到矮、由前排向后排安排"
                                        : "按身高从矮到高、由前排向后排安排",
                RuleType.GenderMix => "同桌异性搭配比例 ≥ " + (int)(GetParamDouble(ParamKeys.Ratio, 0.5) * 100) + "%",
                RuleType.GroupMix => "同组成员平均距离 ≥ " + GetParamInt(ParamKeys.Distance, 3) + " 格",
                RuleType.LeaderPosition => "前" + n + "排，覆盖率 ≥ " + (int)(GetParamDouble(ParamKeys.Ratio, 0.8) * 100) + "%",
                RuleType.DeskmateHeightLimit => "同桌身高差 ≤ " + n + " cm",
                RuleType.DeskmateGradeBalance => "同桌成绩差 ≥ " + n + " 分",
                RuleType.GroupLeaderRequired => "每个实际有成员的小组至少有 " + n + " 名班干部",
                RuleType.GradeStratification => "分" + GetParamInt(ParamKeys.Tiers, 3) + "个成绩层均匀分布",
                RuleType.SameSeatAsPrev or RuleType.SameRowAsPrev or RuleType.SameColumnAsPrev or RuleType.SameAreaAsPrev or RuleType.SameDeskmateAsPrev => "对比前" + HistoryCompareCount + "次（" + (HistoryCompareAll ? "全部" : "任一") + "）",
                RuleType.SameEdgeAsPrev => "对比前" + HistoryCompareCount + "次（" + (HistoryCompareAll ? "全部" : "任一") + "） · " + GetChoiceParam(ParamKeys.Edges, "左右边"),
                RuleType.SameCornerAsPrev => "对比前" + HistoryCompareCount + "次（" + (HistoryCompareAll ? "全部" : "任一") + "） · " + GetChoiceParam(ParamKeys.Corners, "四角"),
                RuleType.MultiSameDesk => "全部坐在同一张桌子（每桌 " + n + " 人以内）",
                RuleType.MultiTogether => "两两距离 ≤ " + GetParamInt(ParamKeys.Distance, 3) + " 格",
                RuleType.MultiApart => "两两距离 ≥ " + GetParamInt(ParamKeys.Distance, 2) + " 格",
                RuleType.NotConsecutiveInSeatRange => GetSeatRangeDesc() + " 连续 ≤ "
                                        + GetParamInt(ParamKeys.Count, 3) + " 次",
                RuleType.NotBackRowConsecutive or RuleType.NotFrontRowConsecutive => "连续 " + n + " 次",
                RuleType.DeskmateRepeatLimit => "最近 " + HistoryCompareCount + " 轮内与同一人同桌 ≤ "
                                        + GetParamInt(ParamKeys.MaxRepeat, 2) + " 次",
                RuleType.FrontBackBalance => "当前轮及最近 " + HistoryCompareCount + " 份快照：前" + n
                                        + "排与后" + n + "排次数差 ≤ " + GetParamInt(ParamKeys.MaxDiff, 1)
                                        + "（范围重叠时两处都计入）",
                RuleType.RowCompensation => "最近 " + HistoryCompareCount + " 轮中，每轮坐后" + n + "排的学生本轮均应比该轮前移",
                RuleType.AvoidOcclusion => "前排比后排高出 ≤ "
                                        + GetParamInt(ParamKeys.MaxHeightGap, 15) + " cm（向后检查 " + n + " 排，"
                                        + GetChoiceParam(ParamKeys.OcclusionMode, "仅正后方") + "）",
                RuleType.MustInSeatRange => GetSeatRangeDesc(),
                RuleType.CompositeAnd => "包含 " + ChildRuleIds.Count + " 条子规则，全部满足",
                RuleType.CompositeOr => "包含 " + ChildRuleIds.Count + " 条子规则，至少 1 条满足",
                RuleType.CompositeXor => "包含 " + ChildRuleIds.Count + " 条子规则，恰好 1 条满足",
                RuleType.CompositeNot => "包含 " + ChildRuleIds.Count + " 条子规则，全部不满足",
                RuleType.Custom => string.IsNullOrWhiteSpace(StudentSelectorValue)
                    ? (Description ?? "")
                    : GetSeatRangeDesc(),
                _ => "",
            };
        }

        /// <summary>
        /// 获取规则的友好描述（句子形式）
        /// </summary>
        public string GetFriendlyDescription(List<Student> students)
        {
            // 旧版“自定义说明”：条件为空时直接显示备注文字。
            if (RuleType == RuleType.Custom && string.IsNullOrWhiteSpace(StudentSelectorValue)
                && !string.IsNullOrEmpty(Description))
                return Description;
            string sentence = GetSentence(students);
            if (RuleTree.IsCompositeRule(this))
                sentence += " [" + RuleTree.OperatorOf(this).ToString() + "]";
            return sentence;
        }

        private string GetStudentName(List<Student> students, string id)
        {
            if (students != null)
            {
                foreach (Student s in students)
                {
                    if (s.Id == id) return s.Name;
                }
            }
            return "未知学生";
        }

        public string GetStudentSelectorDesc()
        {
            switch (StudentSelector)
            {
                case StudentSelectorType.All:
                    return "所有学生";
                case StudentSelectorType.Individual:
                    if (StudentIds != null && StudentIds.Count == 1)
                        return "指定学生";
                    return "指定 " + (StudentIds == null ? 0 : StudentIds.Count) + " 名学生";
                case StudentSelectorType.ByGender:
                    {
                        string v = (StudentSelectorValue ?? "").Trim();
                        if (v == "Male" || v == "男" || v == "男生") return "男生";
                        if (v == "Female" || v == "女" || v == "女生") return "女生";
                        if (v == "Other" || v == "其他") return "其他性别学生";
                        return "指定性别学生";
                    }
                case StudentSelectorType.ByGroup:
                    {
                        string g = StudentSelectorValue ?? "";
                        if (g.Length == 0) return "指定小组成员";
                        return g + "学生";
                    }
                case StudentSelectorType.ByLeader:
                    return (StudentSelectorValue == "False" || StudentSelectorValue == "否" || StudentSelectorValue == "非班干部")
                        ? "非班干部" : "班干部";
                case StudentSelectorType.ByNotLeader:
                    return "非班干部";
                case StudentSelectorType.ByVisionRange:
                    return "视力 " + (StudentSelectorValue ?? "") + " 的学生";
                case StudentSelectorType.ByGradeRange:
                    return "成绩 " + (StudentSelectorValue ?? "") + " 分的学生";
                case StudentSelectorType.ByHeightRange:
                    return "身高 " + (StudentSelectorValue ?? "") + "cm 的学生";
                case StudentSelectorType.ByCustom:
                    return "符合 " + (StudentSelectorValue ?? "") + " 的学生";
                case StudentSelectorType.ByArea:
                    return "当前坐在 " + (StudentSelectorValue ?? "前2排") + " 的学生";
                case StudentSelectorType.AllExcept:
                    return "所有学生（排除 " + (StudentIds == null ? 0 : StudentIds.Count) + " 人）";
                default:
                    return "学生";
            }
        }

        /// <summary>
        /// 获取座位范围的友好描述
        /// </summary>
        public string GetSeatRangeDesc()
        {
            string v = SeatRangeValue ?? "";
            switch (SeatRange)
            {
                case SeatRangeType.SingleSeat:
                    {
                        string[] rc = v.Split(',');
                        if (rc.Length == 2) return "第" + rc[0].Trim() + "排第" + rc[1].Trim() + "列";
                        return "单个座位";
                    }
                case SeatRangeType.SingleRow:
                    return "第" + v + "排";
                case SeatRangeType.RowList:
                    return "第 " + v + " 排";
                case SeatRangeType.SingleColumn:
                    return "第" + v + "列";
                case SeatRangeType.ColumnList:
                    return "第 " + v + " 列";
                case SeatRangeType.FrontRows:
                    return "前" + v + "排";
                case SeatRangeType.BackRows:
                    return "后" + v + "排";
                case SeatRangeType.LeftColumns:
                    return "左" + v + "列";
                case SeatRangeType.RightColumns:
                    return "右" + v + "列";
                case SeatRangeType.OddRows:
                    return "奇数排";
                case SeatRangeType.EvenRows:
                    return "偶数排";
                case SeatRangeType.OddColumns:
                    return "奇数列";
                case SeatRangeType.EvenColumns:
                    return "偶数列";
                case SeatRangeType.AreaRange:
                    return "区域 " + v;
                default:
                    return "某范围";
            }
        }

        #endregion

        public override string ToString()
        {
            return Name ?? RuleType.ToString();
        }
    }
}
