using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using Windows.ApplicationModel.DataTransfer;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.UI;

namespace ClassSeating.WinUI.Pages
{
    /// <summary>
    /// 规则编辑器：单面板表单式设计。
    /// 顶部选择“规则类型”，下面只显示该类型需要的条件与参数；
    /// 规则组通过勾选子规则来组合，支持多级嵌套（规则链）与环路防护。
    /// </summary>
    public sealed partial class RulesPage : UserControl, IPageLifecycle
    {
        private readonly AppState _state;
        private readonly List<StudentSelectorType> _selectorTypes = [];
        private readonly Dictionary<string, Func<string>> _paramGetters = [];
        private readonly Dictionary<string, CheckBox> _studentChecks = [];
        private readonly List<CheckBox> _childChecks = [];
        private readonly List<RuleTypeInfo> _typeInfos = [];
        private readonly List<string> _ruleCategories = [];
        private readonly List<SeatingRule> _flatRules = [];
        private readonly HashSet<string> _knownFolders = [];
        private readonly HashSet<string> _collapsedFolders = [];
        /// <summary>筛选态下每个规则架（含子规则架）命中的规则条数，用于“命中 / 共 N 条”计数。</summary>
        private readonly Dictionary<string, int> _folderMatched = new(StringComparer.Ordinal);
        /// <summary>“保存规则”按钮在 XAML 里的原说明，首次读取后缓存，避免反复刷新时叠加括号。</summary>
        private string _applyBaseTooltip;
        private bool _multiSelectMode;
        private readonly HashSet<string> _multiChecked = [];
        private readonly Dictionary<string, CheckBox> _multiChecks = [];
        private readonly List<string> _typeFilterCategories = [];
        // 规则组折叠状态：Id 在集合中表示已收起（子规则隐藏）。新规则组默认收起。
        private readonly HashSet<string> _collapsedGroups = [];
        private readonly HashSet<string> _knownGroups = [];
        private readonly Dictionary<string, int> _violationCounts = [];
        private readonly Dictionary<string, RuleAnalysis> _ruleAnalyses = [];
        private readonly Dictionary<string, string> _ruleInvalidReasons = [];
        private readonly Dictionary<string, bool> _ruleScoredStates = [];

        private SeatingRule _editing;
        private bool _editorDirty;
        private bool _typeSelectionChanged;
        // 编辑器当前实际显示的动作：用来区分“用户真的换了动作”和“分类下拉重填列表导致的选中项抖动”。
        private RuleType? _lastEditorType;
        private bool _suppress;
        private readonly bool _initialized;
        private bool _pasteBusy;
        private XamlRoot _dialogRootOverride;
        private readonly DeferredRefreshGate _refreshGate = new();
        private bool _pendingClassRefresh;

        /// <summary>页面未挂载（隐藏页）时允许由主窗口提供对话框根节点。</summary>
        private XamlRoot DialogRoot
        {
            get { return _dialogRootOverride ?? this.XamlRoot; }
        }
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _refreshTimer;
        private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _searchTimer;
        private Func<string> _selectorValueGetter;

        public RulesPage(AppState state)
        {
            _state = state;
            InitializeComponent();

            _selectorTypes.Add(StudentSelectorType.All);
            CboSelector.Items.Add("所有学生");
            _selectorTypes.Add(StudentSelectorType.Individual);
            CboSelector.Items.Add("手动指定学生（可多选）");
            _selectorTypes.Add(StudentSelectorType.AllExcept);
            CboSelector.Items.Add("所有学生（排除指定学生）");
            _selectorTypes.Add(StudentSelectorType.ByGender);
            CboSelector.Items.Add("按性别");
            _selectorTypes.Add(StudentSelectorType.ByGroup);
            CboSelector.Items.Add("按小组");
            _selectorTypes.Add(StudentSelectorType.ByLeader);
            CboSelector.Items.Add("班干部 / 非班干部");
            _selectorTypes.Add(StudentSelectorType.ByVisionRange);
            CboSelector.Items.Add("按视力范围（如 4.6-4.9）");
            _selectorTypes.Add(StudentSelectorType.ByHeightRange);
            CboSelector.Items.Add("按身高范围");
            _selectorTypes.Add(StudentSelectorType.ByGradeRange);
            CboSelector.Items.Add("按成绩范围");
            _selectorTypes.Add(StudentSelectorType.ByArea);
            CboSelector.Items.Add("按当前所在区域");
            _selectorTypes.Add(StudentSelectorType.ByCustom);
            CboSelector.Items.Add("自定义条件（表达式）");

            // 规则分类 + 正向动作列表：先选分类，再选动作
            CboRuleCategory.Items.Add("全部分类");
            foreach (string category in RuleCatalog.Categories())
            {
                _ruleCategories.Add(category);
                CboRuleCategory.Items.Add(category);
            }
            CboRuleCategory.SelectedIndex = 0;
            PopulateTypeList(null);
            CboRuleCategory.SelectionChanged += CboRuleCategory_SelectionChanged;

            foreach (SeatRangeType type in Enum.GetValues(typeof(SeatRangeType)))
                CboSeatRangeType.Items.Add(RuleCatalog.SeatRangeTypeName(type));

            CboUsage.Items.Add("独立生效（顶层评价）");
            CboUsage.Items.Add("仅作为子规则生效（跟随规则组）");
            CboUsage.SelectedIndex = 0;

            CboPriority.Items.Add("硬性约束（必须满足）");
            CboPriority.Items.Add("高优先级");
            CboPriority.Items.Add("中优先级");
            CboPriority.Items.Add("低优先级");
            CboPriority.SelectedIndex = 2;

            CboFilter.Items.Add("全部状态");
            CboFilter.Items.Add("仅启用");
            CboFilter.Items.Add("仅停用");
            CboFilter.SelectedIndex = 0;

            CboTypeFilter.Items.Add("全部类型");
            CboTypeFilter.Items.Add("规则组");
            foreach (string category in RuleCatalog.Categories())
            {
                _typeFilterCategories.Add(category);
                CboTypeFilter.Items.Add(category);
            }
            CboTypeFilter.SelectedIndex = 0;

            CboSortRules.Items.Add("按层级");
            CboSortRules.Items.Add("按优先级");
            CboSortRules.Items.Add("按名称");
            CboSortRules.SelectedIndex = 0;

            ListRules.RightTapped += ListRules_RightTapped;
            ListRules.KeyDown += ListRules_KeyDown;

            _state.ClassChanged += OnClassChanged;
            _state.SeatingChanged += OnSeatingChanged;
            // 排座开始/结束时工具栏的可用态与悬停原因要立刻跟上，不能等下一次列表刷新才置灰。
            _state.ArrangingStateChanged += OnArrangingStateChanged;
            _refreshTimer = DispatcherQueue.CreateTimer();
            _refreshTimer.Interval = TimeSpan.FromMilliseconds(200);
            _refreshTimer.IsRepeating = false;
            _refreshTimer.Tick += (_, _) =>
            {
                _refreshTimer.Stop();
                if (_refreshGate.CanRefreshNow()) RefreshRules();
            };
            _searchTimer = DispatcherQueue.CreateTimer();
            _searchTimer.Interval = TimeSpan.FromMilliseconds(200);
            _searchTimer.IsRepeating = false;
            _searchTimer.Tick += (_, _) =>
            {
                _searchTimer.Stop();
                if (!_initialized || _suppress) return;
                if (_refreshGate.CanRefreshNow()) RefreshRules();
            };
            _initialized = true;

            TxtName.TextChanged += (_, _) => { MarkEditorDirty(); };
            TxtDescription.TextChanged += (_, _) => { MarkEditorDirty(); };
            TxtSeatRangeValue.TextChanged += (_, _) => { MarkEditorDirty(); };
            // 动作下拉的“脏”标记放在 CboRuleType_SelectionChanged 里：
            // 只有真正换了动作才算修改，分类筛选重填列表不应当成用户编辑。
            CboUsage.SelectionChanged += (_, _) => { MarkEditorDirty(); };
            CboPriority.SelectionChanged += (_, _) => { MarkEditorDirty(); };
            CboSelector.SelectionChanged += (_, _) => { MarkEditorDirty(); };
            CboSeatRangeType.SelectionChanged += (_, _) => { MarkEditorDirty(); };
            RdoPositive.Checked += (_, _) => { MarkEditorDirty(); };
            RdoNegative.Checked += (_, _) => { MarkEditorDirty(); };
            ChkPairAll.Checked += (_, _) => { MarkEditorDirty(); };
            ChkPairAll.Unchecked += (_, _) => { MarkEditorDirty(); };

            RefreshRules();
            BeginNewRule();
            Loaded += RulesPage_Loaded;
        }

        private bool _firstLoadScrollReset;

        private void RulesPage_Loaded(object sender, RoutedEventArgs e)
        {
            if (_firstLoadScrollReset) return;
            _firstLoadScrollReset = true;
            // 首帧焦点会把内部滚动区带到中部，导致顶部内容（规则类型等）被顶出视野。
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                RulesListScroll?.ChangeView(null, 0, null, true);
                EditorScroll?.ChangeView(null, 0, null, true);
            });
        }

        private void RulesListCard_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // 列表高度随窗口伸缩：小窗口下优先保证“新增规则”等操作可见，其余内容由外层滚动兜底。
            double inner = e.NewSize.Height - RulesListCard.Padding.Top - RulesListCard.Padding.Bottom;
            if (inner <= 0) return;
            bool compact = inner < 520;
            if (LblRulesHint != null) LblRulesHint.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
            double height = Math.Clamp(inner - (compact ? 234 : 268), 120, 480);
            if (Math.Abs(RulesListHost.Height - height) > 0.5)
                RulesListHost.Height = height;
        }

        private void MarkEditorDirty()
        {
            if (_suppress) return;
            _editorDirty = true;
            BtnApply.IsEnabled = true;
        }

        private void ResetEditorDirty()
        {
            _editorDirty = false;
            BtnApply.IsEnabled = _editing == null;
        }

        private async Task<bool> ConfirmDiscardEditorAsync()
        {
            if (!_editorDirty) return true;
            // 草稿不在撤销栈里，确认文案必须说“放弃后找不回”；确认框没能显示时也不能当成用户取消。
            return await ConfirmDestructiveAsync("放弃修改", ConfirmDialogText.RuleDraftDiscardConfirm(),
                "放弃修改");
        }

        /// <summary>规则编辑器是否存在尚未点击“应用”的草稿（含新增规则表单）。</summary>
        public bool HasUnsavedDraft
        {
            get { return _editorDirty; }
        }

        /// <summary>
        /// 切换标签页或班级前调用：有未应用草稿时让用户选择“保存并应用 / 放弃修改 / 取消”，
        /// 返回 true 表示可以继续切换；任何取消或保存失败都保留草稿并中止切换。
        /// </summary>
        public async Task<bool> ResolveDraftBeforeLeaveAsync(XamlRoot dialogRoot = null, string action = null)
        {
            if (!_editorDirty) return true;
            _dialogRootOverride = dialogRoot;
            try
            {
                ClassGroup group = _state.Class;
                if (group == null)
                {
                    BeginNewRule();
                    return true;
                }
                string target = _editing == null
                    ? "正在新增的规则"
                    : "规则“" + RuleTree.DisplayName(_editing) + "”";
                // 拦截语要点名用户本来要做的事：从“关闭标签页”进来却被告知“已取消切换”，等于没回答。
                string act = string.IsNullOrWhiteSpace(action) ? "切换" : action.Trim();
                ContentDialog dialog = new()
                {
                    XamlRoot = DialogRoot,
                    Title = "未应用的规则修改",
                    Content = new TextBlock
                    {
                        Text = target + "还有未点击“应用”的修改。" + act + "后这些修改会丢失，是否先保存并应用？",
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = 520
                    },
                    PrimaryButtonText = "保存并应用",
                    SecondaryButtonText = "放弃修改",
                    CloseButtonText = "取消",
                    DefaultButton = ContentDialogButton.Primary
                };
                string error = null;
                ContentDialogResult result = await DialogHelper.ShowAsync(dialog,
                    (string message) => { error = message; });
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus("班级已切换，已取消" + act + "，规则草稿仍保留");
                    return false;
                }
                if (result == ContentDialogResult.None)
                {
                    if (!string.IsNullOrEmpty(error))
                        _state.RaiseStatus("无法显示规则草稿确认：" + error + "，已取消" + act);
                    else
                        _state.RaiseStatus("已取消" + act + "，规则草稿仍保留");
                    return false;
                }
                if (result == ContentDialogResult.Secondary)
                {
                    BeginNewRule();
                    _state.RaiseStatus("已放弃规则编辑器中未应用的修改");
                    return true;
                }
                await ApplyCurrentRuleAsync();
                if (!ReferenceEquals(_state.Class, group)) return false;
                if (_editorDirty)
                {
                    _state.RaiseStatus("规则草稿尚未保存，已取消" + act);
                    return false;
                }
                return true;
            }
            finally
            {
                _dialogRootOverride = null;
            }
        }

        /// <summary>
        /// 撤销/重做前保护规则编辑器中尚未点击“应用”的草稿。
        /// 撤销/重做不能复用“保存并应用”（那会写入撤销栈并清空重做栈），
        /// 只能在用户明确同意放弃草稿后继续本次撤销/重做。
        /// </summary>
        public async Task<bool> ConfirmDiscardDraftBeforeHistoryAsync(string actionName, XamlRoot dialogRoot = null)
        {
            if (!_editorDirty) return true;
            string action = string.IsNullOrEmpty(actionName) ? ClassActions.Name(ClassAction.Undo) : actionName;
            _dialogRootOverride = dialogRoot;
            try
            {
                ClassGroup group = _state.Class;
                if (group == null)
                {
                    BeginNewRule();
                    return true;
                }
                string target = _editing == null
                    ? "正在新增的规则"
                    : "规则“" + RuleTree.DisplayName(_editing) + "”";
                ConfirmResult result = await DialogHelper.ConfirmWithErrorAsync(DialogRoot,
                    action + "前确认规则草稿",
                    target + "还有未点击“应用”的修改。" + action
                        + "会先放弃这些未应用的修改，且它们不在撤销记录中、无法恢复。是否放弃并继续" + action + "？",
                    "放弃修改并" + action, true);
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus("班级已切换，已取消" + action + "，规则草稿仍保留");
                    return false;
                }
                if (!result.Ok)
                {
                    if (!string.IsNullOrEmpty(result.Error))
                        _state.RaiseStatus("无法显示规则草稿确认：" + result.Error + "，已取消" + action);
                    else
                        _state.RaiseStatus("已取消" + action + "，规则草稿仍保留");
                    return false;
                }
                BeginNewRule();
                _state.RaiseStatus("已放弃规则编辑器中未应用的修改");
                return true;
            }
            finally
            {
                _dialogRootOverride = null;
            }
        }

        /// <summary>异步对话框返回后确认仍停留在同一个班级，避免把旧操作写到切换后的班级。</summary>
        private bool EnsureCurrentClass(ClassGroup group, string actionName)
        {
            if (ReferenceEquals(_state.Class, group)) return true;
            _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(actionName));
            return false;
        }

        /// <summary>动作名枚举版（第 61 轮）：取消提示里的动作名与拦截语、撤销栈取同一处。</summary>
        private bool EnsureCurrentClass(ClassGroup group, ClassAction actionName)
        {
            return EnsureCurrentClass(group, ClassActions.Name(actionName));
        }

        /// <summary>
        /// 规则写操作的只读态前置拦截：无班级、演示模式、排座中三种情况的说法与按钮置灰说明
        /// 共用同一处措辞（<see cref="RuleShelfFeedback.GuardReason"/>），不再让用户填完整张表单、
        /// 或点下去才被撤销层用“请稍候再修改文档”这种与规则页无关的说法挡回来。
        /// </summary>
        private bool BlockedByReadOnly()
        {
            // 点击拦截与按钮置灰同一处根，排座中一档额外写明可按 Esc 取消（悬停仍用短句式的 GuardReason）。
            string reason = RuleShelfFeedback.StatusReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            if (reason.Length == 0) return false;
            _state.RaiseStatus(reason);
            return true;
        }

        /// <summary>
        /// 删除类确认的统一入口：破坏性操作默认聚焦“取消”，并且把“确认框没能显示”与
        /// “用户点了取消”分开说明——前者过去会被当成取消，点了删除却毫无反馈。
        /// </summary>
        private async Task<bool> ConfirmDestructiveAsync(string title, string message, string primaryText)
        {
            ConfirmResult result = await DialogHelper.ConfirmWithErrorAsync(DialogRoot, title,
                message, primaryText, true);
            if (!string.IsNullOrEmpty(result.Error))
            {
                _state.RaiseStatus("确认框未能显示，未做修改：" + result.Error);
                return false;
            }
            return result.Ok;
        }

        /// <summary>确认框标题的动作名枚举版（第 61 轮）：标题、取消提示与拦截语共用同一处说法。</summary>
        private Task<bool> ConfirmDestructiveAsync(ClassAction title, string message, string primaryText)
        {
            return ConfirmDestructiveAsync(ClassActions.Name(title), message, primaryText);
        }

        public void OnPageDeactivated()
        {
            _refreshGate.Deactivate();
            _refreshTimer?.Stop();
            _searchTimer?.Stop();
        }

        public void OnPageActivated()
        {
            if (!_refreshGate.Activate()) return;
            if (_pendingClassRefresh)
            {
                _pendingClassRefresh = false;
                ApplyClassChanged();
            }
            else
            {
                RefreshRules();
            }
        }

        private void OnSeatingChanged()
        {
            // 排座/座位调整可能连发多次事件，合并为一次刷新；隐藏页只记录待刷新。
            if (!_refreshGate.CanRefreshNow()) return;
            _refreshTimer?.Start();
        }

        /// <summary>
        /// 排座开始/结束：立刻复核工具栏按钮的可用态与悬停原因，避免按钮留着可写态的样子、
        /// 用户点下去才被状态栏挡回来。隐藏页会在重新显示时随列表刷新再复核一次。
        /// </summary>
        private void OnArrangingStateChanged()
        {
            if (!_refreshGate.CanRefreshNow()) return;
            UpdateRuleActionButtons();
        }

        private void OnClassChanged()
        {
            if (!_refreshGate.CanRefreshNow())
            {
                _pendingClassRefresh = true;
                return;
            }
            ApplyClassChanged();
        }

        private void ApplyClassChanged()
        {
            if (_state.Class == null)
            {
                _editing = null;
                ResetEditorDirty();
                RefreshRules();
                return;
            }
            if (_editing != null && !_state.Class.Rules.Contains(_editing))
            {
                if (_editorDirty)
                {
                    _state.RaiseStatus("规则列表已变化，规则编辑器中未应用的修改已放弃");
                    BeginNewRule();
                }
                else
                {
                    // 撤销/重做会用克隆对象替换整份规则列表；当前规则仍存在时按 Id 重新绑定，
                    // 保留列表选中与编辑器内容，不必重置为新增规则表单。
                    SeatingRule live = string.IsNullOrEmpty(_editing.Id)
                        ? null : RuleTree.Find(_state.Class.Rules, _editing.Id);
                    if (live != null) LoadRuleToEditor(live);
                    else BeginNewRule();
                }
            }
            RefreshRules();
        }

        #region 规则类型

        private int IndexOfType(RuleType type)
        {
            for (int i = 0; i < _typeInfos.Count; i++)
                if (_typeInfos[i].Type == type) return i;
            return -1;
        }

        private void PopulateTypeList(string category)
        {
            _typeInfos.Clear();
            CboRuleType.Items.Clear();
            if (string.IsNullOrEmpty(category))
            {
                foreach (string cat in _ruleCategories)
                {
                    foreach (RuleTypeInfo info in RuleCatalog.ByCategory(cat))
                    {
                        _typeInfos.Add(info);
                        CboRuleType.Items.Add(cat + " · " + info.Name);
                    }
                }
            }
            else
            {
                foreach (RuleTypeInfo info in RuleCatalog.ByCategory(category))
                {
                    _typeInfos.Add(info);
                    CboRuleType.Items.Add(info.Name);
                }
            }
        }

        /// <summary>把编辑器切换到指定正向动作，并同步分类下拉框。</summary>
        private void SelectRuleType(RuleType type)
        {
            RuleTypeInfo info = RuleCatalog.Get(type);
            int categoryIndex = 0;
            if (info != null)
            {
                int index = _ruleCategories.IndexOf(info.Category);
                if (index >= 0) categoryIndex = index + 1;
            }

            bool wasSuppress = _suppress;
            _suppress = true;
            CboRuleCategory.SelectedIndex = categoryIndex;
            PopulateTypeList(categoryIndex == 0 ? null : _ruleCategories[categoryIndex - 1]);
            int typeIndex = IndexOfType(type);
            if (typeIndex < 0 && categoryIndex != 0)
            {
                // 分类信息缺失时退回“全部分类”，保证仍能选中目标动作
                CboRuleCategory.SelectedIndex = 0;
                PopulateTypeList(null);
                typeIndex = IndexOfType(type);
            }
            if (typeIndex < 0 && info != null)
            {
                // 反向别名（如旧数据里的“视力优先坐前排”）不在动作列表中，
                // 编辑旧规则时把它临时补进列表，避免下拉框空白或显示成别的动作。
                _typeInfos.Add(info);
                CboRuleType.Items.Add(categoryIndex == 0 ? info.Category + " · " + info.Name : info.Name);
                typeIndex = _typeInfos.Count - 1;
            }
            if (typeIndex < 0 && CboRuleType.Items.Count > 0) typeIndex = 0;
            CboRuleType.SelectedIndex = typeIndex;
            // 记录真正落到的动作：分类下拉重填时列表会被清空再重选，落回同一动作不算用户切换类型。
            _lastEditorType = typeIndex >= 0 ? _typeInfos[typeIndex].Type : null;
            _suppress = wasSuppress;
        }

        private void CboRuleCategory_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized || _suppress) return;
            string category = CboRuleCategory.SelectedIndex <= 0
                ? null
                : _ruleCategories[CboRuleCategory.SelectedIndex - 1];
            PopulateTypeList(category);
            if (CboRuleType.Items.Count > 0)
                CboRuleType.SelectedIndex = 0;
        }

        private RuleTypeInfo CurrentTypeInfo()
        {
            int index = CboRuleType.SelectedIndex;
            if (index < 0 || index >= _typeInfos.Count) return _typeInfos.Count > 0 ? _typeInfos[0] : null;
            return _typeInfos[index];
        }

        private void CboRuleType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized || _suppress) return;
            // 分类筛选重填动作列表时，选中项会先清成“无”、再落到新列表第一项；
            // 落回的还是当前动作时不算用户切换类型：误判会把未应用的草稿清成默认参数，
            // 还会抹掉旧文件未知规则类型的兼容标记（TypeUnknown/OriginalTypeName）。
            RuleTypeInfo current = CurrentTypeInfo();
            if (current == null || !RuleEditorFieldPolicy.ResetsEditorForTypeSwitch(_lastEditorType, current.Type))
                return;
            _lastEditorType = current.Type;
            _typeSelectionChanged = true;
            MarkEditorDirty();
            // 在“且/或/异或/非”规则组之间切换时保留已勾选的子规则和规则链顺序；
            // 切到普通规则或从普通规则切到规则组时才清空子规则选择。
            bool wasComposite = SecComposite.Visibility == Visibility.Visible;
            List<string> keptChildIds = wasComposite ? ReadChildIds() : null;
            // 切换动作类型后旧规则的座位范围不再适用，类型与取值一起回到安全默认，避免带入下一条规则。
            bool wasSuppress = _suppress;
            _suppress = true;
            CboSeatRangeType.SelectedIndex = (int)SeatRangeType.FrontRows;
            TxtSeatRangeValue.Text = "";
            _suppress = wasSuppress;
            RebuildForCurrentType(null, keptChildIds);
        }

        #endregion

        #region 规则列表（层级树）

        private void RefreshRules()
        {
            // 刷新期间屏蔽选中事件，避免重建列表时把编辑器内容重新加载一遍
            SeatingRule selected = GetSelectedRule();
            RuleFolder selectedFolder = GetSelectedFolder();
            string selectedId = selected != null ? selected.Id : (selectedFolder == null ? _editing?.Id : null);
            string selectedFolderId = selectedFolder?.Id;

            bool suppress = _suppress;
            _suppress = true;
            try
            {
                ListRules.SelectedIndex = -1;
                ListRules.Items.Clear();
                _flatRules.Clear();
                _multiChecks.Clear();
                _multiChecked.RemoveWhere(id => _state.Class == null || !_state.Class.Rules.Exists(r => r.Id == id));

                if (_state.Class == null)
                {
                    LblRuleCount.Text = "0 条";
                    RulesEmptyTitle.Text = "还没有规则";
                    RulesEmptyHint.Text = WorkflowText.RulesNoClassHint;
                    RulesEmptyState.Visibility = Visibility.Visible;
                    return;
                }

                List<object> entries = BuildListEntries();
                // 批量操作与“全选当前显示的规则”同口径：被筛选/折叠隐藏的规则不再保留勾选，
                // 避免启用、停用、移动或删除作用在列表里看不到的规则上。
                if (_multiChecked.Count > 0)
                {
                    HashSet<string> visibleIds = [];
                    foreach (SeatingRule visible in _flatRules)
                        if (visible != null) visibleIds.Add(visible.Id);
                    _multiChecked.RemoveWhere(id => !visibleIds.Contains(id));
                }
                CollectViolationCounts();
                int enabled = 0;
                // 统计全量规则而非仅当前可见的 _flatRules：折叠的规则组内子规则、筛选隐藏项也属于文档规则。
                foreach (SeatingRule rule in _state.Class.Rules)
                    if (rule != null && rule.IsEnabled) enabled++;
                foreach (object entry in entries)
                {
                    if (entry is RuleFolder folder) ListRules.Items.Add(BuildFolderItem(folder));
                    else if (entry is SeatingRule rule) ListRules.Items.Add(BuildRuleItem(rule));
                }

                int total = _state.Class.Rules.Count;
                LblRuleCount.Text = IsFiltering
                    ? string.Format("显示 {0} / 共 {1} 条 · 启用 {2} 条", _flatRules.Count, total, enabled)
                    : string.Format("{0} 条 · 启用 {1} 条", total, enabled);
                LblRuleFilterSummary.Text = BuildRuleFilterSummary();
                BtnClearRuleFilters.IsEnabled = IsFiltering;
                ToolTipService.SetToolTip(BtnClearRuleFilters, RuleShelfFeedback.ClearFilterReason(IsFiltering));
                RulesEmptyState.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                if (entries.Count == 0)
                {
                    RulesEmptyTitle.Text = IsFiltering ? "没有匹配的规则" : "还没有规则";
                    RulesEmptyHint.Text = WorkflowText.RulesEmptyHint(IsFiltering);
                }

                if (selectedId != null)
                {
                    int index = IndexOfFlat(selectedId);
                    if (index >= 0) ListRules.SelectedIndex = index;
                }
                else if (selectedFolderId != null)
                {
                    int index = IndexOfFolder(selectedFolderId);
                    if (index >= 0) ListRules.SelectedIndex = index;
                }
            }
            finally
            {
                _suppress = suppress;
                UpdateRuleActionButtons();
            }
        }

        /// <summary>
        /// 根据当前选中的规则更新列表工具栏按钮的可用状态与悬停说明，
        /// 避免未选中/已到边界/已独立生效时按钮仍可点击却无反应。
        /// </summary>
        private List<SeatingRule> GetRuleSiblings(SeatingRule rule)
        {
            if (rule == null || _state.Class == null) return [];
            return RuleTree.GetSiblings(_state.Class.Rules, _state.Class.RuleFolders, rule);
        }

        /// <summary>
        /// 要交换位置的那条同级规则此刻是否显示在列表里：搜索/启用状态/类型筛选会把相邻同级规则隐藏，
        /// 此时交换只改到底层顺序，界面看上去毫无变化，还会留下一条“看不出效果”的撤销步骤。
        /// </summary>
        private bool IsMoveNeighbourVisible(List<SeatingRule> siblings, int index, int offset)
        {
            if (siblings == null || index < 0 || index >= siblings.Count) return false;
            int target = index + offset;
            if (target < 0 || target >= siblings.Count) return false;
            SeatingRule neighbour = siblings[target];
            if (neighbour == null) return false;
            return _flatRules.Exists(r => r != null && r.Id == neighbour.Id);
        }

        private void UpdateRuleActionButtons()
        {
            SeatingRule rule = GetSelectedRule();
            ClassGroup group = _state.Class;
            List<SeatingRule> siblings = GetRuleSiblings(rule);
            int index = siblings.IndexOf(rule);
            int count = siblings.Count;
            bool hasRule = rule != null && group != null;
            bool sortedView = CboSortRules.SelectedIndex != 0;
            bool upVisible = IsMoveNeighbourVisible(siblings, index, -1);
            bool downVisible = IsMoveNeighbourVisible(siblings, index, 1);
            bool canUp = hasRule && InteractionPolicy.CanMoveRuleUp(index, sortedView, upVisible);
            bool canDown = hasRule && InteractionPolicy.CanMoveRuleDown(index, count, sortedView, downVisible);
            // 排座中/演示模式是只读态：工具栏写动作与右键菜单条目同时置灰，悬停给出同一句话的拦截原因，
            // 不再出现“按钮看起来能点、点下去才被撤销层用‘请稍候再修改文档’挡回来”。
            string readOnlyNote = RuleShelfFeedback.GuardReason(group != null,
                _state.IsPresentationMode, _state.IsArranging);
            bool blocked = readOnlyNote.Length > 0;
            BtnDuplicateRule.IsEnabled = hasRule && !blocked;
            BtnDeleteRule.IsEnabled = hasRule && !blocked;
            BtnMoveUp.IsEnabled = canUp && !blocked;
            BtnMoveDown.IsEnabled = canDown && !blocked;
            bool alreadyStandalone = hasRule && UndoChangeGuard.RuleAlreadyStandalone(group, rule);
            BtnMakeStandalone.IsEnabled = hasRule && !alreadyStandalone && !blocked;
            string sortMode = CboSortRules.SelectedIndex == 1 ? "按优先级"
                : (CboSortRules.SelectedIndex == 2 ? "按名称" : "");

            ToolTipService.SetToolTip(BtnDuplicateRule, RuleShelfFeedback.Compose(
                hasRule ? "复制当前规则（规则组会连同子规则一起复制）" : "请先选择一条规则", readOnlyNote));
            ToolTipService.SetToolTip(BtnDeleteRule, RuleShelfFeedback.Compose(
                hasRule ? "删除当前规则（可撤销）" : "请先选择一条规则", readOnlyNote));
            ToolTipService.SetToolTip(BtnMoveUp, RuleShelfFeedback.Compose(
                RuleShelfFeedback.MoveReason(true, hasRule, sortedView, sortMode, index, count, upVisible),
                readOnlyNote));
            ToolTipService.SetToolTip(BtnMoveDown, RuleShelfFeedback.Compose(
                RuleShelfFeedback.MoveReason(false, hasRule, sortedView, sortMode, index, count, downVisible),
                readOnlyNote));
            ToolTipService.SetToolTip(BtnMakeStandalone, RuleShelfFeedback.Compose(
                RuleShelfFeedback.StandaloneReason(hasRule, alreadyStandalone), readOnlyNote));
            // “保存规则”由编辑器的脏标记管可用态，只读态不改它的可用态，但提前把拦截原因写在悬停里，
            // 免得用户填完整张表单、按下保存才知道此刻不能改。
            if (BtnApply != null)
            {
                if (_applyBaseTooltip == null)
                {
                    object raw = ToolTipService.GetToolTip(BtnApply);
                    _applyBaseTooltip = raw as string ?? "";
                }
                ToolTipService.SetToolTip(BtnApply, RuleShelfFeedback.Compose(_applyBaseTooltip, readOnlyNote));
            }
        }

        /// <summary>按当前座位评估一次，给列表中的规则提供未满足提示。</summary>
        private void CollectViolationCounts()
        {
            ClassGroup cls = _state.Class;
            if (cls == null || cls.Classroom == null || cls.Students.Count == 0)
            {
                _violationCounts.Clear();
                _ruleAnalyses.Clear();
                _ruleInvalidReasons.Clear();
                _ruleScoredStates.Clear();
                _analysisCacheClass = null;
                _analysisCacheKey = 0;
                return;
            }
            // 搜索/筛选/折叠只改变列表显示，不改变座位与规则；用轻量键复用上次评估结果，
            // 避免规则很多时每次筛选刷新都重新评估全部规则。
            int key = BuildAnalysisCacheKey(cls);
            if (ReferenceEquals(_analysisCacheClass, cls) && _analysisCacheKey == key)
                return;
            _analysisCacheClass = cls;
            _analysisCacheKey = key;
            _violationCounts.Clear();
            _ruleAnalyses.Clear();
            _ruleInvalidReasons.Clear();
            _ruleScoredStates.Clear();
            try
            {
                RuleEngine engine = new(cls.Classroom, cls.Students, cls.Rules);
                engine.SetHistorySnapshots(_state.GetHistorySnapshotsForCurrentState());
                engine.BeginSolveSelectionCache();
                try
                {
                    foreach (RuleViolation violation in engine.CollectViolations())
                    {
                        if (violation == null || string.IsNullOrEmpty(violation.RuleId)) continue;
                        _violationCounts.TryGetValue(violation.RuleId, out int count);
                        _violationCounts[violation.RuleId] = count + 1;
                    }
                    foreach (SeatingRule rule in cls.Rules)
                    {
                        if (rule == null || !engine.IsStandaloneRule(rule)) continue;
                        // 与统计页/预检/诊断共用无效原因口径：无效规则不再显示成普通“未满足”，
                        // 自定义备注/未知/子规则全部停用的规则组显示“不参与评分”。
                        string invalidReason = engine.DescribeInvalidRule(rule);
                        if (invalidReason != null)
                        {
                            _ruleInvalidReasons[rule.Id] = invalidReason;
                            continue;
                        }
                        bool scored = engine.IsScoredRule(rule);
                        _ruleScoredStates[rule.Id] = scored;
                        if (!scored) continue;
                        // CollectViolations 刚完成同一布局的顶层评价，复用其结果与选择器匹配缓存，
                        // 避免规则多/班级大时规则页为每条规则再完整评价与重复扫描学生。
                        _ruleAnalyses[rule.Id] = engine.AnalyzeRuleUsingCache(rule);
                    }
                }
                finally
                {
                    engine.EndSolveSelectionCache();
                }
            }
            catch (Exception ex)
            {
                CrashLog.Note("RulesCollectViolationCounts", ex.ToString());
            }
        }

        private ClassGroup _analysisCacheClass;
        private int _analysisCacheKey;

        private int BuildAnalysisCacheKey(ClassGroup cls)
        {
            HashCode hash = new();
            hash.Add(_state.Revision);
            Classroom room = cls.Classroom;
            if (room != null)
            {
                hash.Add(room.Rows);
                hash.Add(room.Columns);
                hash.Add((int)room.Direction);
                hash.Add(room.HasDeskmates ? 1 : 0);
                for (int r = 0; r < room.Rows; r++)
                {
                    for (int c = 0; c < room.Columns; c++)
                    {
                        Seat seat = room.Seats[r, c];
                        if (seat == null) { hash.Add(-1); continue; }
                        hash.Add(seat.IsActive ? 1 : 0);
                        hash.Add(seat.Student?.Id ?? "", StringComparer.Ordinal);
                    }
                }
            }
            foreach (SeatingRule rule in cls.Rules)
            {
                if (rule == null) { hash.Add("null", StringComparer.Ordinal); continue; }
                hash.Add(rule.Id, StringComparer.Ordinal);
                hash.Add(rule.IsEnabled ? 1 : 0);
                hash.Add((int)rule.RuleType);
                hash.Add((int)rule.Priority);
                hash.Add((int)rule.Polarity);
                hash.Add((int)rule.StudentSelector);
                hash.Add(rule.StudentSelectorValue ?? "", StringComparer.Ordinal);
                hash.Add((int)rule.SeatRange);
                hash.Add(rule.SeatRangeValue ?? "", StringComparer.Ordinal);
                hash.Add(rule.Parameters == null ? 0 : rule.Parameters.Count);
                hash.Add(rule.StudentIds == null ? 0 : rule.StudentIds.Count);
                hash.Add(rule.ChildRuleIds == null ? 0 : rule.ChildRuleIds.Count);
            }
            List<SeatingSnapshot> history = _state.GetHistorySnapshotsForCurrentState();
            hash.Add(history == null ? 0 : history.Count);
            return hash.ToHashCode();
        }

        /// <summary>
        /// 按“父规则 → 子规则（可多级）”展开成扁平列表，用于缩进显示规则树。
        /// </summary>
        private List<object> BuildListEntries()
        {
            _flatRules.Clear();
            List<object> entries = [];
            if (_state.Class == null) return entries;

            List<SeatingRule> rules = _state.Class.Rules;
            List<RuleFolder> folders = _state.Class.RuleFolders ?? [];
            _state.Class.RuleFolders = folders;

            // 维护折叠状态：清理已删除的规则组；首次出现的规则组默认收起。
            HashSet<string> alive = [];
            foreach (SeatingRule r in rules)
                if (RuleTree.IsCompositeRule(r)) alive.Add(r.Id);
            _knownGroups.IntersectWith(alive);
            _collapsedGroups.IntersectWith(alive);
            foreach (string id in alive)
                if (_knownGroups.Add(id)) _collapsedGroups.Add(id);

            HashSet<string> folderIds = [];
            foreach (RuleFolder folder in folders)
            {
                if (folder == null || string.IsNullOrEmpty(folder.Id)) continue;
                folderIds.Add(folder.Id);
            }
            _knownFolders.IntersectWith(folderIds);
            _collapsedFolders.IntersectWith(folderIds);
            foreach (string id in folderIds)
                if (_knownFolders.Add(id)) _collapsedFolders.Add(id);

            HashSet<string> childIds = [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !RuleTree.IsCompositeRule(rule) || rule.ChildRuleIds == null) continue;
                foreach (string id in rule.ChildRuleIds) childIds.Add(id);
            }

            ComputeMatchedFolderCounts(rules, folders, childIds);

            HashSet<string> visitedRules = [];
            HashSet<string> visitedFolders = [];

            void AppendRule(SeatingRule rule)
            {
                int before = _flatRules.Count;
                AddRuleRecursive(rule, visitedRules);
                for (int i = before; i < _flatRules.Count; i++) entries.Add(_flatRules[i]);
            }

            void AddFolder(RuleFolder folder)
            {
                if (folder == null || !visitedFolders.Add(folder.Id)) return;
                entries.Add(folder);
                // 筛选时即使规则架处于折叠状态，也要展开包含命中规则的规则架，避免结果被折叠隐藏。
                if (_collapsedFolders.Contains(folder.Id)
                    && !(IsFiltering && FolderHasMatchingRule(folder, []))) return;

                List<RuleFolder> subFolders = folders.FindAll(f => f != null
                    && string.Equals(f.ParentId, folder.Id, StringComparison.Ordinal));
                subFolders.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
                foreach (RuleFolder sub in subFolders) AddFolder(sub);

                List<SeatingRule> folderRules = rules.FindAll(r => r != null && !childIds.Contains(r.Id)
                    && string.Equals(r.FolderId, folder.Id, StringComparison.Ordinal)
                    && (MatchesFilter(r) || HasVisibleDescendant(r)));
                SortSiblings(folderRules);
                foreach (SeatingRule rule in folderRules)
                {
                    if (!visitedRules.Contains(rule.Id)) AppendRule(rule);
                }
            }

            List<RuleFolder> rootFolders = folders.FindAll(f => f != null
                && (string.IsNullOrEmpty(f.ParentId) || !folderIds.Contains(f.ParentId)));
            rootFolders.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase));
            foreach (RuleFolder folder in rootFolders) AddFolder(folder);

            // 根目录规则：没有归属规则架、或规则架已不存在的规则。
            List<SeatingRule> roots = rules.FindAll(r => r != null && !childIds.Contains(r.Id)
                && (string.IsNullOrEmpty(r.FolderId) || !folderIds.Contains(r.FolderId))
                && (MatchesFilter(r) || HasVisibleDescendant(r)));
            SortSiblings(roots);
            foreach (SeatingRule root in roots)
            {
                if (!visitedRules.Contains(root.Id)) AppendRule(root);
            }

            // 数据异常（例如父子互相引用形成环）时上面的遍历可能漏掉规则，
            // 兜底把未访问到的规则补进列表，避免规则在界面上“隐身”。
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || visitedRules.Contains(rule.Id)) continue;
                // 有归属规则架的规则只在规则架展开时显示，不能在兜底阶段又漏回根目录。
                if (!string.IsNullOrEmpty(rule.FolderId) && folderIds.Contains(rule.FolderId)) continue;
                if (!MatchesFilter(rule) && !HasVisibleDescendant(rule)) continue;
                AppendRule(rule);
            }
            return entries;
        }

        /// <summary>规则架（含子规则架）内是否存在满足当前过滤条件的规则。</summary>
        private bool FolderHasMatchingRule(RuleFolder folder, HashSet<string> visited)
        {
            if (folder == null || _state.Class == null) return false;
            string folderId = folder.Id ?? "";
            if (folderId.Length == 0 || !visited.Add(folderId)) return false;

            List<SeatingRule> rules = _state.Class.Rules ?? [];
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || !string.Equals(rule.FolderId ?? "", folderId, StringComparison.Ordinal)) continue;
                if (MatchesFilter(rule) || HasVisibleDescendant(rule)) return true;
            }
            List<RuleFolder> folders = _state.Class.RuleFolders;
            if (folders != null)
            {
                foreach (RuleFolder sub in folders)
                {
                    if (sub == null || !string.Equals(sub.ParentId ?? "", folderId, StringComparison.Ordinal)) continue;
                    if (FolderHasMatchingRule(sub, visited)) return true;
                }
            }
            return false;
        }

        /// <summary>只有启用过滤时才需要为了命中项保留上下文、强制展开折叠组。</summary>
        private bool HasVisibleDescendant(SeatingRule rule)
        {
            if (!IsFiltering) return false;
            return HasMatchingDescendant(rule, []);
        }

        /// <summary>规则组内是否存在满足当前过滤条件的后代规则（用于过滤时保留上下文、强制展开）。</summary>
        private bool HasMatchingDescendant(SeatingRule rule, HashSet<string> visited)
        {
            if (rule == null || !RuleTree.IsCompositeRule(rule) || rule.ChildRuleIds == null || _state.Class == null)
                return false;
            foreach (string id in rule.ChildRuleIds)
            {
                SeatingRule child = RuleTree.Find(_state.Class.Rules, id);
                if (child == null) continue;
                if (MatchesFilter(child)) return true;
                if (!visited.Add(child.Id)) continue;
                if (HasMatchingDescendant(child, visited)) return true;
            }
            return false;
        }

        private void AddRuleRecursive(SeatingRule rule, HashSet<string> visited)
        {
            if (rule == null || !visited.Add(rule.Id)) return;
            _flatRules.Add(rule);
            if (!RuleTree.IsCompositeRule(rule) || rule.ChildRuleIds == null) return;
            // 父规则组处于折叠状态时通常不展开；但过滤时若组内有命中的子规则，仍需展开显示。
            if (_collapsedGroups.Contains(rule.Id) && !HasVisibleDescendant(rule)) return;

            List<SeatingRule> children = [];
            foreach (string id in rule.ChildRuleIds)
            {
                SeatingRule child = RuleTree.Find(_state.Class.Rules, id);
                if (child == null) continue;
                if (!MatchesFilter(child) && !HasVisibleDescendant(child)) continue;
                children.Add(child);
            }
            SortSiblings(children);
            foreach (SeatingRule child in children) AddRuleRecursive(child, visited);
        }

        private bool MatchesFilter(SeatingRule rule)
        {
            if (rule == null) return false;
            switch (CboFilter.SelectedIndex)
            {
                case 1: if (!rule.IsEnabled) return false; break;
                case 2: if (rule.IsEnabled) return false; break;
            }

            int typeIndex = CboTypeFilter.SelectedIndex;
            if (typeIndex == 1)
            {
                if (!RuleTree.IsCompositeRule(rule)) return false;
            }
            else if (typeIndex >= 2)
            {
                int categoryIndex = typeIndex - 2;
                if (categoryIndex < 0 || categoryIndex >= _typeFilterCategories.Count) return false;
                RuleTypeInfo info = RuleCatalog.Get(rule.RuleType);
                string category = info == null ? "" : info.Category;
                if (!string.Equals(category, _typeFilterCategories[categoryIndex],
                    StringComparison.CurrentCultureIgnoreCase))
                    return false;
            }

            return MatchesSearch(rule);
        }

        private bool MatchesSearch(SeatingRule rule)
        {
            string keyword = (TxtRuleSearch.Text ?? "").Trim();
            if (keyword.Length == 0) return true;
            if ((rule.Name ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            if ((rule.Description ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0) return true;
            RuleTypeInfo info = RuleCatalog.Get(rule.RuleType);
            if (info != null
                && ((info.Name ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0
                    || (info.Category ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0))
                return true;
            string sentence = SafeSentence(rule);
            return (sentence ?? "").IndexOf(keyword, StringComparison.CurrentCultureIgnoreCase) >= 0;
        }

        private bool IsFiltering
        {
            get
            {
                if (CboFilter.SelectedIndex > 0) return true;
                if (CboTypeFilter.SelectedIndex > 0) return true;
                return !string.IsNullOrWhiteSpace(TxtRuleSearch.Text);
            }
        }

        private string BuildRuleFilterSummary()
        {
            if (!IsFiltering) return "";
            List<string> parts = [];
            if (CboFilter.SelectedIndex == 1) parts.Add("仅启用");
            else if (CboFilter.SelectedIndex == 2) parts.Add("仅停用");
            string type = CboTypeFilter.SelectedItem as string;
            if (CboTypeFilter.SelectedIndex > 0 && !string.IsNullOrEmpty(type)) parts.Add(type);
            string keyword = (TxtRuleSearch.Text ?? "").Trim();
            if (keyword.Length > 0) parts.Add("搜索“" + keyword + "”");
            return "筛选：" + string.Join(" · ", parts);
        }

        /// <summary>只在同一层级内排序，父规则与子规则的关系保持不变。</summary>
        private void SortSiblings(List<SeatingRule> rules)
        {
            int mode = CboSortRules.SelectedIndex;
            if (mode <= 0 || rules.Count < 2) return;
            rules.Sort((SeatingRule a, SeatingRule b) =>
            {
                int result = mode == 1
                    ? PriorityRank(a.Priority).CompareTo(PriorityRank(b.Priority))
                    : string.Compare(RuleTree.DisplayName(a), RuleTree.DisplayName(b),
                        StringComparison.CurrentCulture);
                if (result == 0)
                    result = string.Compare(RuleTree.DisplayName(a), RuleTree.DisplayName(b),
                        StringComparison.CurrentCulture);
                return result;
            });
        }

        private static int PriorityRank(RulePriority priority)
        {
            return priority switch
            {
                RulePriority.Hard => 0,
                RulePriority.High => 1,
                RulePriority.Low => 3,
                _ => 2,
            };
        }

        private int IndexOfFlat(string ruleId)
        {
            // 列表中可能夹杂规则架行，不能用 _flatRules 的下标直接定位。
            for (int i = 0; i < ListRules.Items.Count; i++)
                if (ListRules.Items[i] is ListViewItem item && item.Tag is SeatingRule rule && rule.Id == ruleId)
                    return i;
            return -1;
        }

        private int IndexOfFolder(string folderId)
        {
            if (string.IsNullOrEmpty(folderId)) return -1;
            for (int i = 0; i < ListRules.Items.Count; i++)
                if (ListRules.Items[i] is ListViewItem item && item.Tag is RuleFolder folder && folder.Id == folderId)
                    return i;
            return -1;
        }

        private async void ListRules_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, "切换规则", SelectionChangedAsync);
        }

        private async Task SelectionChangedAsync()
        {
            if (_suppress) return;
            ClassGroup group = _state.Class;
            SeatingRule rule = GetSelectedRule();
            if (rule == null || group == null)
            {
                UpdateRuleActionButtons();
                return;
            }
            if (_editing != null && _editing.Id == rule.Id)
            {
                UpdateRuleActionButtons();
                return;
            }
            if (!await ConfirmDiscardEditorAsync())
            {
                if (!ReferenceEquals(_state.Class, group)) return;
                _suppress = true;
                ListRules.SelectedIndex = _editing == null ? -1 : IndexOfFlat(_editing.Id);
                _suppress = false;
                UpdateRuleActionButtons();
                return;
            }
            if (!ReferenceEquals(_state.Class, group))
            {
                // 班级在确认框显示期间已切换：列表和编辑器已由 OnClassChanged 刷新，不能再用旧选择覆盖。
                return;
            }
            SeatingRule liveRule = RuleTree.Find(group.Rules, rule.Id);
            if (liveRule == null)
            {
                RefreshRules();
                return;
            }
            LoadRuleToEditor(liveRule);
        }

        private void Filter_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized || _suppress) return;
            RefreshRules();
        }

        private ListViewItem BuildFolderItem(RuleFolder folder)
        {
            SeatPalette palette = Visuals.Palette(this);
            int depth = GetFolderDepth(folder);
            Grid grid = new() { ColumnSpacing = 6, Padding = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.Margin = new Thickness(Math.Min(depth, 6) * 18, 0, 0, 0);

            bool collapsed = _collapsedFolders.Contains(folder.Id);
            Button toggle = new()
            {
                Content = collapsed ? "\u25B8" : "\u25BE",
                FontSize = 10,
                Padding = new Thickness(0),
                MinWidth = 18,
                Height = 20,
                VerticalAlignment = VerticalAlignment.Center,
                Tag = folder
            };
            toggle.Click += ToggleFolder_Click;
            string toggleTip = collapsed ? "展开规则架" : "收起规则架";
            ToolTipService.SetToolTip(toggle, toggleTip);
            AutomationProperties.SetName(toggle, WorkflowText.FolderCollapseButtonName(collapsed));
            AutomationProperties.SetHelpText(toggle, toggleTip);
            grid.Children.Add(toggle);

            StackPanel title = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
            FontIcon icon = new()
            {
                Glyph = "\uE8B7",
                FontSize = 13,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Visuals.Brush(palette.SeatSubText)
            };
            title.Children.Add(icon);
            title.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(folder.Name) ? "未命名规则架" : folder.Name,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            });
            Grid.SetColumn(title, 1);
            grid.Children.Add(title);

            int ruleCount = CountRulesInFolder(folder.Id);
            int matchedCount = _folderMatched.TryGetValue(folder.Id ?? "", out int hit) ? hit : 0;
            TextBlock count = new()
            {
                Text = RuleShelfFeedback.FolderCountLabel(ruleCount, matchedCount, IsFiltering),
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Visuals.Brush(palette.SeatSubText)
            };
            ToolTipService.SetToolTip(count, RuleShelfFeedback.FolderCountTip(ruleCount, matchedCount, IsFiltering));
            Grid.SetColumn(count, 2);
            grid.Children.Add(count);

            ListViewItem item = new()
            {
                Content = grid,
                Tag = folder,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            ToolTipService.SetToolTip(item, "规则架只改变组织方式，不影响规则效果。右键、Shift+F10 或菜单键可重命名、删除或移动到其他规则架。");
            item.RightTapped += FolderItem_RightTapped;
            item.DoubleTapped += FolderItem_DoubleTapped;
            AutomationProperties.SetName(item, "规则架 " + folder.Name);
            AutomationProperties.SetHelpText(item, WorkflowText.FolderItemHelp);
            return item;
        }

        private int GetFolderDepth(RuleFolder folder)
        {
            List<RuleFolder> folders = _state.Class?.RuleFolders;
            if (folders == null || folder == null) return 0;
            int depth = 0;
            HashSet<string> seen = [];
            RuleFolder current = folder;
            while (current != null && !string.IsNullOrEmpty(current.ParentId)
                && seen.Add(current.Id) && depth < 12)
            {
                current = folders.Find(f => f.Id == current.ParentId);
                if (current != null) depth++;
            }
            return depth;
        }

        private int CountRulesInFolder(string folderId)
        {
            return CountRulesInFolder(folderId, []);
        }

        /// <summary>
        /// 统计每个规则架（含子规则架）在当前筛选下命中的条数：
        /// 折叠的规则架不在列表里展开，但条数仍按“架内命中”算，避免筛选后架上的数字与列表对不上。
        /// </summary>
        private void ComputeMatchedFolderCounts(List<SeatingRule> rules, List<RuleFolder> folders,
            HashSet<string> childIds)
        {
            _folderMatched.Clear();
            if (!IsFiltering || rules == null || folders == null) return;

            Dictionary<string, int> direct = new(StringComparer.Ordinal);
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || childIds != null && childIds.Contains(rule.Id)) continue;
                string folderId = rule.FolderId ?? "";
                if (folderId.Length == 0) continue;
                if (!MatchesFilter(rule) && !HasVisibleDescendant(rule)) continue;
                direct.TryGetValue(folderId, out int hit);
                direct[folderId] = hit + 1;
            }
            foreach (RuleFolder folder in folders)
            {
                if (folder == null || string.IsNullOrEmpty(folder.Id)) continue;
                _folderMatched[folder.Id] = SumMatchedInFolder(folder.Id, direct, folders, []);
            }
        }

        private static int SumMatchedInFolder(string folderId, Dictionary<string, int> direct,
            List<RuleFolder> folders, HashSet<string> visited)
        {
            if (!visited.Add(folderId)) return 0;
            int total = direct.TryGetValue(folderId, out int hit) ? hit : 0;
            foreach (RuleFolder child in folders)
            {
                if (child == null || string.IsNullOrEmpty(child.Id)) continue;
                if (!string.Equals(child.ParentId ?? "", folderId, StringComparison.Ordinal)) continue;
                total += SumMatchedInFolder(child.Id, direct, folders, visited);
            }
            return total;
        }

        private int CountRulesInFolder(string folderId, HashSet<string> visited)
        {
            if (string.IsNullOrEmpty(folderId) || !visited.Add(folderId)) return 0;
            List<RuleFolder> folders = _state.Class?.RuleFolders;
            List<SeatingRule> rules = _state.Class?.Rules;
            if (folders == null || rules == null) return 0;
            int count = rules.Count(r => r != null && string.Equals(r.FolderId, folderId, StringComparison.Ordinal));
            foreach (RuleFolder child in folders)
                if (child != null && !string.IsNullOrEmpty(child.Id)
                    && string.Equals(child.ParentId, folderId, StringComparison.Ordinal))
                    count += CountRulesInFolder(child.Id, visited);
            return count;
        }

        private ListViewItem BuildRuleItem(SeatingRule rule)
        {
            SeatPalette palette = Visuals.Palette(this);
            RuleTypeInfo info = RuleCatalog.Get(rule.RuleType);
            string category = info == null ? "" : info.Category;
            int depth = RuleTree.GetDepth(_state.Class.Rules, rule.Id);

            Grid grid = new() { ColumnSpacing = 8, Padding = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            RuleFolder parentFolder = string.IsNullOrEmpty(rule.FolderId) ? null
                : _state.Class.RuleFolders?.Find(f => f.Id == rule.FolderId);
            int folderDepth = parentFolder == null ? 0 : GetFolderDepth(parentFolder) + 1;
            int indent = Math.Min(depth + folderDepth, 8) * 18;
            grid.Margin = new Thickness(indent, 0, 0, 0);

            // ListView 会以无限宽度测量项内容，这里按列表实际宽度显式约束文字，保证窄栏下换行而不是被裁切。
            double listWidth = ListRules.ActualWidth > 0 ? ListRules.ActualWidth : 350;
            double textMax = Math.Max(120, listWidth - 73 - indent - (RuleTree.IsCompositeRule(rule) ? 26 : 0));

            CheckBox enabled = new()
            {
                IsChecked = rule.IsEnabled,
                VerticalAlignment = VerticalAlignment.Top,
                Tag = rule
            };
            enabled.Checked += Enabled_Changed;
            enabled.Unchecked += Enabled_Changed;
            string displayNameForA11y = RuleTree.DisplayName(rule);
            ToolTipService.SetToolTip(enabled, "启用 / 停用该规则");
            AutomationProperties.SetName(enabled, WorkflowText.RuleEnableCheckName(displayNameForA11y));
            AutomationProperties.SetHelpText(enabled, "勾选启用该规则，取消勾选停用该规则");

            StackPanel checks = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
            if (_multiSelectMode)
            {
                CheckBox pick = new()
                {
                    IsChecked = _multiChecked.Contains(rule.Id),
                    VerticalAlignment = VerticalAlignment.Top,
                    Tag = rule,
                    MinWidth = 0,
                    Padding = new Thickness(4, 0, 0, 0)
                };
                pick.Checked += MultiCheck_Changed;
                pick.Unchecked += MultiCheck_Changed;
                ToolTipService.SetToolTip(pick, "勾选后可批量启用、停用、移动或删除");
                AutomationProperties.SetName(pick, WorkflowText.RulePickCheckName(displayNameForA11y));
                AutomationProperties.SetHelpText(pick, "勾选后可批量启用、停用、移动或删除");
                _multiChecks[rule.Id] = pick;
                checks.Children.Add(pick);
            }
            checks.Children.Add(enabled);
            grid.Children.Add(checks);

            // 规则组折叠箭头：独立按钮，点击只切换折叠，不触发整行选中。
            bool collapsed = RuleTree.IsCompositeRule(rule) && _collapsedGroups.Contains(rule.Id);
            if (RuleTree.IsCompositeRule(rule))
            {
                Button toggle = new()
                {
                    Content = collapsed ? "\u25B8" : "\u25BE",
                    FontSize = 10,
                    Padding = new Thickness(0),
                    MinWidth = 18,
                    Height = 20,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(0, 2, 0, 0),
                    Tag = rule
                };
                toggle.Click += ToggleCollapse_Click;
                string collapseTip = collapsed ? "展开子规则" : "收起子规则";
                ToolTipService.SetToolTip(toggle, collapseTip);
                AutomationProperties.SetName(toggle, WorkflowText.RuleCollapseButtonName(collapsed));
                AutomationProperties.SetHelpText(toggle, collapseTip);
                Grid.SetColumn(toggle, 1);
                grid.Children.Add(toggle);
            }

            StackPanel panel = new() { Spacing = 2 };
            string sentenceText = SafeSentence(rule);
            string displayName = string.IsNullOrWhiteSpace(rule.Name) ? sentenceText : rule.Name.Trim();
            TextBlock sentence = new();
            string prefix = depth > 0 ? "└ " : "";
            sentence.Text = prefix + displayName;
            sentence.FontSize = 13;
            sentence.FontWeight = FontWeights.SemiBold;
            sentence.TextWrapping = TextWrapping.Wrap;
            sentence.MaxWidth = textMax;
            if (!rule.IsEnabled) sentence.Foreground = Visuals.Brush(palette.SeatSubText);
            panel.Children.Add(sentence);

            // 名称用于辨识规则，具体条件作为第二行说明，避免看列表时只能看到参数内容。
            if (!string.IsNullOrWhiteSpace(rule.Name) && sentenceText != displayName)
            {
                TextBlock detail = new()
                {
                    Text = sentenceText,
                    FontSize = 11.5,
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = textMax,
                    Foreground = Visuals.Brush(palette.SeatSubText)
                };
                panel.Children.Add(detail);
            }

            StringBuilder meta = new();
            meta.Append(RulePriorityText(rule.Priority)).Append(" · ");
            meta.Append(rule.Usage == RuleUsage.SubRuleOnly ? "仅子规则" : "独立");
            if (!rule.IsEnabled) meta.Append(" · 已停用（不参与评分）");
            if (!string.IsNullOrEmpty(category)) meta.Append(" · ").Append(category);
            if (RuleTree.IsCompositeRule(rule))
                meta.Append(" · ").Append(rule.ChildRuleIds == null ? 0 : rule.ChildRuleIds.Count).Append(" 条子规则");
            bool invalidStatus = _ruleInvalidReasons.TryGetValue(rule.Id, out string invalidStatusReason);
            List<SeatingRule> parents = RuleTree.GetParentGroups(_state.Class.Rules, rule.Id);
            bool activeParentChain = parents.Count > 0 && HasActiveParentChain(_state.Class.Rules, rule.Id, []);
            // 指定学生被删除后规则不再静默生效，这里显式标红提醒重新指定作用对象。
            if (rule.TypeUnknown)
            {
                sentence.Foreground = Visuals.Brush(palette.VisionAlert);
                meta.Append(" · 规则类型未知，本版本无法识别");
            }
            else if (invalidStatus)
            {
                sentence.Foreground = Visuals.Brush(palette.VisionAlert);
                meta.Append(" · 规则无效");
            }
            else if (rule.StudentSelector == StudentSelectorType.Individual
                && (rule.StudentIds == null || rule.StudentIds.Count == 0)
                && (parents.Count == 0 || activeParentChain))
            {
                sentence.Foreground = Visuals.Brush(palette.VisionAlert);
                meta.Append(" · 作用对象为空，规则无效");
            }
            if (parents.Count > 0)
            {
                meta.Append(" · 属于 ").Append(RuleTree.DisplayName(parents[0]));
                if (parents.Count > 1) meta.Append(" 等 ").Append(parents.Count).Append(" 组");
                if (rule.IsEnabled && !activeParentChain)
                    meta.Append(" · 所属规则组已停用（不参与评分）");
            }
            TextBlock metaText = new()
            {
                Text = meta.ToString(),
                FontSize = 11,
                Foreground = Visuals.Brush(palette.SeatSubText),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = textMax
            };
            panel.Children.Add(metaText);

            if (rule.IsEnabled)
            {
                string badgeText = null;
                string badgeTip = "基于当前座位表评估的结果，重新排座后会自动更新。";
                Color badgeColor = palette.VisionAlert;
                if (invalidStatus)
                {
                    badgeText = "⚠ 规则无效：" + invalidStatusReason;
                    badgeTip = "该规则在统计与排座中会按未满足处理；请按提示修复作用对象、子规则或规则类型。";
                    badgeColor = palette.VisionAlert;
                }
                else if (_ruleScoredStates.TryGetValue(rule.Id, out bool scoredState) && !scoredState)
                {
                    badgeText = "不参与评分";
                    badgeTip = "自定义备注、未知类型或子规则全部停用的规则组不计入硬/软约束。";
                    badgeColor = palette.SeatSubText;
                }
                else if (!RuleTree.IsCompositeRule(rule)
                    && _ruleAnalyses.TryGetValue(rule.Id, out RuleAnalysis analysis))
                {
                    if (analysis.IsGraded)
                    {
                        badgeText = "满足程度 " + analysis.SatisfactionPercentage.ToString("0.0", CultureInfo.InvariantCulture) + "%";
                        string metric = analysis.GetMetricText();
                        if (!string.IsNullOrEmpty(metric)) badgeText += " · " + metric;
                        badgeColor = analysis.IsSatisfied ? palette.StatOk : palette.VisionAlert;
                        if (!string.IsNullOrEmpty(analysis.Explanation)) badgeTip += "\n" + analysis.Explanation;
                    }
                    else if (!analysis.IsSatisfied)
                    {
                        int violationCount = _violationCounts.TryGetValue(rule.Id, out int count) ? count : 1;
                        badgeText = "⚠ 当前座位有 " + violationCount + " 处未满足";
                    }
                }

                if (!string.IsNullOrEmpty(badgeText))
                {
                    TextBlock badge = new()
                    {
                        Text = badgeText,
                        FontSize = 11,
                        TextWrapping = TextWrapping.Wrap,
                        MaxWidth = textMax,
                        Foreground = Visuals.Brush(badgeColor)
                    };
                    ToolTipService.SetToolTip(badge, badgeTip);
                    panel.Children.Add(badge);
                }
            }

            Grid.SetColumn(panel, RuleTree.IsCompositeRule(rule) ? 2 : 1);
            grid.Children.Add(panel);

            ListViewItem item = new()
            {
                Content = grid,
                Tag = rule,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            string tip = rule.Description;
            if (info != null)
            {
                tip = info.Help + "\n判定口径：" + RuleCatalog.GetCriteria(info)
                    + (string.IsNullOrEmpty(tip) ? "" : "\n\n" + tip);
            }
            ToolTipService.SetToolTip(item, tip);
            item.RightTapped += RuleItem_RightTapped;
            AutomationProperties.SetName(item, "规则 " + RuleTree.DisplayName(rule));
            AutomationProperties.SetHelpText(item, WorkflowText.RuleItemHelp);
            return item;
        }

        private string SafeSentence(SeatingRule rule)
        {
            if (rule == null) return "";
            try
            {
                return rule.GetSentence(_state.Class.Students);
            }
            catch
            {
                return RuleTree.DisplayName(rule);
            }
        }

        /// <summary>
        /// 子规则是否通过至少一条已启用的上级规则组链路挂在顶层；
        /// 仅用于列表提示，规则组/子规则全部停用时明确告知不参与评分。
        /// </summary>
        private static bool HasActiveParentChain(List<SeatingRule> rules, string ruleId, HashSet<string> visited)
        {
            if (rules == null || string.IsNullOrEmpty(ruleId) || visited == null || !visited.Add(ruleId))
                return false;
            List<SeatingRule> parents = RuleTree.GetParentGroups(rules, ruleId);
            foreach (SeatingRule parent in parents)
            {
                if (parent == null || !parent.IsEnabled) continue;
                List<SeatingRule> grandParents = RuleTree.GetParentGroups(rules, parent.Id);
                if (grandParents.Count == 0 || HasActiveParentChain(rules, parent.Id, visited)) return true;
            }
            return false;
        }

        private static string RulePriorityText(RulePriority priority)
        {
            return priority switch
            {
                RulePriority.Hard => "硬性",
                RulePriority.High => "高",
                RulePriority.Low => "低",
                _ => "中",
            };
        }

        private void Enabled_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            CheckBox box = sender as CheckBox;
            SeatingRule rule = box == null ? null : box.Tag as SeatingRule;
            if (rule == null) return;
            // 只读态先按规则页自己的说法拦截，并把复选框退回模型当前值，
            // 避免落到撤销层那句与规则页无关的“请稍候再修改文档”。
            if (BlockedByReadOnly())
            {
                _suppress = true;
                box.IsChecked = rule.IsEnabled;
                _suppress = false;
                return;
            }
            if (!_state.PushUndo(box.IsChecked == true ? ClassAction.EnableRule : ClassAction.DisableRule))
            {
                _suppress = true;
                box.IsChecked = rule.IsEnabled;
                _suppress = false;
                return;
            }
            rule.IsEnabled = box.IsChecked == true;
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            _state.RaiseStatus((rule.IsEnabled ? "已启用规则：" : "已停用规则：") + RuleTree.DisplayName(rule));
            // 在复选框事件结束后再重建列表，避免在事件处理过程中移除自身
            DispatcherQueue.TryEnqueue(RefreshRules);
        }

        private void ToggleCollapse_Click(object sender, RoutedEventArgs e)
        {
            Button btn = sender as Button;
            SeatingRule rule = btn == null ? null : btn.Tag as SeatingRule;
            if (rule == null) return;
            if (_collapsedGroups.Contains(rule.Id)) _collapsedGroups.Remove(rule.Id);
            else _collapsedGroups.Add(rule.Id);
            RefreshRules();
        }

        private int IndexOfRule(SeatingRule rule)
        {
            if (rule == null || _state.Class == null) return -1;
            return _state.Class.Rules.IndexOf(rule);
        }

        private void SelectRuleInList(SeatingRule rule)
        {
            if (rule == null) return;
            int index = _flatRules.IndexOf(rule);
            if (index < 0) index = IndexOfFlat(rule.Id);
            _suppress = true;
            ListRules.SelectedIndex = index;
            _suppress = false;
            UpdateRuleActionButtons();
        }

        /// <summary>列表重建/选中变化后把焦点放回当前规则项，避免键盘操作焦点丢失。</summary>
        private void QueueFocusRuleList(bool focusNewButtonWhenEmpty = false)
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                int index = ListRules.SelectedIndex;
                if (index < 0 && _editing != null) index = IndexOfFlat(_editing.Id);
                if (index >= 0 && index < ListRules.Items.Count
                    && ListRules.ContainerFromIndex(index) is ListViewItem container)
                {
                    container.Focus(FocusState.Programmatic);
                    return;
                }
                if (ListRules.Items.Count > 0)
                {
                    ListRules.Focus(FocusState.Programmatic);
                }
                else if (focusNewButtonWhenEmpty)
                {
                    BtnNewRule.Focus(FocusState.Programmatic);
                }
            });
        }

        /// <summary>新建/取消编辑后回到编辑器并聚焦动作选择，方便键盘继续操作。</summary>
        private void QueueFocusEditorType()
        {
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
            {
                EditorScroll?.ChangeView(null, 0, null, true);
                CboRuleType?.Focus(FocusState.Programmatic);
            });
        }

        #endregion

        #region 编辑器：加载 / 重建

        private void BeginNewRule(RuleType? defaultType = null)
        {
            _editing = null;
            _typeSelectionChanged = false;
            LblEditorState.Text = "正在新增规则";

            _suppress = true;
            ListRules.SelectedIndex = -1;
            SelectRuleType(defaultType ?? DefaultTypeForSelectedCategory());
            CboUsage.SelectedIndex = 0;
            CboPriority.SelectedIndex = 2;
            TxtName.Text = "";
            TxtDescription.Text = "";
            RdoPositive.IsChecked = true;
            CboSelector.SelectedIndex = 0;
            CboSeatRangeType.SelectedIndex = (int)SeatRangeType.FrontRows;
            TxtSeatRangeValue.Text = "";
            // 重建过程会程序化地修改控件（选中项、默认值等），必须仍在抑制范围内，
            // 否则会把“打开新增表单”误判成用户编辑，随后弹出“放弃修改”。
            RebuildForCurrentType(null);
            _suppress = false;

            UpdateHierarchyInfo();
            ResetEditorDirty();
            UpdateRuleActionButtons();
        }

        /// <summary>新增规则时沿用当前分类，避免每次都跳回默认分类。</summary>
        private RuleType DefaultTypeForSelectedCategory()
        {
            int index = CboRuleCategory == null ? 0 : CboRuleCategory.SelectedIndex;
            List<RuleTypeInfo> infos = index > 0 && index - 1 < _ruleCategories.Count
                ? RuleCatalog.ByCategory(_ruleCategories[index - 1])
                : RuleCatalog.ByCategory(null);
            if (infos.Count > 0) return infos[0].Type;
            return RuleType.CompositeAnd;
        }

        private async void BtnNewGroup_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, "新建规则组", async () =>
            {
                ClassGroup group = _state.Class;
                if (group == null) return;
                if (!await ConfirmDiscardEditorAsync()) return;
                if (!ReferenceEquals(_state.Class, group)) return;
                BeginNewRule(RuleType.CompositeAnd);
                LblEditorState.Text = "正在新增规则组";
                QueueFocusEditorType();
            });
        }

        private void LoadRuleToEditor(SeatingRule rule)
        {
            if (rule == null) return;
            rule.NormalizeLegacyParameters();
            _editing = rule;
            _typeSelectionChanged = false;
            LblEditorState.Text = "正在编辑：" + RuleTree.DisplayName(rule);

            // 反向专用类型（如 NotInSeatRange）在编辑器里显示为“正向动作 + 禁止出现”。
            // 正反向映射只由 SeatingRule 提供，避免编辑器自己判断时把正向动作也误判成反向别名。
            RuleType editorType = rule.GetDisplayType();
            bool negative = rule.IsNegativeDirection;

            bool referenced = _state.Class != null
                && RuleTree.GetParentGroups(_state.Class.Rules, rule.Id).Count > 0;

            _suppress = true;
            SelectRuleType(editorType);
            CboUsage.SelectedIndex = (rule.Usage == RuleUsage.SubRuleOnly || referenced) ? 1 : 0;
            CboPriority.SelectedIndex = (int)rule.Priority;
            TxtName.Text = rule.Name ?? "";
            TxtDescription.Text = rule.Description ?? "";
            if (negative) RdoNegative.IsChecked = true;
            else RdoPositive.IsChecked = true;
            CboSeatRangeType.SelectedIndex = (int)rule.SeatRange;
            TxtSeatRangeValue.Text = rule.SeatRangeValue ?? "";
            // 同上：加载规则时的重建也必须处于抑制状态，避免一打开规则就显示“有未保存的修改”。
            RebuildForCurrentType(rule);
            _suppress = false;

            UpdateHierarchyInfo();
            ResetEditorDirty();
            UpdateRuleActionButtons();
        }

        private void RebuildForCurrentType(SeatingRule seed, List<string> preservedChildIds = null)
        {
            RuleTypeInfo info = CurrentTypeInfo();
            if (info == null) return;

            bool composite = RuleTree.IsCompositeType(info.Type);
            bool hasStudents = !composite
                && (info.Subject == RuleSubjectKind.StudentSet || info.Subject == RuleSubjectKind.StudentPair);

            TargetFieldsHost.Visibility = hasStudents ? Visibility.Visible : Visibility.Collapsed;
            LblTargetHint.Visibility = hasStudents ? Visibility.Collapsed : Visibility.Visible;
            if (composite)
                LblTargetHint.Text = "规则组没有作用对象：它的效果完全由下面的子规则组合而成。";
            else if (info.Subject == RuleSubjectKind.SeatRange)
                LblTargetHint.Text = "这条规则按下方座位区域判定，不单独选择作用学生。";
            else if (info.Subject == RuleSubjectKind.None)
                LblTargetHint.Text = "这条规则只记录说明，不参与自动评分。";

            // 方向
            PolarityHost.Visibility = info.SupportsPolarity && !composite ? Visibility.Visible : Visibility.Collapsed;
            if (!info.SupportsPolarity || composite)
            {
                bool wasSuppress = _suppress;
                _suppress = true;
                RdoPositive.IsChecked = true;
                _suppress = wasSuppress;
            }
            LblPolarityHint.Text = info.SupportsPolarity && !composite
                ? "「必须满足」= 条件成立才达标；「禁止出现」= 条件不得成立。"
                : "";

            // 参数
            bool hasParams = !composite && info.Params.Count > 0;
            bool isPairRule = !composite && info.Subject == RuleSubjectKind.StudentPair;
            ChkPairAll.Visibility = isPairRule ? Visibility.Visible : Visibility.Collapsed;
            if (isPairRule)
            {
                bool wasSuppress = _suppress;
                _suppress = true;
                ChkPairAll.IsChecked = seed != null ? seed.PairAllRequired : true;
                _suppress = wasSuppress;
            }
            ParamsSection.Visibility = hasParams || isPairRule ? Visibility.Visible : Visibility.Collapsed;
            if (hasParams) RebuildParams(info, seed);

            // 子规则
            SecComposite.Visibility = composite ? Visibility.Visible : Visibility.Collapsed;
            if (composite) RebuildChildList(seed != null ? seed.ChildRuleIds : preservedChildIds);

            if (hasStudents)
            {
                string seedSelectorValue = seed?.StudentSelectorValue;
                List<string> seedIds = seed?.StudentIds;
                // 切换动作类型时作用对象也回到该类型的安全默认，避免把上一个分类的
                // “手动指定学生”等选择器带进新规则（座位范围值已在上层一并清空）。
                int desired = seed != null ? _selectorTypes.IndexOf(seed.StudentSelector) : 0;
                // 两人关系规则默认选择“手动指定学生”，避免误对全班两两生效；
                // 自定义条件规则默认使用“自定义条件”选择器，填写条件后才会真正参与评分。
                if (seed == null && info.Subject == RuleSubjectKind.StudentPair)
                    desired = _selectorTypes.IndexOf(StudentSelectorType.Individual);
                if (seed == null && info.Type == RuleType.Custom)
                    desired = _selectorTypes.IndexOf(StudentSelectorType.ByCustom);
                if (desired < 0) desired = 0;

                bool wasSuppress = _suppress;
                _suppress = true;
                CboSelector.SelectedIndex = desired;
                _suppress = wasSuppress;
                RebuildSelectorValue(seedSelectorValue, seedIds);
            }
            else
            {
                SelectorValueHost.Children.Clear();
                _selectorValueGetter = null;
            }

            LblTypeHelp.Text = info.Help + "\n判定口径：" + RuleCatalog.GetCriteria(info);
            UpdateSeatRangeVisibility();
            RebuildSubPresets(info);
            UpdateChainPreview();
        }

        private void RebuildSubPresets(RuleTypeInfo info)
        {
            SubPresetButtons.Children.Clear();
            List<RuleSubPreset> presets = info == null || RuleTree.IsCompositeType(info.Type)
                ? [] : RuleSubPresetCatalog.ForType(info.Type);
            SubPresetHost.Visibility = presets.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (presets.Count == 0)
            {
                LblSubPresetHint.Text = "";
                return;
            }
            LblSubPresetHint.Text = "子预设是通用动作下的常用特例；点击仅填入动作与参数，再点“应用”才会写入规则。";
            foreach (RuleSubPreset preset in presets)
            {
                RuleSubPreset captured = preset;
                Button button = new()
                {
                    Content = preset.Name,
                    Tag = preset.Id
                };
                if (!string.IsNullOrEmpty(preset.Description))
                    ToolTipService.SetToolTip(button, preset.Description);
                AutomationProperties.SetName(button, "应用子预设：" + preset.Name);
                button.Click += (_, _) => ApplySubPreset(captured);
                SubPresetButtons.Children.Add(button);
            }
        }

        private void ApplySubPreset(RuleSubPreset preset)
        {
            if (preset == null || _suppress) return;
            RuleTypeInfo info = CurrentTypeInfo();
            if (info == null || info.Type != preset.ParentType) return;
            SeatingRule draft = BuildDraft();
            if (draft == null) return;

            string previousName = (TxtName.Text ?? "").Trim();
            bool usePresetName = _editing == null || previousName.Length == 0
                || previousName == info.Name;
            bool typeChanged = preset.TargetType != info.Type;
            preset.Apply(draft);
            draft.NormalizeLegacyParameters();

            bool wasSuppress = _suppress;
            _suppress = true;
            try
            {
                if (typeChanged) _typeSelectionChanged = true;
                SelectRuleType(preset.TargetType);
                if (draft.Polarity == RulePolarity.Negative) RdoNegative.IsChecked = true;
                else RdoPositive.IsChecked = true;
                CboSeatRangeType.SelectedIndex = (int)draft.SeatRange;
                TxtSeatRangeValue.Text = draft.SeatRangeValue ?? "";
                if (usePresetName) TxtName.Text = preset.Name;
                RebuildForCurrentType(draft);
            }
            finally
            {
                _suppress = wasSuppress;
            }
            MarkEditorDirty();
            _state.RaiseStatus("已填入子预设：" + preset.Name + "（点击应用后生效）");
        }

        private void RebuildParams(RuleTypeInfo info, SeatingRule seed)
        {
            ParamsHost.Children.Clear();
            _paramGetters.Clear();

            foreach (RuleParamSpec spec in info.Params)
            {
                string value = spec.DefaultValue;
                bool hasStoredValue = false;
                if (seed != null && seed.HasParam(spec.Key))
                {
                    value = seed.GetParamString(spec.Key, spec.DefaultValue);
                    hasStoredValue = true;
                }

                Grid row = new() { ColumnSpacing = 8 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(120) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                row.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                TextBlock label = new()
                {
                    Text = string.IsNullOrEmpty(spec.Unit) ? spec.Label : spec.Label + "（" + spec.Unit + "）",
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap
                };
                if (!string.IsNullOrEmpty(spec.Help)) ToolTipService.SetToolTip(label, spec.Help);
                row.Children.Add(label);

                FrameworkElement input;
                string paramHintOverride = null;
                if (spec.Type == ParamValueType.Int || spec.Type == ParamValueType.Double)
                {
                    double number = double.NaN;
                    if (double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out double parsed)
                        && double.IsFinite(parsed))
                        number = parsed;
                    else if (double.TryParse(value, out double parsedCurrent) && double.IsFinite(parsedCurrent))
                        number = parsedCurrent;
                    // 旧文件里的越界数值先按原值显示，再交给保存前的参数校验提示修正；
                    // 直接用目录范围约束控件会让越界值在打开规则时被静默改写。
                    RuleEditorFieldPolicy.NumberBounds(spec.Min, spec.Max, number,
                        out double minValue, out double maxValue, out bool outOfRange);
                    NumberBox box = new()
                    {
                        Minimum = minValue,
                        Maximum = maxValue,
                        SmallChange = spec.Step <= 0 ? 1 : spec.Step,
                        SpinButtonPlacementMode = NumberBoxSpinButtonPlacementMode.Compact,
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    box.Value = number;
                    _paramGetters[spec.Key] = () =>
                    {
                        double v = box.Value;
                        // 清空或非法输入不再静默回退默认值；交给保存前参数校验提示用户修正。
                        if (double.IsNaN(v) || double.IsInfinity(v)) return "";
                        if (spec.Type == ParamValueType.Int)
                            return v.ToString("R", CultureInfo.InvariantCulture);
                        return v.ToString("0.###", CultureInfo.InvariantCulture);
                    };
                    input = box;
                    if (outOfRange)
                        paramHintOverride = RuleEditorFieldPolicy.NumberOutOfRangeHint(
                            true, number, spec.Min, spec.Max);
                }
                else if (spec.Type == ParamValueType.Bool)
                {
                    bool parsedBool = bool.TryParse(value, out bool b);
                    bool fallbackBool = !parsedBool && bool.TryParse(spec.DefaultValue, out bool d) && d;
                    ToggleSwitch toggle = new()
                    {
                        OnContent = "是",
                        OffContent = "否",
                        VerticalAlignment = VerticalAlignment.Center,
                        // 无法识别的旧取值回落到目录默认值，而不是写死“是”；开关无法表达“未选择”，
                        // 因此必须说明按默认值显示，避免用户以为看到的仍是文件里的原值。
                        IsOn = parsedBool ? b : fallbackBool
                    };
                    _paramGetters[spec.Key] = () => { return toggle.IsOn ? "True" : "False"; };
                    input = toggle;
                    if (hasStoredValue && !parsedBool)
                    {
                        paramHintOverride = "当前取值“" + (value ?? "") + "”不是可识别的是/否，"
                            + "界面已按目录默认显示为“" + (fallbackBool ? "是" : "否") + "”，请在保存前确认。";
                    }
                }
                else if (spec.Type == ParamValueType.Enum && spec.Options != null)
                {
                    // 目录里没有的旧取值补进下拉末尾：直接落到第一个选项会在保存时静默改掉规则语义。
                    List<string> options = RuleEditorFieldPolicy.EnumOptions(spec.Options, value);
                    ComboBox combo = new()
                    {
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    foreach (string option in options) combo.Items.Add(option);
                    bool emptyEnum = hasStoredValue && string.IsNullOrWhiteSpace(value);
                    // 文件里该参数是空值时不预选：落到第一个选项会让“不能为空”的校验永远不触发。
                    combo.SelectedIndex = emptyEnum
                        ? -1
                        : Math.Max(0, RuleEditorFieldPolicy.IndexOfEnumOption(options, value));
                    _paramGetters[spec.Key] = () =>
                    {
                        return combo.SelectedItem == null ? value : combo.SelectedItem.ToString();
                    };
                    input = combo;
                    if (emptyEnum)
                    {
                        paramHintOverride = "该参数在文件里是空值，未选择任何可选值，"
                            + "请选择其一后再保存（可选值：" + string.Join(" / ", spec.Options) + "）。";
                    }
                    else if (options.Count > (spec.Options?.Length ?? 0))
                    {
                        string stale = value == null ? "" : value.Trim();
                        paramHintOverride = "当前取值“" + stale + "”不在该参数的可选值里，保存前请改选："
                            + string.Join(" / ", spec.Options) + "。";
                    }
                }
                else
                {
                    TextBox box = new()
                    {
                        Text = value ?? "",
                        HorizontalAlignment = HorizontalAlignment.Stretch
                    };
                    _paramGetters[spec.Key] = () => { return box.Text ?? ""; };
                    input = box;
                }

                Grid.SetColumn(input, 1);
                input.Width = 200;
                input.HorizontalAlignment = HorizontalAlignment.Left;
                row.Children.Add(input);
                WatchEditorInput(input);

                string hintText = string.IsNullOrEmpty(paramHintOverride)
                    ? spec.Help
                    : (string.IsNullOrEmpty(spec.Help) ? paramHintOverride : paramHintOverride + "\n" + spec.Help);
                if (!string.IsNullOrEmpty(hintText))
                {
                    TextBlock hint = new()
                    {
                        Text = hintText,
                        FontSize = 11,
                        Foreground = Visuals.Brush(string.IsNullOrEmpty(paramHintOverride)
                            ? Visuals.Palette(this).SeatSubText
                            : Visuals.Palette(this).VisionAlert),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    };
                    Grid.SetColumn(hint, 1);
                    Grid.SetRow(hint, 1);
                    row.Children.Add(hint);
                }

                ParamsHost.Children.Add(row);
            }
        }

        private void WatchEditorInput(FrameworkElement input)
        {
            TextBox textBox = input as TextBox;
            if (textBox != null) { textBox.TextChanged += (_, _) => { MarkEditorDirty(); }; return; }
            NumberBox numberBox = input as NumberBox;
            if (numberBox != null) { numberBox.ValueChanged += (_, _) => { MarkEditorDirty(); }; return; }
            ToggleSwitch toggle = input as ToggleSwitch;
            if (toggle != null) { toggle.Toggled += (_, _) => { MarkEditorDirty(); }; return; }
            ComboBox combo = input as ComboBox;
            combo?.SelectionChanged += (_, _) => { MarkEditorDirty(); };
        }

        private void RebuildSelectorValue(string seedValue, List<string> seedIds)
        {
            SelectorValueHost.Children.Clear();
            _studentChecks.Clear();
            _selectorValueGetter = null;

            if (CboSelector.SelectedIndex < 0) return;
            StudentSelectorType type = _selectorTypes[CboSelector.SelectedIndex];

            if (type == StudentSelectorType.All || type == StudentSelectorType.ByNotLeader)
            {
                if (type == StudentSelectorType.All && CurrentTypeInfo() != null
                    && CurrentTypeInfo().Subject == RuleSubjectKind.StudentPair)
                    AddSmallHint("作用于班级里的所有学生。两人关系规则会按完整名单两两判定，人数较多时计算量会明显增加，建议允许时手动指定。");
                else
                    AddSmallHint(type == StudentSelectorType.All ? "作用于班级里的所有学生。" : "作用于所有非班干部学生。");
                // 旧文件里“所有学生 + 显式名单”的写法仍在评价层生效，界面上必须说明，
                // 否则用户以为名单仍然可编辑、或以为保存后名单会保留。
                if (type == StudentSelectorType.All
                    && RuleEditorFieldPolicy.KeepsLegacyRoster(_editing, StudentSelectorType.All))
                {
                    string legacy = RuleEditorFieldPolicy.LegacyRosterHint(_editing.StudentIds.Count);
                    if (!string.IsNullOrEmpty(legacy)) AddSmallHint(legacy);
                }
                _selectorValueGetter = () => { return ""; };
                return;
            }

            if (type == StudentSelectorType.Individual || type == StudentSelectorType.AllExcept)
            {
                bool exclude = type == StudentSelectorType.AllExcept;
                AddSmallHint(exclude
                    ? "勾选需要排除的学生，其余学生全部参与本规则（适合“全班除个别学生外”的要求）。"
                    : "勾选需要参与这条规则的学生（可多选；两人关系规则请至少勾选 2 人）。");
                string rosterHint = RuleEditorFieldPolicy.RosterEmptyHint(_state.Class, exclude);
                if (!string.IsNullOrEmpty(rosterHint))
                {
                    // 没有名单可列时不再生成空白列表，也避免在没有班级的情况下取用学生表。
                    AddSmallHint(rosterHint);
                    _selectorValueGetter = () => { return ""; };
                    return;
                }
                ListView list = new()
                {
                    Height = 150,
                    SelectionMode = ListViewSelectionMode.None,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(6)
                };
                foreach (Student student in _state.Class.Students)
                {
                    List<string> details = [];
                    if (student.HasGender) details.Add(Visuals.GenderText(student.Gender));
                    if (student.HasVision) details.Add("视力 " + student.VisionText);
                    string label = details.Count > 0
                        ? student.Name + "（" + string.Join(" · ", details) + "）"
                        : student.Name;
                    CheckBox check = new()
                    {
                        Content = label,
                        IsChecked = seedIds != null && seedIds.Contains(student.Id)
                    };
                    check.Checked += (_, _) => { MarkEditorDirty(); };
                    check.Unchecked += (_, _) => { MarkEditorDirty(); };
                    list.Items.Add(check);
                    _studentChecks[student.Id] = check;
                }
                SelectorValueHost.Children.Add(list);
                _selectorValueGetter = () => { return ""; };
                return;
            }

            if (type == StudentSelectorType.ByGender)
            {
                // 旧文件里无法识别的性别取值补进下拉末尾，让用户看见原值，
                // 而不是静默落到第一个选项（男）。
                List<string> genderOptions = RuleEditorFieldPolicy.GenderOptions(seedValue);
                ComboBox combo = MakeValueCombo("性别", genderOptions.ToArray());
                combo.SelectedIndex = Math.Max(0, RuleEditorFieldPolicy.IndexOfGenderOption(genderOptions, seedValue));
                SelectorValueHost.Children.Add(combo);
                string staleGender = genderOptions.Count > 3 ? genderOptions[3] : "";
                _selectorValueGetter = () =>
                {
                    int picked = combo.SelectedIndex;
                    if (picked == 1) return "Female";
                    if (picked == 2) return "Other";
                    if (picked >= 3 && !string.IsNullOrEmpty(staleGender)) return staleGender;
                    return "Male";
                };
                if (!string.IsNullOrEmpty(staleGender))
                    AddSmallHint("当前取值“" + staleGender + "”不是可识别的性别，保存前请改选男/女/其他。");
                return;
            }

            if (type == StudentSelectorType.ByGroup)
            {
                List<string> groups = RuleSelectorOptions.BuildGroupOptions(
                    _state.Class?.Students, seedValue);
                ComboBox combo = MakeValueCombo("小组", groups.ToArray());
                combo.SelectedIndex = RuleSelectorOptions.IndexOfGroup(groups, seedValue);
                SelectorValueHost.Children.Add(combo);
                string groupHint = RuleEditorFieldPolicy.GroupOptionsHint(_state.Class, groups);
                if (!string.IsNullOrEmpty(groupHint)) AddSmallHint(groupHint);
                _selectorValueGetter = () =>
                {
                    return combo.SelectedItem == null ? "" : combo.SelectedItem.ToString();
                };
                return;
            }

            if (type == StudentSelectorType.ByLeader)
            {
                ComboBox combo = MakeValueCombo("身份", new[] { "班干部", "非班干部" });
                combo.SelectedIndex = (!string.IsNullOrEmpty(seedValue)
                    && (seedValue == "False" || seedValue == "否" || seedValue == "非班干部")) ? 1 : 0;
                SelectorValueHost.Children.Add(combo);
                _selectorValueGetter = () => { return combo.SelectedIndex == 1 ? "False" : "True"; };
                return;
            }

            if (type == StudentSelectorType.ByVisionRange)
            {
                AddSmallHint("视力使用绝对数值（标准对数视力）：5.0 正常，4.9 轻度，4.6 中度，4.3 以下重度。");
                TextBox box = MakeValueBox("视力范围（如 4.6-4.9）", string.IsNullOrEmpty(seedValue) ? "4.6-4.9" : seedValue);
                _selectorValueGetter = () => { return box.Text ?? ""; };
                return;
            }

            if (type == StudentSelectorType.ByHeightRange)
            {
                TextBox box = MakeValueBox("身高范围（厘米，如 150-175）", string.IsNullOrEmpty(seedValue) ? "150-175" : seedValue);
                _selectorValueGetter = () => { return box.Text ?? ""; };
                return;
            }

            if (type == StudentSelectorType.ByGradeRange)
            {
                TextBox box = MakeValueBox("成绩范围（如 60-100）", string.IsNullOrEmpty(seedValue) ? "60-100" : seedValue);
                _selectorValueGetter = () => { return box.Text ?? ""; };
                return;
            }

            if (type == StudentSelectorType.ByArea)
            {
                AddSmallHint("按学生排座后的所在排筛选，与下方“座位范围”互不影响。");
                TextBox box = MakeValueBox("区域（排，如 前2排 / 后2排 / 第2-4排）",
                    string.IsNullOrEmpty(seedValue) ? "前2排" : seedValue);
                _selectorValueGetter = () => { return box.Text ?? ""; };
                return;
            }

            // ByCustom
            AddSmallHint(RuleCatalog.SelectorValueHint(StudentSelectorType.ByCustom)
                + " 可用属性：姓名/名字、学号、性别、小组、班干部、成绩、身高、视力、视力文本、备注及自定义属性。");
            TextBox custom = new()
            {
                Header = "自定义条件",
                PlaceholderText = "如 Grade >= 80 && Group ~ ^第[一二三]组$",
                Text = seedValue ?? "",
                AcceptsReturn = true,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 480,
                MinHeight = 64
            };
            WatchEditorInput(custom);
            SelectorValueHost.Children.Add(custom);

            TextBlock validation = new()
            {
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            };
            SelectorValueHost.Children.Add(validation);

            EventHandler validate = (_, _) =>
            {
                string text = custom.Text == null ? "" : custom.Text.Trim();
                if (text.Length == 0)
                {
                    validation.Text = "尚未填写条件：保存后此规则只作备注，不参与评分。";
                    validation.Foreground = Visuals.Brush(Visuals.Palette(this).SeatSubText);
                }
                else if (StudentCondition.TryParse(text, out StudentCondition condition, out string error))
                {
                    validation.Text = "✓ 条件语法有效";
                    validation.Foreground = Visuals.Brush(Visuals.Palette(this).StatOk);
                }
                else
                {
                    validation.Text = "✕ " + error;
                    validation.Foreground = Visuals.Brush(Visuals.Palette(this).VisionAlert);
                }
            };
            custom.TextChanged += (_, _) => { validate(custom, EventArgs.Empty); };

            Button example = new()
            {
                Content = "填入示例",
                Style = Application.Current.Resources["QuietButtonStyle"] as Style
            };
            example.Click += (_, _) => { custom.Text = "Grade >= 80 && Group ~ ^第[一二三]组$"; };
            SelectorValueHost.Children.Add(example);

            validate(custom, EventArgs.Empty);
            _selectorValueGetter = () => { return custom.Text ?? ""; };
        }

        private void AddSmallHint(string text)
        {
            TextBlock hint = new()
            {
                Text = text,
                FontSize = 11,
                Foreground = Visuals.Brush(Visuals.Palette(this).SeatSubText),
                TextWrapping = TextWrapping.Wrap
            };
            SelectorValueHost.Children.Add(hint);
        }

        private ComboBox MakeValueCombo(string header, string[] options)
        {
            ComboBox combo = new()
            {
                Header = header,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MinWidth = 220
            };
            foreach (string option in options) combo.Items.Add(option);
            combo.SelectedIndex = 0;
            WatchEditorInput(combo);
            return combo;
        }

        private TextBox MakeValueBox(string header, string text)
        {
            TextBox box = new()
            {
                Header = header,
                Text = text,
                MaxWidth = 320
            };
            WatchEditorInput(box);
            SelectorValueHost.Children.Add(box);
            return box;
        }

        private void CboSelector_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized || _suppress) return;
            RebuildSelectorValue(null, null);
            UpdateSeatRangeVisibility();
        }

        private void CboSeatRangeType_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized || _suppress) return;
            // 不同范围类型的取值格式不同（如单座需要“排,列”），切换后旧值往往失效；
            // 这里按新类型自己的校验口径判断：仍能接受当前文本就保留（如前N排↔后N排的“2”），
            // 否则才回到该类型的示例默认值，避免把用户已填的范围大小悄悄改掉。
            SeatRangeType type = (SeatRangeType)Math.Max(0, CboSeatRangeType.SelectedIndex);
            string current = TxtSeatRangeValue.Text ?? "";
            bool keep = RuleEditorFieldPolicy.KeepsSeatRangeValue(type, current,
                _state.Class?.Classroom?.Rows ?? 0, _state.Class?.Classroom?.Columns ?? 0);
            TxtSeatRangeValue.Text = keep ? current : DefaultSeatRangeValue();
            UpdateSeatPickerButton();
            UpdateSeatRangeHint();
        }

        private void UpdateSeatRangeVisibility()
        {
            RuleTypeInfo info = CurrentTypeInfo();
            if (info == null) return;
            if (RuleTree.IsCompositeType(info.Type))
            {
                SeatRangeHost.Visibility = Visibility.Collapsed;
                return;
            }
            bool needed = NeedsSeatRange(info.Type) || info.Subject == RuleSubjectKind.SeatRange;
            SeatRangeHost.Visibility = needed ? Visibility.Visible : Visibility.Collapsed;
            if (needed)
            {
                if (CboSeatRangeType.SelectedIndex < 0) CboSeatRangeType.SelectedIndex = (int)SeatRangeType.FrontRows;
                if (string.IsNullOrWhiteSpace(TxtSeatRangeValue.Text)) TxtSeatRangeValue.Text = DefaultSeatRangeValue();
                UpdateSeatPickerButton();
                UpdateSeatRangeHint();
            }
        }

        private static bool SupportsSeatPicker(SeatRangeType type)
        {
            return type == SeatRangeType.SingleSeat || type == SeatRangeType.AreaRange
                || type == SeatRangeType.SingleRow || type == SeatRangeType.RowList
                || type == SeatRangeType.SingleColumn || type == SeatRangeType.ColumnList;
        }

        private void UpdateSeatPickerButton()
        {
            SeatRangeType type = (SeatRangeType)Math.Max(0, CboSeatRangeType.SelectedIndex);
            BtnPickSeats.Visibility = SupportsSeatPicker(type) ? Visibility.Visible : Visibility.Collapsed;
        }

        /// <summary>座位图选择器：按当前范围类型点击座位，自动生成“排,列”等取值。</summary>
        private async void BtnPickSeats_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, "从座位图选择", PickSeatsAsync);
        }

        private async Task PickSeatsAsync()
        {
            ClassGroup group = _state.Class;
            Classroom room = group?.Classroom;
            if (room == null || room.Rows <= 0 || room.Columns <= 0)
            {
                _state.RaiseStatus("当前班级还没有教室布局，无法从座位图选择");
                return;
            }
            SeatRangeType type = (SeatRangeType)Math.Max(0, CboSeatRangeType.SelectedIndex);
            if (!SupportsSeatPicker(type)) return;

            SeatPalette palette = Visuals.Palette(this);
            ClassroomDirection dir = room.Direction;
            bool transposed = SeatChartGeometry.IsTransposed(dir);
            int gridRows = transposed ? room.Columns : room.Rows;
            int gridCols = transposed ? room.Rows : room.Columns;

            List<(int R, int C)> corners = [];
            HashSet<int> rowPicks = [];
            HashSet<int> colPicks = [];
            List<(Button Btn, int R, int C)> cells = [];

            TextBlock summary = new() { TextWrapping = TextWrapping.Wrap, MaxWidth = 460, FontSize = 12 };
            AutomationProperties.SetLiveSetting(summary, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            TextBlock note = new()
            {
                Text = string.Format("讲台在{0}。按钮显示“排-列”（从 1 开始），灰色为停用座位。",
                    Visuals.DirectionName(dir)),
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = 460,
                FontSize = 12,
                Foreground = Visuals.Brush(palette.SeatSubText)
            };

            bool InPick(int r, int c)
            {
                switch (type)
                {
                    case SeatRangeType.SingleSeat:
                    case SeatRangeType.AreaRange:
                        if (corners.Count == 1) return corners[0].R == r && corners[0].C == c;
                        if (corners.Count >= 2)
                        {
                            (int R, int C) a = corners[0];
                            (int R, int C) b = corners[1];
                            return r >= Math.Min(a.R, b.R) && r <= Math.Max(a.R, b.R)
                                && c >= Math.Min(a.C, b.C) && c <= Math.Max(a.C, b.C);
                        }
                        return false;
                    case SeatRangeType.SingleRow:
                    case SeatRangeType.RowList:
                        return rowPicks.Contains(r);
                    default:
                        return colPicks.Contains(c);
                }
            }

            string BuildValue()
            {
                switch (type)
                {
                    case SeatRangeType.SingleSeat:
                        return corners.Count >= 1 ? (corners[0].R + 1) + "," + (corners[0].C + 1) : "";
                    case SeatRangeType.AreaRange:
                        {
                            if (corners.Count == 0) return "";
                            (int R, int C) a = corners[0];
                            (int R, int C) b = corners.Count >= 2 ? corners[1] : corners[0];
                            return (Math.Min(a.R, b.R) + 1) + "," + (Math.Min(a.C, b.C) + 1)
                                + "-" + (Math.Max(a.R, b.R) + 1) + "," + (Math.Max(a.C, b.C) + 1);
                        }
                    case SeatRangeType.SingleRow:
                        return rowPicks.Count == 1 ? (rowPicks.Min() + 1).ToString(CultureInfo.InvariantCulture) : "";
                    case SeatRangeType.RowList:
                        return string.Join(",", rowPicks.OrderBy(v => v).Select(v => v + 1));
                    case SeatRangeType.SingleColumn:
                        return colPicks.Count == 1 ? (colPicks.Min() + 1).ToString(CultureInfo.InvariantCulture) : "";
                    default:
                        return string.Join(",", colPicks.OrderBy(v => v).Select(v => v + 1));
                }
            }

            ContentDialog dialog = null;
            void Refresh()
            {
                string value = BuildValue();
                foreach ((Button btn, int r, int c) in cells)
                {
                    Seat seat = room.Seats[r, c];
                    bool picked = InPick(r, c);
                    if (picked)
                    {
                        btn.Background = Visuals.Brush(palette.SeatSelectedBorder);
                        btn.Foreground = Visuals.Brush(palette.PodiumText);
                        btn.BorderBrush = Visuals.Brush(palette.SeatSelectedBorder);
                    }
                    else if (!seat.IsActive)
                    {
                        btn.Background = Visuals.Brush(palette.InactiveSeat);
                        btn.Foreground = Visuals.Brush(palette.SeatSubText);
                        btn.BorderBrush = Visuals.Brush(palette.SeatBorder);
                    }
                    else
                    {
                        btn.Background = Visuals.Brush(palette.NeutralSeat);
                        btn.Foreground = Visuals.Brush(palette.SeatText);
                        btn.BorderBrush = Visuals.Brush(palette.SeatBorder);
                    }
                }
                summary.Text = string.IsNullOrEmpty(value) ? "点击座位开始选择" : "当前选择：" + value;
                if (dialog != null) dialog.IsPrimaryButtonEnabled = !string.IsNullOrEmpty(value);
            }

            void OnSeat(int r, int c)
            {
                switch (type)
                {
                    case SeatRangeType.SingleSeat:
                        corners.Clear();
                        corners.Add((r, c));
                        break;
                    case SeatRangeType.AreaRange:
                        if (corners.Count >= 2) corners.Clear();
                        corners.Add((r, c));
                        break;
                    case SeatRangeType.SingleRow:
                        rowPicks.Clear();
                        rowPicks.Add(r);
                        break;
                    case SeatRangeType.RowList:
                        if (!rowPicks.Remove(r)) rowPicks.Add(r);
                        break;
                    case SeatRangeType.SingleColumn:
                        colPicks.Clear();
                        colPicks.Add(c);
                        break;
                    case SeatRangeType.ColumnList:
                        if (!colPicks.Remove(c)) colPicks.Add(c);
                        break;
                }
                Refresh();
            }

            Grid grid = new() { ColumnSpacing = 4, RowSpacing = 4, HorizontalAlignment = HorizontalAlignment.Center };
            for (int i = 0; i < gridRows; i++)
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < gridCols; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            List<Button> allButtons = [];
            Dictionary<(int Row, int Col), Button> visualButtons = [];
            for (int r = 0; r < room.Rows; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    int vcol, vrow;
                    GetSeatVisualPos(r, c, dir, room.Rows, out vcol, out vrow);
                    Button btn = new()
                    {
                        Content = (r + 1) + "-" + (c + 1),
                        Width = 48,
                        Height = 34,
                        Padding = new Thickness(0),
                        CornerRadius = new CornerRadius(6),
                        FontSize = 11,
                        HorizontalContentAlignment = HorizontalAlignment.Center,
                        VerticalContentAlignment = VerticalAlignment.Center,
                        IsTabStop = false
                    };
                    Seat seat = room.Seats[r, c];
                    if (!seat.IsActive) btn.IsEnabled = false;
                    AutomationProperties.SetName(btn, WorkflowText.SeatPickerButtonName(r + 1, c + 1));
                    AutomationProperties.SetHelpText(btn,
                        seat.IsActive ? "点击选择该座位" : "该座位已停用，不可选择");
                    int row = r, col = c;
                    btn.Click += (_, _) => { OnSeat(row, col); };
                    btn.GotFocus += (buttonSender, _) =>
                    {
                        foreach (Button candidate in allButtons)
                            candidate.IsTabStop = ReferenceEquals(candidate, buttonSender);
                    };
                    btn.KeyDown += (_, keyArgs) =>
                    {
                        if (MoveSeatPickerFocus(keyArgs, row, col, dir, room.Rows, gridRows, gridCols,
                            visualButtons, allButtons))
                            keyArgs.Handled = true;
                    };
                    Grid.SetRow(btn, vrow);
                    Grid.SetColumn(btn, vcol);
                    grid.Children.Add(btn);
                    cells.Add((btn, r, c));
                    allButtons.Add(btn);
                    visualButtons[(vrow, vcol)] = btn;
                }
            }
            foreach (Button candidate in allButtons)
            {
                if (candidate.IsEnabled)
                {
                    candidate.IsTabStop = true;
                    break;
                }
            }

            StackPanel body = new() { Spacing = 10 };
            body.Children.Add(note);
            body.Children.Add(new ScrollViewer
            {
                Content = grid,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                MaxWidth = 500,
                MaxHeight = 420,
                HorizontalAlignment = HorizontalAlignment.Left
            });
            body.Children.Add(summary);

            dialog = new ContentDialog
            {
                XamlRoot = DialogRoot,
                Title = "从座位图选择：" + RuleCatalog.SeatRangeTypeName(type),
                Content = body,
                PrimaryButtonText = "使用此范围",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Primary
            };
            Refresh();

            string pickerError = null;
            ContentDialogResult result = await DialogHelper.ShowAsync(dialog,
                (string message) => { pickerError = message; });
            if (result == ContentDialogResult.None)
            {
                if (!string.IsNullOrEmpty(pickerError))
                    _state.RaiseStatus("无法显示座位选择对话框：" + pickerError);
                return;
            }
            string pickedValue = BuildValue();
            if (string.IsNullOrEmpty(pickedValue)) return;
            if (!EnsureCurrentClass(group, ClassAction.PickSeatRange)) return;
            TxtSeatRangeValue.Text = pickedValue;
            UpdateSeatRangeHint();
        }

        private static bool MoveSeatPickerFocus(KeyRoutedEventArgs e, int row, int col,
            ClassroomDirection dir, int roomRows, int gridRows, int gridCols,
            Dictionary<(int Row, int Col), Button> visualButtons, List<Button> allButtons)
        {
            int dr = 0, dc = 0;
            if (e.Key == VirtualKey.Left) dc = -1;
            else if (e.Key == VirtualKey.Right) dc = 1;
            else if (e.Key == VirtualKey.Up) dr = -1;
            else if (e.Key == VirtualKey.Down) dr = 1;
            else return false;
            GetSeatVisualPos(row, col, dir, roomRows, out int vcol, out int vrow);
            int nr = vrow + dr;
            int nc = vcol + dc;
            while (nr >= 0 && nr < gridRows && nc >= 0 && nc < gridCols)
            {
                if (visualButtons.TryGetValue((nr, nc), out Button target)
                    && target != null && target.IsEnabled)
                {
                    foreach (Button candidate in allButtons)
                        candidate.IsTabStop = ReferenceEquals(candidate, target);
                    try { target.StartBringIntoView(); } catch { }
                    try { target.Focus(FocusState.Programmatic); } catch { }
                    return true;
                }
                nr += dr;
                nc += dc;
            }
            return true;
        }

        private static void GetSeatVisualPos(int r, int c, ClassroomDirection dir, int rows, out int vcol, out int vrow)
        {
            // 与座位图控件共用同一映射，避免“从座位图选择”的格子与座位图上下左右不一致。
            SeatChartGeometry.GetVisualPos(r, c, dir, rows, out vcol, out vrow);
        }

        private string DefaultSeatRangeValue()
        {
            SeatRangeType type = (SeatRangeType)Math.Max(0, CboSeatRangeType.SelectedIndex);
            return type switch
            {
                SeatRangeType.SingleSeat => "1,1",
                SeatRangeType.AreaRange => "1,1-3,4",
                SeatRangeType.SingleRow or SeatRangeType.SingleColumn => "1",
                SeatRangeType.RowList or SeatRangeType.ColumnList => "1,3,5",
                SeatRangeType.OddRows or SeatRangeType.EvenRows
                    or SeatRangeType.OddColumns or SeatRangeType.EvenColumns => "",
                _ => "2",
            };
        }

        private void UpdateSeatRangeHint()
        {
            if (CboSeatRangeType.SelectedIndex < 0)
            {
                LblSeatRangeHint.Text = "";
                return;
            }
            SeatRangeType type = (SeatRangeType)CboSeatRangeType.SelectedIndex;
            LblSeatRangeHint.Text = RuleCatalog.SeatRangeTypeName(type) + "：" + RuleCatalog.SeatRangeFormatHint(type);
        }

        private static bool NeedsSeatRange(RuleType type)
        {
            return RuleCatalog.UsesSeatRange(type);
        }

        #endregion

        #region 子规则与规则链

        private void RebuildChildList(List<string> seedIds)
        {
            ListChildren.Items.Clear();
            _childChecks.Clear();

            if (_state.Class == null) return;
            List<SeatingRule> rules = _state.Class.Rules;
            string editingId = _editing?.Id;
            bool any = false;
            bool editingTopLevel = _editing == null || _editing.Usage == RuleUsage.Standalone;

            foreach (SeatingRule rule in rules)
            {
                if (rule == null) continue;
                if (editingId != null && rule.Id == editingId) continue;
                // 环路保护：candidate 已经（间接）包含正在编辑的规则时，勾选会形成 A → B → A
                if (editingId != null && RuleTree.IsCompositeRule(rule) && RuleTree.IsDescendant(rules, rule, editingId)) continue;

                any = true;
                bool exceedsDepth = RuleTree.WouldExceedMaxDepth(rules, editingId, editingTopLevel, rule.Id);
                CheckBox check = new()
                {
                    Content = BuildChildContent(rule, exceedsDepth),
                    IsChecked = seedIds != null && seedIds.Contains(rule.Id),
                    Tag = rule
                };
                string tooltip = null;
                if (!rule.IsEnabled)
                    tooltip = "该规则已停用，勾选为子规则后不会参与评分；启用后才会生效";
                if (exceedsDepth)
                {
                    string depthHint = "勾选后规则链将超过 " + RuleTree.MaxDepth + " 层，超出的子规则将按未满足处理";
                    tooltip = string.IsNullOrEmpty(tooltip) ? depthHint : tooltip + "\n" + depthHint;
                }
                if (!string.IsNullOrEmpty(tooltip))
                    ToolTipService.SetToolTip(check, tooltip);
                check.Checked += ChildCheck_Changed;
                check.Unchecked += ChildCheck_Changed;
                ListChildren.Items.Add(check);
                _childChecks.Add(check);
            }

            if (!any)
            {
                TextBlock hint = new()
                {
                    Text = "还没有可作为子规则的规则。请先新增几条普通规则，再把它们组合起来。",
                    FontSize = 12,
                    Foreground = Visuals.Brush(Visuals.Palette(this).SeatSubText),
                    TextWrapping = TextWrapping.Wrap
                };
                ListChildren.Items.Add(hint);
            }
        }

        private void ChildCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppress) return;
            MarkEditorDirty();
            UpdateChainPreview();
        }

        private Panel BuildChildContent(SeatingRule rule, bool exceedsDepth = false)
        {
            int depth = RuleTree.GetDepth(_state.Class.Rules, rule.Id);
            StackPanel panel = new()
            {
                Spacing = 1,
                Margin = new Thickness(Math.Min(depth, 6) * 14, 0, 0, 0)
            };

            TextBlock sentence = new();
            string prefix = RuleTree.IsCompositeRule(rule) ? "[规则组] " : "";
            sentence.Text = prefix + SafeSentence(rule);
            sentence.FontSize = 12;
            sentence.TextWrapping = TextWrapping.Wrap;
            panel.Children.Add(sentence);

            StringBuilder meta = new();
            meta.Append(RulePriorityText(rule.Priority));
            if (!rule.IsEnabled) meta.Append(" · 已停用（不参与评分）");
            List<SeatingRule> parents = RuleTree.GetParentGroups(_state.Class.Rules, rule.Id);
            if (parents.Count > 0)
                meta.Append(" · 已被 ").Append(RuleTree.DisplayName(parents[0]))
                    .Append(parents.Count > 1 ? " 等引用" : " 引用");
            else
                meta.Append(rule.Usage == RuleUsage.SubRuleOnly ? " · 仅子规则" : " · 当前独立生效");
            if (RuleTree.IsCompositeRule(rule) && rule.ChildRuleIds != null)
                meta.Append(" · ").Append(rule.ChildRuleIds.Count).Append(" 条子规则");
            if (exceedsDepth)
                meta.Append(" · 勾选后超过 ").Append(RuleTree.MaxDepth).Append(" 层（超出部分按未满足处理）");

            TextBlock metaText = new()
            {
                Text = meta.ToString(),
                FontSize = 10,
                Foreground = Visuals.Brush(Visuals.Palette(this).SeatSubText),
                TextWrapping = TextWrapping.Wrap
            };
            panel.Children.Add(metaText);
            return panel;
        }

        private List<string> ReadChildIds()
        {
            List<string> selected = [];
            foreach (CheckBox check in _childChecks)
            {
                SeatingRule rule = check.Tag as SeatingRule;
                if (rule != null && check.IsChecked == true) selected.Add(rule.Id);
            }
            // 已保存的规则组按 ChildRuleIds 顺序展示规则链/子规则顺序，保存时保持该顺序，
            // 这样在列表中对子规则上移/下移后不会被勾选列表的原始顺序覆盖；新增勾选的子规则追加在后。
            if (_editing?.ChildRuleIds == null || _editing.ChildRuleIds.Count == 0) return selected;
            List<string> ordered = [];
            HashSet<string> pending = new(selected, StringComparer.Ordinal);
            foreach (string id in _editing.ChildRuleIds)
            {
                if (string.IsNullOrEmpty(id) || !pending.Remove(id)) continue;
                ordered.Add(id);
            }
            foreach (string id in selected)
            {
                if (pending.Remove(id)) ordered.Add(id);
            }
            return ordered;
        }

        /// <summary>
        /// 以树形文本预览“规则组 → 子规则 → 孙规则”的规则链。
        /// </summary>
        private void UpdateChainPreview()
        {
            if (LblChainPreview == null) return;
            if (SecComposite.Visibility != Visibility.Visible) return;

            List<string> ids = ReadChildIds();
            if (ids.Count == 0)
            {
                LblChainPreview.Text = "（尚未选择子规则）";
                return;
            }

            RuleTypeInfo info = CurrentTypeInfo();
            string root = info != null ? info.Name : "规则组";
            StringBuilder sb = new();
            HashSet<string> visited = [];
            if (_editing != null) visited.Add(_editing.Id);
            for (int i = 0; i < ids.Count; i++)
                AppendChainLine(sb, ids[i], "", i == ids.Count - 1, visited);
            LblChainPreview.Text = root + "：\n" + sb.ToString().TrimEnd();
        }

        private void AppendChainLine(StringBuilder sb, string ruleId, string indent, bool last,
            HashSet<string> visited)
        {
            string connector = last ? "└─ " : "├─ ";
            SeatingRule rule = _state.Class == null ? null : RuleTree.Find(_state.Class.Rules, ruleId);
            if (rule == null)
            {
                sb.AppendLine(indent + connector + "（规则已删除）");
                return;
            }
            if (!visited.Add(ruleId))
            {
                sb.AppendLine(indent + connector + "（检测到循环引用，已忽略）");
                return;
            }
            sb.AppendLine(indent + connector + SafeSentence(rule) + (rule.IsEnabled ? "" : "（已停用，不参与评分）"));
            if (RuleTree.IsCompositeRule(rule) && rule.ChildRuleIds != null)
            {
                string nextIndent = indent + (last ? "   " : "│  ");
                for (int i = 0; i < rule.ChildRuleIds.Count; i++)
                    AppendChainLine(sb, rule.ChildRuleIds[i], nextIndent,
                        i == rule.ChildRuleIds.Count - 1, visited);
            }
            visited.Remove(ruleId);
        }

        private List<string> ReadStudentIds()
        {
            List<string> ids = [];
            foreach (KeyValuePair<string, CheckBox> kv in _studentChecks)
                if (kv.Value.IsChecked == true) ids.Add(kv.Key);
            return ids;
        }

        #endregion

        #region 层级信息

        private void UpdateHierarchyInfo()
        {
            if (_state.Class == null) return;
            SeatingRule rule = _editing;
            if (rule == null)
            {
                LblHierarchy.Text = "新建规则：保存后会加入左侧列表。";
                LblGroupPath.Text = "归属：尚未保存";
                BtnGoParent.Visibility = Visibility.Collapsed;
                return;
            }

            string path = RuleTree.GetPathLabel(_state.Class.Rules, rule.Id);
            LblHierarchy.Text = string.IsNullOrEmpty(path)
                ? "层级：顶层规则（独立参与评价）"
                : "层级：" + path + " 中的子规则";

            List<SeatingRule> parents = RuleTree.GetParentGroups(_state.Class.Rules, rule.Id);
            if (parents.Count == 0)
            {
                LblGroupPath.Text = "归属：未被任何规则组引用";
                BtnGoParent.Visibility = Visibility.Collapsed;
            }
            else
            {
                StringBuilder sb = new("归属：");
                for (int i = 0; i < parents.Count; i++)
                {
                    if (i > 0) sb.Append("、");
                    sb.Append(RuleTree.DisplayName(parents[i]));
                }
                sb.Append("（只随规则组生效，组内按规则组优先级评价）");
                LblGroupPath.Text = sb.ToString();
                BtnGoParent.Visibility = Visibility.Visible;
            }
        }

        private async void BtnGoParent_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.OpenOwningFolder, async () =>
            {
                ClassGroup group = _state.Class;
                if (_editing == null || group == null) return;
                List<SeatingRule> parents = RuleTree.GetParentGroups(group.Rules, _editing.Id);
                if (parents.Count == 0) return;
                SeatingRule parent = parents[0];
                if (!await ConfirmDiscardEditorAsync()) return;
                if (!EnsureCurrentClass(group, ClassAction.OpenOwningFolder)) return;
                SeatingRule liveParent = RuleTree.Find(group.Rules, parent.Id);
                if (liveParent == null)
                {
                    _state.RaiseStatus("所属规则组已不存在");
                    RefreshRules();
                    return;
                }
                // 目标规则组可能位于折叠的上级规则组或折叠规则架中：先展开全部祖先再定位，
                // 否则列表里找不到该行，会出现编辑器已切换但列表仍选中旧规则、按钮状态错位。
                ExpandRuleAncestors(group.Rules, liveParent, []);
                RefreshRules();
                SelectRuleInList(liveParent);
                LoadRuleToEditor(liveParent);
                _state.RaiseStatus("已打开所属规则组：" + RuleTree.DisplayName(liveParent));
            });
        }

        private void ExpandRuleAncestors(List<SeatingRule> rules, SeatingRule rule, HashSet<SeatingRule> visited)
        {
            if (rules == null || rule == null || !visited.Add(rule)) return;
            string folderId = rule.FolderId ?? "";
            List<RuleFolder> folders = _state.Class?.RuleFolders;
            HashSet<string> folderGuard = [];
            while (!string.IsNullOrEmpty(folderId) && folderGuard.Add(folderId))
            {
                _collapsedFolders.Remove(folderId);
                RuleFolder folder = folders?.Find(f => f != null && f.Id == folderId);
                folderId = folder?.ParentId ?? "";
            }
            foreach (SeatingRule parent in RuleTree.GetParentGroups(rules, rule.Id))
            {
                if (parent == null) continue;
                if (!string.IsNullOrEmpty(parent.Id)) _collapsedGroups.Remove(parent.Id);
                ExpandRuleAncestors(rules, parent, visited);
            }
        }

        #endregion

        #region 生成规则对象

        private StudentSelectorType CurrentSelectorType()
        {
            if (CboSelector.SelectedIndex < 0 || CboSelector.SelectedIndex >= _selectorTypes.Count)
                return StudentSelectorType.All;
            return _selectorTypes[CboSelector.SelectedIndex];
        }

        private SeatingRule BuildDraft()
        {
            RuleTypeInfo info = CurrentTypeInfo();
            if (info == null) return null;

            SeatingRule rule = new()
            {
                Id = _editing == null ? Guid.NewGuid().ToString("N") : _editing.Id,
                RuleType = info.Type,
                IsEnabled = _editing == null || _editing.IsEnabled
            };
            // 规则架归属只由“移动规则到规则架/批量移动”维护：编辑器保存必须沿用原归属，
            // 否则在规则架里改一处内容就会让整条规则跳回根目录并写进文件。
            if (_editing != null) rule.FolderId = _editing.FolderId;

            // 未知规则在编辑器里用回退类型展示；未改变类型时保留原始文本，
            // 一旦用户选择其他已知类型，就清除未知标记并按新类型保存。
            bool preserveUnknown = _editing != null && _editing.TypeUnknown
                && !_typeSelectionChanged && info.Type == _editing.GetDisplayType();
            rule.TypeUnknown = preserveUnknown;
            rule.OriginalTypeName = preserveUnknown ? _editing.OriginalTypeName : null;
            if (preserveUnknown)
            {
                rule.HasInvalidStudentReferences = _editing.HasInvalidStudentReferences;
                rule.HasInvalidCompositeReferences = _editing.HasInvalidCompositeReferences;
            }

            string name = RuleEditorFieldPolicy.ResolveDraftName(
                TxtName.Text, info.Name, _state.Class?.Rules, _editing == null);
            rule.Name = name;
            rule.Description = TxtDescription.Text ?? "";
            rule.Priority = (RulePriority)Math.Max(0, Math.Min(3, CboPriority.SelectedIndex));
            rule.Usage = CboUsage.SelectedIndex == 1 ? RuleUsage.SubRuleOnly : RuleUsage.Standalone;
            rule.IsComposite = RuleTree.IsCompositeType(info.Type);
            rule.CompositeOp = RuleTree.OperatorOf(info.Type);

            // 保留目录之外的旧参数键（自定义说明、历史版本参数），只覆盖当前目录声明的键。
            Dictionary<string, string> parameters = [];
            if (_editing != null && _editing.Parameters != null)
                foreach (KeyValuePair<string, string> kv in _editing.Parameters)
                    parameters[kv.Key] = kv.Value;

            if (rule.IsComposite)
            {
                // 规则组没有作用对象，只保存子规则
                rule.Polarity = RulePolarity.Positive;
                rule.StudentSelector = StudentSelectorType.All;
                rule.StudentSelectorValue = "";
                rule.StudentIds = [];
                rule.ChildRuleIds = ReadChildIds();
                rule.SeatRange = _editing != null ? _editing.SeatRange : SeatRangeType.BackRows;
                rule.SeatRangeValue = _editing != null ? (_editing.SeatRangeValue ?? "") : "";
            }
            else
            {
                bool hasStudents = info.Subject == RuleSubjectKind.StudentSet
                    || info.Subject == RuleSubjectKind.StudentPair;
                bool hasPolarity = info.SupportsPolarity && PolarityHost.Visibility == Visibility.Visible;

                rule.Polarity = hasPolarity && RdoNegative.IsChecked == true
                    ? RulePolarity.Negative : RulePolarity.Positive;

                if (hasStudents)
                {
                    rule.StudentSelector = CurrentSelectorType();
                    rule.StudentSelectorValue = _selectorValueGetter == null ? "" : (_selectorValueGetter() ?? "");
                    // 旧文件的“所有学生 + 显式名单”在评价层仍然按名单取人，界面上没有名单控件可改，
                    // 保存时清空会把规则悄悄改成对全班生效，因此按原样保留。
                    rule.StudentIds = rule.StudentSelector == StudentSelectorType.Individual
                        || rule.StudentSelector == StudentSelectorType.AllExcept
                        ? ReadStudentIds()
                        : (RuleEditorFieldPolicy.KeepsLegacyRoster(_editing, rule.StudentSelector)
                            ? [.. _editing.StudentIds] : []);
                }
                else
                {
                    rule.StudentSelector = StudentSelectorType.All;
                    rule.StudentSelectorValue = "";
                    rule.StudentIds = [];
                }

                // 只在“座位范围”控件实际显示时回写，避免把隐藏的旧值套到不相关规则上。
                if (SeatRangeHost.Visibility == Visibility.Visible)
                {
                    rule.SeatRange = (SeatRangeType)Math.Max(0,
                        Math.Min((int)SeatRangeType.AreaRange, CboSeatRangeType.SelectedIndex));
                    rule.SeatRangeValue = (TxtSeatRangeValue.Text ?? "").Trim();
                }
                else if (_editing != null)
                {
                    rule.SeatRange = _editing.SeatRange;
                    rule.SeatRangeValue = _editing.SeatRangeValue;
                }
                else
                {
                    rule.SeatRange = SeatRangeType.BackRows;
                    rule.SeatRangeValue = "";
                }

                foreach (KeyValuePair<string, Func<string>> kv in _paramGetters)
                    parameters[kv.Key] = kv.Value();
                rule.ChildRuleIds = [];
            }
            rule.Parameters = parameters;
            rule.NormalizeLegacyParameters();

            if (_editing != null)
                rule.PairAllRequired = _editing.PairAllRequired;

            if (info.Subject == RuleSubjectKind.StudentPair)
                rule.PairAllRequired = ChkPairAll.IsChecked == true;

            return rule;
        }

        /// <summary>
        /// 检查“作用对象”取值格式：格式错误时规则会匹配不到任何学生，
        /// 看起来“满足”却静默不生效，因此在保存前拦截。
        /// </summary>
        private string ValidateSelectorValue(SeatingRule rule)
        {
            if (rule == null || RuleTree.IsCompositeRule(rule)) return null;
            int rows = _state.Class?.Classroom?.Rows ?? 0;
            List<Student> students = _state.Class?.Students;
            if (RuleInput.ValidateSelector(rule, rows, students, out RuleInputIssue issue))
            {
                if (rule.StudentIds != null && rule.StudentIds.Count > 0
                    && (rule.StudentSelector == StudentSelectorType.Individual
                        || rule.StudentSelector == StudentSelectorType.AllExcept
                        || rule.StudentSelector == StudentSelectorType.All))
                {
                    int missing = RuleInput.CountMissingStudentIds(rule.StudentIds, students);
                    if (missing > 0) return RuleEditorFieldPolicy.MissingRosterHint(rule.StudentSelector, missing);
                }
                return null;
            }
            switch (issue.Kind)
            {
                case RuleInputIssueKind.SelectorVisionFormat:
                    return "视力范围格式不正确，请按“4.6-4.9”或“5.0”填写。";
                case RuleInputIssueKind.SelectorHeightFormat:
                    return "身高范围格式不正确，请按“150-175”或“160”填写。";
                case RuleInputIssueKind.SelectorHeightNonPositive:
                    return "身高范围下限应大于 0。";
                case RuleInputIssueKind.SelectorGradeFormat:
                    return "成绩范围格式不正确，请按“60-100”或“80”填写。";
                case RuleInputIssueKind.SelectorGradeOutOfRange:
                    return "成绩范围应在 0-100 之间。";
                case RuleInputIssueKind.SelectorGroupEmpty:
                    return "请填写小组名称，未填写将匹配不到任何学生。";
                case RuleInputIssueKind.SelectorGroupNotFound:
                    return "当前班级中不存在该小组，请检查小组名称（将匹配不到任何学生）。";
                case RuleInputIssueKind.SelectorAreaFormat:
                    return "区域格式不正确，请按“前2排”“后2排”或“第2-4排”填写。";
                case RuleInputIssueKind.SelectorAreaOutOfRows:
                    return "区域超出教室实际总排数（共 " + rows + " 排）。";
                case RuleInputIssueKind.SelectorCustomInvalid:
                    return issue.Message;
                default:
                    return issue.Message;
            }
        }

        private async void BtnApply_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.SaveRule, ApplyCurrentRuleAsync);
        }

        private async Task ApplyCurrentRuleAsync()
        {
            RuleTypeInfo info = CurrentTypeInfo();
            if (info == null) return;

            SeatingRule rule = BuildDraft();
            if (rule == null) return;
            if (!RuleInput.ValidateParams(rule, out string paramProblem))
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, "参数有误", paramProblem);
                return;
            }
            ClassGroup group = _state.Class;
            if (group == null)
            {
                // 新建规则时“应用”始终可点，无班级若静默返回会让用户以为已经保存成功。
                await DialogHelper.ShowMessageAsync(DialogRoot, "无法保存", WorkflowText.NoClassStatus);
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return;
            }
            List<SeatingRule> rules = group.Rules;
            // 只读态在一系列校验与确认框之前就说明，避免改完整张表单才被撤销层用“修改文档”挡回来。
            if (BlockedByReadOnly()) return;

            bool studentSubject = !rule.IsComposite
                && (info.Subject == RuleSubjectKind.StudentSet || info.Subject == RuleSubjectKind.StudentPair);
            if (studentSubject && (rule.StudentSelector == StudentSelectorType.Individual
                || rule.StudentSelector == StudentSelectorType.AllExcept)
                && (rule.StudentIds == null || rule.StudentIds.Count == 0))
            {
                string mode = rule.StudentSelector == StudentSelectorType.AllExcept ? "排除名单" : "手动指定学生";
                await DialogHelper.ShowMessageAsync(DialogRoot, "作用对象",
                    "当前作用对象是“" + mode + "”，但一名学生都没有勾选。请至少勾选一名学生，或改为其他作用对象。");
                return;
            }
            if (!rule.IsComposite && info.Type == RuleType.FixedPosition
                && (rule.StudentSelector != StudentSelectorType.Individual || rule.StudentIds.Count != 1))
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, "作用对象",
                    "固定位置规则只能指定 1 名学生（一条规则对应一个目标座位）。请只勾选 1 人，或为每名学生分别创建规则。");
                return;
            }

            SeatingRule duplicate = FindSemanticDuplicateRule(rules, rule);
            if (duplicate != null)
            {
                bool proceed = await DialogHelper.ConfirmAsync(DialogRoot, "重复规则",
                    "规则“" + SafeSentence(rule) + "”与已有规则“" + SafeSentence(duplicate)
                    + "”的判定条件完全相同，会同时满足或同时未满足并重复统计。仍要保存吗？");
                if (!proceed) return;
            }

            if (rule.IsComposite)
            {
                // 清理失效与会形成环路的子规则，保证规则链始终是有向无环的
                List<string> cleaned = [];
                foreach (string id in rule.ChildRuleIds)
                {
                    SeatingRule child = RuleTree.Find(rules, id);
                    if (child == null || child.Id == rule.Id) continue;
                    if (RuleTree.IsDescendant(rules, child, rule.Id)) continue;
                    cleaned.Add(id);
                }
                if (cleaned.Count == 0)
                {
                    await DialogHelper.ShowMessageAsync(DialogRoot, "规则组",
                        "请至少勾选一条子规则，否则规则组将按未满足处理。");
                    return;
                }
                rule.ChildRuleIds = cleaned;
                // 与引擎 MaxDepth 失败关闭口径一致：保存前拦截会把规则链加深到超过上限的勾选。
                foreach (string id in cleaned)
                {
                    SeatingRule child = RuleTree.Find(rules, id);
                    if (child == null || !RuleTree.WouldExceedMaxDepth(rules, rule.Id,
                            rule.Usage == RuleUsage.Standalone, id)) continue;
                    await DialogHelper.ShowMessageAsync(DialogRoot, "嵌套层级",
                        "勾选“" + RuleTree.DisplayName(child) + "”后，规则链嵌套将超过 "
                        + RuleTree.MaxDepth + " 层；超出的子规则在评价时会被按未满足处理。"
                        + "请减少嵌套层数，或先将本组移出上级规则组。");
                    return;
                }
            }
            else if (info.Subject == RuleSubjectKind.StudentPair
                && rule.StudentSelector == StudentSelectorType.Individual
                && rule.StudentIds.Count < 2)
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, "作用对象",
                    SeatingRule.IsMultiRelationType(info.Type)
                        ? "多人关系规则需要至少勾选 2 名学生，这些学生将作为一个整体参与判定。"
                        : "两人关系规则需要至少勾选 2 名学生（勾选更多学生时按两两判定）。");
                return;
            }
            else if (info.Subject == RuleSubjectKind.StudentPair
                && rule.StudentSelector == StudentSelectorType.All)
            {
                bool ok = await DialogHelper.ConfirmAsync(DialogRoot, "作用对象",
                    "当前作用对象是“所有学生”，这条两人关系规则会对班级内所有学生两两生效，可能非常严格；"
                    + "人数较多时判定计算量也会明显增加，建议手动指定。仍要保存吗？");
                if (!ok) return;
            }
            if (!EnsureCurrentClass(group, ClassAction.SaveRule)) return;

            // 自定义备注（没有可执行条件）不参与评分，也不要求座位范围。
            bool customNote = info.Type == RuleType.Custom && rule.IsCustomNote();
            if ((NeedsSeatRange(info.Type) || info.Subject == RuleSubjectKind.SeatRange)
                && !customNote
                && !RuleInput.ValidateSeatRange(rule.SeatRange, rule.SeatRangeValue,
                    group.Classroom?.Rows ?? 0, group.Classroom?.Columns ?? 0, out string seatRangeIssue))
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, "座位范围", seatRangeIssue);
                return;
            }

            string selectorIssue = ValidateSelectorValue(rule);
            if (selectorIssue != null)
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, "作用对象", selectorIssue);
                return;
            }

            // 对话框期间可能发生撤销/重做：同一班级对象的规则会被替换成新副本，
            // 必须按 Id 取回当前活规则与上级规则组，不能继续操作旧的脱钩对象。
            SeatingRule liveEditing = _editing == null ? null : RuleTree.Find(rules, _editing.Id);
            if (_editing != null && liveEditing == null)
            {
                _state.RaiseStatus("正在编辑的规则已不存在，本次保存已取消");
                return;
            }
            List<SeatingRule> parentsBefore = liveEditing == null ? []
                : RuleTree.GetParentGroups(rules, rule.Id);
            if (rule.Usage == RuleUsage.SubRuleOnly && parentsBefore.Count == 0)
            {
                bool ok = await DialogHelper.ConfirmAsync(DialogRoot, "参与方式",
                    "这条规则目前没有被任何规则组引用。选择“仅作为子规则生效”会让它不参与排座评价。仍要保存吗？");
                if (!ok) return;
            }
            if (!EnsureCurrentClass(group, ClassAction.SaveRule)) return;

            liveEditing = _editing == null ? null : RuleTree.Find(rules, _editing.Id);
            if (_editing != null && liveEditing == null)
            {
                _state.RaiseStatus("正在编辑的规则已不存在，本次保存已取消");
                return;
            }
            parentsBefore = liveEditing == null ? [] : RuleTree.GetParentGroups(rules, rule.Id);
            List<string> oldChildIds = liveEditing != null && liveEditing.ChildRuleIds != null
                ? [.. liveEditing.ChildRuleIds] : [];

            // 内容、规则架归属与子规则参与方式都没有变化时不压栈：否则会多出一个看不出效果的
            // 空撤销步骤、清掉重做栈，还会把仍然有效的最近排座结果误判为过期。
            if (liveEditing != null
                && UndoChangeGuard.RuleSaveUnchanged(rules, liveEditing, rule, parentsBefore))
            {
                LoadRuleToEditor(liveEditing);
                _state.RaiseStatus("规则内容没有变化");
                return;
            }

            // 按 Id 查找原规则：上移/下移/增删之后下标会失效，不能直接用它定位
            if (!_state.PushUndo(_editing == null ? ClassAction.NewRule : ClassAction.SaveRule)) return;
            int editIndex = liveEditing == null ? -1 : rules.FindIndex(r => r.Id == liveEditing.Id);
            if (editIndex >= 0) rules[editIndex] = rule;
            else rules.Add(rule);
            _editing = rule;

            // 设为“独立生效”时，把它从所有上级规则组中移出，避免“看起来独立、实际无效”
            if (rule.Usage == RuleUsage.Standalone)
            {
                foreach (SeatingRule parent in parentsBefore)
                {
                    parent.ChildRuleIds?.Remove(rule.Id);
                }
            }

            // 子规则只随规则组生效
            if (rule.IsComposite)
            {
                foreach (string id in rule.ChildRuleIds)
                {
                    SeatingRule child = RuleTree.Find(rules, id);
                    child?.Usage = RuleUsage.SubRuleOnly;
                }
            }
            // 本次被移出规则组的子规则恢复独立生效，避免“沉默失效”
            foreach (string id in oldChildIds)
            {
                if (!rule.ChildRuleIds.Contains(id)) RestoreChildUsage(id);
            }

            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            _state.RaiseStatus("已保存规则：" + SafeSentence(rule));

            RefreshRules();
            SelectRuleInList(rule);
            LoadRuleToEditor(rule);
        }

        /// <summary>
        /// 编辑器保存前按统一的语义签名检查重复规则，与预检/诊断口径一致：
        /// 只比较启用且独立生效的非组合、非自定义备注规则，避免同一判定条件被无意重复统计。
        /// </summary>
        private static SeatingRule FindSemanticDuplicateRule(List<SeatingRule> rules, SeatingRule candidate)
        {
            if (rules == null || candidate == null || candidate.IsComposite
                || RuleTree.IsCompositeType(candidate.RuleType) || candidate.TypeUnknown)
                return null;
            // 与预检/诊断同一口径：只有启用并独立生效的规则才会重复统计，停用或“仅作为子规则”的草稿不提示重复。
            if (!candidate.IsEnabled || candidate.Usage == RuleUsage.SubRuleOnly) return null;
            if (IsCustomNoteRule(candidate)) return null;
            string signature = candidate.GetSemanticSignature();
            foreach (SeatingRule existing in rules)
            {
                if (existing == null || existing.Id == candidate.Id || !existing.IsEnabled) continue;
                if (existing.Usage == RuleUsage.SubRuleOnly) continue;
                if (existing.IsComposite || RuleTree.IsCompositeType(existing.RuleType) || existing.TypeUnknown) continue;
                if (RuleTree.GetParentGroups(rules, existing.Id).Count > 0) continue;
                if (IsCustomNoteRule(existing)) continue;
                if (existing.GetSemanticSignature() == signature) return existing;
            }
            return null;
        }

        private static bool IsCustomNoteRule(SeatingRule rule)
        {
            return rule != null && rule.IsCustomNote();
        }

        /// <summary>
        /// 若规则已不再被任何规则组引用，则从“仅子规则”恢复为独立生效。
        /// </summary>
        private void RestoreChildUsage(string ruleId)
        {
            if (string.IsNullOrEmpty(ruleId) || _state.Class == null) return;
            if (RuleTree.GetParentGroups(_state.Class.Rules, ruleId).Count > 0) return;
            SeatingRule rule = RuleTree.Find(_state.Class.Rules, ruleId);
            if (rule != null && rule.Usage == RuleUsage.SubRuleOnly)
                rule.Usage = RuleUsage.Standalone;
        }

        private async void BtnCancelEdit_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, "取消编辑规则", async () =>
            {
                if (!await ConfirmDiscardEditorAsync()) return;
                BeginNewRule();
                QueueFocusEditorType();
            });
        }

        #endregion

        #region 规则架与多选

        private SeatingRule GetSelectedRule()
        {
            ListViewItem item = ListRules.SelectedItem as ListViewItem;
            return item == null ? null : item.Tag as SeatingRule;
        }

        private RuleFolder GetSelectedFolder()
        {
            ListViewItem item = ListRules.SelectedItem as ListViewItem;
            return item == null ? null : item.Tag as RuleFolder;
        }

        private void ToggleFolder_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.Tag is not RuleFolder folder) return;
            ToggleFolder(folder);
        }

        private void FolderItem_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if ((sender as ListViewItem)?.Tag is not RuleFolder folder) return;
            e.Handled = true;
            ToggleFolder(folder);
        }

        private void ToggleFolder(RuleFolder folder)
        {
            if (_collapsedFolders.Contains(folder.Id)) _collapsedFolders.Remove(folder.Id);
            else _collapsedFolders.Add(folder.Id);
            RefreshRules();
        }

        private async void BtnNewFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_state.Class == null) return;
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.NewFolder,
                () => CreateFolderAsync(GetSelectedFolder()));
        }

        private async Task CreateFolderAsync(RuleFolder parent)
        {
            ClassGroup group = _state.Class;
            if (group == null)
            {
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return;
            }
            // 与名单/班级信息同一处理：只读态在弹输入框之前就说明，别让用户填完名称才被撤销层挡下。
            if (BlockedByReadOnly()) return;
            string label = parent == null
                ? "规则架名称（可再嵌套子规则架）"
                : "在“" + parent.Name + "”中新建子规则架";
            string name = await DialogHelper.InputAsync(DialogRoot, ClassAction.NewFolder, label, "新规则架",
                "规则架名称不能为空。");
            if (string.IsNullOrWhiteSpace(name)) return;
            if (!EnsureCurrentClass(group, ClassAction.NewFolder)) return;
            if (parent != null && (group.RuleFolders == null
                || !group.RuleFolders.Exists(f => f != null && f.Id == parent.Id)))
            {
                _state.RaiseStatus("目标规则架已不存在，本次新建已取消");
                return;
            }
            if (!_state.PushUndo(ClassAction.NewFolder)) return;
            group.RuleFolders ??= [];
            RuleFolder folder = new()
            {
                Name = name.Trim(),
                ParentId = parent == null ? "" : parent.Id
            };
            group.RuleFolders.Add(folder);
            _knownFolders.Add(folder.Id);
            if (parent != null) _collapsedFolders.Remove(parent.Id);
            _collapsedFolders.Remove(folder.Id);
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            _state.RaiseStatus("已新建规则架：" + name.Trim());
        }

        private async void RenameFolderAsync(RuleFolder folder)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.RenameFolder, async () =>
            {
                ClassGroup group = _state.Class;
                if (folder == null || group == null) return;
                if (BlockedByReadOnly()) return;
                string name = await DialogHelper.InputAsync(DialogRoot, ClassAction.RenameFolder, "规则架名称", folder.Name,
                    "规则架名称不能为空。");
                if (string.IsNullOrWhiteSpace(name)) return;
                name = name.Trim();
                if (!EnsureCurrentClass(group, ClassAction.RenameFolder)) return;
                RuleFolder liveFolder = group.RuleFolders?.Find(f => f != null && f.Id == folder.Id);
                if (liveFolder == null)
                {
                    _state.RaiseStatus("目标规则架已不存在，本次重命名已取消");
                    return;
                }
                if (name == liveFolder.Name)
                {
                    _state.RaiseStatus(ConfirmDialogText.UnchangedStatus("规则架名称"));
                    return;
                }
                if (!_state.PushUndo(ClassAction.RenameFolder)) return;
                liveFolder.Name = name;
                _state.MarkDirty();
                _state.RaiseSeatingChanged();
                RefreshRules();
                _state.RaiseStatus("已重命名规则架：" + name);
            });
        }

        private async void DeleteFolderAsync(RuleFolder folder)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.DeleteFolder, async () =>
            {
                ClassGroup group = _state.Class;
                if (folder == null || group == null) return;
                if (BlockedByReadOnly()) return;
                int ruleCount = CountRulesInFolder(folder.Id);
                int childCount = group.RuleFolders == null ? 0
                    : group.RuleFolders.Count(f => f.ParentId == folder.Id);
                if (!await ConfirmDestructiveAsync(ClassAction.DeleteFolder,
                    ConfirmDialogText.FolderDeleteConfirm(folder.Name, ruleCount, childCount), "删除")) return;
                if (!EnsureCurrentClass(group, ClassAction.DeleteFolder)) return;
                RuleFolder liveFolder = group.RuleFolders?.Find(f => f != null && f.Id == folder.Id);
                if (liveFolder == null)
                {
                    _state.RaiseStatus("目标规则架已不存在，本次删除已取消");
                    RefreshRules();
                    return;
                }

                if (!_state.PushUndo(ClassAction.DeleteFolder)) return;
                string parentId = liveFolder.ParentId ?? "";
                foreach (SeatingRule rule in group.Rules)
                    if (string.Equals(rule.FolderId, liveFolder.Id, StringComparison.Ordinal))
                        rule.FolderId = parentId;
                foreach (RuleFolder child in group.RuleFolders)
                    if (string.Equals(child.ParentId, liveFolder.Id, StringComparison.Ordinal))
                        child.ParentId = parentId;
                group.RuleFolders.Remove(liveFolder);
                _collapsedFolders.Remove(liveFolder.Id);
                _knownFolders.Remove(liveFolder.Id);
                _state.MarkDirty();
                _state.RaiseSeatingChanged();
                RefreshRules();
                _state.RaiseStatus("已删除规则架“" + liveFolder.Name + "”（规则已保留，可撤销）");
            });
        }

        private bool IsFolderInside(string folderId, string ancestorId)
        {
            List<RuleFolder> folders = _state.Class?.RuleFolders;
            if (folders == null || string.IsNullOrEmpty(folderId)) return false;
            HashSet<string> seen = [];
            RuleFolder current = folders.Find(f => f.Id == folderId);
            while (current != null && seen.Add(current.Id))
            {
                if (current.Id == ancestorId) return true;
                if (string.IsNullOrEmpty(current.ParentId)) break;
                current = folders.Find(f => f.Id == current.ParentId);
            }
            return false;
        }

        private List<RuleFolder> GetSortedFolders()
        {
            List<RuleFolder> folders = _state.Class?.RuleFolders;
            if (folders == null) return [];
            List<RuleFolder> sorted = folders.FindAll(f => f != null && !string.IsNullOrEmpty(f.Id));
            sorted.Sort((a, b) =>
            {
                int da = GetFolderDepth(a);
                int db = GetFolderDepth(b);
                return da != db ? da.CompareTo(db)
                    : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            return sorted;
        }

        private void FillMoveToFolderMenu(MenuFlyoutSubItem menu, string currentFolderId, string excludeFolderId = null)
        {
            List<RuleFolder> folders = GetSortedFolders();
            MenuFlyoutItem root = new()
            {
                Text = string.IsNullOrEmpty(currentFolderId) ? "根目录（当前位置）" : "根目录",
                IsEnabled = !string.IsNullOrEmpty(currentFolderId)
            };
            root.Click += (_, _) => { MoveToFolder(null); };
            menu.Items.Add(root);
            if (folders.Count > 0) menu.Items.Add(new MenuFlyoutSeparator());

            foreach (RuleFolder folder in folders)
            {
                if (!string.IsNullOrEmpty(excludeFolderId) && IsFolderInside(folder.Id, excludeFolderId)) continue;
                int depth = GetFolderDepth(folder);
                string indent = new('　', Math.Min(depth, 6));
                bool current = string.Equals(folder.Id, currentFolderId, StringComparison.Ordinal);
                MenuFlyoutItem item = new()
                {
                    Text = indent + folder.Name + (current ? "（当前位置）" : ""),
                    IsEnabled = !current
                };
                RuleFolder captured = folder;
                item.Click += (_, _) => { MoveToFolder(captured.Id); };
                menu.Items.Add(item);
            }

            void MoveToFolder(string folderId)
            {
                if (menu.Tag is SeatingRule rule) MoveRuleToFolder(rule, folderId);
                else if (menu.Tag is RuleFolder moving) MoveFolder(moving, folderId);
            }
        }

        private void MoveRuleToFolder(SeatingRule rule, string folderId)
        {
            folderId ??= "";
            if (rule == null) return;
            if (BlockedByReadOnly()) return;
            // 子规则在列表里跟随所属规则组显示，规则架只作用于顶层规则；
            // 直接写 FolderId 界面毫无变化，还会谎报“已移动”。
            if (rule.Id != null && _state.Class != null
                && RuleTree.GetParentGroups(_state.Class.Rules, rule.Id).Count > 0)
            {
                _state.RaiseStatus("“" + RuleTree.DisplayName(rule)
                    + "”是规则组内的子规则，位置跟随所属规则组；如需单独归类，请先设为独立生效");
                return;
            }
            string targetName = string.IsNullOrEmpty(folderId)
                ? "根目录"
                : _state.Class?.RuleFolders?.Find(f => f.Id == folderId)?.Name ?? "规则架";
            if (string.Equals(rule.FolderId ?? "", folderId, StringComparison.Ordinal))
            {
                // 菜单里“当前位置”是置灰的，但多选与键盘路径可能仍会走到这里：静默返回会让人以为没响应。
                _state.RaiseStatus(RuleShelfFeedback.MoveUnchangedStatus(targetName));
                return;
            }
            if (!_state.PushUndo(ClassAction.MoveRuleToFolder)) return;
            rule.FolderId = folderId;
            if (!string.IsNullOrEmpty(folderId)) _collapsedFolders.Remove(folderId);
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            _state.RaiseStatus("已将“" + RuleTree.DisplayName(rule) + "”移动到" + targetName);
        }

        private void MoveFolder(RuleFolder folder, string parentId)
        {
            parentId ??= "";
            if (folder == null) return;
            if (BlockedByReadOnly()) return;
            string parentName = string.IsNullOrEmpty(parentId)
                ? "顶层"
                : _state.Class?.RuleFolders?.Find(f => f.Id == parentId)?.Name ?? "规则架";
            if (string.Equals(folder.ParentId ?? "", parentId, StringComparison.Ordinal))
            {
                _state.RaiseStatus(RuleShelfFeedback.FolderMoveUnchangedStatus(parentName));
                return;
            }
            if (!string.IsNullOrEmpty(parentId) && IsFolderInside(parentId, folder.Id))
            {
                _state.RaiseStatus(RuleShelfFeedback.FolderMoveCycleStatus(folder.Name));
                return;
            }
            if (!_state.PushUndo(ClassAction.MoveFolder)) return;
            folder.ParentId = parentId;
            if (!string.IsNullOrEmpty(parentId)) _collapsedFolders.Remove(parentId);
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            _state.RaiseStatus(RuleShelfFeedback.FolderMovedStatus(folder.Name, parentName));
        }

        private List<SeatingRule> GetCheckedRules()
        {
            List<SeatingRule> result = [];
            if (_state.Class == null) return result;
            foreach (SeatingRule rule in _state.Class.Rules)
                if (rule != null && _multiChecked.Contains(rule.Id)) result.Add(rule);
            return result;
        }

        private void MultiCheck_Changed(object sender, RoutedEventArgs e)
        {
            if ((sender as CheckBox)?.Tag is not SeatingRule rule) return;
            if ((sender as CheckBox).IsChecked == true) _multiChecked.Add(rule.Id);
            else _multiChecked.Remove(rule.Id);
        }

        private void SetMultiSelectMode(bool enabled)
        {
            _multiSelectMode = enabled;
            if (!enabled) _multiChecked.Clear();
            RefreshRules();
            _state.RaiseStatus(enabled
                ? "多选模式已开启：勾选规则后右键可批量操作"
                : "多选模式已关闭");
        }

        private void MenuMultiSelect_Click(object sender, RoutedEventArgs e)
        {
            SetMultiSelectMode(!_multiSelectMode);
        }

        private void SelectAllVisibleRules()
        {
            foreach (SeatingRule rule in _flatRules) _multiChecked.Add(rule.Id);
            RefreshRules();
        }

        private void ClearCheckedRules()
        {
            _multiChecked.Clear();
            RefreshRules();
        }

        private void SetCheckedRulesEnabled(bool enabled)
        {
            if (BlockedByReadOnly()) return;
            List<SeatingRule> rules = GetCheckedRules();
            if (rules.Count == 0)
            {
                _state.RaiseStatus(RuleShelfFeedback.BatchReason(0));
                return;
            }
            if (UndoChangeGuard.RulesAlreadyAtEnabledState(rules, enabled))
            {
                _state.RaiseStatus(RuleShelfFeedback.BatchEnabledUnchangedStatus(enabled, rules.Count));
                return;
            }
            if (!_state.PushUndo(enabled ? ClassAction.BatchEnableRules : ClassAction.BatchDisableRules)) return;
            int changed = 0;
            foreach (SeatingRule rule in rules)
            {
                if (rule == null || rule.IsEnabled == enabled) continue;
                rule.IsEnabled = enabled;
                changed++;
            }
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            _state.RaiseStatus(RuleShelfFeedback.BatchEnabledStatus(enabled, rules.Count, changed));
        }

        private async void BatchDeleteChecked()
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.BatchDeleteRules, async () =>
            {
                if (BlockedByReadOnly()) return;
                ClassGroup group = _state.Class;
                List<SeatingRule> rules = GetCheckedRules();
                if (rules.Count == 0)
                {
                    _state.RaiseStatus(RuleShelfFeedback.BatchReason(0));
                    return;
                }
                if (group == null) return;
                if (!await ConfirmDestructiveAsync(ClassAction.BatchDeleteRules,
                    RuleShelfFeedback.BatchDeleteConfirm(group, rules), "删除")) return;
                if (!EnsureCurrentClass(group, ClassAction.BatchDeleteRules)) return;

                // 撤销/重做会替换规则对象，只保留按 Id 仍存在于当前列表中的活规则。
                List<SeatingRule> liveRules = [];
                HashSet<string> seenIds = new(StringComparer.Ordinal);
                foreach (SeatingRule rule in rules)
                {
                    if (rule == null) continue;
                    SeatingRule live = RuleTree.Find(group.Rules, rule.Id);
                    if (live != null && seenIds.Add(live.Id)) liveRules.Add(live);
                }
                if (liveRules.Count == 0)
                {
                    _state.RaiseStatus("所选规则已不存在，本次批量删除已取消");
                    RefreshRules();
                    return;
                }

                if (!_state.PushUndo(ClassAction.BatchDeleteRules)) return;
                foreach (SeatingRule rule in liveRules)
                {
                    List<string> childIds = rule.ChildRuleIds == null ? [] : [.. rule.ChildRuleIds];
                    group.Rules.Remove(rule);
                    foreach (SeatingRule other in group.Rules)
                        other.ChildRuleIds?.RemoveAll(id => id == rule.Id);
                    foreach (string id in childIds) RestoreChildUsage(id);
                    _multiChecked.Remove(rule.Id);
                }
                if (_editing != null && liveRules.Exists(r => r.Id == _editing.Id)) BeginNewRule();
                _state.MarkDirty();
                _state.RaiseSeatingChanged();
                RefreshRules();
                _state.RaiseStatus("已删除 " + liveRules.Count + " 条规则");
            });
        }

        private void AppendMultiSelectMenu(MenuFlyout flyout, SeatingRule contextRule)
        {
            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem toggle = new()
            {
                Text = _multiSelectMode ? "退出多选模式" : "进入多选模式（复选框）"
            };
            toggle.Click += (_, _) => { SetMultiSelectMode(!_multiSelectMode); };
            flyout.Items.Add(toggle);
            if (!_multiSelectMode) return;

            if (contextRule != null && !_multiChecked.Contains(contextRule.Id))
            {
                MenuFlyoutItem check = new() { Text = "勾选此规则" };
                check.Click += (_, _) =>
                {
                    _multiChecked.Add(contextRule.Id);
                    RefreshRules();
                };
                flyout.Items.Add(check);
            }

            MenuFlyoutItem selectAll = new() { Text = "全选当前显示的规则", IsEnabled = _flatRules.Count > 0 };
            ToolTipService.SetToolTip(selectAll, RuleShelfFeedback.SelectAllReason(_flatRules.Count));
            selectAll.Click += (_, _) => { SelectAllVisibleRules(); };
            flyout.Items.Add(selectAll);
            MenuFlyoutItem clear = new() { Text = "取消全部勾选", IsEnabled = _multiChecked.Count > 0 };
            ToolTipService.SetToolTip(clear, RuleShelfFeedback.ClearCheckedReason(_multiChecked.Count));
            clear.Click += (_, _) => { ClearCheckedRules(); };
            flyout.Items.Add(clear);

            List<SeatingRule> checkedRules = GetCheckedRules();
            string readOnlyNote = RuleShelfFeedback.GuardReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            MenuFlyoutSubItem batch = new()
            {
                Text = "批量操作（已勾选 " + checkedRules.Count + " 条）",
                // 只读态或一条都没勾选时，子菜单是灰的；原因写进悬停说明，不再只留一个灰菜单。
                IsEnabled = checkedRules.Count > 0 && readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(batch, RuleShelfFeedback.Compose(
                RuleShelfFeedback.BatchReason(checkedRules.Count), readOnlyNote));
            MenuFlyoutItem enable = new() { Text = "批量启用" };
            enable.Click += (_, _) => { SetCheckedRulesEnabled(true); };
            batch.Items.Add(enable);
            MenuFlyoutItem disable = new() { Text = "批量停用" };
            disable.Click += (_, _) => { SetCheckedRulesEnabled(false); };
            batch.Items.Add(disable);

            MenuFlyoutSubItem move = new() { Text = "批量移入规则架" };
            // 只有勾选的规则全都在同一位置时才标“当前位置”，跨规则架勾选时不误导单一归属。
            string currentFolder = null;
            if (checkedRules.Count > 0)
            {
                string first = checkedRules[0].FolderId ?? "";
                bool uniform = true;
                foreach (SeatingRule checkedRule in checkedRules)
                {
                    if (checkedRule != null
                        && !string.Equals(checkedRule.FolderId ?? "", first, StringComparison.Ordinal))
                    {
                        uniform = false;
                        break;
                    }
                }
                if (uniform) currentFolder = first;
            }
            bool atRoot = currentFolder != null && currentFolder.Length == 0;
            move.Tag = checkedRules;
            List<RuleFolder> folders = GetSortedFolders();
            MenuFlyoutItem root = new()
            {
                Text = atRoot ? "根目录（当前位置）" : "根目录",
                IsEnabled = !atRoot
            };
            root.Click += (_, _) => { BatchMoveCheckedToFolder(null); };
            move.Items.Add(root);
            if (folders.Count > 0) move.Items.Add(new MenuFlyoutSeparator());
            foreach (RuleFolder folder in folders)
            {
                int depth = GetFolderDepth(folder);
                string indent = new('　', Math.Min(depth, 6));
                bool current = currentFolder != null
                    && string.Equals(folder.Id, currentFolder, StringComparison.Ordinal);
                MenuFlyoutItem item = new()
                {
                    Text = indent + folder.Name + (current ? "（当前位置）" : ""),
                    IsEnabled = !current
                };
                RuleFolder captured = folder;
                item.Click += (_, _) => { BatchMoveCheckedToFolder(captured.Id); };
                move.Items.Add(item);
            }
            batch.Items.Add(move);

            batch.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem delete = new() { Text = "批量删除…" };
            delete.Click += (_, _) => { BatchDeleteChecked(); };
            batch.Items.Add(delete);
            flyout.Items.Add(batch);
        }

        private void BatchMoveCheckedToFolder(string folderId)
        {
            if (BlockedByReadOnly()) return;
            List<SeatingRule> checkedRules = GetCheckedRules();
            if (checkedRules.Count == 0)
            {
                _state.RaiseStatus(RuleShelfFeedback.BatchReason(0));
                return;
            }
            folderId ??= "";
            if (_state.Class == null) return;
            string targetName = string.IsNullOrEmpty(folderId)
                ? "根目录"
                : _state.Class?.RuleFolders?.Find(f => f.Id == folderId)?.Name ?? "规则架";
            // 规则架只决定顶层规则的位置，子规则跟随所属规则组显示，跳过以免写入无效的归属并谎报数量。
            List<SeatingRule> rules = [];
            int skipped = 0;
            foreach (SeatingRule rule in checkedRules)
            {
                if (rule == null) continue;
                if (rule.Id != null && RuleTree.GetParentGroups(_state.Class.Rules, rule.Id).Count > 0)
                {
                    skipped++;
                    continue;
                }
                rules.Add(rule);
            }
            if (rules.Count == 0)
            {
                _state.RaiseStatus(RuleShelfFeedback.BatchMoveAllChildrenStatus(skipped));
                return;
            }
            if (rules.TrueForAll(r => string.Equals(r.FolderId ?? "", folderId, StringComparison.Ordinal)))
            {
                _state.RaiseStatus(RuleShelfFeedback.BatchMoveUnchangedStatus(targetName, rules.Count));
                return;
            }
            if (!_state.PushUndo(ClassAction.BatchMoveRules)) return;
            int moved = 0;
            foreach (SeatingRule rule in rules)
            {
                if (string.Equals(rule.FolderId ?? "", folderId, StringComparison.Ordinal)) continue;
                rule.FolderId = folderId;
                moved++;
            }
            if (!string.IsNullOrEmpty(folderId)) _collapsedFolders.Remove(folderId);
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            _state.RaiseStatus(RuleShelfFeedback.BatchMoveStatus(targetName, checkedRules.Count, moved, skipped));
        }

        private void FolderItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if ((sender as ListViewItem)?.Tag is not RuleFolder folder) return;
            e.Handled = true;
            ListRules.SelectedItem = sender;
            ShowFolderContextMenu(sender as ListViewItem, folder, e.GetPosition(sender as ListViewItem));
        }

        private void ShowFolderContextMenu(ListViewItem item, RuleFolder folder, Windows.Foundation.Point position)
        {
            MenuFlyout flyout = new();
            // 规则架的增删改同样是写操作：只读态给出与工具栏一致的原因，而不是让人点下去没反应。
            string readOnlyNote = RuleShelfFeedback.GuardReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            MenuFlyoutItem newSub = new()
            {
                Text = "新建子规则架…",
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(newSub, RuleShelfFeedback.Compose(
                "在当前规则架里再建一层子规则架", readOnlyNote));
            newSub.Click += async (_, _) =>
            {
                await DialogHelper.RunGuardedAsync(DialogRoot, "新建子规则架",
                    () => CreateFolderAsync(folder));
            };
            flyout.Items.Add(newSub);

            MenuFlyoutItem rename = new()
            {
                Text = "重命名规则架…",
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(rename, RuleShelfFeedback.Compose(
                "修改当前规则架的名称（只改分组名称，不影响规则效果）", readOnlyNote));
            rename.Click += (_, _) => { RenameFolderAsync(folder); };
            flyout.Items.Add(rename);

            bool collapsed = _collapsedFolders.Contains(folder.Id);
            MenuFlyoutItem expand = new() { Text = collapsed ? "展开规则架" : "收起规则架" };
            expand.Click += (_, _) => { ToggleFolder(folder); };
            flyout.Items.Add(expand);

            MenuFlyoutSubItem move = new()
            {
                Text = "移动到其他规则架",
                Tag = folder,
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(move, RuleShelfFeedback.Compose(
                "把当前规则架连同其中的子规则架一起换个上级", readOnlyNote));
            FillMoveToFolderMenu(move, folder.ParentId ?? "", folder.Id);
            flyout.Items.Add(move);

            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem delete = new()
            {
                Text = "删除规则架…",
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(delete, RuleShelfFeedback.Compose(
                "只删除分组，架内规则会回到上一级继续生效", readOnlyNote));
            delete.Click += (_, _) => { DeleteFolderAsync(folder); };
            flyout.Items.Add(delete);
            flyout.ShowAt(item, position);
        }

        #endregion

        #region 列表按钮

        private async void BtnNewRule_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.NewRule, async () =>
            {
                ClassGroup group = _state.Class;
                if (group == null) return;
                if (!await ConfirmDiscardEditorAsync()) return;
                if (!ReferenceEquals(_state.Class, group)) return;
                BeginNewRule();
                QueueFocusEditorType();
            });
        }

        private void ListRules_DoubleTapped(object sender, Microsoft.UI.Xaml.Input.DoubleTappedRoutedEventArgs e)
        {
            // 双击空白不能沿用旧选择；切换规则统一由 SelectionChanged 确认未保存修改。
            ListViewItem item = Visuals.FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject);
            if (item == null || !(item.Tag is SeatingRule)) return;
            if (!item.IsSelected)
            {
                ListRules.SelectedItem = item;
                return;
            }
            SeatingRule rule = item.Tag as SeatingRule;
            if (_editing == null || _editing.Id != rule.Id) EditSelected();
        }

        private async void EditSelected()
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, "编辑规则", async () =>
            {
                ClassGroup group = _state.Class;
                SeatingRule rule = GetSelectedRule();
                if (rule == null || group == null)
                {
                    _state.RaiseStatus("请先选择一条规则");
                    return;
                }
                // 已经在编辑当前规则时保留尚未应用的内容，不能用双击将其静默重置。
                if (_editing != null && _editing.Id == rule.Id) return;
                if (!await ConfirmDiscardEditorAsync()) return;
                if (!ReferenceEquals(_state.Class, group)) return;
                SeatingRule liveRule = RuleTree.Find(group.Rules, rule.Id);
                if (liveRule == null)
                {
                    _state.RaiseStatus("该规则已不存在，本次编辑已取消");
                    RefreshRules();
                    return;
                }
                SelectRuleInList(liveRule);
                LoadRuleToEditor(liveRule);
            });
        }

        private async void BtnDuplicateRule_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.DuplicateRule, async () =>
            {
                if (BlockedByReadOnly()) return;
                SeatingRule source = GetSelectedRule();
                ClassGroup group = _state.Class;
                if (source == null || group == null) return;
                if (!await ConfirmDiscardEditorAsync()) return;
                if (!ReferenceEquals(_state.Class, group))
                {
                    _state.RaiseStatus(ClassDocumentFeedback.ClassSwitchedNote(ClassAction.DuplicateRule));
                    return;
                }
                SeatingRule liveSource = RuleTree.Find(group.Rules, source.Id);
                if (liveSource == null)
                {
                    _state.RaiseStatus("该规则已不存在，本次复制已取消");
                    RefreshRules();
                    return;
                }
                // 规则组要连同整棵子树深拷贝并重新映射 ChildRuleIds，
                // 否则副本只复制了外壳，仍与原规则组共用子规则，修改或删除会互相影响。
                List<SeatingRule> clones = RuleTree.CloneSubtree(group.Rules, liveSource);
                if (clones.Count == 0) return;
                SeatingRule copy = clones[0];
                // 连续复制同一条规则时 CloneSubtree 只会给一个固定的“X 副本”，列表里会出现两条同名；
                // 这里在插入前按列表显示名口径补序号，和保存新规则用同一套去重规则。
                copy.Name = RuleEditorFieldPolicy.NextCopyName(RuleTree.DisplayName(liveSource), group.Rules);
                int index = IndexOfRule(liveSource);
                if (index < 0 || index >= group.Rules.Count) index = group.Rules.Count - 1;
                if (!_state.PushUndo(ClassAction.DuplicateRule)) return;
                group.Rules.InsertRange(index + 1, clones);
                _state.MarkDirty();
                _state.RaiseSeatingChanged();
                RefreshRules();
                SelectRuleInList(copy);
                LoadRuleToEditor(copy);
                QueueFocusRuleList();
                // 列表内的深拷贝不是复制到剪贴板，点名“副本”与新名字，避免与跨班“复制规则”混成一件事。
                _state.RaiseStatus(clones.Count > 1
                    ? ClassDocumentFeedback.CopyStatus(CopyObject.RuleGroupCopy, copy.Name
                        + "（含 " + (clones.Count - 1) + " 条子规则）")
                    : ClassDocumentFeedback.CopyStatus(CopyObject.RuleCopy, copy.Name));
            });
        }

        // ==================== 跨班复制与规则预设 ====================

        private void MoreRulesMenu_Opening(object sender, object e)
        {
            FillPresetMenu(MenuPresets);
            string readOnlyNote = RuleShelfFeedback.GuardReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            bool canPaste = _state.Class != null && !_pasteBusy && readOnlyNote.Length == 0;
            MenuCopyRules.IsEnabled = GetSelectedRule() != null;
            MenuPasteRules.IsEnabled = canPaste;
            ToolTipService.SetToolTip(MenuCopyRules, RuleShelfFeedback.CopyTreeReason(GetSelectedRule() != null));
            ToolTipService.SetToolTip(MenuPasteRules, RuleShelfFeedback.Compose(
                RuleShelfFeedback.PasteReason(_state.Class != null, _pasteBusy), readOnlyNote));
        }

        private void FillPresetMenu(MenuFlyoutSubItem menu)
        {
            menu.Items.Clear();
            // 预设会写入当前班级的规则列表，与其余写动作同样受只读态约束（更多菜单与规则右键菜单同一判定）。
            string readOnlyNote = RuleShelfFeedback.GuardReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            foreach (RulePreset preset in RulePresets.All())
            {
                RulePreset captured = preset;
                MenuFlyoutItem item = new()
                {
                    Text = captured.Name,
                    IsEnabled = readOnlyNote.Length == 0
                };
                string baseTip = captured.Description ?? "";
                if (readOnlyNote.Length > 0)
                {
                    ToolTipService.SetToolTip(item, RuleShelfFeedback.Compose(
                        baseTip.Length == 0 ? "把该预设的规则加入当前班级（可撤销）" : baseTip, readOnlyNote));
                }
                else if (!string.IsNullOrEmpty(baseTip))
                {
                    ToolTipService.SetToolTip(item, baseTip);
                }
                AutomationProperties.SetName(item, "应用预设：" + captured.Name);
                item.Click += (_, _) => { ApplyPreset(captured); };
                menu.Items.Add(item);
            }
        }

        private void MenuCopyRules_Click(object sender, RoutedEventArgs e)
        {
            SeatingRule rule = GetSelectedRule();
            if (rule == null || _state.Class == null)
            {
                _state.RaiseStatus("请先选择要复制的规则");
                return;
            }
            List<SeatingRule> collect = [];
            CollectSubtree(rule, collect);
            string json = CrossClassClipboard.BuildJson(collect, null);
            if (ClipboardHelper.SetText(json))
                _state.RaiseStatus(ClassDocumentFeedback.CopyStatus(CopyObject.CrossClassRules,
                    collect.Count + " 条，可在其他班级的规则页“粘贴规则”"));
            else
                _state.RaiseStatus(ClassDocumentFeedback.CopyFailed(CopyObject.CrossClassRules));
        }

        private void CollectSubtree(SeatingRule rule, List<SeatingRule> list)
        {
            if (rule == null || list.Contains(rule)) return;
            list.Add(rule);
            if (rule.ChildRuleIds == null || _state.Class == null) return;
            foreach (string id in rule.ChildRuleIds)
            {
                SeatingRule child = RuleTree.Find(_state.Class.Rules, id);
                if (child != null) CollectSubtree(child, list);
            }
        }

        private async void MenuPasteRules_Click(object sender, RoutedEventArgs e)
        {
            if (_state.Class == null)
            {
                _state.RaiseStatus(WorkflowText.NoClassStatus);
                return;
            }
            if (_pasteBusy)
            {
                _state.RaiseStatus("正在粘贴规则，请稍候");
                return;
            }
            // 只读态不去读剪贴板、也不弹确认框，理由与入口置灰说明同一句话。
            if (BlockedByReadOnly()) return;
            _pasteBusy = true;
            try
            {
                await PasteRulesCoreAsync();
            }
            catch (Exception ex)
            {
                CrashLog.Note("MenuPasteRules", ex.ToString());
                _state.RaiseStatus("粘贴规则失败：" + UserErrorText.Describe(ex, ClassAction.PasteRule));
            }
            finally
            {
                _pasteBusy = false;
            }
        }

        private async Task PasteRulesCoreAsync()
        {
            ClassGroup group = _state.Class;
            if (group == null) return;
            string text = null;
            string clipboardError = null;
            try
            {
                DataPackageView view = Clipboard.GetContent();
                if (view.Contains(StandardDataFormats.Text)) text = await view.GetTextAsync();
            }
            catch (Exception ex)
            {
                CrashLog.Note("PasteRules.Clipboard", ex.ToString());
                clipboardError = UserErrorText.Describe(ex, "读取剪贴板");
            }
            if (clipboardError != null)
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, ClassAction.PasteRule,
                    "读取剪贴板失败：" + clipboardError);
                return;
            }
            RuleTransferPackage package = CrossClassClipboard.Read(text);
            if (package == null || package.Rules.Count == 0)
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, ClassAction.PasteRule,
                    "剪贴板中没有可识别的规则数据。请先在另一班级的规则页使用“更多 → 复制规则（含子规则）”。");
                return;
            }
            if (!EnsureCurrentClass(group, ClassAction.PasteRule)) return;

            List<string> warnings = [];
            HashSet<string> studentIds = new(StringComparer.Ordinal);
            foreach (Student student in group.Students)
            {
                if (student != null && !string.IsNullOrEmpty(student.Id)) studentIds.Add(student.Id);
            }
            HashSet<string> folderIds = new(StringComparer.Ordinal);
            if (group.RuleFolders != null)
                foreach (RuleFolder folder in group.RuleFolders)
                    if (folder != null && !string.IsNullOrEmpty(folder.Id)) folderIds.Add(folder.Id);
            List<SeatingRule> imported = CrossClassClipboard.ImportRules(package.Rules, studentIds, warnings, folderIds);
            if (imported.Count == 0)
            {
                await DialogHelper.ShowMessageAsync(DialogRoot, ClassAction.PasteRule, "没有可导入的规则。");
                return;
            }

            StringBuilder sb = new();
            sb.Append("将导入 ").Append(imported.Count).Append(" 条规则：");
            int shown = 0;
            foreach (SeatingRule rule in imported)
            {
                if (shown >= 6)
                {
                    sb.Append(" 等…");
                    break;
                }
                sb.Append(shown == 0 ? "" : "、").Append(RuleTree.DisplayName(rule));
                shown++;
            }
            if (warnings.Count > 0)
            {
                sb.Append("\n\n注意：");
                foreach (string warning in warnings) sb.Append("\n• ").Append(warning);
            }
            bool ok = await DialogHelper.ConfirmAsync(DialogRoot, ClassAction.PasteRule, sb.ToString(), "导入");
            if (!ok) return;
            if (!EnsureCurrentClass(group, ClassAction.PasteRule)) return;
            // 粘贴后列表选中新导入规则并加载到编辑器；若当前有未应用草稿，先确认放弃，
            // 避免编辑器仍停留在旧规则而列表显示新规则。
            if (!await ConfirmDiscardEditorAsync()) return;
            if (!EnsureCurrentClass(group, ClassAction.PasteRule)) return;

            if (!_state.PushUndo(ClassAction.PasteRule)) return;
            group.Rules.AddRange(imported);
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            SeatingRule firstImported = imported[0];
            SelectRuleInList(firstImported);
            LoadRuleToEditor(firstImported);
            QueueFocusRuleList();
            _state.RaiseStatus("已粘贴 " + imported.Count + " 条规则");
        }

        private async void ApplyPreset(RulePreset preset)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.ApplyRulePreset, async () =>
            {
                ClassGroup group = _state.Class;
                if (group == null || preset == null) return;
                if (BlockedByReadOnly()) return;
                if (!await ConfirmDiscardEditorAsync()) return;
                if (!EnsureCurrentClass(group, ClassAction.ApplyRulePreset)) return;
                StringBuilder sb = new();
                sb.Append(preset.Description).Append("\n\n包含 ").Append(preset.Rules.Count).Append(" 条规则：");
                for (int i = 0; i < preset.Rules.Count; i++)
                {
                    sb.Append(i == 0 ? "" : "、").Append(RuleTree.DisplayName(preset.Rules[i]));
                }
                sb.Append("\n\n选择“追加”保留现有规则（只跳过当前已启用且独立生效的等价规则；已停用或仅作子规则的不算重复）；选择“清空后替换”会先删除当前全部规则。");
                // 预设只换规则、不动规则架：不说明的话，按“替换”字面意思操作的人会以为空架也会被清掉。
                int folderCount = group.RuleFolders?.Count ?? 0;
                sb.Append(RuleShelfFeedback.PresetReplaceNote(folderCount));

                ContentDialog dialog = new()
                {
                    XamlRoot = DialogRoot,
                    Title = "应用预设：" + preset.Name,
                    Content = new TextBlock { Text = sb.ToString(), TextWrapping = TextWrapping.Wrap, MaxWidth = 520 },
                    PrimaryButtonText = "追加",
                    SecondaryButtonText = "清空后替换",
                    CloseButtonText = "取消",
                    // 清空后替换是破坏性操作：用危险按钮样式提示，并让默认按钮落在取消上。
                    SecondaryButtonStyle = Application.Current.Resources["DangerButtonStyle"] as Style,
                    DefaultButton = ContentDialogButton.Close
                };
                string presetError = null;
                ContentDialogResult result = await DialogHelper.ShowAsync(dialog,
                    (string message) => { presetError = message; });
                if (result == ContentDialogResult.None)
                {
                    if (!string.IsNullOrEmpty(presetError))
                        _state.RaiseStatus("无法显示预设对话框：" + presetError);
                    return;
                }
                if (!EnsureCurrentClass(group, ClassAction.ApplyRulePreset)) return;

                bool replace = result == ContentDialogResult.Secondary;
                List<SeatingRule> toAdd = RulePresetApplicator.Instantiate(
                    preset.Rules, group.Rules, replace, out int skippedDuplicates);
                if (!replace && toAdd.Count == 0)
                {
                    _state.RaiseStatus("预设“" + preset.Name + "”中的规则已存在，未重复添加");
                    return;
                }
                if (!_state.PushUndo(ClassAction.ApplyRulePreset)) return;
                if (replace) group.Rules.Clear();
                group.Rules.AddRange(toAdd);
                _editing = null;
                BeginNewRule();
                _state.MarkDirty();
                _state.RaiseSeatingChanged();
                RefreshRules();
                QueueFocusRuleList();
                string message = "已" + (replace ? "应用" : "追加") + "预设“" + preset.Name + "”";
                if (replace) message += RuleShelfFeedback.PresetReplacedStatus(folderCount);
                if (skippedDuplicates > 0) message += "（跳过 " + skippedDuplicates + " 条重复规则）";
                message += "，可用 Ctrl+Z 撤销";
                _state.RaiseStatus(message);
            });
        }

        private async void BtnDeleteRule_Click(object sender, RoutedEventArgs e)
        {
            await DialogHelper.RunGuardedAsync(DialogRoot, ClassAction.DeleteRule, async () =>
            {
                if (BlockedByReadOnly()) return;
                ClassGroup group = _state.Class;
                SeatingRule rule = GetSelectedRule();
                if (rule == null || group == null)
                {
                    _state.RaiseStatus("请先选择一条规则");
                    return;
                }
                // 删除规则组不会连带删掉子规则，删除子规则会让上级规则组减员：
                // 过去确认框只说“可撤销”，用户在结果列表里才发现规则还在/规则组空了。
                RuleShelfFeedback.RuleDeleteImpact impact = RuleShelfFeedback.AnalyzeRuleDelete(group, rule);
                if (!await ConfirmDestructiveAsync(ClassAction.DeleteRule,
                    RuleShelfFeedback.DeleteRuleConfirm(RuleTree.DisplayName(rule), impact), "删除")) return;
                if (!EnsureCurrentClass(group, ClassAction.DeleteRule)) return;
                // 等待确认期间可能撤销/重做，原引用不再是当前规则列表中的对象。
                SeatingRule liveRule = RuleTree.Find(group.Rules, rule.Id);
                if (liveRule == null)
                {
                    _state.RaiseStatus("该规则已不存在，本次删除已取消");
                    RefreshRules();
                    return;
                }

                List<string> childIds = liveRule.ChildRuleIds == null
                    ? [] : [.. liveRule.ChildRuleIds];

                if (!_state.PushUndo(ClassAction.DeleteRule)) return;
                group.Rules.Remove(liveRule);
                foreach (SeatingRule other in group.Rules)
                {
                    other.ChildRuleIds?.RemoveAll(id => id == liveRule.Id);
                }
                // 组合被删除后，原先只随它生效的子规则恢复为独立规则
                foreach (string id in childIds) RestoreChildUsage(id);
                if (_editing != null && _editing.Id == liveRule.Id) BeginNewRule();
                _state.MarkDirty();
                _state.RaiseSeatingChanged();
                RefreshRules();
                QueueFocusRuleList(true);
                _state.RaiseStatus("已删除规则：" + RuleTree.DisplayName(liveRule) + "（可撤销）");
            });
        }

        private void BtnMoveUp_Click(object sender, RoutedEventArgs e)
        {
            if (BlockedByReadOnly()) return;
            bool sortedView = CboSortRules.SelectedIndex != 0;
            string sortMode = CboSortRules.SelectedIndex == 1 ? "按优先级"
                : (CboSortRules.SelectedIndex == 2 ? "按名称" : "");
            SeatingRule rule = GetSelectedRule();
            if (rule == null || _state.Class == null)
            {
                _state.RaiseStatus("请先选择一条规则");
                return;
            }
            List<SeatingRule> siblings = GetRuleSiblings(rule);
            int index = siblings.IndexOf(rule);
            bool neighbourVisible = IsMoveNeighbourVisible(siblings, index, -1);
            if (!InteractionPolicy.CanMoveRuleUp(index, sortedView, neighbourVisible))
            {
                // 置灰原因、悬停说明与这里的拦截语取自同一句话。
                string note = RuleShelfFeedback.MoveBlockedNote(true, sortedView, sortMode, index,
                    siblings.Count, neighbourVisible);
                if (note.Length > 0) _state.RaiseStatus(note);
                return;
            }
            if (!RuleTree.CanMoveSibling(_state.Class.Rules, _state.Class.RuleFolders, rule, -1)) return;
            if (!_state.PushUndo(ClassAction.MoveRuleUp)) return;
            if (!RuleTree.MoveSibling(_state.Class.Rules, _state.Class.RuleFolders, rule, -1)) return;
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            SelectRuleInList(rule);
        }

        private void BtnMoveDown_Click(object sender, RoutedEventArgs e)
        {
            if (BlockedByReadOnly()) return;
            bool sortedView = CboSortRules.SelectedIndex != 0;
            string sortMode = CboSortRules.SelectedIndex == 1 ? "按优先级"
                : (CboSortRules.SelectedIndex == 2 ? "按名称" : "");
            SeatingRule rule = GetSelectedRule();
            if (rule == null || _state.Class == null)
            {
                _state.RaiseStatus("请先选择一条规则");
                return;
            }
            List<SeatingRule> siblings = GetRuleSiblings(rule);
            int index = siblings.IndexOf(rule);
            bool neighbourVisible = IsMoveNeighbourVisible(siblings, index, 1);
            if (!InteractionPolicy.CanMoveRuleDown(index, siblings.Count, sortedView, neighbourVisible))
            {
                string note = RuleShelfFeedback.MoveBlockedNote(false, sortedView, sortMode, index,
                    siblings.Count, neighbourVisible);
                if (note.Length > 0) _state.RaiseStatus(note);
                return;
            }
            if (!RuleTree.CanMoveSibling(_state.Class.Rules, _state.Class.RuleFolders, rule, 1)) return;
            if (!_state.PushUndo(ClassAction.MoveRuleDown)) return;
            if (!RuleTree.MoveSibling(_state.Class.Rules, _state.Class.RuleFolders, rule, 1)) return;
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            SelectRuleInList(rule);
        }

        private void BtnMakeStandalone_Click(object sender, RoutedEventArgs e)
        {
            if (BlockedByReadOnly()) return;
            SeatingRule rule = GetSelectedRule();
            if (rule == null || _state.Class == null)
            {
                _state.RaiseStatus("请先选择一条规则");
                return;
            }
            if (UndoChangeGuard.RuleAlreadyStandalone(_state.Class, rule))
            {
                // 与按钮置灰原因同一句话（过去一处说“已经是独立规则”，一处说“已独立生效”）。
                _state.RaiseStatus(RuleShelfFeedback.StandaloneBlockedNote(true));
                return;
            }
            // 只改 Usage 不够：RuleEngine 仍会把它当作某个组合的子规则，必须从所有上级规则组里移除
            if (!_state.PushUndo(ClassAction.MakeRuleStandalone)) return;
            foreach (SeatingRule parent in RuleTree.GetParentGroups(_state.Class.Rules, rule.Id))
            {
                parent.ChildRuleIds?.Remove(rule.Id);
            }
            rule.Usage = RuleUsage.Standalone;
            if (_editing != null && _editing.Id == rule.Id)
            {
                _suppress = true;
                CboUsage.SelectedIndex = 0;
                _suppress = false;
                UpdateHierarchyInfo();
            }
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            SelectRuleInList(rule);
            _state.RaiseStatus("已设为独立生效");
        }

        #endregion

        #region 搜索 / 排序 / 右键菜单

        public void FocusSearch()
        {
            TxtRuleSearch.Focus(FocusState.Programmatic);
            TxtRuleSearch.SelectAll();
        }

        private void RuleSearch_TextChanged(object sender, TextChangedEventArgs e)
        {
            BtnClearRuleSearch.Visibility = string.IsNullOrEmpty(TxtRuleSearch.Text)
                ? Visibility.Collapsed : Visibility.Visible;
            if (!_initialized || _suppress) return;
            // 快速输入时合并刷新，避免每敲一个字都重建规则列表。
            _searchTimer?.Start();
        }

        private void BtnClearRuleSearch_Click(object sender, RoutedEventArgs e)
        {
            TxtRuleSearch.Text = "";
            TxtRuleSearch.Focus(FocusState.Programmatic);
        }

        private void RuleSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_initialized || _suppress) return;
            RefreshRules();
        }

        private void BtnClearRuleFilters_Click(object sender, RoutedEventArgs e)
        {
            if (!BtnClearRuleFilters.IsEnabled) return;
            _suppress = true;
            TxtRuleSearch.Text = "";
            CboFilter.SelectedIndex = 0;
            CboTypeFilter.SelectedIndex = 0;
            _suppress = false;
            BtnClearRuleSearch.Visibility = Visibility.Collapsed;
            RefreshRules();
            _state.RaiseStatus("已清除规则筛选条件");
        }

        private void ToggleRuleEnabled(SeatingRule rule)
        {
            if (rule == null) return;
            if (BlockedByReadOnly()) return;
            if (!_state.PushUndo(rule.IsEnabled ? ClassAction.DisableRule : ClassAction.EnableRule)) return;
            rule.IsEnabled = !rule.IsEnabled;
            _state.MarkDirty();
            _state.RaiseSeatingChanged();
            RefreshRules();
            SelectRuleInList(rule);
            _state.RaiseStatus((rule.IsEnabled ? "已启用规则：" : "已停用规则：") + RuleTree.DisplayName(rule));
        }

        private void RuleItem_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            ListViewItem item = sender as ListViewItem;
            SeatingRule rule = item == null ? null : item.Tag as SeatingRule;
            if (item == null || rule == null) return;
            e.Handled = true;
            if (!item.IsSelected) ListRules.SelectedItem = item;
            ShowRuleContextMenu(item, rule, e.GetPosition(item));
        }

        private void ShowRuleContextMenu(ListViewItem item, SeatingRule rule, Windows.Foundation.Point position)
        {
            MenuFlyout flyout = new();
            List<SeatingRule> siblings = GetRuleSiblings(rule);
            int ruleIndex = siblings.IndexOf(rule);
            int ruleCount = siblings.Count;

            MenuFlyoutItem edit = new() { Text = "编辑此规则" };
            edit.Click += (_, _) => { EditSelected(); };
            flyout.Items.Add(edit);

            // 右键菜单里的启停与工具栏复选框同一动作，只读态要给出同样的拦截说明而不是灰着不解释。
            string readOnlyNote = RuleShelfFeedback.GuardReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            MenuFlyoutItem toggle = new()
            {
                Text = rule.IsEnabled ? "停用此规则" : "启用此规则",
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(toggle, RuleShelfFeedback.Compose(
                rule.IsEnabled ? "停用该规则（停用后不参与评分）" : "启用该规则", readOnlyNote));
            toggle.Click += (_, _) => { ToggleRuleEnabled(rule); };
            flyout.Items.Add(toggle);

            if (RuleTree.IsCompositeRule(rule))
            {
                bool collapsed = _collapsedGroups.Contains(rule.Id);
                MenuFlyoutItem expand = new() { Text = collapsed ? "展开子规则" : "收起子规则" };
                expand.Click += (_, _) =>
                {
                    if (_collapsedGroups.Contains(rule.Id)) _collapsedGroups.Remove(rule.Id);
                    else _collapsedGroups.Add(rule.Id);
                    RefreshRules();
                };
                flyout.Items.Add(expand);
            }

            flyout.Items.Add(new MenuFlyoutSeparator());

            MenuFlyoutItem duplicate = new()
            {
                Text = "复制此规则",
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(duplicate, RuleShelfFeedback.Compose(
                "复制当前规则（规则组会连同子规则一起复制）", readOnlyNote));
            duplicate.Click += (_, _) => { BtnDuplicateRule_Click(null, null); };
            flyout.Items.Add(duplicate);

            MenuFlyoutItem copyTree = new() { Text = "复制规则（含子规则）到剪贴板" };
            ToolTipService.SetToolTip(copyTree, RuleShelfFeedback.CopyTreeReason(true));
            copyTree.Click += (_, _) => { MenuCopyRules_Click(null, null); };
            flyout.Items.Add(copyTree);

            MenuFlyoutItem paste = new()
            {
                Text = ClassActions.Name(ClassAction.PasteRule),
                IsEnabled = _state.Class != null && !_pasteBusy && readOnlyNote.Length == 0
            };
            // 与“更多”菜单里的粘贴项共用同一套说法（过去右键菜单只是灰着，不说明为什么）。
            ToolTipService.SetToolTip(paste, RuleShelfFeedback.Compose(
                RuleShelfFeedback.PasteReason(_state.Class != null, _pasteBusy), readOnlyNote));
            paste.Click += (_, _) => { MenuPasteRules_Click(null, null); };
            flyout.Items.Add(paste);

            MenuFlyoutSubItem presets = new() { Text = ClassActions.Name(ClassAction.ApplyRulePreset) };
            FillPresetMenu(presets);
            flyout.Items.Add(presets);

            bool sortedView = CboSortRules.SelectedIndex != 0;
            bool upVisible = IsMoveNeighbourVisible(siblings, ruleIndex, -1);
            bool downVisible = IsMoveNeighbourVisible(siblings, ruleIndex, 1);
            string sortMode = CboSortRules.SelectedIndex == 1 ? "按优先级"
                : (CboSortRules.SelectedIndex == 2 ? "按名称" : "");
            MenuFlyoutItem moveUp = new()
            {
                Text = "上移",
                IsEnabled = readOnlyNote.Length == 0
                    && InteractionPolicy.CanMoveRuleUp(ruleIndex, sortedView, upVisible)
            };
            // 说明与工具栏按钮逐字同源：包括边界处的“已在同级规则最上方”和“先清除筛选”的后半句。
            ToolTipService.SetToolTip(moveUp, RuleShelfFeedback.Compose(
                RuleShelfFeedback.MoveReason(true, true, sortedView, sortMode, ruleIndex, ruleCount, upVisible),
                readOnlyNote));
            moveUp.Click += (_, _) => { BtnMoveUp_Click(null, null); };
            flyout.Items.Add(moveUp);

            MenuFlyoutItem moveDown = new()
            {
                Text = "下移",
                IsEnabled = readOnlyNote.Length == 0
                    && InteractionPolicy.CanMoveRuleDown(ruleIndex, ruleCount, sortedView, downVisible)
            };
            ToolTipService.SetToolTip(moveDown, RuleShelfFeedback.Compose(
                RuleShelfFeedback.MoveReason(false, true, sortedView, sortMode, ruleIndex, ruleCount, downVisible),
                readOnlyNote));
            moveDown.Click += (_, _) => { BtnMoveDown_Click(null, null); };
            flyout.Items.Add(moveDown);

            List<SeatingRule> parents = _state.Class == null
                ? []
                : RuleTree.GetParentGroups(_state.Class.Rules, rule.Id);
            // “设为独立生效”的判定与工具栏共用 UndoChangeGuard，说明共用同一句话（过去右键菜单灰着不给原因）。
            bool alreadyStandalone = UndoChangeGuard.RuleAlreadyStandalone(_state.Class, rule);
            MenuFlyoutItem standalone = new()
            {
                Text = "设为独立生效",
                IsEnabled = readOnlyNote.Length == 0 && !alreadyStandalone
            };
            ToolTipService.SetToolTip(standalone, RuleShelfFeedback.Compose(
                RuleShelfFeedback.StandaloneReason(true, alreadyStandalone), readOnlyNote));
            standalone.Click += (_, _) => { BtnMakeStandalone_Click(null, null); };
            flyout.Items.Add(standalone);

            if (parents.Count > 0)
            {
                MenuFlyoutItem goParent = new() { Text = ClassActions.Name(ClassAction.OpenOwningFolder) };
                goParent.Click += (_, _) => { BtnGoParent_Click(null, null); };
                flyout.Items.Add(goParent);
            }

            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem delete = new()
            {
                Text = "删除此规则…",
                IsEnabled = readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(delete, RuleShelfFeedback.Compose(
                "删除当前规则（可撤销）", readOnlyNote));
            delete.Click += (_, _) => { BtnDeleteRule_Click(null, null); };
            flyout.Items.Add(delete);

            MenuFlyoutSubItem moveToFolder = new()
            {
                Text = "移入规则架",
                Tag = rule,
                IsEnabled = parents.Count == 0 && readOnlyNote.Length == 0
            };
            ToolTipService.SetToolTip(moveToFolder, RuleShelfFeedback.Compose(
                parents.Count > 0
                    ? "子规则的位置跟随所属规则组；请先设为独立生效，再移入规则架"
                    : "把当前规则放进某个规则架，或移回根目录",
                readOnlyNote));
            FillMoveToFolderMenu(moveToFolder, rule.FolderId ?? "");
            flyout.Items.Add(moveToFolder);

            AppendMultiSelectMenu(flyout, rule);
            flyout.ShowAt(item, position);
        }

        private void ListRules_RightTapped(object sender, RightTappedRoutedEventArgs e)
        {
            if (Visuals.FindAncestor<ListViewItem>(e.OriginalSource as DependencyObject) != null) return;
            e.Handled = true;
            ShowRulesEmptyAreaMenu(e.GetPosition(ListRules));
        }

        private void ListRules_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (!_initialized) return;
            if (KeyboardAccess.IsContextMenuKey(e))
            {
                e.Handled = true;
                ShowRuleKeyboardContextMenu();
                return;
            }
            if (e.Key != VirtualKey.Enter && e.Key != VirtualKey.F2) return;
            FrameworkElement focused = null;
            try { focused = FocusManager.GetFocusedElement(XamlRoot) as FrameworkElement; } catch { }
            if (focused is CheckBox || focused is Button) return;
            ListViewItem item = ListRules.SelectedItem as ListViewItem;
            if (item == null) return;
            if (item.Tag is RuleFolder folder)
            {
                e.Handled = true;
                if (e.Key == VirtualKey.Enter) ToggleFolder(folder);
                else RenameFolderAsync(folder);
                return;
            }
            if (item.Tag is SeatingRule)
            {
                e.Handled = true;
                if (!item.IsSelected)
                {
                    ListRules.SelectedItem = item;
                    return;
                }
                EditSelected();
            }
        }

        private void ShowRuleKeyboardContextMenu()
        {
            if (ListRules.SelectedItem is ListViewItem item)
            {
                var position = new Windows.Foundation.Point(8, Math.Max(8, item.ActualHeight / 2));
                if (item.Tag is RuleFolder folder)
                {
                    ShowFolderContextMenu(item, folder, position);
                    return;
                }
                if (item.Tag is SeatingRule rule)
                {
                    ShowRuleContextMenu(item, rule, position);
                    return;
                }
            }
            ShowRulesEmptyAreaMenu(new Windows.Foundation.Point(8, 8));
        }

        private void ShowRulesEmptyAreaMenu(Windows.Foundation.Point position)
        {
            MenuFlyout flyout = new();
            MenuFlyoutItem newRule = new() { Text = "新增规则" };
            newRule.Click += (_, _) => { BtnNewRule_Click(null, null); };
            flyout.Items.Add(newRule);
            MenuFlyoutItem newGroup = new() { Text = "新建规则组" };
            newGroup.Click += (_, _) => { BtnNewGroup_Click(null, null); };
            flyout.Items.Add(newGroup);
            string shelfNote = RuleShelfFeedback.GuardReason(_state.Class != null,
                _state.IsPresentationMode, _state.IsArranging);
            MenuFlyoutItem newFolder = new() { Text = ClassActions.Name(ClassAction.NewFolder), IsEnabled = shelfNote.Length == 0 };
            ToolTipService.SetToolTip(newFolder, RuleShelfFeedback.Compose(
                "新建一个顶层规则架，只影响列表归类，不改变规则效果", shelfNote));
            newFolder.Click += (_, _) => { BtnNewFolder_Click(null, null); };
            flyout.Items.Add(newFolder);
            AppendMultiSelectMenu(flyout, null);
            flyout.Items.Add(new MenuFlyoutSeparator());
            MenuFlyoutItem clear = new()
            {
                Text = "清除搜索与筛选",
                IsEnabled = IsFiltering
            };
            ToolTipService.SetToolTip(clear, RuleShelfFeedback.ClearFilterReason(IsFiltering));
            clear.Click += (_, _) => { BtnClearRuleFilters_Click(null, null); };
            flyout.Items.Add(clear);

            flyout.ShowAt(ListRules, position);
        }

        #endregion
    }
}
