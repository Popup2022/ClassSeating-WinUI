using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 学生列表的一行轻量数据模型：只保存学生引用、序号与座位文本，不创建任何 UI 元素。
    /// Context 由页面传入渲染上下文（虚拟化行控件在绑定时读取）。
    /// </summary>
    public sealed class StudentRowData
    {
        public Student Student { get; init; }
        public int Index { get; init; }
        public string SeatText { get; init; }
        public bool HasSeat { get; init; }
        public object Context { get; init; }
    }

    /// <summary>学生列表虚拟化行模型投影（与页面筛选/排序后的顺序一一对应）。</summary>
    public static class StudentRowProjection
    {
        public static List<StudentRowData> Build(IReadOnlyList<Student> orderedStudents,
            IReadOnlyDictionary<string, string> seats, object context = null)
        {
            List<StudentRowData> rows = new(orderedStudents?.Count ?? 0);
            if (orderedStudents == null) return rows;
            for (int i = 0; i < orderedStudents.Count; i++)
            {
                Student student = orderedStudents[i];
                string seat = null;
                bool hasSeat = seats != null && seats.TryGetValue(student.Id, out seat);
                rows.Add(new StudentRowData
                {
                    Student = student,
                    Index = i + 1,
                    SeatText = hasSeat ? seat : "未入座",
                    HasSeat = hasSeat,
                    Context = context
                });
            }
            return rows;
        }
    }
}
