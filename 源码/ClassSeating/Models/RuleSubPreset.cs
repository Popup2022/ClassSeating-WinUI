using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>
    /// 规则子预设：挂在通用规则动作下的常用特例（如“座位范围连续次数上限”下的
    /// 最后一排/第一排/不连续坐角）。子预设只提供参数映射与编辑器快捷入口，
    /// 不改变规则评价逻辑，也不替代旧规则类型；旧 .seat 仍按原类型/参数读取。
    /// </summary>
    public sealed class RuleSubPreset
    {
        public string Id { get; }
        public RuleType ParentType { get; }
        public RuleType TargetType { get; }
        public string Name { get; }
        public string Description { get; }
        public RulePolarity Polarity { get; }
        public SeatRangeType? SeatRange { get; }
        public string SeatRangeValue { get; }
        public IReadOnlyDictionary<string, string> Parameters { get; }

        public RuleSubPreset(string id, RuleType parentType, RuleType targetType, string name,
            string description, RulePolarity polarity = RulePolarity.Positive,
            SeatRangeType? seatRange = null, string seatRangeValue = "",
            Dictionary<string, string> parameters = null)
        {
            Id = id ?? "";
            ParentType = parentType;
            TargetType = targetType;
            Name = name ?? "";
            Description = description ?? "";
            Polarity = polarity;
            SeatRange = seatRange;
            SeatRangeValue = seatRangeValue ?? "";
            Parameters = parameters == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : new Dictionary<string, string>(parameters, StringComparer.Ordinal);
        }

        public bool ChangesRuleType => TargetType != ParentType;

        /// <summary>
        /// 创建一个带本预设参数的新规则（名称、默认优先级、作用对象与目录默认值由规则模型补齐）。
        /// </summary>
        public SeatingRule CreateRule(RulePriority priority = RulePriority.Medium)
        {
            SeatingRule rule = new(TargetType, Name)
            {
                Priority = priority,
                Polarity = Polarity
            };
            Apply(rule);
            return rule;
        }

        /// <summary>
        /// 把预设映射写入规则/编辑器草稿：切换目标动作、方向、座位范围与预设参数；
        /// 保留调用方原有 Id、名称、优先级、作用对象与目录外旧参数。
        /// </summary>
        public void Apply(SeatingRule rule)
        {
            if (rule == null) return;
            rule.RuleType = TargetType;
            rule.Polarity = Polarity;
            if (SeatRange.HasValue)
            {
                rule.SeatRange = SeatRange.Value;
                rule.SeatRangeValue = SeatRangeValue;
            }
            rule.ApplyCatalogDefaults();
            foreach (KeyValuePair<string, string> kv in Parameters)
                rule.SetParam(kv.Key, kv.Value);
        }
    }

    /// <summary>
    /// 内置规则子预设目录：只为通用规则提供行为等价的常见特例映射；
    /// 所有目标类型必须仍是规则目录中的正向可选动作，避免重新引入隐藏的重复规则。
    /// </summary>
    public static class RuleSubPresetCatalog
    {
        private static readonly List<RuleSubPreset> _all = Build();

        public static IReadOnlyList<RuleSubPreset> All => _all;

        public static List<RuleSubPreset> ForType(RuleType parentType)
        {
            List<RuleSubPreset> result = [];
            foreach (RuleSubPreset preset in _all)
                if (preset.ParentType == parentType) result.Add(preset);
            return result;
        }

        public static RuleSubPreset Find(string id)
        {
            foreach (RuleSubPreset preset in _all)
                if (preset.Id == id) return preset;
            return null;
        }

        private static List<RuleSubPreset> Build()
        {
            List<RuleSubPreset> list = [];

            // “坐在座位范围”是通用动作：旧版“坐在前N排/后N排”与“不能坐在前N排/后N排”
            // 完全等价于前N排/后N排范围（后者选方向“禁止出现”即 NotInSeatRange），
            // 收拢为子预设；旧 .seat 加载时也由 RuleDefaults 折叠为同一形态。
            list.Add(new RuleSubPreset(
                "front-rows",
                RuleType.MustInSeatRange,
                RuleType.MustInSeatRange,
                "坐在前N排",
                "坐在最靠近讲台的前 N 排（默认前 2 排）；方向选“禁止出现”即不能坐在前 N 排。",
                seatRange: SeatRangeType.FrontRows,
                seatRangeValue: "2"));

            list.Add(new RuleSubPreset(
                "back-rows",
                RuleType.MustInSeatRange,
                RuleType.MustInSeatRange,
                "坐在后N排",
                "坐在教室后 N 排（默认后 2 排）；方向选“禁止出现”即不能坐在后 N 排。",
                seatRange: SeatRangeType.BackRows,
                seatRangeValue: "2"));

            list.Add(new RuleSubPreset(
                "not-front-rows",
                RuleType.MustInSeatRange,
                RuleType.MustInSeatRange,
                "不能坐在前N排",
                "不能待在最靠近讲台的前 N 排（默认前 2 排，等价于“坐在前N排”+ 禁止出现）。",
                polarity: RulePolarity.Negative,
                seatRange: SeatRangeType.FrontRows,
                seatRangeValue: "2"));

            list.Add(new RuleSubPreset(
                "not-back-rows",
                RuleType.MustInSeatRange,
                RuleType.MustInSeatRange,
                "不能坐在后N排",
                "不能待在教室后 N 排（默认后 2 排，等价于“坐在后N排”+ 禁止出现）。",
                polarity: RulePolarity.Negative,
                seatRange: SeatRangeType.BackRows,
                seatRangeValue: "2"));

            // “座位范围连续次数上限”是通用动作：后排/前排/列范围由座位范围参数决定，
            // 历史边角（不连续坐边/不连续坐角）作为常用特例收拢为子预设。
            list.Add(new RuleSubPreset(
                "continuous-back-1",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.NotConsecutiveInSeatRange,
                "连续后排次数上限",
                "连续坐在最后一排不超过 2 次（座位范围：后1排）。",
                seatRange: SeatRangeType.BackRows,
                seatRangeValue: "1",
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2"
                }));

            list.Add(new RuleSubPreset(
                "continuous-front-1",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.NotConsecutiveInSeatRange,
                "连续前排次数上限",
                "连续坐在第一排不超过 2 次（座位范围：前1排）。",
                seatRange: SeatRangeType.FrontRows,
                seatRangeValue: "1",
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2"
                }));

            list.Add(new RuleSubPreset(
                "continuous-back-2",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.NotConsecutiveInSeatRange,
                "连续最后两排上限",
                "连续坐在最后两排不超过 2 次（座位范围：后2排）。",
                seatRange: SeatRangeType.BackRows,
                seatRangeValue: "2",
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2"
                }));

            list.Add(new RuleSubPreset(
                "continuous-left-column",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.NotConsecutiveInSeatRange,
                "连续最左列上限",
                "连续坐在最左一列不超过 2 次（座位范围：左1列）。",
                seatRange: SeatRangeType.LeftColumns,
                seatRangeValue: "1",
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2"
                }));

            list.Add(new RuleSubPreset(
                "continuous-right-column",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.NotConsecutiveInSeatRange,
                "连续最右列上限",
                "连续坐在最右一列不超过 2 次（座位范围：右1列）。",
                seatRange: SeatRangeType.RightColumns,
                seatRangeValue: "1",
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2"
                }));

            // 旧动作“与上次同处边/角（禁止出现）”保留兼容评价，同时作为“座位范围连续”
            // 的常用子预设暴露；规范存储为正向动作 + 禁止出现（Negative），与旧别名等价。
            list.Add(new RuleSubPreset(
                "continuous-edges",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.SameEdgeAsPrev,
                "不连续坐边（四条边）",
                "作为座位范围连续的子预设：最近 2 次不重复坐在四条边上（历史边角规则）。",
                polarity: RulePolarity.Negative,
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2",
                    [SeatingRule.ParamKeys.Edges] = "四条边",
                    [SeatingRule.ParamKeys.All] = "True"
                }));

            list.Add(new RuleSubPreset(
                "continuous-corners",
                RuleType.NotConsecutiveInSeatRange,
                RuleType.SameCornerAsPrev,
                "不连续坐角（四角）",
                "即常说的“连续坐角”：作为座位范围连续的子预设，最近 2 次不重复坐在四角（历史边角规则）。",
                polarity: RulePolarity.Negative,
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Count] = "2",
                    [SeatingRule.ParamKeys.Corners] = "四角",
                    [SeatingRule.ParamKeys.All] = "True"
                }));

            // 距离类统一为“正向动作（小于/大于）+ 禁止出现”表达“至少/至多”反向别名；
            // 旧 .seat 的 DistanceAtLeast/DistanceAtMost 由 RuleDefaults 统一规范化。
            list.Add(new RuleSubPreset(
                "distance-at-least",
                RuleType.DistanceLessThan,
                RuleType.DistanceLessThan,
                "两人距离至少N",
                "两人座位距离大于等于 N（即“两人距离小于N”方向选“禁止出现”）。",
                polarity: RulePolarity.Negative,
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Distance] = "2"
                }));

            list.Add(new RuleSubPreset(
                "distance-at-most",
                RuleType.DistanceGreaterThan,
                RuleType.DistanceGreaterThan,
                "两人距离至多N",
                "两人座位距离小于等于 N（即“两人距离大于N”方向选“禁止出现”）。",
                polarity: RulePolarity.Negative,
                parameters: new Dictionary<string, string>
                {
                    [SeatingRule.ParamKeys.Distance] = "2"
                }));

            return list;
        }
    }
}
