using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>批量修改的字段集合；未勾选的字段不改动（纯数据，供对话框、应用与无变化判定共用）。</summary>
    public class BulkEditValues
    {
        public bool SetGender;
        public Gender Gender;
        public bool SetHeight;
        public int Height;
        public bool SetVision;
        public double Vision;
        public bool SetGrade;
        public int Grade;
        public bool SetGroup;
        public string Group;
        public bool SetLeader;
        public bool Leader;

        /// <summary>按勾选字段判断写回是否会实际改变该学生（用于避免产生空撤销步）。</summary>
        public bool WouldChange(Student student)
        {
            if (student == null) return false;
            if (SetGender && student.Gender != Gender) return true;
            if (SetHeight && student.Height != Height) return true;
            if (SetVision && !SameVision(student.Vision, Vision)) return true;
            if (SetGrade && student.Grade != Grade) return true;
            if (SetGroup && !string.Equals(student.Group ?? "", Group ?? "", StringComparison.Ordinal)) return true;
            if (SetLeader && student.IsLeader != Leader) return true;
            return false;
        }

        /// <summary>应用已勾选字段；返回是否确实写入了至少一个变化。</summary>
        public bool Apply(Student student)
        {
            if (student == null) return false;
            bool changed = false;
            if (SetGender && student.Gender != Gender) { student.Gender = Gender; changed = true; }
            if (SetHeight && student.Height != Height) { student.Height = Height; changed = true; }
            if (SetVision && !SameVision(student.Vision, Vision)) { student.Vision = Vision; changed = true; }
            if (SetGrade && student.Grade != Grade) { student.Grade = Grade; changed = true; }
            if (SetGroup && !string.Equals(student.Group ?? "", Group ?? "", StringComparison.Ordinal))
            {
                student.Group = Group ?? "";
                changed = true;
            }
            if (SetLeader && student.IsLeader != Leader) { student.IsLeader = Leader; changed = true; }
            return changed;
        }

        private static bool SameVision(double left, double right)
        {
            return left == right || (double.IsNaN(left) && double.IsNaN(right));
        }
    }
}
