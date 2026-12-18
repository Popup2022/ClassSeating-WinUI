using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using ClassSeating.Models;
using ClassSeating.Services;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>名单中实际提供了值的字段，覆盖同学生时只改这些字段。</summary>
    [Flags]
    public enum StudentImportFields
    {
        None = 0,
        Name = 1,
        StudentNumber = 2,
        Gender = 4,
        Height = 8,
        Vision = 16,
        Group = 32,
        IsLeader = 64,
        Grade = 128,
        Notes = 256,
        CustomProperties = 512,
        All = Name | StudentNumber | Gender | Height | Vision | Group | IsLeader | Grade | Notes | CustomProperties
    }

    /// <summary>导入名单中的一行（解析结果或错误原因）。</summary>
    public class StudentImportRow
    {
        public StudentImportRow()
        {
            Warnings = [];
        }

        public int LineNumber { get; set; }
        public string Raw { get; set; }
        public Student Student { get; set; }
        /// <summary>null 表示解析成功；否则为无法导入的原因。</summary>
        public string Error { get; set; }
        /// <summary>该行实际提供、可用于覆盖的字段。</summary>
        public StudentImportFields Provided { get; set; }
        /// <summary>不阻断导入、但需要提示用户的问题。</summary>
        public List<string> Warnings { get; private set; }
    }

    /// <summary>
    /// 名单导入解析：支持 Tab/逗号分隔、表头按列名映射、表头缺失时按位置解析，
    /// 可同时用于文件读取与剪贴板文本。
    /// </summary>
    public static class StudentImportParser
    {
        private sealed class ColumnMap
        {
            public int Name = -1;
            public int Gender = -1;
            public int Height = -1;
            public int Vision = -1;
            public int Group = -1;
            public int Number = -1;
            public int Leader = -1;
            public int Grade = -1;
            public int Notes = -1;
            public Dictionary<int, string> CustomProperties = [];
        }

        public static List<StudentImportRow> ParseFile(string path)
        {
            return ParseLines(ReadLines(path));
        }

        public static List<StudentImportRow> ParseText(string text)
        {
            if (text == null) return [];
            text = text.Replace("\r\n", "\n").Replace('\r', '\n');
            if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
            return ParseLines(text.Split('\n'));
        }

        public static List<StudentImportRow> ParseLines(string[] lines)
        {
            List<StudentImportRow> result = [];
            if (lines == null) return result;
            ColumnMap header = null;
            char separator = DetectSeparator(lines);
            HashSet<string> seenNames = new(StringComparer.OrdinalIgnoreCase);

            // 引号内的换行属于字段内容，先合并成逻辑记录；行号仍取记录起始的物理行。
            List<string> records = [];
            List<int> recordLines = [];
            BuildRecords(lines, separator, records, recordLines);

            for (int i = 0; i < records.Count; i++)
            {
                string raw = records[i];
                // 行首空列会表现为行首分隔符：Tab 分隔时不能把行首/行尾 Tab 当成可裁剪空白，
                // 否则“序号\t姓名\t性别”下首列为空的记录会整体左移，姓名错读成性别。
                string line = separator == '\t'
                    ? (raw ?? "").Trim(' ', '\u3000', '\r', '\n')
                    : (raw ?? "").Trim();
                if (line.Length == 0 || (separator == '\t' && line.Trim('\t').Length == 0)
                    || line.StartsWith("#") || line.StartsWith(";")) continue;
                bool unbalanced = HasUnbalancedQuotes(line, separator);
                // 引号数量不成对时按普通文本解析：不能让一个孤立引号吞掉后续分隔符与列。
                List<string> parts = SplitLine(line, separator, unbalanced);

                StudentImportRow row = new()
                {
                    LineNumber = recordLines[i],
                    Raw = line
                };
                if (unbalanced)
                    row.Warnings.Add("引号数量不成对，已按普通文本解析");

                if (header == null)
                {
                    ColumnMap detected = DetectHeader(parts);
                    if (detected != null)
                    {
                        // “班级标题行 + 真正表头”时，标题行可能也包含“姓名”等列名；
                        // 只有当前行确实像标题行且后面紧跟真正表头时才跳过，
                        // 避免真实表头后恰好跟着姓名为“姓名”的学生记录时把两条都吞掉。
                        if (LooksLikeTitleRow(parts)
                            && DetectHeaderInFollowingRecords(records, i + 1, separator) != null)
                            continue;
                        header = detected;
                        continue;
                    }
                    // 单格标题（如“高三(1)班学生名单”）后面还有真正表头时跳过标题，不计入学生名单。
                    if (LooksLikeTitleRow(parts)
                        && DetectHeaderInFollowingRecords(records, i + 1, separator) != null)
                        continue;
                }

                result.Add(row);

                string name;
                if (header != null)
                    name = Strip(Get(parts, header.Name));
                else
                    name = Strip(Get(parts, 0));
                if (string.IsNullOrEmpty(name))
                {
                    row.Error = "缺少姓名";
                    continue;
                }
                if (!seenNames.Add(name))
                    row.Warnings.Add("名单内姓名重复");

                Student student = new(name);
                row.Provided |= StudentImportFields.Name;
                if (header != null) MapHeaderFields(row, student, parts, header);
                else MapPositionalFields(row, student, parts);
                row.Student = student;
                AddFieldLengthWarnings(row, student);
            }
            return result;
        }

        /// <summary>超长字段不截断原值，但提示超过界面编辑框上限，避免用户不知道后续编辑可能受限。</summary>
        private static void AddFieldLengthWarnings(StudentImportRow row, Student student)
        {
            const int EditorLimit = 20;
            if ((student.Name ?? "").Length > EditorLimit)
                row.Warnings.Add("姓名超过 " + EditorLimit + " 字，已按原值导入；界面编辑框上限为 " + EditorLimit + " 字");
            if ((student.StudentNumber ?? "").Length > EditorLimit)
                row.Warnings.Add("学号超过 " + EditorLimit + " 字，已按原值导入；界面编辑框上限为 " + EditorLimit + " 字");
            if ((student.Group ?? "").Length > EditorLimit)
                row.Warnings.Add("小组超过 " + EditorLimit + " 字，已按原值导入；界面编辑框上限为 " + EditorLimit + " 字");
        }

        /// <summary>
        /// 把物理行合并为 CSV 逻辑记录：仅当引号内的换行导致字段未闭合时继续拼接。
        /// 超过上限说明引号严重损坏，退回逐行解析，避免吞掉整份名单。
        /// </summary>
        private static void BuildRecords(string[] lines, char separator,
            List<string> records, List<int> lineNumbers)
        {
            int index = 0;
            while (index < lines.Length)
            {
                int start = index;
                StringBuilder record = new(lines[start] ?? "");
                index++;
                bool capped = false;
                while (index < lines.Length && EndsInOpenQuote(record.ToString(), separator))
                {
                    if (index - start >= 64 || record.Length > 256 * 1024)
                    {
                        capped = true;
                        break;
                    }
                    record.Append('\n').Append(lines[index] ?? "");
                    index++;
                }
                if (capped)
                {
                    // 引号未闭合但已超限：只保留起始行，其余行按原样继续解析。
                    records.Add(lines[start] ?? "");
                    lineNumbers.Add(start + 1);
                    index = start + 1;
                }
                else
                {
                    records.Add(record.ToString());
                    lineNumbers.Add(start + 1);
                }
            }
        }

        /// <summary>扫描一条（可能跨多行的）记录，判断结尾是否仍处于引号字段内部。</summary>
        private static bool EndsInOpenQuote(string text, char separator)
        {
            bool inQuotes = false;
            bool fieldStart = true;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') i++;
                        else inQuotes = false;
                    }
                }
                else if (ch == '"' && fieldStart)
                {
                    inQuotes = true;
                    fieldStart = false;
                }
                else if (ch == separator)
                {
                    fieldStart = true;
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    fieldStart = false;
                }
            }
            return inQuotes;
        }

        /// <summary>
        /// 按前 5 条逻辑记录确定分隔符，避免同一文件里逐行切换；
        /// 引号内的分隔符与换行属于字段内容，不能参与统计（否则含逗号的多行备注会把 TSV 误判成 CSV）。
        /// </summary>
        private static char DetectSeparator(string[] lines)
        {
            int tab = 0, comma = 0, records = 0;
            bool inQuotes = false;
            bool fieldStart = true;
            bool recordHasTab = false, recordHasComma = false, recordStarted = false;
            foreach (string raw in lines)
            {
                string line = raw ?? "";
                string trimmed = line.Trim();
                if (!inQuotes)
                {
                    if (trimmed.Length == 0 || trimmed.StartsWith("#") || trimmed.StartsWith(";"))
                        continue;
                    fieldStart = true;
                }
                recordStarted = true;
                for (int i = 0; i < line.Length; i++)
                {
                    char ch = line[i];
                    if (inQuotes)
                    {
                        if (ch == '"')
                        {
                            if (i + 1 < line.Length && line[i + 1] == '"') { i++; continue; }
                            inQuotes = false;
                        }
                        continue;
                    }
                    // 只有字段起始位置的引号才进入引用模式，字段中间的孤立引号按普通文本处理。
                    if (ch == '"' && fieldStart)
                    {
                        inQuotes = true;
                        fieldStart = false;
                        continue;
                    }
                    if (ch == '\t') { recordHasTab = true; fieldStart = true; }
                    else if (ch == ',') { recordHasComma = true; fieldStart = true; }
                    else if (!char.IsWhiteSpace(ch)) fieldStart = false;
                }
                if (inQuotes) continue;
                if (recordStarted)
                {
                    if (recordHasTab) tab++;
                    if (recordHasComma) comma++;
                    records++;
                    recordStarted = false;
                    recordHasTab = false;
                    recordHasComma = false;
                    if (records >= 5) break;
                }
            }
            return tab > 0 && tab >= comma ? '\t' : ',';
        }

        /// <summary>
        /// 按与 SplitLine 相同的字段起始引号规则检查逻辑记录结束时是否仍有未闭合的引用字段。
        /// </summary>
        private static bool HasUnbalancedQuotes(string line, char separator)
        {
            bool inQuotes = false;
            bool fieldStart = true;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') i++;
                        else inQuotes = false;
                    }
                }
                else if (ch == '"' && fieldStart)
                {
                    inQuotes = true;
                    fieldStart = false;
                }
                else if (ch == separator)
                {
                    fieldStart = true;
                }
                else if (!char.IsWhiteSpace(ch))
                {
                    fieldStart = false;
                }
            }
            return inQuotes;
        }

        private static void MapHeaderFields(StudentImportRow row, Student student,
            List<string> parts, ColumnMap map)
        {
            if (map.Gender >= 0)
            {
                string text = Get(parts, map.Gender).Trim();
                student.Gender = ParseGender(text, row.Warnings);
                if (student.Gender != Gender.Unspecified) row.Provided |= StudentImportFields.Gender;
            }
            if (map.Height >= 0)
            {
                string text = Get(parts, map.Height).Trim();
                if (int.TryParse(text, out int height) && height >= 80 && height <= 250)
                {
                    student.Height = height;
                    row.Provided |= StudentImportFields.Height;
                }
                else if (text.Length > 0)
                {
                    row.Warnings.Add("身高“" + text + "”超出 80-250cm，已忽略");
                }
            }
            if (map.Vision >= 0)
            {
                string text = Get(parts, map.Vision).Trim();
                if (VisionHelper.TryParse(text, out double vision))
                {
                    student.Vision = vision;
                    row.Provided |= StudentImportFields.Vision;
                }
                else if (text.Length > 0)
                {
                    row.Warnings.Add("视力“" + text + "”无效（应为 3.0–5.3 或 0.1–2.0），已忽略");
                }
            }
            if (map.Group >= 0)
            {
                string group = Strip(Get(parts, map.Group));
                student.Group = group;
                if (group.Length > 0) row.Provided |= StudentImportFields.Group;
            }
            if (map.Number >= 0)
            {
                string number = Strip(Get(parts, map.Number));
                student.StudentNumber = number;
                if (number.Length > 0) row.Provided |= StudentImportFields.StudentNumber;
            }
            if (map.Leader >= 0)
            {
                // 班干部列存在即表示名单提供了该字段；空白表示“否”。
                row.Provided |= StudentImportFields.IsLeader;
                string leader = Get(parts, map.Leader).Trim();
                if (leader == "是" || leader == "1" || leader.Equals("true", StringComparison.OrdinalIgnoreCase))
                    student.IsLeader = true;
            }
            if (map.Grade >= 0)
            {
                string text = Get(parts, map.Grade).Trim();
                if (int.TryParse(text, out int grade) && grade >= 0 && grade <= 100)
                {
                    student.Grade = grade;
                    row.Provided |= StudentImportFields.Grade;
                }
                else if (text.Length > 0)
                {
                    row.Warnings.Add("成绩“" + text + "”超出 0-100，已忽略");
                }
            }
            if (map.Notes >= 0)
            {
                string notes = Strip(Get(parts, map.Notes));
                student.Notes = notes;
                if (notes.Length > 0) row.Provided |= StudentImportFields.Notes;
            }
            foreach (KeyValuePair<int, string> property in map.CustomProperties)
            {
                string value = Strip(Get(parts, property.Key));
                if (value.Length == 0) continue;
                student.CustomProperties[property.Value] = value;
                row.Provided |= StudentImportFields.CustomProperties;
            }
        }

        private static void MapPositionalFields(StudentImportRow row, Student student, List<string> parts)
        {
            if (parts.Count > 1)
            {
                string text = parts[1].Trim();
                student.Gender = ParseGender(text, row.Warnings);
                if (student.Gender != Gender.Unspecified) row.Provided |= StudentImportFields.Gender;
            }
            if (parts.Count > 2)
            {
                string text = parts[2].Trim();
                if (int.TryParse(text, out int height) && height >= 80 && height <= 250)
                {
                    student.Height = height;
                    row.Provided |= StudentImportFields.Height;
                }
                else if (text.Length > 0)
                {
                    row.Warnings.Add("身高“" + text + "”超出 80-250cm，已忽略");
                }
            }
            if (parts.Count > 3)
            {
                string text = parts[3].Trim();
                if (VisionHelper.TryParse(text, out double vision))
                {
                    student.Vision = vision;
                    row.Provided |= StudentImportFields.Vision;
                }
                else if (text.Length > 0)
                {
                    row.Warnings.Add("视力“" + text + "”无效（应为 3.0–5.3 或 0.1–2.0），已忽略");
                }
            }
            if (parts.Count > 4)
            {
                string group = Strip(parts[4].Trim());
                student.Group = group;
                if (group.Length > 0) row.Provided |= StudentImportFields.Group;
            }
            if (parts.Count > 5)
            {
                string number = Strip(parts[5].Trim());
                student.StudentNumber = number;
                if (number.Length > 0) row.Provided |= StudentImportFields.StudentNumber;
            }
            if (parts.Count > 6)
            {
                row.Provided |= StudentImportFields.IsLeader;
                string leader = parts[6].Trim();
                if (leader == "是" || leader == "1" || leader.Equals("true", StringComparison.OrdinalIgnoreCase))
                    student.IsLeader = true;
            }
            if (parts.Count > 7)
            {
                string text = parts[7].Trim();
                if (int.TryParse(text, out int grade) && grade >= 0 && grade <= 100)
                {
                    student.Grade = grade;
                    row.Provided |= StudentImportFields.Grade;
                }
                else if (text.Length > 0)
                {
                    row.Warnings.Add("成绩“" + text + "”超出 0-100，已忽略");
                }
            }
            if (parts.Count > 8)
            {
                string notes = Strip(parts[8]);
                student.Notes = notes;
                if (notes.Length > 0) row.Provided |= StudentImportFields.Notes;
            }
        }

        private static bool LooksLikeTitleRow(List<string> parts)
        {
            if (parts == null) return false;
            int nonEmpty = 0;
            string first = "";
            foreach (string part in parts)
            {
                string text = (part ?? "").Trim();
                if (text.Length == 0) continue;
                if (nonEmpty == 0) first = text;
                nonEmpty++;
            }
            if (nonEmpty == 0) return false;
            if (nonEmpty == 1) return true;
            return first.Contains("班级") || first.Contains("班") || first.Contains("年级")
                || first.Contains("名单") || first.Contains("花名册") || first.Contains("学生")
                || first.Contains("成绩表") || first.Contains("座位表");
        }

        private static ColumnMap DetectHeaderInFollowingRecords(List<string> records,
            int startIndex, char separator)
        {
            for (int i = startIndex; i < records.Count; i++)
            {
                string line = (records[i] ?? "").Trim();
                if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                bool unbalanced = HasUnbalancedQuotes(line, separator);
                ColumnMap detected = DetectHeader(SplitLine(line, separator, unbalanced));
                return detected;
            }
            return null;
        }

        private static ColumnMap DetectHeader(List<string> parts)
        {
            ColumnMap map = null;
            for (int i = 0; i < parts.Count; i++)
            {
                string key = NormalizeHeaderKey(parts[i]);
                if (key.Length == 0) continue;
                if (key == "姓名" || key == "name")
                {
                    map ??= new ColumnMap();
                    map.Name = i;
                }
                else if (key == "性别" || key == "gender" || key == "sex")
                {
                    map ??= new ColumnMap();
                    map.Gender = i;
                }
                else if (key == "身高" || key == "height")
                {
                    map ??= new ColumnMap();
                    map.Height = i;
                }
                else if (key == "视力" || key == "vision")
                {
                    map ??= new ColumnMap();
                    map.Vision = i;
                }
                else if (key == "小组" || key == "组" || key == "group")
                {
                    map ??= new ColumnMap();
                    map.Group = i;
                }
                else if (key == "学号" || key == "编号" || key == "number" || key == "no" || key == "id")
                {
                    map ??= new ColumnMap();
                    map.Number = i;
                }
                else if (key == "班干部" || key == "干部" || key == "leader")
                {
                    map ??= new ColumnMap();
                    map.Leader = i;
                }
                else if (key == "成绩" || key == "分数" || key == "grade" || key == "score")
                {
                    map ??= new ColumnMap();
                    map.Grade = i;
                }
                else if (key == "备注" || key == "说明" || key == "notes" || key == "remark")
                {
                    map ??= new ColumnMap();
                    map.Notes = i;
                }
            }
            // 只有识别出“姓名”列才视为表头，否则按位置解析（避免把学生姓名当表头吞掉）。
            if (map != null && map.Name >= 0)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    string key = NormalizeHeaderKey(parts[i]);
                    if (key.Length == 0 || IsKnownHeaderKey(key) || key == "序号" || key == "座位") continue;
                    string propertyName = Strip((parts[i] ?? "").Trim().TrimStart('\uFEFF'));
                    if (string.IsNullOrWhiteSpace(propertyName)) continue;
                    string unique = propertyName;
                    int suffix = 2;
                    while (map.CustomProperties.Values.Contains(unique, StringComparer.OrdinalIgnoreCase))
                        unique = propertyName + suffix++;
                    map.CustomProperties[i] = unique;
                }
            }
            return map != null && map.Name >= 0 ? map : null;
        }

        private static bool IsKnownHeaderKey(string key)
        {
            return key == "姓名" || key == "name" || key == "性别" || key == "gender" || key == "sex"
                || key == "身高" || key == "height" || key == "视力" || key == "vision"
                || key == "小组" || key == "组" || key == "group" || key == "学号" || key == "编号"
                || key == "number" || key == "no" || key == "id" || key == "班干部" || key == "干部"
                || key == "leader" || key == "成绩" || key == "分数" || key == "grade" || key == "score"
                || key == "备注" || key == "说明" || key == "notes" || key == "remark";
        }

        /// <summary>表头去掉单位后缀，例如导出文件里的“身高(cm)”应识别为“身高”。</summary>
        private static string NormalizeHeaderKey(string text)
        {
            string key = (text ?? "").Trim().ToLowerInvariant();
            if (key.Length > 0 && key[0] == '\uFEFF') key = key[1..].Trim();
            int unit = key.IndexOfAny(new char[] { '(', '（' });
            if (unit > 0) key = key[..unit].Trim();
            return key;
        }

        private static string Get(List<string> parts, int index)
        {
            if (index < 0 || index >= parts.Count) return "";
            return parts[index] ?? "";
        }

        /// <summary>
        /// 还原导出时为防止公式注入而加的单引号前缀。
        /// 原值本身以单引号开头时导出端会再加一个（''…），这里只去掉一层。
        /// </summary>
        public static string Strip(string text)
        {
            string value = (text ?? "").Trim();
            if (value.Length > 1 && value[0] == '\''
                && (value[1] == '\'' || "=+-@\t".IndexOf(value[1]) >= 0))
                return value[1..].Trim();
            return value;
        }

        public static Gender ParseGender(string text)
        {
            return ParseGender(text, null);
        }

        public static Gender ParseGender(string text, List<string> warnings)
        {
            string t = (text ?? "").Trim().ToLowerInvariant();
            // 空值或无法识别的值保持“未填写”，不要默认成“其他”。
            if (t.Length == 0) return Gender.Unspecified;
            // 导出文件或用户表格中常见的“未填写”标记按未填写处理，不产生无意义警告。
            if (t == "未填" || t == "未填写" || t == "未指定" || t == "unspecified" || t == "unknown")
                return Gender.Unspecified;
            if (t == "女" || t == "f" || t == "female" || t == "2") return Gender.Female;
            if (t == "男" || t == "m" || t == "male" || t == "1") return Gender.Male;
            if (t == "其他" || t == "o" || t == "other") return Gender.Other;
            warnings?.Add("性别“" + text.Trim() + "”无法识别，已忽略");
            return Gender.Unspecified;
        }

        public static List<string> SplitLine(string line, char separator)
        {
            return SplitLine(line, separator, false);
        }

        /// <summary>
        /// 按分隔符拆分一行字段。只有字段起始处的双引号才开启引用字段；
        /// ignoreQuotes 为 true 时把引号全部当作普通字符（用于引号不成对的损坏文本）。
        /// </summary>
        public static List<string> SplitLine(string line, char separator, bool ignoreQuotes)
        {
            List<string> fields = [];
            StringBuilder current = new();
            bool inQuotes = false;
            bool fieldStart = true;
            for (int i = 0; i < line.Length; i++)
            {
                char ch = line[i];
                if (inQuotes)
                {
                    if (ch == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"')
                        {
                            current.Append('"');
                            i++;
                        }
                        else
                        {
                            inQuotes = false;
                        }
                    }
                    else
                    {
                        current.Append(ch);
                    }
                }
                else if (!ignoreQuotes && ch == '"' && fieldStart)
                {
                    inQuotes = true;
                    fieldStart = false;
                }
                else if (ch == separator)
                {
                    fields.Add(current.ToString());
                    current.Length = 0;
                    fieldStart = true;
                }
                else
                {
                    current.Append(ch);
                    if (!char.IsWhiteSpace(ch)) fieldStart = false;
                }
            }
            fields.Add(current.ToString());
            return fields;
        }

        public static string[] ReadLines(string path)
        {
            const long MaxImportFileBytes = 32L * 1024 * 1024;
            long fileLength;
            try
            {
                fileLength = new FileInfo(path).Length;
            }
            catch (Exception ex) when (ClassFileService.IsFileAccessException(ex))
            {
                throw new FriendlyFileIOException(ClassFileService.DescribeFileError(ex, "读取名单文件", path), ex);
            }
            if (fileLength > MaxImportFileBytes)
                throw new InvalidDataException("名单文件过大（超过 32 MB），请拆分后再导入。");

            byte[] bytes;
            try
            {
                bytes = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ClassFileService.IsFileAccessException(ex))
            {
                throw new FriendlyFileIOException(ClassFileService.DescribeFileError(ex, "读取名单文件", path), ex);
            }
            Encoding encoding;
            if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            {
                encoding = Encoding.Unicode;
            }
            else if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            {
                encoding = Encoding.BigEndianUnicode;
            }
            else if (bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                encoding = new UTF8Encoding(false);
            }
            else
            {
                // 无 BOM 时先按严格 UTF-8 校验，失败再退回系统默认编码（通常为 GBK）。
                try
                {
                    new UTF8Encoding(false, true).GetCharCount(bytes);
                    encoding = new UTF8Encoding(false);
                }
                catch (DecoderFallbackException)
                {
                    try
                    {
                        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
                        encoding = Encoding.GetEncoding(936);
                    }
                    catch
                    {
                        encoding = new UTF8Encoding(false);
                    }
                }
            }
            string text = encoding.GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
            return text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        }
    }
}
