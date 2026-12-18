using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 统计页各座位分布区块的单次全表扫描结果：顶部占用、每排分布、小组分布、性别/视力/身高
    /// 共用同一份座位与学生口径，避免一次刷新重复扫描整张座位表，并在停在用座位上的学生、
    /// 空座、未入座、字段未填写等边界上保持一致。
    /// </summary>
    public sealed class StatsSeatBreakdown
    {
        public const string UngroupedName = "(未分组)";
        public const int VisionBandCount = 4;
        public const int HeightBucketCount = 5;

        public int Rows { get; private set; }
        public int Columns { get; private set; }
        public SeatOccupancySummary Occupancy { get; private set; }
        public int[] RowSeated { get; private set; } = [];
        public int[] RowCapacity { get; private set; } = [];
        public int EmptyActiveSeats { get; private set; }
        public int Male { get; private set; }
        public int Female { get; private set; }
        public int Other { get; private set; }
        public int UnknownGender { get; private set; }
        public int VisionCounted { get; private set; }
        public int VisionMissing { get; private set; }
        public int[] VisionBands { get; private set; } = [];
        public int HeightCounted { get; private set; }
        public int HeightMissing { get; private set; }
        public int[] HeightBuckets { get; private set; } = [];
        public int ListedStudents { get; private set; }
        public List<string> GroupOrder { get; private set; } = [];
        public Dictionary<string, int> GroupTotal { get; private set; } = [];
        public Dictionary<string, int> GroupSeated { get; private set; } = [];

        public static StatsSeatBreakdown Build(Classroom room, IList<Student> students)
        {
            StatsSeatBreakdown breakdown = new();
            int studentCount = students == null ? 0 : students.Count;
            breakdown.Rows = room == null ? 0 : Math.Max(0, room.Rows);
            breakdown.Columns = room == null ? 0 : Math.Max(0, room.Columns);
            breakdown.RowSeated = new int[breakdown.Rows];
            breakdown.RowCapacity = new int[breakdown.Rows];
            breakdown.VisionBands = new int[VisionBandCount];
            breakdown.HeightBuckets = new int[HeightBucketCount];
            breakdown.GroupTotal = new Dictionary<string, int>(StringComparer.Ordinal);
            breakdown.GroupSeated = new Dictionary<string, int>(StringComparer.Ordinal);

            if (students != null)
            {
                foreach (Student student in students)
                {
                    if (student == null) continue;
                    breakdown.ListedStudents++;
                    string group = GroupKey(student);
                    if (!breakdown.GroupTotal.ContainsKey(group))
                    {
                        breakdown.GroupTotal[group] = 0;
                        breakdown.GroupSeated[group] = 0;
                        breakdown.GroupOrder.Add(group);
                    }
                    breakdown.GroupTotal[group]++;
                }
            }

            int activeSeats = 0;
            int seated = 0;
            int occupiedActive = 0;
            if (room != null && room.Seats != null)
            {
                for (int r = 0; r < room.Rows; r++)
                {
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Seat seat = room.Seats[r, c];
                        if (seat == null) continue;
                        bool active = seat.IsActive;
                        if (active) activeSeats++;
                        Student student = seat.Student;
                        if (student == null)
                        {
                            if (active)
                            {
                                breakdown.EmptyActiveSeats++;
                                if (r < breakdown.RowCapacity.Length) breakdown.RowCapacity[r]++;
                            }
                            continue;
                        }

                        seated++;
                        if (active) occupiedActive++;
                        // 与 SeatOccupancySummary 一致：有效座位与“停用但仍有学生”的座位都计入容量。
                        if (r < breakdown.RowCapacity.Length) breakdown.RowCapacity[r]++;
                        if (r < breakdown.RowSeated.Length) breakdown.RowSeated[r]++;

                        string group = GroupKey(student);
                        if (!breakdown.GroupTotal.ContainsKey(group))
                        {
                            breakdown.GroupTotal[group] = 0;
                            breakdown.GroupSeated[group] = 0;
                            breakdown.GroupOrder.Add(group);
                        }
                        breakdown.GroupSeated[group]++;
                        if (breakdown.GroupTotal[group] < breakdown.GroupSeated[group])
                            breakdown.GroupTotal[group] = breakdown.GroupSeated[group];

                        switch (student.Gender)
                        {
                            case Gender.Male: breakdown.Male++; break;
                            case Gender.Female: breakdown.Female++; break;
                            case Gender.Other: breakdown.Other++; break;
                            default: breakdown.UnknownGender++; break;
                        }

                        if (!student.HasVision)
                        {
                            breakdown.VisionMissing++;
                        }
                        else
                        {
                            breakdown.VisionBands[VisionHelper.Band(student.Vision)]++;
                            breakdown.VisionCounted++;
                        }

                        if (!student.HasHeight)
                        {
                            breakdown.HeightMissing++;
                        }
                        else
                        {
                            int h = student.Height;
                            int bucket;
                            if (h < 150) bucket = 0;
                            else if (h < 160) bucket = 1;
                            else if (h < 170) bucket = 2;
                            else if (h < 180) bucket = 3;
                            else bucket = 4;
                            breakdown.HeightBuckets[bucket]++;
                            breakdown.HeightCounted++;
                        }
                    }
                }
            }

            breakdown.Occupancy = SeatOccupancySummary.FromUsage(activeSeats, seated, occupiedActive, studentCount);
            return breakdown;
        }

        private static string GroupKey(Student student)
        {
            return string.IsNullOrEmpty(student.Group) ? UngroupedName : student.Group;
        }
    }
}
