using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>内置规则场景预设。</summary>
    public class RulePreset
    {
        public string Name { get; set; }
        public string Description { get; set; }
        public List<SeatingRule> Rules { get; set; }
    }

    public static class RulePresets
    {
        public static List<RulePreset> All()
        {
            List<RulePreset> list = [];

            RulePreset fairness = new RulePreset();
            fairness.Name = "公平轮换";
            fairness.Description = "每轮轮换座位与同桌，前后排次数保持均衡（软约束，可调高优先级）。";
            fairness.Rules = [];
            SeatingRule noSeat = Make(RuleType.SameSeatAsPrev, "与上轮同座位", RulePriority.High);
            noSeat.Polarity = RulePolarity.Negative;
            noSeat.HistoryCompareCount = 3;
            noSeat.SetParam(SeatingRule.ParamKeys.Count, 3);
            fairness.Rules.Add(noSeat);
            SeatingRule noDesk = Make(RuleType.SameDeskmateAsPrev, "与上轮同同桌", RulePriority.Medium);
            noDesk.Polarity = RulePolarity.Negative;
            noDesk.HistoryCompareCount = 2;
            noDesk.SetParam(SeatingRule.ParamKeys.Count, 2);
            fairness.Rules.Add(noDesk);
            SeatingRule deskLimit = Make(RuleType.DeskmateRepeatLimit, "同桌重复次数上限", RulePriority.Medium);
            deskLimit.SetParam(SeatingRule.ParamKeys.Count, 3);
            deskLimit.HistoryCompareCount = 3;
            deskLimit.SetParam(SeatingRule.ParamKeys.MaxRepeat, 2);
            fairness.Rules.Add(deskLimit);
            SeatingRule balance = Make(RuleType.FrontBackBalance, "前后排次数均衡", RulePriority.Medium);
            balance.SetParam(SeatingRule.ParamKeys.N, 1);
            balance.SetParam(SeatingRule.ParamKeys.MaxDiff, 1);
            balance.SetParam(SeatingRule.ParamKeys.Count, 5);
            balance.HistoryCompareCount = 5;
            fairness.Rules.Add(balance);
            list.Add(fairness);

            RulePreset areaRotation = new RulePreset();
            areaRotation.Name = "区域轮换";
            areaRotation.Description = "避免学生连续多轮待在同一区域或同一边，上轮坐后排的学生本轮前移。";
            areaRotation.Rules = [];
            SeatingRule noArea = Make(RuleType.SameAreaAsPrev, "不坐上次同一区域", RulePriority.Medium);
            noArea.Polarity = RulePolarity.Negative;
            noArea.SetParam(SeatingRule.ParamKeys.Count, 2);
            noArea.HistoryCompareCount = 2;
            noArea.SetParam(SeatingRule.ParamKeys.Distance, 3);
            areaRotation.Rules.Add(noArea);
            SeatingRule noEdge = Make(RuleType.SameEdgeAsPrev, "不连续坐边", RulePriority.Medium);
            noEdge.Polarity = RulePolarity.Negative;
            noEdge.SetParam(SeatingRule.ParamKeys.Count, 2);
            noEdge.HistoryCompareCount = 2;
            noEdge.SetParam(SeatingRule.ParamKeys.Edges, "四条边");
            areaRotation.Rules.Add(noEdge);
            SeatingRule rowCompensation = Make(RuleType.RowCompensation, "后排补偿前移", RulePriority.Medium);
            rowCompensation.SetParam(SeatingRule.ParamKeys.Count, 3);
            rowCompensation.HistoryCompareCount = 3;
            rowCompensation.SetParam(SeatingRule.ParamKeys.N, 1);
            areaRotation.Rules.Add(rowCompensation);
            list.Add(areaRotation);

            RulePreset vision = new RulePreset();
            vision.Name = "视力保护";
            vision.Description = "视力较弱的学生优先安排前排。";
            vision.Rules = [];
            SeatingRule visionPriority = Make(RuleType.VisionPriority, "视力优先前排", RulePriority.High);
            vision.Rules.Add(visionPriority);
            SeatingRule visionFront = Make(RuleType.MustInSeatRange, "视力较弱坐前两排", RulePriority.High);
            visionFront.StudentSelector = StudentSelectorType.ByVisionRange;
            visionFront.StudentSelectorValue = "3.0-4.7";
            visionFront.SeatRange = SeatRangeType.FrontRows;
            visionFront.SeatRangeValue = "2";
            vision.Rules.Add(visionFront);
            SeatingRule noBlock = Make(RuleType.AvoidOcclusion, "前排不挡后排", RulePriority.Medium);
            noBlock.SetParam(SeatingRule.ParamKeys.MaxHeightGap, 15);
            noBlock.SetParam(SeatingRule.ParamKeys.N, 1);
            noBlock.SetParam(SeatingRule.ParamKeys.OcclusionMode, "仅正后方");
            vision.Rules.Add(noBlock);
            list.Add(vision);

            RulePreset mix = new RulePreset();
            mix.Name = "同桌均衡";
            mix.Description = "同桌成绩互补、性别与小组适度分散。";
            mix.Rules = [];
            SeatingRule grade = Make(RuleType.DeskmateGradeBalance, "同桌成绩互补", RulePriority.Medium);
            mix.Rules.Add(grade);
            mix.Rules.Add(Make(RuleType.GenderMix, "性别分散", RulePriority.Low));
            mix.Rules.Add(Make(RuleType.GroupMix, "小组分散", RulePriority.Low));
            list.Add(mix);

            RulePreset discipline = new RulePreset();
            discipline.Name = "纪律优先";
            discipline.Description = "控制学生连续坐后排的次数，并引导班干部优先坐在前排。";
            discipline.Rules = [];
            SeatingRule noBack = Make(RuleType.NotConsecutiveInSeatRange, "连续后排次数上限", RulePriority.High);
            noBack.SeatRange = SeatRangeType.BackRows;
            noBack.SeatRangeValue = "1";
            noBack.SetParam(SeatingRule.ParamKeys.Count, 2);
            discipline.Rules.Add(noBack);
            SeatingRule leaderFront = Make(RuleType.LeaderPosition, "班干部靠前", RulePriority.Medium);
            leaderFront.SetParam(SeatingRule.ParamKeys.N, 3);
            discipline.Rules.Add(leaderFront);
            list.Add(discipline);

            return list;
        }

        private static SeatingRule Make(RuleType type, string name, RulePriority priority)
        {
            SeatingRule rule = new();
            rule.RuleType = type;
            rule.Name = name;
            rule.Priority = priority;
            rule.StudentSelector = StudentSelectorType.All;
            rule.ApplyCatalogDefaults();
            return rule;
        }
    }
}
