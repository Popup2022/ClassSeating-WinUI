using System;
using System.Collections.Generic;

namespace ClassSeating.Models
{
    /// <summary>
    /// 学生信息模型
    /// </summary>
    [Serializable]
    public class Student
    {
        /// <summary>
        /// 学生唯一标识
        /// </summary>
        public string Id { get; set; }

        /// <summary>
        /// 学生姓名
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// 性别
        /// </summary>
        public Gender Gender { get; set; }

        /// <summary>
        /// 身高（厘米）
        /// </summary>
        public int Height { get; set; }

        /// <summary>
        /// 视力（小数，如 5.0、4.9、3.5、2.0，值越小表示越差）
        /// </summary>
        public double Vision { get; set; }

        /// <summary>
        /// 学号
        /// </summary>
        public string StudentNumber { get; set; }

        /// <summary>
        /// 备注
        /// </summary>
        public string Notes { get; set; }

        /// <summary>
        /// 小组名称（用于分组规则）
        /// </summary>
        public string Group { get; set; }

        /// <summary>
        /// 是否为班干部
        /// </summary>
        public bool IsLeader { get; set; }

        /// <summary>
        /// 成绩分数（0-100）
        /// </summary>
        public int Grade { get; set; }

        /// <summary>
        /// 自定义属性字典，用于扩展
        /// </summary>
        public Dictionary<string, string> CustomProperties { get; set; }

        public Student()
        {
            Id = Guid.NewGuid().ToString();
            CustomProperties = [];
            // 非必填项保持为空：身高 0、视力 NaN、成绩 -1、性别未填写。
            // 读取旧文件时这些字段都有真实值，不受影响。
            Height = 0;
            Vision = double.NaN;
            Gender = Gender.Unspecified;
            Group = "";
            IsLeader = false;
            Grade = -1;
        }

        public Student(string name) : this()
        {
            Name = name;
        }

        /// <summary>身高是否已填写（0 表示未填写）。</summary>
        public bool HasHeight => Height > 0;

        /// <summary>视力是否已填写（NaN 表示未填写）。</summary>
        public bool HasVision => !double.IsNaN(Vision) && !double.IsInfinity(Vision) && Vision > 0;

        /// <summary>成绩是否已填写（-1 表示未填写，0 分是有效成绩）。</summary>
        public bool HasGrade => Grade >= 0;

        /// <summary>性别是否已填写。</summary>
        public bool HasGender => Gender != Gender.Unspecified;

        /// <summary>未填写字段的显示文本。</summary>
        public string HeightText => HasHeight ? Height + " cm" : "";

        public string GradeText => HasGrade ? Grade.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

        /// <summary>
        /// 视力的标准显示文本（5.0 / 4.9）；未填写时为空字符串
        /// </summary>
        public string VisionText
        {
            get { return HasVision ? VisionHelper.Format(Vision) : ""; }
        }

        /// <summary>
        /// 视力的分级名称（正常 / 轻度近视 / 中度近视 / 重度近视）；未填写时为“未填写”
        /// </summary>
        public string VisionCategory
        {
            get { return HasVision ? VisionHelper.Category(Vision) : "未填写"; }
        }

        /// <summary>
        /// 视力的完整描述（4.9（轻度近视））；未填写时为“未填写”
        /// </summary>
        public string VisionDescription
        {
            get { return HasVision ? VisionHelper.Describe(Vision) : "未填写"; }
        }

        /// <summary>
        /// 是否属于需要前排关照的视力水平（低于 4.8）；未填写不算
        /// </summary>
        public bool NeedsFrontRow
        {
            get { return HasVision && VisionHelper.NeedsFrontRow(Vision); }
        }

        public override string ToString()
        {
            return Name;
        }

        public override bool Equals(object obj)
        {
            Student other = obj as Student;
            if (other != null)
            {
                return Id == other.Id;
            }
            return false;
        }

        public override int GetHashCode()
        {
            return Id == null ? 0 : Id.GetHashCode();
        }
    }
}