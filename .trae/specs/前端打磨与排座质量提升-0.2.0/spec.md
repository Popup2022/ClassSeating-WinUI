# 前端打磨与排座质量提升（v0.2.0）

> 状态（2026-12-16 第六轮历史回填）：本规格随 v0.2.0 发布已完成，后续经 v0.3.0、v0.4.0 及 0.5.0 未发布迭代演进；以下内容作为历史依据保留，不再代表当前实现范围，当前基线与验收口径以 `.trae\documents\项目状态台账.md` 与 `程序\更新日志.md` 为准。

> 父项目：班级排座系统 WinUI 版 v0.1.0 发布后前端与算法打磨。本阶段聚焦用户可直观感知的前端完善 + 排座算法质量提升，多轮迭代直到所有功能成熟稳定。

## 问题概览

| # | 问题 | 来源 |
|---|------|------|
| P1 | 标签页图标（PageTag→Glyph）恢复后不刷新：保存后 `UpdateTabHeaders()` 被调用，但 glyph 来自静态 `PageGlyph(PageTag)`，不是 "HasRecovery / IsDirty / 是否打开" 状态的即时图标。需要在任何状态变化（保存/取消恢复/切换页面/切文件）后都更新 glyph。 | 用户反馈 + 代码审阅 |
| P2 | 班级库中文件不存在的班级应从列表移除（或至少用标记 + 自动清理，当前 BuildItems 把不存在的也加进来，只在排序时把 Exists=false 排到后面，仍然出现在列表）。 | 用户反馈 |
| P3 | 没有学生时，随机排座有弹窗提示（MainWindow.xaml.cs:1143），自动排座却静默走 `ArrangeAsync` 并返回空结果（状态栏没明确报错）。两个入口应统一处理。 | 用户反馈 + 代码审阅 |
| P4 | 顶栏 CommandBar 的 SecondaryCommands 溢出按钮（"更多"）点开后工具栏出现 UI 错乱（用户截图报告）。 | 用户反馈 |
| P5 | 排座算法进一步优化，规则满足率尽量高（当前 37/37 回归通过，但软约束满足率可在长计算时继续提升）。 | 用户反馈 |
| P6 | 学生信息除姓名外都非必填，但编辑界面没有标记哪些必填/选填；部分规则（性别分散、视力优先、小组分散、班干部位置、同桌成绩互补）在学生缺对应字段时可能静默不生效或报错。需要：UI 标注必填 + 排座逻辑对缺失字段有明确兜底。 | 用户反馈 + 代码审阅 |
| P7 | 教室布局页面浏览区域太小，没有充分利用窗口空间。ClassroomPage.xaml 左侧固定 Panel + 中间预览区，窗口放大时预览区增长有限。 | 用户反馈 |
| P8 | 部分文字/控件在窗口较小时显示不全（Grid 布局未设 MinWidth、ScrollViewer 未接入、TextBlock 截断策略不完整）。 | 用户反馈 |
| P9 | 各个 UI 的自适应（窗口缩放、字体缩放、主题切换）不够完善。 | 用户反馈 |
| P10 | "视力需前排关照"的标记（SeatingChartView.cs:1108 小圆点）由 `ShowVisionIconOnSeat` 控制，但没有 SettingsChanged 事件→设置改了不实时生效；此外需要让用户选择是否**启用这个功能**（规则层不触发，但座位图上的提醒是否显示）。 | 用户反馈 + 代码审阅 |
| P11 | 显示视力的设置选项（学生列表列）似乎不起作用 / 不能实时生效。 | 用户反馈 |
| P12 | 本轮完成后版本号升至 0.2.0，并从本版本开始每次发布附带更新日志。 | 用户要求 |

## 非目标

- 不引入新规则类型 / 不扩展求解器算法种类（只优化现有模拟退火的参数与终止条件）。
- 不做大规模页面重构（如把所有页面合并成单文档面板）。
- 不引入 C# 14 `with(...)` 等 IDE 不支持的语法。
- 不修改 `.seat` 文件格式；v0.1.0 产生的 .seat 必须能被 v0.2.0 打开。
- 不做深色/HighContrast 主题设计（仅修复自适应）。

## 用户与场景

用户：初中/高中/小学老师、排座负责人。他们日常使用的是**交互式界面**——点按钮、看状态、拖拽座位、修改设置后立即看到效果。任何前端瑕疵（状态不同步、控件截断、自适应差）都会直接暴露。

## 目标（Goals）

G1. 前端状态实时同步：标签页图标/标题/脏标记、视力标记、学生列表列显示等在设置/数据变化后**立即刷新**，无需用户手动重建。
G2. 统一的输入校验与空态提示：无学生时排座按钮统一反馈；必填字段清晰标注；缺数据学生在规则中有兜底。
G3. 自适应布局：各页面充分利用窗口空间，小窗口下控件可滚动/可截断不丢信息；大窗口下预览区跟着增长。
G4. 溢出菜单（顶栏"更多"）不出现 UI 错乱；视力前排关照标记开关可配置并实时生效。
G5. 求解器在相同时间内产出更高满足率（软硬约束）；多轮长计算下不再卡住。
G6. v0.2.0 版本号 + 首次更新日志就位。

## 约束 / 假设 / 依赖

- WinUI 3 / .NET 11 / Windows 10+ 环境不变。
- Settings 目前通过 AppSettings 对象直接引用读取；没有显式 `Changed` 事件。本阶段需要引入。
- CommandBar.SecondaryCommands 的 UI 错乱可能是 WinUI 3 bug 或模板问题，需要运行时截图复现后定位。
- 求解器优化不能破坏回归测试（37/37 通过，含种子复现、限时、快照历史等）。
- 版本号从 `csproj`、CrashLog.Version、SettingsPage 关于页三处同时改。

## 功能需求

### FR1. 设置变更通知（SettingsChanged）
- AppSettings 提供 `event Action Changed`，任何属性 setter 触发（或由显式 `NotifyChanged()` 批量触发）。
- MainWindow 在导航 / 页面创建时订阅一次；SeatingPage / StudentsPage / SeatingChartView / ClassroomPage / RulesPage / StatsPage / SettingsPage 各自订阅（或通过 MainWindow 分发）。
- 订阅者收到事件后只做**轻量**刷新：Rebuild（座位图）、RefreshColumns（学生列表）、UpdateClassroomPreview（教室布局）、UpdateLegendVisibility（图例）等；不得触发无限循环。

### FR2. 标签页图标 / 标题 / 脏标记实时刷新
- UpdateTabHeaders 应覆盖所有状态变化点：保存 / 另存为 / 新建 / 打开 / 关闭 / 切换页面 / 切文件 / 修改后（IsDirty 变）。
- 当前 IsDirty 变化走 DocumentTab.IsDirty setter；但 _activeTab 的 IsDirty 从 _state.IsDirty 同步，需确保 _state.IsDirty 变化也触发 UpdateTabHeaders（当前 IsDirty setter 已经有 RaisePropertyChanged → MainWindow 订阅后触发 UpdateTabHeaders）。
- 【补充】恢复路径状态（tab.HasRecovery）在 Save 时变 false / DuplicateTab 时变 true 时，UpdateTabHeaders 里应区分图标（当前图标只看 PageTag，恢复中标签没有特别图标）——用户说"图标应该实时更新"意味着恢复中的标签需要一个特殊 glyph 或 badge。

### FR3. 班级库过滤不存在的文件
- BuildItems 中收藏 / 最近打开条目：`File.Exists(path)` 为 false 时**跳过**，不加入列表。
- ScanFolder 扫描的目录条目已经是物理文件，天然存在；但目录可能已被删除，也需要过滤。
- 过滤不存在的文件**不要**从收藏 / 最近打开的持久化配置中删除，只是不显示（避免用户删了误操作）。

### FR4. 空学生统一提示
- BtnArrange_Click：进入 ArrangeAsync 前检查 `Students.Count == 0`（或 `有效座位数 == 0` 或 `学生数 > 有效座位数`），与 RandomArrange 一致用 DialogHelper.ShowMessageAsync 弹窗提示。
- ArrangeAsync 内部也要防御性检查，在 students 为空时快速返回 null 并 RaiseStatus，不能走进求解器。

### FR5. 顶栏"更多"按钮 UI 错乱修复
- 运行时截图复现后定位根因（可能是 DefaultLabelPosition、IsDynamicOverflowEnabled、SecondaryCommands 的模板问题或 InfoBar 占用空间导致布局抖动）。
- 修复后必须保证：打开 SecondaryCommands 不破坏顶栏外观、不遮挡导航 / 标签页 / 状态栏。

### FR6. 学生必填字段标注 + 缺字段兜底
- 【UI】StudentEditorDialog（学生编辑弹窗）与 BulkEditDialog（批量编辑弹窗）中，姓名标注为**必填**（红色星号 + 验证）；其他字段（学号、性别、身高、视力、小组、班干部、成绩、备注）标注为**选填**。
- 【数据导入】ImportRowsAsync 中已经对空学生做校验（姓名必须有），继续保持。
- 【排座逻辑】RuleEngine / SeatingSolver / 各规则类型在读取字段前都要 null / empty / NaN 防御：
  - 性别分散：未知 / 其他 视为独立一组；
  - 视力优先：视力为 null / NaN / 0 的学生**不触发该规则**（不强制排前排），但也不拖后腿；
  - 小组分散：Group 为空视为无小组，可与任何学生同组；
  - 班干部位置：IsLeader=false 或字段缺失都视为"不是班干部"；
  - 同桌成绩互补：Grade 为 null / NaN 的学生**跳过该规则**（不参与评价）。
- 每条规则需要在执行前做 **Preflight** 检查，把因字段缺失跳过的学生数量收集并写入"排座报告"，供用户了解影响面。

### FR7. 教室布局自适应
- ClassroomPage.xaml.cs 中间的预览区（座位图小预览）改为 **Grid 星号行**，随窗口增长；左侧控制面板固定宽度。
- 预览区在窗口窄时不出现水平滚动（内部已有 MinWidth 的控件要把 MinWidth 降下来或用 ScrollViewer）。
- 讲台方向切换、同桌分组时预览区都刷新。

### FR8. 有限窗口大小下的控件完整显示
- 逐项排查所有页面 / 弹窗 / 对话框：MinWidth 设置是否过大；TextBlock 是否有 TextTrimming + MaxWidth；Grid 是否缺少 ScrollViewer 包裹。
- 特别关注：SettingsPage 各分类卡片、RulesPage 规则列表、StudentsPage 工具栏、SeatingPage 图例、About 对话框。
- 修复后在 960×600 窗口下测试各主要页面无截断。

### FR9. 全局自适应（窗口缩放 / 字体缩放 / 主题）
- 引入 SettingsChanged 后，主题切换（Light/Dark）→ 自动 Rebuild 座位图。
- 引入最小窗口尺寸（MainWindow 构造函数中已有 MinWidth/MinHeight，检查是否生效）。
- CommandBar / NavigationView / TabView 在窗口极窄时都能优雅降级（overflow 到 SecondaryCommands、折叠到 Compact 模式）。

### FR10. 视力前排关照标记可开关 + 实时生效
- 【设置】"座位卡片"分类下已有 `ShowVisionIconOnSeat`（bool，默认 true）。保留这个项，但要：
  1. **重命名 / 说明更清楚**："显示视力需前排关照标记"，提示"关闭后座位图左上角不再显示红色提醒圆点"。
  2. **实时生效**：订阅 SettingsChanged → Rebuild SeatingChartView。
  3. SeatingChartView.Rebuild 已读取 `settings.ShowVisionIconOnSeat`，问题只在没触发 Rebuild。
- 【视力显示列】StudentsPage 学生列表的 "显示视力"（ShowVision）也需要实时生效（同上，订阅 SettingsChanged → RefreshColumns）。

### FR11. 求解器优化
- 在保持 API 兼容的前提下，调整：
  1. 初始温度 / 冷却率 / 迭代数 与 MaxSeconds 的联动（MaxSeconds 大时给更多迭代，MaxSeconds 小时用更激进冷却）。
  2. 每轮温度后增加**重启概率**：连续 N 轮无改进时，有概率回退到更优的历史解附近继续搜索，而不是单调冷却导致过早陷入局部极小。
  3. 每次温度下降后**自适应迭代次数**：前期多迭代广覆盖，后期少迭代精调。
  4. 软约束违反的惩罚系数在优化过程中**动态提升**（拉格朗日乘子法思想），让算法在软约束冲突权衡中逐步收敛到用户偏好的优先级。
- 所有优化都必须：种子可复现、限时遵守、有取消点。

### FR12. 版本号 + 更新日志
- 版本号从 0.1.0 → 0.2.0，三处同步更新（csproj、CrashLog.Version、SettingsPage 关于页回退）。
- 首次发布更新日志：新建 `程序\更新日志.md`（或在「使用教程」内加一节），列出自 v0.1.0 以来的主要改进。
- 更新日志从本次起持续维护。

## 验收标准

| # | AC | 类型 |
|---|----|------|
| AC1 | 标签页图标（脏标记 `*` / 恢复状态 / 页面 glyph）在保存、新建、打开、切换、恢复完成后**立即**刷新，无需任何额外操作 | rule |
| AC2 | 班级库列表中，收藏 / 最近打开 / 扫描目录条目不包含文件不存在的条目（除非正在被打开 / 为当前文件） | rule |
| AC3 | 无学生 / 学生 > 有效座位 时，自动排座与随机排座都弹出同样风格的提示；ArrangeAsync 内部防御性返回 | rule |
| AC4 | 顶栏 SecondaryCommands 打开时，顶栏、导航、标签页、状态栏布局无错乱、无重叠、无截断 | rule |
| AC5 | 所有规则类型在学生缺对应字段时不崩溃、不静默破坏；排座报告中汇总"因字段缺失跳过 N 个学生" | rule |
| AC6 | 学生编辑界面明确标注必填字段（姓名）；其他字段标注选填 | rule |
| AC7 | 教室布局页面预览区随窗口大小动态增长；960×600 下无水平滚动条 | rule |
| AC8 | 各页面在 960×600 窗口下主要控件和文字无截断（可滚动的区域除外） | rule |
| AC9 | 设置项（ShowVisionIconOnSeat、ShowVision、AutoZoomSeatingChart 等）在 SettingsPage 保存后，座位图 / 学生列表 / 教室预览**立即刷新** | rule |
| AC10 | 主题（Light/Dark）切换后座位图 / 学生列表 / 图例立即换色 | rule |
| AC11 | 求解器长计算（60s）结束后，软硬约束满足率相较 v0.1.0 有**可测量提升**（同数据、同规则、同种子在 0.1.0 / 0.2.0 下跑一次对比，软约束满足数量增加 ≥ 5% 或 violations 减少 ≥ 5%） | rubric |
| AC12 | 回归测试（37/37）全部通过；Release 构建 0 警告 0 错误 | rule |
| AC13 | 版本号 0.2.0 在 exe 文件版本、CrashLog.Version、SettingsPage 关于页三处一致显示；更新日志存在并覆盖本次全部改动 | rule |
| AC14 | v0.1.0 产生的 .seat 文件可被 v0.2.0 正常打开、编辑、保存 | rule |
| AC15 | 整体前端自适应与状态实时性的打磨程度：在以下场景中不出现状态滞后或 UI 错乱——(a) 窗口从 1920×1080 缩到 960×600 再还原；(b) 切换 Light/Dark 主题；(c) 连续开 5 个标签页后切换；(d) 修改设置后立即回座位图；(e) 快速拖拽 10 个学生并连续 Ctrl+Z / Ctrl+Y。0-5 分，阈值 ≥ 4 | rubric |

## 依赖与假设

- 假设 WinUI 3 的 CommandBar.SecondaryCommands 有合理模板（UI 错乱可能来自 InfoBar 挤空间，也可能是 FontIcon Glyph 不在 Segoe MDL2 Assets 中）。
- 假设 SeatingSolver 可在保留现有 API 签名的前提下注入更优的退火参数与策略（MaxSeconds 是唯一外部控制）。
- 假设 AppSettings.setter 加 Changed 事件不会引起无限递归（所有现有 setter 都是简单字段赋值，无副作用）。
- 假设 v0.1.0 的 .seat 格式不涉及本次任何改动（本次不碰 ClassFileService / Student / SeatingRule 的序列化）。
