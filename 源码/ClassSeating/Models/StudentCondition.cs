using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace ClassSeating.Models
{
    /// <summary>
    /// 学生自定义条件解析器（共享源码，需兼容 C# 4）。
    /// 语法：属性 运算符 值，多条件用 ; 或 &amp;&amp; 表示“且”，用 || 表示“或”；
    /// 支持圆括号（含全角括号）分组，优先级为 括号 &gt; 且 &gt; 或。
    /// 运算符：= == != &gt; &lt; &gt;= &lt;= ~ !~（~ 与 !~ 右侧按正则解释）。
    /// 支持全角/中英文标点混排、换行与多余空白；值可用英文/中文引号包裹以包含连接符或括号。
    /// 示例：Grade &gt;= 80 &amp;&amp; (Group ~ ^第[一二三]组$ || Name = “张三”)
    /// </summary>
    public class StudentCondition
    {
        public const int MaxLength = 2048;
        public const int MaxDepth = 32;
        public const int MaxTerms = 256;
        private const int MaxCachedExpressions = 512;

        private class Term
        {
            public string Key;
            public string Operator;
            public string Value;
            public double NumberValue;
            public bool HasNumber;
            public Regex Pattern;
        }

        private abstract class Node
        {
        }

        private sealed class TermNode : Node
        {
            public Term Term;
        }

        private sealed class AndNode : Node
        {
            public List<Node> Children;
        }

        private sealed class OrNode : Node
        {
            public List<Node> Children;
        }

        private sealed class ParseCacheEntry
        {
            public StudentCondition Condition;
            public string Error;
        }

        private static readonly ConcurrentDictionary<string, ParseCacheEntry> ParseCache =
            new(StringComparer.Ordinal);

        private readonly Node _root;
        private string _canonicalSignature;

        private StudentCondition(Node root)
        {
            _root = root;
        }

        public static bool TryParse(string text, out StudentCondition condition, out string error)
        {
            condition = null;
            error = "";
            if (text == null || text.Trim().Length == 0)
            {
                error = "条件不能为空";
                return false;
            }
            if (text.Length > MaxLength)
            {
                error = "条件过长（最多 " + MaxLength + " 个字符）：请精简自定义条件。";
                return false;
            }
            if (ParseCache.TryGetValue(text, out ParseCacheEntry cached))
            {
                condition = cached.Condition;
                error = cached.Error ?? "";
                return condition != null;
            }

            StudentCondition result = null;
            Parser parser = new(text);
            if (!parser.TryParse(out Node root, out string parseError))
            {
                error = parseError;
            }
            else
            {
                result = new StudentCondition(root);
                condition = result;
            }

            if (ParseCache.Count >= MaxCachedExpressions) ParseCache.Clear();
            ParseCache[text] = new ParseCacheEntry { Condition = result, Error = error };
            return condition != null;
        }

        /// <summary>
        /// 语义规范化后的条件签名（供语义签名/判重）：属性别名、大小写无关的键名、运算符两侧空白、
        /// “; / &amp;&amp;”与“||”结构、圆括号分组、可交换的且/或顺序、重复项，以及数值/性别/班干部字面量别名均归一；
        /// 正则取值保持原样（匹配区分大小写），无法解析的条件不调用本方法。
        /// </summary>
        public string GetCanonicalSignature()
        {
            if (_canonicalSignature == null)
                _canonicalSignature = BuildNodeSignature(_root);
            return _canonicalSignature;
        }

        private static string BuildNodeSignature(Node node)
        {
            if (node is TermNode termNode)
                return "T" + CanonicalTermSignature(termNode.Term);
            if (node is AndNode andNode)
                return BuildGroupSignature("&", andNode.Children);
            if (node is OrNode orNode)
                return BuildGroupSignature("|", orNode.Children);
            return "";
        }

        private static string BuildGroupSignature(string op, List<Node> children)
        {
            List<string> signatures = [];
            HashSet<string> seen = new(StringComparer.Ordinal);
            CollectChildSignatures(children, op, signatures, seen);
            if (signatures.Count == 1) return signatures[0];
            signatures.Sort(StringComparer.Ordinal);
            return op + "(" + string.Join("\u001f", signatures) + ")";
        }

        private static void CollectChildSignatures(List<Node> children, string op,
            List<string> signatures, HashSet<string> seen)
        {
            foreach (Node child in children)
            {
                if (child == null) continue;
                if (op == "&" && child is AndNode nestedAnd)
                {
                    CollectChildSignatures(nestedAnd.Children, op, signatures, seen);
                    continue;
                }
                if (op == "|" && child is OrNode nestedOr)
                {
                    CollectChildSignatures(nestedOr.Children, op, signatures, seen);
                    continue;
                }
                string signature = BuildNodeSignature(child);
                if (seen.Add(signature)) signatures.Add(signature);
            }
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

        private static string NormalizeKey(string key)
        {
            if (string.IsNullOrEmpty(key)) return "";
            StringBuilder sb = new(key.Length);
            foreach (char raw in key)
            {
                if (char.IsWhiteSpace(raw)) continue;
                char ch = NormalizeSymbol(raw);
                if (ch >= 'A' && ch <= 'Z') ch = (char)(ch + 32);
                sb.Append(ch);
            }
            string k = sb.ToString().ToLowerInvariant();
            return k switch
            {
                "姓名" or "名字" => "name",
                "学号" or "编号" => "studentnumber",
                "性别" => "gender",
                "身高" => "height",
                "视力" => "vision",
                "视力文本" => "visiontext",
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
            return MatchNode(_root, student);
        }

        private static bool MatchNode(Node node, Student student)
        {
            if (node is TermNode termNode) return MatchTerm(termNode.Term, student);
            if (node is AndNode andNode)
            {
                foreach (Node child in andNode.Children)
                    if (!MatchNode(child, student)) return false;
                return true;
            }
            if (node is OrNode orNode)
            {
                foreach (Node child in orNode.Children)
                    if (MatchNode(child, student)) return true;
                return false;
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
                            // 条件键解析时 NormalizeKey 会去掉空白并转小写，自定义属性键需按同一规则归一化，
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
            if (string.Equals(v, "True", StringComparison.OrdinalIgnoreCase) || v == "1"
                || v == "是" || v == "班干部" || v == "真")
            {
                result = true;
                return true;
            }
            if (string.Equals(v, "False", StringComparison.OrdinalIgnoreCase) || v == "0"
                || v == "否" || v == "非班干部" || v == "假")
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

        private static bool TryParseFiniteNumber(string value, out double number)
        {
            number = 0;
            if (string.IsNullOrEmpty(value)) return false;
            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed)
                && double.IsFinite(parsed))
            {
                number = parsed;
                return true;
            }
            string normalized = NormalizeNumberText(value);
            if (normalized.Length > 0 && normalized != value
                && double.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                && double.IsFinite(parsed))
            {
                number = parsed;
                return true;
            }
            return false;
        }

        private static string NormalizeNumberText(string value)
        {
            StringBuilder sb = new(value.Length);
            foreach (char raw in value)
            {
                char ch = NormalizeSymbol(raw);
                if (ch == '\u2212' || ch == '\u2013' || ch == '\u2014' || ch == '\uFE63') ch = '-';
                else if (ch == '\uFF0E' || ch == '\u3002') ch = '.';
                if (char.IsWhiteSpace(ch)) continue;
                sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>
        /// 仅用于语法结构判断的全角→半角映射，不会回写取值原文；取值中的全角标点/文字按原样保留。
        /// </summary>
        private static char NormalizeSymbol(char c)
        {
            if (c >= '\uFF01' && c <= '\uFF5E') return (char)(c - 0xFEE0);
            if (c == '\u3000') return ' ';
            if (c == '\u301C' || c == '\u223C') return '~';
            return c;
        }

        private static bool IsOpeningParen(char c)
        {
            return NormalizeSymbol(c) == '(';
        }

        private static bool IsClosingParen(char c)
        {
            return NormalizeSymbol(c) == ')';
        }

        private static bool IsSemicolon(char c)
        {
            return NormalizeSymbol(c) == ';';
        }

        private static bool TryGetQuoteClose(char raw, out char opening, out char closing)
        {
            char c = NormalizeSymbol(raw);
            opening = c;
            closing = c;
            switch (c)
            {
                case '"':
                case '\'':
                    return true;
                case '\u201C':
                    opening = '\u201C';
                    closing = '\u201D';
                    return true;
                case '\u201D':
                    opening = '\u201D';
                    closing = '\u201D';
                    return true;
                case '\u2018':
                    opening = '\u2018';
                    closing = '\u2019';
                    return true;
                case '\u2019':
                    opening = '\u2019';
                    closing = '\u2019';
                    return true;
                default:
                    return false;
            }
        }

        private static bool MatchesQuoteClose(char raw, char opening, char closing)
        {
            char c = NormalizeSymbol(raw);
            if (c == closing) return true;
            // 中文成对引号允许用户重复使用同向引号包裹，例如 “张三“。
            if (opening == '\u201C' && c == '\u201C') return true;
            if (opening == '\u2018' && c == '\u2018') return true;
            return false;
        }

        private sealed class Parser
        {
            private readonly string _text;
            private int _pos;
            private int _depth;
            private int _termCount;

            public Parser(string text)
            {
                _text = text ?? "";
            }

            private bool AtEnd => _pos >= _text.Length;

            private char Peek()
            {
                return _pos < _text.Length ? _text[_pos] : '\0';
            }

            private void SkipWhitespace()
            {
                while (_pos < _text.Length && char.IsWhiteSpace(_text[_pos])) _pos++;
            }

            private bool IsAndConnectorAt(int index)
            {
                if (index >= _text.Length) return false;
                char c = NormalizeSymbol(_text[index]);
                if (c == ';') return true;
                return c == '&' && index + 1 < _text.Length
                    && NormalizeSymbol(_text[index + 1]) == '&';
            }

            private bool IsOrConnectorAt(int index)
            {
                return index + 1 < _text.Length
                    && NormalizeSymbol(_text[index]) == '|'
                    && NormalizeSymbol(_text[index + 1]) == '|';
            }

            private bool IsAndConnectorAt()
            {
                return IsAndConnectorAt(_pos);
            }

            private bool IsOrConnectorAt()
            {
                return IsOrConnectorAt(_pos);
            }

            private bool TryConsumeAnd()
            {
                if (AtEnd) return false;
                char c = NormalizeSymbol(_text[_pos]);
                if (c == ';')
                {
                    _pos++;
                    return true;
                }
                if (c == '&' && _pos + 1 < _text.Length
                    && NormalizeSymbol(_text[_pos + 1]) == '&')
                {
                    _pos += 2;
                    return true;
                }
                return false;
            }

            private bool TryConsumeOr()
            {
                if (!IsOrConnectorAt()) return false;
                _pos += 2;
                return true;
            }

            private string Snippet(int index, int maxLength = 24)
            {
                if (index < 0) index = 0;
                if (index >= _text.Length) return "";
                int length = Math.Min(maxLength, _text.Length - index);
                string part = _text.Substring(index, length).Trim();
                return part;
            }

            public bool TryParse(out Node root, out string error)
            {
                root = null;
                error = "";
                SkipWhitespace();
                if (AtEnd)
                {
                    error = "条件不能为空";
                    return false;
                }
                if (!ParseOr(out root, out error)) return false;
                SkipWhitespace();
                if (AtEnd) return true;
                if (IsClosingParen(Peek()))
                {
                    error = "括号不匹配：多余的右括号“" + NormalizeSymbol(Peek()) + "”";
                    return false;
                }
                if (IsOrConnectorAt() || IsAndConnectorAt())
                {
                    error = "连接符前后缺少条件：" + Snippet(_pos);
                    return false;
                }
                error = "无法识别的内容：" + Snippet(_pos);
                return false;
            }

            private bool ParseOr(out Node node, out string error)
            {
                node = null;
                error = "";
                List<Node> children = [];
                if (!ParseAnd(out Node first, out error)) return false;
                children.Add(first);
                while (true)
                {
                    SkipWhitespace();
                    if (!TryConsumeOr()) break;
                    SkipWhitespace();
                    if (AtEnd || IsClosingParen(Peek())
                        || IsOrConnectorAt() || IsAndConnectorAt())
                    {
                        error = "“或”连接的条件片段为空";
                        return false;
                    }
                    if (!ParseAnd(out Node next, out error)) return false;
                    children.Add(next);
                }
                node = children.Count == 1 ? children[0] : new OrNode { Children = children };
                return true;
            }

            private bool ParseAnd(out Node node, out string error)
            {
                node = null;
                error = "";
                SkipWhitespace();
                List<Node> children = [];
                if (!ParsePrimary(out Node first, out error)) return false;
                children.Add(first);
                while (true)
                {
                    SkipWhitespace();
                    bool consumed = false;
                    while (TryConsumeAnd())
                    {
                        consumed = true;
                        SkipWhitespace();
                        if (AtEnd || IsClosingParen(Peek()) || IsOrConnectorAt()) break;
                    }
                    if (!consumed) break;
                    if (AtEnd || IsClosingParen(Peek()) || IsOrConnectorAt()) break;
                    if (!ParsePrimary(out Node next, out error)) return false;
                    children.Add(next);
                }
                node = children.Count == 1 ? children[0] : new AndNode { Children = children };
                return true;
            }

            private bool ParsePrimary(out Node node, out string error)
            {
                node = null;
                error = "";
                SkipWhitespace();
                if (AtEnd)
                {
                    error = "缺少条件";
                    return false;
                }
                if (IsClosingParen(Peek()))
                {
                    error = "括号不匹配或括号内缺少条件：多余的右括号“" + NormalizeSymbol(Peek()) + "”";
                    return false;
                }
                if (IsOrConnectorAt() || IsAndConnectorAt())
                {
                    error = "连接符前缺少条件：" + Snippet(_pos);
                    return false;
                }
                if (IsOpeningParen(Peek()))
                {
                    _pos++;
                    _depth++;
                    if (_depth > MaxDepth)
                    {
                        error = "括号嵌套过深（最多 " + MaxDepth + " 层）：请精简括号层级。";
                        return false;
                    }
                    SkipWhitespace();
                    if (AtEnd)
                    {
                        error = "缺少右括号（请检查括号是否成对）";
                        return false;
                    }
                    if (IsClosingParen(Peek()))
                    {
                        error = "括号内条件不能为空";
                        return false;
                    }
                    if (!ParseOr(out Node inner, out error)) return false;
                    SkipWhitespace();
                    if (AtEnd || !IsClosingParen(Peek()))
                    {
                        error = "缺少右括号（请检查括号是否成对）";
                        return false;
                    }
                    _pos++;
                    _depth--;
                    node = inner;
                    return true;
                }
                return ParseTerm(out node, out error);
            }

            private bool ParseTerm(out Node node, out string error)
            {
                node = null;
                error = "";
                int termStart = _pos;
                int i = _pos;
                int opIndex = -1;
                string op = null;
                int opLength = 0;
                while (i < _text.Length)
                {
                    char raw = _text[i];
                    char c = NormalizeSymbol(raw);
                    if (char.IsWhiteSpace(raw) || char.IsWhiteSpace(c))
                    {
                        i++;
                        continue;
                    }
                    if (IsOpeningParen(raw) || IsClosingParen(raw)) break;
                    if (IsAndConnectorAt(i) || IsOrConnectorAt(i)) break;
                    if (TryMatchOperatorAt(i, out string canonical, out int length))
                    {
                        opIndex = i;
                        op = canonical;
                        opLength = length;
                        break;
                    }
                    i++;
                }
                if (opIndex < 0)
                {
                    string fragment = TermSnippet(termStart);
                    error = "缺少运算符（支持 = != > < >= <= == ~ !~）：" + fragment;
                    return false;
                }

                string keyRaw = _text.Substring(termStart, opIndex - termStart).Trim();
                if (keyRaw.Length == 0)
                {
                    error = "运算符左边缺少属性名：" + TermSnippet(termStart);
                    return false;
                }
                string normalizedKey = NormalizeKey(keyRaw);
                if (normalizedKey.Length == 0)
                {
                    error = "运算符左边缺少属性名：" + TermSnippet(termStart);
                    return false;
                }

                _pos = opIndex + opLength;
                SkipWhitespace();
                if (AtEnd)
                {
                    error = "运算符右边缺少取值：" + TermSnippet(termStart);
                    return false;
                }

                string value;
                char valueStartChar = Peek();
                if (TryGetQuoteClose(valueStartChar, out char quoteOpening, out char quoteClosing))
                {
                    _pos++;
                    int valueStart = _pos;
                    bool closed = false;
                    while (!AtEnd)
                    {
                        if (MatchesQuoteClose(Peek(), quoteOpening, quoteClosing))
                        {
                            closed = true;
                            break;
                        }
                        _pos++;
                    }
                    if (!closed)
                    {
                        error = "引号未闭合：请检查取值两侧的引号是否成对。";
                        return false;
                    }
                    value = _text.Substring(valueStart, _pos - valueStart);
                    _pos++;
                    int afterQuote = _pos;
                    SkipWhitespace();
                    if (!AtEnd && !IsClosingParen(Peek())
                        && !IsAndConnectorAt() && !IsOrConnectorAt())
                    {
                        error = "引号后的内容无法识别（缺少 ; && || 或右括号）：" + Snippet(afterQuote);
                        return false;
                    }
                }
                else
                {
                    int valueStart = _pos;
                    int valueParens = 0;
                    while (!AtEnd)
                    {
                        char raw = _text[_pos];
                        if (IsOpeningParen(raw))
                        {
                            valueParens++;
                            _pos++;
                            continue;
                        }
                        if (IsClosingParen(raw))
                        {
                            if (valueParens > 0)
                            {
                                valueParens--;
                                _pos++;
                                continue;
                            }
                            break;
                        }
                        if (valueParens == 0 && (IsAndConnectorAt() || IsOrConnectorAt())) break;
                        _pos++;
                    }
                    value = _text.Substring(valueStart, _pos - valueStart).Trim();
                    if (value.Length == 0)
                    {
                        error = "运算符右边缺少取值：" + TermSnippet(termStart);
                        return false;
                    }
                }

                _termCount++;
                if (_termCount > MaxTerms)
                {
                    error = "条件包含的条件项过多（最多 " + MaxTerms + " 项）：请精简自定义条件。";
                    return false;
                }

                Term term = new()
                {
                    Key = normalizedKey,
                    Operator = op,
                    Value = value
                };
                if (TryParseFiniteNumber(value, out double number))
                {
                    term.NumberValue = number;
                    term.HasNumber = true;
                }
                bool numericKey = term.Key == "grade" || term.Key == "height" || term.Key == "vision";
                if (numericKey && op != "~" && op != "!~" && !term.HasNumber)
                {
                    error = "数值属性“" + keyRaw + "”的比较值必须是有限数字：" + value;
                    return false;
                }
                if (op == "~" || op == "!~")
                {
                    try
                    {
                        term.Pattern = new Regex(value, RegexOptions.CultureInvariant,
                            TimeSpan.FromMilliseconds(50));
                    }
                    catch (ArgumentException)
                    {
                        error = "正则表达式无效（" + keyRaw + " " + op + " " + value
                            + "）：请检查方括号、圆括号、转义符或量词写法。";
                        return false;
                    }
                }
                node = new TermNode { Term = term };
                return true;
            }

            private string TermSnippet(int start)
            {
                int end = start;
                while (end < _text.Length)
                {
                    char raw = _text[end];
                    if (IsClosingParen(raw)) break;
                    if (IsAndConnectorAt(end) || IsOrConnectorAt(end)) break;
                    end++;
                }
                if (end <= start) end = Math.Min(_text.Length, start + 24);
                return _text.Substring(start, Math.Min(end - start, 80)).Trim();
            }

            private bool TryMatchOperatorAt(int index,
                out string canonical, out int length)
            {
                canonical = null;
                length = 0;
                if (index < 0 || index >= _text.Length) return false;
                char a = NormalizeSymbol(_text[index]);
                char b = index + 1 < _text.Length ? NormalizeSymbol(_text[index + 1]) : '\0';
                if (a == '>' && b == '=') { canonical = ">="; length = 2; return true; }
                if (a == '<' && b == '=') { canonical = "<="; length = 2; return true; }
                if (a == '=' && b == '=') { canonical = "="; length = 2; return true; }
                if (a == '!' && b == '=') { canonical = "!="; length = 2; return true; }
                if (a == '!' && b == '~') { canonical = "!~"; length = 2; return true; }
                if (a == '\u2265') { canonical = ">="; length = 1; return true; }
                if (a == '\u2264') { canonical = "<="; length = 1; return true; }
                if (a == '\u2260') { canonical = "!="; length = 1; return true; }
                if (a == '>' || a == '<' || a == '=' || a == '~')
                {
                    canonical = a.ToString();
                    length = 1;
                    return true;
                }
                return false;
            }
        }
    }
}
