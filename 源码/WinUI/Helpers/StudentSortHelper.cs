using System;
using System.Collections.Generic;
using System.Globalization;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 学生列表排序的纯比较逻辑：空值恒排最后，学号按数字段自然排序（2 排在 10 前）。
    /// </summary>
    public static class StudentSortHelper
    {
        public static int CompareByField(int field, Student a, Student b,
            Dictionary<string, int[]> seatIndex, bool ascending)
        {
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            switch (field)
            {
                case 1:
                {
                    bool aMissing = string.IsNullOrWhiteSpace(a.StudentNumber);
                    bool bMissing = string.IsNullOrWhiteSpace(b.StudentNumber);
                    if (aMissing != bMissing) return aMissing ? 1 : -1;
                    if (aMissing) return 0;
                    return ApplySortDirection(CompareStudentNumber(a.StudentNumber, b.StudentNumber), ascending);
                }
                case 2:
                {
                    // 与小组筛选、小组下拉一致：忽略首尾空白与大小写；空小组之间视为相等，
                    // 交回次要排序键或姓名兜底，不再让 null/空格互相比较抢占顺序。
                    string aGroup = (a.Group ?? "").Trim();
                    string bGroup = (b.Group ?? "").Trim();
                    bool aMissing = aGroup.Length == 0;
                    bool bMissing = bGroup.Length == 0;
                    if (aMissing && bMissing) return 0;
                    if (aMissing) return 1;
                    if (bMissing) return -1;
                    return ApplySortDirection(
                        string.Compare(aGroup, bGroup, StringComparison.CurrentCultureIgnoreCase), ascending);
                }
                case 3:
                {
                    if (a.HasGrade != b.HasGrade) return a.HasGrade ? -1 : 1;
                    return a.HasGrade ? ApplySortDirection(a.Grade.CompareTo(b.Grade), ascending) : 0;
                }
                case 4:
                {
                    if (a.HasHeight != b.HasHeight) return a.HasHeight ? -1 : 1;
                    return a.HasHeight ? ApplySortDirection(a.Height.CompareTo(b.Height), ascending) : 0;
                }
                case 5:
                {
                    if (a.HasVision != b.HasVision) return a.HasVision ? -1 : 1;
                    return a.HasVision ? ApplySortDirection(a.Vision.CompareTo(b.Vision), ascending) : 0;
                }
                case 6:
                {
                    return CompareSeatRanks(SeatRank(a, seatIndex), SeatRank(b, seatIndex), ascending);
                }
                default:
                    return ApplySortDirection(
                        string.Compare(a.Name, b.Name, StringComparison.CurrentCulture), ascending);
            }
        }

        /// <summary>与按座位排序的旧重载一致，但座位名次直接来自单份坐标映射，不分配 int[]。</summary>
        public static int CompareByField(int field, Student a, Student b,
            StudentSeatMap seatMap, bool ascending)
        {
            if (field != 6)
                return CompareByField(field, a, b, (Dictionary<string, int[]>)null, ascending);
            if (ReferenceEquals(a, b)) return 0;
            if (a == null) return 1;
            if (b == null) return -1;
            return CompareSeatRanks(SeatRank(a, seatMap), SeatRank(b, seatMap), ascending);
        }

        private static int CompareSeatRanks(int rankA, int rankB, bool ascending)
        {
            bool aUnseated = rankA >= StudentSeatMap.UnseatedRank;
            bool bUnseated = rankB >= StudentSeatMap.UnseatedRank;
            if (aUnseated != bUnseated) return aUnseated ? 1 : -1;
            if (aUnseated) return 0;
            return ApplySortDirection(rankA.CompareTo(rankB), ascending);
        }

        public static int CompareStudentNumber(string a, string b)
        {
            a = (a ?? "").Trim();
            b = (b ?? "").Trim();
            if (a.Length == 0 && b.Length > 0) return 1;
            if (b.Length == 0 && a.Length > 0) return -1;
            return NaturalCompare(a, b);
        }

        public static int SeatRank(Student student, Dictionary<string, int[]> seatIndex)
        {
            if (student == null || seatIndex == null) return StudentSeatMap.UnseatedRank;
            return seatIndex.TryGetValue(student.Id, out int[] pos) ? pos[0] * 1000 + pos[1] : StudentSeatMap.UnseatedRank;
        }

        public static int SeatRank(Student student, StudentSeatMap seatMap)
        {
            if (student == null || seatMap == null) return StudentSeatMap.UnseatedRank;
            return seatMap.GetRank(student.Id);
        }

        public static int ApplySortDirection(int result, bool ascending)
        {
            if (result == 0) return 0;
            return ascending ? result : -result;
        }

        private static int NaturalCompare(string a, string b)
        {
            int i = 0;
            int j = 0;
            while (i < a.Length && j < b.Length)
            {
                int digitA = DecimalDigitValue(a[i]);
                int digitB = DecimalDigitValue(b[j]);
                if (digitA >= 0 && digitB >= 0)
                {
                    int iStart = i;
                    int jStart = j;
                    while (i < a.Length && DecimalDigitValue(a[i]) >= 0) i++;
                    while (j < b.Length && DecimalDigitValue(b[j]) >= 0) j++;
                    int iSig = iStart;
                    while (iSig < i - 1 && DecimalDigitValue(a[iSig]) == 0) iSig++;
                    int jSig = jStart;
                    while (jSig < j - 1 && DecimalDigitValue(b[jSig]) == 0) jSig++;
                    int lenA = i - iSig;
                    int lenB = j - jSig;
                    if (lenA != lenB) return lenA < lenB ? -1 : 1;
                    for (int k = 0; k < lenA; k++)
                    {
                        int diff = DecimalDigitValue(a[iSig + k]).CompareTo(DecimalDigitValue(b[jSig + k]));
                        if (diff != 0) return diff;
                    }
                    continue;
                }
                char ca = char.ToUpperInvariant(a[i]);
                char cb = char.ToUpperInvariant(b[j]);
                if (ca != cb) return ca < cb ? -1 : 1;
                i++;
                j++;
            }
            if (i < a.Length) return 1;
            if (j < b.Length) return -1;
            return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>返回 Unicode 十进制数字的数值 0-9（全角数字、阿拉伯-印度数字等同样可比），非数字返回 -1。</summary>
        private static int DecimalDigitValue(char c)
        {
            if (c >= '0' && c <= '9') return c - '0';
            if (c < 128) return -1;
            return CharUnicodeInfo.GetDecimalDigitValue(c);
        }
    }
}
