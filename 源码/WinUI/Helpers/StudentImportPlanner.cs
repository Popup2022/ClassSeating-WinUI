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
                Student numberMatch = string.IsNullOrEmpty(number) ? null : FindByNumber(current, number);
                Student nameMatch = FindByName(current, name);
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
                        action.FinalName = MakeUniqueName(current, batchNames, name);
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
            foreach (ImportAction action in plan.Actions)
            {
                if (action.Kind == 1 && action.Row != null && action.Row.Student != null)
                {
                    Student student = action.Row.Student;
                    if (!string.IsNullOrEmpty(action.FinalName)) student.Name = action.FinalName;
                    students.Add(student);
                }
                else if (action.Kind == 2 && action.Target != null && action.Row != null)
                {
                    Student draft = action.Row.Student;
                    if (draft == null) continue;
                    // 计划生成后若发生撤销/重做，students 中已是同 Id 的活对象；
                    // 只在当前列表中解析覆盖目标，目标已不存在时不改脱钩旧对象。
                    Student target = ResolveLiveTarget(students, action.Target);
                    if (target == null) continue;
                    if (!string.IsNullOrEmpty(action.FinalName)) draft.Name = action.FinalName;
                    StudentFieldCopier.CopyEditableFields(draft, target, action.Row.Provided);
                }
            }
        }

        private static Student ResolveLiveTarget(List<Student> students, Student target)
        {
            foreach (Student student in students)
                if (ReferenceEquals(student, target)) return target;
            if (string.IsNullOrEmpty(target.Id)) return null;
            Student match = null;
            foreach (Student student in students)
            {
                if (student == null || !string.Equals(student.Id, target.Id, StringComparison.Ordinal)) continue;
                if (match != null) return null; // 重复 Id 无法唯一确定覆盖对象，宁可跳过
                match = student;
            }
            return match;
        }

        private static Student FindByNumber(List<Student> students, string number)
        {
            foreach (Student s in students)
            {
                if (s != null && string.Equals((s.StudentNumber ?? "").Trim(), number,
                    StringComparison.OrdinalIgnoreCase))
                    return s;
            }
            return null;
        }

        private static Student FindByName(List<Student> students, string name)
        {
            foreach (Student s in students)
            {
                if (s != null && string.Equals((s.Name ?? "").Trim(), name,
                    StringComparison.OrdinalIgnoreCase))
                    return s;
            }
            return null;
        }

        private static string MakeUniqueName(List<Student> students, HashSet<string> batch, string baseName)
        {
            for (int i = 2; i < 1000; i++)
            {
                string candidate = baseName + "(" + i + ")";
                if (FindByName(students, candidate) == null && !batch.Contains(candidate)) return candidate;
            }
            return baseName + "(" + Guid.NewGuid().ToString("N")[..4] + ")";
        }
    }
}
