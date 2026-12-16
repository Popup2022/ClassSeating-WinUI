using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 规则编辑器选择器下拉选项辅助：打开旧规则时保留其引用的失效值，
    /// 避免小组被重命名/删除后下拉框静默落到第一个小组，保存时误改规则作用对象。
    /// </summary>
    public static class RuleSelectorOptions
    {
        public static List<string> BuildGroupOptions(IEnumerable<Student> students, string seedValue)
        {
            List<string> groups = [];
            if (students != null)
            {
                foreach (Student student in students)
                {
                    if (student == null) continue;
                    string group = student.Group ?? "";
                    if (!groups.Contains(group)) groups.Add(group);
                }
            }
            if (groups.Count == 0) groups.Add("");
            string seed = seedValue ?? "";
            if (seed.Length > 0 && !groups.Contains(seed)) groups.Add(seed);
            return groups;
        }

        public static int IndexOfGroup(IReadOnlyList<string> groups, string seedValue)
        {
            if (groups == null || groups.Count == 0) return 0;
            string seed = seedValue ?? "";
            if (seed.Length == 0) return 0;
            for (int i = 0; i < groups.Count; i++)
                if (string.Equals(groups[i] ?? "", seed, StringComparison.Ordinal)) return i;
            return 0;
        }
    }
}
