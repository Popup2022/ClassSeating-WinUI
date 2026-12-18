using System;
using System.Collections.Generic;

namespace ClassSeating.WinUI.Services
{
    /// <summary>单个学生的历史公平性累计。</summary>
    public class StudentFairness
    {
        public string StudentId { get; set; }
        public string Name { get; set; }
        public int Samples { get; set; }
        public int FrontCount { get; set; }
        public int BackCount { get; set; }
        public double AvgRow { get; set; }
        public int SeatRepeatCount { get; set; }
        public int DeskmateRepeatCount { get; set; }
        public int ConsecutiveFront { get; set; }
        public int ConsecutiveBack { get; set; }

        public int Imbalance
        {
            get { return Math.Abs(FrontCount - BackCount); }
        }
    }

    /// <summary>一次快照对比中的单个学生变动。</summary>
    public class StudentMove
    {
        public string Name { get; set; }
        public int FromRow { get; set; }
        public int FromColumn { get; set; }
        public int ToRow { get; set; }
        public int ToColumn { get; set; }
        public int DeltaRow { get; set; }
        public bool DeskmateChanged { get; set; }
    }

    /// <summary>当前布局与上一份快照的差异。</summary>
    public class SnapshotDiff
    {
        public string SnapshotName { get; set; }
        public DateTime SnapshotTime { get; set; }
        public int CurrentSeated { get; set; }
        public int Unchanged { get; set; }
        public int Moved { get; set; }
        public int Forward { get; set; }
        public int Backward { get; set; }
        public int Added { get; set; }
        public int Removed { get; set; }
        public int DeskmateChanged { get; set; }
        public double AvgRowDelta { get; set; }
        /// <summary>仅列号变化（排号不变）的调整人数，与 Forward/Backward 互斥互补。</summary>
        public int Sideways => Math.Max(0, Moved - Forward - Backward);
        /// <summary>两处均有效入座、参与平均排号变化计算的学生数。</summary>
        public int Common => Unchanged + Moved;
        public List<StudentMove> Moves { get; set; }

        public SnapshotDiff()
        {
            Moves = [];
        }
    }
}
