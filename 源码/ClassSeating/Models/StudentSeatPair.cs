namespace ClassSeating.Models
{
    /// <summary>
    /// 快照中的一条就座记录：某学生坐在第 Row 排第 Column 列（从 0 开始）。
    /// </summary>
    public class StudentSeatPair
    {
        public string StudentId { get; set; }
        public int Row { get; set; }
        public int Column { get; set; }
    }
}
