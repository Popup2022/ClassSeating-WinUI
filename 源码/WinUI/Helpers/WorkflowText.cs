namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 主流程空状态与引导文案纯函数：供页面、对话框与回归测试共用，避免各页面提示口径漂移。
    /// </summary>
    public static class WorkflowText
    {
        public const string SeatingNoClassTitle = "还没有打开的班级";
        public const string SeatingNoClassHint = "请使用顶部“新建”或“打开”开始一个班级。";
        public const string RulesNoClassHint = "请先新建或打开一个班级，再配置排座规则。";

        public static string SeatingEmptyTitle(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "还没有学生";
            if (activeSeats <= 0) return "教室里没有可用座位";
            return "";
        }

        public static string SeatingEmptyHint(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "先到“学生管理”添加或导入名单，再回来安排座位。";
            if (activeSeats <= 0) return "先到“教室布局”启用至少一个座位，再回来排座。";
            return "";
        }

        public static string SeatingEmptyActionLabel(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "去学生管理";
            if (activeSeats <= 0) return "去教室布局";
            return "";
        }

        public static string SeatingEmptyActionTag(int studentCount, int activeSeats)
        {
            if (studentCount <= 0) return "students";
            if (activeSeats <= 0) return "classroom";
            return "";
        }

        public static string StudentsEmptyTitle(bool filtering)
        {
            return filtering ? "没有符合条件的学生" : "还没有学生";
        }

        public static string StudentsEmptyHint(bool filtering)
        {
            return filtering
                ? "调整或清除筛选条件后再试。"
                : "点击“添加学生”或“导入名单…”开始录入；也可以从“更多”中粘贴或导入。";
        }

        public static string RulesEmptyHint(bool filtering)
        {
            return filtering
                ? "调整关键词、类型或状态筛选后再试。"
                : "点击“新增规则”开始配置，或先新建规则组；规则架可在列表空白处右键新建。";
        }

        public static string LibraryEmptyTitle(bool hasAnyItems)
        {
            return hasAnyItems ? "没有符合条件的班级文件" : "还没有班级文件";
        }

        public static string LibraryEmptyHint(bool hasAnyItems)
        {
            return hasAnyItems
                ? "调整关键词或来源筛选后再试；也可以点“刷新”重新扫描。"
                : "新建或保存班级后会出现在这里；也可以添加自定义扫描目录，或从顶部“打开”选择文件。";
        }

        /// <summary>
        /// 排座完成对话框在无未满足规则时的说明：没有独立生效规则时不要误报“所有规则均已满足”。
        /// 存在未满足规则时返回空串，由调用方继续输出违规明细。
        /// </summary>
        public static string ArrangeCompletionMessage(int violationCount, int hardTotal, int softTotal)
        {
            if (violationCount > 0) return "";
            if (hardTotal + softTotal <= 0)
                return "当前没有独立生效的规则，本次排座未应用规则约束；可在“排座规则”添加规则后重新排座。";
            return "所有规则均已满足。";
        }
    }
}
