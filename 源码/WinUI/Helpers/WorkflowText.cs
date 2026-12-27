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
        public const string NoClassStatus = "请先新建或打开一个班级";
        /// <summary>没有对象名时的兜底失败句；页内复制一律走 ClassDocumentFeedback.CopyFailed(对象)，把复制的是什么写进失败句（第 61 轮）。</summary>
        public const string CopyFailedStatus = "复制失败：" + ClassActions.CopyFailureReason;
        public const string SeatingChartHint = "提示：左键点选座位，再点另一个座位即可交换，也可直接拖动到目标座位；右键座位可安排学生、编辑或停用座位；方向键可在座位间移动。";
        public const string SeatingPreviewHint = "正在预览快照：座位图仅供查看，点击“恢复此快照”后才会应用到当前座位。";
        public const string SeatingArrangingHint = "正在自动排座：座位图暂时只读，请稍候完成后再交换或修改座位。";
        public const string SeatingPresentationHint = "演示模式只读：按 Esc 退出演示后再修改座位。";
        public const string SeatStatusPreview = "正在预览快照，请先退出预览再修改座位";
        public const string SeatDropOutsideStatus = "拖拽未落在座位上，座位未改动";
        public const string SeatDropInactiveStatus = "目标座位已停用，不能交换";
        public const string SeatDropEmptyStatus = "两个座位都是空座，无需交换";
        public const string SeatDragFixedStatus = "该座位已固定，请先取消固定位置再拖动交换";
        public const string SeatSwapFixedStatus = "该座位已固定，请先取消固定位置再交换";
        public const string SeatSwapFixedMenuStatus = "该座位已固定，请先在右键菜单中取消固定位置再交换";
        public const string SeatDropSelfStatus = "拖回了原来的座位，座位未改动";
        public const string SnapshotHint = "单击预览，双击或按 Enter 恢复；F2 重命名，Delete 删除，右键、Shift+F10 或菜单键更多，Ctrl+Z 撤销。";
        public const string SnapshotItemHelp = "单击预览，双击或按 Enter 恢复；F2 重命名，Delete 删除，右键、Shift+F10 或菜单键打开更多操作";
        /// <summary>
        /// 快照列表项在只读态的读屏说明（第 60 轮）：两种原因都改成从拦截语单源取句，
        /// 与状态栏拦截、按钮悬停同一句式，也都会说明怎么解除只读态。
        /// </summary>
        public static string SnapshotItemHelpArranging => ClassDocumentFeedback.ArrangingBlocked(ClassAction.OperateSnapshot);

        public static string SnapshotItemHelpPresentation
            => ClassDocumentFeedback.PresentationBlocked(ClassAction.OperateSnapshot);
        public const string StudentItemHelp = "双击或按 Enter/F2 编辑，右键、Shift+F10 或菜单键打开更多操作";
        public const string RuleItemHelp = "双击、Enter 或 F2 编辑，右键、Shift+F10 或菜单键打开启用、复制、移动、删除等操作";
        public const string FolderItemHelp = "双击或按 Enter 展开或收起，右键、Shift+F10 或菜单键打开规则架操作";

        public static string RuleEnableCheckName(string displayName)
        {
            return "启用规则：" + (displayName ?? "");
        }

        public static string RulePickCheckName(string displayName)
        {
            return "多选规则：" + (displayName ?? "");
        }

        public static string RuleCollapseButtonName(bool collapsed)
        {
            return collapsed ? "展开子规则" : "收起子规则";
        }

        public static string FolderCollapseButtonName(bool collapsed)
        {
            return collapsed ? "展开规则架" : "收起规则架";
        }

        public static string SortHeaderName(string header)
        {
            return "按“" + (header ?? "") + "”排序";
        }

        public static string SnapshotSortDirectionName(bool descending)
        {
            return "切换快照排序方向，当前" + (descending ? "降序" : "升序");
        }

        public static string StudentSortDirectionName(bool ascending)
        {
            return "切换排序方向，当前" + (ascending ? "升序" : "降序");
        }

        public static string SeatPickerButtonName(int row, int column)
        {
            return string.Format("第 {0} 排第 {1} 列", row, column);
        }

        public static string SeatingSelectedHint(int row, int column, string who)
        {
            return string.Format("已选中 第 {0} 排第 {1} 列（{2}），再点另一个座位即可交换；点空白处或按 Esc 取消选中。",
                row, column, who ?? "");
        }

        /// <summary>
        /// 座位详情卡是否需要额外一行交互说明：只读状态（按住预览/排座中）与固定位置学生必须给出原因，
        /// 普通可编辑座位保持简洁（原生 ToolTip 仍包含完整说明，两者不互相顶替）。
        /// </summary>
        public static bool SeatHoverShowsInteractionHint(bool isPreviewing, bool isArranging, bool isFixed)
        {
            return isPreviewing || isArranging || isFixed;
        }

        /// <summary>
        /// 座位操作提示（用于座位图提示文案与读屏帮助文本）：演示/预览/排座中只读，
        /// 正常编辑时区分启用/停用座位、空座与固定位置学生，避免读屏仍提示不可用的右键操作。
        /// </summary>
        public static string SeatInteractionHint(bool isActive, bool hasStudent, bool isFixed,
            bool isArranging, bool isPreviewing, bool isPresentationMode)
        {
            if (isPresentationMode) return SeatingPresentationHint;
            if (isPreviewing) return "正在预览快照：座位图只读，退出预览后可交换或右键操作。";
            if (isArranging) return "正在自动排座：座位图只读，请稍候再交换或右键修改座位。";
            if (!isActive)
            {
                return hasStudent
                    ? "该座位已停用：右键、Shift+F10 或菜单键可清空该座位或启用该座位。"
                    : "该座位已停用：右键、Shift+F10 或菜单键可启用该座位。";
            }
            // 文案与座位右键菜单逐项对齐：有人坐的启用座位是“更换学生/编辑该学生/清空该座位”，
            // 已固定时菜单还会给“取消固定位置”，提示里不写出来用户找不到入口。
            if (isFixed)
                return "该学生已固定位置：取消固定前不能交换；右键、Shift+F10 或菜单键可取消固定位置、更换学生、编辑信息、清空该座位或停用座位。";
            if (!hasStudent)
                return "左键选中后可与其他座位交换，也可直接拖动；右键、Shift+F10 或菜单键可安排学生或停用座位。";
            return "左键选中后可与其他座位交换，也可直接拖动；右键、Shift+F10 或菜单键可更换学生、编辑信息、清空该座位或停用座位。";
        }

        /// <summary>
        /// 座位图里点到已停用座位的提示：停用座位既不进入选中也不参与交换，
        /// 与拖到停用座位（SeatDropInactiveStatus）一样要说明原因，否则像界面失灵。
        /// 残留学生（旧文件/异常数据）时还要给出“清空该座位”的入口。
        /// </summary>
        public static string SeatClickInactiveStatus(bool hasResidualStudent)
        {
            return hasResidualStudent
                ? "该座位已停用但上面还有学生，不能选中或交换；可右键、Shift+F10 或菜单键清空该座位、启用该座位"
                : "该座位已停用，不能选中或交换；可右键、Shift+F10 或菜单键启用该座位";
        }

        /// <summary>座位启停真正生效后的反馈（左键点击与右键菜单、排座页与教室页共用同一句式）。</summary>
        public static string SeatToggleAppliedStatus(bool active, int row, int column)
        {
            return (active ? "已启用" : "已停用") + SeatPickerButtonName(row, column);
        }

        /// <summary>座位已是目标状态：说明没有改动，并保留与成功反馈同样的座位定位。</summary>
        public static string SeatToggleAlreadyStatus(bool active, int row, int column)
        {
            return SeatPickerButtonName(row, column) + (active ? "已启用" : "已停用");
        }

        /// <summary>
        /// 安排/更换学生的结果反馈：顶替了原有学生时必须点名被移出的学生，
        /// 否则用户只会看到“已安排 张三”，不知道 李四 为什么突然不在座位上了。
        /// </summary>
        public static string SeatAssignStatus(string studentName, string replacedName, string fixedNote)
        {
            string name = string.IsNullOrWhiteSpace(studentName) ? "该学生" : studentName.Trim();
            string text = "已安排 " + name;
            string replaced = (replacedName ?? "").Trim();
            if (replaced.Length > 0) text += "，原座位上的 " + replaced + " 已回到未入座名单";
            text += "（可撤销）";
            string note = (fixedNote ?? "").Trim();
            return note.Length == 0 ? text : text + "；" + note;
        }

        /// <summary>安排的学生本来就坐在这个座位：说明未做修改，而不是点了确定毫无反应。</summary>
        public static string SeatAssignUnchangedStatus(string studentName, int row, int column)
        {
            string name = string.IsNullOrWhiteSpace(studentName) ? "该学生" : studentName.Trim();
            return name + " 已经坐在" + SeatPickerButtonName(row, column) + "，未做修改";
        }

        /// <summary>
        /// 快照列表项的读屏说明。只读的原因分演示模式与排座中两种：过去一律说“正在自动排座”，
        /// 在演示模式下等于把用户指向一个并不存在的排座过程。
        /// </summary>
        public static string SnapshotItemHelpText(bool canEdit, bool presentation = false)
        {
            if (canEdit) return SnapshotItemHelp;
            return presentation ? SnapshotItemHelpPresentation : SnapshotItemHelpArranging;
        }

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
                : "点击“新增规则”开始配置，或先新建规则组；规则架可在列表空白处右键、按 Shift+F10 或菜单键新建。";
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
        /// 班级库扫描结果中失效条目（收藏或最近打开指向的文件已被删除/改名）的补充说明；
        /// 没有失效条目时返回空串。条目本身保留在列表底部，否则用户既看不到失效，也没有入口清理。
        /// </summary>
        public static string LibraryMissingSuffix(int missingCount)
        {
            return missingCount <= 0 ? ""
                : "；其中 " + missingCount + " 个文件已不存在（仍保留在列表底部，可右键取消收藏，"
                    + "或在顶部“最近打开”里移除）";
        }

        /// <summary>“移除所选目录”成功后的提示；未选中目录、按所选文件退化移除时要说明是哪个文件引出的目录。</summary>
        public static string LibraryFolderRemoved(string folder, string fromFileName)
        {
            return string.IsNullOrEmpty(fromFileName)
                ? "已移除目录：" + folder
                : "已移除“" + fromFileName + "”所在的扫描目录：" + folder + "（班级文件本身没有删除）";
        }

        /// <summary>“移除所选目录”命中内置目录或不在列表时的提示。</summary>
        public static string LibraryFolderNotCustom(string folder, string fromFileName)
        {
            return string.IsNullOrEmpty(fromFileName)
                ? "该目录不在自定义目录中；内置目录不能移除"
                : "“" + fromFileName + "”所在的目录（" + folder
                    + "）不是自定义扫描目录，内置目录不能移除";
        }

        /// <summary>
        /// 切换标签页失败时的提示：文件被外部删除要说清原因与下一步，其余读取失败保持原有口径。
        /// </summary>
        public static string TabSwitchBlockedMessage(bool fileMissing, string displayName)
        {
            string name = displayName ?? "";
            return fileMissing
                ? "标签页对应的班级文件已不存在，无法打开该标签：" + name
                    + "。可以关闭这个标签页，或从“打开”重新选择文件。"
                : "标签页加载失败，原文档保持不变：" + name;
        }

        /// <summary>
        /// 排座完成对话框在无未满足规则时的说明：没有独立生效规则时不要误报“所有规则均已满足”。
        /// 存在未满足规则时返回空串，由调用方继续输出违规明细。
        /// </summary>
        public static string SnapshotEmptyHint(bool hasSnapshots)
        {
            return hasSnapshots
                ? "试试调整关键词或筛选条件，或点击搜索框右侧的 ✕ 清空搜索。"
                : "点击“保存当前布局”记录这一刻的座次。";
        }

        public static string SettingsEmptyHint()
        {
            return "没有匹配的设置，换个关键字或选择“全部”分类试试。";
        }

        /// <summary>
        /// 帮助与关于对话框中的快捷键/规则说明：集中维护，避免帮助列表与全局快捷键、
        /// 学生/快照列表快捷键及搜索框实际范围脱节。
        /// </summary>
        public static string AboutHelpText()
        {
            return "常用快捷键：\n" +
                "· Ctrl+N 新建班级　Ctrl+O 打开　Ctrl+S 保存　Ctrl+Shift+S 另存为\n" +
                "· Ctrl+R 最近打开　Ctrl+P 打印　Ctrl+Z 撤销　Ctrl+Y 重做　F5 自动排座\n" +
                "· Esc 取消排座 / 退出演示 / 关闭顶部提示\n" +
                "· Ctrl+T 新建标签页　Ctrl+W 关闭标签页　Ctrl+Tab / Ctrl+Shift+Tab 切换标签页\n" +
                "· Ctrl+1…7 切换页面（座位图 / 学生 / 教室布局 / 规则 / 统计 / 设置 / 班级库）\n" +
                "· Ctrl+F 聚焦当前页搜索框（学生 / 规则 / 座位图快照 / 设置 / 班级库）\n" +
                "· 学生页：Enter 或 F2 编辑选中学生、Delete 删除选中学生、Ctrl+A 全选当前列表\n" +
                "· 学生页/规则列表/快照列表/班级库：右键、Shift+F10 或菜单键可打开当前项的更多操作\n" +
                "· 快照列表：Enter 恢复、F2 重命名、Delete 删除；规则列表：Enter 展开/折叠规则架或编辑选中规则、F2 重命名规则架；班级库：Enter 打开选中文件\n" +
                "· 座位图：方向键沿视觉行列移动（自动跳过已停用的座位）；停用座位仍可按右键 / Shift+F10 / 菜单键启用或清空残留学生\n" +
                "\n" +
                "规则说明：\n" +
                "· 在“排座规则”页先选分类，再选择规范动作；\n" +
                "· 方向可选“必须满足”或“禁止出现”，用同一个规范动作精确控制；\n" +
                "· 优先级是唯一的强度控制，越高的规则会被越优先满足；\n" +
                "· 多条规则可以组合成规则组（支持多级嵌套的规则链，最多 8 层，超出部分按未满足处理），子规则只随规则组生效；组内按本组优先级整体计分，子规则自身优先级仅在独立生效时使用；\n" +
                "· 在座位图上右键座位可以安排学生、固定位置或停用座位。";
        }

        public static string ArrangeCompletionMessage(int violationCount, int hardTotal, int softTotal)
        {
            if (violationCount > 0) return "";
            if (hardTotal + softTotal <= 0)
                return "当前没有独立生效的规则，本次排座未应用规则约束；可在“排座规则”添加规则后重新排座。";
            return "所有规则均已满足。";
        }

        /// <summary>
        /// 排座中或演示模式下 PushUndo 会拒绝写入班级设置，此时“已保存”是在说没发生的事。
        /// </summary>
        public static string SettingsClassChangeBlockedNote(bool configWritten)
        {
            return configWritten ? "已保存 · 本班设置未写入" : "本班设置未写入";
        }

        /// <summary>恢复默认值后按实际改动说明结果，本来就是默认值时不能说“已恢复”。</summary>
        public static string SettingsResetResultNote(int globalChanges, bool classOverridesCleared)
        {
            if (globalChanges <= 0 && !classOverridesCleared) return SettingsResetNoChangeNote();
            string globals = "全局设置已恢复默认（" + globalChanges + " 项）";
            string overrides = "本班覆盖已清除，重新跟随全局";
            if (globalChanges <= 0) return overrides;
            if (!classOverridesCleared) return globals;
            return globals + " · " + overrides;
        }

        public static string SettingsResetNoChangeNote()
        {
            return "所有设置本来就是默认值，未做改动";
        }

        /// <summary>
        /// 没有打开班级时，班级作用域的设置其实写进了本机配置成为默认值，
        /// 段落标题必须说清，否则用户以为改了某个班级。
        /// </summary>
        public static string ClassScopeSectionTitle(bool hasClass)
        {
            return hasClass ? "当前班级设置" : "班级设置（未打开班级）";
        }

        public static string ClassScopeSectionSubtitle(bool hasClass, string className)
        {
            return hasClass
                ? "仅对「" + (string.IsNullOrEmpty(className) ? "当前班级" : className)
                    + "」生效，随班级文件一起保存；下次自动排座时生效，不影响正在进行的排座。"
                : "当前没有打开班级：这里的修改写入本机配置，作为新建或打开班级时的默认值；"
                    + "打开班级后同名项目会变成“仅对本班生效”的覆盖。";
        }

        /// <summary>作用域计数说明：无班级时不能写“本班”。</summary>
        public static string SettingsScopeSummary(bool hasClass, int globalCount, int classCount)
        {
            return "全局 " + globalCount + " 项 · " + (hasClass ? "本班 " : "班级默认 ") + classCount + " 项";
        }

        /// <summary>
        /// 分组补充说明：某些开关只是别处的默认值，不写出来用户会以为设置页是唯一的开关。
        /// </summary>
        public static string SettingGroupNote(string group)
        {
            if (group == "学生属性显示")
            {
                // 学生属性开关只是名单页列的默认值，名单页的临时覆盖优先于设置页。
                return "这些开关决定名单页各列的默认显示；名单页“列”菜单里改过的列以那里为准，点“恢复默认列”后回到这里的设置。";
            }
            return "";
        }
    }
}
