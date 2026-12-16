using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>学生可编辑字段的写回/合并逻辑（纯函数，供编辑器与导入覆盖共用）。</summary>
    public static class StudentFieldCopier
    {
        /// <summary>把编辑结果写回原对象（保留 Id 与自定义属性）。</summary>
        public static void CopyEditableFields(Student source, Student target)
        {
            CopyEditableFields(source, target, StudentImportFields.All);
        }

        /// <summary>只把指定字段写回原对象；导入覆盖时使用实际提供的字段，避免默认值清空数据。</summary>
        public static void CopyEditableFields(Student source, Student target, StudentImportFields fields)
        {
            if (source == null || target == null) return;
            if ((fields & StudentImportFields.Name) != 0) target.Name = source.Name;
            if ((fields & StudentImportFields.StudentNumber) != 0) target.StudentNumber = source.StudentNumber;
            if ((fields & StudentImportFields.Gender) != 0) target.Gender = source.Gender;
            if ((fields & StudentImportFields.Height) != 0) target.Height = source.Height;
            if ((fields & StudentImportFields.Vision) != 0) target.Vision = source.Vision;
            if ((fields & StudentImportFields.Group) != 0) target.Group = source.Group;
            if ((fields & StudentImportFields.IsLeader) != 0) target.IsLeader = source.IsLeader;
            if ((fields & StudentImportFields.Grade) != 0) target.Grade = source.Grade;
            if ((fields & StudentImportFields.Notes) != 0) target.Notes = source.Notes;
            if ((fields & StudentImportFields.CustomProperties) != 0 && source.CustomProperties != null)
            {
                target.CustomProperties ??= [];
                foreach (KeyValuePair<string, string> property in source.CustomProperties)
                    SetCustomProperty(target, property.Key, property.Value);
            }
        }

        /// <summary>
        /// 判断把 source 的可编辑字段写回 target 是否会实际改变 target（用于避免产生空撤销步）。
        /// 自定义属性按 CopyEditableFields 的“修剪键名 + 忽略大小写匹配”口径比较，且 copy 不会删除 target 已有键。
        /// </summary>
        public static bool EditableFieldsDiffer(Student source, Student target)
        {
            if (source == null || target == null) return false;
            if (!string.Equals(source.Name, target.Name, StringComparison.Ordinal)) return true;
            if (!string.Equals(source.StudentNumber, target.StudentNumber, StringComparison.Ordinal)) return true;
            if (source.Gender != target.Gender) return true;
            if (source.Height != target.Height) return true;
            if (!SameDouble(source.Vision, target.Vision)) return true;
            if (!string.Equals(source.Group, target.Group, StringComparison.Ordinal)) return true;
            if (source.IsLeader != target.IsLeader) return true;
            if (source.Grade != target.Grade) return true;
            if (!string.Equals(source.Notes, target.Notes, StringComparison.Ordinal)) return true;
            if (source.CustomProperties == null) return false;
            foreach (KeyValuePair<string, string> property in source.CustomProperties)
            {
                if (string.IsNullOrWhiteSpace(property.Key)) continue;
                string normalizedKey = property.Key.Trim();
                string existingKey = null;
                if (target.CustomProperties != null)
                {
                    foreach (string candidate in target.CustomProperties.Keys)
                    {
                        if (string.Equals((candidate ?? "").Trim(), normalizedKey, StringComparison.OrdinalIgnoreCase))
                        {
                            existingKey = candidate;
                            break;
                        }
                    }
                }
                if (existingKey == null) return true;
                if (!string.Equals(target.CustomProperties[existingKey], property.Value, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private static bool SameDouble(double left, double right)
        {
            return left == right || (double.IsNaN(left) && double.IsNaN(right));
        }

        private static void SetCustomProperty(Student student, string key, string value)
        {
            if (student == null || string.IsNullOrWhiteSpace(key)) return;
            string normalizedKey = key.Trim();
            string existingKey = null;
            if (student.CustomProperties != null)
            {
                foreach (string candidate in student.CustomProperties.Keys)
                {
                    if (string.Equals((candidate ?? "").Trim(), normalizedKey, StringComparison.OrdinalIgnoreCase))
                    {
                        existingKey = candidate;
                        break;
                    }
                }
            }
            student.CustomProperties ??= [];
            student.CustomProperties[existingKey ?? normalizedKey] = value;
        }
    }
}
