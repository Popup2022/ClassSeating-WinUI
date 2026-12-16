using System;

namespace ClassSeating.Models
{
    /// <summary>
    /// 座位模型
    /// </summary>
    [Serializable]
    public class Seat
    {
        /// <summary>
        /// 行号（从0开始）
        /// </summary>
        public int Row { get; set; }

        /// <summary>
        /// 列号（从0开始）
        /// </summary>
        public int Column { get; set; }

        [NonSerialized]
        internal Classroom Owner;

        /// <summary>
        /// 该位置是否为有效座位（支持不规则形状）
        /// </summary>
        public bool IsActive
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                Owner?.NotifyLayoutChanged();
            }
        }

        /// <summary>
        /// 当前坐在该座位的学生
        /// </summary>
        public Student Student { get; set; }

        /// <summary>
        /// 座位标签/名称
        /// </summary>
        public string Label { get; set; }

        public Seat()
        {
            IsActive = true;
        }

        public Seat(int row, int column, bool isActive = true)
        {
            Row = row;
            Column = column;
            IsActive = isActive;
        }

        public override string ToString()
        {
            return string.Format("第{0}排第{1}列", Row + 1, Column + 1);
        }
    }
}
