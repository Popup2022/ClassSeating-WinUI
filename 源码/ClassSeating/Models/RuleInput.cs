using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace ClassSeating.Models
{
    /// <summary>规则输入校验问题类型（编辑、预检、诊断共用同一口径）。</summary>
    public enum RuleInputIssueKind
    {
        None = 0,
        SelectorGroupEmpty,
        SelectorGroupNotFound,
        SelectorAreaFormat,
        SelectorAreaOutOfRows,
        SelectorVisionFormat,
        SelectorGradeFormat,
        SelectorGradeOutOfRange,
        SelectorHeightFormat,
        SelectorHeightNonPositive,
        SelectorLeaderInvalid,
        SelectorGenderInvalid,
        SelectorCustomInvalid,
        SeatRangeEmpty,
        SeatRangeFormat,
        SeatRangeOutOfRows,
        SeatRangeOutOfColumns,
        SeatRangeOutOfBounds
    }

    /// <summary>
    /// 规则选择器与座位范围输入的纯函数解析/校验：
    /// 统一全角标点、空格、逆序范围等口径，供编辑页、预检与诊断共用，避免各路径各自解析。
    /// </summary>
    public static class RuleInput
    {
        /// <summary>
        /// 规范化用户输入中的全角字符、全角空格与常见破折号；保留其余字符，仅去除首尾空白。
        /// </summary>
        public static string NormalizeSyntax(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            bool needsMap = false;
            for (int i = 0; i < text.Length; i++)
            {
                char candidate = text[i];
                if ((candidate >= '\uFF01' && candidate <= '\uFF5E') || candidate == '\u3000'
                    || candidate == '\u2010' || candidate == '\u2011' || candidate == '\u2012'
                    || candidate == '\u2013' || candidate == '\u2014' || candidate == '\u2015'
                    || candidate == '\u2212' || candidate == '\uFE63' || candidate == '\u301C'
                    || candidate == '\uFF0D')
                {
                    needsMap = true;
                    break;
                }
            }
            if (!needsMap)
            {
                if (!char.IsWhiteSpace(text[0]) && !char.IsWhiteSpace(text[text.Length - 1]))
                    return text;
                return text.Trim();
            }
            StringBuilder sb = new StringBuilder(text.Length);
            foreach (char raw in text)
            {
                char ch = raw;
                if (ch >= '\uFF01' && ch <= '\uFF5E') ch = (char)(ch - 0xFEE0);
                else if (ch == '\u3000') ch = ' ';
                if (ch == '\u2010' || ch == '\u2011' || ch == '\u2012' || ch == '\u2013'
                    || ch == '\u2014' || ch == '\u2015' || ch == '\u2212' || ch == '\uFE63'
                    || ch == '\u301C' || ch == '\uFF0D')
                    ch = '-';
                sb.Append(ch);
            }
            return sb.ToString().Trim();
        }

        /// <summary>在语法规范化基础上把波浪号也视作范围分隔符。</summary>
        public static string NormalizeRangeSyntax(string text)
        {
            string normalized = NormalizeSyntax(text);
            return normalized.IndexOf('~') >= 0 ? normalized.Replace('~', '-') : normalized;
        }

        public static bool TryParseInt(string text, out int value)
        {
            value = 0;
            string normalized = NormalizeSyntax(text);
            if (normalized.Length == 0) return false;
            return int.TryParse(normalized, out value);
        }

        /// <summary>解析 "150-175" / "160" 形式的整数范围，支持倒序、全角与首尾空白。</summary>
        public static bool TryParseIntRange(string text, out int min, out int max)
        {
            min = 0;
            max = 0;
            string normalized = NormalizeRangeSyntax(text);
            if (normalized.Length == 0) return false;
            string[] parts = normalized.Split('-');
            if (parts.Length == 1)
            {
                if (!TryParseInt(parts[0], out int v)) return false;
                min = v;
                max = v;
                return true;
            }
            if (parts.Length == 2)
            {
                if (!TryParseInt(parts[0], out int a)) return false;
                if (!TryParseInt(parts[1], out int b)) return false;
                min = Math.Min(a, b);
                max = Math.Max(a, b);
                return true;
            }
            // 多于两段（如 "150-170-190"）或缺失端点均视为格式错误，避免静默忽略多余部分。
            return false;
        }

        /// <summary>该规则类型是否使用 SeatRange/SeatRangeValue 控件。</summary>
        public static bool UsesSeatRange(RuleType type)
        {
            return RuleCatalog.UsesSeatRange(type);
        }

        public static bool IsSeatRangeOptional(SeatRangeType type)
        {
            return type == SeatRangeType.OddRows || type == SeatRangeType.EvenRows
                || type == SeatRangeType.OddColumns || type == SeatRangeType.EvenColumns;
        }

        /// <summary>
        /// 校验座位范围取值格式与教室边界；编辑保存拦截与预检提示共用。
        /// totalRows/totalCols 为 0 时仅校验格式。
        /// </summary>
        public static bool ValidateSeatRange(SeatRangeType type, string value, int totalRows, int totalCols,
            out string problem)
        {
            problem = null;
            if (IsSeatRangeOptional(type)) return true;
            string text = NormalizeRangeSyntax(value);
            if (text.Length == 0)
            {
                problem = "请填写座位范围值。";
                return false;
            }

            switch (type)
            {
                case SeatRangeType.SingleSeat:
                    {
                        string[] rc = text.Split(',');
                        if (rc.Length != 2 || !TryParseInt(rc[0], out int r) || !TryParseInt(rc[1], out int c)
                            || r <= 0 || c <= 0)
                        {
                            problem = "单个座位格式不正确，请按“2,3”填写（排、列均从 1 开始）。";
                            return false;
                        }
                        if ((totalRows > 0 && r > totalRows) || (totalCols > 0 && c > totalCols))
                        {
                            problem = "单个座位超出教室实际范围（共 " + totalRows + " 排 " + totalCols + " 列）。";
                            return false;
                        }
                        return true;
                    }
                case SeatRangeType.SingleRow:
                    if (!TryParseInt(text, out int row) || row <= 0)
                    {
                        problem = "排号格式不正确，请填写从 1 开始的整数。";
                        return false;
                    }
                    if (totalRows > 0 && row > totalRows)
                    {
                        problem = "排号超出教室实际总排数（共 " + totalRows + " 排）。";
                        return false;
                    }
                    return true;
                case SeatRangeType.RowList:
                    return ValidateIndexList(text, totalRows, true, out problem);
                case SeatRangeType.SingleColumn:
                    if (!TryParseInt(text, out int col) || col <= 0)
                    {
                        problem = "列号格式不正确，请填写从 1 开始的整数。";
                        return false;
                    }
                    if (totalCols > 0 && col > totalCols)
                    {
                        problem = "列号超出教室实际总列数（共 " + totalCols + " 列）。";
                        return false;
                    }
                    return true;
                case SeatRangeType.ColumnList:
                    return ValidateIndexList(text, totalCols, false, out problem);
                case SeatRangeType.FrontRows:
                case SeatRangeType.BackRows:
                    if (!TryParseInt(text, out int rowsN) || rowsN <= 0)
                    {
                        problem = "排数格式不正确，请填写大于 0 的整数。";
                        return false;
                    }
                    if (totalRows > 0 && rowsN > totalRows)
                    {
                        problem = "填写的排数超出教室实际总排数（共 " + totalRows + " 排）。";
                        return false;
                    }
                    return true;
                case SeatRangeType.LeftColumns:
                case SeatRangeType.RightColumns:
                    if (!TryParseInt(text, out int colsN) || colsN <= 0)
                    {
                        problem = "列数格式不正确，请填写大于 0 的整数。";
                        return false;
                    }
                    if (totalCols > 0 && colsN > totalCols)
                    {
                        problem = "填写的列数超出教室实际总列数（共 " + totalCols + " 列）。";
                        return false;
                    }
                    return true;
                case SeatRangeType.AreaRange:
                    {
                        string[] halves = text.Split('-');
                        if (halves.Length != 2)
                        {
                            problem = "矩形区域格式不正确，请按“1,1-3,4”填写。";
                            return false;
                        }
                        string[] start = halves[0].Split(',');
                        string[] end = halves[1].Split(',');
                        if (start.Length != 2 || end.Length != 2
                            || !TryParseInt(start[0], out int sr) || !TryParseInt(start[1], out int sc)
                            || !TryParseInt(end[0], out int er) || !TryParseInt(end[1], out int ec)
                            || sr <= 0 || sc <= 0 || er <= 0 || ec <= 0)
                        {
                            problem = "矩形区域格式不正确，请按“1,1-3,4”填写。";
                            return false;
                        }
                        int maxRow = Math.Max(sr, er);
                        int maxCol = Math.Max(sc, ec);
                        if ((totalRows > 0 && maxRow > totalRows) || (totalCols > 0 && maxCol > totalCols))
                        {
                            problem = "矩形区域超出教室实际范围（共 " + totalRows + " 排 " + totalCols + " 列）。";
                            return false;
                        }
                        return true;
                    }
                default:
                    problem = "未知的座位范围类型。";
                    return false;
            }
        }

        private static bool ValidateIndexList(string text, int total, bool rows, out string problem)
        {
            problem = null;
            string[] parts = text.Split(',');
            bool any = false;
            foreach (string raw in parts)
            {
                string part = raw.Trim();
                if (part.Length == 0 || !TryParseInt(part, out int value) || value <= 0)
                {
                    problem = rows ? "多排列表格式不正确，请用逗号分隔正整数，如“1,3,5”。"
                        : "多列列表格式不正确，请用逗号分隔正整数，如“2,4”。";
                    return false;
                }
                any = true;
                if (total > 0 && value > total)
                {
                    problem = rows
                        ? "排号列表包含超出教室实际总排数的值（共 " + total + " 排）。"
                        : "列号列表包含超出教室实际总列数的值（共 " + total + " 列）。";
                    return false;
                }
            }
            if (!any)
            {
                problem = rows ? "多排列表格式不正确，请用逗号分隔正整数，如“1,3,5”。"
                    : "多列列表格式不正确，请用逗号分隔正整数，如“2,4”。";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 校验学生选择器取值；students 传入当前班级学生时，会额外检查按小组选择器的小组是否存在。
        /// </summary>
        public static bool ValidateSelector(SeatingRule rule, int totalRows, ICollection<Student> students,
            out RuleInputIssue issue)
        {
            issue = new RuleInputIssue(RuleInputIssueKind.None, null);
            if (rule == null || RuleTree.IsCompositeRule(rule)) return true;
            switch (rule.StudentSelector)
            {
                case StudentSelectorType.ByGroup:
                    {
                        string wanted = NormalizeSyntax(rule.StudentSelectorValue);
                        if (wanted.Length == 0)
                        {
                            issue = new RuleInputIssue(RuleInputIssueKind.SelectorGroupEmpty,
                                "按小组选择器未填写小组名，将匹配不到任何学生");
                            return false;
                        }
                        if (students != null && students.Count > 0 && !ContainsGroup(students, wanted))
                        {
                            issue = new RuleInputIssue(RuleInputIssueKind.SelectorGroupNotFound,
                                "按小组选择器填写的小组“" + wanted + "”在当前班级中不存在，将匹配不到任何学生");
                            return false;
                        }
                        return true;
                    }
                case StudentSelectorType.ByArea:
                    {
                        int rows = Math.Max(0, totalRows);
                        if (!SeatingRule.TryParseAreaSelectorRows(rule.StudentSelectorValue, 0, out _, out _))
                        {
                            issue = new RuleInputIssue(RuleInputIssueKind.SelectorAreaFormat,
                                "按所在区域选择器的区域格式无法识别，将匹配不到任何学生");
                            return false;
                        }
                        if (rows > 0 && !SeatingRule.TryParseAreaSelectorRows(rule.StudentSelectorValue, rows, out _, out _))
                        {
                            issue = new RuleInputIssue(RuleInputIssueKind.SelectorAreaOutOfRows,
                                "按所在区域选择器超出教室实际总排数（共 " + rows + " 排），将匹配不到任何学生");
                            return false;
                        }
                        return true;
                    }
                case StudentSelectorType.ByVisionRange:
                    if (!VisionHelper.TryParseRange(rule.StudentSelectorValue, out _, out _))
                    {
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorVisionFormat,
                            "视力范围格式不正确，将匹配不到任何学生");
                        return false;
                    }
                    return true;
                case StudentSelectorType.ByGradeRange:
                    if (!TryParseIntRange(rule.StudentSelectorValue, out int gradeMin, out int gradeMax))
                    {
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorGradeFormat,
                            "成绩范围格式不正确，将匹配不到任何学生");
                        return false;
                    }
                    if (gradeMin < 0 || gradeMax > 100)
                    {
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorGradeOutOfRange,
                            "成绩范围超出 0-100，可能匹配不到学生");
                        return false;
                    }
                    return true;
                case StudentSelectorType.ByHeightRange:
                    if (!TryParseIntRange(rule.StudentSelectorValue, out int heightMin, out _))
                    {
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorHeightFormat,
                            "身高范围格式不正确，将匹配不到任何学生");
                        return false;
                    }
                    if (heightMin <= 0)
                    {
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorHeightNonPositive,
                            "身高范围下限应大于 0，可能匹配不到学生");
                        return false;
                    }
                    return true;
                case StudentSelectorType.ByLeader:
                    {
                        if (bool.TryParse(rule.StudentSelectorValue, out _)) return true;
                        string leaderValue = NormalizeSyntax(rule.StudentSelectorValue);
                        if (leaderValue == "是" || leaderValue == "班干部"
                            || leaderValue == "否" || leaderValue == "非班干部")
                            return true;
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorLeaderInvalid,
                            "班干部选择器取值无法识别（应为“是”或“否”），将匹配不到任何学生");
                        return false;
                    }
                case StudentSelectorType.ByGender:
                    {
                        string genderValue = NormalizeSyntax(rule.StudentSelectorValue);
                        if (Enum.TryParse(genderValue, true, out Gender gender)
                            && Enum.IsDefined(typeof(Gender), gender))
                            return true;
                        if (genderValue == "男" || genderValue == "男生"
                            || genderValue == "女" || genderValue == "女生"
                            || genderValue == "其他")
                            return true;
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorGenderInvalid,
                            "性别选择器取值无法识别（应为“男”“女”或“其他”），将匹配不到任何学生");
                        return false;
                    }
                case StudentSelectorType.ByCustom:
                    {
                        if (rule.RuleType == RuleType.Custom
                            && string.IsNullOrWhiteSpace(rule.StudentSelectorValue))
                            return true;
                        if (StudentCondition.TryParse(rule.StudentSelectorValue, out _, out string error))
                            return true;
                        issue = new RuleInputIssue(RuleInputIssueKind.SelectorCustomInvalid,
                            "自定义条件格式不正确：" + error);
                        return false;
                    }
                default:
                    return true;
            }
        }

        /// <summary>统计显式名单中在当前班级找不到的引用（含空白项）；students 为 null 时不检查。</summary>
        public static int CountMissingStudentIds(IEnumerable<string> ids, ICollection<Student> students)
        {
            if (ids == null || students == null) return 0;
            HashSet<string> existing = new(StringComparer.Ordinal);
            foreach (Student student in students)
                if (student != null && !string.IsNullOrEmpty(student.Id)) existing.Add(student.Id);
            int missing = 0;
            foreach (string id in ids)
            {
                string trimmed = id == null ? "" : id.Trim();
                if (trimmed.Length == 0 || !existing.Contains(trimmed)) missing++;
            }
            return missing;
        }

        /// <summary>
        /// 校验规则目录声明的参数值（保存前拦截空值、非法数值、越界、非法枚举/布尔）：
        /// 只检查当前规则类型在目录中声明的键，目录外的旧参数键不拦截；不改变 RuleEngine 读取层的兼容回退。
        /// </summary>
        public static bool ValidateParams(SeatingRule rule, out string problem)
        {
            problem = null;
            if (rule == null || rule.TypeUnknown) return true;
            RuleTypeInfo info = RuleCatalog.Get(rule.RuleType);
            if (info == null || info.Params == null || info.Params.Count == 0) return true;

            foreach (RuleParamSpec spec in info.Params)
            {
                if (spec == null) continue;
                string label = string.IsNullOrWhiteSpace(spec.Label) ? spec.Key : spec.Label;
                string raw = rule.GetParamString(spec.Key, null);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    problem = "参数「" + label + "」不能为空";
                    return false;
                }
                string text = raw.Trim();
                switch (spec.Type)
                {
                    case ParamValueType.Int:
                        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int intValue))
                        {
                            problem = "参数「" + label + "」必须是整数";
                            return false;
                        }
                        if (spec.Max > spec.Min && (intValue < spec.Min || intValue > spec.Max))
                        {
                            problem = ParamRangeProblem(spec, label);
                            return false;
                        }
                        break;
                    case ParamValueType.Double:
                        if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture,
                                out double doubleValue) || !double.IsFinite(doubleValue))
                        {
                            problem = "参数「" + label + "」必须是有限数字";
                            return false;
                        }
                        if (spec.Max > spec.Min && (doubleValue < spec.Min || doubleValue > spec.Max))
                        {
                            problem = ParamRangeProblem(spec, label);
                            return false;
                        }
                        break;
                    case ParamValueType.Bool:
                        if (!bool.TryParse(text, out _))
                        {
                            problem = "参数「" + label + "」必须是 True 或 False";
                            return false;
                        }
                        break;
                    case ParamValueType.Enum:
                        if (spec.Options != null && spec.Options.Length > 0)
                        {
                            bool matched = false;
                            foreach (string option in spec.Options)
                            {
                                if (string.Equals(option, text, StringComparison.OrdinalIgnoreCase))
                                {
                                    matched = true;
                                    break;
                                }
                            }
                            if (!matched)
                            {
                                problem = "参数「" + label + "」取值无效，可选值：" + string.Join(" / ", spec.Options);
                                return false;
                            }
                        }
                        break;
                }
            }
            return true;
        }

        private static string ParamRangeProblem(RuleParamSpec spec, string label)
        {
            string unit = string.IsNullOrEmpty(spec.Unit) ? "" : " " + spec.Unit;
            return "参数「" + label + "」应在 "
                + spec.Min.ToString("0.###", CultureInfo.InvariantCulture) + "~"
                + spec.Max.ToString("0.###", CultureInfo.InvariantCulture) + unit + " 之间";
        }

        private static bool ContainsGroup(ICollection<Student> students, string normalizedGroup)
        {
            foreach (Student student in students)
            {
                if (student == null) continue;
                string group = NormalizeSyntax(student.Group);
                if (group.Length > 0 && group == normalizedGroup) return true;
            }
            return false;
        }
    }

    /// <summary>规则输入校验结果。</summary>
    public sealed class RuleInputIssue
    {
        public RuleInputIssue(RuleInputIssueKind kind, string message)
        {
            Kind = kind;
            Message = message ?? "";
        }

        public RuleInputIssueKind Kind { get; }
        public string Message { get; }
    }
}
