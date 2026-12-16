using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    public enum ImportConflictStrategy
    {
        Skip = 0,
        Overwrite = 1,
        Rename = 2
    }

    public class ImportAction
    {
        public StudentImportRow Row;
        public Student Target;      // Overwrite 时指向现有学生
        public string FinalName;
        public string Status;
        public int Kind;            // 0=跳过 1=新增 2=覆盖 3=错误
    }

    public class StudentImportPlan
    {
        public List<ImportAction> Actions = [];
        public ImportConflictStrategy Strategy;

        public int AddedCount
        {
            get { return CountKind(1); }
        }

        public int OverwrittenCount
        {
            get { return CountKind(2); }
        }

        public int SkippedCount
        {
            get { return CountKind(0) + CountKind(3); }
        }

        private int CountKind(int kind)
        {
            int count = 0;
            foreach (ImportAction action in Actions)
                if (action.Kind == kind) count++;
            return count;
        }
    }

    /// <summary>学生导入冲突计划：纯逻辑，便于在回归测试中覆盖跳过/覆盖/改名策略。</summary>
    public static class StudentImportPlanner
    {
        public static StudentImportPlan Build(List<StudentImportRow> rows, List<Student> existing,
            ImportConflictStrategy strategy)
        {
            StudentImportPlan plan = new()
            {
                Strategy = strategy
            };
            if (rows == null) return plan;

            List<Student> current = existing ?? [];
            Dictionary<string, Student> numberIndex = new(current.Count, StringComparer.OrdinalIgnoreCase);
            Dictionary<string, Student> nameIndex = new(current.Count, StringComparer.OrdinalIgnoreCase);
            foreach (Student s in current)
            {
                if (s == null) continue;
                // 与旧逐行线性查找保持同一口径：去首尾空白、忽略大小写、同名/同学号取名单中第一个。
                string existingNumber = (s.StudentNumber ?? "").Trim();
                if (existingNumber.Length > 0 && !numberIndex.ContainsKey(existingNumber))
                    numberIndex[existingNumber] = s;
                string existingName = (s.Name ?? "").Trim();
                if (!nameIndex.ContainsKey(existingName))
                    nameIndex[existingName] = s;
            }
            HashSet<string> batchNumbers = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> batchNames = new(StringComparer.OrdinalIgnoreCase);
            HashSet<string> overwrittenIds = [];

            foreach (StudentImportRow row in rows)
            {
                ImportAction action = new()
                {
                    Row = row
                };
                plan.Actions.Add(action);
                if (row == null || row.Error != null || row.Student == null)
                {
                    action.Kind = 3;
                    action.Status = "格式错误：" + (row?.Error ?? "无法解析");
                    continue;
                }

                Student draft = row.Student;
                string name = (draft.Name ?? "").Trim();
                string number = (draft.StudentNumber ?? "").Trim();
                Student numberMatch = null;
                if (!string.IsNullOrEmpty(number) && numberIndex.TryGetValue(number, out Student matchedNumber))
                    numberMatch = matchedNumber;
                Student nameMatch = nameIndex.TryGetValue(name, out Student matchedName) ? matchedName : null;
                bool numberInBatch = !string.IsNullOrEmpty(number) && batchNumbers.Contains(number);
                bool nameInBatch = !string.IsNullOrEmpty(name) && batchNames.Contains(name);

                if (numberMatch != null || numberInBatch)
                {
                    if (numberMatch != null && strategy == ImportConflictStrategy.Overwrite)
                    {
                        if (!overwrittenIds.Add(numberMatch.Id))
                        {
                            action.Kind = 0;
                            action.Status = "跳过（该学生在本次导入中出现多次）";
                        }
                        else
                        {
                            action.Kind = 2;
                            action.Target = numberMatch;
                            action.FinalName = name;
                            action.Status = "覆盖同学（学号重复，保留座位）";
                        }
                    }
                    else
                    {
                        action.Kind = 0;
                        action.Status = "跳过（学号重复）";
                    }
                }
                else if (nameMatch != null || nameInBatch)
                {
                    if (nameMatch != null && strategy == ImportConflictStrategy.Overwrite)
                    {
                        if (!overwrittenIds.Add(nameMatch.Id))
                        {
                            action.Kind = 0;
                            action.Status = "跳过（该学生在本次导入中已覆盖过）";
                        }
                        else
                        {
                            action.Kind = 2;
                            action.Target = nameMatch;
                            action.FinalName = name;
                            action.Status = "覆盖同名同学（保留座位）";
                        }
                    }
                    else if (strategy == ImportConflictStrategy.Rename)
                    {
                        action.Kind = 1;
                        action.FinalName = MakeUniqueName(nameIndex, batchNames, name);
                        action.Status = "追加并改名：" + action.FinalName;
                    }
                    else
                    {
                        action.Kind = 0;
                        action.Status = "跳过（姓名重复）";
                    }
                }
                else
                {
                    action.Kind = 1;
                    action.FinalName = name;
                    action.Status = "新增";
                }

                // 只有真正被接收的行才占用学号/姓名；被跳过的行不能妨碍后续学生导入。
                // 改名后的 FinalName 也要登记，避免同一批次生成两个“张三(2)”。
                if (action.Kind == 1 || action.Kind == 2)
                {
                    if (!string.IsNullOrEmpty(number)) batchNumbers.Add(number);
                    if (!string.IsNullOrEmpty(name)) batchNames.Add(name);
                    if (!string.IsNullOrEmpty(action.FinalName)) batchNames.Add(action.FinalName);
                }
            }
            return plan;
        }

        /// <summary>应用计划：新增学生或把字段覆盖到现有对象（保留 Id 与座位）。</summary>
        public static void Apply(StudentImportPlan plan, List<Student> students)
        {
            if (plan == null || students == null) return;
            // 覆盖定位索引延迟到第一次覆盖动作再构建：引用集合命中常见路径；
            // 仅当目标不是当前列表引用时才按需建立 Id 索引，新增动作会同步登记。
            HashSet<Student> liveRefs = null;
            Dictionary<string, Student> idIndex = null;
            foreach (ImportAction action in plan.Actions)
            {
                if (action.Kind == 1 && action.Row != null && action.Row.Student != null)
                {
                    Student student = action.Row.Student;
                    if (!string.IsNullOrEmpty(action.FinalName)) student.Name = action.FinalName;
                    students.Add(student);
                    if (liveRefs != null)
                    {
                        liveRefs.Add(student);
                        if (idIndex != null) AddIdIndexEntry(idIndex, student);
                    }
                }
                else if (action.Kind == 2 && action.Target != null && action.Row != null)
                {
                    Student draft = action.Row.Student;
                    if (draft == null) continue;
                    if (liveRefs == null)
                    {
                        liveRefs = new HashSet<Student>(students.Count, ReferenceEqualityComparer.Instance);
                        foreach (Student live in students)
                            if (live != null) liveRefs.Add(live);
                    }
                    // 计划生成后若发生撤销/重做，students 中已是同 Id 的活对象；
                    // 只在当前列表中解析覆盖目标，目标已不存在时不改脱钩旧对象。
                    Student target = null;
                    if (liveRefs.Contains(action.Target))
                    {
                        target = action.Target;
                    }
                    else if (!string.IsNullOrEmpty(action.Target.Id))
                    {
                        if (idIndex == null)
                        {
                            idIndex = new Dictionary<string, Student>(
                                Math.Min(students.Count, 1024), StringComparer.Ordinal);
                            foreach (Student live in students)
                                AddIdIndexEntry(idIndex, live);
                        }
                        // 值为 null 表示同 Id 出现多次，无法唯一确定覆盖对象，与旧扫描一致跳过。
                        if (idIndex.TryGetValue(action.Target.Id, out Student match)) target = match;
                    }
                    if (target == null) continue;
                    if (!string.IsNullOrEmpty(action.FinalName)) draft.Name = action.FinalName;
                    StudentFieldCopier.CopyEditableFields(draft, target, action.Row.Provided);
                }
            }
        }

        private static void AddIdIndexEntry(Dictionary<string, Student> idIndex, Student student)
        {
            if (student == null) return;
            string id = student.Id;
            if (string.IsNullOrEmpty(id)) return;
            if (idIndex.TryGetValue(id, out Student existing))
            {
                if (existing != null) idIndex[id] = null;
            }
            else
            {
                idIndex[id] = student;
            }
        }

        private static string MakeUniqueName(Dictionary<string, Student> nameIndex,
            HashSet<string> batch, string baseName)
        {
            for (int i = 2; i < 1000; i++)
            {
                string candidate = baseName + "(" + i + ")";
                if (!nameIndex.ContainsKey(candidate) && !batch.Contains(candidate)) return candidate;
            }
            return baseName + "(" + Guid.NewGuid().ToString("N")[..4] + ")";
        }
    }

    /// <summary>导入预览筛选：全部 / 问题行（错误+警告）/ 冲突行（跳过+覆盖）。</summary>
    public enum ImportPreviewFilter
    {
        All = 0,
        Issues = 1,
        Conflicts = 2
    }

    /// <summary>导入预览的一行只读投影（不引用可变的计划/导入行）。</summary>
    public sealed class ImportPreviewRow
    {
        public int LineNumber { get; set; }
        public int Kind { get; set; }
        public string Status { get; set; }
        public string Text { get; set; }
        public string TooltipText { get; set; }
        public bool HasError { get; set; }
        public bool HasWarning { get; set; }
        public bool IsConflict { get; set; }
    }

    /// <summary>导入预览的只读展示结果：可见行、计数、截断标记与摘要文案。</summary>
    public sealed class ImportPreviewView
    {
        public List<ImportPreviewRow> VisibleRows { get; } = [];
        public int TotalCount { get; set; }
        public int FilteredCount { get; set; }
        public int Limit { get; set; }
        public bool Truncated { get; set; }
        public ImportPreviewFilter Filter { get; set; }
        public int AddedCount { get; set; }
        public int OverwrittenCount { get; set; }
        public int SkippedCount { get; set; }
        public int WarningRows { get; set; }
        public string FilterSummary { get; set; } = "";
        public string CountSummary { get; set; } = "";
        public string SummaryText { get; set; } = "";
    }

    /// <summary>
    /// 导入预览的纯展示逻辑：按筛选条件投影可见行并生成完整悬停文本与截断提示。
    /// 只读取 StudentImportPlan，不修改计划、ImportAction 或 StudentImportRow；实际导入始终使用完整计划。
    /// </summary>
    public static class ImportPreviewPresenter
    {
        public const int DefaultLimit = 300;

        public static ImportPreviewView Build(StudentImportPlan plan, ImportPreviewFilter filter = ImportPreviewFilter.All,
            int limit = DefaultLimit)
        {
            ImportPreviewView view = new()
            {
                Filter = filter,
                Limit = Math.Max(0, limit)
            };

            List<ImportAction> actions = plan?.Actions ?? [];
            view.TotalCount = actions.Count;
            view.AddedCount = plan?.AddedCount ?? 0;
            view.OverwrittenCount = plan?.OverwrittenCount ?? 0;
            view.SkippedCount = plan?.SkippedCount ?? 0;
            int warningRows = 0;
            foreach (ImportAction action in actions)
            {
                if (action?.Row?.Warnings == null || action.Row.Warnings.Count == 0) continue;
                warningRows++;
            }
            view.WarningRows = warningRows;

            int filtered = 0;
            foreach (ImportAction action in actions)
            {
                if (action == null) continue;
                StudentImportRow row = action.Row;
                bool hasError = row?.Error != null || action.Kind == 3;
                bool hasWarning = row?.Warnings != null && row.Warnings.Count > 0;
                bool isConflict = action.Kind == 0 || action.Kind == 2;
                bool matches = filter switch
                {
                    ImportPreviewFilter.Issues => hasError || hasWarning,
                    ImportPreviewFilter.Conflicts => isConflict,
                    _ => true
                };
                if (!matches) continue;
                filtered++;
                if (view.VisibleRows.Count >= view.Limit) continue;

                int lineNumber = row?.LineNumber ?? 0;
                string text = "第 " + lineNumber + " 行 · " + (action.Status ?? "")
                    + (row == null || row.Student == null || row.Error != null
                        ? "" : " · " + (row.Student.Name ?? ""))
                    + (hasWarning
                        ? "（警告：" + string.Join("；", row.Warnings) + "）" : "");
                view.VisibleRows.Add(new ImportPreviewRow
                {
                    LineNumber = lineNumber,
                    Kind = action.Kind,
                    Status = action.Status ?? "",
                    Text = text,
                    TooltipText = text,
                    HasError = hasError,
                    HasWarning = hasWarning,
                    IsConflict = isConflict
                });
            }

            view.FilteredCount = filtered;
            view.Truncated = filtered > view.VisibleRows.Count;
            int shown = view.VisibleRows.Count;
            if (view.TotalCount == 0)
            {
                view.FilterSummary = "共 0 条";
            }
            else if (filter == ImportPreviewFilter.All)
            {
                view.FilterSummary = view.Truncated
                    ? "共 " + view.TotalCount + " 条，显示前 " + shown + " 条（导入仍按全部 " + view.TotalCount + " 行处理）"
                    : "共 " + view.TotalCount + " 条";
            }
            else
            {
                view.FilterSummary = view.Truncated
                    ? "筛选后 " + view.FilteredCount + " 条，显示前 " + shown + " 条，共 " + view.TotalCount
                        + " 条（导入仍按全部 " + view.TotalCount + " 行处理）"
                    : "筛选后 " + view.FilteredCount + " 条，共 " + view.TotalCount + " 条";
            }
            view.CountSummary = "新增 " + view.AddedCount + " 人 · 覆盖 " + view.OverwrittenCount
                + " 人 · 跳过/无法导入 " + view.SkippedCount + " 行"
                + (view.WarningRows > 0 ? " · " + view.WarningRows + " 行有警告" : "");
            view.SummaryText = view.CountSummary + " · " + view.FilterSummary;
            return view;
        }
    }
}
