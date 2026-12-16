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
        private StudentSeatMap _seatMap;
        private string _seatText;
        private bool _seatTextResolved;

        public Student Student { get; init; }
        public int Index { get; init; }
        public bool HasSeat { get; init; }
        public object Context { get; init; }

        /// <summary>
        /// 座位文本按需生成并缓存：大班级虚拟化列表只读取可见行的文本，
        /// 避免每次筛选/座位刷新为全部 3600 行预先拼接座位字符串。
        /// </summary>
        public string SeatText
        {
            get
            {
                if (_seatTextResolved) return _seatText;
                _seatTextResolved = true;
                if (!HasSeat)
                {
                    _seatText = "未入座";
                    return _seatText;
                }
                _seatText = _seatMap != null && _seatMap.TryGetText(Student?.Id, out string text)
                    ? text : "未入座";
                return _seatText;
            }
        }

        internal string InitialSeatText
        {
            init
            {
                _seatText = value;
                _seatTextResolved = true;
            }
        }

        internal StudentSeatMap SeatMap
        {
            init { _seatMap = value; }
        }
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
                    HasSeat = hasSeat,
                    InitialSeatText = hasSeat ? seat : "未入座",
                    Context = context
                });
            }
            return rows;
        }

        /// <summary>由单份座位坐标映射构建行模型，座位文本在绑定/读取时才生成一次。</summary>
        public static List<StudentRowData> BuildFromSeatMap(IReadOnlyList<Student> orderedStudents,
            StudentSeatMap seats, object context = null)
        {
            List<StudentRowData> rows = new(orderedStudents?.Count ?? 0);
            if (orderedStudents == null) return rows;
            for (int i = 0; i < orderedStudents.Count; i++)
            {
                Student student = orderedStudents[i];
                bool hasSeat = seats != null && seats.Contains(student.Id);
                rows.Add(new StudentRowData
                {
                    Student = student,
                    Index = i + 1,
                    HasSeat = hasSeat,
                    SeatMap = hasSeat ? seats : null,
                    Context = context
                });
            }
            return rows;
        }
    }
}
