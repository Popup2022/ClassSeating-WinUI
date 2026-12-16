using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 异步对话框/等待期间撤销、重做或应用布局会整体替换 Classroom 与学生列表；
    /// 这里按座位行列或学生 Id 取回当前模型中的活对象，避免写入已脱钩的旧引用。
    /// </summary>
    public static class LiveReferenceResolver
    {
        public static Seat ResolveSeat(Classroom room, Seat seat)
        {
            if (room == null || room.Seats == null || seat == null) return null;
            int row = seat.Row;
            int column = seat.Column;
            if (row < 0 || row >= room.Rows || column < 0 || column >= room.Columns) return null;
            return room.Seats[row, column];
        }

        public static Student ResolveStudent(IEnumerable<Student> students, Student student)
        {
            return student == null ? null : ResolveStudent(students, student.Id);
        }

        public static Student ResolveStudent(IEnumerable<Student> students, string id)
        {
            if (students == null || string.IsNullOrEmpty(id)) return null;
            foreach (Student candidate in students)
            {
                if (candidate != null && string.Equals(candidate.Id, id, System.StringComparison.Ordinal))
                    return candidate;
            }
            return null;
        }
    }
}
