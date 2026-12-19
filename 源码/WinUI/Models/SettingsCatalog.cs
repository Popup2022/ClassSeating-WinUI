using System;
using System.Collections.Generic;
using ClassSeating.Models;

namespace ClassSeating.WinUI.Models
{
    public enum SettingKind
    {
        Bool,
        Int,
        Enum
    }

    /// <summary>
    /// 设置的作用范围：全局设置保存到本机配置，对所有班级生效；
    /// 班级设置随班级文件保存，只影响当前班级。
    /// </summary>
    public enum SettingScope
    {
        Global,
        Class
    }

    /// <summary>
    /// 一条设置的声明式描述，设置页据此生成控件、搜索、复位。
    /// </summary>
    public class SettingDescriptor
    {
        public string Key { get; set; }
        public string Category { get; set; }
        public string Group { get; set; }
        public SettingScope Scope { get; set; }
        public string Title { get; set; }
        public string Description { get; set; }
        public SettingKind Kind { get; set; }
        public int Min { get; set; }
        public int Max { get; set; }
        public string Unit { get; set; }
        public string DefaultValue { get; set; }
        public string[] EnumLabels { get; set; }
        public string[] EnumValues { get; set; }

        public bool Matches(string keyword)
        {
            if (string.IsNullOrEmpty(keyword)) return true;
            return Contains(Title, keyword) || Contains(Description, keyword)
                || Contains(Category, keyword) || Contains(Group, keyword);
        }

        private static bool Contains(string text, string keyword)
        {
            return !string.IsNullOrEmpty(text)
                && text.IndexOf(keyword, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    public static class SettingsCatalog
    {
        public const string CatGeneral = "常规";
        public const string CatChart = "座位图";
        public const string CatAutoSave = "自动保存";
        public const string CatSolver = "排座算法";
        public const string CatData = "数据与文件";

        public static readonly string[] Categories =
        {
            CatGeneral, CatChart, CatAutoSave, CatSolver, CatData
        };

        public static List<SettingDescriptor> All { get; } = Build();

        public static SettingDescriptor Find(string key)
        {
            for (int i = 0; i < All.Count; i++)
            {
                if (All[i].Key == key) return All[i];
            }
            return null;
        }

        /// <summary>
        /// “恢复默认值”时复位数据卡中未纳入目录的开关；自动保存目录等用户路径保持不变。
        /// </summary>
        public static void ResetDataCardSettings(AppSettings settings)
        {
            if (settings == null) return;
            settings.AutoCreateFileOnNewClass = true;
        }

        private static List<SettingDescriptor> Build()
        {
            List<SettingDescriptor> list =
            [
                // 常规 · 学生属性
                SBool("ShowStudentNumber", CatGeneral, "学生属性显示", "显示学号",
                    "学生列表中默认显示学号列，并控制座位悬停提示与读屏帮助中是否显示学号（悬停详情卡仍显示学号）。", true),
                SBool("ShowGender", CatGeneral, "学生属性显示", "显示性别",
                    "显示学生性别，便于人工核对男女搭配；座位卡片的性别底色与性别文字也受本项控制。", true),
                SBool("ShowHeight", CatGeneral, "学生属性显示", "显示身高",
                    "显示身高（厘米）。", false),
                SBool("ShowVision", CatGeneral, "学生属性显示", "显示视力",
                    "显示视力数值（5.0 / 4.9）；座位卡片上的视力文字、悬停详情与视力提示同步生效，视力图标见“显示视力图标”。", false),
                SBool("ShowGroup", CatGeneral, "学生属性显示", "显示小组",
                    "显示学生所属小组。", false),
                SBool("ShowLeader", CatGeneral, "学生属性显示", "显示班干部",
                    "显示是否为班干部。", false),
                SBool("ShowGrade", CatGeneral, "学生属性显示", "显示成绩",
                    "显示成绩分数。", false),
                SBool("ShowNotes", CatGeneral, "学生属性显示", "显示备注",
                    "显示学生备注。", true),
                // 常规 · 交互
                SBool("ConfirmOnClear", CatGeneral, "窗口与交互", "清空座位前需要确认",
                    "清空座位图时弹出确认对话框。", true),
                SEnum("CloseLastTabAction", CatGeneral, "窗口与交互", "关闭最后一个标签页时",
                    "关闭窗口的最后一个标签页时执行的动作。",
                    new string[] { "关闭窗口", "新建空白标签", "禁止关闭" },
                    new string[] { "CloseWindow", "NewTab", "None" },
                    "CloseWindow"),
                SBool("AutoSaveSnapshot", CatGeneral, "窗口与交互", "自动排座后保存快照",
                    "每次自动排座完成后保存一份结果快照。仅对当前班级生效。", true, classScope: true),
                SInt("MaxUndoSteps", CatGeneral, "窗口与交互", "撤销步数上限",
                    "可连续撤销的操作数量，超出后最早的操作会被丢弃。", 10, 200, "步", 50),
                SEnum("ThemeMode", CatGeneral, "窗口与交互", "界面主题",
                    "跟随系统或强制使用浅色/深色主题，修改后立即生效。Windows 的对比度主题由系统设置控制：开启后座位配色会自动改用高对比方案，这里没有额外开关。",
                    new string[] { "跟随系统", "浅色", "深色" },
                    new string[] { "System", "Light", "Dark" },
                    "System"),
                // 座位图 · 卡片
                SBool("ShowLeaderOnSeat", CatChart, "座位卡片", "显示班干部标记",
                    "座位卡片上显示班干部标识。", false),
                SBool("ShowVisionIconOnSeat", CatChart, "座位卡片", "显示视力图标",
                    "座位卡片上显示视力状态图标。", true),
                SBool("ShowHeightOnSeat", CatChart, "座位卡片", "显示身高",
                    "座位卡片上显示身高。", false),
                SBool("ShowGradeOnSeat", CatChart, "座位卡片", "显示成绩",
                    "座位卡片上显示成绩。", false),
                SBool("ShowGroupOnSeat", CatChart, "座位卡片", "显示小组",
                    "座位卡片上显示小组名称。", false),
                SBool("ShowRowNumber", CatChart, "座位卡片", "显示排号",
                    "在座位图左侧显示排号。", true),
                SBool("ShowColumnNumber", CatChart, "座位卡片", "显示列号",
                    "在座位图上方显示列号。", true),
                SBool("ShowSeatHoverCard", CatChart, "座位卡片", "悬停显示详情卡",
                    "鼠标在座位上停留片刻后，弹出学生详情与涉及未满足规则的卡片。", true),
                // 座位图 · 尺寸
                SBool("AutoZoomSeatingChart", CatChart, "座位图大小", "自动缩放到可用宽度",
                    "窗口较小时自动缩放座位图；关闭后使用固定尺寸并可滚动查看。", true),
                SInt("MinSeatWidth", CatChart, "座位图大小", "座位最小宽度",
                    "单位：像素。仅在“自动缩放到可用宽度”开启时参与计算；关闭后座位使用固定尺寸，本项不生效。", 36, 120, "px", 50),
                SInt("MaxSeatWidth", CatChart, "座位图大小", "座位最大宽度",
                    "单位：像素；需不小于最小宽度。仅在“自动缩放到可用宽度”开启时参与计算。", 60, 200, "px", 140),
                // 自动保存
                SBool("AutoSaveEnabled", CatAutoSave, "实时自动保存", "启用实时自动保存",
                    "每次修改后按设定的延迟自动写入数据目录。关闭后暂停修改时的实时写入；正常退出仍会保存工作现场，异常退出可能恢复到最近一次已写入的自动保存或更新的标签恢复副本。", true),
                SInt("AutoSaveIntervalSeconds", CatAutoSave, "实时自动保存", "自动保存延迟",
                    "单位：秒。修改停止多久后写入磁盘。写入失败（如目录不可用）不会弹窗，会按不少于 30 秒的间隔静默补写，"
                    + "直到写入成功或关闭实时自动保存。", 1, 300, "秒", 1),
                SInt("MaxBackups", CatAutoSave, "实时自动保存", "保留自动备份数量",
                    "切换或新建班级时，如当前班级有未保存修改且该班级距上次备份超过约 60 秒，会先自动备份一份；0 表示不备份。"
                    + "节流按班级分别计时，刚备份完甲班后马上切到乙班，乙班仍会备份；关闭标签时选择“不保存”，不会为被丢弃的修改留下备份。"
                    + "上限按备份目录里的备份文件总数计算，多个班级共用同一目录时也会一起计入。",
                    0, 50, "份", 10),
                SInt("MaxRecentFiles", CatAutoSave, "文件与最近打开", "最近文件数量上限",
                    "“最近打开”菜单和班级库保留的文件数，0 表示按默认 10 个处理；调小后，下次打开文件时超出数量的记录会被删除。",
                    0, 50, "份", 10),
                // 排座算法
                SEnum("SolveStrength", CatSolver, "求解强度", "求解强度",
                    "快速减少等待；均衡兼顾质量与耗时；强力包含均衡策略并追加禁忌/破坏重建，通常能更好地满足软约束。",
                    new string[] { "快速", "均衡", "强力" },
                    new string[] { "Low", "Balanced", "High" }, "Balanced", classScope: true),
                SInt("MaxSolveSeconds", CatSolver, "求解强度", "均衡档计算时长",
                    "单位：秒。快速档约使用一半，强力档约使用两倍（最高 120 秒）；仅对当前班级生效。", 1, 120, "秒", 10, classScope: true),
                SInt("MaxSnapshots", CatSolver, "求解器", "最多保留快照数量",
                    "达到上限后自动删除最旧的一份。仅对当前班级生效。", 1, 100, "份", 20, classScope: true),
                SInt("SolverSeed", CatSolver, "求解器", "随机种子",
                    "0 表示每次随机；非 0 固定随机搜索路径，不限时或确定性模式可复现，限时模式可能受机器负载影响。仅对当前班级生效。", 0, 999999, "", 0, classScope: true),
                SBool("UseGeneticAlgorithm", CatSolver, "搜索增强", "启用遗传算法",
                    "在现有退火和破坏重建之间加入精英交叉、规则感知变异与局部修复；默认关闭。仅对当前班级生效。", false, classScope: true),
                SBool("UseParetoPopulation", CatSolver, "搜索增强", "启用Pareto种群",
                    "维护同一优先级层内的非支配精英布局，为遗传搜索提供多样父代；仅在同时开启遗传算法时参与搜索。默认关闭，仅对当前班级生效。", false, classScope: true),
                SInt("SearchRandomness", CatSolver, "搜索增强", "搜索随机程度",
                    "0 最稳定，100 最多探索；只改变搜索路径，不会放宽硬约束或优先级。仅对当前班级生效。", 0, 100, "%", 100, classScope: true),
            ];

            return list;
        }

        private static SettingDescriptor SBool(string key, string category, string group,
            string title, string description, bool defaultValue, bool classScope = false)
        {
            return new SettingDescriptor
            {
                Key = key,
                Category = category,
                Group = group,
                Scope = classScope ? SettingScope.Class : SettingScope.Global,
                Title = title,
                Description = description,
                Kind = SettingKind.Bool,
                DefaultValue = defaultValue ? "True" : "False"
            };
        }

        private static SettingDescriptor SInt(string key, string category, string group,
            string title, string description, int min, int max, string unit, int defaultValue,
            bool classScope = false)
        {
            return new SettingDescriptor
            {
                Key = key,
                Category = category,
                Group = group,
                Scope = classScope ? SettingScope.Class : SettingScope.Global,
                Title = title,
                Description = description,
                Kind = SettingKind.Int,
                Min = min,
                Max = max,
                Unit = unit,
                DefaultValue = defaultValue.ToString()
            };
        }

        private static SettingDescriptor SEnum(string key, string category, string group,
            string title, string description, string[] labels, string[] values, string defaultValue,
            bool classScope = false)
        {
            return new SettingDescriptor
            {
                Key = key,
                Category = category,
                Group = group,
                Scope = classScope ? SettingScope.Class : SettingScope.Global,
                Title = title,
                Description = description,
                Kind = SettingKind.Enum,
                EnumLabels = labels,
                EnumValues = values,
                DefaultValue = defaultValue
            };
        }
    }
}
