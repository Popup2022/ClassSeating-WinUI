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

        /// <summary>每排已入座人数的最大值：每排分布条形以此为满格，与行首显示的数字同基准。</summary>
        public int RowSeatedMax { get; private set; }

        /// <summary>小组已入座人数的最大值：小组分布条形以此为满格，与行首显示的数字同基准。</summary>
        public int GroupSeatedMax { get; private set; }

        /// <summary>
        /// 分布条形长度换算：分子取该行显示的首个数字，分母取本区块用于比较的该数字最大值
        /// （每排为 <see cref="RowSeatedMax"/>、小组为 <see cref="GroupSeatedMax"/>），
        /// 分母非正时归零、结果始终落在 0..1。小组分布不再用名单人数充当分母，
        /// 避免出现“条形长度与行首已入座人数不成比例”。
        /// </summary>
        public static double BarRatio(int value, int max)
        {
            if (max <= 0) return 0;
            double ratio = (double)Math.Max(0, value) / max;
            return ratio <= 0 ? 0 : (ratio >= 1 ? 1 : ratio);
        }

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
            for (int r = 0; r < breakdown.RowSeated.Length; r++)
                breakdown.RowSeatedMax = Math.Max(breakdown.RowSeatedMax, breakdown.RowSeated[r]);
            foreach (int value in breakdown.GroupSeated.Values)
                breakdown.GroupSeatedMax = Math.Max(breakdown.GroupSeatedMax, value);
            return breakdown;
        }

        private static string GroupKey(Student student)
        {
            return string.IsNullOrEmpty(student.Group) ? UngroupedName : student.Group;
        }
    }
}
