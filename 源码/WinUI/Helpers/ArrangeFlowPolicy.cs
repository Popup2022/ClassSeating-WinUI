using System;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 排座发起与进行中的同一口径（纯函数，不触碰任何控件）：能不能开始排座、不能开始时怎么说、
    /// 排座中的取消指引，以及前置检查对话框里关于“停用座位”的补充指引。
    /// 目标是消除三类不一致：按钮灰着却不知道为什么、快捷键与按钮说的是两句话、
    /// 座位不够时只让人改排数列数（其实启用停用座位就够）。
    /// 本类只生成判定与文案，不改求解参数、评分口径、停止原因定义与基准场景。
    /// </summary>
    public static class ArrangeFlowPolicy
    {
        /// <summary>演示模式守卫里排座的主语，与顶部按钮、F5、帮助里的叫法一致（第 61 轮起取值来自 ClassActions 动作名表）。</summary>
        public static string PresentationSubject => ClassActions.Name(ClassAction.Arrange);

        /// <summary>排座进行中的取消指引：状态栏提示、按钮置灰原因与快捷键拦截语共用同一句。</summary>
        public const string CancelHint = "正在排座，可按 Esc 或点击状态栏“取消排座”中止";

        /// <summary>
        /// 能否发起排座：与“文档可编辑”口径同源（要有班级、不在排座中、不在演示模式）。
        /// 名单为空或座位不够属于“发起后要说清下一步”的前置检查，不在这里提前灰掉按钮，
        /// 否则用户点不到任何入口，也就看不到该去哪一步补救。
        /// </summary>
        public static bool CanStartArrange(bool hasClass, bool isArranging, bool isPresentationMode)
        {
            return InteractionPolicy.CanEditDocument(hasClass, isArranging, isPresentationMode);
        }

        /// <summary>
        /// 不能发起排座的原因（可以发起时返回空串）。排座中单独成句：此刻真正能做的动作是取消，
        /// 而不是“等一会儿再点”，沿用只读说明会让人以为只能干等。
        /// </summary>
        public static string StartBlockedNote(bool hasClass, bool isArranging, bool isPresentationMode)
        {
            if (CanStartArrange(hasClass, isArranging, isPresentationMode)) return "";
            if (hasClass && isArranging && !isPresentationMode) return CancelHint;
            return ShortcutConsistency.ReadOnlyNote(hasClass, isArranging, isPresentationMode, false,
                PresentationSubject);
        }

        /// <summary>自动排座按钮的悬停文案：保留控件原有说明，置灰时把与快捷键相同的原因接在后面。</summary>
        public static string ArrangeTooltip(string baseTip, bool hasClass, bool isArranging,
            bool isPresentationMode)
        {
            return ShortcutConsistency.ButtonTooltip(baseTip ?? "",
                StartBlockedNote(hasClass, isArranging, isPresentationMode));
        }

        /// <summary>
        /// “教室里没有可用座位”的下一步指引：布局里存在停用座位时先说清停用数量与启用方式，
        /// 否则只能改排数、列数，用户会以为必须重建整个布局。
        /// </summary>
        public static string NoSeatGuidance(int disabledSeats)
        {
            if (disabledSeats > 0)
            {
                return "当前布局里有 " + disabledSeats
                    + " 个已停用的座位，可在『教室布局』里右键该座位选择“启用座位”；也可以增加排数或每排列数。";
            }
            return "请先在『教室布局』里设置排数、每排列数，并确保至少有一个启用的座位。";
        }

        /// <summary>
        /// “学生数量超过可用座位”的下一步指引：除增加布局与减少人数外，还要说明启用停用座位能补上几个、
        /// 全部启用还差几个，避免用户反复启用仍凑不够。
        /// </summary>
        public static string OverCapacityGuidance(int studentCount, int activeSeats, int disabledSeats)
        {
            string baseGuidance = "请在『教室布局』里增加排数或每排列数，或减少学生人数后再排座。";
            int shortage = studentCount - activeSeats;
            if (disabledSeats <= 0 || shortage <= 0) return baseGuidance;
            if (disabledSeats >= shortage)
            {
                return baseGuidance + "\n\n布局里另有 " + disabledSeats + " 个已停用的座位，启用其中 "
                    + shortage + " 个就能容纳全部学生（在『教室布局』里右键该座位选择“启用座位”）。";
            }
            return baseGuidance + "\n\n布局里另有 " + disabledSeats
                + " 个已停用的座位，全部启用仍差 " + (shortage - disabledSeats) + " 个座位。";
        }
    }
}
