using System;
using System.Collections.Generic;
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
                    bool aMissing = string.IsNullOrWhiteSpace(a.Group);
                    bool bMissing = string.IsNullOrWhiteSpace(b.Group);
                    if (aMissing != bMissing) return aMissing ? 1 : -1;
                    return ApplySortDirection(
                        string.Compare(a.Group ?? "", b.Group ?? "", StringComparison.CurrentCulture), ascending);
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
                    int rankA = SeatRank(a, seatIndex);
                    int rankB = SeatRank(b, seatIndex);
                    bool aUnseated = rankA >= 999999;
                    bool bUnseated = rankB >= 999999;
                    if (aUnseated != bUnseated) return aUnseated ? 1 : -1;
                    if (aUnseated) return 0;
                    return ApplySortDirection(rankA.CompareTo(rankB), ascending);
                }
                default:
                    return ApplySortDirection(
                        string.Compare(a.Name, b.Name, StringComparison.CurrentCulture), ascending);
            }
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
            if (student == null || seatIndex == null) return 999999;
            return seatIndex.TryGetValue(student.Id, out int[] pos) ? pos[0] * 1000 + pos[1] : 999999;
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
                if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
                {
                    int iStart = i;
                    int jStart = j;
                    while (i < a.Length && char.IsDigit(a[i])) i++;
                    while (j < b.Length && char.IsDigit(b[j])) j++;
                    int iSig = iStart;
                    while (iSig < i - 1 && a[iSig] == '0') iSig++;
                    int jSig = jStart;
                    while (jSig < j - 1 && b[jSig] == '0') jSig++;
                    int lenA = i - iSig;
                    int lenB = j - jSig;
                    if (lenA != lenB) return lenA < lenB ? -1 : 1;
                    for (int k = 0; k < lenA; k++)
                    {
                        int diff = (a[iSig + k] - '0').CompareTo(b[jSig + k] - '0');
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
    }
}
