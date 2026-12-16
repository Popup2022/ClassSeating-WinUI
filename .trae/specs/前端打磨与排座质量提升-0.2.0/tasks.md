# 实现任务队列

> 状态（2026-12-16 第六轮历史回填）：本队列属于已发布的 v0.2.0 规格，12 项任务在 v0.2.0 发布时均已落地；原状态因未及时回填而全为 pending，现统一标注为 completed。任务正文与历史依据保留，后续迭代状态见 `.trae\documents\项目状态台账.md` 与 `程序\更新日志.md`。

> 父验收标准见 spec.md。每项标注 `Status`、`Priority`、映射的 AC、任务本地测试要求（TR）。

## Task 1：引入 SettingsChanged 事件 + 全站订阅（FR1，前置）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: high
- 映射 AC: AC9, AC10, AC15
- 范围：`源码\WinUI\Models\AppSettings.cs`（加 `event Action Changed`、setter 触发）；`源码\WinUI\AppState.cs`（Settings 属性变化时 NotifyChanged）；MainWindow 及各页面订阅。
- Completion 目标：改设置后座位图 / 学生列表 / 教室预览 / 图例**立即**刷新，无需手动 Rebuild。

### 子任务

1. `AppSettings.cs`：加 `public event Action Changed;`，每个公共属性 setter 里触发（简单字段赋值无副作用，直接触发不递归）；批量 setter（LoadFromFile 后）手动 `Changed?.Invoke()` 一次。
2. `AppState.cs`：Settings 是 MainWindow 共享对象，只需在 AppSettings 触发时 MainWindow 或各页面订阅。
3. `MainWindow.xaml.cs`：构造函数订阅 `_state.Settings.Changed`，触发 `UpdateStatus()`、`UpdateTabHeaders()`、`ShowStartupInfo` 状态（需要时）。
4. `SeatingChartView.cs`：订阅 State.Settings.Changed → Rebuild()。
5. `StudentsPage.cs`：订阅 State.Settings.Changed → 刷新列（重建 ListView 列定义，保持选中项）。
6. `ClassroomPage.xaml.cs`：订阅 → 更新预览区。
7. `SettingsPage.xaml.cs`：订阅 → 界面值同步（防止用户在设置页改值后又被 LoadDefaults 覆盖）。

### 本地测试要求
- TR1 (rule)：改完设置后，座位图、学生列表、教室预览**立即可见变化**（无 500ms 延迟）。
- TR2 (rule)：Light/Dark 切换（设置改 Theme）后，座位图颜色立即更新。
- TR3 (rule)：无无限循环（在日志里没有发现重复 Rebuild > 5 次）。
- TR4 (rule)：Release 构建 0 警告 0 错误。

---

## Task 2：标签页图标 / 标题 / 脏标记实时刷新（FR2）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: high
- 映射 AC: AC1, AC15
- 范围：`MainWindow.xaml.cs` 中 `UpdateTabHeaders()` 调用点梳理 + `BuildTabHeader` / glyph 逻辑增强。
- Completion 目标：任何影响标签页状态的操作后都刷新；恢复中标签有独特 glyph。

### 子任务
1. 确认 DocumentTab.IsDirty setter 触发 PropertyChanged → MainWindow 订阅后调 UpdateTabHeaders（当前可能已有）。
2. 任何修改 `tab.HasRecovery` 的代码后都调 UpdateTabHeaders（当前已有 ~15 处）。
3. 新增：恢复进行中（tab.HasRecovery=true 但文件还在生成时）用另一个 glyph（如时钟 / 警告三角），完成后换成正常 glyph。
4. IsDirty 变化时立即 UpdateTabHeaders（可能已有，但需验证）。

### 本地测试要求
- TR1 (rule)：保存后 `*` 立即消失；修改后 `*` 立即出现。
- TR2 (rule)：有恢复文件的标签页显示特殊 glyph，用户能一眼识别。
- TR3 (rule)：多个标签页同时存在时，切换 / 打开 / 关闭后所有标签图标都正确。

---

## Task 3：班级库过滤不存在的文件（FR3）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: medium
- 映射 AC: AC2
- 范围：`Pages\LibraryPage.cs` BuildItems 中 favorites / recents 处理；ClassLibraryService.cs 中 ScanFolder 的路径。
- Completion 目标：不存在的文件不出现在列表里（但不从收藏/最近打开持久化数据中删除）。

### 本地测试要求
- TR1 (rule)：删除班级文件后，刷新班级库，该项不再出现。
- TR2 (rule)：文件被恢复/新建后，刷新班级库，该项重新出现。
- TR3 (rule)：收藏 / 最近打开的持久化 JSON 中仍保留原路径（防误删）。

---

## Task 4：空学生 / 座位不足统一提示（FR4）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: medium
- 映射 AC: AC3
- 范围：`MainWindow.xaml.cs` BtnArrange_Click；`AppState.cs` ArrangeAsync 入口防御。
- Completion 目标：两个入口（自动排座 F5 / 按钮）都有弹窗 + ArrangeAsync 内部防御。

### 本地测试要求
- TR1 (rule)：新建班级不输入任何学生 → 点自动排座 / 随机排座 → 都弹出"班级里还没有学生"。
- TR2 (rule)：学生数 > 有效座位数 → 弹窗提示"学生数量超过有效座位数"。
- TR3 (rule)：ArrangeAsync 中若 students == null / Count == 0 → 立即返回 null，不进求解器。

---

## Task 5：顶栏 SecondaryCommands UI 错乱修复（FR5）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: high
- 映射 AC: AC4
- 范围：先**运行时复现**（启动程序 → 拖小窗口 → 点 "更多"），再定位。可能修复方向：
  1. TopBar 上 InfoBar 的 Margin / RowSpan 占用空间过多 → 改 Margin="24,4,24,0" 或 IsOpen=false 时 Collapsed。
  2. SecondaryCommands 里 FontIcon 的 Glyph 不在 Segoe MDL2 Assets 中 → 改 Icon="Help" 等内置图标。
  3. IsDynamicOverflowEnabled=true + DefaultLabelPosition="Right" 导致 CommandBar 高度变化 → 改 DefaultLabelPosition="Bottom" 或关闭 overflow。
  4. NavigationView 与 CommandBar 的 ZIndex / ColumnSpan 重叠。

### 本地测试要求
- TR1 (rule)：1366×768 窗口下点"更多" → SecondaryCommands 弹出，顶栏、标签页、导航、状态栏**全部无错位、无截断**。
- TR2 (rule)：960×600 窗口下同样正常。
- TR3 (rule)：打开 SecondaryCommands 后关闭，顶栏布局恢复原样。

---

## Task 6：学生必填字段标注 + 缺字段排座兜底 + Preflight（FR6）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: high
- 映射 AC: AC5, AC6
- 范围：
  1. `Helpers\StudentEditorDialog.cs`（必填红星、空值验证）
  2. `Helpers\BulkEditDialog.cs`（必填红星）
  3. `Services\RuleEngine.cs` / `SeatingSolver.cs` / 各规则类型（null/NaN/empty 防御）
  4. `Pages\SeatingPage.cs` / `Controls\SeatingChartView.cs`（Preflight 结果展示）
- Completion 目标：编辑 UI 清晰标注必填；规则缺字段不崩；Preflight 收集跳过数量写入排座报告。

### 本地测试要求
- TR1 (rule)：StudentEditorDialog 中姓名有红色星号 + 空值时 OK 按钮禁用。
- TR2 (rule)：编辑全缺信息的学生（除姓名）→ 所有规则排座不崩，报告里列出跳过数量。
- TR3 (rule)：视力优先规则在学生 Vision=null 时不强制前置，也不报错。
- TR4 (rule)：班干部位置规则在 IsLeader 缺失时视为 false，正常运行。

---

## Task 7：教室布局自适应 + 预览区最大化（FR7）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: medium
- 映射 AC: AC7, AC15
- 范围：`Pages\ClassroomPage.xaml.cs` 布局代码（代码构建的左侧 Panel + 中间预览区）；或改 ClassroomPage.xaml（如果可编辑）。
- Completion 目标：预览区随窗口增长；960×600 下无水平滚动。

### 本地测试要求
- TR1 (rule)：1920×1080 下预览区填满剩余空间，左右边距合理。
- TR2 (rule)：960×600 下预览区保持最小可用宽度（如 300px），其余空间归控制面板；无水平滚动条。
- TR3 (rule)：改讲台方向、同桌分组后预览立即刷新。

---

## Task 8：全局控件完整显示修复（FR8 + FR9）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: medium
- 映射 AC: AC8, AC15
- 范围：MainWindow + 各页面 + 对话框；逐项排查 MinWidth、TextTrimming、Grid MinWidth。
- Completion 目标：960×600 下主要页面无截断。

### 本地测试要求
- TR1 (rubric)：在 960×600 窗口下逐项手动检查 8 个页面 / 对话框的布局完整性，0-5 分，阈值 ≥ 4。

---

## Task 9：视力前排关照标记开关 + 实时生效（FR10 + FR11 合并）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: medium
- 映射 AC: AC9, AC15
- 范围：
  1. `SettingsCatalog.cs` 中 ShowVisionIconOnSeat 的 Label / Description 更清晰
  2. ShowVision 的 Label / Description 更清晰
  3. 配合 Task 1（SettingsChanged），实时刷新座位图 / 学生列表
- Completion 目标：两个开关改完 → 立即看到效果；设置说明清晰。

### 本地测试要求
- TR1 (rule)：开关 ShowVisionIconOnSeat 后，座位图上红色小圆点**立即**显示/隐藏。
- TR2 (rule)：开关 ShowVision 后，学生列表"视力"列**立即**出现/消失。
- TR3 (rule)：设置界面说明文字让用户一眼明白这个开关控制什么。

---

## Task 10：求解器优化（FR11）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: high
- 映射 AC: AC11, AC12
- 范围：`Services\SeatingSolver.cs` 退火循环内部 + 参数初始化。
- Completion 目标：相同时间内产出更高满足率；种子可复现；限时遵守；取消点不变。

### 本地测试要求
- TR1 (rubric)：同 v0.1.0 数据 + 规则 + 种子 + 时长，v0.2.0 满足率提升 ≥ 5% 或 violations 减少 ≥ 5%。0-5 分，阈值 ≥ 4。
- TR2 (rule)：回归 37/37 通过（含种子复现、限时停止、取消等）。
- TR3 (rule)：`MaxSeconds = 0` 与 `MaxSeconds = 较大值` 都能正确停止。

---

## Task 11：版本号升至 0.2.0 + 更新日志（FR12）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: low
- 映射 AC: AC13
- 范围：csproj、CrashLog.cs、SettingsPage 关于页、新建 `程序\更新日志.md`。
- Completion 目标：三处版本号一致；v0.2.0 更新日志存在。

### 本地测试要求
- TR1 (rule)：Release exe 的 FileVersion/ProductVersion = 0.2.0.0 / 0.2.0。
- TR2 (rule)：SettingsPage 关于页显示 "版本：0.2.0"。
- TR3 (rule)：更新日志覆盖 v0.1.0 → v0.2.0 的所有改动条目。

---

## Task 12：全量验证（回归 + Release + 发布 + 冒烟 + v0.1 兼容性）

- Status: completed（2026-12-16 历史回填；随 v0.2.0 发布完成）
- Priority: high
- 映射 AC: AC12, AC13, AC14, AC15
- 内容：
  1. 回归测试 37/37 → 全 PASS
  2. Release 构建 → 0 警告 0 错误
  3. dotnet publish → `程序\`
  4. 冒烟 UIA：启动 → 各页面 → 960×600 窗口 → 设置改值后立即生效 → 顶栏"更多" → 标签页图标 → 版本号确认 → 图标
  5. v0.1 示例班级文件 → 打开 → 编辑 → 保存（无报错、内容不丢）
  6. 清理测试产物

---

## Review（独立评审）

所有任务完成后委托独立只读评审对照 spec.md 逐项检查；pass 才算收尾，fail 则发现转 pending 回 Implement。
