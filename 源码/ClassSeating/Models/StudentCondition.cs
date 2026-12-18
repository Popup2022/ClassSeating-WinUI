using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ClassSeating.Models
{
    /// <summary>
    /// 学生自定义条件解析器（共享源码，需兼容 C# 4）。
    /// 语法：属性 运算符 值，多条件用 ; 或 &amp;&amp; 表示“且”，用 || 表示“或”。
    /// 运算符：= != &gt; &lt; &gt;= &lt;= ~ !~（~ 与 !~ 右侧按正则解释）。
    /// 示例：Grade &gt;= 80 &amp;&amp; Group ~ ^第[一二三]组$
    /// </summary>
    public class StudentCondition
    {
        private class Term
        {
            public string Key;
            public string Operator;
            public string Value;
            public double NumberValue;
            public bool HasNumber;
            public Regex Pattern;
        }

        private readonly List<List<Term>> _orGroups = [];

        public static bool TryParse(string text, out StudentCondition condition, out string error)
        {
            condition = null;
            error = "";
            if (text == null || text.Trim().Length == 0)
            {
                error = "条件不能为空";
                return false;
            }

            StudentCondition result = new();
            string[] orParts = text.Split(new string[] { "||" }, StringSplitOptions.None);
            foreach (string orPart in orParts)
            {
                List<Term> andTerms = [];
                string normalized = orPart.Replace("&&", ";");
                string[] pieces = normalized.Split(';');
                foreach (string piece in pieces)
                {
                    string s = piece.Trim();
                    if (s.Length == 0) continue;
                    if (!TryParseTerm(s, out Term term, out string termError))
                    {
                        error = termError;
                        return false;
                    }
                    andTerms.Add(term);
                }
                if (andTerms.Count == 0)
                {
                    error = "“或”连接的条件片段为空";
                    return false;
                }
                result._orGroups.Add(andTerms);
            }

            condition = result;
            return true;
        }

        /// <summary>
        /// 语义规范化后的条件签名（供语义签名/判重）：属性别名、大小写无关的键名、运算符两侧空白、
        /// “; / &amp;&amp;”与“||”结构、可交换的且/或顺序、重复项，以及数值/性别/班干部字面量别名均归一；
        /// 正则取值保持原样（匹配区分大小写），无法解析的条件不调用本方法。
        /// </summary>
        public string GetCanonicalSignature()
        {
            List<string> groupSignatures = [];
            foreach (List<Term> group in _orGroups)
            {
                List<string> termSignatures = [];
                HashSet<string> seenTerms = new(StringComparer.Ordinal);
                foreach (Term term in group)
                {
                    string termSignature = CanonicalTermSignature(term);
                    if (seenTerms.Add(termSignature)) termSignatures.Add(termSignature);
                }
                termSignatures.Sort(StringComparer.Ordinal);
                string groupSignature = string.Join("\u001f", termSignatures);
                if (!groupSignatures.Contains(groupSignature)) groupSignatures.Add(groupSignature);
            }
            groupSignatures.Sort(StringComparer.Ordinal);
            return string.Join("\u001d", groupSignatures);
        }

        private static string CanonicalTermSignature(Term term)
        {
            string key = term.Key ?? "";
            string op = term.Operator ?? "";
            string value = term.Value ?? "";
            bool regex = op == "~" || op == "!~";
            if (!regex)
            {
                if (key == "grade" || key == "height" || key == "vision")
                {
                    if (term.HasNumber)
                    {
                        double number = term.NumberValue == 0 ? 0 : term.NumberValue;
                        value = number.ToString("R", CultureInfo.InvariantCulture);
                    }
                }
                else if (key == "gender" && (op == "=" || op == "!="))
                {
                    string canonicalGender = CanonicalGenderValue(value);
                    if (canonicalGender != null) value = canonicalGender;
                }
                else if (key == "isleader" && (op == "=" || op == "!="))
                {
                    if (TryParseBool(value, out bool leader)) value = leader ? "true" : "false";
                }
            }
            return key + "\u001e" + op + "\u001e" + value;
        }

        private static string CanonicalGenderValue(string value)
        {
            string v = (value ?? "").Trim();
            if (v == "男" || v == "男生" || string.Equals(v, "Male", StringComparison.OrdinalIgnoreCase))
                return "male";
            if (v == "女" || v == "女生" || string.Equals(v, "Female", StringComparison.OrdinalIgnoreCase))
                return "female";
            if (v == "其他" || string.Equals(v, "Other", StringComparison.OrdinalIgnoreCase))
                return "other";
            return null;
        }

        private static bool TryParseTerm(string text, out Term term, out string error)
        {
            term = null;
            error = "";

            string[] operators = new string[] { "!~", ">=", "<=", "!=", "~", "=", ">", "<" };
            int opIndex = -1;
            string op = null;
            for (int i = 0; i < text.Length && op == null; i++)
            {
                for (int k = 0; k < operators.Length; k++)
                {
                    string candidate = operators[k];
                    if (i + candidate.Length <= text.Length
                        && string.CompareOrdinal(text, i, candidate, 0, candidate.Length) == 0)
                    {
                        op = candidate;
                        opIndex = i;
                        break;
                    }
                }
            }
            if (op == null)
            {
                error = "缺少运算符（支持 = != > < >= <= ~ !~）：" + text;
                return false;
            }

            string key = text[..opIndex].Trim();
            string value = text[(opIndex + op.Length)..].Trim();
            if (key.Length == 0) { error = "运算符左边缺少属性名：" + text; return false; }
            if (value.Length == 0) { error = "运算符右边缺少取值：" + text; return false; }

            Term t = new()
            {
                Key = NormalizeKey(key),
                Operator = op,
                Value = value
            };
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double num)
                && double.IsFinite(num))
            {
                t.NumberValue = num;
                t.HasNumber = true;
            }
            bool numericKey = t.Key == "grade" || t.Key == "height" || t.Key == "vision";
            if (numericKey && op != "~" && op != "!~" && !t.HasNumber)
            {
                error = "数值属性“" + key + "”的比较值必须是有限数字：" + value;
                return false;
            }
            if (op == "~" || op == "!~")
            {
                try
                {
                    t.Pattern = new Regex(value, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
                }
                catch (ArgumentException)
                {
                    error = "正则表达式无效（" + key + " " + op + " " + value
                        + "）：请检查方括号、圆括号、转义符或量词写法。";
                    return false;
                }
            }
            term = t;
            return true;
        }

        private static string NormalizeKey(string key)
        {
            string k = key.Trim().ToLowerInvariant().Replace(" ", "");
            return k switch
            {
                "姓名" => "name",
                "学号" or "编号" => "studentnumber",
                "性别" => "gender",
                "身高" => "height",
                "视力" => "vision",
                "小组" or "组别" => "group",
                "班干部" or "干部" => "isleader",
                "成绩" or "分数" => "grade",
                "备注" => "notes",
                _ => k,
            };
        }

        public bool IsMatch(Student student)
        {
            if (student == null) return false;
            foreach (List<Term> group in _orGroups)
            {
                bool all = true;
                foreach (Term t in group)
                {
                    if (!MatchTerm(t, student)) { all = false; break; }
                }
                if (all) return true;
            }
            return false;
        }

        private static bool MatchTerm(Term t, Student s)
        {
            switch (t.Key)
            {
                case "gender":
                    {
                        if (t.Operator == "=" || t.Operator == "!=")
                        {
                            bool eq = MatchGender(t.Value, s.Gender);
                            return t.Operator == "=" ? eq : !eq;
                        }
                        return CompareString(GenderText(s.Gender), t);
                    }
                case "isleader":
                    {
                        if (TryParseBool(t.Value, out bool wanted))
                        {
                            if (t.Operator == "=") return s.IsLeader == wanted;
                            if (t.Operator == "!=") return s.IsLeader != wanted;
                        }
                        return CompareString(s.IsLeader ? "True" : "False", t);
                    }
                // 缺字段（身高 0 / 成绩 -1 / 视力 NaN）不参与数值条件判断。
                case "grade": return s.HasGrade && CompareNumber(s.Grade, t);
                case "height": return s.HasHeight && CompareNumber(s.Height, t);
                case "vision": return s.HasVision && CompareNumber(s.Vision, t);
                case "name": return CompareString(s.Name ?? "", t);
                case "studentnumber": return CompareString(s.StudentNumber ?? "", t);
                case "notes": return CompareString(s.Notes ?? "", t);
                case "group": return CompareString(s.Group ?? "", t);
                case "visiontext": return CompareString(s.VisionText, t);
                default:
                    if (s.CustomProperties != null)
                    {
                        foreach (KeyValuePair<string, string> kv in s.CustomProperties)
                        {
                            // 条件键解析时 NormalizeKey 会去掉空格并转小写，自定义属性键需按同一规则归一化，
                            // 否则名为“数学 成绩”的属性永远无法被条件命中。
                            if (kv.Key != null && NormalizeKey(kv.Key) == t.Key)
                                return CompareString(kv.Value ?? "", t);
                        }
                    }
                    return false;
            }
        }

        private static bool MatchGender(string value, Gender gender)
        {
            string v = (value ?? "").Trim();
            if (v == "男" || v == "男生" || string.Equals(v, "Male", StringComparison.OrdinalIgnoreCase))
                return gender == Gender.Male;
            if (v == "女" || v == "女生" || string.Equals(v, "Female", StringComparison.OrdinalIgnoreCase))
                return gender == Gender.Female;
            if (v == "其他" || string.Equals(v, "Other", StringComparison.OrdinalIgnoreCase))
                return gender == Gender.Other;
            return false;
        }

        private static string GenderText(Gender gender)
        {
            return gender switch
            {
                Gender.Male => "Male",
                Gender.Female => "Female",
                _ => "Other",
            };
        }

        private static bool TryParseBool(string value, out bool result)
        {
            result = false;
            string v = (value ?? "").Trim();
            if (string.Equals(v, "True", StringComparison.OrdinalIgnoreCase) || v == "1" || v == "是" || v == "班干部")
            {
                result = true;
                return true;
            }
            if (string.Equals(v, "False", StringComparison.OrdinalIgnoreCase) || v == "0" || v == "否" || v == "非班干部")
            {
                result = false;
                return true;
            }
            return false;
        }

        private static bool CompareNumber(double actual, Term t)
        {
            if (t.Operator == "~" || t.Operator == "!~")
            {
                bool m = SafeMatch(t.Pattern, FormatNumber(actual));
                return t.Operator == "~" ? m : !m;
            }
            if (!t.HasNumber) return false;
            double v = t.NumberValue;
            return t.Operator switch
            {
                "=" => Math.Abs(actual - v) < 0.0001,
                "!=" => Math.Abs(actual - v) >= 0.0001,
                ">" => actual > v,
                "<" => actual < v,
                ">=" => actual >= v,
                "<=" => actual <= v,
                _ => false,
            };
        }

        private static bool CompareString(string actual, Term t)
        {
            if (t.Operator == "~") return SafeMatch(t.Pattern, actual);
            if (t.Operator == "!~") return !SafeMatch(t.Pattern, actual);
            return t.Operator switch
            {
                "=" => string.Equals(actual, t.Value, StringComparison.OrdinalIgnoreCase),
                "!=" => !string.Equals(actual, t.Value, StringComparison.OrdinalIgnoreCase),
                ">" => string.Compare(actual, t.Value, StringComparison.OrdinalIgnoreCase) > 0,
                "<" => string.Compare(actual, t.Value, StringComparison.OrdinalIgnoreCase) < 0,
                ">=" => string.Compare(actual, t.Value, StringComparison.OrdinalIgnoreCase) >= 0,
                "<=" => string.Compare(actual, t.Value, StringComparison.OrdinalIgnoreCase) <= 0,
                _ => false,
            };
        }

        private static string FormatNumber(double value)
        {
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        /// <summary>正则超过 50ms 未完成时按“不匹配”处理，避免病态表达式让排座卡死或抛异常。</summary>
        private static bool SafeMatch(Regex pattern, string input)
        {
            if (pattern == null) return false;
            try
            {
                return pattern.IsMatch(input);
            }
            catch (RegexMatchTimeoutException)
            {
                return false;
            }
        }
    }
}
