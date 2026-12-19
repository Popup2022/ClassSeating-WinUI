using ClassSeating.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 学生属性与讲台方向的唯一文案口径（纯函数）。
    /// 界面（Visuals）、CSV 导出、可打印网页都取这里，避免屏幕与导出出现“未填/空/其他”不一致。
    /// 只依赖 Models，可被回归工程直接链接。
    /// </summary>
    public static class RosterText
    {
        /// <summary>性别文案：未填显式为“未填”，与名单导入校验的措辞一致。</summary>
        public static string GenderText(Gender gender)
        {
            return gender switch
            {
                Gender.Female => "女",
                Gender.Other => "其他",
                Gender.Unspecified => "未填",
                _ => "男",
            };
        }

        /// <summary>讲台方向文案：North=上方，South=下方，East=右方，West=左方。</summary>
        public static string DirectionName(ClassroomDirection direction)
        {
            return direction switch
            {
                ClassroomDirection.South => "下方",
                ClassroomDirection.East => "右方",
                ClassroomDirection.West => "左方",
                _ => "上方",
            };
        }

        /// <summary>是否担任班干部的导出文案：座位表 CSV 与学生名单 CSV 共用“是/否”。</summary>
        public static string LeaderText(bool isLeader)
        {
            return isLeader ? "是" : "否";
        }
    }
}
