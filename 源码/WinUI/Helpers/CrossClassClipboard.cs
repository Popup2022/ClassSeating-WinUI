using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>跨班级复制的载荷（规则 / 学生）。</summary>
    public class RuleTransferPackage
    {
        public string Kind { get; set; }
        public int Version { get; set; }
        public List<SeatingRule> Rules { get; set; }
        public List<Student> Students { get; set; }

        public RuleTransferPackage()
        {
            Rules = [];
            Students = [];
        }
    }

    /// <summary>
    /// 跨班复制：JSON 剪贴板载荷，导入时重建 Id 与父子引用，避免串班。
    /// </summary>
    public static class CrossClassClipboard
    {
        public const string Kind = "ClassSeating.Transfer";

        // 未填写的视力用 NaN 表示，需要显式允许命名的浮点字面量，否则序列化会抛异常。
        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = false,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        public static string BuildJson(List<SeatingRule> rules, List<Student> students)
        {
            RuleTransferPackage package = new RuleTransferPackage();
            package.Kind = Kind;
            package.Version = 1;
            if (rules != null) package.Rules = rules;
            if (students != null) package.Students = students;
            return JsonSerializer.Serialize(package, JsonOptions);
        }

        public static RuleTransferPackage Read(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            string json = text.Trim();
            int start = json.IndexOf('{');
            if (start < 0) return null;
            // 剪贴板内容可能带有前缀/后缀说明（或代码围栏），必须只截取第一个完整的 JSON 对象。
            string payload = ExtractFirstJsonObject(json, start);
            if (payload == null) return null;
            try
            {
                RuleTransferPackage package = JsonSerializer.Deserialize<RuleTransferPackage>(payload, JsonOptions);
                if (package == null) return null;
                if (!string.Equals(package.Kind, Kind, StringComparison.Ordinal)) return null;
                if (package.Version != 1) return null;
                if (package.Rules == null) package.Rules = [];
                if (package.Students == null) package.Students = [];
                return package;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>从 start 指向的 '{' 起读取一个完整 JSON 对象，忽略其后的说明文字。</summary>
        private static string ExtractFirstJsonObject(string text, int start)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(text.Substring(start));
                Utf8JsonReader reader = new(bytes, new JsonReaderOptions
                {
                    CommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
                if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return null;
                while (reader.Read())
                {
                    if (reader.TokenType == JsonTokenType.EndObject && reader.CurrentDepth == 0)
                    {
                        int length = checked((int)reader.BytesConsumed);
                        if (length <= 0 || length > bytes.Length) return null;
                        return Encoding.UTF8.GetString(bytes, 0, length);
                    }
                }
                return null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// 导入跨班学生：重新分配 Id，并按源学生实际填写的字段生成覆盖掩码，
        /// 避免用“未填写”的默认值清空目标班同名学生已有的信息。
        /// </summary>
        public static List<StudentImportRow> ImportStudents(List<Student> source)
        {
            List<StudentImportRow> result = [];
            if (source == null) return result;
            foreach (Student student in source)
            {
                if (student == null) continue;
                student.Id = Guid.NewGuid().ToString("N");
                StudentImportFields provided = StudentImportFields.Name;
                // IsLeader=false / 空自定义属性是未填写的默认值，不能因覆盖同名学生而清空目标班信息。
                if (student.IsLeader) provided |= StudentImportFields.IsLeader;
                if (student.CustomProperties != null && student.CustomProperties.Count > 0)
                    provided |= StudentImportFields.CustomProperties;
                if (!string.IsNullOrEmpty(student.StudentNumber)) provided |= StudentImportFields.StudentNumber;
                if (student.HasGender) provided |= StudentImportFields.Gender;
                if (student.HasHeight) provided |= StudentImportFields.Height;
                if (student.HasVision) provided |= StudentImportFields.Vision;
                if (!string.IsNullOrEmpty(student.Group)) provided |= StudentImportFields.Group;
                if (student.HasGrade) provided |= StudentImportFields.Grade;
                if (!string.IsNullOrEmpty(student.Notes)) provided |= StudentImportFields.Notes;
                result.Add(new StudentImportRow
                {
                    LineNumber = result.Count + 1,
                    Raw = student.Name ?? "",
                    Student = student,
                    Error = string.IsNullOrWhiteSpace(student.Name) ? "缺少姓名" : null,
                    Provided = provided
                });
            }
            return result;
        }

        /// <summary>
        /// 提示语里的规则称谓：未命名规则按动作名显示，与规则列表同口径。
        /// 直接用 rule.Name 会让提示渲染成 规则“”，用户看不出说的是哪一条。
        /// </summary>
        private static string RuleLabel(SeatingRule rule)
        {
            return RuleTree.DisplayName(rule);
        }

        /// <summary>
        /// 导入规则：全部生成新 Id、重映射父子关系，并清除目标班不存在的学生引用。
        /// 无法确定作用对象的规则保留但停用，交由用户重新选择，不按姓名猜测映射。
        /// </summary>
        public static List<SeatingRule> ImportRules(List<SeatingRule> source,
            ICollection<string> validStudentIds, List<string> warnings,
            ICollection<string> validFolderIds = null)
        {
            List<SeatingRule> result = [];
            if (source == null) return result;
            Dictionary<string, string> idMap = new Dictionary<string, string>();
            foreach (SeatingRule rule in source)
            {
                if (rule == null) continue;
                string newId = Guid.NewGuid().ToString("N");
                if (!string.IsNullOrEmpty(rule.Id)) idMap[rule.Id] = newId;
                rule.Id = newId;
                result.Add(rule);
            }
            Dictionary<string, SeatingRule> byId = [];
            foreach (SeatingRule rule in result)
                if (!string.IsNullOrEmpty(rule.Id)) byId[rule.Id] = rule;

            foreach (SeatingRule rule in result)
            {
                if (rule.ChildRuleIds != null)
                {
                    List<string> mapped = [];
                    HashSet<string> seenChildren = new(StringComparer.Ordinal);
                    bool invalidReference = false;
                    foreach (string childId in rule.ChildRuleIds)
                    {
                        string newChild;
                        if (childId == null || !idMap.TryGetValue(childId, out newChild))
                        {
                            warnings?.Add("规则“" + RuleLabel(rule) + "”的子规则之一不在复制内容中，已移除该引用。");
                            continue;
                        }
                        if (newChild == rule.Id)
                        {
                            // 自引用：原样保留会让规则组把自己当子规则，导致整组静默失效。
                            invalidReference = true;
                            warnings?.Add("规则组“" + RuleLabel(rule) + "”包含自引用的子规则，已移除；该规则组将按未满足处理。");
                            continue;
                        }
                        if (!seenChildren.Add(newChild))
                        {
                            warnings?.Add("规则组“" + RuleLabel(rule) + "”包含重复的子规则引用，已去重。");
                            continue;
                        }
                        mapped.Add(newChild);
                    }
                    rule.ChildRuleIds = mapped;
                    if (invalidReference) rule.HasInvalidCompositeReferences = true;
                }
            }

            BreakImportedCycles(result, byId, warnings);

            foreach (SeatingRule rule in result)
            {
                if (!rule.IsComposite && !RuleTree.IsCompositeType(rule.RuleType)) continue;
                if (rule.ChildRuleIds == null || rule.ChildRuleIds.Count == 0)
                {
                    rule.IsEnabled = false;
                    warnings?.Add("规则组“" + RuleLabel(rule) + "”导入后没有有效子规则，已停用，请重新选择。");
                }
            }

            // 规则架引用属于源班级，目标班没有同 ID 的规则架时必须清除，不能留下悬空 FolderId。
            if (validFolderIds != null)
            {
                HashSet<string> folders = new(StringComparer.Ordinal);
                foreach (string folderId in validFolderIds)
                    if (!string.IsNullOrEmpty(folderId)) folders.Add(folderId);
                foreach (SeatingRule rule in result)
                {
                    if (string.IsNullOrEmpty(rule.FolderId)) continue;
                    if (folders.Contains(rule.FolderId)) continue;
                    warnings?.Add("规则“" + RuleLabel(rule) + "”所属规则架在目标班级不存在，已移出规则架。");
                    rule.FolderId = "";
                }
            }

            HashSet<string> referencedChildren = [];
            foreach (SeatingRule rule in result)
            {
                if (rule.ChildRuleIds == null) continue;
                foreach (string childId in rule.ChildRuleIds)
                    if (!string.IsNullOrEmpty(childId)) referencedChildren.Add(childId);
            }
            foreach (SeatingRule rule in result)
            {
                if (rule.Usage != RuleUsage.SubRuleOnly || referencedChildren.Contains(rule.Id)) continue;
                rule.Usage = RuleUsage.Standalone;
                warnings?.Add("规则“" + RuleLabel(rule) + "”的父规则未包含在复制内容中，已改为独立规则。");
            }

            foreach (SeatingRule rule in result)
            {
                List<string> keptStudents = [];
                int removedStudents = 0;
                Dictionary<string, string> validIds = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                if (validStudentIds != null)
                {
                    foreach (string id in validStudentIds)
                    {
                        if (!string.IsNullOrEmpty(id) && !validIds.ContainsKey(id)) validIds[id] = id;
                    }
                }
                if (rule.StudentIds != null)
                {
                    foreach (string studentId in rule.StudentIds)
                    {
                        string canonical;
                        if (!string.IsNullOrEmpty(studentId) && validIds.TryGetValue(studentId, out canonical)
                            && !keptStudents.Contains(canonical))
                            keptStudents.Add(canonical);
                        else
                            removedStudents++;
                    }
                }
                rule.StudentIds = keptStudents;
                if (removedStudents > 0 && warnings != null)
                    warnings.Add("规则“" + RuleLabel(rule) + "”已移除 " + removedStudents + " 个目标班不存在的学生引用。");

                if (rule.IsComposite || rule.StudentSelector != StudentSelectorType.Individual) continue;
                RuleTypeInfo info = RuleCatalog.Get(rule.GetEffectiveType());
                bool needsPair = info != null && info.Subject == RuleSubjectKind.StudentPair;
                if (keptStudents.Count == 0 || (needsPair && keptStudents.Count < 2))
                {
                    rule.IsEnabled = false;
                    if (warnings != null)
                        warnings.Add("规则“" + RuleLabel(rule) + "”的有效作用对象"
                            + (needsPair ? "不足两人" : "为空") + "，已停用，请重新选择学生。");
                }
            }
            return result;
        }

        /// <summary>跨班粘贴内容内部可能带有循环引用，断开回边并失败关闭，避免整环静默跳过。</summary>
        private static void BreakImportedCycles(List<SeatingRule> rules, Dictionary<string, SeatingRule> byId,
            List<string> warnings)
        {
            Dictionary<string, int> state = new(StringComparer.Ordinal);
            List<string> stack = [];
            foreach (SeatingRule start in rules)
            {
                if (start == null || string.IsNullOrEmpty(start.Id)) continue;
                if (!(start.IsComposite || RuleTree.IsCompositeType(start.RuleType))) continue;
                if (state.TryGetValue(start.Id, out int currentState) && currentState != 0) continue;
                Visit(start);
            }

            void Visit(SeatingRule rule)
            {
                state[rule.Id] = 1;
                stack.Add(rule.Id);
                if (rule.ChildRuleIds != null)
                {
                    for (int i = 0; i < rule.ChildRuleIds.Count;)
                    {
                        string childId = rule.ChildRuleIds[i];
                        if (string.IsNullOrEmpty(childId) || !byId.TryGetValue(childId, out SeatingRule child))
                        {
                            i++;
                            continue;
                        }
                        state.TryGetValue(child.Id, out int childState);
                        if (childState == 1)
                        {
                            int cycleStart = stack.IndexOf(child.Id);
                            for (int s = Math.Max(0, cycleStart); s < stack.Count; s++)
                                if (byId.TryGetValue(stack[s], out SeatingRule node))
                                    node.HasInvalidCompositeReferences = true;
                            rule.HasInvalidCompositeReferences = true;
                            rule.ChildRuleIds.RemoveAt(i);
                            warnings?.Add("规则组“" + RuleLabel(rule) + "”存在循环引用（“" + RuleLabel(child)
                                + "”），已断开该引用；相关规则组将按未满足处理。");
                            continue;
                        }
                        if (childState == 0 && (child.IsComposite || RuleTree.IsCompositeType(child.RuleType)))
                            Visit(child);
                        i++;
                    }
                }
                stack.RemoveAt(stack.Count - 1);
                state[rule.Id] = 2;
            }
        }
    }
}
