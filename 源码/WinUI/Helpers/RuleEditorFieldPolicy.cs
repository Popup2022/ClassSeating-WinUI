using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 规则编辑器字段策略：把“切换动作/参数控件/座位范围时哪些值该保留、哪些该重置”
    /// 从页面代码里抽出来，供规则页与回归用例共用同一口径。
    /// 本类只做保留与提示判断，不参与规则评价，也不改变任何评分语义、优先级或容差。
    /// </summary>
    public static class RuleEditorFieldPolicy
    {
        /// <summary>
        /// 动作下拉是否真的换了动作：分类筛选重填列表会让选中项先清成“无”、再落到新列表第一项，
        /// 落回的还是原动作时不能算用户切换动作，否则会把未应用的草稿清成默认参数，
        /// 还会误标“已切换类型”，让旧文件里的未知规则类型标记被静默抹掉。
        /// </summary>
        public static bool ResetsEditorForTypeSwitch(RuleType? previous, RuleType? next)
        {
            if (!next.HasValue) return false;
            return !previous.HasValue || previous.Value != next.Value;
        }

        /// <summary>学生名单为空时的说明；名单可用时返回空串（由调用方照常渲染勾选列表）。</summary>
        public static string RosterEmptyHint(ClassGroup group, bool exclude)
        {
            if (group == null) return "当前没有打开班级，无法列出学生名单；请先新建或打开班级。";
            if (group.Students == null || group.Students.Count == 0)
            {
                return "班级名单里还没有学生，请先在学生页导入名单，再勾选"
                    + (exclude ? "需要排除的学生。" : "参与本规则的学生。");
            }
            return "";
        }

        /// <summary>按小组选择的取值说明：无班级、无学生或全班都没填小组时给出提示。</summary>
        public static string GroupOptionsHint(ClassGroup group, IReadOnlyList<string> options)
        {
            if (group == null) return "当前没有打开班级，无法列出小组；请先新建或打开班级。";
            if (group.Students == null || group.Students.Count == 0)
                return "班级名单里还没有学生，暂无可选小组。";
            bool onlyBlank = true;
            if (options != null)
            {
                foreach (string option in options)
                {
                    if (!string.IsNullOrEmpty(option)) { onlyBlank = false; break; }
                }
            }
            if (onlyBlank) return "班级里还没有学生填写小组，请先在学生页补充小组后再按小组选择。";
            return "";
        }

        /// <summary>
        /// 作用对象为“所有学生”时是否沿用旧文件里的显式名单。
        /// 界面上“所有学生”没有名单控件，用户无从修改；若此时清空名单，
        /// 旧版“所有学生 + 显式名单”的固定座位/成对规则会被悄悄改成对全班生效。
        /// 只有“编辑器仍然选着所有学生、原规则也确实是所有学生带名单”才保留。
        /// </summary>
        public static bool KeepsLegacyRoster(SeatingRule editing, StudentSelectorType selector)
        {
            if (editing == null || selector != StudentSelectorType.All) return false;
            if (editing.StudentSelector != StudentSelectorType.All) return false;
            return editing.StudentIds != null && editing.StudentIds.Count > 0;
        }

        /// <summary>旧版全员名单的界面说明；没有需要说明的名单时返回空串。</summary>
        public static string LegacyRosterHint(int studentIdCount)
        {
            if (studentIdCount <= 0) return "";
            return "该规则沿用旧文件里的 " + studentIdCount
                + " 名学生名单，界面上不可编辑；如需改为全班生效，请先把作用对象换成其他选项再换回“所有学生”。";
        }

        /// <summary>
        /// 数值参数控件的取值范围：目录范围之外还要能显示旧文件里的越界值。
        /// 直接按目录最小/最大值约束控件会让越界值在打开规则时被静默改写，
        /// 因此把可显示范围放宽到实际取值，并由参数校验在保存时提示修正。
        /// </summary>
        public static void NumberBounds(double min, double max, double value,
            out double minimum, out double maximum, out bool outOfRange)
        {
            double specMax = max <= min ? min + 1000 : max;
            minimum = min;
            maximum = specMax;
            outOfRange = false;
            if (!double.IsFinite(value)) return;
            if (max > min && (value < min || value > max))
            {
                outOfRange = true;
                minimum = Math.Min(min, value);
                maximum = Math.Max(max, value);
                return;
            }
            if (value < min) minimum = value;
            else if (value > specMax) maximum = value;
        }

        /// <summary>越界数值的界面提示；在范围内返回空串。</summary>
        public static string NumberOutOfRangeHint(bool outOfRange, double value, double min, double max)
        {
            if (!outOfRange) return "";
            return "当前值 " + value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                + " 超出该参数允许范围（" + min.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                + "–" + max.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)
                + "），保存前请修正。";
        }

        /// <summary>
        /// 枚举参数下拉选项：目录外的旧取值补到列表末尾，保证打开旧规则时看到的仍是原值，
        /// 而不是静默落到第一个选项。
        /// </summary>
        public static List<string> EnumOptions(IReadOnlyList<string> options, string seedValue)
        {
            List<string> items = [];
            if (options != null)
            {
                for (int i = 0; i < options.Count; i++)
                {
                    string option = options[i] ?? "";
                    if (items.IndexOf(option) < 0) items.Add(option);
                }
            }
            string seed = seedValue == null ? "" : seedValue.Trim();
            if (seed.Length > 0 && IndexOfEnumOption(items, seed) < 0) items.Add(seed);
            return items;
        }

        /// <summary>
        /// 枚举取值在选项列表中的位置：先按原样匹配，再按参数校验同一口径（忽略大小写）匹配；
        /// 都找不到时返回 -1，由调用方决定补进列表。
        /// </summary>
        public static int IndexOfEnumOption(IReadOnlyList<string> options, string seedValue)
        {
            if (options == null || options.Count == 0) return -1;
            string seed = seedValue == null ? "" : seedValue.Trim();
            if (seed.Length == 0) return 0;
            for (int i = 0; i < options.Count; i++)
                if (string.Equals(options[i] ?? "", seed, StringComparison.Ordinal)) return i;
            for (int i = 0; i < options.Count; i++)
                if (string.Equals(options[i] ?? "", seed, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        /// <summary>
        /// 切换座位范围类型时是否保留已填取值：奇偶排/列不需要取值，格式各异的类型
        /// 也沿用各自的校验口径；只有新类型仍能接受当前文本时才保留，否则回到示例默认值。
        /// </summary>
        public static bool KeepsSeatRangeValue(SeatRangeType type, string current, int totalRows, int totalCols)
        {
            if (RuleInput.IsSeatRangeOptional(type)) return false;
            string text = current == null ? "" : current.Trim();
            if (text.Length == 0) return false;
            return RuleInput.ValidateSeatRange(type, text, totalRows, totalCols, out _);
        }

        /// <summary>
        /// 性别选择器选项：旧文件里无法识别的取值补到列表末尾，
        /// 避免打开规则时静默落到第一个选项（男）并在保存时改掉原值。
        /// </summary>
        public static List<string> GenderOptions(string seedValue)
        {
            List<string> items = [];
            items.Add("男");
            items.Add("女");
            items.Add("其他");
            string seed = (seedValue ?? "").Trim();
            if (seed.Length > 0 && KnownGenderIndex(seed) < 0) items.Add(seed);
            return items;
        }

        /// <summary>性别取值在选项列表中的位置；无法识别的取值对应被补进列表的那一项。</summary>
        public static int IndexOfGenderOption(IReadOnlyList<string> options, string seedValue)
        {
            if (options == null || options.Count == 0) return -1;
            string seed = (seedValue ?? "").Trim();
            if (seed.Length == 0) return 0;
            int known = KnownGenderIndex(seed);
            if (known >= 0 && known < options.Count) return known;
            for (int i = 3; i < options.Count; i++)
                if (string.Equals(options[i] ?? "", seed, StringComparison.Ordinal)) return i;
            return 0;
        }

        private static int KnownGenderIndex(string seed)
        {
            if (seed == "Male" || seed == "男" || seed == "男生") return 0;
            if (seed == "Female" || seed == "女" || seed == "女生") return 1;
            if (seed == "Other" || seed == "其他") return 2;
            return -1;
        }

        /// <summary>
        /// 名单里存在已删除学生时的保存提示。“所有学生”界面上没有名单控件，
        /// 必须给出可照做的下一步（改用手动指定学生重新勾选），不能只说“重新选择学生”。
        /// </summary>
        public static string MissingRosterHint(StudentSelectorType selector, int missingCount)
        {
            if (missingCount <= 0) return "";
            if (selector != StudentSelectorType.All)
                return "名单中包含当前班级已不存在的学生，请重新选择学生。";
            return "该规则沿用旧文件里的显式名单，其中 " + missingCount
                + " 名学生在当前班级已不存在，规则会按未满足处理。请把作用对象改为“手动指定学生”重新勾选名单，或删除该规则后重建。";
        }

        /// <summary>
        /// 编辑器保存时的规则名：留空按动作名兜底。新建规则还要避开已被占用的名称
        /// （按列表显示名口径，未命名规则的兜底动作名同样算占用）；
        /// 编辑已有规则不改名，名称不参与规则语义判重。
        /// </summary>
        public static string ResolveDraftName(string typedName, string fallbackName,
            IEnumerable<SeatingRule> existingRules, bool isNewRule)
        {
            string name = (typedName ?? "").Trim();
            if (name.Length == 0) name = fallbackName ?? "";
            if (!isNewRule || name.Length == 0) return name;
            string baseName = name;
            int suffix = 2;
            while (NameTaken(existingRules, name))
            {
                name = baseName + " " + suffix;
                suffix++;
                if (suffix > 200) return baseName + " " + suffix;
            }
            return name;
        }

        /// <summary>
        /// 复制规则的名称：沿用“X 副本”，重复复制时补序号，避免列表里出现两条同名规则。
        /// </summary>
        public static string NextCopyName(string sourceDisplayName, IEnumerable<SeatingRule> existingRules)
        {
            string baseName = (sourceDisplayName ?? "").Trim();
            if (baseName.Length == 0) return "副本";
            string name = baseName + " 副本";
            int suffix = 2;
            while (NameTaken(existingRules, name))
            {
                name = baseName + " 副本 " + suffix;
                suffix++;
                if (suffix > 200) return name;
            }
            return name;
        }

        private static bool NameTaken(IEnumerable<SeatingRule> rules, string name)
        {
            if (rules == null) return false;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null) continue;
                if (string.Equals(rule.Name ?? "", name, StringComparison.Ordinal)) return true;
                if (string.IsNullOrEmpty(rule.Name)
                    && string.Equals(RuleTree.DisplayName(rule), name, StringComparison.Ordinal)) return true;
            }
            return false;
        }
    }
}
