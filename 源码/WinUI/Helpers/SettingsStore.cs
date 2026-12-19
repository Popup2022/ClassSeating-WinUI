using System;
using System.Collections.Generic;
using ClassSeating.Models;
using ClassSeating.WinUI.Models;

namespace ClassSeating.WinUI.Helpers
{
    /// <summary>
    /// 设置项读写的单一入口：设置页据此显示当前值、提交修改、恢复默认值，
    /// AppState 据此把班级覆盖值收敛到同样的范围。
    /// 纯逻辑（不依赖任何界面类型），因此可以逐项回归锁定“界面上改了 = 配置里真的改了”。
    /// </summary>
    internal static class SettingsStore
    {
        /// <summary>一次“恢复默认值”会动到哪些东西，供确认框与状态栏说真话。</summary>
        internal sealed class ResetPlan
        {
            /// <summary>会被写回目录默认值的全局项数量。</summary>
            public int GlobalChanges;
            /// <summary>是否清除了本班已覆盖的班级设置（这部分可撤销）。</summary>
            public bool ClassOverridesCleared;
            /// <summary>发生变化的键名，用于回归核对覆盖面。</summary>
            public List<string> ChangedKeys = [];
        }

        /// <summary>目录中声明的整数取值范围；没有范围声明时返回 null。</summary>
        public static int[] RangeOf(string key)
        {
            SettingDescriptor desc = SettingsCatalog.Find(key);
            if (desc == null || desc.Kind != SettingKind.Int) return null;
            return new int[] { desc.Min, desc.Max };
        }

        /// <summary>读取全局设置的界面表示值（开关为 True/False，枚举与数值为原始键值）。</summary>
        public static string Get(AppSettings s, string key)
        {
            if (s == null || string.IsNullOrEmpty(key)) return "";
            return key switch
            {
                "ShowStudentNumber" => On(s.ShowStudentNumber),
                "ShowGender" => On(s.ShowGender),
                "ShowHeight" => On(s.ShowHeight),
                "ShowVision" => On(s.ShowVision),
                "ShowGroup" => On(s.ShowGroup),
                "ShowLeader" => On(s.ShowLeader),
                "ShowGrade" => On(s.ShowGrade),
                "ShowNotes" => On(s.ShowNotes),
                "ConfirmOnClear" => On(s.ConfirmOnClear),
                "CloseLastTabAction" => s.CloseLastTabAction.ToString(),
                "AutoSaveSnapshot" => On(s.AutoSaveSnapshot),
                "MaxUndoSteps" => s.MaxUndoSteps.ToString(),
                "ThemeMode" => s.ThemeMode,
                "ShowLeaderOnSeat" => On(s.ShowLeaderOnSeat),
                "ShowVisionIconOnSeat" => On(s.ShowVisionIconOnSeat),
                "ShowHeightOnSeat" => On(s.ShowHeightOnSeat),
                "ShowGradeOnSeat" => On(s.ShowGradeOnSeat),
                "ShowGroupOnSeat" => On(s.ShowGroupOnSeat),
                "ShowRowNumber" => On(s.ShowRowNumber),
                "ShowColumnNumber" => On(s.ShowColumnNumber),
                "ShowSeatHoverCard" => On(s.ShowSeatHoverCard),
                "AutoZoomSeatingChart" => On(s.AutoZoomSeatingChart),
                "MinSeatWidth" => s.MinSeatWidth.ToString(),
                "MaxSeatWidth" => s.MaxSeatWidth.ToString(),
                "AutoSaveEnabled" => On(s.AutoSaveEnabled),
                "AutoSaveIntervalSeconds" => s.AutoSaveIntervalSeconds.ToString(),
                "MaxBackups" => s.MaxBackups.ToString(),
                "MaxRecentFiles" => s.MaxRecentFiles.ToString(),
                "MaxSolveSeconds" => s.MaxSolveSeconds.ToString(),
                "SolveStrength" => s.SolverStrength.ToString(),
                "MaxSnapshots" => s.MaxSnapshots.ToString(),
                "SolverSeed" => s.SolverSeed.ToString(),
                "UseGeneticAlgorithm" => On(s.UseGeneticAlgorithm),
                "UseParetoPopulation" => On(s.UseParetoPopulation),
                "SearchRandomness" => s.SearchRandomness.ToString(),
                _ => "",
            };
        }

        /// <summary>
        /// 把界面提交的取值收敛成实际会生效的值：非数字或留空沿用当前值，
        /// 越界按目录声明的边界生效，枚举与主题只接受目录里的键值。
        /// 与 AppSettings.Load 载入时的收敛口径一致，避免“界面上是一个值、重开变成另一个值”。
        /// </summary>
        public static string Normalize(AppSettings s, string key, string value)
        {
            if (s == null || string.IsNullOrEmpty(key)) return value ?? "";
            SettingDescriptor desc = SettingsCatalog.Find(key);

            if (desc != null && desc.Kind == SettingKind.Int)
            {
                string raw = value == null ? "" : value.Trim();
                int current = int.TryParse(Get(s, key), out int c) ? c : desc.Min;
                int parsed = int.TryParse(raw, out int v) ? v : current;
                return Math.Clamp(parsed, desc.Min, desc.Max).ToString();
            }

            if (desc != null && desc.Kind == SettingKind.Bool)
                return value == "True" ? "True" : "False";

            if (key == "ThemeMode")
            {
                return value == "Light" || value == "Dark" || value == "System"
                    ? value : s.ThemeMode;
            }

            if (key == "SolveStrength")
                return SolveStrengthExtensions.Parse(value, s.SolverStrength).ToString();

            if (key == "CloseLastTabAction"
                && (!Enum.TryParse(value, true, out CloseLastTabAction action)
                    || !Enum.IsDefined(typeof(CloseLastTabAction), action)))
                return s.CloseLastTabAction.ToString();

            return value ?? "";
        }

        /// <summary>
        /// 写入全局设置。返回是否真的改变了值——没有改变时调用方不应重写配置文件，
        /// 也不应把一次空操作说成“已保存”。
        /// </summary>
        public static bool Set(AppSettings s, string key, string value)
        {
            if (s == null || string.IsNullOrEmpty(key)) return false;
            string before = Get(s, key);
            string normalized = Normalize(s, key, value);
            Apply(s, key, normalized);
            return Get(s, key) != before;
        }

        /// <summary>
        /// 班级覆盖值按目录声明的范围收敛后生效；缺失或非法时回落到全局值。
        /// 旧班级文件里可能存有界面早已不允许输入的数值，直接采信会让“均衡档计算时长”
        /// 变成几小时、快照数无限增长。
        /// </summary>
        public static int EffectiveInt(string key, string classRaw, int fallback)
        {
            if (string.IsNullOrWhiteSpace(classRaw)) return fallback;
            if (!int.TryParse(classRaw.Trim(), out int value)) return fallback;
            int[] range = RangeOf(key);
            if (range == null) return value;
            return Math.Clamp(value, range[0], range[1]);
        }

        /// <summary>“恢复默认值”会影响什么，用于确认框（必须在改动之前算，否则等于事后编故事）。</summary>
        public static ResetPlan PlanReset(AppSettings s, ClassGroup cls)
        {
            ResetPlan plan = new();
            if (s == null) return plan;
            foreach (SettingDescriptor desc in SettingsCatalog.All)
            {
                if (Normalize(s, desc.Key, desc.DefaultValue) != Get(s, desc.Key))
                {
                    plan.GlobalChanges++;
                    if (!plan.ChangedKeys.Contains(desc.Key)) plan.ChangedKeys.Add(desc.Key);
                }
                if (cls != null && desc.Scope == SettingScope.Class && cls.GetSetting(desc.Key, null) != null)
                    plan.ClassOverridesCleared = true;
            }
            return plan;
        }

        /// <summary>
        /// 执行“恢复默认值”：全局项一律写回目录默认值，班级覆盖项则删除覆盖、重新跟随全局。
        /// 只写班级覆盖而不复位全局，会让按钮名不副实；只复位全局而留着覆盖，则本班仍沿用旧值。
        /// </summary>
        public static ResetPlan ResetToDefaults(AppSettings s, ClassGroup cls)
        {
            ResetPlan plan = new();
            if (s == null) return plan;
            foreach (SettingDescriptor desc in SettingsCatalog.All)
            {
                if (Set(s, desc.Key, desc.DefaultValue))
                {
                    plan.GlobalChanges++;
                    plan.ChangedKeys.Add(desc.Key);
                }
                if (cls != null && desc.Scope == SettingScope.Class && cls.GetSetting(desc.Key, null) != null)
                {
                    cls.SetSetting(desc.Key, (string)null);
                    plan.ClassOverridesCleared = true;
                }
            }
            SettingsCatalog.ResetDataCardSettings(s);
            return plan;
        }

        private static void Apply(AppSettings s, string key, string value)
        {
            bool flag = value == "True";
            switch (key)
            {
                case "ShowStudentNumber": s.ShowStudentNumber = flag; break;
                case "ShowGender": s.ShowGender = flag; break;
                case "ShowHeight": s.ShowHeight = flag; break;
                case "ShowVision": s.ShowVision = flag; break;
                case "ShowGroup": s.ShowGroup = flag; break;
                case "ShowLeader": s.ShowLeader = flag; break;
                case "ShowGrade": s.ShowGrade = flag; break;
                case "ShowNotes": s.ShowNotes = flag; break;
                case "ConfirmOnClear": s.ConfirmOnClear = flag; break;
                case "AutoSaveSnapshot": s.AutoSaveSnapshot = flag; break;
                case "MaxUndoSteps": s.MaxUndoSteps = AsInt(s, key, value); break;
                case "ThemeMode": s.ThemeMode = value; break;
                case "ShowLeaderOnSeat": s.ShowLeaderOnSeat = flag; break;
                case "ShowVisionIconOnSeat": s.ShowVisionIconOnSeat = flag; break;
                case "ShowHeightOnSeat": s.ShowHeightOnSeat = flag; break;
                case "ShowGradeOnSeat": s.ShowGradeOnSeat = flag; break;
                case "ShowGroupOnSeat": s.ShowGroupOnSeat = flag; break;
                case "ShowRowNumber": s.ShowRowNumber = flag; break;
                case "ShowColumnNumber": s.ShowColumnNumber = flag; break;
                case "ShowSeatHoverCard": s.ShowSeatHoverCard = flag; break;
                case "AutoZoomSeatingChart": s.AutoZoomSeatingChart = flag; break;
                case "AutoSaveEnabled": s.AutoSaveEnabled = flag; break;
                case "MinSeatWidth": s.MinSeatWidth = AsInt(s, key, value); break;
                case "MaxSeatWidth": s.MaxSeatWidth = AsInt(s, key, value); break;
                case "AutoSaveIntervalSeconds": s.AutoSaveIntervalSeconds = AsInt(s, key, value); break;
                case "MaxBackups": s.MaxBackups = AsInt(s, key, value); break;
                case "MaxRecentFiles": s.MaxRecentFiles = AsInt(s, key, value); break;
                case "MaxSolveSeconds": s.MaxSolveSeconds = AsInt(s, key, value); break;
                case "SolveStrength": s.SolverStrength = SolveStrengthExtensions.Parse(value, s.SolverStrength); break;
                case "MaxSnapshots": s.MaxSnapshots = AsInt(s, key, value); break;
                case "SolverSeed": s.SolverSeed = AsInt(s, key, value); break;
                case "UseGeneticAlgorithm": s.UseGeneticAlgorithm = flag; break;
                case "UseParetoPopulation": s.UseParetoPopulation = flag; break;
                case "SearchRandomness": s.SearchRandomness = AsInt(s, key, value); break;
                case "CloseLastTabAction":
                    if (Enum.TryParse(value, true, out CloseLastTabAction action)
                        && Enum.IsDefined(typeof(CloseLastTabAction), action))
                        s.CloseLastTabAction = action;
                    break;
            }
        }

        private static int AsInt(AppSettings s, string key, string value)
        {
            int current = int.TryParse(Get(s, key), out int c) ? c : 0;
            return int.TryParse(value, out int v) ? v : current;
        }

        private static string On(bool value)
        {
            return value ? "True" : "False";
        }
    }
}
