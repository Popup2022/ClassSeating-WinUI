using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    public readonly struct StudentSeatPosition
    {
        public StudentSeatPosition(int row, int column, bool isActive = true)
        {
            Row = row;
            Column = column;
            IsActive = isActive;
        }

        public int Row { get; }
        public int Column { get; }
        public bool IsActive { get; }
        public int Rank => Row * 1000 + Column;

        public string FormatText()
        {
            string text = (Row + 1) + "排" + (Column + 1) + "列";
            // 与报告/可打印座位表/CSV 一致：停在用座位上的学生仍保留座位文本，但明确标注“已停用”，不能静默当作正常入座。
            return IsActive ? text : text + "（已停用）";
        }
    }

    /// <summary>
    /// 学生页使用的单份座位映射：一次扫描教室得到 学生Id → (排,列)，
    /// 替代原来的“座位文本字典 + int[] 坐标字典”两份映射与逐学生数组分配；
    /// 座位文本按需由坐标格式化，过滤、按座位排序与导出共用同一口径。
    /// </summary>
    public sealed class StudentSeatMap
    {
        public const int UnseatedRank = 999999;

        private readonly Dictionary<string, StudentSeatPosition> _positions;

        private StudentSeatMap(int capacity)
        {
            _positions = new Dictionary<string, StudentSeatPosition>(Math.Max(0, capacity));
        }

        public int Count => _positions.Count;

        public static StudentSeatMap FromClassroom(Classroom room)
        {
            if (room == null) return new StudentSeatMap(0);
            int rows = Math.Max(0, room.Rows);
            int columns = Math.Max(0, room.Columns);
            StudentSeatMap map = new(rows * columns);
            Seat[,] seats = room.Seats;
            if (seats == null) return map;
            int seatRows = seats.GetLength(0);
            int seatColumns = seats.GetLength(1);
            for (int r = 0; r < rows && r < seatRows; r++)
            {
                for (int c = 0; c < columns && c < seatColumns; c++)
                {
                    Seat seat = seats[r, c];
                    Student student = seat == null ? null : seat.Student;
                    if (student == null || student.Id == null) continue;
                    // 与旧实现一致：同一学生 Id 出现多次时后扫描到的座位覆盖先前的记录。
                    map._positions[student.Id] = new StudentSeatPosition(r, c, seat.IsActive);
                }
            }
            return map;
        }

        public bool Contains(string studentId)
        {
            return studentId != null && _positions.ContainsKey(studentId);
        }

        public bool TryGet(string studentId, out StudentSeatPosition position)
        {
            if (studentId != null && _positions.TryGetValue(studentId, out position)) return true;
            position = default;
            return false;
        }

        public bool TryGetText(string studentId, out string text)
        {
            if (TryGet(studentId, out StudentSeatPosition position))
            {
                text = position.FormatText();
                return true;
            }
            text = null;
            return false;
        }

        public string GetText(string studentId)
        {
            return TryGetText(studentId, out string text) ? text : "";
        }

        public string GetTextOrUnseated(string studentId)
        {
            return TryGetText(studentId, out string text) ? text : "未入座";
        }

        public int GetRank(string studentId)
        {
            return TryGet(studentId, out StudentSeatPosition position) ? position.Rank : UnseatedRank;
        }
    }
}
