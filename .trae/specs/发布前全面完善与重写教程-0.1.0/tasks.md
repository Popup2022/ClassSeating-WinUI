# 实现任务队列

> 状态（2026-12-16 第六轮历史回填）：本队列属于已发布的 v0.1.0 规格，13 项任务均已随 v0.1.0 发布/验收收尾；Task 12/13 原遗留的 pending 状态现回填为 completed，独立评审原始文档未单独留存，补见本目录 `review.md` 历史验收索引。任务正文保留，当前基线见 `.trae\documents\项目状态台账.md` 与 `程序\更新日志.md`。

> 父验收标准见 spec.md。每项标注 `Status`、`Priority`、映射的 AC、任务本地测试要求（TR）。

## Task 1：版本号统一升至 0.1.0 并消除硬编码回退

- Status: completed
- Priority: high
- 映射 AC: AC1, AC5
- 范围：`源码\WinUI\ClassSeating.WinUI.csproj`、`源码\WinUI\Helpers\CrashLog.cs`、`源码\WinUI\Pages\SettingsPage.xaml.cs`
- Completion Evidence：csproj `<Version>`/`<AssemblyVersion>`/`<FileVersion>` 均为 0.1.0；CrashLog 新增 `Version` 从程序集读取；SettingsPage 关于页回退改用 `CrashLog.Version`。Release 构建 0 错误 0 警告。最终 grep 见 Task 12。

## Task 2：更换应用图标为「其它与备份」提供的 ico

- Status: completed
- Priority: medium
- 映射 AC: AC6
- 范围：`源码\WinUI\Assets\app.ico`（重新生成），csproj `<ApplicationIcon>` 保持指向 `Assets\app.ico`。
- Completion Evidence：从 16/32/48/64/128/256/512.ico 合成 7 条目多尺寸 app.ico（33012 字节，ICON ENTRIES: 7），PNG 编码，≥256 尺寸 width/height 字节存 0。csproj 已指向该文件。发布版图标冒烟见 Task 12。

## Task 3：修复单实例交接并发写同一文件导致参数丢失（M1）

- Status: completed
- Priority: high
- 映射 AC: AC3, AC8
- 范围：`源码\WinUI\App.xaml.cs`、`源码\WinUI\Helpers\ActivationHandoff.cs`
- Completion Evidence：次实例各写唯一文件 `activation-{pid}-{ticks}-{guid}.txt`，主实例 `TryConsumeAll()` 扫描目录逐个读取、按文件名排序、删除并返回全部有效 .seat 路径；App 侧逐个 `HandleActivation`。构建 0 错误。快速双击多个 .seat 时不再互相覆盖。

## Task 4：求解器接入 CancellationToken，长计算可取消（M2）

- Status: completed
- Priority: high
- 映射 AC: AC3, AC8
- 范围：`源码\ClassSeating\Services\SeatingSolver.cs`、`源码\WinUI\AppState.cs`（ArrangeAsync）、`源码\WinUI\MainWindow.xaml.cs`（关闭）
- Completion Evidence：`Solve(CancellationToken token = default)` 迭代内 `ThrowIfCancellationRequested`，循环后再确认；`ArrangeAsync` 用版本化 CTS，新排座/关闭取消上一次，取消返回 null 并复位 `IsArranging`；`MainWindow.AppWindow_Closing` 改为取消而非阻塞退出。回归 37/37 全绿（含种子复现、限时停止）。

## Task 5：自动保存重入守卫补写最后一次编辑（M3）

- Status: completed
- Priority: medium
- 映射 AC: AC3, AC8
- 范围：`源码\WinUI\AppState.cs`（FlushAutoSave 相关）
- Completion Evidence：新增 `_autoSavePending` 标记；写入进行中再调用 FlushAutoSave 时置位，finally 中若标记为真则 `ScheduleAutoSave()` 补写一次，避免最后一刻编辑丢失；无无限循环（补写走 1s 定时器，写入完成即停）。构建 0 错误。

## Task 6：导出文件（PNG/CSV/HTML）改为原子写入（M4）

- Status: completed
- Priority: medium
- 映射 AC: AC3, AC8
- 范围：`源码\WinUI\Helpers\AtomicFile.cs`、`源码\WinUI\Pages\SeatingPage.cs`（PNG/CSV）、`源码\WinUI\Pages\StudentsPage.cs`（CSV）、`源码\WinUI\Helpers\SeatingReportDialog.cs`（HTML）、`源码\WinUI\MainWindow.xaml.cs`（HTML 座位表）
- Completion Evidence：AtomicFile 新增 `WriteAllText(path,text,Encoding)` 与 `WriteAllBytes`，复用原 temp+Replace 逻辑；PNG 先渲染到内存流读出字节再原子写入；CSV/HTML 三处 `File.WriteAllText` 改为 `AtomicFile.WriteAllText`（保留 UTF-8 BOM）。构建 0 错误。

## Task 7：SettingsPage 资源读取由强转改为 as 降级（L5）

- Status: completed
- Priority: medium
- 映射 AC: AC3, AC8
- 范围：`源码\WinUI\Pages\SettingsPage.xaml.cs`
- Completion Evidence：新增 `StyleOf(key)` 返回 `Resources[key] as Style`；全部 13 处强转替换；缺键不再整页崩溃。Release 构建 0 警告 0 错误。设置页冒烟见 Task 12。

## Task 8：空 catch 静默吞异常改为记入非致命日志（L3）

- Status: completed
- Priority: low
- 映射 AC: AC3, AC8
- 范围：`源码\WinUI` 全量 .cs 空 catch 审计（62 处），择要改造。
- Completion Evidence：经只读审计列出 62 处空 catch；将其中 13 处「隐藏真实故障、有诊断价值」的改为 `CrashLog.Note(context, ex.ToString())`：App.xaml ShowErrorAsync；MainWindow 的 RestoreWindowBounds/SaveWindowBounds/ShowCrashRecoveryPrompt/ApplyTitleBarTheme/AboutVersionRead/TryDeleteRecovery/CleanupStaleTabRecovery×3/DuplicateTab；LibraryPage 复制路径；RulesPage CollectViolationCounts；SettingsPage OpenDirectory。其余 49 处保留空体并附理由：日志/原子基础设施内部（防递归：CrashLog/AtomicFile/CrashGuard/ActivationHandoff）、热路径（SeatingChartView 指针/焦点）、尽力而为清理（删临时文件/备份修剪/扫描单文件失败）、有显式回退（PresentationMode 窗口外观、AppSettings 路径回退）、有意忽略特定异常（OperationCanceledException/RegexMatchTimeoutException）。Release 构建 0 错误，对外行为不变。

## Task 9：次实例转发失败时回退，不静默丢文件（L4）

- Status: completed
- Priority: low
- 映射 AC: AC3, AC8
- 范围：`源码\WinUI\App.xaml.cs`
- Completion Evidence：`RedirectActivationToAsync` 失败时 `CrashLog.Note` 记录且不再无条件 `Kill()`；回退为本实例正常启动（走主窗口启动流程打开命令行 .seat），保证用户文件被打开。构建 0 错误。

## Task 10：第二轮补充审计，覆盖首轮未通读部分

- Status: completed
- Priority: high
- 映射 AC: AC3, AC8
- 范围：`RulesPage.cs`、`StudentsPage.cs`、`SeatingChartView.cs`、`PresentationMode.cs`、`Visuals.cs`、`RulePresets.cs`、`StudentEditorDialog.cs`、`BulkEditDialog.cs`、`SeatingReportDialog.cs`，及全部源 `.xaml`。
- Completion Evidence：委托独立只读审计通读上述文件与 9 个源 .xaml。结论：未发现可行动的崩溃/数据丢失/静默错误/线程UI违规/资源泄漏/逻辑错误问题。逐文件结论已记录：RulesPage（构造期事件守卫、页面实例随窗口同生命周期无泄漏）、StudentsPage（解析在 Task.Run、UI 回主线程、MatchesKeywords AND 语义正确）、SeatingChartView（Width 非 NaN、IsStudentFixed null 保护、拖拽状态恢复完整）、PresentationMode/Visuals/RulePresets/三个对话框均无问题；.xaml 构造期触发器均被代码后置守卫或 `_state==null` 提前返回规避，`AccentButtonStyle` 为 WinUI3 内置资源非缺失键。可行动问题数 = 0，无需修复。

## Task 11：重写使用教程.html（含自定义学生范围参数）

- Status: completed
- Priority: high
- 映射 AC: AC4, AC9
- 范围：`程序\使用教程.html`（覆盖写）；参数以 `源码\ClassSeating\Models\StudentCondition.cs` 为准。
- 内容：快速开始、班级文件、学生管理与导入、教室布局、排座规则（含自定义条件参数表与操作符、AND/OR/括号/取反、条件 vs 排除）、自动/随机排座、快照与撤销、统计与报告、打印与演示、班级库、设置（全局/班级作用域）、标签页、数据目录与备份、常见问题。自包含中文、可离线打开。
- TR1 (rule)：HTML 含自定义参数清单：name/studentnumber/gender/height/vision/group/isleader/grade/notes/visiontext/自定义属性，及操作符与示例。证据：HTML 内容对照 StudentCondition.cs。
- TR2 (rubric)：教程完整性与准确性 0-5，阈值 ≥4。证据：与源码功能点逐项对照记录。

## Task 12：全量回归、Release 构建、发布、冒烟与清理

- Status: completed（2026-12-16 历史回填；随 v0.1.0 发布完成，当前回归基线见项目状态台账）
- Priority: high
- 映射 AC: AC1, AC2, AC5, AC6, AC7
- 范围：`源码\ClassSeating.RegressionTests`、`源码\WinUI`、`程序`
- 步骤：运行回归 → Release 构建 → publish 到 `程序` → 启动冒烟（UIA 截图：启动、打开班级、班级库、设置关于页版本、图标）→ 清理测试产物（自动保存.seat、*.bak、*.tmp、自动备份目录，保留示例文件）。
- TR1 (rule)：回归全部通过。证据：测试输出。
- TR2 (rule)：Release 0 警告 0 错误。证据：构建日志。
- TR3 (rule)：发布版关于页显示 0.1.0、图标为新图标、班级库/设置可进入。证据：截图。
- TR4 (rule)：程序目录无测试残留 .bak/.tmp/自动保存。证据：目录检查。

## Task 13：独立评审（Review 阶段）

- Status: completed（2026-12-16 历史回填；原独立评审文档未单独留存，补见本目录 `review.md` 历史验收索引）
- Priority: high
- 映射 AC: 全部
- 范围：委托独立只读评审核对全部 AC 与实现证据，pass 才收尾；fail 则发现转 pending 回 Implement。
