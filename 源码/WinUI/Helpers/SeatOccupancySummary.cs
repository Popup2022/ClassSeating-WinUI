using System;
using System.Text;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 统计页、可打印座位表与状态栏共用的座位占用口径：
    /// 已入座包含停在用座位上的学生（旧/异常数据）；可用容量 = 有效座位 + 停在用但仍有学生的座位；
    /// 空座只统计空着的有效座位，因此始终满足 可用容量 - 已入座 = 空座。
    /// </summary>
    public readonly struct SeatOccupancySummary
    {
        public int StudentCount { get; }
        public int ActiveSeats { get; }
        public int Seated { get; }
        public int OccupiedActive { get; }
        public int InactiveOccupied { get; }
        public int Capacity { get; }
        public int Empty { get; }
        public int Unseated { get; }

        private SeatOccupancySummary(int studentCount, int activeSeats, int seated, int occupiedActive)
        {
            studentCount = Math.Max(0, studentCount);
            activeSeats = Math.Max(0, activeSeats);
            seated = Math.Max(0, seated);
            occupiedActive = Math.Max(0, Math.Min(occupiedActive, seated));
            if (activeSeats > 0) occupiedActive = Math.Min(occupiedActive, activeSeats);
            StudentCount = studentCount;
            ActiveSeats = activeSeats;
            Seated = seated;
            OccupiedActive = occupiedActive;
            InactiveOccupied = Math.Max(0, seated - occupiedActive);
            Capacity = activeSeats + InactiveOccupied;
            Empty = Math.Max(0, activeSeats - occupiedActive);
            Unseated = Math.Max(0, studentCount - seated);
        }

        public static SeatOccupancySummary From(Classroom room, int studentCount)
        {
            if (room == null) return FromUsage(0, 0, 0, studentCount);
            room.GetSeatUsage(out int activeSeats, out int seated, out int occupiedActive);
            return FromUsage(activeSeats, seated, occupiedActive, studentCount);
        }

        public static SeatOccupancySummary FromUsage(int activeSeats, int seatedStudents,
            int occupiedActiveSeats, int studentCount)
        {
            return new SeatOccupancySummary(studentCount, activeSeats, seatedStudents, occupiedActiveSeats);
        }

        /// <summary>
        /// 教室布局摘要：沿用统计页/可打印座位表口径；存在停在用座位上的学生时补充停用占用与可用容量，
        /// 避免“已入座 + 空余”大于有效座位数时看起来自相矛盾。
        /// </summary>
        public string FormatClassroomSummary(int rows, int columns, string podiumDirectionText)
        {
            int totalCells = Math.Max(0, rows) * Math.Max(0, columns);
            StringBuilder sb = new();
            sb.Append("共 ").Append(Math.Max(0, rows)).Append(" 排 × ").Append(Math.Max(0, columns))
                .Append(" 列，有效座位 ").Append(ActiveSeats).Append('/').Append(totalCells)
                .Append("，已入座 ").Append(Seated).Append(" 人，空余 ").Append(Empty).Append(" 座。");
            if (InactiveOccupied > 0)
            {
                sb.Append("\n停用座位占用 ").Append(InactiveOccupied)
                    .Append(" 人（已计入已入座与可用容量 ").Append(Capacity).Append(" 座，不计入空余）。");
            }
            sb.Append("\n讲台在").Append(string.IsNullOrEmpty(podiumDirectionText) ? "上方" : podiumDirectionText)
                .Append("。");
            return sb.ToString();
        }
    }
}
