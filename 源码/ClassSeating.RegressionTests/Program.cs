using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using ClassSeating.Models;
using ClassSeating.Services;
using ClassSeating.WinUI.Helpers;
using ClassSeating.WinUI.Models;
using ClassSeating.WinUI.Services;

internal static class Program
{
    private static readonly string TempRoot = Path.Combine(Path.GetTempPath(),
        "ClassSeating.RegressionTests", Guid.NewGuid().ToString("N"));

    private static int Main(string[] args)
    {
        if (args.Length > 0 && string.Equals(args[0], "--benchmark", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunCli(args);
        if (args.Length > 0 && string.Equals(args[0], "--diagnose-quality", StringComparison.OrdinalIgnoreCase))
            return SeatingQualityDiagnostics.Run();
        if (args.Length > 0 && string.Equals(args[0], "--diagnose-large-class", StringComparison.OrdinalIgnoreCase))
            return SeatingLargeClassDiagnostics.Run(args.Length > 1 ? args[1] : null);
        if (args.Length > 0 && string.Equals(args[0], "--profile-rule-scale", StringComparison.OrdinalIgnoreCase))
            return RuleScaleProfile.Run(args.Length > 1 ? args[1] : null);
        if (args.Length > 0 && string.Equals(args[0], "--profile-stats-scale", StringComparison.OrdinalIgnoreCase))
            return StatsScaleProfile.Run(args.Length > 1 ? args[1] : null);
        if (args.Length > 0 && string.Equals(args[0], "--profile-startup-chain", StringComparison.OrdinalIgnoreCase))
            return StartupChainProfile.Run(args.Length > 1 ? args[1] : null);
        if (args.Length > 0 && string.Equals(args[0], "--benchmark-60x60", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunFull60Cli();
        if (args.Length > 0 && string.Equals(args[0], "--profile-sort-60x60", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunSortRuleProfileCli();
        if (args.Length > 0 && string.Equals(args[0], "--profile-ui-3600", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunUiScaleProfileCli();
        if (args.Length > 0 && string.Equals(args[0], "--profile-student-list", StringComparison.OrdinalIgnoreCase))
            return ProfileStudentList();
        if (args.Length > 0 && string.Equals(args[0], "--profile-student-seat-3600", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunStudentSeatProfileCli();
        if (args.Length > 0 && string.Equals(args[0], "--profile-scale-3600", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunScaleProfileCli();
        if (args.Length > 0 && string.Equals(args[0], "--profile-snapshot-3600", StringComparison.OrdinalIgnoreCase))
            return SeatingBenchmark.RunSnapshotLayoutProfileCli();
        Directory.CreateDirectory(TempRoot);
        string filter = args.Length > 0 ? args[0] : null;
        var tests = new List<KeyValuePair<string, Action>>
        {
            Test("文件正常往返", FileRoundTrip),
            Test("座位表学生ID含分隔符往返", SeatIdWithDelimitersRoundTrip),
            Test("保存备份轮换与占用失败保护", SaveBackupRotationAndLockedFileFailure),
            Test("原子写入失败保留原文件并清理临时文件", AtomicWriteFailureKeepsOriginal),
            Test("文件访问异常中文提示与占用不可写保护", FileAccessErrorsAreChineseAndSafe),
            Test("默认数据目录策略与旧数据迁移哈希校验", DataDirectoryPolicyAndMigrationVerifyHashes),
            Test("旧文件缺字段未知字段与不完整文件处理", FileCompatibilityAndCorruptionHandling),
            Test("班级设置随文件保存", ClassSettingsRoundTrip),
            Test("重复学生ID与重复座位清理", DuplicateStudentIds),
            Test("重复快照ID按记录块恢复", DuplicateSnapshotIds),
            Test("快照与规则损坏引用规范化", DamagedReferencesNormalize),
            Test("快照停用座位分配载入时清理", SnapshotInactiveSeatAssignmentsNormalized),
            Test("班级库准确统计完整快照区", LibrarySnapshotCount),
            Test("跨班学生完整覆盖并重建ID", CrossClassStudents),
            Test("跨班规则过滤引用并重建子树", CrossClassRules),
            Test("CSV跨行引号字段", CsvMultilineRoundTrip),
            Test("导出表头往返识别", ExportedHeaderRoundTrip),
            Test("CSV自定义属性导入", CustomPropertyCsvImport),
            Test("CSV公式样式备注往返", FormulaLikeNotesRoundTrip),
            Test("历史同桌规则使用快照布局", HistoryRuleUsesSnapshotLayout),
            Test("历史参数兼容同步", HistoryParametersStaySynchronized),
            Test("历史正负向规则语义", HistoryRulePolaritySemantics),
            Test("连续规则使用快照布局", ConsecutiveRulesUseSnapshotLayout),
            Test("公平统计使用快照布局", FairnessUsesSnapshotLayout),
            Test("全规则类型可评价", AllRuleTypesEvaluate),
            Test("组合规则树与缓存失效", CompositeTreeAndCache),
            Test("固定座位与种子复现", SolverFixedSeatAndSeed),
            Test("求解器内部迭代遵守限时", SolverHonorsTimeLimit),
            Test("GA核心超时仍获独立预算", GaGetsIndependentBudgetWhenCoreTimesOut),
            Test("大班级求解完整落座", LargeClassSolverCompletes),
            Test("班级库300文件扫描与取消", LibraryScanManyFilesAndCancellation),
            Test("南向报告讲台位于底部", SouthReportDirection),
            Test("四方向报告讲台与停用座位", ReportDirectionAllSides),
            Test("HTML内容完整转义", HtmlEscaping),
            Test("自定义条件完整语法", CustomConditionSyntax),
            Test("自定义条件解析边界与优先级", CustomConditionBoundarySyntax),
            Test("自定义条件无效时各入口失败关闭", InvalidCustomConditionFailClosedAllSelectors),
            Test("视力解析契约", VisionParseContract),
            Test("导入无效视力不覆盖", ImportInvalidVision),
            Test("跨班剪贴板前缀与ID大小写", ClipboardPrefixAndCase),
            Test("同一求解器实例种子复现", SolverSeedReusableInstance),
            Test("求解强度分档与结果元数据", SolverStrengthProfiles),
            Test("区段旋转与三循环跳出局部最优", SolverRepairEscapesSwapLocalOptima),
            Test("固定座位预检去重", PreflightFixedClaimDedupe),
            Test("同桌分组去重", DeskmateGroupDedupe),
            Test("多人同桌人数边界与保存", MultiStudentDeskRoundTrip),
            Test("同桌分组补齐缺失列", DeskmateGroupsCoverEveryColumn),
            Test("快照按Id定位", SnapshotLookupById),
            Test("固定位置参数单一来源", FixedPositionParamSingleSource),
            Test("成绩分层规则实际生效", GradeStratificationEvaluatesPlacedStudents),
            Test("自定义条件规则真正生效", CustomConditionRuleIsScored),
            Test("避免遮挡规则评价", AvoidOcclusionRuleEvaluates),
            Test("规则架与排除选择器往返", RuleFoldersAndExclusions),
            Test("历史边角规则选项生效", EdgeCornerHistoryOptions),
            Test("不规则座位按启用座位判定边角", IrregularCornerUsesActiveSeats),
            Test("规则正反向映射与座位分类", CatalogPolarityAndSeatCategory),
            Test("多人关系规则评价", MultiRelationRules),
            Test("缺字段学生不参与范围筛选", MissingFieldsSkippedInRangeSelectors),
            Test("区域半径含边界", HistoryAreaRadiusBoundary),
            Test("未知性别不导致性别平衡空转", GenderBalanceTerminationWithUnknownGender),
            Test("快照未记录字段往返保持未记录", SnapshotRecordedFlagsRoundTrip),
            Test("同桌相邻切换不合并整组", DeskmateToggleKeepsPairsExclusive),
            Test("旧快照每桌人数未记录不被改成1", SnapshotPerDeskUnrecorded),
            Test("排序规则最小差值与量级权重", SortRuleMinGapAndWeighting),
            Test("软规则小偏差仍判未满足", SoftRuleStrictSatisfaction),
            Test("排序违规只定位涉事座位", SortViolationMarksOffendingSeats),
            Test("排序规则多学生缓存与增量一致", SortRuleMultiStudentCacheMatchesIncremental),
            Test("求解器按优先级字典序让步", SolverPriorityLexicographic),
            Test("座位范围硬约束初始化落位", RangeHardRuleSeededInInitialLayout),
            Test("排序规则按优先级生效", SortRulesRespectPriority),
            Test("宽泛规则满足程度可分析", BroadRuleSatisfactionAnalysis),
            Test("诊断发现硬约束互相冲突", DiagnosisFindsHardConflicts),
            Test("规则判定口径齐全", CatalogCriteriaComplete),
            Test("目录参数规格自洽", CatalogParamSpecsSelfConsistent),
            Test("正反向别名结构一致", CatalogPolarityAliasShapesMatch),
            Test("预设参数均在目录内", RulePresetParamsDeclared),
            Test("旧连续规则默认名中文化", LegacyConsecutiveRulesGetNameLocalized),
            Test("软固定座位可移动而硬固定锁死", SoftFixedPositionCanMoveButHardFixedPositionCannot),
            Test("硬固定锁座规则口径统一", MandatoryHardFixedRules),
            Test("软前排规则不在初始化强制落位", SoftMustBeFrontRowIsNotForcedByInitialization),
            Test("前后排均衡计入当前布局", FrontBackBalanceIncludesCurrentLayout),
            Test("小组干部规则按座位区域评价与优化", GroupLeaderRequiredUsesSeatRange),
            Test("后排补偿使用全部配置历史", RowCompensationUsesAllConfiguredHistory),
            Test("纪律优先预设使用通用连续规则", DisciplinePresetUsesUnifiedConsecutiveRule),
            Test("规则预设补齐目录默认参数", PresetRulesSeedCatalogDefaults),
            Test("区域轮换预设参数完整", AreaRotationPresetHasCompleteParams),
            Test("旧连续后排规则迁移为座位范围规则", LegacyConsecutiveRulesMigrateToSeatRange),
            Test("旧反向别名规范为正向加禁止出现", LegacyAliasesNormalizeToPositivePolarity),
            Test("规则子预设与连续坐角映射", RuleSubPresetsNormalizeContinuousSpecials),
            Test("前后排规则折叠为座位范围并统一偏差", LegacyFrontBackFoldUnifiesEvaluation),
            Test("距离规则正反动作归一化与子预设", DistanceLegacyAliasesNormalizeAndSubPresets),
            Test("历史边角旧动作隐藏但兼容读取", HistoryEdgeCornerHiddenButCompatible),
            Test("硬且固定锁死而硬或不锁死", HardAndFixedPositionLocksButHardOrDoesNot),
            Test("增量评价随机交换三循环旋转一致", IncrementalEvaluationMatchesFullAfterRandomMoves),
            Test("组合历史快照增量一致与异常回退", CompositeHistoryIncrementalAndFallback),
            Test("硬约束最佳解不可退化", HardFeasibleBestCannotDegrade),
            Test("WorstDeviation目标聚合与求解决胜", WorstDeviationObjectiveAndTieBreak),
            Test("求解进度分阶段节流报告", SolverProgressStages),
            Test("Hard范围增广匹配可行", HardRangeAugmentingMatchFeasible),
            Test("Hard范围增广匹配失败可诊断", HardRangeAugmentingMatchDiagnostic),
            Test("规则感知候选保持Hard与增量一致", RuleAwareCandidatesKeepHardAndCache),
            Test("High不劣于Balanced且执行额外策略", HighKeepsBalancedPrefix),
            Test("High两个可移动座位不空转LNS", HighSkipsLnsWithTwoMovableStudents),
            Test("破坏重建跳出已知局部最优", DestroyRebuildEscapesLocalOptimum),
            Test("规则级LNS轮转违规规则", RuleLevelLnsTargetsViolatedRules),
            Test("强力档取消及时响应", HighSolverCancellationIsPrompt),
            Test("全部规则满足后提前结束", SolverStopsWhenObjectiveIsZero),
            Test("求解增强设置随班级往返", SolverEnhancementSettingsRoundTrip),
            Test("Pareto拒绝跨优先级牺牲", ParetoPopulationRejectsCrossPriorityTradeoff),
            Test("Pareto单独开启不虚报搜索", ParetoOnlyDoesNotClaimSearch),
            Test("遗传搜索保持排列与Hard门禁", GeneticSearchKeepsPermutationAndHardGate),
            Test("随机度零跨种子确定", ZeroRandomnessIsDeterministicAcrossSeeds),
            Test("随机度零下GA与Pareto仍确定", ZeroRandomnessWithGeneticAndParetoIsDeterministic),
            Test("随机度百不放松Hard", MaximumRandomnessKeepsHardConstraints),
            Test("GA与Pareto实际运行且增量一致", GeneticAndParetoSearchRunWithCacheVerification),
            Test("随机度设置越界钳制", SearchRandomnessClamps),
            Test("随机度百产生多样布局", MaximumRandomnessProducesDistinctLayouts),
            Test("可行解估算精确计数", SolutionSpaceEstimateExactCounts),
            Test("可行解估算采样回退", SolutionSpaceEstimateSamplingFallback),
            Test("大班级可行解估算不溢出", SolutionSpaceEstimateLargeCountsDoNotOverflow),
            Test("结果携带可行解估算", SolveResultCarriesFeasibilityEstimate),
            Test("成对硬约束预检预警", PairHardPreflightWarnsInfeasibleRelation),
            Test("硬层同分继续优化软层", SoftTiebreakActiveWhenHardUnmet),
            Test("性别搭配比例不可行预检提示", GenderMixRatioInfeasibilityPreflight),
            Test("性别搭配预检兼容多桌与子集选择器", GenderMixPreflightHandlesMultiDeskAndSubset),
            Test("软约束最低满足度阈值生效", MinSatisfactionThresholdMarksSoftSatisfied),
            Test("精确规则不受最低满足度影响", StrictRulesIgnoreSatisfactionThreshold),
            Test("规则目录提供最低满足度参数", RuleCatalogExposesMinSatisfactionParam),
            Test("最终输出恢复Hard可行快照", FinalizeRestoresHardFeasibleSnapshot),
            Test("GA强力档遵守时间预算", GeneticHighStrengthHonorsTimeBudget),
            Test("Hard满足时保留更优当前布局", FinalizeKeepsCurrentLayoutWhenHardSatisfied),
            Test("Pareto双父代选择有界", ParetoParentSelectionTerminates),
            Test("目标偏差保护容差", ObjectiveDeviationTolerance),
            Test("旧原始字段迁移", LegacyRawRuleFieldsMigrate),
            Test("旧同桌枚举37迁移", LegacyDeskmateAliasMigrates),
            Test("连续次数迁移后N3稳定", ConsecutiveMigrationAllowsExplicitThree),
            Test("异常规则失败关闭", InvalidRulesFailClosed),
            Test("非干部选择器与显式距离名单", LeaderFalseAndDistanceExplicitIds),
            Test("距离严格边界与偏差梯度", DistanceBoundaryDeviationGradient),
            Test("未知规则类型编辑往返保真", UnknownRuleTypeRoundTrip),
            Test("桌级小偏差严格未满足", GradedRuleTinyDeviationIsUnmet),
            Test("成绩分层整数最优均衡", GradeStratificationIntegerBalance),
            Test("组合罚分使用根优先级", CompositePenaltyUsesRootPriority),
            Test("组合子规则缺字段统计", CompositeChildMissingFieldStats),
            Test("规则语义签名忽略噪声", SemanticSignatureIgnoresNoise),
            Test("自定义条件语义签名规范化", CustomConditionSignatureNormalizes),
            Test("非有限规则参数回退", NonFiniteRuleParametersFallBack),
            Test("布局元数据变化使缓存失效", LayoutMetadataInvalidatesCache),
            Test("违规座位覆盖组合与历史规则", OffenderSeatsCoverCompositeAndHistory),
            Test("随机度零目标排除源座位", ZeroRandomnessTargetExcludesSource),
            Test("ByArea硬规则动态可行", ByAreaHardRuleIsDynamic),
            Test("全规则类型增量一致", AllRuleTypesIncrementalMatch),
            Test("公开求解不变量矩阵", PublicSolveInvariantMatrix),
            Test("小实例穷举质量最优", SmallInstanceMatchesExhaustiveOptimum),
            Test("视力旧写法2.0边界", VisionLegacyBoundaryTwoPointZero),
            Test("跨班剪贴板尾部文本与稀疏字段掩码", CrossClassClipboardSuffixAndSparseMask),
            Test("CSV未填性别与单引号往返", CsvUnspecifiedGenderAndApostropheRoundTrip),
            Test("TSV多行引号内逗号不干扰分隔符", TsvMultilineQuotedCommaDetectSeparator),
            Test("公平统计位置未变但同桌改变", FairnessDeskmateChangedWhileUnchanged),
            Test("班级库搜索命中不受扫描上限", LibrarySearchMatchesBeyondScanLimit),
            Test("诊断忽略停用规则组内子规则", DiagnosisIgnoresDisabledCompositeChildren),
            Test("组合循环与规则架循环规范化", CompositeCycleAndFolderNormalize),
            Test("Knuth采样死路计入分母", KnuthSamplingCountsDeadEnds),
            Test("自定义条件属性名含空格", CustomConditionPropertyWithSpaces),
            Test("视力字符串解析严格回退", VisionStringParseStrict),
            Test("按性别选择器大小写与其他", GenderSelectorCaseInsensitive),
            Test("学生与子规则ID含逗号往返", IdsWithCommaRoundTrip),
            Test("连续规则按创建时间取最新历史", ConsecutiveHistoryOrderedByCreateTime),
            Test("单排公平统计不重复计数", FairnessSingleRowNoDoubleCount),
            Test("CSV字段中间孤立引号不吞列", CsvStrayQuoteDoesNotSwallowColumns),
            Test("班级库元数据键值修剪", LibrarySpacedKeysTrimmed),
            Test("距离上下限仅同学生组报冲突", DiagnosisDistanceBoundsSameStudents),
            Test("规则组深拷贝独立映射", RuleCloneSubtreeIndependent),
            Test("快照历史筛选与排序", SnapshotQueryFilterAndSort),
            Test("快照软满足率排序缺软统计始终置后", SnapshotSoftRateMissingLast),
            Test("学号自然排序与空值置后", StudentNumberNaturalSortAndMissingLast),
            Test("学生分组排序与全角学号自然比较", StudentGroupSortAndUnicodeNumberCompare),
            Test("学生字段部分覆盖保留未提供项", StudentFieldPartialOverwrite),
            Test("导入冲突策略跳过覆盖改名", StudentImportPlannerStrategies),
            Test("导入索引定位与座位占用统计口径", ImportIndexAndSeatUsageConsistent),
            Test("日志超限保留末尾完整行", CrashLogTrimKeepsRecentLines),
            Test("规则组子规则全部停用视为不参与", CompositeAllChildrenDisabledIsInactive),
            Test("禁止座位排除选择器语义一致", NotFixedPositionAllExceptConsistent),
            Test("部分入座范围偏差不稀释", PartialSeatingRangeDeviationConsistent),
            Test("规则描述与目录参数一致", RuleDescriptionUsesCatalogParams),
            Test("预检忽略停用规则组与未引用子规则", PreflightIgnoresInactiveChildRules),
            Test("按小组空取值不匹配无分组学生", GroupSelectorBlankDoesNotMatchUngrouped),
            Test("区域选择器解析与倒序容差一致", AreaSelectorParsingAndValidationConsistent),
            Test("整数范围解析拒绝多余分段且预检提示格式", RangeSelectorParsingAndPreflight),
            Test("排除选择器成对规则目标人数口径一致", AllExceptPairTargetCountConsistent),
            Test("诊断覆盖严格距离边界冲突", DiagnosisDistanceStrictBounds),
            Test("Pareto基因组导出按目标排序且拒绝重复", ParetoToGenomesSortedAndUnique),
            Test("多人同桌重复次数按同一人累计", MultiDeskRepeatLimitPerMate),
            Test("多人同桌完整邻接映射与统计口径", MultiDeskFullAdjacencyMapping),
            Test("多人桌性别平衡按整桌轮换", MultiDeskGenderBalanceWithinRows),
            Test("LNS重建死路通过轻量换位回溯修复", LnsDeadEndUsesRelocationBacktracking),
            Test("固定基准跨种子确定且LNS回溯生效", FixedBenchmarkDeterministic),
            Test("确定性LNS低层主要违规邻域改善残余", DeterministicLnsLowMajorOffenderNeighborhood),
            Test("确定性LNS空座充足时聚焦低层最大偏差规则", DeterministicLnsLowFocusWithAmpleEmptySeats),
            Test("收尾补刀修复交替只认未满足规则数净减少", FinalAlternateRepairAcceptsOnlyFewerUnmetRules),
            Test("撤销保存点只认当前保存令牌", UndoSavePointTracksLatestSave),
            Test("撤销历史跨标签导出恢复保持栈顺序", UndoHistoryTransferPreservesStackOrder),
            Test("隐藏页面刷新门闩延迟到激活合并刷新", DeferredRefreshGateSkipsHiddenUntilActivated),
            Test("异步操作闸门串行化并发流程并支持嵌套", AsyncOperationGateSerializesConcurrentFlows),
            Test("自动保存来源校验防止回退与串写", AutoSaveProvenanceGuardsRecovery),
            Test("异步等待后的旧座位与学生引用解析到活对象", LiveReferenceResolverReturnsLiveObjects),
            Test("CSV班级标题行不吞真正表头", ImportCsvSkipsTitleRowBeforeHeader),
            Test("ByArea选择器校验实际总排数", AreaSelectorRejectsOutOfRangeRows),
            Test("两两关系规则超过30人完整检查", PairRuleChecksAllStudentsBeyondThirty),
            Test("诊断正反关系规则按共享学生集合判冲突", DiagnosisPairContradictionRequiresSharedPair),
            Test("重复学生ID的座位引用不错误绑到第一人", DuplicateStudentIdAmbiguousSeatsCleared),
            Test("PNG导出像素预算限制总像素", ExportBudgetLimitsPixels),
            Test("用户导出原子写入不生成备份文件", AtomicExportDoesNotCreateBackup),
            Test("活动标签恢复副本比自动保存新时优先恢复副本", AutoSaveProvenancePrefersNewerTabRecovery),
            Test("表头后姓名字面量为姓名时不被误判为标题行", ImportHeaderWithNameLiteralKeepsData),
            Test("导入计划覆盖目标按Id解析当前活学生", ImportPlanOverwriteResolvesLiveTargets),
            Test("自动保存元数据哈希校验正文一致性", AutoSaveProvenanceValidatesContentHash),
            Test("启动恢复未保存标记与会话写入守卫", StartupRecoveryPolicyGuardsSessionAndDirty),
            Test("自动保存孤儿临时文件清理", AutoSaveResidueCleanupRemovesOnlyOrphans),
            Test("撤销状态比较仅忽略班级信息", UndoStateComparerOnlyIgnoresClassInfo),
            Test("规则上移下移判定与执行一致", RuleTreeMoveGuardMatchesExecution),
            Test("打印分页布局与讲台切片一致", SeatingPrintLayoutPaginatesAndClipsPodium),
            Test("可打印网页大班级分页无丢座重座", PrintableHtmlPaginatesLargeClassWithoutLoss),
            Test("排座报告截断保留总数且座位图完整", ReportSeatTruncationKeepsTotalAndSeatMapComplete),
            Test("求解器边界输入正确完成且最大教室不退化", SolverBoundaryInputsRemainCorrect),
            Test("规则输入全角空格与座位范围校验", RuleInputNormalizationAndSeatRangeValidation),
            Test("选择器校验预检诊断口径一致", SelectorValidationPreflightDiagnosisConsistent),
            Test("重复引用载入去重不失败关闭且孤立子规则恢复", DuplicateRefsLoadAndOrphanUsageNormalized),
            Test("显式名单重复学生去重并预检提示", DuplicateStudentIdsDedupedInRules),
            Test("剪贴板规则自引用循环与规则架清理", ClipboardRuleIntegrityCleaned),
            Test("停用座位不计入同桌历史公平与报告", InactiveSeatsExcludedFromDeskmatesFairnessReport),
            Test("按区域选择器忽略停用座位上的学生", ByAreaSelectorIgnoresInactiveSeatStudent),
            Test("硬固定座位冲突与禁用座位不可行", HardFixedConflictAndDisabledSeatInfeasible),
            Test("历史同桌与性别搭配硬约束同时满足", HistoryDeskmateAndGenderMixSolved),
            Test("大班级结果历史保留上限按规模自适应", ResultHistoryPolicyAdaptiveLimit),
            Test("排座结果对比与停止原因文案", ResultComparisonAndStopReasonText),
            Test("排座进度格式化与悬停完整文案", SolveProgressFormatterText),
            Test("座位图视口裁剪范围边界", SeatViewportWindowCullingRange),
            Test("启动与激活参数容错解析", LaunchArgumentHelperFaultTolerance),
            Test("剪贴板表格与CSV字段转义", ClipboardTextSanitizesTableFields),
            Test("规则预设深拷贝去重且独立", RulePresetApplicatorClonesAndDedupes),
            Test("小规模穷举对照求解语义矩阵", SmallExhaustiveSolverSemanticsMatrix),
            Test("规则边界输入预检诊断评分一致", RuleBoundaryConsistencyMatrix),
            Test("排座CSV导出纯函数与预览布局隔离", SeatingCsvExporterUsesPassedRoomAndSharedEscaping),
            Test("文件对话框默认用户目录策略", DefaultDialogDirectoryResolution),
            Test("快照惰性索引与线性查找语义一致", SnapshotLazyIndexMatchesLinearSemantics),
            Test("启动文件保留其他标签自动保存决策", StartupAutoSavePreservationDecision),
            Test("规则参数保存前校验", RuleParamValidation),
            Test("导入预览筛选截断与只读投影", ImportPreviewPresenterFiltersAndTruncates),
            Test("可打印座位表停用学生与文件名清洗", PrintableHtmlKeepsInactiveOccupants),
            Test("统计占用口径与报告格式一致", StatsOccupancyAndFormatConsistency),
            Test("全局口径一致性与边界文案", GlobalConsistencyBoundaryTexts),
            Test("主流程空状态与引导文案", WorkflowEmptyStateAndGuidanceTexts),
            Test("跨快照指标忽略停用座位", CrossSnapshotMetricsIgnoreInactiveSeats),
            Test("公平排序分区与统计文案一致", StatsFairnessOrderingAndBands),
            Test("跨快照有效筛选与对比平移统计", SnapshotMetricFilterAndDiffSummary),
            Test("统计页空态脚注与规则报告元数据一致", StatsPageStateAndReportMetadata),
            Test("统计页规则分析复用缓存且结果一致", StatsRuleAnalysisReusesEvaluationCache),
            Test("设置恢复默认值复位数据卡开关并保留用户路径", SettingsResetDataCardPreservesUserPaths),
            Test("报告导出策略与统计口径及耗时格式一致", ReportExportPolicyMatchesStatsLabels),
            Test("统计座位分布单次扫描边界对账", StatsSeatBreakdownBoundariesReconcile),
            Test("公平性累计批量口径与逐项参考一致", FairnessBatchMatchesReference),
            Test("跨快照指标序列与批量汇总口径一致", CrossSnapshotBatchMatchesReference),
            Test("快照列表签名仅随可见内容变化", SnapshotListSignatureTracksVisibleItems),
            Test("结果详情规则顺序与报告导出一致", StatsRuleOrderAndReportExportConsistency),
            Test("历史快照跳过未入座与跨快照缺失单点多点对账", StatsHistoryAndCrossSnapshotBoundaries),
            Test("求解器空座两遍扫描与活动座位缓存生命周期", SolverEmptySeatScanAndActiveSeatCache),
            Test("确定性阈值边界与停止原因判定", SolverDeterministicBoundaryAndStopReason),
            Test("限时非确定性求解补刀轮次预算", TimedPolishPassBudget),
            Test("强档小规模确定性实例不受墙钟阶段截止影响", HighDeterministicSmallInstanceIgnoresWallClockBudget),
            Test("零人班求解清理残留座位引用", ZeroStudentSolveClearsResidualSeatReferences),
            Test("空教室与座位不足等边界诊断口径一致", SolverBoundaryNullAndDiagnosticsConsistent),
            Test("规则评价统一忽略停用座位占用", InactiveSeatOccupancyIgnoredByRules),
            Test("Hard层严格优先不受偏差容差抵消", HardPriorityCannotYieldToSoftTolerance),
            Test("规则无效原因与引擎口径一致", InvalidRuleReasonsMatchEngine),
            Test("三桌全排列补刀逐层不劣化且遵守硬允许域", PolishTriplePermutationImprovesAndRespectsHardDomain),
            Test("逐层补刀模式按官方层比较容差判定不劣化", PolishLayerwiseAcceptanceUsesOfficialLayerCaliber),
            Test("空座三连让位补刀逐层不劣化且遵守硬允许域", EmptySeatTripleShiftPolishImprovesAndRespectsHardDomain),
            Test("班级库定位状态机保留待定位请求", LibraryFocusPolicyStateMachine),
            Test("学生列表虚拟化行模型投影", StudentRowProjectionBuildsVirtualizedModels),
            Test("快照预览历史排除自身与更新快照", SnapshotPreviewHistoryExcludesSelfAndNewer),
            Test("快照当前状态匹配与索引一致性", SnapshotCurrentStateAndIndexConsistency),
            Test("快照共享布局索引与序列化边界", SnapshotLayoutIndexAndEscapeBoundaries),
            Test("内联班级改名会话合并与提交判定", InlineRenameSessionMergesTyping),
            Test("学生座位映射与懒加载行文本一致", StudentSeatMapAndLazyRowConsistency),
            Test("用户可见错误提示友好化且隐藏内部异常细节", UserErrorTextHidesInternalDetails),
            Test("班级库搜索统一过滤收藏与最近打开", LibrarySearchFiltersFavoritesAndRecents),
            Test("班级库与最近文件路径归一化去重", LibraryPathsNormalizeAndDeduplicate),
            Test("交互模式与命令状态一致性", InteractionPolicyMatchesCommandStates),
            Test("布局输入空缺回退当前已应用值", LayoutInputFallbackMatchesCurrent),
            Test("区域干部多排列表全角语法一致", GroupLeaderRangeListNormalizesSyntax),
            Test("按区域选择器诊断不误报静态冲突", ByAreaDiagnosisAvoidsStaticConflict),
            Test("历史补偿与连续诊断停用座位口径一致", HistoryIssueDescriptionMatchesInactiveSeatSemantics),
            Test("无实际变化的撤销守卫判定", UndoNoOpGuards),
            Test("求解期只读缓存与增量评价结果一致", SolverScopedCachesMatchUncachedEvaluation),
            Test("规则预设与子预设目录参数方向一致", PresetSubPresetCatalogConsistency),
            Test("旧seat规范化往返只读复核", LegacySeatRoundTripNormalizationStable),
            Test("可行解估算位图路径与逐项采样一致", SolutionSpaceSamplingBitmapMatchesScan),
            Test("大规模排序违规定位与逐项统计一致", LargeSortIssueFastPathMatchesPairCount),
            Test("大规模硬域分组限时求解完成且落座合规", LargeHardRangeSolveCompletesAndRespectsDomains),
            Test("大规模显式名单求解使用索引查找", LargeExplicitListSolveUsesIndexedLookup),
            Test("规则同级上移下移按规则架与子规则顺序", RuleSiblingMoveMatchesHierarchy),
            Test("固定座位冲突预检诊断指明学生规则与坐标", FixedConflictMessagesNameStudentsRulesAndSeats),
            Test("规则组结构诊断与预检无效原因一致", CompositeStructureDiagnosisMatchesPreflight),
            Test("重复规则提示列出全部重复条目", DuplicateRuleMessagesListAllEntries),
            Test("区域干部规则按目录划分区域", GroupLeaderAreaPartitionMatchesCatalog),
            Test("预检容量覆盖自定义条件与规则组子规则", PreflightCapacityCoversCustomAndGroupChildren),
            Test("自定义条件无法解析在四处口径一致", InvalidCustomConditionReportedAcrossPlaces),
            Test("旧版全员距离规则按显式名单诊断", DiagnosisDistanceUsesLegacyPairExplicitIds),
            Test("成对距离上限为零按钳制口径判定可行", PairFeasibilityClampsZeroDistanceBound),
            Test("选项参数首尾空白在描述与判定中一致", ChoiceParameterWhitespaceConsistent),
            Test("清理无效引用后预检诊断与载入提示一致", CleanedInvalidReferencesWarnConsistently),
            Test("自定义前后排硬范围纳入排序矛盾诊断", CustomFrontBackRangeVersusSortDiagnosis),
            Test("缺少坐标的固定座位描述使用明确占位", FixedPositionMissingCoordsDescribePlaceholder),
            Test("排序增量同排换座快速路径与全量一致", SortIncrementalSameRowFastPathMatchesFull),
            Test("座位交互提示与导入主按钮门槛一致", SeatInteractionTextAndImportPlanConsistency),
            Test("组合规则仅类型未同步标志时描述校验与统计一致", TypeOnlyCompositeConsumersConsistent),
            Test("规则组嵌套深度上限在预检诊断与编辑校验一致", CompositeDepthLimitConsistent),
            Test("多级嵌套硬且固定座位与成对硬约束预检生效", NestedHardAndFixedSeatAndPairPreflight),
            Test("嵌套规则组仅根优先级参与计分", NestedCompositeUsesOnlyRootPriority),
            Test("全局交互提示与快捷键帮助文案一致", GlobalUiTextAndShortcutHelpConsistent),
            Test("端到端主链路导入固定规则求解统计导出保存重载", EndToEndChainRoundTripAndExports),
            Test("班级信息编辑同步结果历史且保留最近结果", ClassInfoEditSyncsResultHistory),
            Test("悬空规则架引用载入清理并警告", DanglingRuleFolderReferenceNormalized),
            Test("最近打开数量上限修改后立即生效", RecentFileLimitAppliedImmediately),
            Test("大班同组相邻评价与逐组暴力距离一致", LargeGroupConcentrateHistogramMatchesBruteForce),
            Test("大班排序违规定位中规模快速路径与逐对一致", LargeSortIssueFastPathMidScaleMatchesPairCount),
            Test("大班历史座位与同桌预计算缓存评价一致", LargeHistoryCacheMatchesBruteForce),
            Test("可访问性标签与菜单键判定一致", AccessibilityKeyboardAndTextConsistency),
            Test("规则评价与违规明细热点优化口径一致", RuleEvaluationDetailOptimizationParity),
            Test("文件兼容未知枚举缺ID与异常记录修复提示", FileCompatibilityRepairsWarnClearly),
            Test("保存替换失败错误映射准确", ReplaceFailureErrorMappingIsAccurate),
            Test("配置损坏备份失败与关闭动作枚举校验", SettingsCorruptBackupAndCloseActionValidation),
            Test("数据目录目标占用检测与孤儿临时文件前缀清理", DataDirectoryTargetAndTabTempCleanup),
            Test("导入超长字段提示与重复学号空行边界", ImportLongFieldsAndDuplicateNumberBoundaries),
            Test("规则保存无变化判定含规则架归属", RuleSaveUnchangedGuardMatchesEditorSemantics),
            Test("历史快照标注口径与快照顺序归一", SnapshotHistoryUsageAndOrderingProbe),
            Test("筛选下规则移动与快照时间排序口径", SearchFilterSortInteractionProbe),
            Test("运行标记判定一次读取且口径与旧实现一致", RunningLockRulesSingleRead),
            Test("快照座位记录解析字段边界与参考实现一致", SnapshotSeatParseFieldBoundaries)
        };

        List<KeyValuePair<string, Action>> selectedTests = string.IsNullOrWhiteSpace(filter)
            ? tests
            : tests.FindAll(test => test.Key.Contains(filter, StringComparison.OrdinalIgnoreCase));
        if (selectedTests.Count == 0)
        {
            Console.WriteLine("没有匹配的测试：" + filter);
            return 2;
        }
        if (!string.IsNullOrWhiteSpace(filter))
            Console.WriteLine("筛选测试：" + filter + "（匹配 " + selectedTests.Count + " 项）");

        int failed = 0;
        var total = Stopwatch.StartNew();
        foreach (var test in selectedTests)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                test.Value();
                Console.WriteLine("PASS  " + test.Key + "  " + sw.ElapsedMilliseconds + " ms");
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine("FAIL  " + test.Key + "  " + sw.ElapsedMilliseconds + " ms");
                Console.WriteLine("      " + ex.Message.Replace("\n", "\n      "));
                Console.WriteLine(ex.StackTrace);
            }
        }
        total.Stop();
        Console.WriteLine("RESULT: " + (selectedTests.Count - failed) + "/" + selectedTests.Count
            + " passed, " + failed + " failed, " + total.ElapsedMilliseconds + " ms");
        try { Directory.Delete(TempRoot, true); } catch { }
        return failed == 0 ? 0 : 1;
    }

    private static KeyValuePair<string, Action> Test(string name, Action action)
    {
        return new KeyValuePair<string, Action>(name, action);
    }

    private static void Assert(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static string TempFile(string name)
    {
        return Path.Combine(TempRoot, Guid.NewGuid().ToString("N") + "-" + name);
    }

    private static Student Student(string id, string name)
    {
        return new Student(name) { Id = id };
    }

    private static StudentSeatPair Pair(string id, int row, int column)
    {
        return new StudentSeatPair { StudentId = id, Row = row, Column = column };
    }

    private static void FileRoundTrip()
    {
        string path = TempFile("roundtrip.seat");
        var cls = new ClassGroup { Name = "初三<1>班", Grade = "九年级" };
        var s = Student("s1", "张,三");
        s.Notes = "第一行\n第二行|=\"";
        s.CustomProperties["特长"] = "阅读|运动";
        cls.Students.Add(s);
        cls.Classroom.Seats[0, 0].Student = s;
        cls.Classroom.Seats[0, 1].IsActive = false;
        cls.Snapshots.Add(SeatingSnapshot.FromClassroom(cls.Classroom, "快照;一", SnapshotType.Manual));
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Name == cls.Name && loaded.Grade == cls.Grade, "班级字段未完整往返");
        Assert(loaded.Students.Count == 1 && loaded.Students[0].Notes == s.Notes, "学生备注未完整往返");
        Assert(loaded.Students[0].CustomProperties["特长"] == "阅读|运动", "自定义属性未完整往返");
        Assert(loaded.Classroom.Seats[0, 0].Student.Id == "s1", "座位学生引用丢失");
        Assert(!loaded.Classroom.Seats[0, 1].IsActive, "停用座位丢失");
        Assert(loaded.Snapshots.Count == 1 && loaded.Snapshots[0].Assignments.Count == 1, "快照未完整往返");
    }

    private static void SeatIdWithDelimitersRoundTrip()
    {
        string path = TempFile("seat-special.seat");
        var cls = new ClassGroup { Name = "分隔符班" };
        string id = "a,b|%2C=c;d";
        var s = Student(id, "甲");
        cls.Students.Add(s);
        cls.Classroom.Seats[0, 0].Student = s;
        cls.Classroom.Seats[0, 0].Label = "靠窗,第一排|%2C=标签";
        cls.Classroom.Seats[0, 1].IsActive = false;
        cls.Classroom.Seats[0, 1].Label = "停用,标签";
        cls.Snapshots.Add(SeatingSnapshot.FromClassroom(cls.Classroom, "特殊ID快照", SnapshotType.Manual));
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Students.Count == 1 && loaded.Students[0].Id == id,
            "含分隔符学生 ID 往返丢失：" + loaded.Students[0].Id);
        Assert(loaded.Classroom.Seats[0, 0].Student?.Id == id,
            "座位表未正确关联含逗号学生 ID：" + loaded.Classroom.Seats[0, 0].Student?.Id);
        Assert(loaded.Classroom.Seats[0, 0].Label == cls.Classroom.Seats[0, 0].Label,
            "座位标签分隔符往返丢失：" + loaded.Classroom.Seats[0, 0].Label);
        Assert(!loaded.Classroom.Seats[0, 1].IsActive
            && loaded.Classroom.Seats[0, 1].Label == "停用,标签", "停用座位标签未正确往返");
        Assert(loaded.Snapshots.Count == 1 && loaded.Snapshots[0].Assignments.Count == 1
            && loaded.Snapshots[0].Assignments[0].StudentId == id, "快照未正确保留含分隔符学生引用");
        Assert(!loaded.LoadWarnings.Any(w => w.Contains("不存在") || w.Contains("清除")),
            "特殊字符往返产生了错误的引用警告：" + string.Join("|", loaded.LoadWarnings));
    }

    private static void SaveBackupRotationAndLockedFileFailure()
    {
        string path = TempFile("save-rotate.seat");
        var cls = new ClassGroup { Name = "版本一" };
        cls.Students.Add(Student("s1", "甲"));
        ClassFileService.Save(cls, path);
        Assert(!File.Exists(path + ".bak"), "首次保存不应生成 .bak");

        cls.Name = "版本二";
        ClassFileService.Save(cls, path);
        Assert(File.Exists(path + ".bak"), "覆盖保存应生成上一版 .bak");
        Assert(ClassFileService.Load(path + ".bak").Name == "版本一", ".bak 应保留保存前版本");

        cls.Name = "版本三";
        ClassFileService.Save(cls, path);
        Assert(ClassFileService.Load(path).Name == "版本三", "最新文件内容未更新");
        Assert(ClassFileService.Load(path + ".bak").Name == "版本二", ".bak 应轮换为上一版");

        IOException failure = null;
        using (FileStream held = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            cls.Name = "版本四";
            try { ClassFileService.Save(cls, path); }
            catch (IOException ex) { failure = ex; }
        }
        Assert(failure != null, "目标文件被占用时保存应失败而不是静默成功");
        Assert(failure.Message.Contains("无法替换文件") && failure.Message.Contains("关闭占用"),
            "文件占用保存失败提示不可理解：" + failure.Message);
        Assert(ClassFileService.Load(path).Name == "版本三", "保存失败时原文件不应被修改");
        string directory = Path.GetDirectoryName(path);
        Assert(!Directory.GetFiles(directory, Path.GetFileName(path) + ".*.tmp").Any(),
            "保存失败后残留临时文件");

        // 目标只读且已有上一版 .bak：替换失败时既有 .bak 必须保持上一版，不能被当前版本覆盖。
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            cls.Name = "版本四（只读失败）";
            IOException readOnlyFailure = null;
            try { ClassFileService.Save(cls, path); }
            catch (IOException ex) { readOnlyFailure = ex; }
            Assert(readOnlyFailure != null, "只读目标保存应失败");
            Assert(ClassFileService.Load(path).Name == "版本三", "只读保存失败后原文件不应被修改");
            Assert(ClassFileService.Load(path + ".bak").Name == "版本二",
                "保存失败时不应覆盖已有的上一版 .bak 备份");
            Assert(!Directory.GetFiles(directory, Path.GetFileName(path) + ".*.tmp").Any(),
                "只读保存失败后残留临时文件");
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }
    }

    private static void AtomicWriteFailureKeepsOriginal()
    {
        string path = TempFile("atomic-locked.txt");
        File.WriteAllText(path, "original");
        IOException failure = null;
        using (FileStream held = new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { AtomicFile.WriteAllText(path, "replacement"); }
            catch (IOException ex) { failure = ex; }
        }
        Assert(failure != null, "目标文件被占用时原子写入应失败");
        Assert(File.ReadAllText(path) == "original", "原子写入失败后原文件内容被破坏");
        Assert(!Directory.GetFiles(Path.GetDirectoryName(path), Path.GetFileName(path) + ".*.tmp").Any(),
            "原子写入失败后残留临时文件");
    }

    private static void FileAccessErrorsAreChineseAndSafe()
    {
        var source = new ClassGroup { Name = "占用测试" };
        source.Students.Add(Student("s1", "甲"));
        string lockedPath = TempFile("locked-read.seat");
        ClassFileService.Save(source, lockedPath);

        string lockedLoadMessage = null;
        string lockedImportMessage = null;
        using (FileStream held = new(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            try { ClassFileService.Load(lockedPath); }
            catch (ClassFileException ex) { lockedLoadMessage = ex.Message; }
            try { StudentImportParser.ParseFile(lockedPath); }
            catch (IOException ex) { lockedImportMessage = ex.Message; }
            catch (Exception ex) { lockedImportMessage = "非 IO 异常：" + ex.GetType().Name + "：" + ex.Message; }
        }
        Assert(lockedLoadMessage != null && lockedLoadMessage.Contains("占用") && lockedLoadMessage.Contains("读取"),
            "文件被占用时读取班级文件提示不明确：" + (lockedLoadMessage ?? "<未抛出中文异常>"));
        Assert(lockedImportMessage != null && lockedImportMessage.Contains("占用")
            && lockedImportMessage.Contains("读取名单文件"),
            "文件被占用时导入名单提示不明确：" + (lockedImportMessage ?? "<未抛出中文异常>"));

        string missingPath = TempFile("missing-import.csv");
        IOException missingError = null;
        try { StudentImportParser.ParseFile(missingPath); }
        catch (IOException ex) { missingError = ex; }
        Assert(missingError != null && missingError.Message.Contains("文件不存在"),
            "导入不存在的名单文件提示不明确：" + (missingError == null ? "<未抛出异常>" : missingError.Message));

        // 目标路径的上级“目录”实际是文件：应明确说明无法创建保存目录且不破坏该文件。
        string blocker = TempFile("blocker-file");
        File.WriteAllText(blocker, "not-a-directory");
        string nestedSeat = Path.Combine(blocker, "child.seat");
        IOException saveDirError = null;
        try { ClassFileService.Save(new ClassGroup { Name = "不可写" }, nestedSeat); }
        catch (IOException ex) { saveDirError = ex; }
        catch (Exception ex) { saveDirError = new IOException("非预期异常类型：" + ex.GetType().Name + "：" + ex.Message); }
        Assert(saveDirError != null && saveDirError.Message.Contains("无法创建保存目录")
            && saveDirError.Message.Contains("同名文件"),
            "保存目录不可用时提示不明确：" + (saveDirError == null ? "<未抛出异常>" : saveDirError.Message));
        Assert(File.ReadAllText(blocker) == "not-a-directory", "目录创建失败不应破坏同名文件");

        IOException atomicDirError = null;
        string nestedExport = Path.Combine(blocker, "export.txt");
        try { AtomicFile.WriteAllText(nestedExport, "data", new System.Text.UTF8Encoding(false), false); }
        catch (IOException ex) { atomicDirError = ex; }
        catch (Exception ex) { atomicDirError = new IOException("非预期异常类型：" + ex.GetType().Name + "：" + ex.Message); }
        Assert(atomicDirError != null && atomicDirError.Message.Contains("无法创建保存目录"),
            "原子写入目录不可用时提示不明确：" + (atomicDirError == null ? "<未抛出异常>" : atomicDirError.Message));

        string readOnlyPath = TempFile("readonly.seat");
        ClassFileService.Save(source, readOnlyPath);
        File.SetAttributes(readOnlyPath, FileAttributes.ReadOnly);
        try
        {
            source.Name = "只读修改";
            IOException readOnlyError = null;
            try { ClassFileService.Save(source, readOnlyPath); }
            catch (IOException ex) { readOnlyError = ex; }
            Assert(readOnlyError != null && readOnlyError.Message.Contains("无法替换文件")
                && readOnlyError.Message.Contains("只读"),
                "只读文件保存失败提示未说明只读/占用：" + (readOnlyError == null ? "<未抛出异常>" : readOnlyError.Message));
            Assert(ClassFileService.Load(readOnlyPath).Name == "占用测试", "只读文件保存失败后原内容不应被修改");
            Assert(!Directory.GetFiles(Path.GetDirectoryName(readOnlyPath),
                    Path.GetFileName(readOnlyPath) + ".*.tmp").Any(), "只读文件保存失败后残留临时文件");
        }
        finally
        {
            File.SetAttributes(readOnlyPath, FileAttributes.Normal);
        }

        string diskFull = ClassFileService.DescribeFileError(
            new IOException("disk", unchecked((int)0x80070070)), "保存", "a.seat");
        Assert(diskFull.Contains("磁盘空间不足") && diskFull.Contains("保存"),
            "磁盘空间不足未转换为中文可理解提示：" + diskFull);
        string denied = ClassFileService.DescribeFileError(
            new UnauthorizedAccessException("Access is denied."), "保存", "a.seat");
        Assert(denied.Contains("没有权限") && denied.Contains("只读"),
            "无写入权限未转换为中文可理解提示：" + denied);
    }

    private static void DataDirectoryPolicyAndMigrationVerifyHashes()
    {
        string root = Path.Combine(TempRoot, "data-dir-" + Guid.NewGuid().ToString("N"));
        string legacy = Path.Combine(root, "legacy");
        string target = Path.Combine(root, "data");
        Directory.CreateDirectory(legacy);
        Directory.CreateDirectory(Path.Combine(legacy, "自动备份"));
        var sources = new Dictionary<string, string>
        {
            ["自动保存.seat"] = "auto-body-v1",
            ["自动保存.seat.meta"] = "meta-body-v1",
            ["自动保存.seat.bak"] = "auto-bak-v1",
            ["示例班级.seat.bak"] = "sample-bak-v1",
            [Path.Combine("自动备份", "备份A.seat")] = "backup-a",
            [Path.Combine("自动备份", "备份B.seat")] = "backup-b"
        };
        foreach (var item in sources)
            File.WriteAllText(Path.Combine(legacy, item.Key), item.Value);
        var expectedHashes = sources.ToDictionary(item => item.Key,
            item => AutoSaveProvenance.ComputeContentHash(Path.Combine(legacy, item.Key)));
        Assert(expectedHashes.Values.All(hash => !string.IsNullOrEmpty(hash)),
            "迁移前 SHA-256 计算失败");
        string sample = Path.Combine(legacy, "示例班级.seat");
        File.WriteAllText(sample, "sample-keep");

        DataMigrationReport first = DataDirectoryMigrator.MigrateLegacyData(legacy, target);
        Assert(first.MigratedCount == 6 && first.ConflictCount == 0 && first.FailureCount == 0
            && first.DuplicatesCleanedCount == 0, "旧数据迁移统计异常：" + first.Summary);
        foreach (var item in sources)
        {
            string destination = Path.Combine(target, item.Key);
            string sourcePath = Path.Combine(legacy, item.Key);
            Assert(File.Exists(destination), "迁移后目标文件缺失：" + item.Key);
            Assert(!File.Exists(sourcePath), "迁移哈希校验通过后旧文件未删除：" + item.Key);
            Assert(File.ReadAllText(destination) == item.Value, "迁移后目标内容不一致：" + item.Key);
            Assert(AutoSaveProvenance.ComputeContentHash(destination) == expectedHashes[item.Key],
                "迁移后目标 SHA-256 与迁移前不一致：" + item.Key);
        }

        Assert(Directory.GetFiles(target, "*", SearchOption.AllDirectories)
            .All(path => !path.Contains(".migrating-") && !path.EndsWith(".tmp")),
            "迁移后残留临时文件");
        Assert(File.Exists(sample) && File.ReadAllText(sample) == "sample-keep",
            "随包示例文件不应被迁移删除");
        Assert(!Directory.Exists(Path.Combine(legacy, "自动备份")), "旧备份目录迁空后未清理");

        DataMigrationReport second = DataDirectoryMigrator.MigrateLegacyData(legacy, target);
        Assert(second.MigratedCount == 0 && second.DuplicatesCleanedCount == 0
            && second.ConflictCount == 0 && second.FailureCount == 0, "重复执行迁移应为空操作：" + second.Summary);

        // 目标已有不同内容时绝不覆盖，旧文件保留原处。
        string conflictSource = Path.Combine(legacy, "自动保存.seat");
        string conflictTarget = Path.Combine(target, "自动保存.seat");
        File.WriteAllText(conflictSource, "legacy-different");
        string existingTargetHash = AutoSaveProvenance.ComputeContentHash(conflictTarget);
        DataMigrationReport conflict = DataDirectoryMigrator.MigrateLegacyData(legacy, target);
        Assert(conflict.ConflictCount == 1 && conflict.MigratedCount == 0 && conflict.FailureCount == 0,
            "目标冲突迁移统计异常：" + conflict.Summary);
        Assert(File.ReadAllText(conflictTarget) == "auto-body-v1"
            && AutoSaveProvenance.ComputeContentHash(conflictTarget) == existingTargetHash,
            "迁移覆盖了目标目录已有内容");
        Assert(File.Exists(conflictSource) && File.ReadAllText(conflictSource) == "legacy-different",
            "冲突时旧文件应保留不删除");

        // 目标与旧文件哈希一致时只清理旧副本，不改变目标内容。
        File.WriteAllText(conflictSource, File.ReadAllText(conflictTarget));
        DataMigrationReport duplicate = DataDirectoryMigrator.MigrateLegacyData(legacy, target);
        Assert(duplicate.DuplicatesCleanedCount == 1 && duplicate.MigratedCount == 0
            && duplicate.ConflictCount == 0 && duplicate.FailureCount == 0,
            "同内容旧文件清理统计异常：" + duplicate.Summary);
        Assert(!File.Exists(conflictSource), "目标已有相同内容时旧副本未清理");

        // 源文件不可读（被独占占用）时迁移失败但保留源文件、不产生目标文件。
        string lockedLegacy = Path.Combine(root, "locked-legacy");
        string lockedTarget = Path.Combine(root, "locked-data");
        Directory.CreateDirectory(lockedLegacy);
        string lockedSource = Path.Combine(lockedLegacy, "自动保存.seat");
        File.WriteAllText(lockedSource, "locked-auto-save");
        DataMigrationReport lockedReport;
        using (FileStream held = new(lockedSource, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            lockedReport = DataDirectoryMigrator.MigrateLegacyData(lockedLegacy, lockedTarget);
        }
        Assert(lockedReport.FailureCount == 1 && lockedReport.MigratedCount == 0,
            "锁定源文件迁移应失败并记录：" + lockedReport.Summary);
        Assert(File.Exists(lockedSource) && !File.Exists(Path.Combine(lockedTarget, "自动保存.seat")),
            "迁移失败时不得删除源文件或留下目标文件");

        // 新数据目录被同名文件占用时：用户看到的失败原因必须友好，原始异常只进日志。
        string blockedLegacy = Path.Combine(root, "blocked-legacy");
        Directory.CreateDirectory(blockedLegacy);
        File.WriteAllText(Path.Combine(blockedLegacy, "自动保存.seat"), "blocked-source");
        string blockedTarget = Path.Combine(root, "blocked-target-file");
        File.WriteAllText(blockedTarget, "target-is-a-file");
        List<string> blockedLogs = [];
        DataMigrationReport blockedReport = DataDirectoryMigrator.MigrateLegacyData(
            blockedLegacy, blockedTarget, null, DataDirectoryMigrator.DefaultBackupFolderName, blockedLogs.Add);
        Assert(blockedReport.FailureCount == 1 && blockedReport.MigratedCount == 0,
            "目标目录被同名文件占用时迁移应失败并记录：" + blockedReport.Summary);
        string blockedMessage = blockedReport.Failures[0];
        Assert(blockedMessage.Contains("无法创建新数据目录“" + blockedTarget + "”。请检查")
            && !blockedMessage.Contains("target-is-a-file") && !blockedMessage.Contains("Cannot create")
            && !blockedMessage.Contains("already exists"),
            "迁移目录创建失败应给出中文友好提示且不暴露原始异常文本：" + blockedMessage);
        Assert(blockedLogs.Any(line => line.Contains("DataDirectoryMigrator") && line.Contains("IOException")),
            "迁移失败应把原始异常详情写入诊断日志");
        Assert(File.Exists(Path.Combine(blockedLegacy, "自动保存.seat")),
            "迁移目录创建失败时旧文件必须保留");

        string userRoot = Path.Combine(root, "user-root");
        string exeDir = Path.Combine(root, "exe-dir");
        string preferred = Path.Combine(userRoot, "Data");
        Assert(DataDirectoryPolicy.GetDefaultDataDirectory(userRoot, exeDir,
                path => string.Equals(path, preferred, StringComparison.OrdinalIgnoreCase)) == preferred,
            "可写时默认数据目录应为用户数据目录下的 Data");
        Assert(DataDirectoryPolicy.GetDefaultDataDirectory(userRoot, exeDir,
                path => string.Equals(path, userRoot, StringComparison.OrdinalIgnoreCase)) == userRoot,
            "Data 目录不可写时应回退用户数据根目录");
        Assert(DataDirectoryPolicy.GetDefaultDataDirectory(userRoot, exeDir,
                path => string.Equals(path, exeDir, StringComparison.OrdinalIgnoreCase)) == exeDir,
            "用户数据目录均不可写时应回退程序目录");
        Assert(DataDirectoryPolicy.GetDefaultDataDirectory(userRoot, exeDir, _ => false) == preferred,
            "全部不可写时仍应返回首选用户 Data 路径");
        Assert(DataDirectoryPolicy.ResolveAutoSaveDirectory("", preferred) == preferred
            && DataDirectoryPolicy.ResolveAutoSaveDirectory("   ", preferred) == preferred,
            "未显式配置 DataDirectory 时应使用默认数据目录");
        string customDir = Path.Combine(root, "custom-dir");
        Assert(DataDirectoryPolicy.ResolveAutoSaveDirectory("  " + customDir + "  ", preferred)
            == Path.GetFullPath(customDir), "显式配置 DataDirectory 时未优先使用自定义目录");
    }

    private static void FileCompatibilityAndCorruptionHandling()
    {
        string legacy = TempFile("legacy-missing-fields.seat");
        File.WriteAllText(legacy,
            "CLSSEAT 3\n"
            + "[Class]\nId=c1\nName=兼容班\nFutureClassField=ignored\n"
            + "[FutureSection]\nUnknown=1\n"
            + "[Class]\nGrade=八年级\n"
            + "[Classroom]\nRows=2\nColumns=2\n"
            + "[Students]\nStudent=a|甲\n"
            + "[End]\n");
        ClassGroup loaded = ClassFileService.Load(legacy);
        Assert(loaded.Name == "兼容班" && loaded.Grade == "八年级", "旧文件缺字段/未知字段导致基础信息读取失败");
        Assert(loaded.Students.Count == 1 && loaded.Students[0].Id == "a"
            && loaded.Students[0].Gender == Gender.Male && loaded.Students[0].Height == 160,
            "旧格式学生缺字段默认值错误");
        Assert(loaded.Classroom.Rows == 2 && loaded.Classroom.Columns == 2
            && loaded.Classroom.GetActiveSeatCount() == 4, "旧文件教室默认列/座位未补齐");

        string broken = TempFile("incomplete.seat");
        File.WriteAllText(broken, "CLSSEAT 3\n[Class]\nName=中断班\n");
        ClassFileException error = null;
        try { ClassFileService.Load(broken); }
        catch (ClassFileException ex) { error = ex; }
        Assert(error != null && error.Message.Contains("不完整"),
            "缺少 [End] 的损坏文件未给出明确不完整提示");

        string wrongHead = TempFile("wrong-head.seat");
        File.WriteAllText(wrongHead, "NOTSEAT\n[End]\n");
        ClassFileException headError = null;
        try { ClassFileService.Load(wrongHead); }
        catch (ClassFileException ex) { headError = ex; }
        Assert(headError != null && headError.Message.Contains("无法识别"),
            "未知文件头未给出明确无法识别提示");
    }

    private static void ClassSettingsRoundTrip()
    {
        string path = TempFile("class-settings.seat");
        var cls = new ClassGroup { Name = "设置班" };
        cls.SetSetting(ClassGroup.SettingKeys.MaxSnapshots, 7);
        cls.SetSetting(ClassGroup.SettingKeys.SolveStrength, "High");
        cls.SetSetting(ClassGroup.SettingKeys.AutoSaveSnapshot, false);
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.GetSettingInt(ClassGroup.SettingKeys.MaxSnapshots, 20) == 7,
            "班级级整数设置未往返");
        Assert(loaded.GetSetting(ClassGroup.SettingKeys.SolveStrength, "Balanced") == "High",
            "班级级求解强度未往返");
        Assert(!loaded.GetSettingBool(ClassGroup.SettingKeys.AutoSaveSnapshot, true),
            "班级级布尔设置未往返");
        Assert(loaded.GetSettingInt("Missing", 5) == 5, "缺失设置未回退默认值");
    }

    private static void DuplicateStudentIds()
    {
        string path = TempFile("duplicate-students.seat");
        var cls = new ClassGroup();
        var first = Student("duplicate", "首名学生");
        var second = Student("duplicate", "后续学生");
        first.CustomProperties["来源"] = "首条记录";
        second.CustomProperties["来源"] = "后续记录";
        cls.Students.Add(first);
        cls.Students.Add(second);
        cls.Classroom.Seats[0, 0].Student = first;
        cls.Classroom.Seats[0, 1].Student = second;
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Students.Count == 2 && loaded.Students[0].Id == "duplicate"
            && loaded.Students[1].Id != "duplicate", "重复学生ID未按出现顺序规范化");
        Assert(loaded.Classroom.Seats[0, 0].Student == loaded.Students[0], "旧引用应确定性地归首个学生");
        Assert(loaded.Classroom.Seats[0, 1].Student == null, "同一学生被分配到多个座位，未清理重复分配");
        Assert(loaded.Students[0].CustomProperties["来源"] == "首条记录"
            && loaded.Students[1].CustomProperties["来源"] == "后续记录", "重复ID学生的自定义属性串入其他记录块");
        Assert(loaded.LoadWarnings.Any(w => w.Contains("重复") || w.Contains("多个座位")), "损坏引用缺少明确警告");
    }

    private static void DuplicateSnapshotIds()
    {
        string path = TempFile("duplicate-snapshots.seat");
        var cls = new ClassGroup();
        cls.Students.Add(Student("a", "甲"));
        cls.Students.Add(Student("b", "乙"));
        var first = new SeatingSnapshot { Id = "same", Name = "首份", Rows = 6, Columns = 8 };
        first.Assignments.Add(Pair("a", 0, 0));
        var second = new SeatingSnapshot { Id = "same", Name = "后续", Rows = 6, Columns = 8 };
        second.Assignments.Add(Pair("b", 0, 1));
        cls.Snapshots.Add(first);
        cls.Snapshots.Add(second);
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        SeatingSnapshot a = loaded.Snapshots.Single(s => s.Name == "首份");
        SeatingSnapshot b = loaded.Snapshots.Single(s => s.Name == "后续");
        Assert(a.Assignments.Count == 1 && a.Assignments[0].StudentId == "a", "后续快照座位串入首份快照");
        Assert(b.Assignments.Count == 1 && b.Assignments[0].StudentId == "b", "后续快照座位记录丢失");
        Assert(a.Id != b.Id, "重复快照ID未规范化");
    }

    private static void DamagedReferencesNormalize()
    {
        string path = TempFile("damaged-references.seat");
        var cls = new ClassGroup
        {
            Classroom = new Classroom(3, 4)
        };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        cls.Students.Add(a); cls.Students.Add(b); cls.Students.Add(c);
        cls.Classroom.Seats[0, 0].Student = a;
        cls.Classroom.Seats[0, 1].Student = Student("ghost", "悬空学生");
        cls.Classroom.Seats[0, 2].Student = b;
        cls.Classroom.Seats[0, 2].IsActive = false;

        var snap = new SeatingSnapshot { Name = "损坏快照", Rows = 3, Columns = 4, HasDeskmates = true };
        snap.Assignments.Add(Pair("a", 0, 0));
        snap.Assignments.Add(Pair("b", 0, 0)); // 重复座位，不能吞掉下一条有效的 b。
        snap.Assignments.Add(Pair("b", 0, 1));
        snap.Assignments.Add(Pair("a", 0, 2)); // 重复学生。
        snap.Assignments.Add(Pair("ghost", 0, 3));
        snap.Assignments.Add(Pair("c", 9, 9));
        snap.Assignments.Add(Pair("c", 1, 1));
        cls.Snapshots.Add(snap);

        var child = new SeatingRule(RuleType.SameRowRequired, "子规则") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "ghost", "a"]
        };
        var group = new SeatingRule(RuleType.CompositeAnd, "组合") { IsComposite = true };
        group.ChildRuleIds = [child.Id, child.Id, "missing", group.Id];
        cls.Rules.Add(child); cls.Rules.Add(group);
        ClassFileService.Save(cls, path);

        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Classroom.Seats[0, 0].Student == loaded.Students[0], "有效座位引用未重联");
        Assert(loaded.Classroom.Seats[0, 1].Student == null, "悬空座位学生未清理");
        Assert(loaded.Classroom.Seats[0, 2].Student == null, "停用座位中的学生未清理");
        SeatingSnapshot loadedSnap = loaded.Snapshots.Single();
        Assert(loadedSnap.Assignments.Count == 3, "快照有效记录数量错误：" + loadedSnap.Assignments.Count);
        Assert(loadedSnap.GetStudentSeat("a") != null && loadedSnap.GetStudentSeat("b") != null
            && loadedSnap.GetStudentSeat("c") != null, "重复座位记录误删了后续有效学生");
        Assert(loadedSnap.GetStudentSeat("b").Column == 1 && loadedSnap.GetStudentSeat("c").Row == 1,
            "快照首条有效记录优先规则错误");
        SeatingRule loadedChild = loaded.Rules.Single(r => r.Name == "子规则");
        Assert(loadedChild.StudentIds.Count == 1 && loadedChild.StudentIds[0] == "a", "规则学生悬空/重复引用未清理");
        SeatingRule loadedGroup = loaded.Rules.Single(r => r.Name == "组合");
        Assert(loadedGroup.ChildRuleIds.Count == 1 && loadedGroup.ChildRuleIds[0] == loadedChild.Id,
            "组合规则无效、重复或自引用未清理");
        Assert(loaded.LoadWarnings.Count >= 5, "损坏记录修复缺少足够警告");
    }

    private static void SnapshotInactiveSeatAssignmentsNormalized()
    {
        string path = TempFile("snapshot-inactive-seats.seat");
        var cls = new ClassGroup { Classroom = new Classroom(2, 2) };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        cls.Students.Add(a);
        cls.Students.Add(b);
        var dirty = new SeatingSnapshot
        {
            Name = "含停用座位分配", Rows = 2, Columns = 2, InactiveSeats = [1, 3]
        };
        dirty.Assignments.Add(Pair("a", 0, 1)); // 停用座位：应清理
        dirty.Assignments.Add(Pair("a", 1, 0)); // 有效座位：同一学生后续有效记录应保留
        dirty.Assignments.Add(Pair("b", 1, 1)); // 停用座位：应清理
        var legacy = new SeatingSnapshot
        {
            Name = "旧快照未记录座位状态", Rows = 2, Columns = 2, InactiveSeats = null
        };
        legacy.Assignments.Add(Pair("b", 0, 1)); // 未记录停用状态时不能臆断清理
        cls.Snapshots.Add(dirty);
        cls.Snapshots.Add(legacy);
        ClassFileService.Save(cls, path);

        ClassGroup loaded = ClassFileService.Load(path);
        SeatingSnapshot cleaned = loaded.Snapshots.Single(s => s.Name == "含停用座位分配");
        Assert(cleaned.Assignments.Count == 1, "停用座位上的快照分配未清理：" + cleaned.Assignments.Count);
        StudentSeatPair kept = cleaned.GetStudentSeat("a");
        Assert(kept != null && kept.Row == 1 && kept.Column == 0
            && cleaned.GetStudentSeat("b") == null,
            "同一学生位于停用座位的前序记录不应吞掉后续有效座位记录");
        Assert(loaded.LoadWarnings.Any(w => w.Contains("停用座位") && w.Contains("2")),
            "快照停用座位分配清理缺少明确警告");
        SeatingSnapshot legacyLoaded = loaded.Snapshots.Single(s => s.Name == "旧快照未记录座位状态");
        StudentSeatPair oldPair = legacyLoaded.GetStudentSeat("b");
        Assert(oldPair != null && oldPair.Row == 0 && oldPair.Column == 1,
            "未记录停用座位状态的旧快照不应被误清理");
    }

    private static void LibrarySnapshotCount()
    {
        string path = TempFile("library.seat");
        var cls = new ClassGroup { Name = "大班级" };
        for (int i = 0; i < 230; i++) cls.Students.Add(Student("s" + i, "学生" + i));
        cls.Snapshots.Add(new SeatingSnapshot { Name = "一" });
        cls.Snapshots.Add(new SeatingSnapshot { Name = "二" });
        cls.Snapshots.Add(new SeatingSnapshot { Name = "三" });
        ClassFileService.Save(cls, path);
        LibraryItem info = ClassLibraryService.ReadInfo(path, false);
        Assert(info.ClassName == "大班级", "班级库未读取班级名");
        Assert(info.SnapshotCount == 3, "快照计数应为3，实际为" + info.SnapshotCount);
    }

    private static void CsvMultilineRoundTrip()
    {
        string csv = "姓名,性别,身高,视力,小组,学号,班干部,成绩,备注\r\n"
            + "\"张,三\",男,170,4.9,第一组,001,是,95,\"第一行\r\n第二行, \"\"好\"\"\"\r\n"
            + "李四,女,160,5.0,第二组,002,否,88,\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 2, "跨行备注被拆成额外学生，实际记录数" + rows.Count);
        Assert(rows[0].Error == null && rows[0].Student.Name == "张,三", "首行姓名字段解析错误");
        Assert(rows[0].Student.Notes == "第一行\n第二行, \"好\"",
            "多行备注内容不一致：" + (rows[0].Student == null ? "<null>" : rows[0].Student.Notes));
        Assert(rows[0].LineNumber == 2 && rows[1].LineNumber == 4, "逻辑记录起始行号错误");
        Assert(rows[1].Student.Name == "李四" && rows[1].Student.Notes == "", "后续学生或空备注解析错误");
    }

    private static void ExportedHeaderRoundTrip()
    {
        // 与 StudentsPage 导出顺序和表头保持一致，确保导出的 CSV 能被再次导入。
        string csv = "序号,姓名,性别,身高(cm),视力,小组,学号,班干部,成绩,备注,座位\r\n"
            + "1,张三,男,170,4.9,第一组,001,是,95,\"多行\r\n备注\",\"1排2列\"\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 1 && rows[0].Student != null, "导出格式未能再次导入");
        Student student = rows[0].Student;
        Assert(student.Name == "张三" && student.StudentNumber == "001",
            "姓名或学号映射错误：name=" + student.Name + "，number=" + student.StudentNumber);
        Assert(student.Height == 170 && rows[0].Provided.HasFlag(StudentImportFields.Height),
            "带单位的“身高(cm)”表头未被识别");
        Assert(student.Gender == Gender.Male && student.IsLeader, "性别或班干部映射错误");
        Assert(student.Grade == 95 && student.Group == "第一组", "成绩或小组映射错误");
        Assert(student.Notes == "多行\n备注", "跨行备注未完整还原：" + student.Notes);
    }

    private static void FormulaLikeNotesRoundTrip()
    {
        string csv = "序号,姓名,性别,身高(cm),视力,小组,学号,班干部,成绩,备注,座位\r\n"
            + "1,公式甲,男,170,4.9,第一组,001,是,95,'=重点,1排1列\r\n"
            + "2,公式乙,女,160,5.0,第二组,002,否,88,'@提醒,1排2列\r\n"
            + "3,普通丙,男,175,4.8,第三组,003,否,90,'说明,1排3列\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 3 && rows[0].Student.Notes == "=重点"
            && rows[1].Student.Notes == "@提醒" && rows[2].Student.Notes == "'说明",
            "表头模式备注的公式防护前缀还原错误");

        string positional = "位置丁,男,170,4.9,第一组,004,否,95,'- 需关注\r\n";
        StudentImportRow imported = StudentImportParser.ParseText(positional).Single();
        Assert(imported.Error == null && imported.Student.Notes == "- 需关注",
            "位置模式备注的公式防护前缀未还原");
    }

    private static void CustomPropertyCsvImport()
    {
        string csv = "姓名,特长,社团,备注\r\n"
            + "张三,合唱,篮球,'=重点\r\n"
            + "李四,绘画,天文,普通\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 2 && rows[0].Error == null && rows[1].Error == null,
            "自定义属性表头未被识别为学生数据");
        Assert(rows[0].Student.CustomProperties["特长"] == "合唱"
            && rows[0].Student.CustomProperties["社团"] == "篮球"
            && rows[0].Student.Notes == "=重点",
            "自定义属性或公式防护备注未正确导入");
        Assert(rows[0].Provided.HasFlag(StudentImportFields.CustomProperties)
            && rows[1].Student.CustomProperties["特长"] == "绘画",
            "自定义属性覆盖标记或第二行数据丢失");

        string guardedCsv = "姓名," + ClipboardText.CsvField("=观察") + "," + ClipboardText.CsvField("'已有") + "\r\n"
            + "张三," + ClipboardText.CsvField("=主动") + "," + ClipboardText.CsvField("'原文") + "\r\n";
        List<StudentImportRow> guarded = StudentImportParser.ParseText(guardedCsv);
        Assert(guarded.Count == 1 && guarded[0].Error == null
            && guarded[0].Student.CustomProperties.TryGetValue("=观察", out string observant) && observant == "=主动"
            && guarded[0].Student.CustomProperties.TryGetValue("'已有", out string existingQuote) && existingQuote == "'原文"
            && !guarded[0].Student.CustomProperties.ContainsKey("'=观察"),
            "自定义属性表头的公式防护前缀未还原或误改属性名");
    }

    private static ClassGroup HistoryLayoutClass()
    {
        var cls = new ClassGroup
        {
            Classroom = new Classroom(2, 4)
            {
                DeskmateGroups = [
                    [0, 1], [2, 3]
                ]
            }
        };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        cls.Students.Add(a);
        cls.Students.Add(b);
        cls.Classroom.Seats[0, 0].Student = a;
        cls.Classroom.Seats[0, 1].Student = b;
        var snap = new SeatingSnapshot {
            Name = "旧六列布局", Rows = 2, Columns = 6, HasDeskmates = true,
            DeskmateGroups = [
                [0, 1], [2, 3], [4, 5]
            ]
        };
        snap.Assignments.Add(Pair("a", 0, 4));
        snap.Assignments.Add(Pair("b", 0, 5));
        cls.Snapshots.Add(snap);
        return cls;
    }

    private static void HistoryRuleUsesSnapshotLayout()
    {
        ClassGroup cls = HistoryLayoutClass();
        var rule = new SeatingRule(RuleType.SameDeskmateAsPrev, "保持同桌") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"], HistoryCompareCount = 1
        };
        cls.Rules.Add(rule);
        var engine = new RuleEngine(cls.Classroom, cls.Students, cls.Rules);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(engine.EvaluateRule(rule), "快照第5/6列同桌被当前四列布局错误裁掉");

        var negative = new SeatingRule(RuleType.NotSameDeskmateAsPrev, "更换同桌") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"], HistoryCompareCount = 1
        };
        Assert(!engine.EvaluateRule(negative), "负向同桌规则未识别快照布局中的重复同桌");
        cls.Classroom.Seats[0, 1].Student = null;
        cls.Classroom.Seats[0, 2].Student = cls.Students[1];
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(rule), "学生已不同桌，正向同桌规则仍恒真");
        Assert(engine.EvaluateRule(negative), "学生已不同桌，负向同桌规则未满足");
    }

    private static void FairnessUsesSnapshotLayout()
    {
        ClassGroup cls = HistoryLayoutClass();
        List<StudentFairness> result = FairnessAnalyzer.Analyze(cls.Classroom, cls.Students, cls.Snapshots);
        Assert(result.Single(f => f.StudentId == "a").DeskmateRepeatCount == 1,
            "公平统计未按快照六列布局识别重复同桌");
        Assert(result.Single(f => f.StudentId == "b").DeskmateRepeatCount == 1,
            "公平统计未对称识别同桌");
    }

    private static bool EvaluateHistoryRule(ClassGroup cls, RuleType type, bool compareAll)
    {
        var rule = new SeatingRule(type, type.ToString()) {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"], HistoryCompareCount = 2,
            HistoryCompareAll = compareAll
        };
        rule.SetParam(SeatingRule.ParamKeys.Distance, "2");
        RuleDefaults.Apply(rule);
        var engine = new RuleEngine(cls.Classroom, cls.Students, [rule]);
        engine.SetHistorySnapshots(cls.Snapshots);
        return engine.EvaluateRule(rule);
    }

    private static void HistoryParametersStaySynchronized()
    {
        var rule = new SeatingRule(RuleType.SameSeatAsPrev, "历史参数") {
            HistoryCompareCount = 3, HistoryCompareAll = false
        };
        Assert(rule.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 3
            && !rule.GetParamBool(SeatingRule.ParamKeys.All, true), "旧属性修改未同步到命名参数");
        rule.SetParam(SeatingRule.ParamKeys.Count, 2);
        rule.SetParam(SeatingRule.ParamKeys.All, true);
        Assert(rule.HistoryCompareCount == 2 && rule.HistoryCompareAll, "命名参数修改未同步到旧属性");

        string path = TempFile("history-parameters.seat");
        var cls = new ClassGroup();
        cls.Rules.Add(rule);
        ClassFileService.Save(cls, path);
        SeatingRule loaded = ClassFileService.Load(path).Rules.Single();
        Assert(loaded.HistoryCompareCount == 2 && loaded.HistoryCompareAll
            && loaded.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2
            && loaded.GetParamBool(SeatingRule.ParamKeys.All, false), "历史参数保存后发生分歧");
    }

    private static void HistoryRulePolaritySemantics()
    {
        var cls = new ClassGroup
        {
            Classroom = new Classroom(3, 4)
        };
        var a = Student("a", "甲");
        cls.Students.Add(a);
        cls.Classroom.Seats[0, 0].Student = a;
        var same = new SeatingSnapshot { Rows = 3, Columns = 4 };
        same.Assignments.Add(Pair("a", 0, 0));
        cls.Snapshots.Add(same);

        RuleType[] positive = { RuleType.SameSeatAsPrev, RuleType.SameRowAsPrev,
            RuleType.SameColumnAsPrev, RuleType.SameAreaAsPrev };
        RuleType[] negative = { RuleType.NotSameSeatAsPrev, RuleType.NotSameRowAsPrev,
            RuleType.NotSameColumnAsPrev, RuleType.NotSameAreaAsPrev };
        for (int i = 0; i < positive.Length; i++)
        {
            Assert(EvaluateHistoryRule(cls, positive[i], true), positive[i] + " 相同历史应满足");
            Assert(!EvaluateHistoryRule(cls, negative[i], true), negative[i] + " 相同历史应违规");
        }

        cls.Classroom.Seats[0, 0].Student = null;
        // 半径 2：取距离 4 的位置才算“不同区域”
        cls.Classroom.Seats[2, 2].Student = a;
        for (int i = 0; i < positive.Length; i++)
        {
            Assert(!EvaluateHistoryRule(cls, positive[i], true), positive[i] + " 不同历史不应恒真");
            Assert(EvaluateHistoryRule(cls, negative[i], true), negative[i] + " 不同历史应满足");
        }

        cls.Classroom.Seats[2, 2].Student = null;
        cls.Classroom.Seats[0, 0].Student = a;
        var different = new SeatingSnapshot { Rows = 3, Columns = 4 };
        different.Assignments.Add(Pair("a", 1, 1));
        cls.Snapshots.Add(different);
        Assert(!EvaluateHistoryRule(cls, RuleType.SameSeatAsPrev, true), "全部比较模式误把部分相同当全部相同");
        Assert(EvaluateHistoryRule(cls, RuleType.SameSeatAsPrev, false), "任一比较模式未识别部分相同");
        Assert(!EvaluateHistoryRule(cls, RuleType.NotSameSeatAsPrev, true), "全部比较模式误把部分不同当全部不同");
        Assert(EvaluateHistoryRule(cls, RuleType.NotSameSeatAsPrev, false), "任一比较模式未识别部分不同");
        cls.Snapshots.Clear();
        Assert(!EvaluateHistoryRule(cls, RuleType.SameSeatAsPrev, true), "正向历史规则在无历史时不应恒真");
        Assert(EvaluateHistoryRule(cls, RuleType.NotSameSeatAsPrev, true), "负向历史规则在无历史时应自然满足");
    }

    private static void HistoryAreaRadiusBoundary()
    {
        var cls = new ClassGroup { Classroom = new Classroom(3, 4) };
        var a = Student("a", "甲");
        cls.Students.Add(a);
        cls.Classroom.Seats[0, 1].Student = a; // 当前 (0,1)
        var snap = new SeatingSnapshot { Rows = 3, Columns = 4 };
        snap.Assignments.Add(Pair("a", 0, 0)); // 上次 (0,0)，曼哈顿距离 1
        cls.Snapshots.Add(snap);

        var rule = new SeatingRule(RuleType.SameAreaAsPrev, "区域半径") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"], HistoryCompareCount = 1, HistoryCompareAll = true
        };
        rule.SetParam(SeatingRule.ParamKeys.Distance, "1");
        RuleDefaults.Apply(rule);
        var engine = new RuleEngine(cls.Classroom, cls.Students, [rule]);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(engine.EvaluateRule(rule), "距离恰好等于半径时应视为同一区域");

        rule.SetParam(SeatingRule.ParamKeys.Distance, "0");
        engine = new RuleEngine(cls.Classroom, cls.Students, [rule]);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(engine.EvaluateRule(rule), "半径低于 1 时应按 1 处理（隔壁算同一区域）");

        cls.Classroom.Seats[0, 1].Student = null;
        cls.Classroom.Seats[1, 1].Student = a; // 当前 (1,1)，距离 2
        rule.SetParam(SeatingRule.ParamKeys.Distance, "1");
        engine = new RuleEngine(cls.Classroom, cls.Students, [rule]);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(!engine.EvaluateRule(rule), "距离超过半径时不应视为同一区域");
    }

    private static void GenderBalanceTerminationWithUnknownGender()
    {
        var room = new Classroom(3, 4);
        var students = new List<Student> {
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        };
        students[0].Gender = Gender.Male;
        students[1].Gender = Gender.Female;
        students[2].Gender = Gender.Other;
        students[3].Gender = Gender.Unspecified;

        var mix = new SeatingRule(RuleType.GenderMix, "男女同桌") {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        // 前 3 排全部禁止 => 所有空位都被该硬约束覆盖，旧逻辑会死循环。
        var forbid = new SeatingRule(RuleType.NotInFrontRows, "丙不坐前排") {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["c"],
            Priority = RulePriority.Hard
        };
        forbid.SetParam(SeatingRule.ParamKeys.N, "3");

        SeatingResult result = null;
        var thread = new Thread(() =>
        {
            var solver = new SeatingSolver(room, students, [mix, forbid]) { MaxSeconds = 1, Seed = 7 };
            result = solver.Solve();
        });
        thread.IsBackground = true;
        thread.Start();
        Assert(thread.Join(8000), "性别平衡初始化在无可用座位时空转（疑似死循环）");
        Assert(result != null, "性别平衡初始化未返回结果");
        Assert(room.GetActiveSeats().Count(s => s.Student != null) == students.Count,
            "求解结束后仍有学生未落座");
    }

    private static void ConsecutiveRulesUseSnapshotLayout()
    {
        var cls = new ClassGroup
        {
            Classroom = new Classroom(10, 4)
        };
        var a = Student("a", "甲");
        cls.Students.Add(a);
        cls.Classroom.Seats[9, 0].Student = a;
        var snap = new SeatingSnapshot { Rows = 7, Columns = 6 };
        snap.Assignments.Add(Pair("a", 6, 0));
        cls.Snapshots.Add(snap);

        var back = new SeatingRule(RuleType.NotBackRowConsecutive, "后排连续") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        back.SetParam(SeatingRule.ParamKeys.N, "1");
        var engine = new RuleEngine(cls.Classroom, cls.Students, [back]);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(!engine.EvaluateRule(back), "历史最后一排仍按当前十行布局判断");

        var range = new SeatingRule(RuleType.NotConsecutiveInSeatRange, "范围连续") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"], SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "1"
        };
        range.SetParam(SeatingRule.ParamKeys.Count, "1");
        engine = new RuleEngine(cls.Classroom, cls.Students, [range]);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(!engine.EvaluateRule(range), "历史座位范围仍按当前行列布局判断");
    }

    private static void AllRuleTypesEvaluate()
    {
        var room = new Classroom(3, 6);
        var students = new List<Student> {
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        };
        students[0].IsLeader = true; students[1].IsLeader = true;
        students[0].Group = "一"; students[1].Group = "一";
        students[2].Group = "二"; students[3].Group = "二";
        for (int i = 0; i < students.Count; i++)
        {
            students[i].Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            students[i].Height = 155 + i * 5;
            students[i].Grade = 70 + i * 5;
            room.Seats[i / 2, (i % 2) * 2].Student = students[i];
        }
        var snap = SeatingSnapshot.FromClassroom(room, "历史", SnapshotType.Manual);
        var history = new List<SeatingSnapshot> { snap };
        List<string> ids = students.Select(s => s.Id).ToList();
        foreach (RuleType type in Enum.GetValues(typeof(RuleType)))
        {
            var rule = new SeatingRule(type, type.ToString()) {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = new(ids), TargetRow = 0, TargetColumn = 0,
                SeatRangeValue = "1"
            };
            RuleDefaults.Apply(rule);
            var engine = new RuleEngine(room, students, [rule]);
            engine.SetHistorySnapshots(history);
            bool satisfied = engine.EvaluateRule(rule);
            double penalty = engine.GetRulePenalty(rule);
            Assert(!double.IsNaN(penalty) && !double.IsInfinity(penalty),
                type + " 评价产生非法罚分；满足状态=" + satisfied);
            ObjectiveVector objective = engine.EvaluateObjective();
            Assert(objective.Levels.Count == 4
                && objective.Levels[0].Priority == RulePriority.Hard
                && objective.Levels[1].Priority == RulePriority.High
                && objective.Levels[2].Priority == RulePriority.Medium
                && objective.Levels[3].Priority == RulePriority.Low,
                type + " 目标向量层序不正确");
            foreach (ObjectiveLevelSummary level in objective.Levels)
                Assert(!double.IsNaN(level.DeviationSum) && !double.IsInfinity(level.DeviationSum)
                    && !double.IsNaN(level.WorstDeviation) && !double.IsInfinity(level.WorstDeviation),
                    type + " 目标向量产生非法偏差");
        }
    }

    /// <summary>
    /// 规则目录逐类型自洽（第 42 轮五面对账）：每种动作的参数都要有标签与取值说明，
    /// 数值默认值落在可填区间内、枚举默认值在候选项里、布尔默认值写法正确，
    /// 并且“按目录默认值补齐的新规则”必须能通过编辑器/预检/诊断共用的参数校验。
    /// </summary>
    private static void CatalogParamSpecsSelfConsistent()
    {
        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            Assert(!string.IsNullOrWhiteSpace(info.Name) && !string.IsNullOrWhiteSpace(info.Help)
                && !string.IsNullOrWhiteSpace(info.Example),
                info.Type + " 缺少动作名、用途说明或示例句子");
            Assert(!string.IsNullOrWhiteSpace(info.Category), info.Type + " 未归入任何分类");

            foreach (RuleParamSpec spec in info.Params)
            {
                string tag = info.Type + "." + spec.Key;
                Assert(!string.IsNullOrWhiteSpace(spec.Key) && !string.IsNullOrWhiteSpace(spec.Label)
                    && !string.IsNullOrWhiteSpace(spec.Help), tag + " 缺少标签或取值说明");
                Assert(spec.Label.Trim() == spec.Label && spec.Help.Trim() == spec.Help,
                    tag + " 的标签或说明首尾有空白");
                switch (spec.Type)
                {
                    case ParamValueType.Int:
                    case ParamValueType.Double:
                        Assert(spec.Options == null || spec.Options.Length == 0,
                            tag + " 数值参数不应带枚举候选项");
                        Assert(spec.Max > spec.Min, tag + " 可填区间无效：" + spec.Min + "~" + spec.Max);
                        Assert(spec.Step > 0, tag + " 步进必须为正数：" + spec.Step);
                        Assert(double.TryParse(spec.DefaultValue,
                            System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out double value),
                            tag + " 默认值不是数字：" + spec.DefaultValue);
                        Assert(value >= spec.Min && value <= spec.Max,
                            tag + " 默认值 " + spec.DefaultValue + " 超出可填区间 "
                            + spec.Min + "~" + spec.Max);
                        if (spec.Type == ParamValueType.Int)
                        {
                            Assert(Math.Abs(value - Math.Round(value)) < 1e-9,
                                tag + " 整数参数的默认值不是整数：" + spec.DefaultValue);
                            Assert(spec.Min >= 0, tag + " 整数参数允许负数下限：" + spec.Min);
                        }
                        break;
                    case ParamValueType.Enum:
                        Assert(spec.Options != null && spec.Options.Length > 0,
                            tag + " 枚举参数没有候选项");
                        Assert(spec.Options != null
                            && spec.Options.Contains(spec.DefaultValue),
                            tag + " 默认值不在候选项里：" + spec.DefaultValue);
                        break;
                    case ParamValueType.Bool:
                        Assert(spec.DefaultValue == "True" || spec.DefaultValue == "False",
                            tag + " 布尔参数的默认值写法不正确：" + spec.DefaultValue);
                        break;
                }
            }

            var seeded = new SeatingRule(info.Type, info.Name);
            seeded.ApplyCatalogDefaults();
            Assert(RuleInput.ValidateParams(seeded, out string problem),
                info.Type + " 按目录默认值补齐后仍无法通过参数校验：" + problem);
        }
    }

    /// <summary>
    /// 正反向别名结构对账：反向别名必须与正向动作有相同的参数表、作用对象、分类与宽泛标记，
    /// 并且只由唯一一个正向动作声明，避免旧文件里的别名在编辑器、签名与统计口径里被区别对待。
    /// </summary>
    private static void CatalogPolarityAliasShapesMatch()
    {
        Dictionary<RuleType, List<RuleType>> owners = [];
        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            if (info.NegativeEquivalent == null) continue;
            RuleType alias = info.NegativeEquivalent.Value;
            Assert(alias != info.Type, info.Type + " 把自己声明成反向别名");
            if (!owners.TryGetValue(alias, out List<RuleType> list))
                owners[alias] = list = [];
            list.Add(info.Type);
        }

        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            if (info.NegativeEquivalent == null) continue;
            RuleType alias = info.NegativeEquivalent.Value;
            RuleTypeInfo negative = RuleCatalog.Get(alias);
            Assert(negative != null, "反向别名不在目录里，旧文件将无法显示：" + alias);
            if (negative == null) continue;
            Assert(negative.NegativeEquivalent == null,
                "反向别名不应再声明 WithPolarity：" + alias);
            Assert(owners[alias].Count == 1,
                "反向别名被多个正向动作声明：" + alias + " → " + string.Join(",", owners[alias]));
            Assert(negative.Subject == info.Subject,
                "正反向作用对象不一致：" + info.Type + "/" + alias);
            Assert(negative.Category == info.Category,
                "正反向分类不一致：" + info.Type + "/" + alias);
            Assert(negative.Graded == info.Graded,
                "正反向宽泛标记不一致：" + info.Type + "/" + alias);
            Assert(string.IsNullOrWhiteSpace(negative.Criteria)
                || !string.IsNullOrWhiteSpace(info.Criteria) || !string.IsNullOrWhiteSpace(negative.Criteria),
                "反向别名判定口径异常：" + alias);
            // 参数标签可按正/反方向措辞（如“距离上限N”与“距离下限N”），但键、类型、
            // 默认值与可填区间必须一致：旧文件直接存反向别名时，加载会改写成正向动作并按
            // 正向条目补默认值，区间或默认值不同会让同一条规则的取值发生变化。
            string PositiveSpecs(RuleTypeInfo entry) => string.Join(",", entry.Params.Select(spec =>
                spec.Key + ":" + spec.Type + ":" + spec.DefaultValue + ":" + spec.Min + "~" + spec.Max
                + "/" + spec.Step));
            Assert(PositiveSpecs(info) == PositiveSpecs(negative),
                "正反向参数的键/类型/默认值/区间不一致：" + info.Type + "=[" + PositiveSpecs(info)
                + "] " + alias + "=[" + PositiveSpecs(negative) + "]");

            // 同一份判定写成“正向动作 + 禁止出现”或旧文件里的“反向别名”，签名与句子必须等价。
            var folded = new SeatingRule(info.Type, "对账") { Polarity = RulePolarity.Negative };
            RuleDefaults.Apply(folded);
            var stored = new SeatingRule(alias, "对账");
            RuleDefaults.Apply(stored);
            Assert(folded.GetSemanticSignature() == stored.GetSemanticSignature(),
                "反向别名与正向加禁止出现的语义签名不一致：" + alias);
            Assert(stored.RuleType == folded.RuleType && stored.Polarity == folded.Polarity,
                "旧文件里的反向别名未规范成与“正向动作 + 禁止出现”完全相同的存储形态：" + alias);
        }
    }

    /// <summary>
    /// 预设参数与目录声明对账（第 42 轮）：场景预设与规则子预设写入的每个参数键都必须是
    /// 该动作在目录里声明过的参数，座位范围只能写给“使用座位范围”的动作，
    /// 并且设成“禁止出现”的预设必须真的带反向语义，避免方向设置在五面里静默失效。
    /// </summary>
    private static void RulePresetParamsDeclared()
    {
        HashSet<string> presetNames = [];
        foreach (RulePreset preset in RulePresets.All())
        {
            Assert(presetNames.Add(preset.Name), "场景预设重名：" + preset.Name);
            foreach (SeatingRule rule in preset.Rules)
                AssertPresetParamsDeclared(rule, "场景预设“" + preset.Name + "”");
        }

        foreach (RuleSubPreset sub in RuleSubPresetCatalog.All)
        {
            Assert(RuleCatalog.Get(sub.TargetType) != null,
                "规则子预设的动作不在目录里：" + sub.Id);
            if (sub.SeatRange.HasValue)
            {
                Assert(RuleCatalog.UsesSeatRange(sub.TargetType),
                    "规则子预设给不使用座位范围的动作设了座位范围：" + sub.Id);
            }
            else
            {
                Assert(string.IsNullOrEmpty(sub.SeatRangeValue),
                    "规则子预设没有选座位范围却写了范围取值：" + sub.Id);
            }
            AssertPresetParamsDeclared(sub.CreateRule(), "规则子预设“" + sub.Id + "”");
        }
    }

    private static void AssertPresetParamsDeclared(SeatingRule rule, string tag)
    {
        RuleTypeInfo info = RuleCatalog.Get(rule.GetEffectiveType());
        Assert(info != null, tag + " 的动作不在目录里：" + rule.RuleType);
        if (info == null) return;
        Assert(!RuleCatalog.IsNegativeOnlyType(rule.RuleType),
            tag + " 的预设动作是隐藏的反向别名，应存成正向动作加方向：" + rule.RuleType);
        Assert(rule.Polarity != RulePolarity.Negative || rule.IsNegativeDirection,
            tag + " 设了“禁止出现”却没有反向语义：" + rule.RuleType);
        HashSet<string> declared = [];
        foreach (RuleParamSpec spec in info.Params) declared.Add(spec.Key);
        foreach (KeyValuePair<string, string> kv in rule.Parameters)
        {
            Assert(declared.Contains(kv.Key), tag + " 设置了目录未声明的参数 "
                + kv.Key + "（动作 " + rule.RuleType + "）");
            Assert(!string.IsNullOrWhiteSpace(kv.Value), tag + " 参数 " + kv.Key + " 的预设值为空");
        }
        string sentence = rule.GetSentence([]);
        Assert(!string.IsNullOrWhiteSpace(sentence)
            && !sentence.Contains(rule.RuleType.ToString())
            && !sentence.Contains(rule.GetEffectiveType().ToString()),
            tag + " 预设规则的说明出现了英文类型名：" + sentence);
    }

    /// <summary>
    /// 旧版“不能连续N次坐最后一排/第一排”缺少规则名时，五面（列表、句子、报告、诊断、编辑）
    /// 都要按迁移后的目录动作显示中文名，不能把英文枚举名当成规则名写回文件。
    /// </summary>
    private static void LegacyConsecutiveRulesGetNameLocalized()
    {
        string migratedName = RuleCatalog.Get(RuleType.NotConsecutiveInSeatRange).Name;
        Assert(RuleCatalog.GetActionName(RuleType.NotBackRowConsecutive) == migratedName
            && RuleCatalog.GetActionName(RuleType.NotFrontRowConsecutive) == migratedName
            && RuleCatalog.GetActionName(RuleType.MustBeFrontRow) == "坐在前N排",
            "旧迁移类型的动作名兜底不正确");

        string path = TempFile("legacy-consecutive-name.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=consec-no-name|Type=NotBackRowConsecutive|Selector=Individual|Students=a|Params=N=1",
            "Rule=Id=consec-empty-name|Type=NotFrontRowConsecutive|Name=|Selector=Individual|Students=a|Params=Count=2");
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Count == 2, "旧连续规则加载数量异常：" + loaded.Rules.Count);
        foreach (SeatingRule rule in loaded.Rules)
        {
            Assert(rule.RuleType == RuleType.NotConsecutiveInSeatRange,
                "旧连续类型未按通用座位范围规则加载：" + rule.Id);
            Assert(!rule.Name.Contains("Consecutive"),
                "缺少名称的旧连续规则把英文枚举名当成了规则名：" + rule.Name);
            Assert(RuleTree.DisplayName(rule) == migratedName,
                "旧连续规则在规则列表里未显示目录动作名：" + RuleTree.DisplayName(rule));
            string sentence = rule.GetSentence(loaded.Students);
            Assert(sentence.Contains(migratedName) && !sentence.Contains("Consecutive"),
                "旧连续规则的句子化描述出现英文类型名：" + sentence);
        }
        Assert(loaded.Rules[0].Name == migratedName,
            "缺名的旧连续规则未按迁移后的目录动作命名：" + loaded.Rules[0].Name);

        string savedPath = TempFile("legacy-consecutive-name-saved.seat");
        ClassFileService.Save(loaded, savedPath);
        string saved = File.ReadAllText(savedPath);
        Assert(saved.Contains("Name=" + migratedName)
            && !saved.Contains("NotBackRowConsecutive") && !saved.Contains("NotFrontRowConsecutive"),
            "旧连续规则保存后仍带英文类型名或英文规则名");
    }

    private static void CompositeTreeAndCache()
    {
        var room = new Classroom(2, 4);
        var a = Student("a", "甲"); var b = Student("b", "乙"); var c = Student("c", "丙");
        var students = new List<Student> { a, b, c };
        room.Seats[0, 0].Student = a; room.Seats[0, 1].Student = b; room.Seats[1, 0].Student = c;
        var sameRow = new SeatingRule(RuleType.SameRowRequired, "同排") {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"]
        };
        var sameColumn = new SeatingRule(RuleType.SameColumnRequired, "同列") {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"]
        };
        var and = new SeatingRule(RuleType.CompositeAnd, "与") { IsComposite = true,
            CompositeOp = CompositeOperator.And, ChildRuleIds = [sameRow.Id, sameColumn.Id] };
        var or = new SeatingRule(RuleType.CompositeOr, "或") { IsComposite = true,
            CompositeOp = CompositeOperator.Or, ChildRuleIds = [sameRow.Id, sameColumn.Id] };
        var xor = new SeatingRule(RuleType.CompositeXor, "异或") { IsComposite = true,
            CompositeOp = CompositeOperator.Xor, ChildRuleIds = [sameRow.Id, sameColumn.Id] };
        var not = new SeatingRule(RuleType.CompositeNot, "非") { IsComposite = true,
            CompositeOp = CompositeOperator.Not, ChildRuleIds = [sameColumn.Id] };
        var root = new SeatingRule(RuleType.CompositeAnd, "根") { IsComposite = true,
            CompositeOp = CompositeOperator.And, ChildRuleIds = [or.Id, not.Id] };
        var rules = new List<SeatingRule> { sameRow, sameColumn, and, or, xor, not, root };
        var engine = new RuleEngine(room, students, rules);
        Assert(engine.EvaluateRule(or) && engine.EvaluateRule(xor) && engine.EvaluateRule(not),
            "组合运算符结构评价错误");
        Assert(!engine.EvaluateRule(and) && engine.EvaluateRule(root), "嵌套组合树评价错误");
        Assert(!engine.IsStandaloneRule(sameRow) && !engine.IsStandaloneRule(or) && engine.IsStandaloneRule(root),
            "组合后代被重复当作顶层规则");

        room.Seats[0, 1].Student = null; room.Seats[1, 1].Student = b;
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(sameRow) && !engine.EvaluateRule(sameColumn),
            "座位变化后学生座位缓存未正确失效");
        Assert(!engine.EvaluateRule(or) && !engine.EvaluateRule(root), "缓存失效后组合树仍使用旧结果");
    }

    private static void VisionParseContract()
    {
        Assert(VisionHelper.TryParse("4.9", out double v) && Math.Abs(v - 4.9) < 0.001,
            "4.9 未按 4.9 解析");
        Assert(VisionHelper.TryParse("1.0", out v) && Math.Abs(v - 5.0) < 0.001,
            "旧写法 1.0 未换算为 5.0");
        Assert(VisionHelper.TryParse("5", out v) && Math.Abs(v - 5.0) < 0.001,
            "整数 5 未解析为 5.0");
        Assert(!VisionHelper.TryParse("", out _), "空视力不应视为有效");
        Assert(!VisionHelper.TryParse("abc", out _), "非数字视力不应视为有效");
        Assert(!VisionHelper.TryParse("9.9", out _), "超出 5.3 的视力不应视为有效");
        Assert(!VisionHelper.TryParse("-1", out _), "负数视力不应视为有效");
    }

    private static void ImportInvalidVision()
    {
        string csv = "姓名,视力\r\n张三,abc\r\n李四,4.9\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 2, "视力导入行数错误：" + rows.Count);
        Assert(!rows[0].Provided.HasFlag(StudentImportFields.Vision),
            "无效视力不应标记为已提供");
        Assert(double.IsNaN(rows[0].Student.Vision),
            "无效视力应保持未填写：" + rows[0].Student.Vision);
        Assert(rows[0].Warnings.Any(w => w.Contains("视力")), "无效视力未产生警告");
        Assert(rows[1].Provided.HasFlag(StudentImportFields.Vision)
            && Math.Abs(rows[1].Student.Vision - 4.9) < 0.001,
            "有效视力未正常导入");
    }

    private static void ClipboardPrefixAndCase()
    {
        var rule = new SeatingRule(RuleType.FixedPosition, "固定")
        {
            StudentIds = ["ABC"]
        };
        string json = CrossClassClipboard.BuildJson([rule], [Student("ABC", "甲")]);
        RuleTransferPackage package = CrossClassClipboard.Read("导出说明\n" + json);
        Assert(package != null && package.Rules.Count == 1 && package.Students.Count == 1,
            "带前缀说明的剪贴板内容未能读取");

        var copied = new SeatingRule(RuleType.FixedPosition, "固定")
        {
            StudentIds = ["abc"]
        };
        List<SeatingRule> imported = CrossClassClipboard.ImportRules(
            [copied], new List<string> { "ABC" }, new List<string>());
        Assert(imported.Count == 1 && imported[0].StudentIds.Count == 1,
            "学生 Id 大小写不同导致引用被错误移除");
    }

    private static void SolverSeedReusableInstance()
    {
        var room = new Classroom(4, 2);
        var students = new List<Student> {
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        };
        var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定甲")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        var snap = new SeatingSnapshot { Rows = 4, Columns = 2 };
        snap.Assignments.Add(Pair("a", 0, 0));
        snap.Assignments.Add(Pair("b", 0, 1));
        snap.Assignments.Add(Pair("c", 1, 0));
        snap.Assignments.Add(Pair("d", 1, 1));
        var solver = new SeatingSolver(room, students, [fixedRule]) { Seed = 20261121 };
        solver.SetHistorySnapshots([snap]);

        SeatingResult first = solver.Solve();
        string firstLayout = FlattenLayout(room);
        SeatingResult second = solver.Solve();
        string secondLayout = FlattenLayout(room);
        Assert(first.IsSuccess && second.IsSuccess, "同一实例连续求解失败");
        Assert(firstLayout == secondLayout, "同一实例固定种子连续求解布局不一致");
    }

    private static void SolverStrengthProfiles()
    {
        Assert(SeatingSolver.ResolveMaxSeconds(10, SolveStrength.Low) == 5
            && SeatingSolver.ResolveMaxSeconds(10, SolveStrength.Balanced) == 10
            && SeatingSolver.ResolveMaxSeconds(10, SolveStrength.High) == 20,
            "求解强度未正确换算时间预算");
        Assert(SeatingSolver.ResolveMaxSeconds(0, SolveStrength.High) == 0
            && SeatingSolver.ResolveMaxSeconds(1, SolveStrength.Low) == 1
            && SeatingSolver.ResolveMaxSeconds(120, SolveStrength.High) == 120,
            "求解强度时间边界处理错误");
        Assert(SolveStrengthExtensions.Parse("high", SolveStrength.Balanced) == SolveStrength.High
            && SolveStrengthExtensions.Parse("invalid", SolveStrength.Low) == SolveStrength.Low,
            "求解强度文本解析或非法值回退错误");

        static SeatingResult Run(SolveStrength strength)
        {
            var room = new Classroom(3, 2);
            var students = new List<Student>();
            for (int i = 0; i < 6; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = 4.0 + i * 0.1;
                student.Height = 180 - i * 5;
                students.Add(student);
            }
            List<SeatingRule> rules =
            [
                new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium },
                new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
            ];
            // 本测试验证各强度档的搜索工作量差异，需保持软约束持续未达标以驱动搜索。
            foreach (SeatingRule rule in rules)
            {
                rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
            }
            var solver = new SeatingSolver(room, students, rules)
            {
                Strength = strength,
                MaxSeconds = 2,
                Seed = 20261126
            };
            return solver.Solve();
        }

        SeatingResult low = Run(SolveStrength.Low);
        SeatingResult balanced = Run(SolveStrength.Balanced);
        SeatingResult high = Run(SolveStrength.High);
        Assert(low.TimeLimitSeconds == 1 && balanced.TimeLimitSeconds == 2 && high.TimeLimitSeconds == 4,
            "结果未记录强度换算后的实际时间上限");
        Assert(low.Iterations < balanced.Iterations,
            "均衡档核心迭代未高于快速档：" + low.Iterations + "/" + balanced.Iterations);
        Assert(high.Evaluations > balanced.Evaluations,
            "强力档未增加实际搜索评估：" + high.Evaluations + "/" + balanced.Evaluations);
        Assert(high.Strength == SolveStrength.High && high.GetSummary().Contains("强力")
            && high.GetSummary().Contains("4秒"), "结果摘要未显示求解强度与实际上限");
    }

    private static void SolverRepairEscapesSwapLocalOptima()
    {
        var rotationRoom = new Classroom(1, 4);
        var rotationStudents = new List<Student>
        {
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        };
        var rotationRules = BuildExactSeatRules(rotationStudents);
        AssignOrder(rotationRoom, rotationStudents, ["b", "c", "d", "a"]);
        var rotationSolver = new SeatingSolver(rotationRoom, rotationStudents, rotationRules.Rules);
        Assert(!new RuleEngine(rotationRoom, rotationStudents, rotationRules.Rules).EvaluateRule(rotationRules.Root),
            "四循环构造的初始布局不应满足精确座位组合");
        Assert(!RepairCurrentLayout(rotationSolver, 0), "普通交换不应误报改善");
        Assert(RepairCurrentLayout(rotationSolver, 4), "区段旋转未跳出四循环局部最优");
        AssertLayout(rotationRoom, ["a", "b", "c", "d"]);

        var cycleRoom = new Classroom(1, 5);
        var cycleStudents = new List<Student>
        {
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"),
            Student("d", "丁"), Student("e", "戊")
        };
        var cycleRules = BuildExactSeatRules(cycleStudents);
        AssignOrder(cycleRoom, cycleStudents, ["c", "b", "e", "d", "a"]);
        var cycleSolver = new SeatingSolver(cycleRoom, cycleStudents, cycleRules.Rules);
        Student original0 = cycleRoom.Seats[0, 0].Student;
        Student original2 = cycleRoom.Seats[0, 2].Student;
        Student original4 = cycleRoom.Seats[0, 4].Student;
        cycleRoom.Seats[0, 0].Student = original4;
        cycleRoom.Seats[0, 2].Student = original0;
        cycleRoom.Seats[0, 4].Student = original2;
        Assert(new RuleEngine(cycleRoom, cycleStudents, cycleRules.Rules).EvaluateRule(cycleRules.Root),
            "测试构造的三循环实际上不能达到精确布局");
        cycleRoom.Seats[0, 0].Student = original0;
        cycleRoom.Seats[0, 2].Student = original2;
        cycleRoom.Seats[0, 4].Student = original4;
        Assert(!RepairCurrentLayout(cycleSolver, 0), "普通交换不应误报改善");
        Assert(RepairCurrentLayout(cycleSolver, 5),
            "三循环未跳出非连续座位局部最优，当前布局=" + FlattenLayout(cycleRoom));
        AssertLayout(cycleRoom, ["a", "b", "c", "d", "e"]);
    }

    private static (List<SeatingRule> Rules, SeatingRule Root) BuildExactSeatRules(List<Student> students)
    {
        List<SeatingRule> rules = [];
        List<string> incorrectRuleIds = [];
        for (int i = 0; i < students.Count; i++)
        {
            string exactId = "exact" + i;
            string incorrectId = "incorrect" + i;
            rules.Add(new SeatingRule(RuleType.MustInSeatRange, "精确座位" + i)
            {
                Id = exactId,
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [students[i].Id],
                Usage = RuleUsage.SubRuleOnly,
                Priority = RulePriority.Hard,
                SeatRange = SeatRangeType.SingleSeat,
                SeatRangeValue = "1," + (i + 1)
            });
            rules.Add(new SeatingRule(RuleType.CompositeNot, "座位错误" + i)
            {
                Id = incorrectId,
                ChildRuleIds = [exactId],
                Usage = RuleUsage.SubRuleOnly,
                Priority = RulePriority.Hard
            });
            incorrectRuleIds.Add(incorrectId);
        }

        // NOT(OR(每个座位错误)) 只有完全正确才满足，且所有不完美布局的偏差都为 1。
        // 普通 AND 会把“部分座位变正确”计为真实改善，无法构造交换局部最优。
        var anyIncorrect = new SeatingRule(RuleType.CompositeOr, "存在座位错误")
        {
            Id = "anyIncorrect",
            ChildRuleIds = incorrectRuleIds,
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard
        };
        var root = new SeatingRule(RuleType.CompositeNot, "精确座位组合")
        {
            Id = "exactRoot",
            ChildRuleIds = [anyIncorrect.Id],
            Priority = RulePriority.Hard
        };
        rules.Add(anyIncorrect);
        rules.Add(root);
        return (rules, root);
    }

    private static void AssignOrder(Classroom room, List<Student> students, List<string> order)
    {
        Dictionary<string, Student> map = students.ToDictionary(s => s.Id);
        for (int i = 0; i < order.Count; i++) room.Seats[0, i].Student = map[order[i]];
    }

    private static void AssertLayout(Classroom room, List<string> expected)
    {
        for (int i = 0; i < expected.Count; i++)
            Assert(room.Seats[0, i].Student?.Id == expected[i],
                "第" + (i + 1) + "座应为" + expected[i] + "，实际为" + room.Seats[0, i].Student?.Id);
    }

    private static bool RepairCurrentLayout(SeatingSolver solver, int cycleSourceLimit)
    {
        MethodInfo method = typeof(SeatingSolver).GetMethod("RepairByPriority",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(method != null, "找不到分层修复入口");
        var sw = Stopwatch.StartNew();
        object value = method.Invoke(solver,
            [sw, CancellationToken.None, 0, 2000, 10, cycleSourceLimit]);
        sw.Stop();
        return value is bool changed && changed;
    }

    private static string FlattenLayout(Classroom room)
    {
        List<string> cells = [];
        for (int r = 0; r < room.Rows; r++)
            for (int c = 0; c < room.Columns; c++)
                cells.Add(r + ":" + c + "=" + (room.Seats[r, c].Student == null
                    ? "" : room.Seats[r, c].Student.Id));
        return string.Join(";", cells);
    }

    private static void PolishTriplePermutationImprovesAndRespectsHardDomain()
    {
        (string Layout, int BadDesks) Run()
        {
            var room = new Classroom(1, 6) { StudentsPerDesk = 2, HasDeskmates = true };
            room.ResetDeskmateGroupsToDefault(2);
            int[] grades = [31, 30, 13, 45, 20, 14];
            List<Student> students = [];
            for (int i = 0; i < grades.Length; i++)
            {
                Student s = Student("p" + i, "学生" + i);
                s.Grade = grades[i];
                s.Height = 150 + i * 3;
                s.Vision = 4.5;
                students.Add(s);
            }
            var gradeRule = new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Low
            };
            gradeRule.SetParam(SeatingRule.ParamKeys.N, "18");
            var hardRule = new SeatingRule(RuleType.MustInSeatRange, "甲限制最左列")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["p0"],
                SeatRange = SeatRangeType.LeftColumns,
                SeatRangeValue = "1",
                Priority = RulePriority.Hard
            };
            hardRule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
            var solver = new SeatingSolver(room, students, [gradeRule, hardRule]);
            MethodInfo init = typeof(SeatingSolver).GetMethod("TryInitializeHardFeasible",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert(init != null, "找不到硬允许域初始化入口");
            object[] initArgs = [null, CancellationToken.None];
            Assert(init.Invoke(solver, initArgs) is bool ok && ok,
                "硬允许域初始化失败：" + initArgs[0]);
            for (int c = 0; c < grades.Length; c++) room.Seats[0, c].Student = students[c];

            var engine = (RuleEngine)GetSolverField(solver, "_ruleEngine");
            double[] curPenalties = (double[])GetSolverField(solver, "_curPenalties");
            int[] curViolations = (int[])GetSolverField(solver, "_curViolations");
            double[] curSums = (double[])GetSolverField(solver, "_curDeviationSums");
            double[] curWorst = (double[])GetSolverField(solver, "_curWorstDeviations");
            engine.InvalidateCache();
            engine.VerifyIncremental = true;
            engine.FastEvaluateByPriority(curPenalties, curViolations, curSums, curWorst);
            Assert(curViolations[RuleEngine.PriorityLevelCount - 1] == 1,
                "构造布局应只有同桌成绩互补未满足，实际=" + curViolations[3]);
            Assert(curSums[RuleEngine.PriorityLevelCount - 1] > 0.5,
                "构造布局的低层偏差和应高于 0.5");
            Array.Copy(curPenalties, (double[])GetSolverField(solver, "_bestPenalties"), RuleEngine.PriorityLevelCount);
            Array.Copy(curViolations, (int[])GetSolverField(solver, "_bestViolations"), RuleEngine.PriorityLevelCount);
            Array.Copy(curSums, (double[])GetSolverField(solver, "_bestDeviationSums"), RuleEngine.PriorityLevelCount);
            Array.Copy(curWorst, (double[])GetSolverField(solver, "_bestWorstDeviations"), RuleEngine.PriorityLevelCount);

            var movable = (List<Seat>)InvokeSolver(solver, "CollectMovableSeats");
            StudentSeatPair[] best = (StudentSeatPair[])InvokeSolver(solver, "SaveAssignment");
            object[] polishArgs = [CancellationToken.None, movable, 0, 4000, best];
            object changed = InvokeSolver(solver, "TryPolishDeskTriplePermutations", polishArgs);
            Assert(changed is bool improved && improved, "三桌全排列补刀未找到逐层不劣化改进");
            Assert((int)polishArgs[2] > 0, "三桌全排列补刀未计入评估次数");
            Assert(engine.LastVerificationError == null,
                "三桌全排列补刀增量评价校验失败：" + engine.LastVerificationError);
            Assert(polishArgs[4] is StudentSeatPair[] updatedBest && updatedBest != best,
                "三桌全排列补刀逐层改善后未刷新最佳布局快照");

            HashSet<string> seen = [];
            int s0Column = -1;
            for (int c = 0; c < grades.Length; c++)
            {
                Student seated = room.Seats[0, c].Student;
                Assert(seated != null, "三桌全排列后出现空座：" + c);
                Assert(seen.Add(seated.Id), "三桌全排列后出现重复学生：" + seated.Id);
                if (seated.Id == "p0") s0Column = c;
            }
            Assert(s0Column >= 0 && s0Column < 1,
                "三桌全排列越过硬允许域，甲所在列=" + s0Column);
            int badDesks = 0;
            for (int desk = 0; desk < 3; desk++)
            {
                int left = room.Seats[0, desk * 2].Student.Grade;
                int right = room.Seats[0, desk * 2 + 1].Student.Grade;
                if (Math.Abs(left - right) < 18) badDesks++;
            }
            Assert(badDesks <= 1, "三桌全排列未减少不达标同桌数：" + badDesks);
            return (FlattenLayout(room), badDesks);
        }

        var first = Run();
        var second = Run();
        Assert(first.Layout == second.Layout && first.BadDesks == second.BadDesks,
            "三桌全排列补刀结果不确定：" + first.Layout + " / " + second.Layout);
    }

    private static void PolishLayerwiseAcceptanceUsesOfficialLayerCaliber()
    {
        var solver = new SeatingSolver(new Classroom(1, 2), [], []);
        MethodInfo method = typeof(SeatingSolver).GetMethod("CompareComponentwiseImprovement",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(method != null, "找不到逐层补刀比较入口");
        int Compare(int[] lv, double[] ls, double[] lw, int[] rv, double[] rs, double[] rw)
        {
            return (int)method.Invoke(solver, [lv, ls, lw, rv, rs, rw]);
        }

        int[] rightViolations = [0, 0, 0, 1];
        double[] rightSums = [0, 0, 0.5, 0.6];
        double[] rightWorst = [0, 0, 0.5, 0.6];
        int[] leftViolations = [0, 0, 0, 1];
        double[] leftSums = [0, 0, 0.5005, 0.55];
        double[] leftWorst = [0, 0, 0.5005, 0.6];

        Assert(Compare(leftViolations, leftSums, leftWorst, rightViolations, rightSums, rightWorst) == 1,
            "严格逐项补刀不应接受容差内的同层劣化");
        SetSolverField(solver, "_polishLayerwiseAcceptance", true);
        Assert(Compare(leftViolations, leftSums, leftWorst, rightViolations, rightSums, rightWorst) == -1,
            "逐层口径补刀应接受官方层比较不劣化的 Low 层改善");

        double[] clearlyWorseMedium = [0, 0, 0.502, 0.55];
        Assert(Compare(leftViolations, clearlyWorseMedium, leftWorst, rightViolations, rightSums, rightWorst) == 1,
            "逐层口径补刀不应接受 Medium 偏差和超出容差的劣化");
        double[] worseWorstMedium = [0, 0, 0.5005, 0.55];
        double[] leftWorstWorse = [0, 0, 0.502, 0.6];
        Assert(Compare(leftViolations, worseWorstMedium, leftWorstWorse, rightViolations, rightSums, rightWorst) == 1,
            "逐层口径补刀在偏差和同分时不应接受 Medium 最坏偏差超出容差的劣化");
        Assert(Compare(rightViolations, rightSums, rightWorst, rightViolations, rightSums, rightWorst) == 0,
            "逐层口径补刀不应把完全同分布局视为改善");
    }

    private static void EmptySeatTripleShiftPolishImprovesAndRespectsHardDomain()
    {
        (string Layout, double MediumSum, double MediumWorst) Run()
        {
            var room = new Classroom(2, 3) { StudentsPerDesk = 1, HasDeskmates = false };
            int[] heights = [180, 170, 160, 150, 140];
            List<Student> students = [];
            for (int i = 0; i < heights.Length; i++)
            {
                Student s = Student("e" + i, "学生" + i);
                s.Height = heights[i];
                s.Vision = 4.5;
                students.Add(s);
            }
            var heightRule = new SeatingRule(RuleType.HeightSort, "身高排序")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            var hardRule = new SeatingRule(RuleType.MustInSeatRange, "甲限最左列")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["e0"],
                SeatRange = SeatRangeType.LeftColumns,
                SeatRangeValue = "1",
                Priority = RulePriority.Hard
            };
            hardRule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
            var solver = new SeatingSolver(room, students, [heightRule, hardRule]);
            MethodInfo init = typeof(SeatingSolver).GetMethod("TryInitializeHardFeasible",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert(init != null, "找不到硬允许域初始化入口");
            object[] initArgs = [null, CancellationToken.None];
            Assert(init.Invoke(solver, initArgs) is bool ok && ok,
                "硬允许域初始化失败：" + initArgs[0]);
            // 前排三名高个、后排两名矮个与一个空座；三连让位应把一名高个移到后排空座。
            room.Seats[0, 0].Student = students[0];
            room.Seats[0, 1].Student = students[1];
            room.Seats[0, 2].Student = students[2];
            room.Seats[1, 0].Student = students[3];
            room.Seats[1, 1].Student = students[4];
            room.Seats[1, 2].Student = null;
            string initialLayout = FlattenLayout(room);

            var engine = (RuleEngine)GetSolverField(solver, "_ruleEngine");
            double[] curPenalties = (double[])GetSolverField(solver, "_curPenalties");
            int[] curViolations = (int[])GetSolverField(solver, "_curViolations");
            double[] curSums = (double[])GetSolverField(solver, "_curDeviationSums");
            double[] curWorst = (double[])GetSolverField(solver, "_curWorstDeviations");
            engine.InvalidateCache();
            engine.VerifyIncremental = true;
            engine.FastEvaluateByPriority(curPenalties, curViolations, curSums, curWorst);
            Assert(curViolations[2] > 0 && curSums[2] > 0.4,
                "构造布局应存在显著 Medium 排序偏差，实际=" + curViolations[2] + "/" + curSums[2]);
            int[] initialViolations = (int[])curViolations.Clone();
            double[] initialSums = (double[])curSums.Clone();
            double[] initialWorst = (double[])curWorst.Clone();
            Array.Copy(curPenalties, (double[])GetSolverField(solver, "_bestPenalties"), RuleEngine.PriorityLevelCount);
            Array.Copy(curViolations, (int[])GetSolverField(solver, "_bestViolations"), RuleEngine.PriorityLevelCount);
            Array.Copy(curSums, (double[])GetSolverField(solver, "_bestDeviationSums"), RuleEngine.PriorityLevelCount);
            Array.Copy(curWorst, (double[])GetSolverField(solver, "_bestWorstDeviations"), RuleEngine.PriorityLevelCount);
            StudentSeatPair[] best = (StudentSeatPair[])InvokeSolver(solver, "SaveAssignment");
            long evaluationsBefore = engine.EvaluationCount;
            object[] polishArgs = [CancellationToken.None, best];
            object changed = InvokeSolver(solver, "TryPolishTripleShiftToEmpty", polishArgs);
            Assert(changed is bool improved && improved,
                "空座三连让位补刀未找到逐层不劣化的排序改进");
            Assert(engine.EvaluationCount > evaluationsBefore, "空座三连让位补刀未计入评估次数");
            Assert(engine.LastVerificationError == null,
                "空座三连让位补刀增量评价校验失败：" + engine.LastVerificationError);
            Assert(polishArgs[1] is StudentSeatPair[] updatedBest && updatedBest != best,
                "空座三连让位补刀逐层改善后未刷新最佳布局快照");

            int[] afterViolations = (int[])GetSolverField(solver, "_curViolations");
            double[] afterSums = (double[])GetSolverField(solver, "_curDeviationSums");
            double[] afterWorst = (double[])GetSolverField(solver, "_curWorstDeviations");
            for (int level = 0; level < RuleEngine.PriorityLevelCount; level++)
            {
                Assert(afterViolations[level] <= initialViolations[level],
                    "空座三连让位补刀使未满足数变差：" + level);
                Assert(afterSums[level] <= initialSums[level],
                    "空座三连让位补刀使偏差和变差：" + level);
                Assert(afterWorst[level] <= initialWorst[level],
                    "空座三连让位补刀使最坏偏差变差：" + level);
            }
            Assert(afterSums[2] < initialSums[2],
                "空座三连让位补刀未严格改善 Medium 偏差和：" + afterSums[2] + " vs " + initialSums[2]
                + "，未满足数 " + afterViolations[2] + " vs " + initialViolations[2]
                + "，最坏偏差 " + afterWorst[2] + " vs " + initialWorst[2]);

            string afterLayout = FlattenLayout(room);
            Assert(afterLayout != initialLayout, "空座三连让位补刀返回改善但布局未变化");
            HashSet<string> seen = [];
            for (int r = 0; r < room.Rows; r++)
                for (int c = 0; c < room.Columns; c++)
                {
                    Student seated = room.Seats[r, c].Student;
                    if (seated == null) continue;
                    Assert(seen.Add(seated.Id), "空座三连让位后出现重复学生：" + seated.Id);
                    if (seated.Id == "e0")
                        Assert(c == 0, "空座三连让位越过硬允许域，e0 所在列=" + c);
                }
            Assert(seen.Count == students.Count, "空座三连让位后学生数不一致：" + seen.Count);
            return (afterLayout, afterSums[2], afterWorst[2]);
        }

        var first = Run();
        var second = Run();
        Assert(first.Layout == second.Layout && first.MediumSum == second.MediumSum
            && first.MediumWorst == second.MediumWorst,
            "空座三连让位补刀结果不确定：" + first.Layout + " / " + second.Layout);
    }

    private static void PreflightFixedClaimDedupe()
    {
        var room = new Classroom(2, 3);
        var students = new List<Student> { Student("a", "甲"), Student("b", "乙") };
        SeatingRule Fixed(string id, string name)
        {
            return new SeatingRule(RuleType.FixedPosition, name)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [id],
                Priority = RulePriority.Hard,
                TargetRow = 0,
                TargetColumn = 0
            };
        }

        var sameStudent = new RuleEngine(room, students, [Fixed("a", "固定1"), Fixed("a", "固定2")]);
        List<string> messages = sameStudent.CollectPreflightMessages();
        Assert(!messages.Any(m => m.Contains("同一名学生")), "同一学生重复固定被误报");
        Assert(!messages.Any(m => m.Contains("同一个座位")), "同一学生固定同一座位被误报");

        var twoStudents = new RuleEngine(room, students, [Fixed("a", "固定1"), Fixed("b", "固定2")]);
        messages = twoStudents.CollectPreflightMessages();
        Assert(messages.Any(m => m.Contains("同一个座位")), "两名学生争用同一座位未报警");
    }

    private static void DeskmateGroupDedupe()
    {
        var room = new Classroom(2, 4);
        room.DeskmateGroups =
        [
            new List<int> { 0, 0, 1 },
            new List<int> { 2, 2 },
            new List<int> { 3 }
        ];
        room.EnsureDeskmateGroups();
        // 单列组表示“该列没有同桌”，去重后必须保留，否则拆开的同桌关系会闪回默认分组。
        Assert(room.DeskmateGroups.Count == 3
            && room.DeskmateGroups[0].Count == 2
            && room.DeskmateGroups[0][0] == 0
            && room.DeskmateGroups[0][1] == 1
            && room.DeskmateGroups[1].Count == 1 && room.DeskmateGroups[1][0] == 2
            && room.DeskmateGroups[2].Count == 1 && room.DeskmateGroups[2][0] == 3,
            "同桌分组去重结果错误");
        Seat seat = room.Seats[0, 0];
        Seat deskmate = room.GetDeskmateSeat(seat);
        Assert(deskmate != null && !ReferenceEquals(seat, deskmate) && deskmate.Column == 1,
            "同桌座位仍可能指向自身或错误列");
    }

    private static void MultiStudentDeskRoundTrip()
    {
        var room = new Classroom(3, 14);
        long version = room.LayoutVersion;
        room.StudentsPerDesk = 99;
        Assert(room.StudentsPerDesk == 6 && room.LayoutVersion > version, "每桌人数未钳制到 1～6 或未使布局缓存失效");
        room.ResetDeskmateGroupsToDefault();
        Assert(room.DeskmateGroups.Count == 3
            && room.DeskmateGroups[0].SequenceEqual(new[] { 0, 1, 2, 3, 4, 5 })
            && room.DeskmateGroups[1].SequenceEqual(new[] { 6, 7, 8, 9, 10, 11 })
            && room.DeskmateGroups[2].SequenceEqual(new[] { 12, 13 }),
            "六人桌默认分组错误");
        Assert(room.AreDeskmates(0, 5) && room.AreDeskmates(12, 13) && !room.AreDeskmates(5, 6),
            "多人桌组内或组间关系判定错误");
        Assert(room.GetDeskmateGroup(5).Count == 6, "多人桌未返回全部同组成员");
        var cls = new ClassGroup { Classroom = room };
        string path = TempFile("six-student-desks.seat");
        ClassFileService.Save(cls, path);
        Classroom loaded = ClassFileService.Load(path).Classroom;
        Assert(loaded.StudentsPerDesk == 6 && loaded.DeskmateGroups.Count == 3
            && loaded.GetDeskmateGroup(5).Count == 6, "多人同桌设置保存后丢失");
        room.StudentsPerDesk = 0;
        Assert(room.StudentsPerDesk == 1, "每桌人数下限未生效");
    }

    private static void DeskmateGroupsCoverEveryColumn()
    {
        var room = new Classroom(2, 6) { DeskmateGroups = [[0, 1, 2]] };
        room.EnsureDeskmateGroups();
        Assert(room.DeskmateGroups.Count == 4
            && room.AreDeskmates(0, 2)
            && room.GetDeskmateGroup(3).SequenceEqual(new[] { 3 })
            && room.GetDeskmateGroup(4).SequenceEqual(new[] { 4 })
            && room.GetDeskmateGroup(5).SequenceEqual(new[] { 5 }),
            "缺失列未补为独立座位，可能被错误并入同桌组");
    }

    private static void SnapshotLookupById()
    {
        var cls = new ClassGroup();
        cls.Snapshots.Add(new SeatingSnapshot { Id = "a", Name = "A" });
        cls.Snapshots.Add(new SeatingSnapshot { Id = "b", Name = "B" });
        cls.Snapshots.Add(new SeatingSnapshot { Id = "c", Name = "C" });
        cls.CurrentSnapshotIndex = 2;
        Assert(cls.IndexOfSnapshot("b") == 1, "快照按 Id 定位错误");
        cls.RemoveSnapshot(0);
        Assert(cls.IndexOfSnapshot("b") == 0, "删除前项后快照 Id 定位未跟随移动");
        Assert(cls.IndexOfSnapshot("missing") == -1, "不存在的快照 Id 应返回 -1");
    }

    private static void FixedPositionParamSingleSource()
    {
        var rule = new SeatingRule(RuleType.FixedPosition, "固定")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            TargetRow = 2,
            TargetColumn = 3
        };
        Assert(rule.GetParamInt(SeatingRule.ParamKeys.Row, -1) == 3
            && rule.GetParamInt(SeatingRule.ParamKeys.Column, -1) == 4,
            "TargetRow/TargetColumn 未写入命名参数");
        rule.SetParam(SeatingRule.ParamKeys.Row, 1);
        rule.SetParam(SeatingRule.ParamKeys.Column, 2);
        Assert(rule.TargetRow == 0 && rule.TargetColumn == 1, "命名参数修改未同步到目标行列");

        string path = TempFile("fixed-params.seat");
        var cls = new ClassGroup();
        cls.Rules.Add(rule);
        ClassFileService.Save(cls, path);
        SeatingRule loaded = ClassFileService.Load(path).Rules.Single();
        Assert(loaded.TargetRow == 0 && loaded.TargetColumn == 1
            && loaded.GetParamInt(SeatingRule.ParamKeys.Row, -1) == 1
            && loaded.GetParamInt(SeatingRule.ParamKeys.Column, -1) == 2,
            "固定位置参数保存后发生分歧");
    }

    private static void GradeStratificationEvaluatesPlacedStudents()
    {
        static SeatingRule Rule(List<string> ids)
        {
            var rule = new SeatingRule(RuleType.GradeStratification, "成绩分层")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [.. ids],
                Priority = RulePriority.Hard
            };
            rule.SetParam(SeatingRule.ParamKeys.Tiers, 2);
            return rule;
        }

        var oddRoom = new Classroom(1, 3);
        var oddStudents = new List<Student> { Student("a", "甲"), Student("b", "乙"), Student("c", "丙") };
        int[] grades = { 100, 90, 80 };
        for (int i = 0; i < oddStudents.Count; i++)
        {
            oddStudents[i].Grade = grades[i];
            oddRoom.Seats[0, i].Student = oddStudents[i];
        }
        SeatingRule oddRule = Rule(oddStudents.Select(s => s.Id).ToList());
        var oddEngine = new RuleEngine(oddRoom, oddStudents, [oddRule]);
        Assert(oddEngine.EvaluateRule(oddRule),
            "成绩分层未按已入座学生计算（3 人分 2 层的 2/1 整数最优分布应满足）");

        var goodRoom = new Classroom(1, 4);
        var goodStudents = new List<Student> {
            Student("d", "丁"), Student("e", "戊"), Student("f", "己"), Student("g", "庚")
        };
        int[] goodGrades = { 100, 90, 80, 70 };
        for (int i = 0; i < goodStudents.Count; i++)
        {
            goodStudents[i].Grade = goodGrades[i];
            goodRoom.Seats[0, i].Student = goodStudents[i];
        }
        SeatingRule goodRule = Rule(goodStudents.Select(s => s.Id).ToList());
        var goodEngine = new RuleEngine(goodRoom, goodStudents, [goodRule]);
        Assert(goodEngine.EvaluateRule(goodRule),
            "成绩分层对 2 层各 2 人的均衡排布误报");
    }

    private static void CustomConditionRuleIsScored()
    {
        var room = new Classroom(3, 3);
        var a = Student("a", "甲");
        a.Grade = 95;
        var b = Student("b", "乙");
        b.Grade = 50;
        room.Seats[2, 1].Student = a;   // 甲在后排
        room.Seats[0, 0].Student = b;
        var students = new List<Student> { a, b };

        var rule = new SeatingRule(RuleType.Custom, "培优坐前排")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >= 90",
            Priority = RulePriority.Hard,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var engine = new RuleEngine(room, students, [rule]);
        Assert(engine.IsScoredRule(rule), "带条件的自定义规则应参与评分");
        Assert(!engine.EvaluateRule(rule), "成绩达标学生坐在后排应判为违规");

        room.Seats[2, 1].Student = null;
        room.Seats[0, 1].Student = a;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rule), "成绩达标学生坐进前排后不应再违规");

        rule.Polarity = RulePolarity.Negative;
        Assert(rule.IsNegativeDirection, "自定义规则的“禁止出现”方向未体现在描述中");
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(rule), "自定义规则的“禁止出现”方向未生效");
        room.Seats[0, 1].Student = null;
        room.Seats[2, 1].Student = a;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rule), "自定义规则的“禁止出现”对范围外座位误报");

        var note = new SeatingRule(RuleType.Custom, "仅备注")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var noteEngine = new RuleEngine(room, students, [note]);
        Assert(!noteEngine.IsScoredRule(note), "空条件自定义规则不应参与评分");
        Assert(noteEngine.EvaluateRule(note), "备注型自定义规则不应判定违规");
    }

    private static void AvoidOcclusionRuleEvaluates()
    {
        var room = new Classroom(2, 1);
        var tall = Student("t", "高个");
        tall.Height = 180;
        var shorty = Student("s", "矮个");
        shorty.Height = 150;
        var students = new List<Student> { tall, shorty };
        room.Seats[0, 0].Student = tall;    // 高个在前
        room.Seats[1, 0].Student = shorty;  // 矮个在后

        var rule = new SeatingRule(RuleType.AvoidOcclusion, "别挡视线")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        rule.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "15");
        rule.SetParam(SeatingRule.ParamKeys.N, "1");
        rule.SetParam(SeatingRule.ParamKeys.OcclusionMode, "仅正后方");

        var engine = new RuleEngine(room, students, [rule]);
        Assert(!engine.EvaluateRule(rule), "前排明显更高时未判定遮挡");

        room.Seats[0, 0].Student = shorty;
        room.Seats[1, 0].Student = tall;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rule), "矮个在前时误报遮挡");

        shorty.Height = 0;
        Assert(engine.EvaluateRule(rule), "缺身高的学生被当成可比较值");

        shorty.Height = 150;
        var diagonalRoom = new Classroom(2, 3);
        var tall2 = Student("t2", "高个二");
        tall2.Height = 180;
        var short2 = Student("s2", "矮个二");
        short2.Height = 150;
        diagonalRoom.Seats[0, 0].Student = tall2;
        diagonalRoom.Seats[1, 1].Student = short2;

        var diagonal = new SeatingRule(RuleType.AvoidOcclusion, "斜后遮挡")
        {
            StudentSelector = StudentSelectorType.All
        };
        diagonal.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "15");
        diagonal.SetParam(SeatingRule.ParamKeys.OcclusionMode, "含左右斜后方");
        var diagonalEngine = new RuleEngine(diagonalRoom, new List<Student> { tall2, short2 }, [diagonal]);
        Assert(!diagonalEngine.EvaluateRule(diagonal), "斜后方遮挡未生效");

        diagonal.SetParam(SeatingRule.ParamKeys.OcclusionMode, "仅正后方");
        Assert(diagonalEngine.EvaluateRule(diagonal), "仅正后方模式误把斜后方算作遮挡");
    }

    private static void MissingFieldsSkippedInRangeSelectors()
    {
        var room = new Classroom(2, 2);
        var known = Student("h1", "有身高");
        known.Height = 165;
        known.Grade = 90;
        var unknown = Student("h2", "无信息");
        var students = new List<Student> { known, unknown };
        room.Seats[0, 0].Student = known;   // 前排
        room.Seats[1, 0].Student = unknown; // 后排

        var heightRule = new SeatingRule(RuleType.MustBeFrontRow, "区间学生坐前排")
        {
            StudentSelector = StudentSelectorType.ByHeightRange,
            StudentSelectorValue = "0-170",
            Priority = RulePriority.Hard
        };
        heightRule.SetParam(SeatingRule.ParamKeys.N, "1");
        var engine = new RuleEngine(room, students, [heightRule]);
        Assert(engine.EvaluateRule(heightRule), "缺身高学生被身高区间误命中后排");

        var gradeRule = new SeatingRule(RuleType.MustBeFrontRow, "成绩区间学生坐前排")
        {
            StudentSelector = StudentSelectorType.ByGradeRange,
            StudentSelectorValue = "-5-100",
            Priority = RulePriority.Hard
        };
        gradeRule.SetParam(SeatingRule.ParamKeys.N, "1");
        var gradeEngine = new RuleEngine(room, students, [gradeRule]);
        Assert(gradeEngine.EvaluateRule(gradeRule), "缺成绩学生被成绩区间误命中后排");

        var heightSort = new SeatingRule(RuleType.HeightSort, "按身高排")
        {
            Priority = RulePriority.Medium
        };
        var statsEngine = new RuleEngine(room, students, [heightSort]);
        Dictionary<string, int> stats = statsEngine.CollectMissingFieldStats();
        Assert(stats.TryGetValue("身高规则", out int skipped) && skipped == 1,
            "缺身高跳过统计未覆盖身高排序规则");
    }

    private static string SolveSeededLayout()
    {
        var room = new Classroom(4, 2);
        var students = new List<Student> {
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        };
        var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定甲") {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
        };
        var rotate = new SeatingRule(RuleType.NotSameSeatAsPrev, "轮换其余学生") {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b", "c", "d"], HistoryCompareCount = 1
        };
        var snap = new SeatingSnapshot { Rows = 4, Columns = 2 };
        snap.Assignments.Add(Pair("a", 0, 0)); snap.Assignments.Add(Pair("b", 0, 1));
        snap.Assignments.Add(Pair("c", 1, 0)); snap.Assignments.Add(Pair("d", 1, 1));
        var solver = new SeatingSolver(room, students, [fixedRule, rotate]) { Seed = 20261121 };
        solver.SetHistorySnapshots([snap]);
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess && result.Evaluations > 0, "固定座位求解未正常完成");
        Assert(room.Seats[0, 0].Student != null && room.Seats[0, 0].Student.Id == "a", "固定座位学生被移动");
        var placed = new HashSet<string>();
        var cells = new List<string>();
        for (int r = 0; r < room.Rows; r++)
        for (int c = 0; c < room.Columns; c++)
        {
            string id = room.Seats[r, c].Student == null ? "" : room.Seats[r, c].Student.Id;
            if (id.Length > 0) Assert(placed.Add(id), "求解结果同一学生占用多个座位");
            cells.Add(r + ":" + c + "=" + id);
        }
        Assert(placed.Count == students.Count, "求解结果学生数量不完整");
        return string.Join(";", cells.ToArray());
    }

    private static void SolverFixedSeatAndSeed()
    {
        string first = SolveSeededLayout();
        string second = SolveSeededLayout();
        Assert(first == second, "相同随机种子和输入未得到可复现结果");
    }

    private static void SolverHonorsTimeLimit()
    {
        const int count = 240;
        var room = new Classroom(16, 15);
        var students = new List<Student>();
        for (int i = 0; i < count; i++) students.Add(Student("s" + i, "学生" + i));
        var history = new List<SeatingSnapshot>();
        // 快照索引优化后 24 份历史在部分机器上可于限时内完成，这里加大历史成本确保覆盖限时路径。
        for (int h = 0; h < 160; h++)
        {
            var snap = new SeatingSnapshot { Rows = room.Rows, Columns = room.Columns,
                HasDeskmates = true, DeskmateGroups = room.DeskmateGroups };
            for (int i = 0; i < count; i++) snap.Assignments.Add(Pair(students[i].Id, i / 15, i % 15));
            history.Add(snap);
        }
        var rules = new List<SeatingRule> {
            new(RuleType.DeskmateRepeatLimit, "高成本历史评价") {
                HistoryCompareCount = history.Count, Priority = RulePriority.Medium
            }
        };
        rules[0].SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        var solver = new SeatingSolver(room, students, rules) { MaxSeconds = 1, Seed = 12345 };
        solver.SetHistorySnapshots(history);
        SeatingResult result = solver.Solve();
        bool timedOut = result.StopReason == SolveStopReason.TimeLimit;
        Assert(timedOut || (result.StopReason == SolveStopReason.Completed
                && result.ElapsedMilliseconds <= 1500),
            "高成本求解既未限时停止也未在限时内完成：" + result.StopReason
                + "（" + result.ElapsedMilliseconds + "ms）");
        Assert(result.ElapsedMilliseconds < 5000,
            "1秒限时实际耗时" + result.ElapsedMilliseconds + "ms，内部迭代未及时检查");
        Assert(result.Iterations < 60 || result.ElapsedMilliseconds < 1800,
            "单个温度轮次完整执行后才检查限时，迭代=" + result.Iterations + "，耗时=" + result.ElapsedMilliseconds);
    }

    private static void GaGetsIndependentBudgetWhenCoreTimesOut()
    {
        const int count = 240;
        var room = new Classroom(16, 15);
        List<Student> students = [];
        for (int i = 0; i < count; i++) students.Add(Student("s" + i, "学生" + i));
        List<SeatingSnapshot> history = [];
        for (int h = 0; h < 24; h++)
        {
            var snap = new SeatingSnapshot
            {
                Rows = room.Rows,
                Columns = room.Columns,
                HasDeskmates = true,
                DeskmateGroups = room.DeskmateGroups
            };
            for (int i = 0; i < count; i++) snap.Assignments.Add(Pair(students[i].Id, i / 15, i % 15));
            history.Add(snap);
        }
        var fixedLast = new SeatingRule(RuleType.FixedPosition, "固定末座")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s0"],
            Priority = RulePriority.Hard,
            TargetRow = 15,
            TargetColumn = 14
        };
        var front = new SeatingRule(RuleType.MustBeFrontRow, "冲突前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s0"],
            Priority = RulePriority.High
        };
        front.SetParam(SeatingRule.ParamKeys.N, 1);
        var rules = new List<SeatingRule>
        {
            fixedLast,
            front,
            new(RuleType.DeskmateRepeatLimit, "高成本历史评价")
            {
                HistoryCompareCount = history.Count,
                Priority = RulePriority.Medium
            }
        };
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.Balanced,
            MaxSeconds = 1,
            Seed = 12345,
            UseGeneticAlgorithm = true
        };
        solver.SetHistorySnapshots(history);
        SeatingResult result = solver.Solve();
        Assert(result.UsedGeneticAlgorithm && result.GaEvaluations > 0,
            "核心退火耗尽时间后GA仍被自己的截止条件永久跳过");
    }

    private static void LargeClassSolverCompletes()
    {
        const int rows = 16, cols = 15, count = 240;
        var room = new Classroom(rows, cols);
        var students = new List<Student>();
        for (int i = 0; i < count; i++)
        {
            var s = Student("s" + i, "学生" + i);
            s.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            s.Height = 150 + i % 40;
            s.Vision = 4.5 + (i % 5) * 0.1;
            s.Group = "第" + (i % 6 + 1) + "组";
            students.Add(s);
        }
        var rules = new List<SeatingRule> {
            new(RuleType.FixedPosition, "固定甲") {
                StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"],
                Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
            },
            new(RuleType.HeightSort, "身高梯度") {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            },
            new(RuleType.VisionPriority, "视力优先") {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            },
            new(RuleType.GenderMix, "男女搭配") {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
            },
            new(RuleType.GroupMix, "小组分散") {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
            }
        };
        var solver = new SeatingSolver(room, students, rules) { MaxSeconds = 2, Seed = 20261121 };
        SeatingResult result = solver.Solve();
        Assert(result != null, "大班级求解未返回结果");
        var placed = new HashSet<string>();
        int seated = 0;
        for (int r = 0; r < room.Rows; r++)
        for (int c = 0; c < room.Columns; c++)
        {
            Student s = room.Seats[r, c].Student;
            if (s == null) continue;
            seated++;
            Assert(placed.Add(s.Id), "大班级求解结果同一学生占用多个座位");
        }
        Assert(seated == count, "大班级应坐满 " + count + " 人，实际 " + seated);
        Assert(room.Seats[0, 0].Student != null && room.Seats[0, 0].Student.Id == "s0",
            "大班级硬性固定座位未满足");
        Assert(result.ElapsedMilliseconds < 15000,
            "2 秒限时的 240 人求解耗时异常：" + result.ElapsedMilliseconds + "ms");
    }

    private static void LibraryScanManyFilesAndCancellation()
    {
        string dir = Path.Combine(TempRoot, "library-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        for (int i = 0; i < 300; i++)
        {
            var cls = new ClassGroup { Name = "班级" + i, Grade = "九年级" };
            cls.Students.Add(Student("s" + i, "学生" + i));
            cls.Snapshots.Add(new SeatingSnapshot { Name = "快照" });
            ClassFileService.Save(cls, Path.Combine(dir, "c" + i.ToString("000") + ".seat"));
        }

        List<LibraryItem> items = ClassLibraryService.ScanFolder(dir, null, null, "测试");
        Assert(items.Count == 300, "300 个库文件未完整扫描，实际 " + items.Count);
        Assert(items.TrueForAll(item => item.SnapshotCount == 1),
            "大量库文件快照计数不一致");

        var cancelled = new CancellationToken(true);
        var sw = Stopwatch.StartNew();
        List<LibraryItem> none = ClassLibraryService.ScanFolder(dir, null, null, "测试", cancelled);
        sw.Stop();
        Assert(none.Count == 0, "已取消的扫描仍返回了数据");
        Assert(sw.ElapsedMilliseconds < 2000, "取消未及时生效：" + sw.ElapsedMilliseconds + "ms");
    }

    private static void SouthReportDirection()
    {
        var cls = new ClassGroup
        {
            Classroom = new Classroom(2, 2) { Direction = ClassroomDirection.South }
        };
        cls.Classroom.Seats[0, 0].Student = Student("a", "甲");
        string html = SeatingReportHtml.BuildHtml(new SeatingResult(), cls, null);
        int map = html.IndexOf("<table class=\"map\">", StringComparison.Ordinal);
        int podium = html.IndexOf("讲 台", map, StringComparison.Ordinal);
        int lastSeat = html.LastIndexOf("2排2列", StringComparison.Ordinal);
        Assert(podium > lastSeat, "South方向报告仍把讲台输出在座位图顶部");
    }

    private static void ReportDirectionAllSides()
    {
        string Render(ClassroomDirection dir)
        {
            var cls = new ClassGroup
            {
                Classroom = new Classroom(2, 2) { Direction = dir }
            };
            cls.Classroom.Seats[0, 0].Student = Student("a", "甲");
            cls.Classroom.Seats[1, 1].IsActive = false;
            return SeatingReportHtml.BuildHtml(new SeatingResult(), cls, null);
        }

        string north = Render(ClassroomDirection.North);
        AssertOrder("North", north, "讲 台", "1排1列", "1排2列", "2排1列", "2排2列");

        string south = Render(ClassroomDirection.South);
        AssertOrder("South", south, "2排1列", "2排2列", "1排1列", "1排2列", "讲 台");

        string east = Render(ClassroomDirection.East);
        // 讲台在右时第 1 排应在最右侧：2排1列 | 1排1列 | 讲台，下一视觉行 2排2列 | 1排2列。
        AssertOrder("East", east, "2排1列", "1排1列", "讲 台", "2排2列", "1排2列");

        string west = Render(ClassroomDirection.West);
        // 讲台在左时第 1 排应在最左侧：讲台 | 1排1列 | 2排1列，下一视觉行 1排2列 | 2排2列。
        AssertOrder("West", west, "讲 台", "1排1列", "2排1列", "1排2列", "2排2列");

        Assert(east.Contains("seat inactive") && east.Contains("2排2列"),
            "停用座位未在报告中标记为 inactive");

        static void AssertOrder(string label, string html, params string[] cells)
        {
            int map = html.IndexOf("<table class=\"map\">", StringComparison.Ordinal);
            Assert(map >= 0, label + " 报告缺少座位图");
            int position = map;
            foreach (string cell in cells)
            {
                int found = html.IndexOf(cell, position + 1, StringComparison.Ordinal);
                Assert(found > position, label + " 座位图顺序错误：期望依次出现 " + string.Join(" / ", cells)
                    + "，在“" + cell + "”处中断");
                position = found;
            }
        }
    }

    private static void HtmlEscaping()
    {
        var cls = new ClassGroup { Name = "<script>alert('&\"')</script>" };
        cls.Classroom.Seats[0, 0].Student = Student("a", "<img src=x onerror=alert(1)>");
        string html = SeatingReportHtml.BuildHtml(new SeatingResult(), cls,
            ["<b>诊断</b>"]);
        Assert(!html.Contains("<script>alert") && !html.Contains("<img src=x") && !html.Contains("<b>诊断</b>"),
            "报告包含未转义HTML");
        Assert(html.Contains("&lt;img src=x onerror=alert(1)&gt;"), "学生姓名转义结果缺失");
    }

    private static void CrossClassStudents()
    {
        var source = new Student("张三") {
            Id = "source-id", StudentNumber = "001", Gender = Gender.Male, Height = 171,
            Vision = 4.8, Group = "第一组", IsLeader = true, Grade = 96, Notes = "备注"
        };
        source.CustomProperties["特长"] = "篮球";
        RuleTransferPackage package = CrossClassClipboard.Read(
            CrossClassClipboard.BuildJson(null, [source]));
        StudentImportRow row = CrossClassClipboard.ImportStudents(package.Students).Single();
        Assert(row.Error == null && row.Provided == StudentImportFields.All,
            "跨班学生未标记完整字段掩码，覆盖时会丢失字段");
        Assert(row.Student.Id != "source-id" && row.Student.Id.Length == 32,
            "跨班学生未重新分配独立ID");
        Assert(row.Student.StudentNumber == "001" && row.Student.Height == 171
            && row.Student.Group == "第一组" && row.Student.IsLeader
            && row.Student.Grade == 96 && row.Student.Notes == "备注"
            && row.Student.CustomProperties["特长"] == "篮球", "跨班学生字段在序列化后丢失");

        package.Students[0].Name = " ";
        Assert(CrossClassClipboard.ImportStudents(package.Students)[0].Error == "缺少姓名",
            "跨班空姓名学生未按导入错误处理");
    }

    private static void CrossClassRules()
    {
        var validPair = new SeatingRule(RuleType.SameRowRequired, "有效两人") {
            Id = "pair", StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b", "missing"]
        };
        var invalidPair = new SeatingRule(RuleType.DeskmatePair, "不足两人") {
            Id = "invalid-pair", StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "missing"]
        };
        var emptySet = new SeatingRule(RuleType.MustBeFrontRow, "空对象") {
            Id = "empty", StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["missing"]
        };
        var group = new SeatingRule(RuleType.CompositeAnd, "子组") {
            Id = "group", IsComposite = true,
            ChildRuleIds = [validPair.Id, invalidPair.Id, "not-copied"]
        };
        var root = new SeatingRule(RuleType.CompositeOr, "根组") {
            Id = "root", IsComposite = true, ChildRuleIds = [group.Id]
        };
        var emptyGroup = new SeatingRule(RuleType.CompositeAnd, "空组") {
            Id = "empty-group", IsComposite = true, ChildRuleIds = ["not-copied"]
        };
        var orphan = new SeatingRule(RuleType.MustBeFrontRow, "独立子规则")
        {
            Id = "orphan", Usage = RuleUsage.SubRuleOnly,
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"]
        };
        var source = new List<SeatingRule> { validPair, invalidPair, emptySet, group, root, emptyGroup, orphan };
        RuleTransferPackage package = CrossClassClipboard.Read(CrossClassClipboard.BuildJson(source, null));
        var warnings = new List<string>();
        List<SeatingRule> imported = CrossClassClipboard.ImportRules(package.Rules,
            new HashSet<string> { "a", "b" }, warnings);

        Assert(imported.Count == source.Count && imported.Select(r => r.Id).Distinct().Count() == imported.Count,
            "导入规则数量或新ID唯一性错误");
        Assert(imported.All(r => r.Id != "pair" && r.Id != "group" && r.Id != "root"),
            "导入规则保留了源班ID");
        SeatingRule pair = imported.Single(r => r.Name == "有效两人");
        SeatingRule shortPair = imported.Single(r => r.Name == "不足两人");
        SeatingRule empty = imported.Single(r => r.Name == "空对象");
        SeatingRule childGroup = imported.Single(r => r.Name == "子组");
        SeatingRule rootGroup = imported.Single(r => r.Name == "根组");
        SeatingRule noChildren = imported.Single(r => r.Name == "空组");
        SeatingRule orphanRule = imported.Single(r => r.Name == "独立子规则");
        Assert(orphanRule.Usage == RuleUsage.Standalone && orphanRule.IsEnabled,
            "跨班复制孤立子规则后仍不参与评价");
        Assert(pair.IsEnabled && pair.StudentIds.SequenceEqual(new[] { "a", "b" }),
            "有效两人规则未保留目标班学生或错误停用");
        Assert(!shortPair.IsEnabled && shortPair.StudentIds.SequenceEqual(new[] { "a" }),
            "不足两人的规则未停用");
        Assert(!empty.IsEnabled && empty.StudentIds.Count == 0, "空作用对象规则未停用");
        Assert(childGroup.ChildRuleIds.SequenceEqual(new[] { pair.Id, shortPair.Id })
            && rootGroup.ChildRuleIds.SequenceEqual(new[] { childGroup.Id }), "嵌套父子ID未正确重映射");
        Assert(!noChildren.IsEnabled && noChildren.ChildRuleIds.Count == 0, "无有效子规则的规则组未停用");
        Assert(warnings.Any(w => w.Contains("不存在")) && warnings.Any(w => w.Contains("不足两人"))
            && warnings.Any(w => w.Contains("不在复制内容中")), "跨班规则缺少可见的引用清理提示");
    }

    private static void CustomConditionSyntax()
    {
        var student = new Student("甲") { Grade = 92, Group = "第一组" };
        Assert(StudentCondition.TryParse("Grade>=90 && Group~^第[一二三]组$ || Name=乙", out StudentCondition condition, out string error),
            "合法多条件/正则无法解析：" + error);
        Assert(condition.IsMatch(student), "合法条件评价结果错误");
        Assert(!StudentCondition.TryParse("Grade>=90 && (", out _, out _), "残缺条件不应通过");
        Assert(!StudentCondition.TryParse("Name~(", out _, out string regexError),
            "无效正则表达式不应通过");
        string expectedRegexError = "正则表达式无效（Name ~ (）：请检查方括号、圆括号、转义符或量词写法。";
        Assert(regexError == expectedRegexError,
            "无效正则提示应友好且不暴露 .NET 原始异常文本：" + regexError);
        Assert(!StudentCondition.TryParse("Grade >= 高", out _, out string numericError)
            && numericError.Contains("有限数字"),
            "数值属性比较值非数字应被拒绝并给出明确原因：" + numericError);
        Assert(!StudentCondition.TryParse("成绩 >= NaN", out _, out _)
            && !StudentCondition.TryParse("身高 > Infinity", out _, out _),
            "数值属性比较值非有限数应被拒绝");
        Assert(StudentCondition.TryParse("Grade ~ ^9", out _, out _),
            "数值属性的正则模式比较应保持允许");
    }

    private static void CustomConditionBoundarySyntax()
    {
        Student a = new("甲")
        {
            Grade = 92, Group = "第一组", Gender = Gender.Female, Height = 165, Vision = 4.8,
            IsLeader = true, Notes = "靠前;后排"
        };
        Student b = new("乙")
        {
            Grade = 70, Group = "第二组", Gender = Gender.Male, Height = 175, Vision = 4.5, IsLeader = false
        };
        Student c = new("Abc")
        {
            Grade = 85, Group = "第二组", Gender = Gender.Female, Height = 160, Vision = 4.9, IsLeader = false,
            Notes = "a;b"
        };
        Student comma = new("张,三") { Grade = 80, Group = "第一组", Gender = Gender.Male };
        b.CustomProperties["Math Score"] = "88";
        c.CustomProperties["家庭 住址"] = "海淀区";

        void Match(string text, Student student, bool expected, string label)
        {
            Assert(StudentCondition.TryParse(text, out StudentCondition condition, out string error),
                label + " 无法解析：" + text + " → " + error);
            Assert(condition.IsMatch(student) == expected,
                label + " 评价结果不符：" + text);
        }

        // 优先级：括号 > 且（; / &&）> 或（||）
        Match("Grade >= 80 || Group = 第二组 && Gender = 男", b, true, "且优先于或");
        Match("Grade >= 80 || Group = 第二组 && Gender = 男", a, true, "或左侧命中");
        Match("(Grade >= 80 || Group = 第二组) && Gender = 女", c, true, "括号改变结合顺序");
        Match("(Grade >= 80 || Group = 第二组) && Gender = 女", b, false, "括号内或后再且");
        Match("((Grade >= 80 && (Group = 第一组 || Name = Abc)) || IsLeader = 真)", c, true, "多层括号嵌套");
        Match("((Grade >= 80 && (Group = 第一组 || Name = Abc)) || IsLeader = 真)", b, false, "多层括号未命中");
        Match("Grade >= 80;Group = 第一组 || Name = Abc", a, true, "分号与或混用");
        Match("Grade >= 80;Group = 第一组 || Name = 乙", c, false, "分号优先级高于或");
        Match("\n Grade\t>=\n 90 &&\r\n( Group = 第一组 || Name = 乙 ) \n", a, true, "空白与换行");
        Match("Grade>=92;;;Group=第一组;", a, true, "多余且连接符与尾部分号");
        Match("Grade == 92 && Grade != 90 && Grade <= 92 && Grade >= 92", a, true, "比较运算符 ==");
        Match("Grade == 92.0", a, true, "数值相等比较");
        Match("Grade == 90", a, false, "数值相等不命中");
        Match("Grade >= ９０", a, true, "全角数字比较");
        Match("Grade >= ９０", c, false, "全角数字不命中");

        // 全角/中英文标点混排、引号与取值内标点
        Match("（Grade ＞＝ 80；Group ＝ “第一组”）｜｜（姓名 ＝ ‘Abc’ ＆＆ 性别 ＝ 女）", a, true, "全角标点左分支");
        Match("（Grade ＞＝ 80；Group ＝ “第一组”）｜｜（姓名 ＝ ‘Abc’ ＆＆ 性别 ＝ 女）", c, true, "全角标点右分支");
        Match("（Grade ＞＝ 80；Group ＝ “第一组”）｜｜（姓名 ＝ ‘Abc’ ＆＆ 性别 ＝ 女）", b, false, "全角标点未命中");
        Match("Notes = \"靠前;后排\" && Grade >= 90", a, true, "引号内分号");
        Match("Notes = 'a;b'", c, true, "单引号取值");
        Match("Name = “张,三”", comma, true, "中文引号与全角逗号");
        Match("名字 = 甲", a, true, "姓名别名“名字”");
        Match("IsLeader = 真", a, true, "布尔别名真");
        Match("IsLeader = 假", b, true, "布尔别名假");
        Match("班干部 == 真 && 班干部 != 假", a, true, "布尔别名与相等运算符");
        Match("视力文本 ~ ^4\\.[0-9]$", a, true, "视力文本属性");
        Match("Math Score = 88", b, true, "含空格自定义属性");
        Match("mathscore = 88", b, true, "自定义属性忽略大小写与空格");
        Match("家庭 住址 ~ 海淀", c, true, "中文自定义属性");
        Match("Missing = 1", a, false, "未知属性不命中");
        Match("gRaDe = 92", a, true, "属性名大小写不敏感");
        Match("Name = abc", c, true, "文本比较忽略大小写");
        Match("Name ~ ^abc$", c, false, "正则比较区分大小写");
        Match("Name ~ ^Abc$", c, true, "正则大小写匹配");
        Match("Name ~ ^(张|李)$", new Student("李"), true, "正则取值内圆括号不视为分组");
        Match("(Name ~ ^(张|李)$)", new Student("张"), true, "分组中的正则圆括号");

        // 空条件、限制与明确错误
        Assert(!StudentCondition.TryParse("", out _, out string emptyError) && emptyError == "条件不能为空",
            "空条件提示不一致：" + emptyError);
        Assert(!StudentCondition.TryParse(" \r\n\t ", out _, out string blankError) && blankError == "条件不能为空",
            "空白条件提示不一致：" + blankError);
        Assert(!StudentCondition.TryParse("Grade >= 90 && (", out _, out string openError)
            && openError.Contains("右括号"), "未闭合左括号错误不明确：" + openError);
        Assert(!StudentCondition.TryParse("(Grade >= 90", out _, out string missingClose)
            && missingClose.Contains("右括号"), "缺少右括号错误不明确：" + missingClose);
        Assert(!StudentCondition.TryParse("Grade >= 90)", out _, out string extraClose)
            && extraClose.Contains("右括号"), "多余右括号错误不明确：" + extraClose);
        Assert(!StudentCondition.TryParse("()", out _, out string emptyGroup)
            && emptyGroup.Contains("括号"), "空括号错误不明确：" + emptyGroup);
        Assert(!StudentCondition.TryParse("Grade >= 90 || ", out _, out string emptyOr)
            && emptyOr.Contains("或"), "空或片段错误不明确：" + emptyOr);
        Assert(!StudentCondition.TryParse("Name = “未闭合", out _, out string quoteError)
            && quoteError.Contains("引号"), "未闭合引号错误不明确：" + quoteError);
        Assert(!StudentCondition.TryParse("Name = \"甲\" 多余", out _, out string tailError)
            && tailError.Contains("引号后"), "引号后多余内容错误不明确：" + tailError);
        Assert(!StudentCondition.TryParse("Name = ", out _, out string missingValue)
            && missingValue.Contains("缺少取值"), "缺少取值错误不明确：" + missingValue);
        Assert(!StudentCondition.TryParse(" = 甲", out _, out string missingKey)
            && missingKey.Contains("缺少属性名"), "缺少属性名错误不明确：" + missingKey);
        Assert(!StudentCondition.TryParse("Name 甲", out _, out string missingOp)
            && missingOp.Contains("缺少运算符"), "缺少运算符错误不明确：" + missingOp);
        string tooLong = "Name = " + new string('a', StudentCondition.MaxLength);
        Assert(!StudentCondition.TryParse(tooLong, out _, out string longError)
            && longError.Contains("过长"), "超长条件未给出明确限制错误：" + longError);
        string deep = new string('(', StudentCondition.MaxDepth + 1) + "Name = 甲"
            + new string(')', StudentCondition.MaxDepth + 1);
        Assert(!StudentCondition.TryParse(deep, out _, out string deepError)
            && deepError.Contains("嵌套过深"), "过深括号未给出明确限制错误：" + deepError);
        string manyTerms = string.Join(";", Enumerable.Repeat("Name=甲", StudentCondition.MaxTerms + 1));
        bool manyParsed = StudentCondition.TryParse(manyTerms, out _, out string manyError);
        Assert(manyTerms.Length <= StudentCondition.MaxLength && !manyParsed
            && manyError.Contains("过多"), "条件项过多未给出明确限制错误：" + manyError);

        // 新增语法与别名的语义签名保持一致
        SeatingRule Make(string condition) => new(RuleType.Custom, "条件签名")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = condition,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        Assert(Make("Grade == 90").GetSemanticSignature() == Make("成绩 = 90.0").GetSemanticSignature(),
            "== 与 = 的语义签名应一致");
        Assert(Make("(Grade >= 80 && Group = 第一组)").GetSemanticSignature()
            == Make("Grade>=80;组别=第一组").GetSemanticSignature(),
            "括号分组的语义签名应与等价且条件一致");
        Assert(Make("IsLeader = 真").GetSemanticSignature() == Make("班干部=true").GetSemanticSignature(),
            "布尔“真/假”别名应进入语义签名");
        Assert(Make("名字 = 甲").GetSemanticSignature() == Make("Name=甲").GetSemanticSignature(),
            "“名字”别名应进入语义签名");
        Assert(Make("(Grade >= 80 || Name = 甲) && Group = 第一组").GetSemanticSignature()
            != Make("Grade >= 80 || Name = 甲 && Group = 第一组").GetSemanticSignature(),
            "括号改变优先级时语义签名不应合并");
    }

    private static void InvalidCustomConditionFailClosedAllSelectors()
    {
        var room = new Classroom(2, 2);
        Student a = new("甲") { Id = "a", Grade = 90 };
        Student b = new("乙") { Id = "b", Grade = 70 };
        List<Student> students = [a, b];
        room.Seats[0, 0].Student = a;
        room.Seats[1, 1].Student = b;

        SeatingRule badRange = new(RuleType.MustInSeatRange, "范围坏条件")
        {
            Id = "r30-bad-range",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >=",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        SeatingRule badFront = new(RuleType.MustBeFrontRow, "前排坏条件")
        {
            Id = "r30-bad-front",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >=",
            Priority = RulePriority.Hard
        };
        badFront.SetParam(SeatingRule.ParamKeys.N, "1");
        SeatingRule blankRange = new(RuleType.MustInSeatRange, "范围空条件")
        {
            Id = "r30-blank-range",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "  ",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var engine = new RuleEngine(room, students, [badRange, badFront, blankRange]);
        foreach (SeatingRule bad in new[] { badRange, badFront, blankRange })
        {
            Assert(engine.IsScoredRule(bad), "无效自定义条件的非自定义规则应参与评分并失败关闭：" + bad.Name);
            Assert(!engine.EvaluateRule(bad), "无效自定义条件的非自定义规则不应被静默判为满足：" + bad.Name);
            Assert(engine.GetRulePenalty(bad) > 0, "无效自定义条件规则缺少罚分：" + bad.Name);
            RuleAnalysis analysis = engine.AnalyzeRule(bad);
            Assert(analysis.IsScored && !analysis.IsSatisfied, "无效自定义条件规则分析未标记违规：" + bad.Name);
            string reason = engine.DescribeInvalidRule(bad);
            Assert(!string.IsNullOrEmpty(reason) && reason.Contains("自定义条件无法解析"),
                "无效自定义条件描述缺少原因：" + reason);
            Assert(!RuleInput.ValidateSelector(bad, room.Rows, students, out RuleInputIssue issue)
                && issue.Kind == RuleInputIssueKind.SelectorCustomInvalid,
                "无效自定义条件选择器校验未失败：" + bad.Name);
        }
        string blankReason = engine.DescribeInvalidRule(blankRange);
        Assert(blankReason != null && blankReason.Contains("条件不能为空"),
            "空条件原因未明确指出为空：" + blankReason);
        List<string> preflight = engine.CollectPreflightMessages();
        Assert(preflight.Count(m => m.Contains("自定义条件无法解析")) >= 3
            && preflight.Any(m => m.Contains("自定义条件无法解析") && m.Contains("Grade >=")
                && m.Contains("前1排"))
            && preflight.Any(m => m.Contains("自定义条件无法解析") && m.Contains("条件不能为空")),
            "预检未覆盖所有无效自定义条件规则：" + string.Join(" | ", preflight));
        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [badRange, badFront, blankRange] };
        List<string> diagnosis = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
        Assert(diagnosis.Any(m => m.Contains("自定义条件") && m.Contains("范围坏条件"))
            && diagnosis.Any(m => m.Contains("自定义条件") && m.Contains("前排坏条件"))
            && diagnosis.Any(m => m.Contains("自定义条件") && m.Contains("范围空条件")),
            "诊断未覆盖所有无效自定义条件规则：" + string.Join(" | ", diagnosis));

        // 自定义备注仍为空条件不参与评分，不应被误判为无效或失败关闭。
        SeatingRule note = new(RuleType.Custom, "备注")
        {
            Id = "r30-note",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "   ",
            Description = "仅作备注"
        };
        var noteEngine = new RuleEngine(room, students, [note]);
        Assert(!noteEngine.IsScoredRule(note), "空白自定义备注不应参与评分");
        Assert(noteEngine.DescribeInvalidRule(note) == null, "空白自定义备注不应报告条件无效");
        Assert(noteEngine.EvaluateRule(note), "空白自定义备注不应失败关闭");
        Assert(!noteEngine.CollectPreflightMessages().Any(m => m.Contains("自定义条件无法解析")),
            "空白自定义备注不应触发自定义条件错误预检");
        var noteCls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [note] };
        Assert(!SeatingDiagnosis.Build(new SeatingResult { IsSuccess = true }, noteCls, false)
                .Any(m => m.Contains("自定义条件格式不正确")),
            "空白自定义备注不应触发自定义条件诊断错误");

        // 非自定义规则使用合法的新语法条件时应正常命中并评价。
        SeatingRule validRange = new(RuleType.MustInSeatRange, "范围合法条件")
        {
            Id = "r30-valid-range",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "（成绩 ＞＝ ８０；名字 ＝ “甲”）",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var validEngine = new RuleEngine(room, students, [validRange]);
        Assert(validEngine.EvaluateRule(validRange), "非自定义规则使用合法全角条件应满足前排范围");
        Assert(validEngine.DescribeInvalidRule(validRange) == null, "合法条件不应报告无效");
        Assert(validEngine.AnalyzeRule(validRange).IsSatisfied, "合法条件分析应判定满足");
    }

    private static void RuleFoldersAndExclusions()
    {
        var cls = new ClassGroup { Name = "规则架测试" };
        var root = new RuleFolder { Id = "f-root", Name = "纪律", ParentId = "" };
        var child = new RuleFolder { Id = "f-child", Name = "课堂", ParentId = root.Id };
        cls.RuleFolders.Add(root);
        cls.RuleFolders.Add(child);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        cls.Students.Add(a);
        cls.Students.Add(b);
        var rule = new SeatingRule(RuleType.MustBeFrontRow, "前排规则") {
            FolderId = child.Id,
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["b"]
        };
        cls.Rules.Add(rule);

        Assert(rule.IsStudentMatch(a) && !rule.IsStudentMatch(b), "排除选择器未正确跳过指定学生");

        string path = TempFile("rule-folders.seat");
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.RuleFolders.Count == 2, "规则架数量未往返");
        RuleFolder loadedChild = loaded.RuleFolders.Single(f => f.Id == child.Id);
        Assert(loadedChild.Name == "课堂" && loadedChild.ParentId == root.Id, "嵌套规则架父级或名称未往返");
        Assert(loaded.Rules.Single().FolderId == child.Id, "规则所属规则架未往返");
        Assert(loaded.Rules.Single().StudentSelector == StudentSelectorType.AllExcept
            && loaded.Rules.Single().StudentIds.SequenceEqual(new[] { "b" }), "排除选择器名单未往返");
    }

    private static void EdgeCornerHistoryOptions()
    {
        var cls = new ClassGroup { Classroom = new Classroom(3, 4) };
        var a = Student("a", "甲");
        cls.Students.Add(a);
        cls.Classroom.Seats[0, 0].Student = a;
        var snap = new SeatingSnapshot { Rows = 3, Columns = 4 };
        snap.Assignments.Add(Pair("a", 0, 0));
        cls.Snapshots.Add(snap);

        SeatingRule EdgeRule(RuleType type, string option)
        {
            var rule = new SeatingRule(type, type.ToString()) {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"], HistoryCompareCount = 1
            };
            RuleDefaults.Apply(rule);
            rule.SetParam(SeatingRule.ParamKeys.Edges, option);
            return rule;
        }

        SeatingRule CornerRule(RuleType type, string option)
        {
            var rule = new SeatingRule(type, type.ToString()) {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"], HistoryCompareCount = 1
            };
            RuleDefaults.Apply(rule);
            rule.SetParam(SeatingRule.ParamKeys.Corners, option);
            return rule;
        }

        var sameEdge = EdgeRule(RuleType.SameEdgeAsPrev, "左右边");
        var notEdge = EdgeRule(RuleType.NotSameEdgeAsPrev, "左右边");
        var engine = new RuleEngine(cls.Classroom, cls.Students, [sameEdge, notEdge]);
        engine.SetHistorySnapshots(cls.Snapshots);
        Assert(engine.EvaluateRule(sameEdge) && !engine.EvaluateRule(notEdge), "左上角未识别为左右边");

        cls.Classroom.Seats[0, 0].Student = null;
        cls.Classroom.Seats[0, 2].Student = a;
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(sameEdge) && engine.EvaluateRule(notEdge), "中间座位仍被识别为左右边");

        var sameFront = EdgeRule(RuleType.SameEdgeAsPrev, "前排");
        var frontEngine = new RuleEngine(cls.Classroom, cls.Students, [sameFront]);
        frontEngine.SetHistorySnapshots(cls.Snapshots);
        Assert(frontEngine.EvaluateRule(sameFront), "选择“前排”后历史边规则未生效");

        var sameCorner = CornerRule(RuleType.SameCornerAsPrev, "四角");
        var topRight = CornerRule(RuleType.SameCornerAsPrev, "右上");
        cls.Classroom.Seats[0, 2].Student = null;
        cls.Classroom.Seats[0, 3].Student = a;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(sameCorner), "四角选项未识别从左上移动到右上");
        Assert(!engine.EvaluateRule(topRight), "指定“右上”时不应把历史左上位置视为同一角");
    }

    private static void IrregularCornerUsesActiveSeats()
    {
        // 第 1 排整排停用、最后一排第 4 列停用：
        // 实际前排 = 索引 1，实际右下角 = (2,2)，不应再按矩形外框判断。
        var room = new Classroom(3, 4);
        for (int c = 0; c < room.Columns; c++)
            room.Seats[0, c].IsActive = false;
        room.Seats[2, 3].IsActive = false;

        var a = Student("a", "甲");
        var students = new List<Student> { a };

        int[] inactive = [0, 1, 2, 3, 2 * 4 + 3];
        var snap = new SeatingSnapshot { Rows = 3, Columns = 4, InactiveSeats = [.. inactive] };

        SeatingRule HistoryRule(RuleType type, string paramKey, string option)
        {
            var rule = new SeatingRule(type, type.ToString())
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                HistoryCompareCount = 1
            };
            rule.SetParam(paramKey, option);
            return rule;
        }

        // 上轮和本轮都在 (1,0)：它是实际前排的左角。
        snap.Assignments.Add(Pair("a", 1, 0));
        room.Seats[1, 0].Student = a;
        var sameFront = HistoryRule(RuleType.SameEdgeAsPrev, SeatingRule.ParamKeys.Edges, "前排");
        var topLeft = HistoryRule(RuleType.SameCornerAsPrev, SeatingRule.ParamKeys.Corners, "左上");
        var engine = new RuleEngine(room, students, [sameFront, topLeft]);
        engine.SetHistorySnapshots([snap]);
        Assert(engine.EvaluateRule(sameFront), "空排被当成前排：应使用实际启用的最前有座位排");
        Assert(engine.EvaluateRule(topLeft), "启用座位后的左上角未生效");

        // 本轮移到 (1,3)：它是实际前排的右角，但旧矩形算法会认为第 2 排不是前排。
        room.Seats[1, 0].Student = null;
        room.Seats[1, 3].Student = a;
        engine.InvalidateCache();
        var sameCorner = HistoryRule(RuleType.SameCornerAsPrev, SeatingRule.ParamKeys.Corners, "四角");
        var topRight = HistoryRule(RuleType.SameCornerAsPrev, SeatingRule.ParamKeys.Corners, "右上");
        var cornerEngine = new RuleEngine(room, students, [sameCorner, topRight]);
        cornerEngine.SetHistorySnapshots([snap]);
        Assert(cornerEngine.EvaluateRule(sameCorner), "实际前排的右角未按角落识别");
        Assert(!cornerEngine.EvaluateRule(topRight), "历史座位不在右上角时不应视为同一角");

        // 本轮和上轮都在 (2,2)：最后一排第 4 列停用后，它才是右下角。
        room.Seats[1, 3].Student = null;
        room.Seats[2, 2].Student = a;
        var snapBottom = new SeatingSnapshot { Rows = 3, Columns = 4, InactiveSeats = [.. inactive] };
        snapBottom.Assignments.Add(Pair("a", 2, 2));
        var bottomRight = HistoryRule(RuleType.NotSameCornerAsPrev, SeatingRule.ParamKeys.Corners, "右下");
        var anyCorner = HistoryRule(RuleType.NotSameCornerAsPrev, SeatingRule.ParamKeys.Corners, "四角");
        var bottomEngine = new RuleEngine(room, students, [bottomRight, anyCorner]);
        bottomEngine.SetHistorySnapshots([snapBottom]);
        Assert(!bottomEngine.EvaluateRule(bottomRight), "停用座位仍被当成右下角");
        Assert(!bottomEngine.EvaluateRule(anyCorner), "停用座位仍被当成四角之一");
    }

    private static void CatalogPolarityAndSeatCategory()
    {
        List<RuleType> seatTypes = RuleCatalog.ByCategory(RuleCatalog.CatSeat)
            .Select(i => i.Type).ToList();
        foreach (RuleType required in new[]
        {
            RuleType.FixedPosition, RuleType.MustInSeatRange, RuleType.Custom
        })
        {
            Assert(seatTypes.Contains(required), "座位位置分类缺少正向动作：" + required);
        }
        Assert(!seatTypes.Contains(RuleType.NotInSeatRange)
            && !seatTypes.Contains(RuleType.NotFixedPosition), "座位位置分类重复显示反向别名");
        Assert(!seatTypes.Contains(RuleType.MustBeFrontRow)
            && !seatTypes.Contains(RuleType.MustBeBackRow),
            "前后排特例已折叠为座位范围子预设，不应再作为顶级动作显示");
        Assert(RuleCatalog.Get(RuleType.MustBeFrontRow) != null
            && RuleCatalog.Get(RuleType.MustBeBackRow) != null,
            "旧前后排规则类型条目应保留用于读取兼容");
        Assert(RuleCatalog.IsLegacySpecialType(RuleType.MustBeFrontRow)
            && RuleCatalog.IsLegacySpecialType(RuleType.MustBeBackRow)
            && RuleCatalog.IsLegacySpecialType(RuleType.SameEdgeAsPrev)
            && RuleCatalog.IsLegacySpecialType(RuleType.SameCornerAsPrev),
            "历史特例类型标记不完整");
        List<RuleType> historyTypes = RuleCatalog.ByCategory(RuleCatalog.CatHistory)
            .Select(i => i.Type).ToList();
        Assert(!historyTypes.Contains(RuleType.SameEdgeAsPrev)
            && !historyTypes.Contains(RuleType.SameCornerAsPrev)
            && !historyTypes.Contains(RuleType.NotSameEdgeAsPrev)
            && !historyTypes.Contains(RuleType.NotSameCornerAsPrev),
            "历史边角旧动作不应再作为顶级动作显示");
        Assert(RuleCatalog.Get(RuleType.SameEdgeAsPrev) != null
            && RuleCatalog.Get(RuleType.SameCornerAsPrev) != null
            && RuleCatalog.Get(RuleType.NotSameEdgeAsPrev) != null
            && RuleCatalog.Get(RuleType.NotSameCornerAsPrev) != null,
            "历史边角旧类型条目应保留用于读取兼容");
        Assert(!RuleCatalog.IsNegativeOnlyType(RuleType.Custom), "自定义规则被误判为反向别名");

        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            var positive = new SeatingRule(info.Type, info.Name) { Polarity = RulePolarity.Positive };
            bool selectable = !RuleCatalog.IsNegativeOnlyType(info.Type);
            if (info.NegativeEquivalent != null)
            {
                Assert(selectable, "正向动作被当成反向别名隐藏：" + info.Type);
                Assert(positive.GetDisplayType() == info.Type, "正向规则显示类型被改写：" + info.Type);
                Assert(!positive.IsNegativeDirection, "正向规则被误标为“禁止出现”：" + info.Type);

                var negative = new SeatingRule(info.Type, info.Name) { Polarity = RulePolarity.Negative };
                Assert(negative.GetEffectiveType() == info.NegativeEquivalent.Value,
                    "反向方向未映射到别名：" + info.Type);
                Assert(negative.GetDisplayType() == info.Type, "反向别名未还原成正向动作：" + info.Type);
                Assert(negative.IsNegativeDirection, "反向规则的方向显示错误：" + info.Type);
                Assert(RuleCatalog.IsNegativeOnlyType(info.NegativeEquivalent.Value),
                    "反向别名未从可选动作中隐藏：" + info.NegativeEquivalent.Value);
            }
            else if (info.SupportsPolarity)
            {
                Assert(selectable, "支持正反向的规则被隐藏：" + info.Type);
            }
        }

        // 旧版编辑器会把正向规则保存成“反向别名 + 禁止出现”（实际按正向执行），升级时要迁移回来。
        var legacyFixed = new SeatingRule(RuleType.NotFixedPosition, "旧固定")
        {
            Polarity = RulePolarity.Negative,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            TargetRow = 0,
            TargetColumn = 0
        };
        RuleDefaults.Apply(legacyFixed);
        Assert(legacyFixed.RuleType == RuleType.FixedPosition
            && legacyFixed.Polarity == RulePolarity.Positive, "旧版双重反向的固定座位规则未迁移");

        var legacyRange = new SeatingRule(RuleType.NotInSeatRange, "旧范围")
        {
            Polarity = RulePolarity.Negative
        };
        RuleDefaults.Apply(legacyRange);
        Assert(legacyRange.RuleType == RuleType.MustInSeatRange
            && legacyRange.Polarity == RulePolarity.Positive, "旧版双重反向的座位范围规则未迁移");

        // 旧引擎里本来就没有反向映射的历史别名，不能因“别名 + 禁止出现”被误迁移成正向；
        // 加载时统一规范为“正向动作 + 禁止出现”，有效语义与显示方向保持不变。
        var keepNegative = new SeatingRule(RuleType.NotSameCornerAsPrev, "旧轮换")
        {
            Polarity = RulePolarity.Negative
        };
        RuleDefaults.Apply(keepNegative);
        Assert(keepNegative.RuleType == RuleType.SameCornerAsPrev
            && keepNegative.Polarity == RulePolarity.Negative
            && keepNegative.GetEffectiveType() == RuleType.NotSameCornerAsPrev
            && keepNegative.IsNegativeDirection, "非双重反向的历史别名未规范为正向加禁止出现");
    }

    private static void MultiRelationRules()
    {
        var room = new Classroom(2, 4) { DeskmateGroups = [[0, 1, 2, 3]] };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        var students = new List<Student> { a, b, c };
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = c;

        SeatingRule Multi(RuleType type, int distance)
        {
            var rule = new SeatingRule(type, type.ToString()) {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a", "b", "c"], PairAllRequired = true
            };
            rule.SetParam(SeatingRule.ParamKeys.Distance, distance.ToString());
            return rule;
        }

        var sameDesk = Multi(RuleType.MultiSameDesk, 1);
        var engine = new RuleEngine(room, students, [sameDesk]);
        Assert(engine.EvaluateRule(sameDesk), "三人大桌未被识别为同桌");
        room.Seats[0, 2].Student = null;
        room.Seats[1, 0].Student = c;
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(sameDesk), "跨排座位仍被识别为同桌");

        room.Seats[1, 0].Student = null;
        room.Seats[0, 2].Student = c;
        var togetherNear = Multi(RuleType.MultiTogether, 2);
        var togetherFar = Multi(RuleType.MultiTogether, 1);
        var togetherEngine = new RuleEngine(room, students, [togetherNear, togetherFar]);
        Assert(togetherEngine.EvaluateRule(togetherNear) && !togetherEngine.EvaluateRule(togetherFar),
            "多人靠近规则的近距离参数未区分距离");

        room.Seats[0, 1].Student = null;
        room.Seats[0, 2].Student = null;
        room.Seats[0, 2].Student = b;
        room.Seats[1, 3].Student = c;
        var apart = Multi(RuleType.MultiApart, 2);
        var apartEngine = new RuleEngine(room, students, [apart]);
        Assert(apartEngine.EvaluateRule(apart), "分散就座的三名学生未满足多人分散规则");
        room.Seats[0, 2].Student = null;
        room.Seats[0, 1].Student = b;
        apartEngine.InvalidateCache();
        Assert(!apartEngine.EvaluateRule(apart), "距离过近仍满足多人分散规则");
    }

    /// <summary>
    /// 旧快照的“未记录”状态（null）必须与“已记录为空”区分开：
    /// 保存后重新载入，null 仍是 null，空列表仍是空列表，否则恢复旧快照会重置同桌分组或重新启用停用座位。
    /// </summary>
    private static void SnapshotRecordedFlagsRoundTrip()
    {
        var cls = new ClassGroup { Classroom = new Classroom(2, 3) };
        cls.Students.Add(Student("x", "甲"));
        var legacy = new SeatingSnapshot { Rows = 2, Columns = 3, DeskmateGroups = null, InactiveSeats = null };
        legacy.Assignments.Add(Pair("x", 0, 0));
        var recorded = new SeatingSnapshot { Rows = 2, Columns = 3, DeskmateGroups = [], InactiveSeats = [] };
        recorded.Assignments.Add(Pair("x", 1, 1));
        cls.Snapshots.Add(legacy);
        cls.Snapshots.Add(recorded);

        string path = TempFile("snapshot-flags.seat");
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);

        Assert(loaded.Snapshots.Count == 2, "快照数量未往返");
        Assert(loaded.Snapshots[0].DeskmateGroups == null, "旧快照“未记录同桌分组”变成了空分组");
        Assert(loaded.Snapshots[0].InactiveSeats == null, "旧快照“未记录座位状态”变成了全部启用");
        Assert(loaded.Snapshots[1].DeskmateGroups != null && loaded.Snapshots[1].DeskmateGroups.Count == 0,
            "已记录的“无同桌分组”丢失");
        Assert(loaded.Snapshots[1].InactiveSeats != null && loaded.Snapshots[1].InactiveSeats.Count == 0,
            "已记录的“全部座位启用”丢失");
    }

    /// <summary>
    /// 相邻列切换同桌时只能把这两列配成一对，不能把两个原有同桌组拼成四人桌。
    /// </summary>
    private static void DeskmateToggleKeepsPairsExclusive()
    {
        var room = new Classroom(2, 8); // 默认 [0,1] [2,3] [4,5] [6,7]
        room.ToggleDeskmateAdjacent(1);

        Assert(room.AreDeskmates(1, 2), "切换后第 2/3 列不是同桌");
        Assert(!room.AreDeskmates(0, 1), "切换后原同桌 0/1 仍然成对");
        Assert(!room.AreDeskmates(2, 3), "切换后原同桌 2/3 仍然成对");
        Assert(!room.AreDeskmates(0, 3), "两组被错误合并成跨列同桌");
        foreach (List<int> group in room.DeskmateGroups)
            Assert(group.Count <= 2, "同桌组出现超过 2 列的成员");

        HashSet<int> seen = [];
        foreach (List<int> group in room.DeskmateGroups)
            foreach (int col in group)
                Assert(seen.Add(col), "列 " + col + " 同时出现在多个同桌组中");

        // 再切换一次应取消 1/2 的同桌关系，而不是把成对关系扩散到其他列。
        room.ToggleDeskmateAdjacent(1);
        Assert(!room.AreDeskmates(1, 2), "再次切换未能取消 1/2 的同桌关系");
        Assert(!room.AreDeskmates(0, 2), "取消后 0/2 被错误配对");
    }

    /// <summary>
    /// 0 是“旧快照未记录每桌人数”的专用值。解析时不能把它修正成 1，
    /// 否则恢复快照会被误判为“每人一桌”并重建出错误的教室布局。
    /// </summary>
    private static void SnapshotPerDeskUnrecorded()
    {
        var cls = new ClassGroup { Classroom = new Classroom(2, 4) };
        cls.Students.Add(Student("x", "甲"));
        var legacy = new SeatingSnapshot { Rows = 2, Columns = 4, StudentsPerDesk = 0 };
        legacy.Assignments.Add(Pair("x", 0, 0));
        var recorded = new SeatingSnapshot { Rows = 2, Columns = 4, StudentsPerDesk = 3 };
        recorded.Assignments.Add(Pair("x", 1, 1));
        cls.Snapshots.Add(legacy);
        cls.Snapshots.Add(recorded);

        string path = TempFile("snapshot-perdesk.seat");
        ClassFileService.Save(cls, path);
        string text = File.ReadAllText(path);
        Assert(text.Contains("StudentsPerDesk=0|"), "未记录的每桌人数没有写成 0");

        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Snapshots.Count == 2, "快照数量未往返");
        Assert(loaded.Snapshots[0].StudentsPerDesk == 0, "旧快照未记录每桌人数被改成了 "
            + loaded.Snapshots[0].StudentsPerDesk);
        Assert(loaded.Snapshots[1].StudentsPerDesk == 3, "已记录的每桌人数未往返");
    }

    /// <summary>
    /// 视力排序以“最小差异”判等：差值以内的两名学生视为相当；
    /// 真正的逆序按“排差 × 属性差”加权，差距越大扣得越多。
    /// </summary>
    private static void SortRuleMinGapAndWeighting()
    {
        static double DeviationFor(double frontVision, double backVision)
        {
            var room = new Classroom(2, 1);
            var front = Student("f", "前");
            front.Vision = frontVision;
            var back = Student("b", "后");
            back.Vision = backVision;
            room.Seats[0, 0].Student = front;
            room.Seats[1, 0].Student = back;
            var students = new List<Student> { front, back };
            var rule = new SeatingRule(RuleType.VisionPriority, "视力优先")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            var engine = new RuleEngine(room, students, [rule]);
            RuleViolation violation = engine.CollectViolationsDetailed()
                .FirstOrDefault(v => v.RuleId == rule.Id);
            return violation == null ? 0 : violation.Deviation;
        }

        // 视力更好者坐前排属于逆序；差距越大偏差越大。
        double large = DeviationFor(5.0, 4.0);
        double small = DeviationFor(5.0, 4.8);
        Assert(large > 0.99, "视力差 1.0 的整排逆序偏差应接近 1，实际 " + large);
        Assert(small > 0.2 && small < 0.3, "视力差 0.2 的逆序应按量级折算为 0.25，实际 " + small);

        var gapRoom = new Classroom(2, 1);
        var slightA = Student("a", "甲");
        slightA.Vision = 4.95;
        var slightB = Student("b", "乙");
        slightB.Vision = 4.9;
        gapRoom.Seats[0, 0].Student = slightA; // 视力略好反而在前：差值 0.05
        gapRoom.Seats[1, 0].Student = slightB;
        var gapStudents = new List<Student> { slightA, slightB };
        var defaultRule = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All
        };
        Assert(new RuleEngine(gapRoom, gapStudents, [defaultRule]).EvaluateRule(defaultRule),
            "视力差 0.05 未达最小差异，不应判为逆序");

        defaultRule.SetParam(SeatingRule.ParamKeys.MinGap, 0.02);
        var strictEngine = new RuleEngine(gapRoom, gapStudents, [defaultRule]);
        Assert(!strictEngine.EvaluateRule(defaultRule),
            "调小最小差异后同类逆序应被判为未满足");
    }

    /// <summary>
    /// 软规则只要存在真实违规就必须判为未满足：
    /// 即使只有一对轻微逆序、总体偏差不足 2%，也不能被报告容差吞掉。
    /// </summary>
    private static void SoftRuleStrictSatisfaction()
    {
        var room = new Classroom(2, 3);
        var a = Student("a", "甲"); a.Vision = 4.0;
        var b = Student("b", "乙"); b.Vision = 4.1;
        var d = Student("d", "丁"); d.Vision = 4.35;
        var c = Student("c", "丙"); c.Vision = 4.2;
        var e = Student("e", "戊"); e.Vision = 5.0;
        var f = Student("f", "己"); f.Vision = 5.2;
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = d; // 只有“丙(4.2)在后、丁(4.35)在前”这一对逆序
        room.Seats[1, 0].Student = c;
        room.Seats[1, 1].Student = e;
        room.Seats[1, 2].Student = f;
        var students = new List<Student> { a, b, c, d, e, f };
        var rule = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        var engine = new RuleEngine(room, students, [rule]);
        Assert(!engine.EvaluateRule(rule), "低优先级规则存在逆序却判定为满足");
        RuleViolation violation = engine.CollectViolationsDetailed()
            .Single(v => v.RuleId == rule.Id);
        Assert(violation.Penalty > 0, "未满足的软规则罚分应为正");
        Assert(violation.Deviation > 0 && violation.Deviation < 0.05,
            "轻微逆序的偏差应很小但非零，实际 " + violation.Deviation);
    }

    /// <summary>排序规则预缓存属性/座位排后，全量结果仍与未缓存口径的增量更新一致。</summary>
    private static void SortRuleMultiStudentCacheMatchesIncremental()
    {
        var room = new Classroom(3, 3);
        int[] heights = [150, 182, 161, 173, 0, 155, 190, 168, 177];
        List<Student> students = [];
        for (int i = 0; i < heights.Length; i++)
        {
            Student s = Student("h" + i, "身高" + i);
            s.Height = heights[i];
            students.Add(s);
            room.Seats[i / 3, i % 3].Student = s;
        }
        var rule = new SeatingRule(RuleType.HeightSort, "身高排序")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        rule.SetParam(SeatingRule.ParamKeys.MinGap, "4");
        List<SeatingRule> rules = [rule];
        var engine = new RuleEngine(room, students, rules) { VerifyIncremental = true };
        AssertObjectiveMatchesFull(engine, room, students, rules, [], "排序多学生首次");
        (room.Seats[0, 0].Student, room.Seats[2, 2].Student) =
            (room.Seats[2, 2].Student, room.Seats[0, 0].Student);
        engine.NotifySeatChange(room.Seats[0, 0], room.Seats[2, 2]);
        AssertObjectiveMatchesFull(engine, room, students, rules, [], "排序多学生交换");
        (room.Seats[1, 0].Student, room.Seats[1, 1].Student, room.Seats[1, 2].Student) =
            (room.Seats[1, 1].Student, room.Seats[1, 2].Student, room.Seats[1, 0].Student);
        engine.NotifySeatChange(room.Seats[1, 0], room.Seats[1, 1], room.Seats[1, 2]);
        AssertObjectiveMatchesFull(engine, room, students, rules, [], "排序多学生轮换");
        Assert(engine.LastVerificationError == null, "排序多学生增量校验失败：" + engine.LastVerificationError);
    }

    /// <summary>
    /// 报告定位只标记真正逆序的两名学生，而不是把整间教室标红。
    /// </summary>
    private static void SortViolationMarksOffendingSeats()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲"); a.Vision = 4.0;
        var b = Student("b", "乙"); b.Vision = 5.0;
        var c = Student("c", "丙"); c.Vision = 5.0;
        var d = Student("d", "丁"); d.Vision = 4.0;
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[1, 0].Student = c;
        room.Seats[1, 1].Student = d;
        var students = new List<Student> { a, b, c, d };
        var rule = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        var engine = new RuleEngine(room, students, [rule]);
        RuleViolation violation = engine.CollectViolationsDetailed()
            .Single(v => v.RuleId == rule.Id);
        Assert(violation.Seats.Count == 2,
            "只有乙/丁一对逆序，应定位 2 个座位，实际 " + violation.Seats.Count);
        Assert(violation.Seats.Any(s => s.StudentId == "b")
            && violation.Seats.Any(s => s.StudentId == "d"), "定位座位未包含逆序的两名学生");
        Assert(!violation.Seats.Any(s => s.StudentId == "a")
            && !violation.Seats.Any(s => s.StudentId == "c"), "无关学生被误标为违规座位");
        Assert(!string.IsNullOrEmpty(violation.Reason) && violation.Reason.Contains("逆序"),
            "违规原因未说明逆序：" + violation.Reason);
    }

    /// <summary>
    /// 两条规则直接冲突时，求解器必须优先满足高优先级规则；
    /// 交换优先级后让步顺序应随之反转。
    /// </summary>
    private static void SolverPriorityLexicographic()
    {
        static string SolveFront(RulePriority goodVisionPriority, RulePriority poorVisionPriority)
        {
            var room = new Classroom(2, 1);
            var good = Student("good", "视力好");
            good.Vision = 5.0;
            var poor = Student("poor", "视力差");
            poor.Vision = 4.0;
            var students = new List<Student> { good, poor };
            var favorGood = new SeatingRule(RuleType.VisionPriorityReversed, "视力好坐前排")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = goodVisionPriority
            };
            var favorPoor = new SeatingRule(RuleType.VisionPriority, "视力差坐前排")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = poorVisionPriority
            };
            var solver = new SeatingSolver(room, students, [favorGood, favorPoor])
            {
                Seed = 20261125
            };
            solver.Solve();
            Assert(room.Seats[0, 0].Student != null, "求解后前排空置");
            return room.Seats[0, 0].Student.Id;
        }

        Assert(SolveFront(RulePriority.High, RulePriority.Low) == "good",
            "高优先级规则未在冲突中优先满足");
        Assert(SolveFront(RulePriority.Low, RulePriority.High) == "poor",
            "交换优先级后冲突让步顺序未反转");
    }

    /// <summary>
    /// “坐在指定座位范围（前 N 排）”作为硬约束时，即使目标学生视力更差，
    /// 初始化也必须先落位，且最终结果所有目标学生都在范围内。
    /// </summary>
    private static void RangeHardRuleSeededInInitialLayout()
    {
        var room = new Classroom(3, 3);
        List<Student> students = [];
        for (int i = 0; i < 6; i++)
        {
            Student s = Student("s" + i, "学生" + i);
            s.Vision = i < 3 ? 4.0 : 5.0; // 班干部视力更差，避免排序规则“顺带”满足
            s.IsLeader = i < 3;
            students.Add(s);
        }
        var rule = new SeatingRule(RuleType.MustInSeatRange, "班干部坐前2排")
        {
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "True",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Hard
        };
        var solver = new SeatingSolver(room, students, [rule]) { Seed = 20261125 };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "座位范围硬约束未满足：" + result.Message);

        foreach (Student s in students)
        {
            if (!s.IsLeader) continue;
            bool found = false;
            for (int r = 0; r < room.Rows && !found; r++)
            {
                for (int c = 0; c < room.Columns; c++)
                {
                    if (room.Seats[r, c].Student?.Id != s.Id) continue;
                    Assert(r < 2, "班干部未坐在前2排：" + s.Name + " 在第" + (r + 1) + "排");
                    found = true;
                    break;
                }
            }
            Assert(found, "班干部没有落座：" + s.Name);
        }
    }

    /// <summary>
    /// 同时启用视力与身高排序时，谁坐第一排应由规则优先级决定，
    /// 初始化排序键不能固定为“先视力后身高”。
    /// </summary>
    private static void SortRulesRespectPriority()
    {
        static string FrontStudent(RulePriority heightPriority, RulePriority visionPriority)
        {
            var room = new Classroom(4, 1);
            var a = Student("a", "甲"); a.Height = 170; a.Vision = 4.0;
            var b = Student("b", "乙"); b.Height = 150; b.Vision = 5.0;
            var c = Student("c", "丙"); c.Height = 160; c.Vision = 4.5;
            var d = Student("d", "丁"); d.Height = 180; d.Vision = 5.2;
            var students = new List<Student> { a, b, c, d };
            var height = new SeatingRule(RuleType.HeightSort, "身高排序")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = heightPriority
            };
            var vision = new SeatingRule(RuleType.VisionPriority, "视力优先")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = visionPriority
            };
            // 验证优先级决定的精确排序结果，阈值语义下提前收敛可能破坏严格序。
            height.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
            vision.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
            var solver = new SeatingSolver(room, students, [height, vision]) { Seed = 11 };
            solver.Solve();
            return room.Seats[0, 0].Student?.Id;
        }

        Assert(FrontStudent(RulePriority.High, RulePriority.Low) == "b",
            "身高优先时最矮的学生应坐第一排");
        Assert(FrontStudent(RulePriority.Low, RulePriority.High) == "a",
            "视力优先时视力最差的学生应坐第一排");
    }

    private static void BroadRuleSatisfactionAnalysis()
    {
        var room = new Classroom(3, 1);
        var a = Student("a", "甲"); a.Vision = 4.0;
        var b = Student("b", "乙"); b.Vision = 4.5;
        var c = Student("c", "丙"); c.Vision = 5.0;
        var students = new List<Student> { a, b, c };
        var rule = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        // 满足程度分析测试验证 1/3 逆序被判未满足，需关闭阈值宽容。
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        var engine = new RuleEngine(room, students, [rule]);

        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        room.Seats[2, 0].Student = c;
        RuleAnalysis perfect = engine.AnalyzeRule(rule);
        Assert(perfect.IsGraded && perfect.IsSatisfied && perfect.SatisfactionPercentage == 100.0,
            "完美排序未显示 100% 满足程度");
        Assert(perfect.EvaluatedCount == 3 && perfect.IssueCount == 0
            && perfect.GetMetricText() == "0/3 对比较逆序", "完美排序未给出可比数量");
        Assert(perfect.Explanation.Contains("原始顺序率 100.0%"), "完美排序缺少量化解释");

        room.Seats[1, 0].Student = c;
        room.Seats[2, 0].Student = b;
        engine.InvalidateCache();
        RuleAnalysis partial = engine.AnalyzeRule(rule);
        Assert(partial.IsGraded && !partial.IsSatisfied, "部分逆序仍被当作完全满足");
        Assert(partial.SatisfactionPercentage > 0 && partial.SatisfactionPercentage < 100,
            "部分逆序未给出中间满足程度");
        Assert(partial.EvaluatedCount == 3 && partial.IssueCount == 1
            && partial.GetMetricText() == "1/3 对比较逆序", "部分逆序数量统计错误");
        Assert(partial.Seats.Count == 2 && partial.Explanation.Contains("1/3"),
            "部分逆序未定位涉事座位或未解释数量");

        var solver = new SeatingSolver(room, students, [rule]) { Seed = 42 };
        SeatingResult result = solver.Solve();
        Assert(result.RuleAnalyses.Count == 1 && result.RuleAnalyses[0].IsGraded
            && result.RuleAnalyses[0].SatisfactionPercentage == 100.0,
            "排座结果未携带完整规则满足程度分析");

        var strictRule = new SeatingRule(RuleType.FixedPosition, "固定甲")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        RuleAnalysis strict = engine.AnalyzeRule(strictRule);
        Assert(!strict.IsGraded && strict.IsSatisfied && strict.SatisfactionPercentage == 100.0,
            "严格规则被错误地显示成宽泛分级");

        var cls = new ClassGroup { Name = "分析班", Classroom = room, Students = students, Rules = [rule] };
        string html = SeatingReportHtml.BuildHtml(result, cls, null);
        Assert(html.Contains("宽泛规则满足程度") && html.Contains("100.0%"),
            "排座报告未展示规则满足程度");
    }

    /// <summary>
    /// 硬约束互相冲突时必须给出具体诊断：
    /// 固定座位落在前后排要求之外、前排名额不足、同一学生又被要求前又被要求后。
    /// </summary>
    private static void DiagnosisFindsHardConflicts()
    {
        static bool Has(List<string> messages, string fragment)
        {
            return messages.Any(m => m.Contains(fragment));
        }

        // 1) 固定座位不在“必须坐前1排”范围内
        {
            var cls = new ClassGroup { Name = "诊断班", Classroom = new Classroom(3, 2) };
            var a = Student("a", "甲");
            var b = Student("b", "乙");
            cls.Students.Add(a);
            cls.Students.Add(b);
            cls.Rules.Add(new SeatingRule(RuleType.FixedPosition, "乙固定后排")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["b"],
                TargetRow = 2,
                TargetColumn = 0,
                Priority = RulePriority.Hard
            });
            var frontRule = new SeatingRule(RuleType.MustBeFrontRow, "乙坐前1排")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["b"],
                Priority = RulePriority.Hard
            };
            frontRule.SetParam(SeatingRule.ParamKeys.N, 1);
            cls.Rules.Add(frontRule);
            List<string> messages = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
            Assert(Has(messages, "无法同时满足") && Has(messages, "乙"), "未诊断出固定座位与前后排冲突");
        }

        // 2) 多条规则把学生塞进同一小片前排，名额不足
        {
            var cls = new ClassGroup { Name = "容量班", Classroom = new Classroom(2, 2) };
            for (int i = 0; i < 3; i++)
            {
                Student s = Student("s" + i, "学生" + i);
                s.IsLeader = true;
                cls.Students.Add(s);
            }
            cls.Rules.Add(new SeatingRule(RuleType.MustInSeatRange, "班干部坐前1排")
            {
                StudentSelector = StudentSelectorType.ByLeader,
                SeatRange = SeatRangeType.FrontRows,
                SeatRangeValue = "1",
                Priority = RulePriority.Hard
            });
            var allFront = new SeatingRule(RuleType.MustBeFrontRow, "全体坐前1排")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Hard
            };
            allFront.SetParam(SeatingRule.ParamKeys.N, 1);
            cls.Rules.Add(allFront);
            List<string> messages = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
            Assert(Has(messages, "有效座位"), "未诊断出前排名额不足");
        }

        // 3) 同一学生同时被要求坐前排和后排
        {
            var cls = new ClassGroup { Name = "矛盾班", Classroom = new Classroom(3, 2) };
            var s = Student("s", "学生");
            cls.Students.Add(s);
            cls.Rules.Add(new SeatingRule(RuleType.MustBeFrontRow, "学生坐前1排")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["s"],
                Priority = RulePriority.Hard
            });
            cls.Rules.Add(new SeatingRule(RuleType.MustBeBackRow, "学生坐后1排")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["s"],
                Priority = RulePriority.Hard
            });
            List<string> messages = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
            Assert(Has(messages, "无法同时满足"), "未诊断出同时要求前/后排的矛盾");
        }
    }

    /// <summary>
    /// 所有规则类型都要有统一口径文字；排序类必须暴露“最小差异”参数并在口径中说明。
    /// </summary>
    private static void CatalogCriteriaComplete()
    {
        foreach (RuleTypeInfo info in RuleCatalog.All)
            Assert(!string.IsNullOrWhiteSpace(RuleCatalog.GetCriteria(info)),
                "规则类型缺少判定口径：" + info.Type);

        RuleTypeInfo vision = RuleCatalog.Get(RuleType.VisionPriority);
        Assert(vision.Criteria.Contains("最小差异"), "视力优先的判定口径未说明最小差异");
        Assert(vision.Params.Any(p => p.Key == SeatingRule.ParamKeys.MinGap),
            "视力优先缺少最小差异参数");

        RuleTypeInfo height = RuleCatalog.Get(RuleType.HeightSort);
        Assert(height.Criteria.Contains("最小差异"), "身高排序的判定口径未说明最小差异");
        Assert(height.Params.Any(p => p.Key == SeatingRule.ParamKeys.MinGap),
            "身高排序缺少最小差异参数");

        RuleTypeInfo heightLimit = RuleCatalog.Get(RuleType.DeskmateHeightLimit);
        Assert(heightLimit.Criteria.Contains("最大身高差") && !heightLimit.Criteria.Contains("比例参数"),
            "同桌身高差的判定口径被错误套用比例口径");
        RuleTypeInfo gradeBalance = RuleCatalog.Get(RuleType.DeskmateGradeBalance);
        Assert(gradeBalance.Criteria.Contains("最小成绩差") && !gradeBalance.Criteria.Contains("比例参数"),
            "同桌成绩互补的判定口径被错误套用比例口径");
        RuleTypeInfo repeatLimit = RuleCatalog.Get(RuleType.DeskmateRepeatLimit);
        Assert(repeatLimit.Criteria.Contains("最大重复次数") && !repeatLimit.Criteria.Contains("全部/任一"),
            "同桌重复次数上限的判定口径被错误套用全部/任一口径");
        RuleTypeInfo compositeAnd = RuleCatalog.Get(RuleType.CompositeAnd);
        RuleTypeInfo compositeNot = RuleCatalog.Get(RuleType.CompositeNot);
        string compositeCriteria = RuleCatalog.GetCriteria(compositeAnd);
        Assert(compositeAnd != null && compositeNot != null
            && compositeCriteria.Contains("最多嵌套 8 层")
            && compositeCriteria.Contains("超出部分按未满足处理")
            && compositeCriteria.Contains("最外层规则组优先级"),
            "组合规则判定口径未说明 8 层上限或根优先级计分：" + compositeCriteria);
        Assert(compositeNot.Help.Contains("对子规则取反")
            && RuleCatalog.GetCriteria(compositeNot).Contains("全部不满足"),
            "“非”规则组现有帮助口径被改动（P2 #13 待拍板，不应在本轮修改）：" + compositeNot.Help);

        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            if (info.Graded)
                Assert(RuleCatalog.GetCriteria(info).Contains("最低满足度"),
                    "宽泛规则判定口径未说明最低满足度：" + info.Type);
        }
        foreach (RuleTypeInfo info in RuleCatalog.ByCategory(null))
        {
            Assert(!info.Help.Contains("选“反向”") && !info.Help.Contains("选择“反向”"),
                "可见规则说明仍使用已废弃的“反向”措辞：" + info.Type);
            if (!info.Graded)
                Assert(!RuleCatalog.GetCriteria(info).Contains("最低满足度"),
                    "精确规则判定口径不应说明最低满足度容差：" + info.Type);
        }
    }

    private static void MandatoryHardFixedRules()
    {
        var room = new Classroom(2, 2);
        var students = new List<Student> { Student("a", "甲"), Student("b", "乙") };
        SeatingRule Fixed(string id, RulePriority priority, RuleUsage usage = RuleUsage.Standalone)
        {
            return new SeatingRule(RuleType.FixedPosition, id)
            {
                Id = id,
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                Priority = priority,
                Usage = usage
            };
        }
        var soft = Fixed("soft", RulePriority.Low);
        var hard = Fixed("hard", RulePriority.Hard);
        var andChild = Fixed("and-child", RulePriority.Low, RuleUsage.SubRuleOnly);
        var andRoot = new SeatingRule(RuleType.CompositeAnd, "硬且")
        {
            Id = "and-root", IsComposite = true, CompositeOp = CompositeOperator.And,
            ChildRuleIds = [andChild.Id], Priority = RulePriority.Hard
        };
        var orChild = Fixed("or-child", RulePriority.Hard, RuleUsage.SubRuleOnly);
        var orRoot = new SeatingRule(RuleType.CompositeOr, "硬或")
        {
            Id = "or-root", IsComposite = true, CompositeOp = CompositeOperator.Or,
            ChildRuleIds = [orChild.Id], Priority = RulePriority.Hard
        };
        var area = Fixed("area", RulePriority.Hard);
        area.StudentSelector = StudentSelectorType.ByArea;
        var rules = new List<SeatingRule> { soft, hard, andChild, andRoot, orChild, orRoot, area };
        var engine = new RuleEngine(room, students, rules);
        string[] locked = engine.CollectFixedPositionRules().Select(r => r.Id).OrderBy(id => id).ToArray();
        Assert(locked.SequenceEqual(new[] { "and-child", "hard" }),
            "界面/求解器锁座口径不一致：" + string.Join(",", locked));
    }

    /// <summary>
    /// 同一布局分别构造可满足的软/硬固定竞争：软固定让位于硬排序，硬固定不被软排序移动。
    /// </summary>
    private static void SoftFixedPositionCanMoveButHardFixedPositionCannot()
    {
        static (Classroom Room, SeatingResult Result) Solve(RulePriority fixedPriority)
        {
            var room = new Classroom(2, 1);
            var a = Student("a", "甲");
            a.Height = 150;
            var b = Student("b", "乙");
            b.Height = 180;
            var students = new List<Student> { a, b };
            room.Seats[0, 0].Student = b;
            room.Seats[1, 0].Student = a;

            var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定甲")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                Priority = fixedPriority,
                TargetRow = 1,
                TargetColumn = 0
            };
            var heightSort = new SeatingRule(RuleType.HeightSort, "身高排序竞争")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = fixedPriority == RulePriority.Hard ? RulePriority.Medium : RulePriority.Hard
            };
            var solver = new SeatingSolver(room, students, [fixedRule, heightSort])
            {
                MaxSeconds = 1,
                Strength = SolveStrength.Low,
                Seed = 20261126
            };
            return (room, solver.Solve());
        }

        var soft = Solve(RulePriority.Low);
        Assert(soft.Result.IsSuccess, "软固定不应阻止硬性身高排序满足：" + soft.Result.Message);
        Assert(soft.Room.Seats[0, 0].Student?.Id == "a"
            && soft.Room.Seats[1, 0].Student?.Id == "b",
            "软固定学生仍被锁在目标座位，实际布局=" + FlattenLayout(soft.Room));

        var hard = Solve(RulePriority.Hard);
        Assert(hard.Result.IsSuccess, "硬固定与软排序竞争时仍应满足全部硬约束：" + hard.Result.Message);
        Assert(hard.Room.Seats[1, 0].Student?.Id == "a"
            && hard.Room.Seats[0, 0].Student?.Id == "b",
            "硬固定学生在规则冲突时被移动，实际布局=" + FlattenLayout(hard.Room));
    }

    /// <summary>
    /// 软前排规则不能进入硬约束初始化；硬前排规则即使与身高排序相反也必须先落位。
    /// </summary>
    private static void SoftMustBeFrontRowIsNotForcedByInitialization()
    {
        static Classroom Initialize(RulePriority frontPriority)
        {
            var room = new Classroom(2, 1);
            var a = Student("a", "高个甲");
            a.Height = 180;
            var b = Student("b", "矮个乙");
            b.Height = 150;
            var front = new SeatingRule(RuleType.MustBeFrontRow, "甲坐第一排")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                Priority = frontPriority
            };
            front.SetParam(SeatingRule.ParamKeys.N, 1);
            var heightSort = new SeatingRule(RuleType.HeightSort, "矮个在前")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            var solver = new SeatingSolver(room, [a, b], [front, heightSort]) { Seed = 20261126 };
            MethodInfo initialize = typeof(SeatingSolver).GetMethod("GreedyInitialization",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert(initialize != null, "找不到求解器初始化入口");
            initialize.Invoke(solver, null);
            return room;
        }

        Classroom softInitial = Initialize(RulePriority.Low);
        Assert(softInitial.Seats[0, 0].Student?.Id == "b"
            && softInitial.Seats[1, 0].Student?.Id == "a",
            "软前排规则在初始化阶段被当成硬约束，实际布局=" + FlattenLayout(softInitial));

        Classroom hardInitial = Initialize(RulePriority.Hard);
        Assert(hardInitial.Seats[0, 0].Student?.Id == "a"
            && hardInitial.Seats[1, 0].Student?.Id == "b",
            "硬前排规则未在初始化阶段满足，实际布局=" + FlattenLayout(hardInitial));

        static (Classroom Room, SeatingResult Result) SolveFinal(RulePriority frontPriority,
            bool conflictWithHardBack)
        {
            var room = new Classroom(2, 1);
            var a = Student("a", "甲");
            var b = Student("b", "乙");
            var front = new SeatingRule(RuleType.MustBeFrontRow, "前排要求")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                Priority = frontPriority
            };
            front.SetParam(SeatingRule.ParamKeys.N, 1);
            List<SeatingRule> rules = [front];
            if (conflictWithHardBack)
            {
                var back = new SeatingRule(RuleType.MustBeBackRow, "硬性后排要求")
                {
                    StudentSelector = StudentSelectorType.Individual,
                    StudentIds = ["a"],
                    Priority = RulePriority.Hard
                };
                back.SetParam(SeatingRule.ParamKeys.N, 1);
                rules.Add(back);
            }
            var solver = new SeatingSolver(room, [a, b], rules)
            {
                MaxSeconds = 1,
                Strength = SolveStrength.Low,
                Seed = 20261126
            };
            return (room, solver.Solve());
        }

        var softFinal = SolveFinal(RulePriority.Low, true);
        Assert(softFinal.Result.IsSuccess && softFinal.Room.Seats[1, 0].Student?.Id == "a",
            "软前排规则未让位于硬性后排规则，实际布局=" + FlattenLayout(softFinal.Room));

        var hardFinal = SolveFinal(RulePriority.Hard, false);
        Assert(hardFinal.Result.IsSuccess && hardFinal.Room.Seats[0, 0].Student?.Id == "a",
            "硬前排规则最终未满足，实际布局=" + FlattenLayout(hardFinal.Room));
    }

    /// <summary>
    /// 前后排均衡必须把当前布局算作一轮；一份后排历史可与当前前排互相抵消。
    /// </summary>
    private static void FrontBackBalanceIncludesCurrentLayout()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        var rule = new SeatingRule(RuleType.FrontBackBalance, "前后排各一轮")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            HistoryCompareCount = 1
        };
        rule.SetParam(SeatingRule.ParamKeys.N, 1);
        rule.SetParam(SeatingRule.ParamKeys.MaxDiff, 0);
        var engine = new RuleEngine(room, [a], [rule]);

        Assert(!engine.EvaluateRule(rule) && engine.GetRulePenalty(rule) > 0,
            "无历史时当前前排布局没有被评价，前后排次数差 1 应违规");

        var history = new SeatingSnapshot { Name = "上一轮坐后排", Rows = 2, Columns = 1 };
        history.Assignments.Add(Pair("a", 1, 0));
        engine.SetHistorySnapshots([history]);
        Assert(engine.EvaluateRule(rule) && engine.GetRulePenalty(rule) == 0,
            "历史后排与当前前排应合计为一前一后并达到均衡");

        room.Seats[0, 0].Student = null;
        room.Seats[1, 0].Student = a;
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(rule) && engine.GetRulePenalty(rule) > 0,
            "历史后排与当前后排应累计为两次后排，不能误判均衡");
    }

    /// <summary>
    /// 小组干部规则必须按明确座位区域评价；交换干部后应能通过求解修复恢复满足。
    /// </summary>
    private static void GroupLeaderRequiredUsesSeatRange()
    {
        RuleTypeInfo info = RuleCatalog.Get(RuleType.GroupLeaderRequired);
        Assert(info != null && info.Subject == RuleSubjectKind.SeatRange,
            "GroupLeaderRequired 的主题元数据应为 SeatRange，编辑器才会显示区域选择器");

        var room = new Classroom(2, 2);
        var leaderA = Student("leader-a", "一组干部");
        leaderA.Group = "一组";
        leaderA.IsLeader = true;
        var memberA = Student("member-a", "一组组员");
        memberA.Group = "一组";
        var leaderB = Student("leader-b", "二组干部");
        leaderB.Group = "二组";
        leaderB.IsLeader = true;
        var memberB = Student("member-b", "二组组员");
        memberB.Group = "二组";
        List<Student> students = [leaderA, memberA, leaderB, memberB];
        room.Seats[0, 0].Student = leaderA;
        room.Seats[0, 1].Student = leaderB;
        room.Seats[1, 0].Student = memberA;
        room.Seats[1, 1].Student = memberB;

        var rule = new SeatingRule(RuleType.GroupLeaderRequired, "第一排每组有干部")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Hard,
            SeatRange = SeatRangeType.SingleRow,
            SeatRangeValue = "1"
        };
        rule.SetParam(SeatingRule.ParamKeys.N, 1);
        var engine = new RuleEngine(room, students, [rule]);
        Assert(engine.EvaluateRule(rule), "两组干部都在第一排时应满足区域干部规则");

        // 一组干部与一组组员交换：第一排仍有二组干部，但一组只剩非干部。
        (room.Seats[0, 0].Student, room.Seats[1, 0].Student) =
            (room.Seats[1, 0].Student, room.Seats[0, 0].Student);
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(rule) && engine.GetRulePenalty(rule) > 0,
            "一组干部离开第一排后，区域干部规则仍误报满足");

        var solver = new SeatingSolver(room, students, [rule])
        {
            MaxSeconds = 1,
            Strength = SolveStrength.Low,
            Seed = 20261126
        };
        Assert(RepairCurrentLayout(solver, 0), "求解器没有通过交换座位修复区域干部缺口");
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rule), "修复后第一排仍存在有组员但无干部的区域小组");
    }

    /// <summary>
    /// 配置两轮历史时，第二轮的后排记录也必须参与补偿判断，不能只读 snapshots[0]。
    /// </summary>
    private static void RowCompensationUsesAllConfiguredHistory()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[1, 0].Student = a;
        var latest = new SeatingSnapshot { Name = "最近一轮在前排", Rows = 2, Columns = 1 };
        latest.Assignments.Add(Pair("a", 0, 0));
        var older = new SeatingSnapshot { Name = "上一轮在后排", Rows = 2, Columns = 1 };
        older.Assignments.Add(Pair("a", 1, 0));

        var rule = new SeatingRule(RuleType.RowCompensation, "综合两轮后排补偿")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            HistoryCompareCount = 2
        };
        rule.SetParam(SeatingRule.ParamKeys.N, 1);
        var engine = new RuleEngine(room, [a], [rule]);
        engine.SetHistorySnapshots([latest]);
        Assert(engine.EvaluateRule(rule), "最近一轮在前排时不应要求后排补偿");

        engine.SetHistorySnapshots([latest, older]);
        Assert(!engine.EvaluateRule(rule),
            "第二轮历史中学生坐过后排，当前仍坐后排时必须判为未补偿");

        room.Seats[1, 0].Student = null;
        room.Seats[0, 0].Student = a;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rule), "当前已前移到第一排，应满足第二轮历史的后排补偿");
    }

    /// <summary>
    /// 直接检查实际预设对象（RulePresets 已链接到回归项目），避免依赖源码路径与正则文本匹配。
    /// </summary>
    private static void AreaRotationPresetHasCompleteParams()
    {
        RulePreset preset = RulePresets.All().Find(p => p.Name == "区域轮换");
        Assert(preset != null, "缺少区域轮换预设");
        SeatingRule area = preset.Rules.Find(r => r.RuleType == RuleType.SameAreaAsPrev
            && r.Polarity == RulePolarity.Negative);
        Assert(area != null, "区域轮换预设缺少历史区域规则");
        Assert(area.GetEffectiveType() == RuleType.NotSameAreaAsPrev,
            "区域轮换预设的区域规则应按规范正反方向表达禁止语义");
        Assert(area.GetParamInt(SeatingRule.ParamKeys.Distance, 0) == 3,
            "区域轮换预设应包含区域半径 Distance=3 的历史区域规则");
        Assert(area.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2,
            "区域轮换预设的区域规则应对比最近 2 轮");
        SeatingRule edge = preset.Rules.Find(r => r.RuleType == RuleType.SameEdgeAsPrev
            && r.Polarity == RulePolarity.Negative);
        Assert(edge != null && edge.GetEffectiveType() == RuleType.NotSameEdgeAsPrev
            && edge.GetParamString(SeatingRule.ParamKeys.Edges, "") == "四条边",
            "区域轮换预设应包含四条边的连续坐边规则");
        SeatingRule rowComp = preset.Rules.Find(r => r.RuleType == RuleType.RowCompensation);
        Assert(rowComp != null && rowComp.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 3,
            "区域轮换预设的后排补偿应统计最近 3 轮");
        RulePreset vision = RulePresets.All().Find(p => p.Name == "视力保护");
        SeatingRule visionFront = vision?.Rules.Find(r => r.Name == "视力较弱坐前两排");
        Assert(visionFront != null && visionFront.RuleType == RuleType.MustInSeatRange
            && visionFront.SeatRange == SeatRangeType.FrontRows
            && visionFront.SeatRangeValue == "2",
            "视力保护预设应使用通用座位范围动作（前2排）");
    }

    private static void DisciplinePresetUsesUnifiedConsecutiveRule()
    {
        // 旧的“连续坐最后一排/第一排”与通用“座位范围连续次数上限”重复，目录不再暴露。
        Assert(RuleCatalog.Get(RuleType.NotBackRowConsecutive) == null
            && RuleCatalog.Get(RuleType.NotFrontRowConsecutive) == null,
            "重复的旧连续后排/前排规则已隐藏但目录仍返回条目");
        List<RuleType> historyTypes = RuleCatalog.ByCategory(RuleCatalog.CatHistory)
            .Select(i => i.Type).ToList();
        Assert(!historyTypes.Contains(RuleType.NotBackRowConsecutive)
            && !historyTypes.Contains(RuleType.NotFrontRowConsecutive)
            && historyTypes.Contains(RuleType.NotConsecutiveInSeatRange),
            "历史分类仍列出重复的连续后排/前排规则或缺少通用座位范围连续规则");

        RuleTypeInfo info = RuleCatalog.Get(RuleType.NotConsecutiveInSeatRange);
        Assert(info != null && info.Help.Contains("最后一排") && info.Help.Contains("第一排"),
            "通用连续次数的说明应提示可用于最后一排/第一排");

        RulePreset preset = RulePresets.All().Find(p => p.Name == "纪律优先");
        Assert(preset != null, "缺少纪律优先预设");
        SeatingRule consecutive = preset.Rules.Find(r => r.RuleType == RuleType.NotConsecutiveInSeatRange);
        Assert(consecutive != null, "纪律优先预设缺少通用座位范围连续规则");
        Assert(consecutive.SeatRange == SeatRangeType.BackRows && consecutive.SeatRangeValue == "1",
            "纪律优先预设应把连续上限定位到最后一排（后1排）");
        Assert(consecutive.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2,
            "纪律优先预设的连续上限必须写入 Count=2");
    }

    private static void PresetRulesSeedCatalogDefaults()
    {
        List<RulePreset> presets = RulePresets.All();
        Assert(presets.Count >= 5, "内置规则预设不完整");
        foreach (RulePreset preset in presets)
        {
            Assert(preset.Rules.Count > 0, "预设缺少规则：" + preset.Name);
            foreach (SeatingRule rule in preset.Rules)
            {
                RuleTypeInfo info = RuleCatalog.Get(rule.RuleType);
                Assert(info != null, "预设使用了已移除的规则类型：" + rule.RuleType);
                foreach (RuleParamSpec spec in info.Params)
                    Assert(rule.HasParam(spec.Key),
                        "预设“" + preset.Name + "”的规则“" + rule.Name + "”缺少目录默认参数 " + spec.Key);
            }
        }
    }

    /// <summary>
    /// 旧文件里的“连续坐最后一排/第一排”规则加载时要合并成通用的座位范围连续规则：
    /// 保留原上限次数，座位范围对应到后1排/前1排，并按同样的连续语义评价。
    /// </summary>
    private static void LegacyConsecutiveRulesMigrateToSeatRange()
    {
        foreach (RuleType type in new[] { RuleType.NotBackRowConsecutive, RuleType.NotFrontRowConsecutive })
        {
            var legacy = new SeatingRule
            {
                RuleType = type,
                Name = "旧连续次数规则",
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"]
            };
            legacy.Parameters.Clear();
            legacy.SetParam(SeatingRule.ParamKeys.Count, 2);
            var cls = new ClassGroup();
            cls.Students.Add(Student("a", "甲"));
            cls.Rules.Add(legacy);
            string path = TempFile("legacy-consecutive-" + type + ".seat");
            ClassFileService.Save(cls, path);
            SeatingRule loaded = ClassFileService.Load(path).Rules.Single();
            Assert(loaded.RuleType == RuleType.NotConsecutiveInSeatRange,
                type + " 旧类型未合并为通用座位范围连续规则");
            Assert(loaded.SeatRange == (type == RuleType.NotBackRowConsecutive
                ? SeatRangeType.BackRows : SeatRangeType.FrontRows)
                && loaded.SeatRangeValue == "1", type + " 迁移后座位范围未对应到最后/第一排");
            Assert(loaded.GetParamInt(SeatingRule.ParamKeys.Count, -1) == 2,
                type + " 的旧 Count=2 加载后未保留为连续次数上限 2");
            Assert(!loaded.HasParam(SeatingRule.ParamKeys.N), type + " 迁移后仍残留旧 N 参数");

            int targetRow = type == RuleType.NotBackRowConsecutive ? 1 : 0;
            var room = new Classroom(2, 1);
            var a = Student("a", "甲");
            room.Seats[targetRow, 0].Student = a;
            var first = new SeatingSnapshot { Rows = 2, Columns = 1 };
            first.Assignments.Add(Pair("a", targetRow, 0));
            var second = new SeatingSnapshot { Rows = 2, Columns = 1 };
            second.Assignments.Add(Pair("a", targetRow, 0));
            var engine = new RuleEngine(room, [a], [loaded]);
            engine.SetHistorySnapshots([first, second]);
            Assert(!engine.EvaluateRule(loaded),
                type + " 当前加两轮历史已连续三次，超过上限 2 应违规");
            engine.SetHistorySnapshots([first]);
            Assert(engine.EvaluateRule(loaded),
                type + " 当前加一轮历史仅连续两次，上限 2 应允许");
        }

        // 只设置了旧 N 参数的规则（没有旧 Count）同样要按 N 保留上限。
        var explicitN = new SeatingRule(RuleType.NotFrontRowConsecutive, "旧N=3")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        explicitN.SetParam(SeatingRule.ParamKeys.N, 3);
        RuleDefaults.Apply(explicitN);
        Assert(explicitN.RuleType == RuleType.NotConsecutiveInSeatRange
            && explicitN.SeatRange == SeatRangeType.FrontRows
            && explicitN.GetParamInt(SeatingRule.ParamKeys.Count, -1) == 3,
            "旧 N 上限未在合并迁移中保留");
    }

    /// <summary>
    /// 旧文件里直接保存的反向别名（NotSameCornerAsPrev/NotInSeatRange 等）统一规范为
    /// “正向动作 + 禁止出现”；GetEffectiveType、方向、显示动作与语义签名必须保持一致。
    /// </summary>
    private static void LegacyAliasesNormalizeToPositivePolarity()
    {
        int checkedAliases = 0;
        foreach (RuleTypeInfo positive in RuleCatalog.All)
        {
            if (positive.NegativeEquivalent == null) continue;
            RuleType alias = positive.NegativeEquivalent.Value;
            RuleTypeInfo aliasInfo = RuleCatalog.Get(alias);
            Assert(aliasInfo != null && aliasInfo.Category == positive.Category,
                "反向别名缺少目录条目或分类与正向动作不一致：" + alias);
            Assert(RuleCatalog.IsNegativeOnlyType(alias),
                "反向别名未从可选动作中隐藏：" + alias);

            var legacy = new SeatingRule(positive.Type, "旧别名规则")
            {
                RuleType = alias,
                Polarity = RulePolarity.Positive,
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                HistoryCompareCount = 2,
                SeatRange = SeatRangeType.FrontRows,
                SeatRangeValue = "2"
            };
            legacy.ApplyCatalogDefaults();
            string signatureBefore = legacy.GetSemanticSignature();
            RuleType effectiveBefore = legacy.GetEffectiveType();
            RuleType displayBefore = legacy.GetDisplayType();
            bool negativeBefore = legacy.IsNegativeDirection;
            Assert(negativeBefore && displayBefore == positive.Type && effectiveBefore == alias,
                "旧别名基线语义异常：" + alias);

            RuleDefaults.Apply(legacy);
            bool foldsFrontBack = positive.Type == RuleType.MustBeFrontRow
                || positive.Type == RuleType.MustBeBackRow;
            if (foldsFrontBack)
            {
                SeatRangeType expectedRange = positive.Type == RuleType.MustBeFrontRow
                    ? SeatRangeType.FrontRows : SeatRangeType.BackRows;
                Assert(legacy.RuleType == RuleType.MustInSeatRange
                    && legacy.Polarity == RulePolarity.Negative,
                    "旧前后排别名应折叠为座位范围 + 禁止出现：" + alias);
                Assert(legacy.SeatRange == expectedRange && legacy.SeatRangeValue == "2"
                    && !legacy.HasParam(SeatingRule.ParamKeys.N),
                    "旧前后排别名折叠后座位范围或参数残留异常：" + alias);
                Assert(legacy.GetEffectiveType() == RuleType.NotInSeatRange
                    && legacy.GetDisplayType() == RuleType.MustInSeatRange
                    && legacy.IsNegativeDirection,
                    "旧前后排别名折叠后的有效类型/显示/方向异常：" + alias);
                var canonical = new SeatingRule(RuleType.MustInSeatRange, "旧别名规则")
                {
                    Polarity = RulePolarity.Negative,
                    StudentSelector = StudentSelectorType.Individual,
                    StudentIds = ["a"],
                    HistoryCompareCount = 2,
                    SeatRange = expectedRange,
                    SeatRangeValue = "2"
                };
                canonical.ApplyCatalogDefaults();
                Assert(legacy.GetSemanticSignature() == canonical.GetSemanticSignature(),
                    "旧前后排别名折叠后应与通用座位范围规则语义签名一致：" + alias);
            }
            else
            {
                Assert(legacy.RuleType == positive.Type && legacy.Polarity == RulePolarity.Negative,
                    "旧反向别名未规范为正向动作 + 禁止出现：" + alias);
                Assert(legacy.GetEffectiveType() == effectiveBefore,
                    "规范化改变了实际生效类型：" + alias);
                Assert(legacy.GetDisplayType() == displayBefore && legacy.IsNegativeDirection,
                    "规范化改变了展示动作或方向：" + alias);
                Assert(legacy.GetSemanticSignature() == signatureBefore,
                    "规范化改变了规则语义签名：" + alias);
            }
            checkedAliases++;
        }
        Assert(checkedAliases >= 15, "反向别名覆盖数量不足：" + checkedAliases);

        // 旧版双重反向（别名 + 禁止出现）仍按原行为迁移回正向 + 必须，不被普通规范化覆盖。
        var legacyDouble = new SeatingRule(RuleType.NotInSeatRange, "旧双重反向")
        {
            Polarity = RulePolarity.Negative,
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "1"
        };
        RuleDefaults.Apply(legacyDouble);
        Assert(legacyDouble.RuleType == RuleType.MustInSeatRange
            && legacyDouble.Polarity == RulePolarity.Positive
            && legacyDouble.GetEffectiveType() == RuleType.MustInSeatRange,
            "旧双重反向别名被普通规范化重新反转");
    }

    /// <summary>
    /// 子预设挂在通用规则下（如“座位范围连续次数上限”下的不连续坐角/坐边），
    /// 只做参数映射与默认填充；必须等价于现有规则，且不改变引擎评价或旧文件兼容。
    /// </summary>
    private static void RuleSubPresetsNormalizeContinuousSpecials()
    {
        foreach (RuleType type in Enum.GetValues(typeof(RuleType)))
            Assert(RuleInput.UsesSeatRange(type) == RuleCatalog.UsesSeatRange(type),
                "座位范围能力口径不一致：" + type);
        Assert(RuleCatalog.UsesSeatRange(RuleType.GroupLeaderRequired)
            && RuleCatalog.UsesSeatRange(RuleType.NotConsecutiveInSeatRange)
            && !RuleCatalog.UsesSeatRange(RuleType.FixedPosition),
            "RuleCatalog.UsesSeatRange 口径异常");

        IReadOnlyList<RuleSubPreset> presets = RuleSubPresetCatalog.All;
        Assert(presets.Count >= 13, "规则子预设数量不足：" + presets.Count);
        HashSet<string> ids = new(StringComparer.Ordinal);
        foreach (RuleSubPreset preset in presets)
        {
            Assert(ids.Add(preset.Id), "规则子预设 Id 重复：" + preset.Id);
            Assert(RuleCatalog.Get(preset.ParentType) != null && RuleCatalog.Get(preset.TargetType) != null,
                "规则子预设引用了不存在的规则类型：" + preset.Id);
            Assert(!RuleCatalog.IsNegativeOnlyType(preset.TargetType),
                "规则子预设目标不能是隐藏的反向别名：" + preset.Id);
            bool knownParent = preset.ParentType == RuleType.NotConsecutiveInSeatRange
                || preset.ParentType == RuleType.MustInSeatRange
                || preset.ParentType == RuleType.DistanceLessThan
                || preset.ParentType == RuleType.DistanceGreaterThan;
            Assert(knownParent,
                "规则子预设应挂在通用座位范围/距离规则下：" + preset.Id);

            SeatingRule built = preset.CreateRule();
            Assert(built.RuleType == preset.TargetType && built.Polarity == preset.Polarity,
                "子预设生成规则的动作或方向错误：" + preset.Id);
            Assert(RuleInput.ValidateParams(built, out string paramProblem),
                "子预设生成规则参数校验失败：" + preset.Id + " " + paramProblem);
            foreach (KeyValuePair<string, string> kv in preset.Parameters)
                Assert(built.GetParamString(kv.Key, "") == kv.Value,
                    "子预设参数未写入：" + preset.Id + " " + kv.Key);
            if (preset.SeatRange.HasValue)
                Assert(built.SeatRange == preset.SeatRange.Value
                    && built.SeatRangeValue == preset.SeatRangeValue,
                    "子预设座位范围未写入：" + preset.Id);
            RuleDefaults.Apply(built);
            Assert(built.RuleType == preset.TargetType && built.Polarity == preset.Polarity,
                "子预设生成规则不应依赖旧别名类型：" + preset.Id);
        }

        RuleSubPreset backOne = RuleSubPresetCatalog.Find("continuous-back-1");
        Assert(backOne != null, "缺少连续后排子预设");
        RulePreset discipline = RulePresets.All().Find(p => p.Name == "纪律优先");
        SeatingRule disciplineRule = discipline?.Rules.Find(r => r.RuleType == RuleType.NotConsecutiveInSeatRange);
        Assert(disciplineRule != null
            && backOne.CreateRule().GetSemanticSignature() == disciplineRule.GetSemanticSignature(),
            "连续后排子预设应与“纪律优先”中的通用连续规则语义一致");

        RuleSubPreset corners = RuleSubPresetCatalog.Find("continuous-corners");
        Assert(corners != null && corners.ChangesRuleType
            && corners.TargetType == RuleType.SameCornerAsPrev
            && corners.Polarity == RulePolarity.Negative,
            "不连续坐角子预设应映射到正向边角动作 + 禁止出现");
        SeatingRule presetCornerRule = corners.CreateRule();
        var legacyCorner = new SeatingRule(RuleType.NotSameCornerAsPrev, "旧不连续坐角")
        {
            StudentSelector = StudentSelectorType.All,
            HistoryCompareCount = 2
        };
        RuleDefaults.Apply(legacyCorner);
        Assert(presetCornerRule.GetSemanticSignature() == legacyCorner.GetSemanticSignature(),
            "不连续坐角子预设应与旧 NotSameCornerAsPrev 别名语义一致");

        // 评价结果等价：当前与最近快照都在角落时不允许，换到中间座位后满足。
        var room = new Classroom(3, 3);
        var a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        var snapshot = new SeatingSnapshot { Rows = 3, Columns = 3 };
        snapshot.Assignments.Add(Pair("a", 0, 0));
        var engine = new RuleEngine(room, [a], [presetCornerRule, legacyCorner]);
        engine.SetHistorySnapshots([snapshot]);
        Assert(!engine.EvaluateRule(presetCornerRule) && !engine.EvaluateRule(legacyCorner),
            "当前与历史连续坐角时子预设与旧别名均应判定未满足");
        room.Seats[0, 0].Student = null;
        room.Seats[1, 1].Student = a;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(presetCornerRule) && engine.EvaluateRule(legacyCorner),
            "离开角落时子预设与旧别名均应满足");

        // 应用到编辑器草稿时保留 Id/名称/优先级/作用对象/说明，只更新动作与参数映射。
        var draft = new SeatingRule(RuleType.NotConsecutiveInSeatRange, "我的连续规则")
        {
            Id = "keep-id",
            Priority = RulePriority.Hard,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Description = "保留说明"
        };
        corners.Apply(draft);
        Assert(draft.Id == "keep-id" && draft.Name == "我的连续规则"
            && draft.Priority == RulePriority.Hard && draft.Description == "保留说明"
            && draft.StudentSelector == StudentSelectorType.Individual
            && draft.StudentIds.Count == 1 && draft.StudentIds[0] == "a",
            "子预设应用不应丢失草稿既有字段");
        Assert(draft.RuleType == RuleType.SameCornerAsPrev && draft.Polarity == RulePolarity.Negative
            && draft.GetParamString(SeatingRule.ParamKeys.Corners, "") == "四角"
            && draft.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2,
            "子预设应用到草稿后动作/方向/参数不正确");
    }

    /// <summary>
    /// 旧“坐前/后N排、不能坐前/后N排”加载时折叠为 MustInSeatRange（+ 正反方向），
    /// 评价结果与偏差同通用座位范围规则完全一致；旧 .seat 往返不再写回特例类型。
    /// </summary>
    private static void LegacyFrontBackFoldUnifiesEvaluation()
    {
        (RuleType Legacy, bool Front, bool Negative)[] cases =
        [
            (RuleType.MustBeFrontRow, true, false),
            (RuleType.MustBeBackRow, false, false),
            (RuleType.NotInFrontRows, true, true),
            (RuleType.NotInBackRows, false, true)
        ];
        var room = new Classroom(4, 3);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        List<Student> students = [a, b];
        foreach ((RuleType legacyType, bool front, bool negative) in cases)
        {
            SeatingRule legacy = new(legacyType, "旧规则")
            {
                StudentSelector = StudentSelectorType.All,
                Polarity = RulePolarity.Positive
            };
            legacy.SetParam(SeatingRule.ParamKeys.N, "2");
            SeatingRule migrated = new(legacyType, "旧规则")
            {
                StudentSelector = StudentSelectorType.All,
                Polarity = RulePolarity.Positive
            };
            migrated.SetParam(SeatingRule.ParamKeys.N, "2");
            RuleDefaults.Apply(migrated);
            SeatRangeType expectedRange = front ? SeatRangeType.FrontRows : SeatRangeType.BackRows;
            RulePolarity expectedPolarity = negative ? RulePolarity.Negative : RulePolarity.Positive;
            Assert(migrated.RuleType == RuleType.MustInSeatRange
                && migrated.Polarity == expectedPolarity
                && migrated.SeatRange == expectedRange
                && migrated.SeatRangeValue == "2"
                && !migrated.HasParam(SeatingRule.ParamKeys.N),
                "旧前后排规则未折叠为通用座位范围：" + legacyType);

            var canonical = new SeatingRule(RuleType.MustInSeatRange, "通用规则")
            {
                StudentSelector = StudentSelectorType.All,
                Polarity = expectedPolarity,
                SeatRange = expectedRange,
                SeatRangeValue = "2"
            };
            Assert(migrated.GetSemanticSignature() == canonical.GetSemanticSignature(),
                "折叠后的语义签名应与通用座位范围一致：" + legacyType);
            Assert(migrated.GetEffectiveType() == canonical.GetEffectiveType(),
                "折叠后的有效类型应与通用座位范围一致：" + legacyType);

            var engine = new RuleEngine(room, students, [legacy, migrated, canonical]);
            int[] layouts = [0, 1, 2, 3];
            foreach (int row in layouts)
            {
                room.Seats[0, 0].Student = null;
                room.Seats[1, 0].Student = null;
                room.Seats[2, 0].Student = null;
                room.Seats[3, 0].Student = null;
                room.Seats[row, 0].Student = a;
                room.Seats[3 - row, 1].Student = b;
                engine.InvalidateCache();
                RuleAnalysis legacyResult = engine.AnalyzeRule(legacy);
                RuleAnalysis migratedResult = engine.AnalyzeRule(migrated);
                RuleAnalysis canonicalResult = engine.AnalyzeRule(canonical);
                Assert(legacyResult.IsSatisfied == migratedResult.IsSatisfied
                    && migratedResult.IsSatisfied == canonicalResult.IsSatisfied,
                    "前后排折叠改变了满足判定：" + legacyType + " row=" + row);
                Assert(Math.Abs(legacyResult.Deviation - migratedResult.Deviation) < 1e-12
                    && Math.Abs(migratedResult.Deviation - canonicalResult.Deviation) < 1e-12,
                    "前后排折叠未统一偏差口径：" + legacyType + " row=" + row);
            }
        }

        // 四个前后排子预设均挂在 MustInSeatRange 下，并等价于旧专用规则语义。
        RuleSubPreset frontPreset = RuleSubPresetCatalog.Find("front-rows");
        RuleSubPreset backPreset = RuleSubPresetCatalog.Find("back-rows");
        RuleSubPreset notFrontPreset = RuleSubPresetCatalog.Find("not-front-rows");
        RuleSubPreset notBackPreset = RuleSubPresetCatalog.Find("not-back-rows");
        Assert(frontPreset != null && backPreset != null && notFrontPreset != null && notBackPreset != null
            && frontPreset.ParentType == RuleType.MustInSeatRange
            && backPreset.ParentType == RuleType.MustInSeatRange
            && notFrontPreset.ParentType == RuleType.MustInSeatRange
            && notBackPreset.ParentType == RuleType.MustInSeatRange,
            "缺少前后排通用座位范围子预设");
        Assert(notFrontPreset.Polarity == RulePolarity.Negative
            && notFrontPreset.SeatRange == SeatRangeType.FrontRows
            && notBackPreset.Polarity == RulePolarity.Negative
            && notBackPreset.SeatRange == SeatRangeType.BackRows,
            "禁止前后排子预设方向或范围错误");
        foreach ((RuleSubPreset preset, RuleType legacyType) in new[]
        {
            (frontPreset, RuleType.MustBeFrontRow),
            (backPreset, RuleType.MustBeBackRow),
            (notFrontPreset, RuleType.NotInFrontRows),
            (notBackPreset, RuleType.NotInBackRows)
        })
        {
            SeatingRule oldRule = new(legacyType, "旧规则")
            {
                StudentSelector = StudentSelectorType.All,
                Polarity = RulePolarity.Positive
            };
            oldRule.SetParam(SeatingRule.ParamKeys.N, "2");
            RuleDefaults.Apply(oldRule);
            Assert(preset.CreateRule().GetSemanticSignature() == oldRule.GetSemanticSignature(),
                "前后排子预设应与旧规则折叠后语义一致：" + preset.Id);
        }

        // 旧版双重反向（别名 + 禁止出现）仍迁移为正向座位范围。
        var doubleLegacy = new SeatingRule(RuleType.NotInBackRows, "旧双重反向")
        {
            Polarity = RulePolarity.Negative,
            StudentSelector = StudentSelectorType.All
        };
        doubleLegacy.SetParam(SeatingRule.ParamKeys.N, "2");
        RuleDefaults.Apply(doubleLegacy);
        Assert(doubleLegacy.RuleType == RuleType.MustInSeatRange
            && doubleLegacy.Polarity == RulePolarity.Positive
            && doubleLegacy.SeatRange == SeatRangeType.BackRows
            && doubleLegacy.SeatRangeValue == "2",
            "旧双重反向前后排规则迁移异常");

        string path = TempFile("legacy-front-back.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=f|Type=MustBeFrontRow|Name=前2|Priority=Medium|Selector=All|Params=N=2|Description=",
            "Rule=Id=nf|Type=NotInFrontRows|Name=不前1|Priority=Medium|Selector=All|Params=N=1|Description=");
        ClassGroup loaded = ClassFileService.Load(path);
        SeatingRule f = loaded.Rules.Find(rule => rule.Id == "f");
        SeatingRule nf = loaded.Rules.Find(rule => rule.Id == "nf");
        Assert(f != null && f.RuleType == RuleType.MustInSeatRange
            && f.Polarity == RulePolarity.Positive
            && f.SeatRange == SeatRangeType.FrontRows && f.SeatRangeValue == "2",
            "旧 .seat 的前排规则未折叠为通用座位范围");
        Assert(nf != null && nf.RuleType == RuleType.MustInSeatRange
            && nf.Polarity == RulePolarity.Negative
            && nf.GetEffectiveType() == RuleType.NotInSeatRange
            && nf.SeatRange == SeatRangeType.FrontRows && nf.SeatRangeValue == "1",
            "旧 .seat 的禁止前排规则未折叠为通用座位范围 + 禁止出现");
        string roundTrip = TempFile("legacy-front-back-roundtrip.seat");
        ClassFileService.Save(loaded, roundTrip);
        string savedText = File.ReadAllText(roundTrip);
        Assert(savedText.Contains("Type=MustInSeatRange")
            && !savedText.Contains("Type=MustBeFrontRow")
            && !savedText.Contains("Type=NotInFrontRows"),
            "旧前后排规则保存后仍写回特例类型");
        ClassGroup reloaded = ClassFileService.Load(roundTrip);
        Assert(reloaded.Rules.Count == 2
            && reloaded.Rules.TrueForAll(rule => rule.RuleType == RuleType.MustInSeatRange
                && !rule.HasParam(SeatingRule.ParamKeys.N)),
            "前后排折叠保存/重载不幂等");
    }

    /// <summary>
    /// 距离类统一为“正向小于/大于 + 禁止出现”表达“至少/至多”，
    /// 旧反向别名加载规范化、评价/偏差一致，并提供同义子预设。
    /// </summary>
    private static void DistanceLegacyAliasesNormalizeAndSubPresets()
    {
        List<RuleType> pairTypes = RuleCatalog.ByCategory(RuleCatalog.CatPair)
            .Select(info => info.Type).ToList();
        Assert(pairTypes.Contains(RuleType.DistanceLessThan)
            && pairTypes.Contains(RuleType.DistanceGreaterThan)
            && !pairTypes.Contains(RuleType.DistanceAtLeast)
            && !pairTypes.Contains(RuleType.DistanceAtMost),
            "两人关系分类应只显示距离正向上限/下限动作");

        RuleSubPreset atLeastPreset = RuleSubPresetCatalog.Find("distance-at-least");
        RuleSubPreset atMostPreset = RuleSubPresetCatalog.Find("distance-at-most");
        Assert(atLeastPreset != null && atLeastPreset.ParentType == RuleType.DistanceLessThan
            && atLeastPreset.Polarity == RulePolarity.Negative
            && atMostPreset != null && atMostPreset.ParentType == RuleType.DistanceGreaterThan
            && atMostPreset.Polarity == RulePolarity.Negative,
            "距离反向子预设定义异常");

        SeatingRule canonicalAtLeast = new(RuleType.DistanceLessThan, "至少2")
        {
            Polarity = RulePolarity.Negative,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        canonicalAtLeast.SetParam(SeatingRule.ParamKeys.Distance, "2");
        SeatingRule canonicalAtMost = new(RuleType.DistanceGreaterThan, "至多2")
        {
            Polarity = RulePolarity.Negative,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        canonicalAtMost.SetParam(SeatingRule.ParamKeys.Distance, "2");

        SeatingRule legacyAtLeast = new(RuleType.DistanceAtLeast, "至少2")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        legacyAtLeast.SetParam(SeatingRule.ParamKeys.Distance, "2");
        RuleType atLeastEffectiveBefore = legacyAtLeast.GetEffectiveType();
        bool atLeastNegativeBefore = legacyAtLeast.IsNegativeDirection;
        RuleDefaults.Apply(legacyAtLeast);
        Assert(atLeastEffectiveBefore == RuleType.DistanceAtLeast && atLeastNegativeBefore,
            "旧“距离至少”别名基线语义异常");
        Assert(legacyAtLeast.RuleType == RuleType.DistanceLessThan
            && legacyAtLeast.Polarity == RulePolarity.Negative
            && legacyAtLeast.GetEffectiveType() == RuleType.DistanceAtLeast
            && legacyAtLeast.GetDisplayType() == RuleType.DistanceLessThan
            && legacyAtLeast.GetSemanticSignature() == canonicalAtLeast.GetSemanticSignature(),
            "旧“距离至少”未规范为“距离小于 + 禁止出现”");

        SeatingRule legacyAtMost = new(RuleType.DistanceAtMost, "至多2")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        legacyAtMost.SetParam(SeatingRule.ParamKeys.Distance, "2");
        RuleDefaults.Apply(legacyAtMost);
        Assert(legacyAtMost.RuleType == RuleType.DistanceGreaterThan
            && legacyAtMost.Polarity == RulePolarity.Negative
            && legacyAtMost.GetEffectiveType() == RuleType.DistanceAtMost
            && legacyAtMost.GetDisplayType() == RuleType.DistanceGreaterThan
            && legacyAtMost.GetSemanticSignature() == canonicalAtMost.GetSemanticSignature(),
            "旧“距离至多”未规范为“距离大于 + 禁止出现”");

        // 旧双重反向（别名 + 禁止出现）迁移回正向动作。
        var doubleLegacy = new SeatingRule(RuleType.DistanceAtLeast, "旧双重距离")
        {
            Polarity = RulePolarity.Negative,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        doubleLegacy.SetParam(SeatingRule.ParamKeys.Distance, "2");
        RuleDefaults.Apply(doubleLegacy);
        Assert(doubleLegacy.RuleType == RuleType.DistanceLessThan
            && doubleLegacy.Polarity == RulePolarity.Positive
            && doubleLegacy.GetEffectiveType() == RuleType.DistanceLessThan,
            "旧双重反向距离规则迁移异常");

        SeatingRule presetLeastRule = atLeastPreset.CreateRule();
        SeatingRule presetMostRule = atMostPreset.CreateRule();
        presetLeastRule.StudentSelector = StudentSelectorType.Individual;
        presetLeastRule.StudentIds = ["a", "b"];
        presetLeastRule.SetParam(SeatingRule.ParamKeys.Distance, "2");
        presetMostRule.StudentSelector = StudentSelectorType.Individual;
        presetMostRule.StudentIds = ["a", "b"];
        presetMostRule.SetParam(SeatingRule.ParamKeys.Distance, "2");
        Assert(presetLeastRule.GetSemanticSignature() == canonicalAtLeast.GetSemanticSignature()
            && presetMostRule.GetSemanticSignature() == canonicalAtMost.GetSemanticSignature(),
            "距离子预设应与规范正反规则语义一致");

        // 评价与偏差一致：旧别名直用、规范化规则、子预设规则在边界各距离上同判定同偏差。
        var room = new Classroom(1, 4);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        List<Student> students = [a, b];
        var presetLeast = presetLeastRule;
        var presetMost = presetMostRule;
        room.Seats[0, 0].Student = a;
        var engine = new RuleEngine(room, students, [legacyAtLeast, presetLeast, legacyAtMost, presetMost]);
        for (int col = 1; col < 4; col++)
        {
            room.Seats[0, 1].Student = null;
            room.Seats[0, 2].Student = null;
            room.Seats[0, 3].Student = null;
            room.Seats[0, col].Student = b;
            engine.InvalidateCache();
            RuleAnalysis leastLegacy = engine.AnalyzeRule(legacyAtLeast);
            RuleAnalysis leastPreset = engine.AnalyzeRule(presetLeast);
            Assert(leastLegacy.IsSatisfied == leastPreset.IsSatisfied
                && Math.Abs(leastLegacy.Deviation - leastPreset.Deviation) < 1e-12,
                "距离至少别名与子预设评价/偏差不一致 col=" + col);
            RuleAnalysis mostLegacy = engine.AnalyzeRule(legacyAtMost);
            RuleAnalysis mostPreset = engine.AnalyzeRule(presetMost);
            Assert(mostLegacy.IsSatisfied == mostPreset.IsSatisfied
                && Math.Abs(mostLegacy.Deviation - mostPreset.Deviation) < 1e-12,
                "距离至多别名与子预设评价/偏差不一致 col=" + col);
        }

        string path = TempFile("legacy-distance-alias.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=least|Type=DistanceAtLeast|Name=至少2|Priority=Medium|Selector=Individual|Students=a,b|Params=Distance=2|Description=",
            "Rule=Id=most|Type=DistanceAtMost|Name=至多2|Priority=Medium|Selector=Individual|Students=a,b|Params=Distance=2|Description=");
        ClassGroup loaded = ClassFileService.Load(path);
        SeatingRule least = loaded.Rules.Find(rule => rule.Id == "least");
        SeatingRule most = loaded.Rules.Find(rule => rule.Id == "most");
        Assert(least != null && least.RuleType == RuleType.DistanceLessThan
            && least.Polarity == RulePolarity.Negative
            && most != null && most.RuleType == RuleType.DistanceGreaterThan
            && most.Polarity == RulePolarity.Negative,
            "旧 .seat 的距离别名未规范为正向动作 + 禁止出现");
        string roundTrip = TempFile("legacy-distance-alias-roundtrip.seat");
        ClassFileService.Save(loaded, roundTrip);
        string savedText = File.ReadAllText(roundTrip);
        Assert(!savedText.Contains("Type=DistanceAtLeast")
            && !savedText.Contains("Type=DistanceAtMost"),
            "距离旧别名保存后仍写回别名类型");
        ClassGroup reloaded = ClassFileService.Load(roundTrip);
        Assert(reloaded.Rules.Count == 2
            && reloaded.Rules.TrueForAll(rule => rule.RuleType == RuleType.DistanceLessThan
                || rule.RuleType == RuleType.DistanceGreaterThan),
            "距离规范化保存/重载不幂等");
    }

    /// <summary>
    /// 历史边角旧动作（正向与旧别名）从顶级动作列表隐藏，仅通过连续范围子预设进入；
    /// 旧 .seat 仍可读取并迁移为规范“正向 + 禁止出现”。
    /// </summary>
    private static void HistoryEdgeCornerHiddenButCompatible()
    {
        foreach (RuleType type in new[]
        {
            RuleType.SameEdgeAsPrev, RuleType.SameCornerAsPrev,
            RuleType.NotSameEdgeAsPrev, RuleType.NotSameCornerAsPrev
        })
        {
            Assert(RuleCatalog.Get(type) != null, "历史边角旧类型目录条目被删除：" + type);
            Assert(!RuleCatalog.ByCategory(null).Exists(info => info.Type == type)
                && !RuleCatalog.ByCategory(RuleCatalog.CatHistory).Exists(info => info.Type == type),
                "历史边角旧动作仍出现在顶级动作列表：" + type);
        }
        Assert(RuleCatalog.IsLegacySpecialType(RuleType.SameEdgeAsPrev)
            && RuleCatalog.IsLegacySpecialType(RuleType.SameCornerAsPrev)
            && !RuleCatalog.IsLegacySpecialType(RuleType.SameSeatAsPrev),
            "历史边角特殊类型标记异常");

        string path = TempFile("legacy-history-special.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=edge|Type=SameEdgeAsPrev|Name=同边|Priority=Low|Selector=All|Params=Count=1;Edges=四条边;All=True|Description=",
            "Rule=Id=not-edge|Type=NotSameEdgeAsPrev|Name=不连续边|Priority=Low|Selector=All|Params=Count=1;Edges=四条边;All=True|Description=",
            "Rule=Id=corner|Type=SameCornerAsPrev|Name=同角|Priority=Low|Selector=All|Params=Count=1;Corners=四角;All=True|Description=",
            "Rule=Id=not-corner|Type=NotSameCornerAsPrev|Name=不连续角|Priority=Low|Selector=All|Params=Count=1;Corners=四角;All=True|Description=");
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Count == 4, "旧历史边角文件规则数量异常");
        SeatingRule edge = loaded.Rules.Find(rule => rule.Id == "edge");
        SeatingRule notEdge = loaded.Rules.Find(rule => rule.Id == "not-edge");
        SeatingRule corner = loaded.Rules.Find(rule => rule.Id == "corner");
        SeatingRule notCorner = loaded.Rules.Find(rule => rule.Id == "not-corner");
        Assert(edge != null && edge.RuleType == RuleType.SameEdgeAsPrev
            && edge.Polarity == RulePolarity.Positive
            && corner != null && corner.RuleType == RuleType.SameCornerAsPrev
            && corner.Polarity == RulePolarity.Positive,
            "旧历史边角正向规则读取异常");
        Assert(notEdge != null && notEdge.RuleType == RuleType.SameEdgeAsPrev
            && notEdge.Polarity == RulePolarity.Negative
            && notEdge.GetEffectiveType() == RuleType.NotSameEdgeAsPrev
            && notCorner != null && notCorner.RuleType == RuleType.SameCornerAsPrev
            && notCorner.Polarity == RulePolarity.Negative
            && notCorner.GetEffectiveType() == RuleType.NotSameCornerAsPrev,
            "旧历史边角反向别名未迁移为正向 + 禁止出现");
        Assert(notEdge.GetParamString(SeatingRule.ParamKeys.Edges, "") == "四条边"
            && notEdge.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 1
            && notCorner.GetParamString(SeatingRule.ParamKeys.Corners, "") == "四角"
            && notCorner.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 1,
            "旧历史边角参数迁移丢失");

        RuleSubPreset cornersPreset = RuleSubPresetCatalog.Find("continuous-corners");
        Assert(cornersPreset != null
            && cornersPreset.CreateRule().GetSemanticSignature() != notCorner.GetSemanticSignature(),
            "子预设默认参数（Count=2/全部）应与旧文件 Count=1 保持各自语义");
        SeatingRule oldDefaultCorner = new(RuleType.NotSameCornerAsPrev, "旧默认")
        {
            StudentSelector = StudentSelectorType.All,
            HistoryCompareCount = 2
        };
        RuleDefaults.Apply(oldDefaultCorner);
        Assert(cornersPreset.CreateRule().GetSemanticSignature() == oldDefaultCorner.GetSemanticSignature(),
            "不连续坐角子预设应与旧别名（两次对比）语义一致");

        string roundTrip = TempFile("legacy-history-special-roundtrip.seat");
        ClassFileService.Save(loaded, roundTrip);
        string savedText = File.ReadAllText(roundTrip);
        Assert(!savedText.Contains("Type=NotSameEdgeAsPrev")
            && !savedText.Contains("Type=NotSameCornerAsPrev"),
            "历史边角反向别名保存后仍写回别名类型");
        ClassGroup reloaded = ClassFileService.Load(roundTrip);
        Assert(reloaded.Rules.Count == 4
            && reloaded.Rules.Find(rule => rule.Id == "not-edge").RuleType == RuleType.SameEdgeAsPrev
            && reloaded.Rules.Find(rule => rule.Id == "not-edge").Polarity == RulePolarity.Negative
            && reloaded.Rules.Find(rule => rule.Id == "not-corner").RuleType == RuleType.SameCornerAsPrev
            && reloaded.Rules.Find(rule => rule.Id == "not-corner").Polarity == RulePolarity.Negative,
            "历史边角兼容读取保存/重载不幂等");
    }

    /// <summary>
    /// 硬 AND 中的固定条件必须锁死；硬 OR 中的固定条件只是可选分支，不能限制学生移动。
    /// </summary>
    private static void HardAndFixedPositionLocksButHardOrDoesNot()
    {
        static (Classroom Room, SeatingResult Result, SeatingRule Root,
            SeatingRule FixedChild, SeatingRule RowChild) Solve(CompositeOperator op)
        {
            var room = new Classroom(2, 1);
            var a = Student("a", "矮个甲");
            a.Height = 150;
            var b = Student("b", "高个乙");
            b.Height = 180;
            var fixedChild = new SeatingRule(RuleType.FixedPosition, "甲固定后排")
            {
                Id = "fixed-child",
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                Usage = RuleUsage.SubRuleOnly,
                Priority = RulePriority.Hard,
                TargetRow = 1,
                TargetColumn = 0
            };
            bool isAnd = op == CompositeOperator.And;
            var rowChild = new SeatingRule(isAnd ? RuleType.MustBeFrontRow : RuleType.MustBeBackRow,
                isAnd ? "乙坐前排" : "乙坐后排")
            {
                Id = "row-child",
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["b"],
                Usage = RuleUsage.SubRuleOnly,
                Priority = RulePriority.Hard
            };
            rowChild.SetParam(SeatingRule.ParamKeys.N, 1);
            var root = new SeatingRule(isAnd ? RuleType.CompositeAnd : RuleType.CompositeOr, "硬性组合")
            {
                Id = "hard-root",
                IsComposite = true,
                CompositeOp = op,
                Priority = RulePriority.Hard,
                ChildRuleIds = [fixedChild.Id, rowChild.Id]
            };
            var heightSort = new SeatingRule(RuleType.HeightSort, "矮个优先")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            var solver = new SeatingSolver(room, [a, b], [fixedChild, rowChild, root, heightSort])
            {
                MaxSeconds = 1,
                Strength = SolveStrength.Low,
                Seed = 20261126
            };
            return (room, solver.Solve(), root, fixedChild, rowChild);
        }

        var andCase = Solve(CompositeOperator.And);
        Assert(andCase.Result.IsSuccess && andCase.Room.Seats[1, 0].Student?.Id == "a"
            && andCase.Room.Seats[0, 0].Student?.Id == "b",
            "硬 AND 中的固定座位未锁死，实际布局=" + FlattenLayout(andCase.Room));
        Assert(new RuleEngine(andCase.Room, [Student("a", "甲"), Student("b", "乙")],
            [andCase.FixedChild, andCase.RowChild, andCase.Root]).EvaluateRule(andCase.Root),
            "硬 AND 固定分支最终未满足");

        var orCase = Solve(CompositeOperator.Or);
        Assert(orCase.Result.IsSuccess && orCase.Room.Seats[0, 0].Student?.Id == "a"
            && orCase.Room.Seats[1, 0].Student?.Id == "b",
            "硬 OR 中的可选固定条件仍锁死学生，实际布局=" + FlattenLayout(orCase.Room));
        Assert(new RuleEngine(orCase.Room, [Student("a", "甲"), Student("b", "乙")],
            [orCase.FixedChild, orCase.RowChild, orCase.Root]).EvaluateRule(orCase.Root),
            "硬 OR 应通过乙坐后排分支满足");
    }

    private static void IncrementalEvaluationMatchesFullAfterRandomMoves()
    {
        var room = new Classroom(4, 4);
        room.Seats[3, 3].IsActive = false;
        List<Student> students = [];
        for (int i = 0; i < 12; i++)
        {
            Student student = Student("s" + i, "学生" + i);
            student.Vision = 4.2 + (i % 6) * 0.15;
            student.Height = 150 + (i % 5) * 7;
            student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            student.Group = "组" + (i % 3);
            student.IsLeader = i % 4 == 0;
            student.Grade = 60 + (i % 7) * 6;
            students.Add(student);
        }
        List<Seat> initialSeats = room.GetActiveSeats();
        for (int i = 0; i < students.Count; i++) initialSeats[i].Student = students[i];
        List<SeatingSnapshot> history = [SeatingSnapshot.FromClassroom(room, "初始布局", SnapshotType.Manual)];

        var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定甲")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s0"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        var sortChild = new SeatingRule(RuleType.VisionPriority, "组合内视力排序")
        {
            StudentSelector = StudentSelectorType.All,
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.High
        };
        var pairChild = new SeatingRule(RuleType.SameRowRequired, "组合内同排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s1", "s2"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.High
        };
        var composite = new SeatingRule(RuleType.CompositeAnd, "排序与同排组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [sortChild.Id, pairChild.Id],
            Priority = RulePriority.High
        };
        var reverseVision = new SeatingRule(RuleType.VisionPriorityReversed, "反向视力")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        var heightAsc = new SeatingRule(RuleType.HeightSort, "身高升序")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        var heightDesc = new SeatingRule(RuleType.HeightSort, "身高降序")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        heightDesc.SetParam(SeatingRule.ParamKeys.Direction, "降序");
        var genderMix = new SeatingRule(RuleType.GenderMix, "男女同桌")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        var groupMix = new SeatingRule(RuleType.GroupMix, "小组分散")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        groupMix.SetParam(SeatingRule.ParamKeys.Distance, "2");
        var occlusion = new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        occlusion.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
        var historyRule = new SeatingRule(RuleType.NotSameSeatAsPrev, "不重复历史座位")
        {
            StudentSelector = StudentSelectorType.All,
            HistoryCompareCount = 2,
            Priority = RulePriority.Low
        };
        List<SeatingRule> rules =
            [fixedRule, sortChild, pairChild, composite, reverseVision, heightAsc, heightDesc,
                genderMix, groupMix, occlusion, historyRule];
        var engine = new RuleEngine(room, students, rules)
        {
            VerifyIncremental = true
        };
        engine.SetHistorySnapshots(history);
        AssertObjectiveMatchesFull(engine, room, students, rules, history, "首次全量");
        Assert(engine.FullEvaluationCount == 1 && engine.IncrementalEvaluationCount == 0,
            "首次评价应记为全量");

        Random random = new(20261126);
        for (int step = 0; step < 60; step++)
        {
            List<Seat> occupied = room.GetActiveSeats().Where(seat => seat.Student != null).ToList();
            if (step % 7 == 6 && occupied.Count >= 2)
            {
                int start = random.Next(occupied.Count - 1);
                int end = Math.Min(occupied.Count - 1, start + random.Next(1, 4));
                Student[] original = new Student[end - start + 1];
                for (int i = start; i <= end; i++) original[i - start] = occupied[i].Student;
                for (int i = end; i > start; i--) occupied[i].Student = occupied[i - 1].Student;
                occupied[start].Student = original[^1];
                engine.NotifySeatChange(occupied.Skip(start).Take(end - start + 1).ToArray());
                AssertObjectiveMatchesFull(engine, room, students, rules, history, "区段旋转-" + step);
                for (int i = start; i <= end; i++) occupied[i].Student = original[i - start];
                engine.NotifySeatChange(occupied.Skip(start).Take(end - start + 1).ToArray());
                AssertObjectiveMatchesFull(engine, room, students, rules, history, "旋转回滚-" + step);
            }
            else if (step % 5 == 4)
            {
                List<Seat> empty = room.GetActiveSeats().Where(seat => seat.Student == null).ToList();
                if (occupied.Count > 0 && empty.Count > 0)
                {
                    Seat from = occupied[random.Next(occupied.Count)];
                    Seat to = empty[random.Next(empty.Count)];
                    (from.Student, to.Student) = (to.Student, from.Student);
                    engine.NotifySeatChange(from, to);
                    AssertObjectiveMatchesFull(engine, room, students, rules, history, "移动空座-" + step);
                }
            }
            else if (step % 3 == 2 && occupied.Count >= 3)
            {
                Seat a = occupied[random.Next(occupied.Count)];
                Seat b = occupied[random.Next(occupied.Count)];
                Seat c = occupied[random.Next(occupied.Count)];
                if (a != b && b != c && a != c)
                {
                    Student sa = a.Student, sb = b.Student, sc = c.Student;
                    a.Student = sc; b.Student = sa; c.Student = sb;
                    engine.NotifySeatChange(a, b, c);
                    AssertObjectiveMatchesFull(engine, room, students, rules, history, "三循环-" + step);
                }
            }
            else if (occupied.Count >= 2)
            {
                Seat a = occupied[random.Next(occupied.Count)];
                Seat b = occupied[random.Next(occupied.Count)];
                if (a != b)
                {
                    (a.Student, b.Student) = (b.Student, a.Student);
                    engine.NotifySeatChange(a, b);
                    AssertObjectiveMatchesFull(engine, room, students, rules, history, "随机交换-" + step);
                }
            }
            Assert(engine.EvaluationCount == engine.FullEvaluationCount + engine.IncrementalEvaluationCount,
                "评价统计口径不一致");
        }
        Seat removedSeat = room.GetActiveSeats().First(seat => seat.Student != null);
        Student removedStudent = removedSeat.Student;
        removedSeat.Student = null;
        engine.NotifySeatChange(removedSeat);
        AssertObjectiveMatchesFull(engine, room, students, rules, history, "学生移到空座集合");
        removedSeat.Student = removedStudent;
        engine.NotifySeatChange(removedSeat);
        AssertObjectiveMatchesFull(engine, room, students, rules, history, "学生从空座集合恢复");

        Assert(engine.IncrementalEvaluationCount > 0, "随机座位变化未产生增量评价");
        Assert(engine.LastVerificationError == null, "增量自校验失败：" + engine.LastVerificationError);
        Assert(room.Seats[3, 3].Student == null, "停用座位被随机操作误用");
    }

    private static void CompositeHistoryIncrementalAndFallback()
    {
        var room = new Classroom(3, 3);
        List<Student> students =
        [
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        ];
        for (int i = 0; i < students.Count; i++)
        {
            students[i].Vision = 4.4 + i * 0.2;
            students[i].Height = 150 + i * 8;
            room.Seats[i / 3, i % 3].Student = students[i];
        }
        var sort = new SeatingRule(RuleType.HeightSort, "历史组合排序")
        {
            StudentSelector = StudentSelectorType.All,
            Usage = RuleUsage.SubRuleOnly
        };
        var history = new SeatingRule(RuleType.NotSameSeatAsPrev, "历史组合换座")
        {
            StudentSelector = StudentSelectorType.All,
            Usage = RuleUsage.SubRuleOnly,
            HistoryCompareCount = 2
        };
        var root = new SeatingRule(RuleType.CompositeAnd, "历史与排序组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [sort.Id, history.Id],
            Priority = RulePriority.High
        };
        List<SeatingRule> rules = [sort, history, root];
        List<SeatingSnapshot> snapshots = [];
        var engine = new RuleEngine(room, students, rules) { VerifyIncremental = true };
        engine.SetHistorySnapshots(snapshots);
        AssertObjectiveMatchesFull(engine, room, students, rules, snapshots, "零历史");

        snapshots = [SeatingSnapshot.FromClassroom(room, "历史一", SnapshotType.Manual)];
        engine.SetHistorySnapshots(snapshots);
        AssertObjectiveMatchesFull(engine, room, students, rules, snapshots, "一份历史");
        (room.Seats[0, 0].Student, room.Seats[0, 1].Student) =
            (room.Seats[0, 1].Student, room.Seats[0, 0].Student);
        engine.NotifySeatChange(room.Seats[0, 0], room.Seats[0, 1]);
        AssertObjectiveMatchesFull(engine, room, students, rules, snapshots, "一份历史交换");

        var second = SeatingSnapshot.FromClassroom(room, "历史二", SnapshotType.Manual);
        snapshots = [snapshots[0], second];
        engine.SetHistorySnapshots(snapshots);
        AssertObjectiveMatchesFull(engine, room, students, rules, snapshots, "多历史");
        (room.Seats[1, 0].Student, room.Seats[1, 1].Student) =
            (room.Seats[1, 1].Student, room.Seats[1, 0].Student);
        engine.NotifySeatChange(room.Seats[1, 0], room.Seats[1, 1]);
        AssertObjectiveMatchesFull(engine, room, students, rules, snapshots, "多历史三循环前");

        Seat cycleA = room.Seats[0, 0], cycleB = room.Seats[0, 1], cycleC = room.Seats[0, 2];
        Student sa = cycleA.Student, sb = cycleB.Student, sc = cycleC.Student;
        cycleA.Student = sc; cycleB.Student = sa; cycleC.Student = sb;
        engine.NotifySeatChange(cycleA, cycleB, cycleC);
        AssertObjectiveMatchesFull(engine, room, students, rules, snapshots, "多历史三循环");

        var valid = new SeatingRule(RuleType.MustBeFrontRow, "有效前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        valid.SetParam(SeatingRule.ParamKeys.N, "1");
        var missingRoot = new SeatingRule(RuleType.CompositeAnd, "缺失子规则")
        {
            IsComposite = true,
            ChildRuleIds = [valid.Id, "missing-child"]
        };
        List<SeatingRule> missingRules = [valid, missingRoot];
        var missingEngine = new RuleEngine(room, students, missingRules) { VerifyIncremental = true };
        AssertObjectiveMatchesFull(missingEngine, room, students, missingRules, snapshots, "缺失子规则首次");
        (room.Seats[2, 0].Student, room.Seats[2, 1].Student) =
            (room.Seats[2, 1].Student, room.Seats[2, 0].Student);
        missingEngine.NotifySeatChange(room.Seats[2, 0], room.Seats[2, 1]);
        AssertObjectiveMatchesFull(missingEngine, room, students, missingRules, snapshots, "缺失子规则变化");
        Assert(missingEngine.IncrementalEvaluationCount == 0, "缺失子规则未回退全量");

        var unknown = new SeatingRule(RuleType.Custom, "未知规则")
        {
            TypeUnknown = true,
            StudentSelector = StudentSelectorType.All
        };
        var unknownRoot = new SeatingRule(RuleType.CompositeOr, "未知子规则")
        {
            IsComposite = true,
            ChildRuleIds = [unknown.Id, valid.Id]
        };
        List<SeatingRule> unknownRules = [unknown, valid, unknownRoot];
        var unknownEngine = new RuleEngine(room, students, unknownRules) { VerifyIncremental = true };
        AssertObjectiveMatchesFull(unknownEngine, room, students, unknownRules, snapshots, "未知规则首次");
        unknownEngine.NotifySeatChange(room.Seats[2, 0], room.Seats[2, 1]);
        AssertObjectiveMatchesFull(unknownEngine, room, students, unknownRules, snapshots, "未知规则变化");
        Assert(unknownEngine.IncrementalEvaluationCount == 0, "未知规则未回退全量");

        var cycleRootA = new SeatingRule(RuleType.CompositeAnd, "环A")
        {
            Id = "cycle-a", IsComposite = true, ChildRuleIds = ["cycle-b"]
        };
        var cycleRootB = new SeatingRule(RuleType.CompositeOr, "环B")
        {
            Id = "cycle-b", IsComposite = true, ChildRuleIds = ["cycle-a"]
        };
        List<SeatingRule> cycleRules = [cycleRootA, cycleRootB, valid];
        var cycleEngine = new RuleEngine(room, students, cycleRules) { VerifyIncremental = true };
        AssertObjectiveMatchesFull(cycleEngine, room, students, cycleRules, snapshots, "环路首次");
        cycleEngine.NotifySeatChange(room.Seats[2, 0], room.Seats[2, 1]);
        AssertObjectiveMatchesFull(cycleEngine, room, students, cycleRules, snapshots, "环路变化");
        Assert(cycleEngine.IncrementalEvaluationCount == 0, "环路规则未回退全量");
    }

    private static void HardFeasibleBestCannotDegrade()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        List<Student> students = [a, b];
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        var hard = new SeatingRule(RuleType.FixedPosition, "甲固定前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        var solver = new SeatingSolver(room, students, [hard]) { Seed = 20261126 };
        double[] penalties = new double[RuleEngine.PriorityLevelCount];
        int[] violations = new int[RuleEngine.PriorityLevelCount];
        double[] deviations = new double[RuleEngine.PriorityLevelCount];
        double[] worst = new double[RuleEngine.PriorityLevelCount];
        new RuleEngine(room, students, [hard]).FastEvaluateByPriority(penalties, violations, deviations, worst);
        Assert(violations[0] == 0, "测试构造的初始最佳解应满足 Hard");

        SetSolverArray(solver, "_curPenalties", penalties);
        SetSolverArray(solver, "_curViolations", violations);
        SetSolverArray(solver, "_curDeviationSums", deviations);
        SetSolverArray(solver, "_curWorstDeviations", worst);
        SetSolverArray(solver, "_bestPenalties", penalties);
        SetSolverArray(solver, "_bestViolations", violations);
        SetSolverArray(solver, "_bestDeviationSums", deviations);
        SetSolverArray(solver, "_bestWorstDeviations", worst);
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] best = (StudentSeatPair[])save.Invoke(solver, null);

        (room.Seats[0, 0].Student, room.Seats[1, 0].Student) =
            (room.Seats[1, 0].Student, room.Seats[0, 0].Student);
        MethodInfo tryAccept = typeof(SeatingSolver).GetMethod("TryAccept", BindingFlags.Instance | BindingFlags.NonPublic);
        object[] arguments = [1.0, best, 0];
        bool accepted = (bool)tryAccept.Invoke(solver, arguments);
        Assert(!accepted, "已有 Hard=0 最佳解时接受了 Hard>0 候选");
        best = (StudentSeatPair[])arguments[1];
        Assert(best.Any(pair => pair.StudentId == "a" && pair.Row == 0 && pair.Column == 0),
            "拒绝退化候选后最佳快照被破坏");
    }

    private static void WorstDeviationObjectiveAndTieBreak()
    {
        var room = new Classroom(3, 1);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        room.Seats[2, 0].Student = a;
        room.Seats[1, 0].Student = b;
        room.Seats[0, 0].Student = c;
        var frontA = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.High
        };
        frontA.SetParam(SeatingRule.ParamKeys.N, "1");
        var frontB = new SeatingRule(RuleType.MustBeFrontRow, "乙前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b"],
            Priority = RulePriority.High
        };
        frontB.SetParam(SeatingRule.ParamKeys.N, "1");
        ObjectiveVector objective = new RuleEngine(room, [a, b, c], [frontA, frontB]).EvaluateObjective();
        ObjectiveLevelSummary high = objective[RulePriority.High];
        // 前后排特例与通用座位范围统一口径后，偏差按“违规人数/已入座人数”计算。
        Assert(high.UnmetCount == 2 && Math.Abs(high.DeviationSum - 2.0) < 1e-9
            && Math.Abs(high.WorstDeviation - 1.0) < 1e-9,
            "目标向量未按归一化偏差聚合最坏值：" + high.DeviationSum + "/" + high.WorstDeviation);

        MethodInfo compare = typeof(SeatingSolver).GetMethod("CompareScoreWithSoftTiebreak", BindingFlags.Static | BindingFlags.NonPublic);
        int[] leftViolations = [0, 1, 0, 0];
        int[] rightViolations = [0, 1, 0, 0];
        double[] leftSums = [0, 1, 0, 0];
        double[] rightSums = [0, 1, 0, 0];
        double[] leftWorst = [0, 0.5, 0, 0];
        double[] rightWorst = [0, 2.0 / 3.0, 0, 0];
        int result = (int)compare.Invoke(null,
            [leftViolations, leftSums, leftWorst, rightViolations, rightSums, rightWorst]);
        Assert(result < 0, "同未满足数和偏差和时，求解器未用 WorstDeviation 决胜");
    }

    private static void SolverProgressStages()
    {
        var room = new Classroom(3, 2);
        List<Student> students = [];
        for (int i = 0; i < 6; i++)
        {
            var student = Student("p" + i, "进度" + i);
            student.Vision = 4.0 + i * 0.1;
            student.Height = 180 - i * 5;
            students.Add(student);
        }
        List<SeatingRule> rules =
        [
            new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium },
            new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
        ];
        var progress = new RecordingProgress();
        var solver = new SeatingSolver(room, students, rules)
        {
            MaxSeconds = 1,
            Strength = SolveStrength.Low,
            Seed = 20261126,
            Progress = progress
        };
        SeatingResult result = solver.Solve();
        Assert(result.Evaluations > 0, "进度测试未产生候选评价");
        Assert(progress.Items.Any(p => p.Stage == "初始化")
            && progress.Items.Any(p => p.Stage == "退火")
            && progress.Items.Any(p => p.Stage == "修复")
            && progress.Items.Any(p => p.Stage == "完成"),
            "进度报告缺少初始化、退火、修复或完成阶段");
        Assert(progress.Items[^1].Stage == "完成", "完成进度不是最后一条");
        for (int i = 1; i < progress.Items.Count; i++)
        {
            SolveProgress previous = progress.Items[i - 1];
            SolveProgress current = progress.Items[i];
            Assert(current.Evaluations >= previous.Evaluations
                && current.ElapsedMilliseconds >= previous.ElapsedMilliseconds,
                "进度评价数或耗时发生倒退");
            if (previous.Stage == current.Stage)
                Assert(current.ElapsedMilliseconds - previous.ElapsedMilliseconds >= 140,
                    "同一阶段进度报告频率高于约150ms节流阈值");
        }
    }

    private static SeatingRule NotAtSeat(string studentId, int column)
    {
        return new SeatingRule(RuleType.NotFixedPosition, "禁止座位" + studentId)
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [studentId],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = column
        };
    }

    private static void HardRangeAugmentingMatchFeasible()
    {
        var room = new Classroom(1, 3);
        var a = Student("a", "甲"); a.Vision = 4.0;
        var b = Student("b", "乙"); b.Vision = 4.1;
        var c = Student("c", "丙"); c.Vision = 4.2;
        List<Student> students = [a, b, c];
        // 三人的域都为两个座位；按偏好落座后必须为丙增广改派甲，不能静默放宽 Hard。
        List<SeatingRule> rules = [NotAtSeat("a", 2), NotAtSeat("b", 1), NotAtSeat("c", 1)];
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.Low, MaxSeconds = 1, Seed = 20261126
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "可行 Hard 允许域增广匹配失败：" + result.Message);
        Assert(room.Seats[0, 2].Student?.Id != "a", "甲被错误放到禁止座位");
        Assert(room.Seats[0, 1].Student?.Id is not ("b" or "c"), "乙/丙被错误放到禁止座位");
        var engine = new RuleEngine(room, students, rules);
        Assert(rules.All(engine.EvaluateRule), "最终布局破坏 Hard 允许域");
    }

    private static void HardRangeAugmentingMatchDiagnostic()
    {
        var room = new Classroom(1, 2);
        List<Student> students = [Student("a", "甲"), Student("b", "乙")];
        var fixedA = new SeatingRule(RuleType.FixedPosition, "甲固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
        };
        var fixedB = new SeatingRule(RuleType.FixedPosition, "乙固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["b"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
        };
        var solver = new SeatingSolver(room, students, [fixedA, fixedB]) { Seed = 20261126 };
        SeatingResult result = solver.Solve();
        Assert(!result.IsSuccess, "同一 Hard 允许座位被两名学生争用时不应报告成功");
        Assert(result.PreflightMessages.Any(message => message.Contains("Hard允许座位增广匹配失败")
            && message.Contains("甲") && message.Contains("允许座位")), "匹配失败缺少学生和允许域诊断");
        var placed = room.GetActiveSeats().Where(seat => seat.Student != null).Select(seat => seat.Student.Id).ToList();
        Assert(placed.Count == 2 && placed.Distinct().Count() == 2, "诊断回退布局仍应完整且不重复落座");
    }

    private static void RuleAwareCandidatesKeepHardAndCache()
    {
        var room = new Classroom(3, 4);
        List<Student> students = [];
        for (int i = 0; i < 10; i++)
        {
            var student = Student("s" + i, "学生" + i);
            student.Vision = 4.2 + (i % 5) * 0.15;
            student.Height = 150 + (i * 7) % 35;
            student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            students.Add(student);
        }
        var front = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"],
            Priority = RulePriority.Hard
        };
        front.SetParam(SeatingRule.ParamKeys.N, "1");
        var back = new SeatingRule(RuleType.MustBeBackRow, "乙后排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s1"],
            Priority = RulePriority.Hard
        };
        back.SetParam(SeatingRule.ParamKeys.N, "1");
        var height = new SeatingRule(RuleType.HeightSort, "身高排序")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        var solver = new SeatingSolver(room, students, [front, back, height])
        {
            Strength = SolveStrength.Low, MaxSeconds = 1, Seed = 20261126,
            VerifyIncremental = true
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "规则感知搜索破坏 Hard：" + result.Message);
        Assert(room.Seats[0, 0].Student?.Id == "s0" || room.Seats[0, 1].Student?.Id == "s0"
            || room.Seats[0, 2].Student?.Id == "s0" || room.Seats[0, 3].Student?.Id == "s0",
            "Hard 前排学生被候选移动出允许域");
        Assert(room.Seats[2, 0].Student?.Id == "s1" || room.Seats[2, 1].Student?.Id == "s1"
            || room.Seats[2, 2].Student?.Id == "s1" || room.Seats[2, 3].Student?.Id == "s1",
            "Hard 后排学生被候选移动出允许域");
        Assert(solver.LastVerificationError == null, "规则感知候选增量结果不一致：" + solver.LastVerificationError);
        Assert(result.IncrementalEvaluations > 0, "候选搜索未复用增量缓存");
    }

    private static void HighKeepsBalancedPrefix()
    {
        static (Classroom Room, SeatingResult Result, SeatingSolver Solver) Run(SolveStrength strength)
        {
            var room = new Classroom(3, 4);
            List<Student> students = [];
            int[] heights = { 178, 151, 166, 158, 181, 154, 169, 163 };
            for (int i = 0; i < 8; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = 4.1 + (i % 4) * 0.15;
                student.Height = heights[i];
                student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
                student.IsLeader = i == 0;
                students.Add(student);
            }
            var leader = new SeatingRule(RuleType.MustInSeatRange, "干部前排")
            {
                StudentSelector = StudentSelectorType.ByLeader, SeatRange = SeatRangeType.FrontRows,
                SeatRangeValue = "1", Priority = RulePriority.Hard
            };
            var vision = new SeatingRule(RuleType.VisionPriority, "视力排序")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            };
            var height = new SeatingRule(RuleType.HeightSort, "身高排序")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
            };
            var gender = new SeatingRule(RuleType.GenderMix, "性别搭配")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            };
            // High 档需在 Balanced 前缀之上继续执行 LNS 等额外策略，软约束不能提前达标。
            foreach (SeatingRule rule in (SeatingRule[]) [vision, height, gender])
            {
                rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
            }
            var solver = new SeatingSolver(room, students, [leader, vision, height, gender])
            {
                Strength = strength, MaxSeconds = 0, Seed = 20261126
            };
            return (room, solver.Solve(), solver);
        }

        var balanced = Run(SolveStrength.Balanced);
        var high = Run(SolveStrength.High);
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] balancedAssignment = (StudentSeatPair[])save.Invoke(balanced.Solver, null);
        StudentSeatPair[] prefix = (StudentSeatPair[])GetSolverField(high.Solver, "_balancedPrefixAssignment");
        Assert(prefix != null && prefix.Length == balancedAssignment.Length,
            "High 未保存完整的均衡前缀快照");
        string LayoutKey(StudentSeatPair[] assignment) => string.Join(";", assignment
            .OrderBy(pair => pair.StudentId, StringComparer.Ordinal)
            .Select(pair => pair.StudentId + "@" + pair.Row + "," + pair.Column));
        MethodInfo restore = typeof(SeatingSolver).GetMethod("RestoreAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        restore.Invoke(high.Solver, [prefix]);
        var prefixEngine = (RuleEngine)GetSolverField(high.Solver, "_ruleEngine");
        prefixEngine.InvalidateCache();
        ObjectiveVector prefixObjective = prefixEngine.EvaluateObjective();
        Assert(LayoutKey(prefix) == LayoutKey(balancedAssignment),
            "High 均衡前缀内容与独立 Balanced 结果不一致");
        Assert(prefixObjective.CompareTo(balanced.Result.BestObjective) == 0,
            "High 均衡前缀目标劣于独立 Balanced 结果");
        Assert(high.Result.PrefixEvaluations == balanced.Result.PrefixEvaluations,
            "High 与 Balanced 的确定性前缀工作量不一致");
        Assert(CompareObjective(high.Result.BestObjective, balanced.Result.BestObjective) <= 0,
            "High 额外策略劣化了 Balanced 前缀目标");
        Assert(high.Result.LnsAttempts > 0,
            "High 未实际执行额外破坏重建：LNS=" + high.Result.LnsAttempts);
    }

    private static void HighSkipsLnsWithTwoMovableStudents()
    {
        var room = new Classroom(1, 5);
        List<Student> students =
        [
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"),
            Student("d", "丁"), Student("e", "戊")
        ];
        students[0].Vision = 4.2;
        students[1].Vision = 4.1;
        students[2].Vision = 4.0;
        students[3].Vision = 5.0;
        students[4].Vision = 4.9;
        for (int i = 0; i < students.Count; i++) room.Seats[0, i].Student = students[i];
        List<SeatingRule> rules =
        [
            new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium }
        ];
        for (int i = 0; i < 3; i++)
        {
            var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定" + i)
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [students[i].Id],
                Priority = RulePriority.Hard,
                TargetRow = 0,
                TargetColumn = i
            };
            rules.Add(fixedRule);
        }
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.High,
            MaxSeconds = 1,
            Seed = 20261126
        };
        var sw = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        sw.Stop();
        Assert(result.IsSuccess, "两个可移动学生的Hard固定布局被破坏");
        Assert(result.LnsAttempts == 0, "少于3个可移动学生仍执行LNS：" + result.LnsAttempts);
        Assert(sw.ElapsedMilliseconds < 1500,
            "两个可移动学生时High仍空转到LNS截止：" + sw.ElapsedMilliseconds + "ms");
    }

    private static void DestroyRebuildEscapesLocalOptimum()
    {
        var room = new Classroom(1, 5);
        List<Student> students =
        [
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"),
            Student("d", "丁"), Student("e", "戊")
        ];
        var rules = BuildExactSeatRules(students);
        AssignOrder(room, students, ["c", "b", "e", "d", "a"]);
        var engine = new RuleEngine(room, students, rules.Rules);
        Assert(!engine.EvaluateRule(rules.Root), "局部最优测试初始布局不应满足精确座位组合");
        var solver = new SeatingSolver(room, students, rules.Rules)
        {
            Strength = SolveStrength.High, Seed = 20261126
        };
        Dictionary<string, SeatingSolver.AllowedSeatDomain> domains = FullSeatDomains(room, students);
        SetSolverField(solver, "_hardAllowedSeats", domains);
        double[] penalties = new double[RuleEngine.PriorityLevelCount];
        int[] violations = new int[RuleEngine.PriorityLevelCount];
        double[] sums = new double[RuleEngine.PriorityLevelCount];
        double[] worst = new double[RuleEngine.PriorityLevelCount];
        engine.FastEvaluateByPriority(penalties, violations, sums, worst);
        SetSolverArray(solver, "_curPenalties", penalties);
        SetSolverArray(solver, "_curViolations", violations);
        SetSolverArray(solver, "_curDeviationSums", sums);
        SetSolverArray(solver, "_curWorstDeviations", worst);
        SetSolverArray(solver, "_bestPenalties", (double[])penalties.Clone());
        SetSolverArray(solver, "_bestViolations", (int[])violations.Clone());
        SetSolverArray(solver, "_bestDeviationSums", (double[])sums.Clone());
        SetSolverArray(solver, "_bestWorstDeviations", (double[])worst.Clone());
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] best = (StudentSeatPair[])save.Invoke(solver, null);
        List<Seat> movable = (List<Seat>)InvokeSolver(solver, "CollectMovableSeats");
        var sw = Stopwatch.StartNew();
        object[] arguments = [sw, CancellationToken.None, movable, long.MaxValue, 160, best, 0, 0];
        InvokeSolver(solver, "RunLargeNeighborhoodSearch", arguments);
        sw.Stop();
        Assert((int)arguments[7] > 0 && (int)GetSolverField(solver, "_lnsAttempts") > 0,
            "破坏重建尝试计数未反映实际额外操作");
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rules.Root), "破坏重建未跳出已知局部最优，当前布局=" + FlattenLayout(room));
        AssertLayout(room, ["a", "b", "c", "d", "e"]);
    }

    private static void RuleLevelLnsTargetsViolatedRules()
    {
        var room = new Classroom(1, 5);
        List<Student> students =
        [
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"),
            Student("d", "丁"), Student("e", "戊")
        ];
        AssignOrder(room, students, ["a", "b", "c", "d", "e"]);
        List<SeatingRule> rules = [];
        foreach (Student student in students.Take(3))
        {
            rules.Add(new SeatingRule(RuleType.FixedPosition, student.Id + "固定")
            {
                Id = student.Id + "-rule",
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [student.Id],
                Priority = RulePriority.Medium,
                TargetRow = 0,
                TargetColumn = 0
            });
        }
        var engine = new RuleEngine(room, students, rules);
        var solver = new SeatingSolver(room, students, rules) { Seed = 20261126 };
        Dictionary<string, SeatingSolver.AllowedSeatDomain> domains = FullSeatDomains(room, students);
        SetSolverField(solver, "_hardAllowedSeats", domains);
        double[] penalties = new double[RuleEngine.PriorityLevelCount];
        int[] violations = new int[RuleEngine.PriorityLevelCount];
        double[] sums = new double[RuleEngine.PriorityLevelCount];
        double[] worst = new double[RuleEngine.PriorityLevelCount];
        engine.FastEvaluateByPriority(penalties, violations, sums, worst);
        SetSolverArray(solver, "_curPenalties", penalties);
        SetSolverArray(solver, "_curViolations", violations);
        SetSolverArray(solver, "_curDeviationSums", sums);
        SetSolverArray(solver, "_curWorstDeviations", worst);
        SetSolverArray(solver, "_bestPenalties", (double[])penalties.Clone());
        SetSolverArray(solver, "_bestViolations", (int[])violations.Clone());
        SetSolverArray(solver, "_bestDeviationSums", (double[])sums.Clone());
        SetSolverArray(solver, "_bestWorstDeviations", (double[])worst.Clone());
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] best = (StudentSeatPair[])save.Invoke(solver, null);
        List<Seat> movable = (List<Seat>)InvokeSolver(solver, "CollectMovableSeats");
        var sw = Stopwatch.StartNew();
        object[] arguments = [sw, CancellationToken.None, movable, long.MaxValue, 16, best, 0, 0];
        InvokeSolver(solver, "RunLargeNeighborhoodSearch", arguments);
        sw.Stop();
        var targeted = (HashSet<string>)GetSolverField(solver, "_lnsTargetedRuleIds");
        Assert(targeted.Contains("b-rule") && targeted.Contains("c-rule") && !targeted.Contains("a-rule"),
            "LNS未按当前违规规则轮转： " + string.Join(",", targeted));
        object[] finalizeArguments = [new SeatingResult(), sw, best, 0, 0, 0, 0.0,
            SolveStopReason.Completed, null];
        SeatingResult result = (SeatingResult)InvokeSolver(solver, "FinalizeResult", finalizeArguments);
        Assert(result.LnsRulesTargeted == 2, "LNS规则定向指标未反映实际规则数：" + result.LnsRulesTargeted);
    }

    private static void HighSolverCancellationIsPrompt()
    {
        var room = new Classroom(8, 8);
        List<Student> students = [];
        for (int i = 0; i < 40; i++)
        {
            var student = Student("s" + i, "学生" + i);
            student.Vision = 4.2 + (i % 6) * 0.15;
            student.Height = 150 + (i * 7) % 40;
            students.Add(student);
        }
        var rules = new List<SeatingRule>
        {
            new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All },
            new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All }
        };
        // 取消响应测试要求强力搜索持续运行，软约束不能提前达标。
        foreach (SeatingRule rule in rules)
        {
            rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        }
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.High, MaxSeconds = 5, Seed = 20261126
        };
        using var cancellation = new CancellationTokenSource();
        using var timer = new Timer(_ => cancellation.Cancel(), null, 100, Timeout.Infinite);
        var sw = Stopwatch.StartNew();
        bool cancelled = false;
        try { solver.Solve(cancellation.Token); }
        catch (OperationCanceledException) { cancelled = true; }
        sw.Stop();
        Assert(cancelled, "强力档求解未响应取消令牌");
        Assert(sw.ElapsedMilliseconds < 3000, "强力档取消响应过慢：" + sw.ElapsedMilliseconds + "ms");
    }

    private static void SolverStopsWhenObjectiveIsZero()
    {
        var room = new Classroom(1, 2);
        List<Student> students = [Student("a", "甲"), Student("b", "乙")];
        var solver = new SeatingSolver(room, students, [])
        {
            Strength = SolveStrength.High,
            MaxSeconds = 5,
            Seed = 20261126
        };
        var sw = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        sw.Stop();
        Assert(result.IsSuccess && result.BestObjective.Levels.All(level => level.UnmetCount == 0
            && Math.Abs(level.DeviationSum) < 1e-9 && Math.Abs(level.WorstDeviation) < 1e-9),
            "空规则集未达到零目标");
        Assert(sw.ElapsedMilliseconds < 1000,
            "全部规则已满足仍继续强力搜索：" + sw.ElapsedMilliseconds + "ms");
    }

    private static void SolverEnhancementSettingsRoundTrip()
    {
        string path = TempFile("solver-enhancement-settings.seat");
        var cls = new ClassGroup { Name = "增强设置班" };
        cls.SetSetting(ClassGroup.SettingKeys.UseGeneticAlgorithm, true);
        cls.SetSetting(ClassGroup.SettingKeys.UseParetoPopulation, true);
        cls.SetSetting(ClassGroup.SettingKeys.SearchRandomness, 83);
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.GetSettingBool(ClassGroup.SettingKeys.UseGeneticAlgorithm, false), "GA设置未往返");
        Assert(loaded.GetSettingBool(ClassGroup.SettingKeys.UseParetoPopulation, false), "Pareto设置未往返");
        Assert(loaded.GetSettingInt(ClassGroup.SettingKeys.SearchRandomness, 100) == 83, "随机程度未往返");
    }

    private static void ParetoPopulationRejectsCrossPriorityTradeoff()
    {
        ObjectiveVector best = new();
        best[2].UnmetCount = 1;
        best[2].DeviationSum = 0.4;
        best[2].WorstDeviation = 0.4;
        var population = new ParetoPopulation(4);
        Assert(population.Add([0, 1, 2, 3], best.Clone(), best), "Pareto应接纳全局最佳解");

        ObjectiveVector highTradeoff = best.Clone();
        highTradeoff[1].UnmetCount = 1;
        highTradeoff[1].DeviationSum = 0.1;
        Assert(!population.Add([1, 0, 2, 3], highTradeoff, best), "Pareto不得牺牲High换Medium");

        ObjectiveVector balancedA = best.Clone();
        balancedA[2].DeviationSum = 0.2;
        balancedA[2].WorstDeviation = 0.3;
        ObjectiveVector balancedB = best.Clone();
        balancedB[2].DeviationSum = 0.3;
        balancedB[2].WorstDeviation = 0.2;
        Assert(population.Add([0, 1, 3, 2], balancedA, best), "Pareto应接纳同层非支配解A");
        Assert(population.Add([0, 2, 1, 3], balancedB, best), "Pareto应接纳同层非支配解B");
        Assert(population.Count == 2, "同层非支配解被错误剪枝：" + population.Count);
    }

    private static void ParetoOnlyDoesNotClaimSearch()
    {
        var room = new Classroom(1, 3);
        List<Student> students = [Student("a", "甲"), Student("b", "乙"), Student("c", "丙")];
        for (int i = 0; i < students.Count; i++)
        {
            students[i].Vision = 4.0 + i * 0.1;
            students[i].Height = 180 - i * 5;
        }
        List<SeatingRule> rules =
        [
            new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium },
            new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
        ];
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.Low,
            MaxSeconds = 1,
            Seed = 20261126,
            UseParetoPopulation = true,
            UseGeneticAlgorithm = false
        };
        SeatingResult result = solver.Solve();
        Assert(result.Evaluations > 0 && !result.UsedParetoPopulation && result.ParetoPeak == 0,
            "Pareto单独开启仍被虚报为参与搜索");
    }

    private static void GeneticSearchKeepsPermutationAndHardGate()
    {
        ObjectiveVector best = new();
        best[2].UnmetCount = 1;
        best[2].DeviationSum = 2;
        best[2].WorstDeviation = 2;
        GeneticSearchResult result = GeneticSeatingSearch.Run(
            5, 4, [new[] { 0, 1, 2, 3, 4 }, new[] { 1, 0, 2, 3, 4 }], best,
            genome =>
            {
                ObjectiveVector objective = best.Clone();
                int position = Array.IndexOf(genome, 0);
                objective[2].DeviationSum = position;
                objective[2].WorstDeviation = position;
                return objective;
            },
            genome => genome[0] != 0,
            () => new[] { 0 },
            source => Enumerable.Range(0, 5).Where(index => index != source).ToArray(),
            50, new Random(20261126), 4, 32, () => true, null, CancellationToken.None);
        Assert(result.Evaluations > 0 && result.BestGenome != null, "GA未产生有效候选");
        Assert(result.BestGenome.Distinct().Count() == 5 && result.BestGenome.Take(4).Distinct().Count() == 4,
            "GA基因组不是完整排列");
        Assert(result.BestGenome[0] != 0, "GA绕过Hard允许域门禁");
        Assert(result.BestObjective[0].UnmetCount == 0, "GA产生Hard违规解");
    }

    private static void ZeroRandomnessIsDeterministicAcrossSeeds()
    {
        static string Run(int seed)
        {
            var room = new Classroom(3, 3);
            List<Student> students = [];
            for (int i = 0; i < 6; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = 4.0 + i * 0.1;
                student.Height = 180 - i * 5;
                students.Add(student);
            }
            List<SeatingRule> rules =
            [
                new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium },
                new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
            ];
            var solver = new SeatingSolver(room, students, rules)
            {
                Strength = SolveStrength.Low, MaxSeconds = 0, Seed = seed, SearchRandomness = 0
            };
            solver.Solve();
            return FlattenLayout(room);
        }
        Assert(Run(11111) == Run(99999), "随机度0仍随种子产生不同布局");
    }

    private static void ZeroRandomnessWithGeneticAndParetoIsDeterministic()
    {
        static string Run(int seed)
        {
            var room = new Classroom(3, 3);
            List<Student> students = [];
            for (int i = 0; i < 6; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = 4.0 + i * 0.1;
                student.Height = 180 - i * 5;
                students.Add(student);
            }
            var solver = new SeatingSolver(room, students,
                [new(RuleType.VisionPriority, "视力"), new(RuleType.HeightSort, "身高")])
            {
                Strength = SolveStrength.Low, MaxSeconds = 0, Seed = seed, SearchRandomness = 0,
                UseGeneticAlgorithm = true, UseParetoPopulation = true
            };
            solver.Solve();
            return FlattenLayout(room);
        }
        Assert(Run(11111) == Run(99999), "随机度0下GA/Pareto仍随种子产生不同布局");
    }

    private static void MaximumRandomnessKeepsHardConstraints()
    {
        var room = new Classroom(3, 4);
        List<Student> students = [];
        for (int i = 0; i < 8; i++)
        {
            var student = Student("s" + i, "学生" + i);
            student.Vision = 4.1 + (i % 4) * 0.15;
            student.Height = 150 + i * 4;
            students.Add(student);
        }
        var front = new SeatingRule(RuleType.MustBeFrontRow, "Hard前排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"], Priority = RulePriority.Hard
        };
        front.SetParam(SeatingRule.ParamKeys.N, 1);
        var solver = new SeatingSolver(room, students, [front])
        {
            Strength = SolveStrength.Low, MaxSeconds = 1, Seed = 20261126, SearchRandomness = 100
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess && (room.Seats[0, 0].Student?.Id == "s0"
            || room.Seats[0, 1].Student?.Id == "s0" || room.Seats[0, 2].Student?.Id == "s0"
            || room.Seats[0, 3].Student?.Id == "s0"), "随机度100放松了Hard前排");
    }

    private static void GeneticAndParetoSearchRunWithCacheVerification()
    {
        var room = new Classroom(3, 4);
        List<Student> students = [];
        for (int i = 0; i < 10; i++)
        {
            var student = Student("s" + i, "学生" + i);
            student.Vision = 4.2 + (i % 5) * 0.15;
            student.Height = 150 + (i * 7) % 35;
            student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            students.Add(student);
        }
        var front = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"], Priority = RulePriority.Hard
        };
        front.SetParam(SeatingRule.ParamKeys.N, 1);
        var back = new SeatingRule(RuleType.MustBeBackRow, "乙后排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s1"], Priority = RulePriority.Hard
        };
        back.SetParam(SeatingRule.ParamKeys.N, 1);
        var vision = new SeatingRule(RuleType.VisionPriority, "视力");
        var height = new SeatingRule(RuleType.HeightSort, "身高");
        // GA/Pareto 需要在软约束未达标时实际运行，关闭阈值宽容。
        vision.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        height.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        var solver = new SeatingSolver(room, students,
            [front, back, vision, height])
        {
            Strength = SolveStrength.Balanced, MaxSeconds = 2, Seed = 20261126,
            UseGeneticAlgorithm = true, UseParetoPopulation = true, SearchRandomness = 100,
            VerifyIncremental = true
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "GA/Pareto搜索破坏Hard");
        Assert(result.UsedGeneticAlgorithm && result.GaGenerations > 0 && result.GaEvaluations > 0,
            "GA设置启用但未实际运行");
        Assert(result.UsedParetoPopulation && result.ParetoPeak > 0, "Pareto设置启用但未形成种群");
        Assert(solver.LastVerificationError == null, "GA/Pareto增量校验失败：" + solver.LastVerificationError);
    }

    private static void SearchRandomnessClamps()
    {
        var solver = new SeatingSolver(new Classroom(1, 1), [], []);
        solver.SearchRandomness = -20;
        Assert(solver.SearchRandomness == 0, "随机度下界未钳制");
        solver.SearchRandomness = 180;
        Assert(solver.SearchRandomness == 100, "随机度上界未钳制");
    }

    private static void MaximumRandomnessProducesDistinctLayouts()
    {
        static string Run(int seed)
        {
            var room = new Classroom(3, 4);
            List<Student> students = [];
            // 两组同质学生：组间按视力分前后，组内全等等价，等优改善大量存在，
            // 用于检验随机化不会被确定性吸引子压成单一结果。
            for (int i = 0; i < 10; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = i < 5 ? 4.0 : 5.0;
                student.Height = 160;
                students.Add(student);
            }
            List<SeatingRule> rules =
            [
                new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium },
                new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
            ];
            var solver = new SeatingSolver(room, students, rules)
            {
                Strength = SolveStrength.Balanced, MaxSeconds = 1, Seed = seed, SearchRandomness = 100
            };
            SeatingResult result = solver.Solve();
            Assert(result.IsSuccess && result.HardConstraintsSatisfied == result.HardConstraintsTotal,
                "随机度100求解失败");
            return FlattenLayout(room);
        }
        var layouts = new HashSet<string> { Run(11), Run(29), Run(47), Run(83) };
        Assert(layouts.Count >= 3, "随机度100应产生明显不同的布局，实际仅 " + layouts.Count + " 种");
    }

    private static void SolutionSpaceEstimateExactCounts()
    {
        // 无约束 4 座 4 人：精确计数应为 4! = 24。
        List<List<int>> full = [new List<int> { 0, 1, 2, 3 }, new List<int> { 0, 1, 2, 3 },
            new List<int> { 0, 1, 2, 3 }, new List<int> { 0, 1, 2, 3 }];
        SolutionSpaceEstimate estimate = SolutionSpaceEstimator.Estimate(full, 4, new Random(7));
        Assert(estimate.Success && estimate.Exact && estimate.Feasible, "无约束估算应精确可行");
        Assert(Math.Abs(estimate.Log10Count - Math.Log10(24)) < 1e-6,
            "无约束 4! 计数错误：实际 " + estimate.Log10Count);

        // 一人固定座位：3! = 6。
        List<List<int>> pinned = [new List<int> { 0 }, new List<int> { 1, 2, 3 },
            new List<int> { 1, 2, 3 }, new List<int> { 1, 2, 3 }];
        SolutionSpaceEstimate pinnedEstimate = SolutionSpaceEstimator.Estimate(pinned, 4, new Random(7));
        Assert(pinnedEstimate.Exact, "小规模应精确计数");
        Assert(Math.Abs(pinnedEstimate.Log10Count - Math.Log10(6)) < 1e-6,
            "固定一人计数错误：实际 " + pinnedEstimate.Log10Count);

        // 空座存在时必须只统计真实学生的落座方式，空座彼此不可区分：
        // 2 人 4 座全灵活 = P(4,2) = 12（不是 4! = 24）；1 人固定、1 人灵活 = 3 种。
        List<List<int>> fullWithEmpty = [new List<int> { 0, 1, 2, 3 }, new List<int> { 0, 1, 2, 3 }];
        SolutionSpaceEstimate emptyEstimate = SolutionSpaceEstimator.Estimate(fullWithEmpty, 4, new Random(7));
        Assert(emptyEstimate.Success && emptyEstimate.Exact, "空座全灵活场景应精确计数");
        Assert(Math.Abs(emptyEstimate.Log10Count - Math.Log10(12)) < 1e-6,
            "2 人 4 座应计为 P(4,2)=12，实际 " + emptyEstimate.Log10Count);
        List<List<int>> pinnedWithEmpty = [new List<int> { 0 }, new List<int> { 0, 1, 2, 3 }];
        SolutionSpaceEstimate pinnedEmpty = SolutionSpaceEstimator.Estimate(pinnedWithEmpty, 4, new Random(7));
        Assert(pinnedEmpty.Exact && Math.Abs(pinnedEmpty.Log10Count - Math.Log10(3)) < 1e-6,
            "固定 1 人 + 灵活 1 人 4 座应计为 3 种，实际 " + pinnedEmpty.Log10Count);
        List<List<int>> threeInFive = [new List<int> { 0, 1, 2, 3, 4 }, new List<int> { 0, 1, 2, 3, 4 },
            new List<int> { 0, 1, 2, 3, 4 }];
        SolutionSpaceEstimate fiveEstimate = SolutionSpaceEstimator.Estimate(threeInFive, 5, new Random(7));
        Assert(fiveEstimate.Exact && Math.Abs(fiveEstimate.Log10Count - Math.Log10(60)) < 1e-6,
            "3 人 5 座应计为 P(5,3)=60，实际 " + fiveEstimate.Log10Count);

        // 学生多于座位：无解。
        List<List<int>> overfull = [new List<int> { 0, 1 }, new List<int> { 0, 1 }, new List<int> { 0, 1 }];
        SolutionSpaceEstimate overEstimate = SolutionSpaceEstimator.Estimate(overfull, 2, new Random(7));
        Assert(overEstimate.Success && !overEstimate.Feasible, "座位不足应判无解");
    }

    private static void SolutionSpaceEstimateSamplingFallback()
    {
        // 8 人 10 座，每人禁止坐“自己的”座位：精确计数应为 808393（容斥），
        // 选择乘积 9^8 超过精确枚举上限，必须走 Knuth 采样并落在合理区间。
        List<List<int>> domains = [];
        for (int i = 0; i < 8; i++)
        {
            List<int> domain = [];
            for (int seat = 0; seat < 10; seat++)
                if (seat != i) domain.Add(seat);
            domains.Add(domain);
        }
        SolutionSpaceEstimate estimate = SolutionSpaceEstimator.Estimate(domains, 10, new Random(7));
        double expected = Math.Log10(808393);
        Assert(estimate.Success && estimate.Feasible && !estimate.Exact, "大规模应采样估算");
        // 8 人 10 座存在 2 个空座；旧实现多乘 2! 会把估计抬高约 0.30 个数量级。
        Assert(Math.Abs(estimate.Log10Count - expected) < 0.2,
            "采样估算偏离理论值 10^" + expected.ToString("0.000") + "：实际 10^"
            + estimate.Log10Count.ToString("0.000"));
    }

    private static void SolveResultCarriesFeasibilityEstimate()
    {
        var room = new Classroom(2, 2);
        List<Student> students = [];
        for (int i = 0; i < 4; i++) students.Add(Student("s" + i, "学生" + i));
        var solver = new SeatingSolver(room, students, []) { Seed = 20261126 };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "无约束求解应成功");
        Assert(result.FeasibleSolutionExact && Math.Abs(result.FeasibleSolutionLog10 - Math.Log10(24)) < 1e-6,
            "结果未携带正确的可行解估算");
        Assert(result.PreflightMessages.Any(message => message.Contains("硬约束可行方案")),
            "预检提示缺少可行方案估算");
        Assert(result.GetSummary().Contains("硬约束可行方案"), "结果摘要未包含可行方案估算");
    }

    private static void PairHardPreflightWarnsInfeasibleRelation()
    {
        var room = new Classroom(1, 4);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var fixedA = new SeatingRule(RuleType.FixedPosition, "甲固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
        };
        var fixedB = new SeatingRule(RuleType.FixedPosition, "乙固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["b"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 3
        };
        var pair = new SeatingRule(RuleType.DeskmatePair, "甲乙同桌")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"],
            Priority = RulePriority.Hard
        };
        var solver = new SeatingSolver(room, [a, b], [fixedA, fixedB, pair]) { Seed = 20261126 };
        SeatingResult result = solver.Solve();
        Assert(result.PreflightMessages.Any(message => message.Contains("不存在任何可行组合")),
            "成对硬约束冲突未在预检预警");

        // 旧版“所有学生 + 显式名单”两人关系规则：求解器与引擎 GetPairSeats 一样按名单取人，
        // 不能因为选择器是“所有学生”就退回全班学生而跳过成对硬约束可行性预警。
        var c = Student("c", "丙");
        var legacyPair = new SeatingRule(RuleType.DeskmatePair, "旧版全体加名单")
        {
            Id = "legacy-pair",
            StudentSelector = StudentSelectorType.All, StudentIds = ["a", "b"],
            Priority = RulePriority.Hard
        };
        var legacySolver = new SeatingSolver(room, [a, b, c], [fixedA, fixedB, legacyPair])
        { Seed = 20261126 };
        SeatingResult legacyResult = legacySolver.Solve();
        Assert(legacyResult.PreflightMessages.Any(message => message.Contains("不存在任何可行组合")),
            "旧版“所有学生+显式名单”成对硬约束未在求解预检中按名单预警");
    }

    private static void SoftTiebreakActiveWhenHardUnmet()
    {
        // 甲固定第1列、乙固定第4列（二者非同桌列组）：硬性“甲乙同桌”必然落空，
        // 但允许域匹配正常。旧逻辑硬层未满足时完全忽略软规则；
        // 新逻辑硬层同分应继续优化身高排序，使丙(150)在丁(160)前面。
        var room = new Classroom(1, 4);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        var d = Student("d", "丁");
        a.Height = 190;
        b.Height = 180;
        c.Height = 150;
        d.Height = 160;
        var fixedA = new SeatingRule(RuleType.FixedPosition, "甲固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
        };
        var fixedB = new SeatingRule(RuleType.FixedPosition, "乙固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["b"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 3
        };
        var pair = new SeatingRule(RuleType.DeskmatePair, "甲乙同桌")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"],
            Priority = RulePriority.Hard
        };
        var heightSort = new SeatingRule(RuleType.HeightSort, "身高")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
        };
        var solver = new SeatingSolver(room, [a, b, c, d], [fixedA, fixedB, pair, heightSort])
        {
            Seed = 20261126, SearchRandomness = 0, MaxSeconds = 2
        };
        SeatingResult result = solver.Solve();
        Assert(!result.IsSuccess, "无解的同桌硬约束不应报告全部满足");
        Assert(room.Seats[0, 1].Student?.Height == 150 && room.Seats[0, 2].Student?.Height == 160,
            "硬约束未满足时软规则（身高排序）未被继续优化："
            + room.Seats[0, 1].Student?.Height + "/" + room.Seats[0, 2].Student?.Height);
    }

    private static void GenderMixRatioInfeasibilityPreflight()
    {
        var room = new Classroom(2, 4);
        List<Student> students = [];
        for (int i = 0; i < 8; i++)
        {
            var student = Student("s" + i, "学生" + i);
            student.Gender = Gender.Male;
            students.Add(student);
        }
        var mix = new SeatingRule(RuleType.GenderMix, "异性同桌")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        mix.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
        var engine = new RuleEngine(room, students, [mix]);
        System.Collections.Generic.List<string> messages = engine.CollectPreflightMessages();
        Assert(messages.Any(message => message.Contains("单一性别")),
            "单一性别班级的异性搭配规则未给出不可行提示");
    }

    private static void GenderMixPreflightHandlesMultiDeskAndSubset()
    {
        // 三人桌：5 人（4 男 1 女）坐 2 张三人桌，可做到 1 张混合桌 + 1 张单性别桌，50% 可达。
        var room = new Classroom(2, 3);
        room.StudentsPerDesk = 3;
        room.DeskmateGroups = new List<List<int>> { new List<int> { 0, 1, 2 } };
        List<Student> students = [];
        for (int i = 0; i < 5; i++)
        {
            var student = Student("m" + i, "多桌" + i);
            student.Gender = i < 4 ? Gender.Male : Gender.Female;
            students.Add(student);
        }
        var mix = new SeatingRule(RuleType.GenderMix, "多桌异性搭配")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        mix.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
        var engine = new RuleEngine(room, students, [mix]);
        List<string> messages = engine.CollectPreflightMessages();
        Assert(!messages.Any(message => message.Contains("比例最高") || message.Contains("永远无法达到")),
            "三人桌 50% 可行时不应误报不可行：" + string.Join(" | ", messages));

        // 单一性别但人数少到可以分散到不同桌而不形成同桌时，规则会直接视为满足，不应报警。
        var smallRoom = new Classroom(2, 4);
        List<Student> twoBoys = [];
        for (int i = 0; i < 2; i++)
        {
            var student = Student("b" + i, "分散" + i);
            student.Gender = Gender.Male;
            twoBoys.Add(student);
        }
        var spread = new SeatingRule(RuleType.GenderMix, "分散不形成同桌")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        spread.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
        var spreadEngine = new RuleEngine(smallRoom, twoBoys, [spread]);
        List<string> spreadMessages = spreadEngine.CollectPreflightMessages();
        Assert(!spreadMessages.Any(message => message.Contains("单一性别")),
            "两人可分散到两张空桌时不应误报单一性别不可行：" + string.Join(" | ", spreadMessages));
        smallRoom.Seats[0, 0].Student = twoBoys[0];
        smallRoom.Seats[0, 2].Student = twoBoys[1];
        Assert(spreadEngine.EvaluateRule(spread), "分散入座未形成同桌时性别搭配规则应视为满足");

        // 子集选择器只选男生：他们仍可与未选中的女生同桌成为混合桌，不应误报单一性别不可行。
        var subsetRoom = new Classroom(2, 2);
        List<Student> mixed = [];
        for (int i = 0; i < 4; i++)
        {
            var student = Student("g" + i, "子集" + i);
            student.Gender = i < 2 ? Gender.Male : Gender.Female;
            mixed.Add(student);
        }
        var subset = new SeatingRule(RuleType.GenderMix, "只选男生")
        {
            StudentSelector = StudentSelectorType.ByGender,
            StudentSelectorValue = "男",
            Priority = RulePriority.Medium
        };
        subset.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
        var subsetEngine = new RuleEngine(subsetRoom, mixed, [subset]);
        List<string> subsetMessages = subsetEngine.CollectPreflightMessages();
        Assert(!subsetMessages.Any(message => message.Contains("单一性别") || message.Contains("永远无法达到")),
            "子集选择器不应按所选子集单性别误报不可行：" + string.Join(" | ", subsetMessages));
        subsetRoom.Seats[0, 0].Student = mixed[0];
        subsetRoom.Seats[0, 1].Student = mixed[2];
        subsetRoom.Seats[1, 0].Student = mixed[1];
        subsetRoom.Seats[1, 1].Student = mixed[3];
        Assert(subsetEngine.EvaluateRule(subset), "只选男生但均与女生同桌时应满足性别搭配规则");

        // 真正不可达的比例仍要提示实际可达上限（2 女 6 男 / 22% 桌目标 80% 最高 50%）。
        var limitedRoom = new Classroom(2, 4);
        List<Student> limited = [];
        for (int i = 0; i < 8; i++)
        {
            var student = Student("l" + i, "受限" + i);
            student.Gender = i < 2 ? Gender.Female : Gender.Male;
            limited.Add(student);
        }
        var limitedRule = new SeatingRule(RuleType.GenderMix, "高比例不可达")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        limitedRule.SetParam(SeatingRule.ParamKeys.Ratio, 0.8);
        var limitedEngine = new RuleEngine(limitedRoom, limited, [limitedRule]);
        List<string> limitedMessages = limitedEngine.CollectPreflightMessages();
        Assert(limitedMessages.Any(message => message.Contains("比例最高") && message.Contains("50%")),
            "真正不可达的性别比例仍应提示 50% 上限：" + string.Join(" | ", limitedMessages));
    }

    /// <summary>
    /// 宽泛规则达到用户设定的最低满足度即视为达标（即使设为硬约束）；
    /// 固定座位等精确规则不受该参数影响，始终严格判定。
    /// </summary>
    private static void MinSatisfactionThresholdMarksSoftSatisfied()
    {
        var room = new Classroom(2, 3);
        var a = Student("a", "甲"); a.Vision = 4.0;
        var b = Student("b", "乙"); b.Vision = 4.1;
        var d = Student("d", "丁"); d.Vision = 4.35;
        var c = Student("c", "丙"); c.Vision = 4.2;
        var e = Student("e", "戊"); e.Vision = 5.0;
        var f = Student("f", "己"); f.Vision = 5.2;
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = d;
        room.Seats[1, 0].Student = c;
        room.Seats[1, 1].Student = e;
        room.Seats[1, 2].Student = f;
        var students = new List<Student> { a, b, c, d, e, f };
        var soft = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
        };
        var engine = new RuleEngine(room, students, [soft]);
        Assert(engine.EvaluateRule(soft), "默认 90% 最低满足度下轻微逆序应视为达标");
        RuleAnalysis graded = engine.AnalyzeRule(soft);
        Assert(graded.IsGraded && graded.SatisfactionPercentage < 100.0,
            "达标时满足程度分析仍应保留真实百分比：" + graded.SatisfactionPercentage);
        Assert(graded.IssueCount == 1, "达标时逆序定位明细不应丢失");

        soft.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(soft), "最低满足度设为 100% 后逆序仍应判未满足");

        soft.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 50);
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(soft), "调低最低满足度后应视为达标");

        // 宽泛规则设为硬约束时同样按最低满足度判定：硬性视力排序在默认阈值下达标。
        var hardGraded = new SeatingRule(RuleType.VisionPriority, "硬性视力排序")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Hard
        };
        var hardEngine = new RuleEngine(room, students, [hardGraded]);
        Assert(hardEngine.EvaluateRule(hardGraded),
            "硬性宽泛规则未达到最低满足度阈值时应按达标处理");
        RuleAnalysis hardAnalysis = hardEngine.AnalyzeRule(hardGraded);
        Assert(hardAnalysis.IsSatisfied && hardAnalysis.SatisfactionPercentage < 100.0,
            "硬性宽泛规则达标时分析不应虚报 100%：" + hardAnalysis.SatisfactionPercentage);
        hardGraded.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        hardEngine.InvalidateCache();
        Assert(!hardEngine.EvaluateRule(hardGraded),
            "硬性宽泛规则在 100% 阈值下逆序仍应判未满足");

        var strict = new SeatingRule(RuleType.FixedPosition, "固定甲")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 1
        };
        strict.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 50);
        Assert(!engine.EvaluateRule(strict), "精确规则不受最低满足度参数影响");

        var solver = new SeatingSolver(room, students, [soft]) { Seed = 42, MaxSeconds = 5 };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess && result.SoftConstraintsSatisfied == 1 && result.SoftConstraintsTotal == 1,
            "默认阈值下软约束统计应计为已满足：" + result.SoftConstraintsSatisfied + "/" + result.SoftConstraintsTotal);
    }

    /// <summary>
    /// 精确规则（座位范围、前后排排除等）的偏差是“违规数/总数”，少数人违规时
    /// 数值很小，但不能被最低满足度阈值吞成“已满足”。
    /// </summary>
    private static void StrictRulesIgnoreSatisfactionThreshold()
    {
        var room = new Classroom(3, 4);
        List<Student> students = [];
        for (int i = 0; i < 12; i++)
        {
            Student s = Student("s" + i, "学生" + i);
            students.Add(s);
            room.Seats[i / 4, i % 4].Student = s;
        }
        // 把第 5 名学生与第 3 名学生对调，使其恰好 1 人坐在被禁止的前 1 排（偏差 1/12 < 10%）
        room.Seats[0, 3].Student = students[5];
        room.Seats[1, 1].Student = students[3];
        var rule = new SeatingRule(RuleType.NotInSeatRange, "禁止坐第一排")
        {
            StudentSelector = StudentSelectorType.All,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        var engine = new RuleEngine(room, students, [rule]);
        Assert(!engine.EvaluateRule(rule), "精确规则 1/12 违规不应被默认阈值吞成已满足");
        RuleAnalysis analysis = engine.AnalyzeRule(rule);
        Assert(!analysis.IsGraded && !analysis.IsSatisfied,
            "精确规则不应按宽泛规则分级展示");

        // 即使把参数调到最低，精确规则也保持严格判定（参数对它不生效）。
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 1);
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(rule), "精确规则不受最低满足度参数影响");
    }

    private static void RuleCatalogExposesMinSatisfactionParam()
    {
        foreach (RuleType type in new[] { RuleType.VisionPriority, RuleType.HeightSort, RuleType.DeskmateRepeatLimit, RuleType.MultiTogether })
        {
            RuleParamSpec spec = RuleCatalog.Get(type).Params
                .FirstOrDefault(p => p.Key == SeatingRule.ParamKeys.MinSatisfaction);
            Assert(spec != null && spec.DefaultValue == "90" && spec.Min == 1 && spec.Max == 100,
                "宽泛规则目录未提供最低满足度参数：" + type);
        }
        foreach (RuleType type in new[] { RuleType.FixedPosition, RuleType.MustBeFrontRow, RuleType.DeskmatePair, RuleType.NotInSeatRange })
        {
            RuleParamSpec spec = RuleCatalog.Get(type).Params
                .FirstOrDefault(p => p.Key == SeatingRule.ParamKeys.MinSatisfaction);
            Assert(spec == null, "精确规则不应显示最低满足度参数：" + type);
        }
        var unset = new SeatingRule(RuleType.VisionPriority, "视力") { Priority = RulePriority.Medium };
        Assert(unset.GetParamInt(SeatingRule.ParamKeys.MinSatisfaction, 0) == 90,
            "新建宽泛规则应从目录播种默认最低满足度 90%");
        Assert(RuleCatalog.IsBroadType(RuleType.VisionPriority) && !RuleCatalog.IsBroadType(RuleType.FixedPosition),
            "宽泛/精确类型标记与目录不一致");
    }

    private static void FinalizeRestoresHardFeasibleSnapshot()
    {
        var room = new Classroom(1, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var fixedA = new SeatingRule(RuleType.FixedPosition, "甲固定")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
        };
        var solver = new SeatingSolver(room, [a, b], [fixedA]) { Seed = 20261126 };
        Assert(solver.Solve().IsSuccess, "Hard可行快照测试初始化失败");
        (room.Seats[0, 0].Student, room.Seats[0, 1].Student) = (room.Seats[0, 1].Student, room.Seats[0, 0].Student);
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] invalid = (StudentSeatPair[])save.Invoke(solver, null);
        var sw = Stopwatch.StartNew();
        object[] arguments = [new SeatingResult(), sw, invalid, 0, 0, 0, 0.0, SolveStopReason.TimeLimit, null];
        SeatingResult finalized = (SeatingResult)InvokeSolver(solver, "FinalizeResult", arguments);
        Assert(finalized.IsSuccess && room.Seats[0, 0].Student?.Id == "a",
            "最终输出未优先恢复Hard可行快照");
    }

    private static void FinalizeKeepsCurrentLayoutWhenHardSatisfied()
    {
        var room = new Classroom(1, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var solver = new SeatingSolver(room, [a, b], []) { Seed = 20261126 };
        solver.Solve();
        (room.Seats[0, 0].Student, room.Seats[0, 1].Student) = (room.Seats[0, 1].Student, room.Seats[0, 0].Student);
        string expectedLayout = FlattenLayout(room);
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] current = (StudentSeatPair[])save.Invoke(solver, null);
        var sw = Stopwatch.StartNew();
        object[] arguments = [new SeatingResult(), sw, current, 0, 0, 0, 0.0, SolveStopReason.Completed, null];
        SeatingResult finalized = (SeatingResult)InvokeSolver(solver, "FinalizeResult", arguments);
        Assert(finalized.IsSuccess && FlattenLayout(room) == expectedLayout,
            "Hard已满足时错误回退到旧可行快照");
    }

    private static void GeneticHighStrengthHonorsTimeBudget()
    {
        var room = new Classroom(8, 8);
        List<Student> students = [];
        for (int i = 0; i < 40; i++)
        {
            var student = Student("s" + i, "学生" + i);
            student.Vision = 4.2 + (i % 6) * 0.15;
            student.Height = 150 + (i * 7) % 40;
            student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            students.Add(student);
        }
        var front = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"], Priority = RulePriority.Hard
        };
        front.SetParam(SeatingRule.ParamKeys.N, 1);
        var back = new SeatingRule(RuleType.MustBeBackRow, "乙后排")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["s1"], Priority = RulePriority.Hard
        };
        back.SetParam(SeatingRule.ParamKeys.N, 1);
        var solver = new SeatingSolver(room, students,
            [front, back, new(RuleType.VisionPriority, "视力"), new(RuleType.HeightSort, "身高"),
                new(RuleType.GenderMix, "性别")])
        {
            Strength = SolveStrength.High, MaxSeconds = 1, Seed = 20261126,
            UseGeneticAlgorithm = true, UseParetoPopulation = true, SearchRandomness = 100
        };
        var sw = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        sw.Stop();
        Assert(result.IsSuccess, "GA强力档超时后丢失Hard可行解");
        Assert(sw.ElapsedMilliseconds < 3000, "GA强力档超出时间预算过多：" + sw.ElapsedMilliseconds + "ms");
        Assert(result.GaEvaluations <= 64, "GA强力档评估次数超过上限：" + result.GaEvaluations);
    }

    private static void ParetoParentSelectionTerminates()
    {
        ObjectiveVector best = new();
        best[2].UnmetCount = 1;
        best[2].DeviationSum = 0.4;
        best[2].WorstDeviation = 0.4;
        var population = new ParetoPopulation(4);
        Assert(population.Add([0, 1, 2, 3], best.Clone(), best), "Pareto未接纳全局最佳解");

        ObjectiveVector balancedA = best.Clone();
        balancedA[2].DeviationSum = 0.2;
        balancedA[2].WorstDeviation = 0.3;
        ObjectiveVector balancedB = best.Clone();
        balancedB[2].DeviationSum = 0.3;
        balancedB[2].WorstDeviation = 0.2;
        Assert(population.Add([0, 1, 3, 2], balancedA, best), "Pareto未接纳非支配解A");
        Assert(population.Add([0, 2, 1, 3], balancedB, best), "Pareto未接纳非支配解B");

        bool completed = false;
        Exception failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                (int[] first, int[] second) = population.SelectParents(new Random(20261126), 100);
                completed = first != null && second != null && first.Length == second.Length
                    && first.Where((value, index) => value != second[index]).Any();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        }) { IsBackground = true };
        thread.Start();
        Assert(thread.Join(10000), "Pareto双父代选择发生死循环");
        Assert(failure == null, "Pareto父代选择异常：" + failure?.Message);
        Assert(completed, "Pareto未选出两个不同父代");
    }

    private static void ObjectiveDeviationTolerance()
    {
        ObjectiveVector left = new();
        left[RulePriority.High].UnmetCount = 1;
        left[RulePriority.High].DeviationSum = 0.5;
        left[RulePriority.High].WorstDeviation = 0.5;
        left[RulePriority.Low].DeviationSum = 0.1;
        ObjectiveVector right = left.Clone();
        right[RulePriority.High].DeviationSum = 0.5005;
        right[RulePriority.High].WorstDeviation = 0.5005;
        right[RulePriority.Low].DeviationSum = 0.2;
        Assert(left.CompareTo(right) < 0, "小于0.001的高层偏差波动不应覆盖低层明显改善");

        right = left.Clone();
        right[RulePriority.High].DeviationSum = 0.5011;
        right[RulePriority.High].WorstDeviation = 0.5011;
        right[RulePriority.Low].DeviationSum = 0;
        Assert(left.CompareTo(right) < 0, "达到0.001的高层偏差改善仍应严格优先");

        right = left.Clone();
        right[RulePriority.High].UnmetCount = 2;
        Assert(left.CompareTo(right) < 0, "偏差容差不得放宽未满足规则数");

        right = left.Clone();
        right[RulePriority.High].DeviationSum = 0.5005;
        right[RulePriority.High].WorstDeviation = 0.5005;
        right[RulePriority.Low].DeviationSum = 0.1005;
        Assert(left.CompareTo(right) < 0, "所有层都只有微小恶化时仍应判为更差，避免中性漂移");
    }

    private static void WriteLegacyRuleFile(string path, params string[] rules)
    {
        List<string> lines =
        [
            "CLSSEAT 3",
            "[Class]",
            "Id=legacy-class",
            "Name=旧规则班",
            "[Classroom]",
            "Rows=3",
            "Columns=3",
            "Direction=North",
            "HasDeskmates=True",
            "StudentsPerDesk=2",
            "DeskmateGroups=0,1|2",
            "[Students]",
            "Student=a|甲|Male|160|5.0|||0|80|",
            "Student=b|乙|Female|150|4.8|||0|90|",
            "[Rules]",
            .. rules,
            "[End]"
        ];
        File.WriteAllText(path, string.Join(Environment.NewLine, lines));
    }

    private static void LegacyRawRuleFieldsMigrate()
    {
        string path = TempFile("legacy-raw-fields.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=fixed|Type=FixedPosition|Name=固定|Priority=Hard|Selector=Individual|Students=a|TargetRow=1|TargetCol=2|Params=|Description=",
            "Rule=Id=front|Type=MustBeFrontRow|Name=前排|Selector=Individual|Students=a|Numeric=1|Params=|Description=",
            "Rule=Id=history|Type=SameSeatAsPrev|Name=历史|Selector=Individual|Students=a|HistoryCount=3|HistoryAll=0|Params=|Description=");
        ClassGroup loaded = ClassFileService.Load(path);
        SeatingRule fixedRule = loaded.Rules.Find(rule => rule.Id == "fixed");
        SeatingRule frontRule = loaded.Rules.Find(rule => rule.Id == "front");
        SeatingRule historyRule = loaded.Rules.Find(rule => rule.Id == "history");
        Assert(fixedRule.TargetRow == 1 && fixedRule.TargetColumn == 2, "旧TargetRow/TargetCol未迁移");
        Assert(frontRule.RuleType == RuleType.MustInSeatRange
            && frontRule.Polarity == RulePolarity.Positive
            && frontRule.SeatRange == SeatRangeType.FrontRows
            && frontRule.SeatRangeValue == "1"
            && !frontRule.HasParam(SeatingRule.ParamKeys.N),
            "旧Numeric未迁移并折叠为前1排座位范围规则");
        Assert(historyRule.HistoryCompareCount == 3 && !historyRule.HistoryCompareAll,
            "旧HistoryCount/HistoryAll未迁移");

        string roundTrip = TempFile("legacy-raw-fields-roundtrip.seat");
        ClassFileService.Save(loaded, roundTrip);
        ClassGroup reloaded = ClassFileService.Load(roundTrip);
        SeatingRule reloadedFront = reloaded.Rules.Find(rule => rule.Id == "front");
        Assert(reloaded.Rules.Find(rule => rule.Id == "fixed").TargetRow == 1
            && reloadedFront.RuleType == RuleType.MustInSeatRange
            && reloadedFront.SeatRange == SeatRangeType.FrontRows
            && reloadedFront.SeatRangeValue == "1"
            && !reloadedFront.HasParam(SeatingRule.ParamKeys.N)
            && reloaded.Rules.Find(rule => rule.Id == "history").HistoryCompareCount == 3,
            "旧字段迁移后保存/重载不幂等");
    }

    private static void LegacyDeskmateAliasMigrates()
    {
        string path = TempFile("legacy-deskmate-alias.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=alias-name|Type=LeftRightSameDesk|Name=旧同桌|Selector=Individual|Students=a,b|Params=|Description=",
            "Rule=Id=alias-number|Type=37|Name=旧同桌数值|Selector=Individual|Students=a,b|Params=|Description=");
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Count == 2 && loaded.Rules.TrueForAll(rule => rule.RuleType == RuleType.DeskmatePair
            && !rule.TypeUnknown), "LeftRightSameDesk/37未迁移为DeskmatePair");
        loaded.Classroom.Seats[0, 0].Student = loaded.Students[0];
        loaded.Classroom.Seats[0, 1].Student = loaded.Students[1];
        var engine = new RuleEngine(loaded.Classroom, loaded.Students, loaded.Rules);
        Assert(loaded.Rules.TrueForAll(engine.EvaluateRule), "迁移后的旧同桌规则未按同桌语义评价");
    }

    private static void ConsecutiveMigrationAllowsExplicitThree()
    {
        var rule = new SeatingRule(RuleType.NotBackRowConsecutive, "连续后排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        rule.Parameters.Clear();
        rule.SetParam(SeatingRule.ParamKeys.Count, 2);
        Assert(rule.GetParamInt(SeatingRule.ParamKeys.N, 0) == 2, "旧Count未迁移为N");
        Assert(!rule.HasParam(SeatingRule.ParamKeys.Count), "迁移成功后仍保留旧Count");
        rule.SetParam(SeatingRule.ParamKeys.N, 3);
        Assert(rule.GetParamInt(SeatingRule.ParamKeys.N, 0) == 3, "显式N=3被旧Count覆盖");
    }

    private static void InvalidRulesFailClosed()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        var valid = new SeatingRule(RuleType.MustInSeatRange, "有效子规则")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard,
            SeatRange = SeatRangeType.SingleSeat,
            SeatRangeValue = "1,1"
        };
        var missingRoot = new SeatingRule(RuleType.CompositeAnd, "缺失子规则")
        {
            IsComposite = true,
            ChildRuleIds = [valid.Id, "missing"],
            Priority = RulePriority.Hard
        };
        var unknown = new SeatingRule(RuleType.Custom, "未知子规则")
        {
            TypeUnknown = true,
            Usage = RuleUsage.SubRuleOnly
        };
        var unknownRoot = new SeatingRule(RuleType.CompositeAnd, "未知组合")
        {
            IsComposite = true,
            ChildRuleIds = [valid.Id, unknown.Id],
            Priority = RulePriority.Hard
        };
        var invalidCustom = new SeatingRule(RuleType.Custom, "无效条件")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var ghost = new SeatingRule(RuleType.MustInSeatRange, "悬空学生")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["ghost"],
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var engine = new RuleEngine(room, [a], [valid, missingRoot, unknown, unknownRoot, invalidCustom, ghost]);
        Assert(!engine.EvaluateRule(missingRoot), "Hard AND缺失子规则被静默忽略");
        Assert(!engine.EvaluateRule(unknownRoot), "Hard AND未知子规则被静默忽略");
        Assert(!engine.EvaluateRule(invalidCustom), "无效自定义条件被当作空集合满足");
        Assert(!engine.EvaluateRule(ghost), "悬空学生ID被当作空集合满足");
        Assert(engine.CollectPreflightMessages().Count > 0, "异常规则缺少预检说明");
    }

    private static void InvalidRuleReasonsMatchEngine()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var validChild = new SeatingRule(RuleType.MustInSeatRange, "有效子规则")
        {
            Id = "valid-child",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var disabledChild = new SeatingRule(RuleType.MustInSeatRange, "停用子规则")
        {
            Id = "disabled-child",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            IsEnabled = false,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var emptyGroup = new SeatingRule(RuleType.CompositeAnd, "空规则组")
        {
            Id = "empty-group", IsComposite = true, ChildRuleIds = []
        };
        var missingGroup = new SeatingRule(RuleType.CompositeAnd, "缺失子规则")
        {
            Id = "missing-group", IsComposite = true, ChildRuleIds = ["valid-child", "missing"]
        };
        var disabledGroup = new SeatingRule(RuleType.CompositeAnd, "全部停用")
        {
            Id = "disabled-group", IsComposite = true, ChildRuleIds = ["disabled-child"]
        };
        var pairOne = new SeatingRule(RuleType.SameRowRequired, "单人两人关系")
        {
            Id = "pair-one",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        var missingStudent = new SeatingRule(RuleType.MustInSeatRange, "悬空学生")
        {
            Id = "missing-student",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["ghost"],
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var emptySelection = new SeatingRule(RuleType.MustInSeatRange, "空对象")
        {
            Id = "empty-selection",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [],
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var invalidAll = new SeatingRule(RuleType.MustInSeatRange, "旧名单失效")
        {
            Id = "invalid-all",
            StudentSelector = StudentSelectorType.All,
            StudentIds = ["ghost"],
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var legacyFlag = new SeatingRule(RuleType.MustInSeatRange, "加载清理标记")
        {
            Id = "legacy-flag",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            HasInvalidStudentReferences = true,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var unknown = new SeatingRule(RuleType.Custom, "未知类型") { Id = "unknown", TypeUnknown = true };
        var disabledInvalid = new SeatingRule(RuleType.MustInSeatRange, "停用且无效")
        {
            Id = "disabled-invalid",
            IsEnabled = false,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [],
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var customNote = new SeatingRule(RuleType.Custom, "备注")
        {
            Id = "custom-note",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = ""
        };
        var validRule = new SeatingRule(RuleType.MustInSeatRange, "正常规则")
        {
            Id = "valid-rule",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"],
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1"
        };
        var engine = new RuleEngine(room, [a, b],
        [
            validChild, disabledChild, emptyGroup, missingGroup, disabledGroup, pairOne,
            missingStudent, emptySelection, invalidAll, legacyFlag, unknown, disabledInvalid, customNote, validRule
        ]);

        foreach ((SeatingRule rule, string label) in new[]
        {
            (emptyGroup, "空规则组"), (missingGroup, "缺失子规则组"), (pairOne, "仅 1 名学生的两人关系规则"),
            (missingStudent, "悬空学生规则"), (emptySelection, "空名单个体规则"), (invalidAll, "All 显式名单失效规则"),
            (legacyFlag, "带加载失效标记的规则"), (unknown, "未知类型规则")
        })
        {
            Assert(engine.DescribeInvalidRule(rule) != null, label + "未识别为无效");
        }
        Assert(engine.DescribeInvalidRule(disabledGroup) == null && !engine.IsScoredRule(disabledGroup),
            "子规则全部停用的有效规则组不应标为无效或参与评分");
        Assert(engine.DescribeInvalidRule(customNote) == null && !engine.IsScoredRule(customNote),
            "自定义备注不应标为无效或参与评分");
        Assert(engine.DescribeInvalidRule(validRule) == null,
            "正常规则被误报无效：" + engine.DescribeInvalidRule(validRule));
        // 统计页结果详情/规则满足情况/规则页只把“启用且独立生效”的顶层规则纳入无效/不参与评分清单；
        // DescribeInvalidRule 本身只回答结构是否无效，调用方必须先用 IsStandaloneRule 过滤停用与子规则。
        Assert(engine.DescribeInvalidRule(disabledInvalid) != null && !engine.IsStandaloneRule(disabledInvalid)
            && engine.DescribeInvalidRule(missingStudent) != null && engine.IsStandaloneRule(missingStudent)
            && !engine.IsStandaloneRule(validChild),
            "无效规则统计范围过滤口径不一致（停用/子规则不应进入无效规则清单）");
        foreach (SeatingRule invalid in new[]
        {
            emptyGroup, missingGroup, pairOne, missingStudent, emptySelection, invalidAll, legacyFlag
        })
        {
            Assert(engine.IsScoredRule(invalid) && !engine.EvaluateRule(invalid),
                "无效规则“" + invalid.Name + "”未按引擎失败关闭计为未满足");
        }
        var zeroEngine = new RuleEngine(room, [], [missingStudent]);
        Assert(zeroEngine.DescribeInvalidRule(missingStudent) != null && !zeroEngine.EvaluateRule(missingStudent),
            "零学生班级中指定学生的规则应标为无效并由引擎失败关闭");
    }

    private static void LeaderFalseAndDistanceExplicitIds()
    {
        var room = new Classroom(2, 1);
        var leader = Student("leader", "干部");
        leader.IsLeader = true;
        var member = Student("member", "非干部");
        room.Seats[0, 0].Student = leader;
        room.Seats[1, 0].Student = member;
        var leaderRule = new SeatingRule(RuleType.LeaderPosition, "非干部前排")
        {
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "False",
            Priority = RulePriority.High
        };
        leaderRule.SetParam(SeatingRule.ParamKeys.N, 1);
        leaderRule.SetParam(SeatingRule.ParamKeys.Ratio, 1);
        var engine = new RuleEngine(room, [leader, member], [leaderRule]);
        Assert(!engine.EvaluateRule(leaderRule), "ByLeader=False仍只检查干部");
        (room.Seats[0, 0].Student, room.Seats[1, 0].Student) = (member, leader);
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(leaderRule), "非干部进入前排后仍未满足");

        var distanceRoom = new Classroom(1, 3);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        distanceRoom.Seats[0, 0].Student = a;
        distanceRoom.Seats[0, 1].Student = b;
        distanceRoom.Seats[0, 2].Student = c;
        var distance = new SeatingRule(RuleType.DistanceLessThan, "甲乙近距离")
        {
            StudentSelector = StudentSelectorType.All,
            StudentIds = ["a", "b"],
            PairAllRequired = true
        };
        distance.SetParam(SeatingRule.ParamKeys.Distance, 2);
        var distanceEngine = new RuleEngine(distanceRoom, [a, b, c], [distance]);
        Assert(distanceEngine.EvaluateRule(distance),
            "All+显式名单的距离规则仍计入第三名学生");
        Assert(Math.Abs(distanceEngine.AnalyzeRule(distance).Deviation) < 1e-9,
            "小于N距离规则在满足时仍产生偏差");
    }

    private static void DistanceBoundaryDeviationGradient()
    {
        var room = new Classroom(1, 3);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 2].Student = b;
        var less = new SeatingRule(RuleType.DistanceLessThan, "小于2")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        less.SetParam(SeatingRule.ParamKeys.Distance, 2);
        var engine = new RuleEngine(room, [a, b], [less]);
        RuleAnalysis boundary = engine.AnalyzeRule(less);
        Assert(!boundary.IsSatisfied && boundary.Deviation > 0 && boundary.Deviation < 0.5,
            "严格距离边界相等应产生小正偏差：" + boundary.Deviation);

        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = null;
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(less), "距离小于N在边界内应满足");

        var greater = new SeatingRule(RuleType.DistanceGreaterThan, "大于1")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        greater.SetParam(SeatingRule.ParamKeys.Distance, 1);
        engine = new RuleEngine(room, [a, b], [greater]);
        boundary = engine.AnalyzeRule(greater);
        Assert(!boundary.IsSatisfied && Math.Abs(boundary.Deviation - 0.5) < 1e-9,
            "严格大于边界相等偏差应为1/(2N)：" + boundary.Deviation);

        var atMost = new SeatingRule(RuleType.DistanceAtMost, "至多1")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        atMost.SetParam(SeatingRule.ParamKeys.Distance, 1);
        Assert(new RuleEngine(room, [a, b], [atMost]).EvaluateRule(atMost),
            "包容距离边界相等应满足");
    }

    private static void UnknownRuleTypeRoundTrip()
    {
        string path = TempFile("unknown-rule.seat");
        var cls = new ClassGroup { Name = "未知规则班" };
        cls.Rules.Add(new SeatingRule(RuleType.Custom, "未来规则")
        {
            Id = "future-rule",
            TypeUnknown = true,
            OriginalTypeName = "FutureSeatingRule",
            Description = "保留原始类型"
        });
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Count == 1 && loaded.Rules[0].TypeUnknown
            && loaded.Rules[0].OriginalTypeName == "FutureSeatingRule",
            "未知规则类型未原样往返");
        string text = File.ReadAllText(path);
        Assert(text.Contains("Type=FutureSeatingRule"), "保存时未知类型被回退为Custom");
    }

    private static void GradedRuleTinyDeviationIsUnmet()
    {
        var room = new Classroom(7, 60);
        List<Student> students = [];
        int deskCount = 0;
        for (int row = 0; row < room.Rows && students.Count < 402; row++)
        for (int column = 0; column < room.Columns && students.Count < 402; column += 2)
        {
            bool badDesk = deskCount == 200;
            for (int offset = 0; offset < 2 && students.Count < 402; offset++)
            {
                var student = Student("s" + students.Count, "学生" + students.Count);
                student.Height = badDesk && offset == 1 ? 151 : 100;
                students.Add(student);
                room.Seats[row, column + offset].Student = student;
            }
            deskCount++;
        }
        var rule = new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        rule.SetParam(SeatingRule.ParamKeys.N, 50);
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        var engine = new RuleEngine(room, students, [rule]);
        Assert(!engine.EvaluateRule(rule), "201桌中1桌真实违规被0.0001容差吞掉");
    }

    private static void GradeStratificationIntegerBalance()
    {
        var room = new Classroom(1, 3);
        List<Student> students =
        [
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙")
        ];
        students[0].Grade = 100;
        students[1].Grade = 90;
        students[2].Grade = 80;
        for (int i = 0; i < students.Count; i++) room.Seats[0, i].Student = students[i];
        var rule = new SeatingRule(RuleType.GradeStratification, "整数均衡")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        rule.SetParam(SeatingRule.ParamKeys.Tiers, 2);
        Assert(new RuleEngine(room, students, [rule]).EvaluateRule(rule),
            "3人分2层时2/1的最优整数分布仍被判未满足");

        var imbalance = new Classroom(2, 3);
        for (int i = 0; i < students.Count; i++) imbalance.Seats[0, i].Student = students[i];
        imbalance.Seats[1, 0].Student = Student("d", "丁");
        imbalance.Seats[1, 1].Student = Student("e", "戊");
        List<Student> five = [.. students, imbalance.Seats[1, 0].Student, imbalance.Seats[1, 1].Student];
        five[3].Grade = 70;
        five[4].Grade = 60;
        Assert(!new RuleEngine(imbalance, five, [rule]).EvaluateRule(rule),
            "同一排集中两个成绩层仍被判均衡");

        MethodInfo minimumL1 = typeof(RuleEngine).GetMethod("GetMinimumTierL1",
            BindingFlags.Static | BindingFlags.NonPublic);
        object[] arguments = [new[] { 5, 0, 0 }, 5, 3, 0, 0, 0];
        Assert((int)minimumL1.Invoke(null, arguments) == 6,
            "成绩分层最小L1未正确处理某一层严重超编");
    }

    private static void CompositePenaltyUsesRootPriority()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[1, 0].Student = a;
        var child = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard
        };
        child.SetParam(SeatingRule.ParamKeys.N, 1);
        var root = new SeatingRule(RuleType.CompositeAnd, "低优先级组合")
        {
            IsComposite = true,
            ChildRuleIds = [child.Id],
            Priority = RulePriority.Low
        };
        double penalty = new RuleEngine(room, [a], [child, root]).GetRulePenalty(root);
        Assert(penalty > 0 && penalty < 1000, "组合根罚分被子规则Hard优先级污染：" + penalty);
    }

    private static void CompositeChildMissingFieldStats()
    {
        var room = new Classroom(1, 1);
        var student = Student("a", "甲");
        student.Height = 0;
        room.Seats[0, 0].Student = student;
        var child = new SeatingRule(RuleType.HeightSort, "组合内身高")
        {
            StudentSelector = StudentSelectorType.All,
            Usage = RuleUsage.SubRuleOnly
        };
        var root = new SeatingRule(RuleType.CompositeAnd, "组合")
        {
            IsComposite = true,
            ChildRuleIds = [child.Id]
        };
        var engine = new RuleEngine(room, [student], [child, root]);
        Assert(engine.CollectMissingFieldStats().TryGetValue("身高规则", out int skipped)
            && skipped == 1, "组合子规则缺字段统计被漏掉");
    }

    private static void SemanticSignatureIgnoresNoise()
    {
        var first = new SeatingRule(RuleType.VisionPriority, "视力规则")
        {
            StudentSelector = StudentSelectorType.All,
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "1",
            Description = "说明一"
        };
        var second = new SeatingRule(RuleType.VisionPriority, "视力规则副本")
        {
            StudentSelector = StudentSelectorType.All,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "",
            Description = "说明二"
        };
        second.SetParam(SeatingRule.ParamKeys.Count, 9);
        Assert(first.GetSemanticSignature() == second.GetSemanticSignature(),
            "无关名称/说明/旧字段污染了排序规则语义签名");
        Assert(new RuleEngine(new Classroom(1, 1), [], [first, second]).CollectPreflightMessages()
            .Any(message => message.Contains("判定条件完全相同")),
            "相同语义规则仍未被预检识别");

        var pairAll = new SeatingRule(RuleType.SameRowRequired, "全部同排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"],
            PairAllRequired = true
        };
        var pairAny = new SeatingRule(RuleType.SameRowRequired, "任一同排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b", "a"],
            PairAllRequired = false
        };
        Assert(pairAll.GetSemanticSignature() != pairAny.GetSemanticSignature(),
            "PairAllRequired未进入关系规则语义签名");

        string Sig(StudentSelectorType selector, string value, RuleType type = RuleType.VisionPriority)
        {
            return new SeatingRule(type, "选择器值")
            {
                StudentSelector = selector,
                StudentSelectorValue = value
            }.GetSemanticSignature();
        }
        Assert(Sig(StudentSelectorType.ByGender, "男") == Sig(StudentSelectorType.ByGender, "Male")
            && Sig(StudentSelectorType.ByGender, "女生") == Sig(StudentSelectorType.ByGender, "ｆｅｍａｌｅ")
            && Sig(StudentSelectorType.ByGender, "男") != Sig(StudentSelectorType.ByGender, "女"),
            "性别选择器别名/全角/大小写未按同一语义规范化进签名");
        Assert(Sig(StudentSelectorType.ByGroup, "一组") == Sig(StudentSelectorType.ByGroup, " 一组　")
            && Sig(StudentSelectorType.ByGroup, "一组") != Sig(StudentSelectorType.ByGroup, "二组"),
            "小组选择器空白/全角未规范化进签名");
        Assert(Sig(StudentSelectorType.ByLeader, "是") == Sig(StudentSelectorType.ByLeader, "True")
            && Sig(StudentSelectorType.ByLeader, "非班干部") == Sig(StudentSelectorType.ByLeader, "false"),
            "班干部选择器别名未规范化进签名");
        Assert(Sig(StudentSelectorType.ByGradeRange, "９０～８０") == Sig(StudentSelectorType.ByGradeRange, "80-90")
            && Sig(StudentSelectorType.ByHeightRange, " １７５ — １５０ ") == Sig(StudentSelectorType.ByHeightRange, "150-175")
            && Sig(StudentSelectorType.ByGradeRange, "80-90") != Sig(StudentSelectorType.ByGradeRange, "80"),
            "成绩/身高范围选择器全角/倒序/单值未规范化进签名");
        Assert(Sig(StudentSelectorType.ByVisionRange, "４．６～４．９") == Sig(StudentSelectorType.ByVisionRange, "4.9-4.6"),
            "视力范围选择器全角/倒序未规范化进签名");
        Assert(Sig(StudentSelectorType.ByArea, "第 3 - 1 排") == Sig(StudentSelectorType.ByArea, "第1-3排")
            && Sig(StudentSelectorType.ByArea, "前 ２ 排") == Sig(StudentSelectorType.ByArea, "前2排")
            && Sig(StudentSelectorType.ByArea, "前2排") != Sig(StudentSelectorType.ByArea, "后2排"),
            "区域选择器全角/空白/倒序未规范化进签名");
        Assert(Sig(StudentSelectorType.All, "遗留忽略值") == Sig(StudentSelectorType.All, ""),
            "不读取取值的选择器签名仍受无关文本影响");

        string RangeSig(SeatRangeType range, string value)
        {
            return new SeatingRule(RuleType.MustInSeatRange, "座位范围")
            {
                StudentSelector = StudentSelectorType.All,
                SeatRange = range,
                SeatRangeValue = value
            }.GetSemanticSignature();
        }
        Assert(RangeSig(SeatRangeType.FrontRows, "２") == RangeSig(SeatRangeType.FrontRows, " 2 ")
            && RangeSig(SeatRangeType.FrontRows, "2") != RangeSig(SeatRangeType.FrontRows, "3"),
            "前N排全角/空白未规范化进签名");
        Assert(RangeSig(SeatRangeType.RowList, "3, 1,３") == RangeSig(SeatRangeType.RowList, "1,3")
            && RangeSig(SeatRangeType.ColumnList, "４，２") == RangeSig(SeatRangeType.ColumnList, "2,4"),
            "多排/多列列表顺序/重复/全角未规范化进签名");
        Assert(RangeSig(SeatRangeType.RowList, "3, x, 0, 3") == RangeSig(SeatRangeType.RowList, "3")
            && RangeSig(SeatRangeType.ColumnList, "2, 0, 2") == RangeSig(SeatRangeType.ColumnList, "2"),
            "多排/多列列表中的非法项未按实际匹配口径忽略");
        Assert(RangeSig(SeatRangeType.RowList, "ｘ, y") == RangeSig(SeatRangeType.RowList, "x,y")
            && RangeSig(SeatRangeType.RowList, "x,y") != RangeSig(SeatRangeType.RowList, "1")
            && RangeSig(SeatRangeType.SingleSeat, "１,２,３") == RangeSig(SeatRangeType.SingleSeat, "1,2,3")
            && RangeSig(SeatRangeType.SingleSeat, "1,2,3") != RangeSig(SeatRangeType.SingleSeat, "1,2"),
            "座位范围解析失败回退路径未保持全角/空白规范化或误并入合法值");
        Assert(RangeSig(SeatRangeType.SingleSeat, "２ ， ３") == RangeSig(SeatRangeType.SingleSeat, "2,3"),
            "单个座位全角/空白未规范化进签名");
        Assert(RangeSig(SeatRangeType.AreaRange, "３，４－１，２") == RangeSig(SeatRangeType.AreaRange, "1,2-3,4")
            && RangeSig(SeatRangeType.AreaRange, "1,4-3,2") == RangeSig(SeatRangeType.AreaRange, "1,2-3,4"),
            "矩形区域全角/行列倒序未规范化进签名");
        Assert(RangeSig(SeatRangeType.OddRows, "任意文本") == RangeSig(SeatRangeType.OddRows, ""),
            "奇偶范围忽略取值但签名仍受文本影响");
    }

    /// <summary>
    /// 自定义条件按解析后的属性别名、空白、且/或结构与数值/性别/班干部字面量规范化进语义签名；
    /// 正则大小写保持敏感，停用或仅作为子规则的规则不触发重复判定。
    /// </summary>
    private static void CustomConditionSignatureNormalizes()
    {
        SeatingRule Make(string condition, bool enabled = true, RuleUsage usage = RuleUsage.Standalone)
        {
            return new SeatingRule(RuleType.Custom, "自定义条件")
            {
                StudentSelector = StudentSelectorType.ByCustom,
                StudentSelectorValue = condition,
                SeatRange = SeatRangeType.FrontRows,
                SeatRangeValue = "2",
                IsEnabled = enabled,
                Usage = usage
            };
        }

        SeatingRule spaced = Make("Grade >= 80 && Group ~ ^第[一二三]组$");
        SeatingRule compact = Make(" 成绩>=80;组别~^第[一二三]组$ ");
        Assert(spaced.GetSemanticSignature() == compact.GetSemanticSignature(),
            "自定义条件的空白/属性别名/且连接符未规范化进语义签名");
        Assert(Make("Grade >= 80").GetSemanticSignature() == Make("Grade>=80.0").GetSemanticSignature(),
            "自定义条件数值字面量形式未规范化进语义签名");
        Assert(Make("Gender = 男").GetSemanticSignature() == Make("性别=Male").GetSemanticSignature(),
            "自定义条件性别别名未规范化进语义签名");
        Assert(Make("IsLeader = 是").GetSemanticSignature() == Make("班干部=true").GetSemanticSignature(),
            "自定义条件班干部布尔别名未规范化进语义签名");
        Assert(Make("Group ~ ^A$").GetSemanticSignature() != Make("Group ~ ^a$").GetSemanticSignature(),
            "自定义条件正则取值区分大小写，不应被合并");
        Assert(Make("IsLeader > 是").GetSemanticSignature() != Make("IsLeader > true").GetSemanticSignature(),
            "字符串比较操作不应套用布尔字面量别名");
        Assert(Make("Grade>=80;Grade>=80").GetSemanticSignature() == Make("Grade>=80").GetSemanticSignature(),
            "自定义条件重复且项应规范化进语义签名");
        Assert(Make("Grade>=80 || Name=乙").GetSemanticSignature()
            == Make("Name=乙 || Grade>=80").GetSemanticSignature(),
            "自定义条件或项顺序不应改变语义签名");
        Assert(Make("Name ~ (").GetSemanticSignature() == Make(" Name ~ ( ").GetSemanticSignature()
            && Make("Name ~ (").GetSemanticSignature() != Make("Grade >= 80").GetSemanticSignature(),
            "无效自定义条件签名应稳定且不与合法条件混淆");

        var room = new Classroom(1, 2);
        var a = Student("a", "甲");
        a.Grade = 90;
        a.Group = "第一组";
        var b = Student("b", "乙");
        b.Grade = 70;
        b.Group = "第二组";
        List<Student> students = [a, b];
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;

        List<string> duplicateMessages = new RuleEngine(room, students,
            [Make("Grade >= 80 && Group ~ ^第[一二三]组$"), Make("成绩>=80;组别~^第[一二三]组$")])
            .CollectPreflightMessages();
        Assert(duplicateMessages.Any(message => message.Contains("判定条件完全相同")),
            "预检未识别语义相同的自定义条件规则：" + string.Join(" | ", duplicateMessages));

        SeatingRule disabled = Make("成绩>=80;组别~^第[一二三]组$", enabled: false);
        List<string> disabledMessages = new RuleEngine(room, students, [spaced, disabled])
            .CollectPreflightMessages();
        Assert(!disabledMessages.Any(message => message.Contains("判定条件完全相同")),
            "停用规则不应触发重复规则预检：" + string.Join(" | ", disabledMessages));

        SeatingRule child = Make("成绩>=80;组别~^第[一二三]组$", usage: RuleUsage.SubRuleOnly);
        child.Id = "custom-child";
        var group = new SeatingRule(RuleType.CompositeAnd, "规则组")
        {
            Id = "custom-group",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [child.Id]
        };
        List<string> childMessages = new RuleEngine(room, students, [spaced, child, group])
            .CollectPreflightMessages();
        Assert(!childMessages.Any(message => message.Contains("判定条件完全相同")),
            "仅作为子规则的自定义条件不应被当作顶层重复规则：" + string.Join(" | ", childMessages));

        var cls = new ClassGroup { Name = "条件重复" };
        cls.Classroom = room;
        cls.Students.AddRange(students);
        cls.Rules.Add(Make("Grade >= 80 && Group ~ ^第[一二三]组$"));
        cls.Rules.Add(Make("成绩>=80;组别~^第[一二三]组$"));
        List<string> diagnosis = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = true }, cls, false);
        Assert(diagnosis.Any(message => message.Contains("判定条件完全相同")),
            "诊断未识别语义相同的自定义条件规则：" + string.Join(" | ", diagnosis));
    }

    private static void NonFiniteRuleParametersFallBack()
    {
        var rule = new SeatingRule(RuleType.GenderMix, "非有限参数");
        rule.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
        bool rejected = false;
        try { rule.SetParam(SeatingRule.ParamKeys.Ratio, double.NaN); }
        catch (ArgumentException) { rejected = true; }
        Assert(rejected && Math.Abs(rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.25) - 0.5) < 1e-9,
            "NaN未被拒绝或覆盖了已有有限参数");
        rule.Parameters[SeatingRule.ParamKeys.Ratio] = "NaN";
        Assert(Math.Abs(rule.GetParamDouble(SeatingRule.ParamKeys.Ratio, 0.5) - 0.5) < 1e-9,
            "文本NaN参数未回退");
        var height = new SeatingRule(RuleType.HeightSort, "无限最小差");
        rejected = false;
        try { height.SetParam(SeatingRule.ParamKeys.MinGap, double.PositiveInfinity); }
        catch (ArgumentException) { rejected = true; }
        Assert(rejected && Math.Abs(height.GetParamDouble(SeatingRule.ParamKeys.MinGap, 3) - 3) < 1e-9,
            "Infinity未被拒绝或未回退到默认值");

        var room = new Classroom(1, 2);
        var invalidVision = Student("invalid", "无效视力");
        invalidVision.Vision = double.PositiveInfinity;
        var validVision = Student("valid", "有效视力");
        validVision.Vision = 5.0;
        room.Seats[0, 0].Student = invalidVision;
        room.Seats[0, 1].Student = validVision;
        var sort = new SeatingRule(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All };
        Assert(new RuleEngine(room, [invalidVision, validVision], [sort]).EvaluateRule(sort),
            "Infinity视力未作为无效字段跳过");
    }

    private static void LayoutMetadataInvalidatesCache()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[1, 0].Student = a;
        var back = new SeatingRule(RuleType.MustBeBackRow, "后排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        back.SetParam(SeatingRule.ParamKeys.N, 1);
        var engine = new RuleEngine(room, [a], [back]);
        Assert(engine.EvaluateRule(back), "2排时第2排应满足后排");

        Seat preserved = room.Seats[1, 0];
        room.Rows = 3;
        room.Seats = new Seat[3, 1];
        for (int row = 0; row < room.Rows; row++) room.Seats[row, 0] = new Seat(row, 0, true);
        room.Seats[1, 0] = preserved;
        engine.NotifySeatChange(preserved);
        Assert(!engine.EvaluateRule(back), "教室扩容后缓存仍把第2排当作最后一排");

        var deskRoom = new Classroom(1, 4);
        var male1 = Student("m1", "男1"); male1.Gender = Gender.Male;
        var male2 = Student("m2", "男2"); male2.Gender = Gender.Male;
        var female1 = Student("f1", "女1"); female1.Gender = Gender.Female;
        var female2 = Student("f2", "女2"); female2.Gender = Gender.Female;
        List<Student> deskStudents = [male1, male2, female1, female2];
        for (int i = 0; i < deskStudents.Count; i++) deskRoom.Seats[0, i].Student = deskStudents[i];
        var mix = new SeatingRule(RuleType.GenderMix, "男女同桌") { StudentSelector = StudentSelectorType.All };
        mix.SetParam(SeatingRule.ParamKeys.Ratio, 1);
        var deskEngine = new RuleEngine(deskRoom, deskStudents, [mix]);
        Assert(!deskEngine.EvaluateRule(mix), "初始两桌同性应不满足");
        deskRoom.ToggleDeskmateAdjacent(1);
        deskEngine.NotifySeatChange(deskRoom.Seats[0, 1]);
        Assert(deskEngine.EvaluateRule(mix), "同桌分组变化未使性别规则缓存失效");

        deskRoom.DeskmateGroups = [[0, 1], [2, 3]];
        Assert(!deskEngine.EvaluateRule(mix), "恢复初始同性分组后应不满足");
        deskRoom.DeskmateGroups = [[0, 2], [1, 3]];
        Assert(deskEngine.EvaluateRule(mix), "同数量但成员变化的同桌分组未使缓存失效");

        deskRoom.DeskmateGroups = [[0, 1], [2, 3]];
        Assert(!deskEngine.EvaluateRule(mix), "原地变更测试初始布局应不满足");
        deskRoom.DeskmateGroups[0] = [0, 2];
        deskRoom.DeskmateGroups[1] = [1, 3];
        deskRoom.NotifyDeskmateGroupsChanged();
        Assert(deskEngine.EvaluateRule(mix), "同桌分组原地变更通知未使缓存失效");
    }

    private static void OffenderSeatsCoverCompositeAndHistory()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[1, 0].Student = a;
        var history = new SeatingSnapshot { Rows = 2, Columns = 1 };
        history.Assignments.Add(Pair("a", 1, 0));
        var consecutive = new SeatingRule(RuleType.NotBackRowConsecutive, "连续后排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard
        };
        consecutive.SetParam(SeatingRule.ParamKeys.N, 1);
        var root = new SeatingRule(RuleType.CompositeAnd, "连续后排组合")
        {
            IsComposite = true,
            ChildRuleIds = [consecutive.Id],
            Priority = RulePriority.Hard
        };
        var engine = new RuleEngine(room, [a], [consecutive, root]);
        engine.SetHistorySnapshots([history]);
        Assert(!engine.EvaluateRule(root), "连续两轮后排应违规");
        HashSet<int> seats = engine.CollectOffenderSeatKeys(root.Id);
        Assert(seats.Contains(SeatKey(room.Seats[1, 0])), "组合历史规则未汇总违规座位");
    }

    private static void ZeroRandomnessTargetExcludesSource()
    {
        var room = new Classroom(2, 2);
        List<Student> students = [Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")];
        for (int i = 0; i < students.Count; i++) room.Seats[i / 2, i % 2].Student = students[i];
        var solver = new SeatingSolver(room, students, []) { Seed = 7, SearchRandomness = 0 };
        List<Seat> movable = (List<Seat>)InvokeSolver(solver, "CollectMovableSeats");
        List<Seat> active = room.GetActiveSeats();
        Seat source = movable[0];
        Seat target = (Seat)InvokeSolver(solver, "SelectRuleAwareTarget", source, movable, active, null);
        Assert(target != null && target != source, "随机度0仍把源座位作为交换目标");
    }

    private static void ByAreaHardRuleIsDynamic()
    {
        var room = new Classroom(3, 1);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = a;
        room.Seats[2, 0].Student = b;
        var rule = new SeatingRule(RuleType.MustInSeatRange, "前两排学生坐第一排")
        {
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前2排",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var solver = new SeatingSolver(room, [a, b], [rule])
        {
            Strength = SolveStrength.Low,
            MaxSeconds = 1,
            Seed = 20261126
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "动态ByArea硬规则被静态允许域误判为无解");
        Assert(new RuleEngine(room, [a, b], [rule]).EvaluateRule(rule), "最终布局未满足动态ByArea规则");

        // 排座前两名学生都在“前2排”内时，不能用旧布局算出“2 人抢 1 个前排座位”的虚假容量冲突。
        var crowded = new Classroom(3, 1);
        var ca = Student("ca", "甲");
        var cb = Student("cb", "乙");
        crowded.Seats[0, 0].Student = ca;
        crowded.Seats[1, 0].Student = cb;
        var crowdedRule = new SeatingRule(RuleType.MustInSeatRange, "前两排学生坐第一排")
        {
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前2排",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        List<string> crowdedPreflight = new RuleEngine(crowded, [ca, cb], [crowdedRule]).CollectPreflightMessages();
        Assert(!crowdedPreflight.Any(message => message.Contains("无法同时满足") || message.Contains("有效座位只有")),
            "动态ByArea区域规则按排座前旧布局误报容量冲突：" + string.Join(" | ", crowdedPreflight));
        SeatingResult crowdedResult = new SeatingSolver(crowded, [ca, cb], [crowdedRule])
        {
            Strength = SolveStrength.Low,
            MaxSeconds = 1,
            Seed = 20261217
        }.Solve();
        Assert(crowdedResult.IsSuccess, "动态ByArea区域硬规则应可调整座位后满足：" + crowdedResult.Message);
        Assert(!crowdedResult.PreflightMessages.Any(message =>
                message.Contains("无法同时满足") || message.Contains("有效座位只有")),
            "动态ByArea结果预检仍含虚假容量冲突：" + string.Join(" | ", crowdedResult.PreflightMessages));

        // 按区域跳过字段统计必须按最终布局计算，不能沿用排座前旧座位上的匹配对象。
        var skipRoom = new Classroom(2, 1);
        var sx = Student("sx", "丙"); sx.Vision = 4.8;
        var sy = Student("sy", "丁"); // 缺视力
        skipRoom.Seats[0, 0].Student = sx;
        skipRoom.Seats[1, 0].Student = sy;
        var areaVision = new SeatingRule(RuleType.VisionPriority, "区域视力排序")
        {
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前1排",
            Priority = RulePriority.Medium
        };
        var fixedSy = new SeatingRule(RuleType.FixedPosition, "固定丁")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["sy"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        SeatingResult skipResult = new SeatingSolver(skipRoom, [sx, sy], [areaVision, fixedSy])
        {
            Strength = SolveStrength.Low,
            MaxSeconds = 1,
            Seed = 20261217
        }.Solve();
        Assert(skipResult.IsSuccess, "按区域字段跳过测试用例应排座成功：" + skipResult.Message);
        Assert(skipResult.SkipStats.TryGetValue("视力排序", out int skippedVision) && skippedVision == 1,
            "按区域字段跳过统计未按最终布局计算：" + string.Join(",",
                skipResult.SkipStats.Select(kv => kv.Key + "=" + kv.Value)));
    }

    private static void AllRuleTypesIncrementalMatch()
    {
        var room = new Classroom(3, 6);
        List<Student> students =
        [
            Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")
        ];
        for (int i = 0; i < students.Count; i++)
        {
            students[i].Vision = 4.2 + i * 0.2;
            students[i].Height = 150 + i * 7;
            students[i].Grade = 70 + i * 5;
            students[i].Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            students[i].Group = "组" + i % 2;
            students[i].IsLeader = i == 0;
            room.Seats[i / 2, (i % 2) * 2].Student = students[i];
        }
        List<SeatingSnapshot> history = [SeatingSnapshot.FromClassroom(room, "历史", SnapshotType.Manual)];
        List<string> ids = students.Select(student => student.Id).ToList();
        foreach (RuleType type in Enum.GetValues(typeof(RuleType)))
        {
            var rule = new SeatingRule(type, type.ToString())
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [.. ids],
                TargetRow = 0,
                TargetColumn = 0,
                SeatRangeValue = "1"
            };
            RuleDefaults.Apply(rule);
            List<SeatingRule> rules = [rule];
            var engine = new RuleEngine(room, students, rules) { VerifyIncremental = true };
            engine.SetHistorySnapshots(history);
            AssertObjectiveMatchesFull(engine, room, students, rules, history, type + "首次");
            HashSet<int> detailedKeys = engine.CollectViolationsDetailed()
                .Where(violation => violation.RuleId == rule.Id)
                .SelectMany(violation => violation.Seats)
                .Select(seat => seat.Row * 1000 + seat.Column).ToHashSet();
            HashSet<int> lightweightKeys = engine.CollectOffenderSeatKeys(rule.Id);
            Assert(detailedKeys.SetEquals(lightweightKeys),
                type + "轻量违规座位与详细诊断不一致");
            (room.Seats[0, 0].Student, room.Seats[0, 2].Student) = (room.Seats[0, 2].Student, room.Seats[0, 0].Student);
            engine.NotifySeatChange(room.Seats[0, 0], room.Seats[0, 2]);
            AssertObjectiveMatchesFull(engine, room, students, rules, history, type + "交换");
            (room.Seats[0, 0].Student, room.Seats[0, 2].Student) = (room.Seats[0, 2].Student, room.Seats[0, 0].Student);
            engine.NotifySeatChange(room.Seats[0, 0], room.Seats[0, 2]);
        }
    }

    private static void PublicSolveInvariantMatrix()
    {
        (SolveStrength Strength, bool Ga, bool Pareto)[] configurations =
        [
            (SolveStrength.Low, false, false),
            (SolveStrength.Balanced, false, false),
            (SolveStrength.High, false, false),
            (SolveStrength.High, true, true)
        ];
        foreach ((SolveStrength strength, bool ga, bool pareto) in configurations)
        {
            var room = new Classroom(3, 3);
            List<Student> students = [];
            for (int i = 0; i < 6; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = 4.1 + i * 0.15;
                student.Height = 150 + i * 5;
                student.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
                students.Add(student);
            }
            var front = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["s0"],
                Priority = RulePriority.Hard
            };
            front.SetParam(SeatingRule.ParamKeys.N, 1);
            List<SeatingRule> rules =
            [
                front,
                new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium },
                new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
            ];
            var solver = new SeatingSolver(room, students, rules)
            {
                Strength = strength,
                MaxSeconds = 1,
                Seed = 20261126,
                UseGeneticAlgorithm = ga,
                UseParetoPopulation = pareto
            };
            SeatingResult result = solver.Solve();
            List<string> seatedIds = room.GetActiveSeats().Where(seat => seat.Student != null)
                .Select(seat => seat.Student.Id).ToList();
            Assert(result.IsSuccess && seatedIds.Count == students.Count
                && seatedIds.Distinct().Count() == students.Count
                && seatedIds.All(id => students.Any(student => student.Id == id)),
                "公开Solve未形成有效座位上的完整排列");
            var engine = new RuleEngine(room, students, rules);
            Assert(engine.EvaluateAllRules(out int hardSat, out int hardTotal, out int softSat, out int softTotal, out _) >= 0,
                "独立全量评价失败");
            Assert(result.HardConstraintsSatisfied == hardSat && result.HardConstraintsTotal == hardTotal
                && result.SoftConstraintsSatisfied == softSat && result.SoftConstraintsTotal == softTotal,
                "结果Hard/Soft统计与独立全量评价不一致");
            Assert(result.BestObjective.CompareTo(result.InitialObjective) <= 0,
                "最终目标劣于初始可行目标");
            Assert(engine.EvaluateObjective().CompareTo(result.BestObjective) == 0,
                "最终布局目标与BestObjective不一致");
        }
    }

    private static void SmallInstanceMatchesExhaustiveOptimum()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲"); a.Vision = 4.0; a.Height = 180;
        var b = Student("b", "乙"); b.Vision = 5.0; b.Height = 150;
        var c = Student("c", "丙"); c.Vision = 4.5; c.Height = 160;
        var d = Student("d", "丁"); d.Vision = 5.2; d.Height = 170;
        List<Student> students = [a, b, c, d];
        var frontA = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Medium
        };
        frontA.SetParam(SeatingRule.ParamKeys.N, 1);
        List<SeatingRule> rules =
        [
            new(RuleType.VisionPriority, "视力") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.High },
            frontA,
            new(RuleType.HeightSort, "身高") { StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low }
        ];
        List<Seat> seats = room.GetActiveSeats();
        List<Student[]> permutations = [];
        void Permute(List<Student> remaining, List<Student> current)
        {
            if (remaining.Count == 0)
            {
                permutations.Add(current.ToArray());
                return;
            }
            for (int i = 0; i < remaining.Count; i++)
            {
                Student selected = remaining[i];
                remaining.RemoveAt(i);
                current.Add(selected);
                Permute(remaining, current);
                current.RemoveAt(current.Count - 1);
                remaining.Insert(i, selected);
            }
        }
        Permute(students, []);
        ObjectiveVector best = null;
        foreach (Student[] permutation in permutations)
        {
            room.ClearAllAssignments();
            for (int i = 0; i < seats.Count; i++) seats[i].Student = permutation[i];
            ObjectiveVector objective = new RuleEngine(room, students, rules).EvaluateObjective();
            if (best == null || objective.CompareTo(best) < 0) best = objective;
        }

        room.ClearAllAssignments();
        var solver = new SeatingSolver(room, students, rules)
        {
            Strength = SolveStrength.High,
            MaxSeconds = 0,
            Seed = 20261126
        };
        SeatingResult result = solver.Solve();
        Assert(result.BestObjective.CompareTo(best) == 0,
            "小实例求解结果未达到穷举最优：" + result.BestObjective + " / " + best);
    }

    private static void VisionLegacyBoundaryTwoPointZero()
    {
        Assert(VisionHelper.TryParse("2.0", out double value) && Math.Abs(value - 5.3) < 0.001,
            "旧写法 2.0 应换算并舍入为标准对数视力 5.3，实际：" + value);
        Assert(Math.Abs(VisionHelper.Parse(2.0) - 5.3) < 0.001, "Parse 与 TryParse 对 2.0 口径不一致");
        Assert(!VisionHelper.TryParse("2.9", out _), "超出换算范围的 2.9 不应视为有效");
        Assert(!VisionHelper.TryParse("5.31", out _), "超出 5.3 的数值不应被舍入放行");
    }

    private static void CrossClassClipboardSuffixAndSparseMask()
    {
        var full = new Student("张三")
        {
            Id = "s1", StudentNumber = "001", Gender = Gender.Male, Height = 171,
            Vision = 4.8, Group = "第一组", IsLeader = true, Grade = 96, Notes = "备注"
        };
        full.CustomProperties["特长"] = "合唱";
        var sparse = new Student("李四") { Id = "s2" };
        string json = CrossClassClipboard.BuildJson(null, [full, sparse]);
        RuleTransferPackage withSuffix = CrossClassClipboard.Read(json + "\n以上是导出说明 {不含JSON}");
        Assert(withSuffix != null && withSuffix.Students.Count == 2, "JSON 尾部附带说明时未能解析");
        List<StudentImportRow> rows = CrossClassClipboard.ImportStudents(withSuffix.Students);
        Assert(rows[0].Provided == StudentImportFields.All, "完整学生掩码不应缺少字段");
        StudentImportFields sparseMask = rows[1].Provided;
        Assert(sparseMask.HasFlag(StudentImportFields.Name)
            && !sparseMask.HasFlag(StudentImportFields.Height)
            && !sparseMask.HasFlag(StudentImportFields.Vision)
            && !sparseMask.HasFlag(StudentImportFields.Grade)
            && !sparseMask.HasFlag(StudentImportFields.Group)
            && !sparseMask.HasFlag(StudentImportFields.Notes)
            && !sparseMask.HasFlag(StudentImportFields.Gender)
            && !sparseMask.HasFlag(StudentImportFields.IsLeader)
            && !sparseMask.HasFlag(StudentImportFields.CustomProperties)
            && !sparseMask.HasFlag(StudentImportFields.StudentNumber),
            "未填写字段不应进入覆盖掩码，否则会清空目标班学生信息：" + sparseMask);

        // 稀疏学生覆盖同名学生时，不应把目标班原有的班干部标记清掉。
        var target = new Student("李四") { Id = "keep", IsLeader = true };
        target.CustomProperties["保留项"] = "原值";
        List<Student> existing = [target];
        StudentImportPlan overwrite = StudentImportPlanner.Build([rows[1]], existing,
            ImportConflictStrategy.Overwrite);
        StudentImportPlanner.Apply(overwrite, existing);
        Assert(existing.Count == 1 && ReferenceEquals(existing[0], target),
            "稀疏跨班学生覆盖改动了学生集合");
        Assert(target.IsLeader && target.CustomProperties["保留项"] == "原值",
            "稀疏跨班学生覆盖误清空了目标班班干部标记或自定义属性");

        string v2 = json.Replace("\"Version\":1", "\"Version\":2");
        Assert(v2 != json && CrossClassClipboard.Read(v2) == null, "未知载荷版本应被拒绝");
    }

    private static void CsvUnspecifiedGenderAndApostropheRoundTrip()
    {
        string csv = "姓名,性别,备注\r\n张三,未填,'说明\r\n李四,未填写,''=重点\r\n\"王五\",女,''- 提醒\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 3, "CSV 行数错误：" + rows.Count);
        Assert(rows[0].Student.Gender == Gender.Unspecified
            && !rows[0].Warnings.Any(w => w.Contains("性别")),
            "导出文件中的“未填”性别不应产生警告");
        Assert(rows[0].Student.Notes == "'说明", "原有单引号开头的普通备注被改写：" + rows[0].Student.Notes);
        Assert(rows[1].Student.Notes == "'=重点", "原值以单引号+公式字符开头时往返丢失引号：" + rows[1].Student.Notes);
        Assert(rows[2].Student.Notes == "'- 提醒" && rows[2].Student.Gender == Gender.Female,
            "带引号包裹的单引号公式样式备注往返错误：" + rows[2].Student.Notes);
    }

    private static void TsvMultilineQuotedCommaDetectSeparator()
    {
        string tsv = "姓名\t备注\r\n张三\t\"第一行\r\n, a,b\r\n第二行\"\r\n李四\t普通\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(tsv);
        Assert(rows.Count == 2, "TSV 被误判为逗号分隔，记录数：" + rows.Count);
        Assert(rows[0].Student.Name == "张三"
            && rows[0].Student.Notes.Contains("第一行") && rows[0].Student.Notes.Contains(", a,b"),
            "引号内多行逗号内容解析错误：" + (rows[0].Student == null ? "" : rows[0].Student.Notes));
        Assert(rows[1].Student.Name == "李四" && rows[1].Student.Notes == "普通",
            "第二条 TSV 记录解析错误");

        string leadingEmpty = "序号\t姓名\t性别\t备注\r\n"
            + "\t张三\t男\t第一组\r\n"
            + "\t\t\t\r\n"
            + "\t李四\t女\t第二组\r\n";
        List<StudentImportRow> tsvRows = StudentImportParser.ParseText(leadingEmpty);
        Assert(tsvRows.Count == 2, "TSV 首列为空或空行处理错误，记录数：" + tsvRows.Count);
        Assert(tsvRows[0].Error == null && tsvRows[0].Student.Name == "张三"
            && tsvRows[0].Student.Gender == Gender.Male && tsvRows[0].Student.Notes == "第一组",
            "TSV 行首空列被裁剪导致姓名/性别列左移：" + (tsvRows[0].Student == null ? "" : tsvRows[0].Student.Name));
        Assert(tsvRows[1].Error == null && tsvRows[1].Student.Name == "李四"
            && tsvRows[1].Student.Gender == Gender.Female, "TSV 空行后的记录解析错位");
    }

    private static void FairnessDeskmateChangedWhileUnchanged()
    {
        var room = new Classroom(1, 4) { DeskmateGroups = [[0, 1], [2, 3]] };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        var d = Student("d", "丁");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = c;
        room.Seats[0, 2].Student = b;
        room.Seats[0, 3].Student = d;
        var snap = new SeatingSnapshot { Rows = 1, Columns = 4, HasDeskmates = true, DeskmateGroups = [[0, 1], [2, 3]] };
        snap.Assignments.Add(Pair("a", 0, 0));
        snap.Assignments.Add(Pair("b", 0, 1));
        snap.Assignments.Add(Pair("c", 0, 2));
        snap.Assignments.Add(Pair("d", 0, 3));
        SnapshotDiff diff = FairnessAnalyzer.Diff(room, [a, b, c, d], snap);
        Assert(diff.Unchanged == 2 && diff.Moved == 2, "未移动/移动人数统计错误");
        Assert(diff.DeskmateChanged == 4, "位置未变但同桌被换掉的学生未计入换同桌，实际：" + diff.DeskmateChanged);
    }

    private static void LibrarySearchMatchesBeyondScanLimit()
    {
        string dir = Path.Combine(TempRoot, "library-search-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        DateTime baseTime = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 0; i < 301; i++)
        {
            string path = Path.Combine(dir, "c" + i.ToString("000") + ".seat");
            var cls = new ClassGroup { Name = i == 300 ? "目标班级" : "普通班级" + i };
            ClassFileService.Save(cls, path);
            // 目标文件最旧，按修改时间排序会落在第 301 位（超出旧扫描上限）。
            File.SetLastWriteTimeUtc(path, i == 300 ? baseTime : baseTime.AddMinutes(i + 1));
        }
        List<LibraryItem> found = ClassLibraryService.ScanFolder(dir, null, "目标班级", "测试");
        Assert(found.Count == 1 && found[0].ClassName == "目标班级",
            "按名称搜索时目标文件排在第 301 位被漏掉，命中数：" + found.Count);
        List<string> searchNotices = [];
        List<string> searchWarnings = [];
        ClassLibraryService.ScanFolder(dir, null, "目标班级", "测试", default, searchWarnings, searchNotices);
        Assert(searchNotices.Count == 0,
            "命中数未达上限时不应报截断提示，实际：" + searchNotices.Count);

        // UI 同款构建路径：BuildItems 必须把搜索词传入目录扫描，才能命中超出旧 300 上限的最旧文件。
        List<LibraryItem> builtFound = ClassLibraryService.BuildItems(null, null, [dir], "目标班级");
        Assert(builtFound.Count == 1 && builtFound[0].ClassName == "目标班级"
            && builtFound[0].ListedFromDirectory,
            "班级库 UI 构建路径按名称搜索未命中第 301 个旧文件，命中数：" + builtFound.Count);

        // 空搜索仍限制为每个目录最多 300 条，按修改时间倒序，不包含更旧的目标文件。
        List<string> allNotices = [];
        List<LibraryItem> builtAll = ClassLibraryService.BuildItems(null, null, [dir], "",
            default, null, allNotices);
        Assert(builtAll.Count == 300, "空搜索应限制为 300 条，实际：" + builtAll.Count);
        Assert(!builtAll.Any(item => item.ClassName == "目标班级"),
            "空搜索不应越过 300 条上限加载最旧文件");
        for (int i = 1; i < builtAll.Count; i++)
            Assert(builtAll[i - 1].Modified >= builtAll[i].Modified,
                "空搜索扫描结果未按修改时间倒序：第 " + (i - 1) + " 与 " + i + " 项");
        // 静默截断会让“共 N 个”看起来像全部，必须给出可显示的截断提示。
        Assert(allNotices.Count == 1 && allNotices[0].Contains("300"),
            "超出单目录上限未报截断提示，实际：" + allNotices.Count);
    }

    private static void LibrarySearchFiltersFavoritesAndRecents()
    {
        string dir = Path.Combine(TempRoot, "library-filter-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string favMatch = Path.Combine(dir, "fav-match.seat");
        string favOther = Path.Combine(dir, "fav-other.seat");
        string recentMatch = Path.Combine(dir, "recent-match.seat");
        string recentOther = Path.Combine(dir, "recent-other.seat");
        string dirMatch = Path.Combine(dir, "dir-match.seat");
        string dirOther = Path.Combine(dir, "dir-other.seat");
        ClassFileService.Save(new ClassGroup { Name = "目标收藏班" }, favMatch);
        ClassFileService.Save(new ClassGroup { Name = "普通收藏班" }, favOther);
        ClassFileService.Save(new ClassGroup { Name = "目标最近班" }, recentMatch);
        ClassFileService.Save(new ClassGroup { Name = "普通最近班" }, recentOther);
        ClassFileService.Save(new ClassGroup { Name = "目录目标班" }, dirMatch);
        ClassFileService.Save(new ClassGroup { Name = "目录普通班" }, dirOther);
        List<string> favorites = [favMatch, favOther];
        List<string> recents = [favMatch, recentMatch, recentOther];
        List<string> folders = [dir];

        List<LibraryItem> matched = ClassLibraryService.BuildItems(favorites, recents, folders, "目标");
        Assert(matched.Count == 3, "搜索应同时对收藏/最近打开/目录生效，命中数实际：" + matched.Count);
        Assert(matched.All(item => item.ClassName != null && item.ClassName.Contains("目标")),
            "搜索结果不应包含不匹配的收藏或最近打开");
        LibraryItem matchedFavorite = matched.Find(item => item.Path == favMatch);
        LibraryItem matchedRecent = matched.Find(item => item.Path == recentMatch);
        LibraryItem matchedDirectory = matched.Find(item => item.Path == dirMatch);
        Assert(matchedFavorite != null && matchedFavorite.Favorite
            && matchedFavorite.ListedAsRecent && matchedFavorite.ListedFromDirectory,
            "收藏命中项的来源标记应保留收藏/最近/目录重叠");
        Assert(matchedRecent != null && !matchedRecent.Favorite
            && matchedRecent.ListedAsRecent && matchedRecent.ListedFromDirectory,
            "最近打开命中项的来源标记不正确");
        Assert(matchedDirectory != null && !matchedDirectory.Favorite
            && !matchedDirectory.ListedAsRecent && matchedDirectory.ListedFromDirectory,
            "目录命中项的来源标记不正确");
        Assert(matched.Find(item => item.Path == favOther) == null
            && matched.Find(item => item.Path == recentOther) == null
            && matched.Find(item => item.Path == dirOther) == null,
            "不匹配的收藏/最近打开/目录文件不应进入 _items");

        List<LibraryItem> all = ClassLibraryService.BuildItems(favorites, recents, folders, "");
        Assert(all.Count == 6, "空搜索应包含收藏/最近/目录全部去重文件，实际：" + all.Count);
        Assert(all.FindAll(item => item.Favorite).Count == 2,
            "空搜索收藏数量不正确：" + all.FindAll(item => item.Favorite).Count);

        // FocusFile 以文件名（无扩展名）作为搜索词：收藏项即使班级名不匹配关键词，也应按路径/文件名命中。
        string focusSearch = Path.GetFileNameWithoutExtension(favOther);
        List<LibraryItem> focused = ClassLibraryService.BuildItems(favorites, recents, folders, focusSearch);
        Assert(focused.Count == 1 && focused[0].Path == favOther && focused[0].Favorite
            && focused[0].ListedFromDirectory,
            "按文件名定位收藏文件应仍可命中，实际命中：" + focused.Count);
    }

    private static void LibraryPathsNormalizeAndDeduplicate()
    {
        string syntheticRelative = Path.Combine(".", "library-path-probe.seat");
        string syntheticFull = Path.GetFullPath(syntheticRelative);
        Assert(PathIdentity.NormalizePath(syntheticRelative) == syntheticFull
            && PathIdentity.FileEquals(syntheticRelative, syntheticFull)
            && !PathIdentity.FileEquals("", syntheticFull),
            "相对路径未规范为完整路径或空路径比较错误");

        string dir = Path.Combine(TempRoot, "library-paths-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string canonical = Path.GetFullPath(Path.Combine(dir, "fav.seat"));
        ClassFileService.Save(new ClassGroup { Name = "路径归一化班" }, canonical);
        string dotted = Path.Combine(dir, ".", "fav.seat");
        string dirSlash = dir + Path.DirectorySeparatorChar;
        Assert(PathIdentity.FileEquals(canonical, canonical.ToUpperInvariant())
            && PathIdentity.FileEquals(canonical, dotted)
            && PathIdentity.FileEquals(dotted, canonical.ToUpperInvariant()),
            "文件路径比较未识别大小写或点段路径");
        Assert(PathIdentity.DirectoryEquals(dir, dirSlash)
            && PathIdentity.DirectoryEquals(dirSlash, dir.ToUpperInvariant())
            && !PathIdentity.DirectoryEquals(dir, Path.Combine(dir, "sub"))
            && PathIdentity.NormalizeDirectoryPath(dirSlash) == Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar),
            "目录路径比较未去尾部目录分隔符/忽略大小写");

        var settings = new AppSettings();
        settings.AddRecentFile(canonical);
        settings.AddRecentFile(dotted);
        settings.AddRecentFile(canonical.ToUpperInvariant());
        List<string> recents = settings.GetRecentFiles();
        Assert(recents.Count == 1 && PathIdentity.FileEquals(recents[0], canonical),
            "最近打开列表未按归一化路径去重，数量：" + recents.Count);

        settings.ToggleFavorite(dotted);
        Assert(settings.IsFavorite(canonical) && settings.IsFavorite(canonical.ToUpperInvariant())
            && settings.GetFavorites().Count == 1,
            "收藏路径比较/去重未归一化");
        settings.Favorites = canonical + "|" + dotted + "|" + canonical.ToUpperInvariant();
        Assert(settings.GetFavorites().Count == 1 && settings.IsFavorite(canonical),
            "读取旧配置中的重复收藏路径未去重");
        settings.RecentFiles = dotted + "|" + canonical.ToUpperInvariant();
        Assert(settings.GetRecentFiles().Count == 1,
            "读取旧配置中的重复最近打开路径未去重");
        settings.ToggleFavorite(canonical.ToUpperInvariant());
        Assert(!settings.IsFavorite(dotted) && settings.GetFavorites().Count == 0,
            "取消收藏未归一化匹配导致残留收藏项");

        settings.SetLibraryFolders([dir, dirSlash, dir.ToUpperInvariant()]);
        Assert(settings.GetLibraryFolders().Count == 1
            && PathIdentity.DirectoryEquals(settings.GetLibraryFolders()[0], dir),
            "自定义扫描目录未按归一化路径去重");

        List<LibraryItem> items = ClassLibraryService.BuildItems(
            [dotted], [canonical.ToUpperInvariant()], [dirSlash, dir, dir.ToUpperInvariant()], "");
        Assert(items.Count == 1, "非规范收藏/最近路径与重复扫描目录不应产生重复条目，实际：" + items.Count);
        LibraryItem item = items[0];
        Assert(item.Favorite && item.ListedAsRecent && item.ListedFromDirectory
            && PathIdentity.FileEquals(item.Path, canonical) && item.ClassName == "路径归一化班",
            "同一文件以不同路径写法出现在收藏/最近/扫描目录时来源标记或收藏状态不一致");
        Assert(ClassLibraryService.IsFavorite([dotted], canonical),
            "按归一化路径判断收藏失败");

        List<LibraryItem> focused = ClassLibraryService.BuildItems(
            [dotted], null, [dirSlash], Path.GetFileNameWithoutExtension(canonical));
        Assert(focused.Count == 1 && focused[0].Favorite
            && PathIdentity.FileEquals(focused[0].Path, canonical),
            "定位/搜索收藏文件时路径未归一化或收藏标记丢失");
    }

    private static void InteractionPolicyMatchesCommandStates()
    {
        // 文档编辑：需要班级、非排座中、非演示模式。
        Assert(!InteractionPolicy.CanEditDocument(false, false, false)
            && InteractionPolicy.CanEditDocument(true, false, false)
            && !InteractionPolicy.CanEditDocument(true, true, false)
            && !InteractionPolicy.CanEditDocument(true, false, true)
            && !InteractionPolicy.CanEditDocument(true, true, true),
            "文档编辑可用性判断与排座/演示/无班级状态不一致");

        // 保存快照还需退出预览。
        Assert(InteractionPolicy.CanSaveSnapshot(true, false, false, false)
            && !InteractionPolicy.CanSaveSnapshot(true, false, false, true)
            && !InteractionPolicy.CanSaveSnapshot(true, true, false, false)
            && !InteractionPolicy.CanSaveSnapshot(true, false, true, false)
            && !InteractionPolicy.CanSaveSnapshot(false, false, false, false),
            "保存快照可用性与预览/排座/演示状态不一致");

        // 清空快照：至少一条且可编辑。
        Assert(InteractionPolicy.CanClearSnapshots(1, false, false)
            && InteractionPolicy.CanClearSnapshots(3, false, false)
            && !InteractionPolicy.CanClearSnapshots(0, false, false)
            && !InteractionPolicy.CanClearSnapshots(2, true, false)
            && !InteractionPolicy.CanClearSnapshots(2, false, true),
            "清空快照可用性判断不一致");

        // 全局快捷键：对话框打开时全部让位；演示模式仅放行 Esc。
        Assert(InteractionPolicy.ShouldSuppressGlobalShortcut(true, false, false)
            && !InteractionPolicy.ShouldSuppressGlobalShortcut(true, false, true)
            && InteractionPolicy.ShouldSuppressGlobalShortcut(false, true, false)
            && InteractionPolicy.ShouldSuppressGlobalShortcut(false, true, true)
            && !InteractionPolicy.ShouldSuppressGlobalShortcut(false, false, false)
            && !InteractionPolicy.ShouldSuppressGlobalShortcut(false, false, true),
            "全局快捷键拦截策略与演示模式/对话框状态不一致");

        // 规则上移/下移：仅在“按层级”视图且未越界时可用，按优先级/名称视图只改显示顺序不得错位交换。
        Assert(InteractionPolicy.CanMoveRuleUp(1, false)
            && !InteractionPolicy.CanMoveRuleUp(0, false)
            && !InteractionPolicy.CanMoveRuleUp(-1, false)
            && !InteractionPolicy.CanMoveRuleUp(1, true)
            && InteractionPolicy.CanMoveRuleDown(0, 2, false)
            && !InteractionPolicy.CanMoveRuleDown(1, 2, false)
            && !InteractionPolicy.CanMoveRuleDown(-1, 2, false)
            && !InteractionPolicy.CanMoveRuleDown(0, 2, true),
            "规则上移/下移可用性与排序视图/边界不一致");
    }

    private static void SolverEmptySeatScanAndActiveSeatCache()
    {
        // 两遍行优先扫描与旧列表实现的空座顺序、随机数消耗保持一致。
        var room = new Classroom(3, 3);
        room.Seats[0, 1].IsActive = false;
        room.Seats[1, 2].IsActive = false;
        Student a1 = Student("a", "甲");
        Student a2 = Student("b", "乙");
        room.Seats[0, 0].Student = a1;
        room.Seats[2, 2].Student = a2;
        List<Seat> expectedEmpties = room.GetActiveSeats().Where(seat => seat.Student == null).ToList();
        var solver = new SeatingSolver(room, [a1, a2], []) { Seed = 424242 };
        SetSolverField(solver, "_random", new Random(424242));
        Random reference = new(424242);
        for (int i = 0; i < 20; i++)
        {
            Seat picked = (Seat)InvokeSolver(solver, "GetRandomEmptySeat");
            int expectedIndex = reference.Next(expectedEmpties.Count);
            Assert(ReferenceEquals(picked, expectedEmpties[expectedIndex]),
                "随机空座两遍扫描顺序/随机数消耗与列表实现不一致，第 " + i + " 次");
        }

        // 无空座时返回 null 且不推进随机数。
        var fullRoom = new Classroom(1, 2);
        Student f1 = Student("f1", "甲");
        Student f2 = Student("f2", "乙");
        fullRoom.Seats[0, 0].Student = f1;
        fullRoom.Seats[0, 1].Student = f2;
        var fullSolver = new SeatingSolver(fullRoom, [f1, f2], []) { Seed = 99 };
        SetSolverField(fullSolver, "_random", new Random(99));
        Seat none = (Seat)InvokeSolver(fullSolver, "GetRandomEmptySeat");
        Assert(none == null, "满座教室仍返回空座");
        Random actualRandom = (Random)GetSolverField(fullSolver, "_random");
        Assert(actualRandom.Next(100000) == new Random(99).Next(100000),
            "无空座时 GetRandomEmptySeat 不应消耗随机数");

        // 60×60 稀疏大教室：固定种子可复现，求解结束后清空活动座位缓存。
        static string RunSparse()
        {
            var big = new Classroom(60, 60);
            List<Student> students = [];
            for (int i = 0; i < 30; i++) students.Add(Student("b" + i, "学生" + i));
            var rules = new List<SeatingRule>
            {
                new(RuleType.HeightSort, "身高")
                {
                    StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
                },
                new(RuleType.FixedPosition, "固定")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["b0"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
                }
            };
            rules[0].SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
            var sparseSolver = new SeatingSolver(big, students, rules) { Seed = 20261216, MaxSeconds = 2 };
            SeatingResult result = sparseSolver.Solve();
            Assert(result.IsSuccess && big.GetActiveSeats().Count(seat => seat.Student != null) == 30,
                "60×60 稀疏实例未完整落座");
            Assert(GetSolverField(sparseSolver, "_activeSeats") == null,
                "求解结束后仍残留活动座位缓存");
            Assert(GetSolverField(sparseSolver, "_initiallyAllSeated") is bool initiallySeated && initiallySeated,
                "Hard可行初始化成功后应直接标记全员已落座，避免重复 O(N·R·C) 扫描");
            return FlattenLayout(big);
        }

        string firstBig = RunSparse();
        string secondBig = RunSparse();
        Assert(firstBig == secondBig, "60×60 稀疏固定种子两次求解布局不一致");
    }

    private static void TimedPolishPassBudget()
    {
        Assert(SeatingSolver.DefaultPolishPassLimit == 3, "默认优先修复补刀轮次被意外修改");
        Assert(SeatingSolver.ResolvePolishPassLimit(true, 0) == 3
            && SeatingSolver.ResolvePolishPassLimit(true, 5) == 3,
            "确定性核心（含限时设置）应保持固定 3 轮补刀");
        Assert(SeatingSolver.ResolvePolishPassLimit(false, 0) == 3,
            "不限时非确定性实例应保持固定 3 轮补刀");
        Assert(SeatingSolver.ResolvePolishPassLimit(false, 1) == SeatingSolver.TimedPolishPassLimit
            && SeatingSolver.TimedPolishPassLimit > SeatingSolver.DefaultPolishPassLimit,
            "限时非确定性实例应允许在阶段预算内继续补刀");
    }

    private static void SolverDeterministicBoundaryAndStopReason()
    {
        Assert(SeatingSolver.DeterministicMaxStudents == 60 && SeatingSolver.DeterministicMaxRules == 20,
            "确定性实例阈值常量被意外修改");
        Assert(SeatingSolver.IsDeterministicInstance(59, 19)
            && SeatingSolver.IsDeterministicInstance(60, 20)
            && !SeatingSolver.IsDeterministicInstance(61, 20)
            && !SeatingSolver.IsDeterministicInstance(60, 21),
            "确定性实例学生/规则边界判断错误");

        Assert(SeatingSolver.ResolveStopReason(SolveStopReason.Completed, 10000, 10, false, false)
                == SolveStopReason.TimeLimit, "非确定性核心超时应记为 TimeLimit");
        Assert(SeatingSolver.ResolveStopReason(SolveStopReason.Completed, 9999, 10, false, false)
                == SolveStopReason.Completed, "非确定性核心未超时不应误报 TimeLimit");
        Assert(SeatingSolver.ResolveStopReason(SolveStopReason.IterationLimit, 999999, 10, false, true)
                == SolveStopReason.IterationLimit, "确定性核心不应因墙钟超过总限时误报 TimeLimit");
        Assert(SeatingSolver.ResolveStopReason(SolveStopReason.Completed, 1, 10, true, true)
                == SolveStopReason.TimeLimit, "已到达阶段截止应记为 TimeLimit");
        Assert(SeatingSolver.ResolveStopReason(SolveStopReason.NoImprovement, 500, 0, false, false)
                == SolveStopReason.NoImprovement, "不限时时应保留核心停止原因");
        Assert(SeatingSolver.ResolveStopReason(SolveStopReason.TimeLimit, 500, 10, true, false)
                == SolveStopReason.TimeLimit, "核心超时应保留 TimeLimit");

        // 小规模确定性实例 MaxSeconds=1 不应因墙钟误报超时。
        var smallRoom = new Classroom(2, 2);
        List<Student> small = [Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")];
        var smallRule = new SeatingRule(RuleType.HeightSort, "身高")
        {
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        SeatingResult smallResult = new SeatingSolver(smallRoom, small, [smallRule])
        { MaxSeconds = 1, Seed = 20261216 }.Solve();
        Assert(smallResult.IsSuccess && smallResult.StopReason != SolveStopReason.TimeLimit,
            "小规模确定性实例误报超时：" + smallResult.StopReason);

        // 超过确定性阈值（61 人、21 条规则）时按限时搜索并报告 TimeLimit。
        const int count = 61;
        var bigRoom = new Classroom(9, 8);
        List<Student> bigStudents = [];
        for (int i = 0; i < count; i++) bigStudents.Add(Student("s" + i, "学生" + i));
        var history = new List<SeatingSnapshot>();
        for (int h = 0; h < 640; h++)
        {
            var snap = new SeatingSnapshot
            {
                Rows = bigRoom.Rows, Columns = bigRoom.Columns,
                HasDeskmates = true, DeskmateGroups = bigRoom.DeskmateGroups
            };
            for (int i = 0; i < count; i++)
                snap.Assignments.Add(Pair(bigStudents[i].Id, i / 8, i % 8));
            history.Add(snap);
        }
        var bigRules = new List<SeatingRule>
        {
            new(RuleType.DeskmateRepeatLimit, "高成本历史评价")
            {
                HistoryCompareCount = history.Count, Priority = RulePriority.Medium
            }
        };
        bigRules[0].SetParam(SeatingRule.ParamKeys.MinSatisfaction, 100);
        while (bigRules.Count < 21)
        {
            bigRules.Add(new SeatingRule(RuleType.MustBeFrontRow, "前排" + bigRules.Count)
            {
                StudentSelector = StudentSelectorType.Individual, StudentIds = ["s0"],
                Priority = RulePriority.Low
            });
        }
        var bigSolver = new SeatingSolver(bigRoom, bigStudents, bigRules)
        { MaxSeconds = 1, Seed = 12345 };
        bigSolver.SetHistorySnapshots(history);
        SeatingResult bigResult = bigSolver.Solve();
        Assert(bigResult.StopReason == SolveStopReason.TimeLimit,
            "超过确定性阈值的实例应报告 TimeLimit，实际：" + bigResult.StopReason);
    }

    private static void HighDeterministicSmallInstanceIgnoresWallClockBudget()
    {
        static SeatingResult Run(out string layout)
        {
            var room = new Classroom(2, 3);
            List<Student> students = [];
            for (int i = 0; i < 6; i++)
            {
                var student = Student("s" + i, "学生" + i);
                student.Vision = 4.0 + i * 0.1;
                student.Height = 180 - i * 5;
                students.Add(student);
            }
            var heightSort = new SeatingRule(RuleType.HeightSort, "身高")
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            var impossibleDistance = new SeatingRule(RuleType.DistanceGreaterThan, "超远距离")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["s0", "s1"],
                Priority = RulePriority.Low
            };
            impossibleDistance.SetParam(SeatingRule.ParamKeys.Distance, 20);
            var solver = new SeatingSolver(room, students, [heightSort, impossibleDistance])
            {
                Strength = SolveStrength.High,
                MaxSeconds = 1,
                Seed = 20261217,
                VerifyIncremental = true
            };
            SeatingResult result = solver.Solve();
            Assert(solver.LastVerificationError == null,
                "LNS 增量恢复缓存校验失败：" + solver.LastVerificationError);
            layout = FlattenLayout(room);
            return result;
        }

        SeatingResult first = Run(out string firstLayout);
        SeatingResult second = Run(out string secondLayout);
        Assert(first.IsSuccess && second.IsSuccess, "强档小规模确定性实例求解失败");
        Assert(first.StopReason != SolveStopReason.TimeLimit
            && second.StopReason != SolveStopReason.TimeLimit,
            "强档小规模确定性实例不应因墙钟阶段截止误报超时："
            + first.StopReason + "/" + second.StopReason);
        Assert(first.StopReason == second.StopReason && firstLayout == secondLayout,
            "强档小规模确定性实例固定种子结果不一致");
        Assert(first.LnsAttempts <= 120 && second.LnsAttempts <= 120,
            "确定性LNS尝试次数超过固定上限：" + first.LnsAttempts + "/" + second.LnsAttempts);
    }

    private static void ZeroStudentSolveClearsResidualSeatReferences()
    {
        var room = new Classroom(2, 2);
        Student ghost = Student("ghost", "幽灵");
        room.Seats[0, 0].Student = ghost;
        room.Seats[1, 1].Student = ghost;
        SeatingResult result = new SeatingSolver(room, [], []).Solve();
        Assert(result != null && result.IsSuccess && result.StopReason == SolveStopReason.Completed,
            "零人班求解状态异常：" + result?.StopReason);
        Assert(room.GetActiveSeats().All(seat => seat.Student == null),
            "零人班求解后仍残留旧学生座位引用");
    }

    private static void SolverBoundaryNullAndDiagnosticsConsistent()
    {
        // 空教室：构造后立即求解应返回 InvalidInput，而不是在规则选择缓存初始化时抛空引用。
        var nullSolver = new SeatingSolver((Classroom)null, [Student("a", "甲")], [])
        { Seed = 20261219, SearchRandomness = 37 };
        SeatingResult nullResult = nullSolver.Solve();
        Assert(nullResult != null && nullResult.StopReason == SolveStopReason.InvalidInput
            && nullResult.Message.Contains("教室为空")
            && nullResult.Seed == 20261219 && nullResult.Randomness == 37,
            "空教室边界结果不一致：" + nullResult?.StopReason + " / " + nullResult?.Message
            + " seed=" + nullResult?.Seed + " randomness=" + nullResult?.Randomness);

        // 座位不足 + 旧布局/停用座位残留：先清空残留引用，再按同一空布局口径评价规则。
        var shortRoom = new Classroom(2, 2);
        shortRoom.Seats[0, 0].IsActive = false;
        shortRoom.Seats[0, 1].IsActive = false;
        shortRoom.Seats[1, 0].IsActive = false;
        Student a = Student("a", "甲");
        Student b = Student("b", "乙");
        Student ghost = Student("ghost", "幽灵");
        shortRoom.Seats[1, 1].Student = b;
        shortRoom.Seats[0, 0].Student = ghost;
        var fixedB = new SeatingRule(RuleType.FixedPosition, "固定乙")
        {
            Id = "short-fixed-b", StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b"], Priority = RulePriority.Hard, TargetRow = 1, TargetColumn = 1
        };
        SeatingResult shortResult = new SeatingSolver(shortRoom, [a, b], [fixedB])
        { Seed = 20261219, SearchRandomness = 37, MaxSeconds = 1 }.Solve();
        Assert(shortResult != null && !shortResult.IsSuccess
            && shortResult.StopReason == SolveStopReason.InfeasibleCount
            && shortResult.HardConstraintsTotal == 1 && shortResult.HardConstraintsSatisfied == 0
            && shortResult.RuleAnalyses.Count == 1 && shortResult.Randomness == 37
            && shortResult.Seed == 20261219,
            "座位不足边界评价与随机度不一致：" + shortResult?.HardConstraintsSatisfied + "/"
            + shortResult?.HardConstraintsTotal + " analyses=" + shortResult?.RuleAnalyses.Count
            + " randomness=" + shortResult?.Randomness);
        for (int r = 0; r < shortRoom.Rows; r++)
            for (int c = 0; c < shortRoom.Columns; c++)
                Assert(shortRoom.Seats[r, c].Student == null,
                    "座位不足求解后仍残留旧布局或停用座位学生引用");

        // 全部规则停用/无规则：不跑无效退火，直接完整落座并以 Completed 收尾。
        static (SeatingResult Result, Classroom Room, List<Student> Students) RunNoScoredRules(
            List<SeatingRule> rules)
        {
            var room = new Classroom(2, 3);
            List<Student> students =
                [Student("r1", "甲"), Student("r2", "乙"), Student("r3", "丙"), Student("r4", "丁")];
            SeatingResult result = new SeatingSolver(room, students, rules)
            { Seed = 20261219, MaxSeconds = 1, Strength = SolveStrength.Balanced }.Solve();
            return (result, room, students);
        }
        var disabledRule = new SeatingRule(RuleType.MustBeFrontRow, "停用前排")
        {
            Id = "disabled-front", IsEnabled = false,
            StudentSelector = StudentSelectorType.All, Priority = RulePriority.Hard
        };
        disabledRule.SetParam(SeatingRule.ParamKeys.N, 1);
        foreach (List<SeatingRule> rules in new[]
                 { new List<SeatingRule>(), new List<SeatingRule> { disabledRule } })
        {
            var (result, room, students) = RunNoScoredRules(rules);
            Assert(result.IsSuccess && result.StopReason == SolveStopReason.Completed
                && result.HardConstraintsTotal == 0 && result.SoftConstraintsTotal == 0
                && result.RuleAnalyses.Count == 0 && result.TotalScore == 0
                && result.Iterations == 0 && AllStudentsSeatedOnce(room, students),
                "无规则/全部停用规则边界结果异常：" + result.StopReason
                + " totals=" + result.HardConstraintsTotal + "/" + result.SoftConstraintsTotal
                + " analyses=" + result.RuleAnalyses.Count + " iterations=" + result.Iterations);
        }

        // 3600 人无规则：初始化与收尾不退化，立即完成且完整落座。
        var hugeRoom = new Classroom(60, 60);
        List<Student> hugeStudents = new(3600);
        for (int i = 0; i < 3600; i++) hugeStudents.Add(Student("h" + i, "大" + i));
        var hugeWatch = Stopwatch.StartNew();
        SeatingResult huge = new SeatingSolver(hugeRoom, hugeStudents, [])
        { Seed = 20261219, MaxSeconds = 1 }.Solve();
        hugeWatch.Stop();
        Assert(huge.IsSuccess && huge.StopReason == SolveStopReason.Completed
            && AllStudentsSeatedOnce(hugeRoom, hugeStudents) && hugeWatch.ElapsedMilliseconds < 10000,
            "3600 人无规则边界退化：" + huge.StopReason + " " + hugeWatch.ElapsedMilliseconds + "ms");

        // 已取消令牌：抛出取消异常，且清理活动座位/求解选择缓存，同一求解器可再次正常求解。
        var cancelRoom = new Classroom(2, 2);
        List<Student> cancelStudents = [Student("c1", "甲"), Student("c2", "乙")];
        var cancelSolver = new SeatingSolver(cancelRoom, cancelStudents, []) { Seed = 20261219, MaxSeconds = 1 };
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        bool threw = false;
        try { cancelSolver.Solve(cancelled.Token); }
        catch (OperationCanceledException) { threw = true; }
        Assert(threw, "已取消令牌未取消求解");
        Assert(GetSolverField(cancelSolver, "_activeSeats") == null
            && GetSolverField(cancelSolver, "_studentTokenIndex") == null,
            "取消求解后仍残留活动座位或学生索引缓存");
        SeatingResult retry = cancelSolver.Solve();
        Assert(retry.IsSuccess && retry.StopReason == SolveStopReason.Completed
            && AllStudentsSeatedOnce(cancelRoom, cancelStudents),
            "取消后同一求解器再次求解失败：" + retry.StopReason + " / " + retry.Message);
    }

    private static void InactiveSeatOccupancyIgnoredByRules()
    {
        static (Classroom Room, List<Student> Students, Student A, Student B, Student C) Build()
        {
            var room = new Classroom(2, 3) { HasDeskmates = true, DeskmateGroups = [[0, 1], [2]] };
            room.Seats[0, 1].IsActive = false;
            var a = Student("a", "甲"); a.Vision = 4.0; a.Height = 150; a.Group = "一";
            var b = Student("b", "乙"); b.Vision = 5.0; b.Height = 180; b.Group = "一";
            var c = Student("c", "丙"); c.Vision = 5.0; c.Height = 180; c.Group = "二";
            room.Seats[1, 0].Student = a;
            room.Seats[0, 1].Student = b;
            room.Seats[1, 2].Student = c;
            return (room, [a, b, c], a, b, c);
        }

        // 排序规则：停用座位上的学生不参与两两逆序统计。
        {
            var (room, students, _, _, _) = Build();
            var vision = new SeatingRule(RuleType.VisionPriority, "视力")
            {
                Id = "inactive-vision", StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            };
            vision.ApplyCatalogDefaults();
            var engine = new RuleEngine(room, students, [vision]);
            Assert(engine.EvaluateRule(vision), "停用座位学生被计入视力排序逆序");
            RuleAnalysis analysis = engine.AnalyzeRule(vision);
            Assert(analysis.IsSatisfied && analysis.Deviation == 0,
                "停用座位学生稀释或污染了视力规则偏差：" + analysis.Deviation);
            var height = new SeatingRule(RuleType.HeightSort, "身高")
            {
                Id = "inactive-height", StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            };
            height.ApplyCatalogDefaults();
            Assert(new RuleEngine(room, students, [height]).EvaluateRule(height),
                "停用座位学生被计入身高排序逆序");
        }

        // 位置/小组/干部规则：停用座位上的占用按未入座处理。
        {
            var (room, students, _, _, _) = Build();
            var notFixed = new SeatingRule(RuleType.NotFixedPosition, "乙不坐此位")
            {
                Id = "inactive-not-fixed", StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["b"], Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 1
            };
            Assert(new RuleEngine(room, students, [notFixed]).EvaluateRule(notFixed),
                "停用座位上的学生仍被判坐在禁止座位");

            var groupConcentrate = new SeatingRule(RuleType.GroupConcentrate, "同组集中")
            {
                Id = "inactive-group", StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            };
            groupConcentrate.SetParam(SeatingRule.ParamKeys.Distance, 1);
            Assert(new RuleEngine(room, students, [groupConcentrate]).EvaluateRule(groupConcentrate),
                "停用座位上的学生仍被计入同组距离");

            var leader = Student("leader", "干部");
            leader.IsLeader = true;
            leader.Group = "三";
            room.Seats[0, 1].Student = leader;
            List<Student> leaderStudents = [.. students, leader];
            var leaderRule = new SeatingRule(RuleType.LeaderPosition, "干部前排")
            {
                Id = "inactive-leader", StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            };
            leaderRule.SetParam(SeatingRule.ParamKeys.N, 1);
            leaderRule.SetParam(SeatingRule.ParamKeys.Ratio, 1);
            Assert(!new RuleEngine(room, leaderStudents, [leaderRule]).EvaluateRule(leaderRule),
                "停用座位上的班干部仍被算作坐在前排");
        }

        // 两人同桌关系：停用座位上的学生不与他人的座位构成有效同桌。
        {
            var room = new Classroom(2, 2) { HasDeskmates = true, DeskmateGroups = [[0, 1]] };
            room.Seats[0, 1].IsActive = false;
            Student a = Student("a", "甲");
            Student b = Student("b", "乙");
            room.Seats[0, 0].Student = a;
            room.Seats[0, 1].Student = b;
            var pair = new SeatingRule(RuleType.DeskmatePair, "甲乙同桌")
            {
                Id = "inactive-pair", StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a", "b"], Priority = RulePriority.Hard
            };
            Assert(!new RuleEngine(room, [a, b], [pair]).EvaluateRule(pair),
                "停用座位上的学生仍被视为有效同桌");
        }

        // 历史规则：停在停用座位上的当前占用不算“与历史同座”。
        {
            var room = new Classroom(2, 2);
            room.Seats[0, 1].IsActive = false;
            Student b = Student("b", "乙");
            room.Seats[0, 1].Student = b;
            var snap = new SeatingSnapshot
            {
                Name = "上次", Rows = 2, Columns = 2, CreateTime = new DateTime(2026, 12, 1)
            };
            snap.Assignments.Add(Pair("b", 0, 1));
            var sameSeat = new SeatingRule(RuleType.SameSeatAsPrev, "保持座位")
            {
                Id = "inactive-history", StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["b"], Priority = RulePriority.Medium, HistoryCompareCount = 1
            };
            var engine = new RuleEngine(room, [b], [sameSeat]);
            engine.SetHistorySnapshots([snap]);
            Assert(!engine.EvaluateRule(sameSeat), "停用座位上的学生仍被算作与历史同座");
            Assert(!engine.AnalyzeRule(sameSeat).IsSatisfied, "停用座位历史规则分析仍判满足");
        }

        // 排序增量路径与全量一致：停用座位上的常驻学生不进入差分统计。
        {
            var (room, students, _, _, _) = Build();
            var vision = new SeatingRule(RuleType.VisionPriority, "视力")
            {
                Id = "inactive-vision-inc", StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            vision.ApplyCatalogDefaults();
            var engine = new RuleEngine(room, students, [vision]) { VerifyIncremental = true };
            ObjectiveVector initial = engine.EvaluateObjective();
            Assert(initial.Levels[2].UnmetCount == 0 && engine.LastVerificationError == null,
                "停用座位增量排序基线异常");
            (room.Seats[1, 0].Student, room.Seats[1, 2].Student) =
                (room.Seats[1, 2].Student, room.Seats[1, 0].Student);
            engine.NotifySeatChange(room.Seats[1, 0], room.Seats[1, 2]);
            ObjectiveVector swapped = engine.EvaluateObjective();
            Assert(swapped.Levels[2].UnmetCount == 0 && engine.LastVerificationError == null,
                "停用座位旁路增量排序与全量不一致：" + engine.LastVerificationError);
            Student c = students[2];
            room.Seats[1, 0].Student = null;
            room.Seats[0, 2].Student = c;
            engine.NotifySeatChange(room.Seats[1, 0], room.Seats[0, 2]);
            ObjectiveVector inverted = engine.EvaluateObjective();
            Assert(inverted.Levels[2].UnmetCount == 1 && engine.LastVerificationError == null,
                "停用座位增量排序逆序判定不一致：" + inverted.Levels[2].UnmetCount + " / "
                + engine.LastVerificationError);
        }
    }

    private static void HardPriorityCannotYieldToSoftTolerance()
    {
        ObjectiveVector hardBetter = new();
        hardBetter[RulePriority.Hard].UnmetCount = 1;
        hardBetter[RulePriority.Hard].DeviationSum = 0.5;
        hardBetter[RulePriority.Hard].WorstDeviation = 0.5;
        hardBetter[RulePriority.High].UnmetCount = 1;
        ObjectiveVector hardWorse = new();
        hardWorse[RulePriority.Hard].UnmetCount = 1;
        hardWorse[RulePriority.Hard].DeviationSum = 0.5005;
        hardWorse[RulePriority.Hard].WorstDeviation = 0.5005;
        hardWorse[RulePriority.High].UnmetCount = 0;
        Assert(hardBetter.CompareTo(hardWorse) < 0,
            "Hard层小于容差的偏差劣化不应被High层改善抵消");

        var population = new ParetoPopulation(4);
        Assert(population.Add([0, 1, 2, 3], hardBetter.Clone(), hardBetter),
            "Pareto未接纳Hard基准全局最佳解");
        Assert(!population.Add([1, 0, 2, 3], hardWorse.Clone(), hardBetter),
            "Pareto接纳了Hard层轻微劣化解");

        GeneticSearchResult ga = GeneticSeatingSearch.Run(
            4, 4, [new[] { 0, 1, 2, 3 }, new[] { 1, 0, 2, 3 }], hardBetter.Clone(),
            genome => genome[0] == 0 ? hardBetter.Clone() : hardWorse.Clone(),
            genome => true,
            () => Array.Empty<int>(),
            source => Enumerable.Range(0, 4).Where(index => index != source).ToArray(),
            0, new Random(20261217), 2, 8, () => true, null, CancellationToken.None);
        Assert(ga.BestGenome == null || ga.BestGenome[0] == 0,
            "GA将Hard层轻微劣化解选为最佳个体");
    }

    private static void LibraryFocusPolicyStateMachine()
    {
        Assert(LibraryFocusPolicy.Resolve(false, true, true, true, true) == LibraryFocusAction.None,
            "没有待定位请求时不应产生动作");
        Assert(LibraryFocusPolicy.Resolve(true, true, false, false, false) == LibraryFocusAction.ClearAndSelect,
            "已找到文件时应清除待定位并选中");
        Assert(LibraryFocusPolicy.Resolve(true, false, false, false, false) == LibraryFocusAction.Refresh,
            "未找到且当前无扫描时应保留待定位并触发刷新");
        Assert(LibraryFocusPolicy.Resolve(true, false, false, true, false) == LibraryFocusAction.Refresh,
            "正在进行的扫描未按当前搜索词执行时应重新刷新定位");
        Assert(LibraryFocusPolicy.Resolve(true, false, false, true, true) == LibraryFocusAction.WaitForScan,
            "已按当前搜索词扫描中应保留待定位等待完成");
        Assert(LibraryFocusPolicy.Resolve(true, false, true, false, false) == LibraryFocusAction.HintAndClear,
            "扫描完成仍未找到应提示并结束定位");
        Assert(LibraryFocusPolicy.Resolve(true, false, true, true, true) == LibraryFocusAction.HintAndClear,
            "扫描完成仍未找到（即使刷新标记仍在）应提示并结束定位");
        Assert(LibraryFocusPolicy.ShouldRescheduleStaleSearch(true, "旧词", "新词"),
            "程序化改词导致旧扫描结果过期时应调度当前搜索词刷新");
        Assert(LibraryFocusPolicy.ShouldRescheduleStaleSearch(true, "", "新词"),
            "空搜索词变为新词时也应补发刷新");
        Assert(!LibraryFocusPolicy.ShouldRescheduleStaleSearch(true, "同一词", "同一词")
            && !LibraryFocusPolicy.ShouldRescheduleStaleSearch(true, "", "")
            && !LibraryFocusPolicy.ShouldRescheduleStaleSearch(false, "旧词", "新词"),
            "搜索词一致或扫描已取消/被取代时不应重复调度刷新");
    }

    private static void StudentRowProjectionBuildsVirtualizedModels()
    {
        List<Student> students = [];
        for (int i = 0; i < 5; i++) students.Add(Student("s" + i, "学生" + i));
        Dictionary<string, string> seats = new()
        {
            ["s0"] = "1排1列",
            ["s3"] = "2排2列"
        };
        object context = new();
        List<StudentRowData> rows = StudentRowProjection.Build(students, seats, context);
        Assert(rows.Count == 5 && rows[0].Index == 1 && rows[4].Index == 5,
            "学生列表行模型序号或数量错误");
        Assert(ReferenceEquals(rows[2].Student, students[2]) && ReferenceEquals(rows[0].Context, context),
            "学生列表行模型未保留学生或渲染上下文引用");
        Assert(rows[0].HasSeat && rows[0].SeatText == "1排1列"
            && rows[3].HasSeat && rows[3].SeatText == "2排2列",
            "已入座行的座位文本错误");
        Assert(!rows[1].HasSeat && rows[1].SeatText == "未入座" && !rows[2].HasSeat,
            "未入座行的座位文本错误");
        List<StudentRowData> empty = StudentRowProjection.Build(null, seats);
        Assert(empty != null && empty.Count == 0, "空学生列表投影应返回空列表");

        List<Student> big = [];
        for (int i = 0; i < 3600; i++) big.Add(Student("b" + i, "学生" + i));
        Dictionary<string, string> bigSeats = new() { ["b3599"] = "60排60列" };
        List<StudentRowData> bigRows = StudentRowProjection.Build(big, bigSeats);
        Assert(bigRows.Count == 3600 && bigRows[3599].Index == 3600
            && bigRows[3599].HasSeat && bigRows[3599].SeatText == "60排60列"
            && !bigRows[3598].HasSeat && bigRows[3598].SeatText == "未入座",
            "3600 人规模下行模型投影顺序或座位映射错误");
    }

    private static void InlineRenameSessionMergesTyping()
    {
        var session = new InlineRenameSession();
        Assert(!session.IsActive && session.ClassifyText("x") == InlineRenameTextAction.None
            && session.Finish("x") == InlineRenameFinishAction.None,
            "未开始会话时不应产生分类或结束动作");

        session.Begin("高一(1)班", false);
        Assert(session.IsActive && session.OriginalName == "高一(1)班" && !session.OriginalDirty,
            "开始会话未记录起始名称与原始脏状态");
        Assert(session.ClassifyText("高一(1)班A") == InlineRenameTextAction.Continue,
            "首次输入应继续同一编辑会话（不逐字入栈）");
        Assert(session.ClassifyText("高一(1)班AB") == InlineRenameTextAction.Continue,
            "连续输入应继续同一编辑会话");
        session.Begin("不应覆盖", true);
        Assert(session.OriginalName == "高一(1)班" && !session.OriginalDirty,
            "活动会话不应被重复 Begin 覆盖起始名称或原始脏状态");
        Assert(session.IsAtOriginal("高一(1)班") && !session.IsAtOriginal("高一(1)班AB"),
            "起始名称序数比较错误");
        Assert(session.Finish("高一(1)班AB") == InlineRenameFinishAction.Commit && !session.IsActive,
            "名称实际变化应提交单个撤销步骤并结束会话");
        Assert(session.OriginalName == null && !session.OriginalDirty,
            "结束会话后应清理原始名称与脏状态");

        session.Begin("高一(1)班", false);
        Assert(session.ClassifyText("高一(1)班") == InlineRenameTextAction.RevertToOriginal,
            "改回起始名称应判定为回退而非新变化");
        Assert(session.Finish("高一(1)班") == InlineRenameFinishAction.Drop && !session.IsActive,
            "改回起始名称应丢弃撤销记录而不是提交空步骤");

        session.Begin("高一(1)班", true);
        Assert(session.OriginalDirty && session.ClassifyText("新班名") == InlineRenameTextAction.Continue,
            "原文档已脏时仍应保持会话记录");
        Assert(session.Finish("新班名") == InlineRenameFinishAction.Commit,
            "已有未保存修改时改名仍应形成独立撤销步骤");
        session.Begin("原班", false);
        Assert(session.Finish("原班 ") == InlineRenameFinishAction.Commit,
            "仅首尾空白不同的名称属于实际修改，应提交而不是丢弃");
        session.Begin(null, false);
        Assert(session.OriginalName == "" && session.ClassifyText(null) == InlineRenameTextAction.RevertToOriginal
            && session.Finish(null) == InlineRenameFinishAction.Drop,
            "null 名称应按空字符串处理");
        session.Begin("A", false);
        session.Cancel();
        Assert(!session.IsActive && session.Finish("B") == InlineRenameFinishAction.None,
            "取消会话后不应再产生提交/丢弃动作");

        // 与保存点令牌联动核对脏标记：撤销回编辑前应恢复已保存，保存后旧起点令牌失效，重做回保存内容才干净。
        var savePoint = new UndoSavePoint();
        long beforeEditToken = savePoint.TokenForCurrentState(false);
        session.Begin("已保存班", false);
        Assert(session.Finish("改名后") == InlineRenameFinishAction.Commit, "保存点场景会话未提交");
        Assert(savePoint.IsSaved(beforeEditToken),
            "撤销回内联改名前的已保存状态应恢复干净标记");
        Assert(!savePoint.IsSaved(savePoint.TokenForCurrentState(true)),
            "改名后的未保存状态不应继承保存点");
        savePoint.MarkSaved();
        Assert(!savePoint.IsSaved(beforeEditToken)
            && savePoint.IsSaved(savePoint.TokenForCurrentState(false)),
            "保存后旧改名起点令牌应失效，当前保存状态应为干净");
    }

    private static void StudentSeatMapAndLazyRowConsistency()
    {
        var room = new Classroom(2, 3);
        Student a = Student("a", "甲");
        Student b = Student("b", "乙");
        Student c = Student("c", "丙");
        Student d = Student("d", "丁");
        room.Seats[0, 0].Student = a;
        room.Seats[1, 2].Student = b;
        room.Seats[0, 2].Student = c;
        room.Seats[0, 2].IsActive = false;

        StudentSeatMap map = StudentSeatMap.FromClassroom(room);
        Assert(map.Count == 3 && map.Contains("a") && map.Contains("b") && map.Contains("c")
            && !map.Contains("missing") && !map.Contains(null),
            "学生座位映射数量或包含判定错误");
        Assert(map.GetText("a") == "1排1列" && map.GetText("b") == "2排3列"
            && map.GetText("c") == "1排3列（已停用）"
            && map.GetText("missing") == "" && map.GetTextOrUnseated("missing") == "未入座"
            && map.GetRank("b") == 1002 && map.GetRank("missing") == StudentSeatMap.UnseatedRank,
            "学生座位映射文本或名次错误（停用座位学生应保留座位并标注已停用）");
        Assert(StudentSeatMap.FromClassroom(null).Count == 0
            && StudentSeatMap.FromClassroom(new Classroom(2, 2)).Count == 0,
            "空教室或空参数应返回空座位映射");

        Dictionary<string, string> oldSeats = new()
        {
            ["a"] = "1排1列",
            ["b"] = "2排3列",
            ["c"] = "1排3列（已停用）"
        };
        Dictionary<string, int[]> oldIndex = new()
        {
            ["a"] = new int[] { 0, 0 },
            ["b"] = new int[] { 1, 2 },
            ["c"] = new int[] { 0, 2 }
        };
        List<Student> oldOrder = [d, b, a, c];
        List<Student> newOrder = [d, b, a, c];
        oldOrder.Sort((x, y) => StudentSortHelper.CompareByField(6, x, y, oldIndex, true));
        newOrder.Sort((x, y) => StudentSortHelper.CompareByField(6, x, y, map, true));
        Assert(oldOrder.Select(s => s.Id).SequenceEqual(newOrder.Select(s => s.Id)),
            "新座位排序与旧字典排序结果不一致：" + string.Join(",", newOrder.Select(s => s.Id)));
        Assert(StudentSortHelper.CompareByField(6, d, a, map, true) > 0
            && StudentSortHelper.CompareByField(6, d, a, map, false) > 0
            && StudentSortHelper.CompareByField(6, a, d, map, true) < 0
            && StudentSortHelper.CompareByField(6, a, d, map, false) < 0,
            "未入座学生排序应始终置后");

        List<StudentRowData> oldRows = StudentRowProjection.Build(newOrder, oldSeats, "ctx");
        List<StudentRowData> newRows = StudentRowProjection.BuildFromSeatMap(newOrder, map, "ctx");
        Assert(oldRows.Count == newRows.Count && newRows.Count == 4,
            "新行模型投影数量错误");
        for (int i = 0; i < oldRows.Count; i++)
        {
            Assert(ReferenceEquals(oldRows[i].Student, newRows[i].Student)
                && oldRows[i].Index == newRows[i].Index
                && oldRows[i].HasSeat == newRows[i].HasSeat
                && oldRows[i].SeatText == newRows[i].SeatText
                && ReferenceEquals(oldRows[i].Context, newRows[i].Context),
                "新行模型投影与旧字典投影不一致：" + i + " " + oldRows[i].SeatText + " vs " + newRows[i].SeatText);
        }
        StudentRowData missingRow = newRows.First(row => row.Student.Id == "d");
        Assert(!missingRow.HasSeat && missingRow.SeatText == "未入座",
            "未入座行应标记无座位并显示未入座");

        List<StudentRowData> emptyMapRows = StudentRowProjection.BuildFromSeatMap(newOrder, null);
        Assert(emptyMapRows.Count == 4 && emptyMapRows.All(row => !row.HasSeat && row.SeatText == "未入座"),
            "空座位映射应将全部学生投影为未入座");
        Assert(StudentRowProjection.BuildFromSeatMap(null, map).Count == 0,
            "空学生列表应返回空行模型");

        var duplicateRoom = new Classroom(2, 2);
        Student first = Student("dup", "甲");
        Student second = Student("dup", "乙");
        duplicateRoom.Seats[0, 0].Student = first;
        duplicateRoom.Seats[1, 1].Student = second;
        StudentSeatMap duplicateMap = StudentSeatMap.FromClassroom(duplicateRoom);
        Assert(duplicateMap.Count == 1 && duplicateMap.GetText("dup") == "2排2列",
            "同一学生Id多个座位时应与旧实现一致保留后扫描到的座位");
    }

    private static void UserErrorTextHidesInternalDetails()
    {
        string generic = UserErrorText.Describe(
            new NullReferenceException("Object reference not set to an instance of an object."));
        Assert(generic == UserErrorText.GenericFailure
            && !generic.Contains("Object reference") && !generic.Contains("NullReference"),
            "未预期异常应转换为中文通用提示并隐藏内部异常文本：" + generic);

        string com = UserErrorText.Describe(new System.Runtime.InteropServices.COMException(
            "The application called an interface that was marshalled for a different thread.",
            unchecked((int)0x8001010E)), "自动保存");
        Assert(com == UserErrorText.GenericFailure && !com.Contains("marshalled"),
            "COM/HRESULT 内部描述不应展示给用户：" + com);

        Assert(UserErrorText.Describe(null) == UserErrorText.UnknownFailure
            && UserErrorText.UnknownFailure.Contains("未知错误"),
            "空异常应返回明确中文未知错误提示");
        Assert(UserErrorText.Describe(new InvalidOperationException("   ")) == UserErrorText.GenericFailure,
            "空消息异常应返回中文通用提示");

        string sharing = UserErrorText.Describe(
            new IOException("The process cannot access the file because it is being used by another process.",
                unchecked((int)0x80070020)), "导出", "名单.csv");
        Assert(sharing.Contains("正被其他程序占用") && sharing.Contains("导出")
            && sharing.Contains("名单.csv") && !sharing.Contains("The process cannot"),
            "文件占用异常应转换为友好中文提示：" + sharing);

        string denied = UserErrorText.Describe(
            new UnauthorizedAccessException("Access to the path is denied."), "保存", "班级.seat");
        Assert(denied.Contains("没有权限") && denied.Contains("保存")
            && !denied.Contains("Access to the path"),
            "无权限异常应转换为友好中文提示：" + denied);

        string unknownIo = UserErrorText.Describe(
            new IOException("Internal IO detail that must not be shown.", unchecked((int)0x80070057)),
            "读取", "班级.seat");
        Assert(unknownIo.Contains("班级.seat") && unknownIo.Contains("请检查")
            && !unknownIo.Contains("Internal IO detail"),
            "未识别的文件异常不应暴露底层异常文本：" + unknownIo);

        string friendlyIo = UserErrorText.Describe(
            new FriendlyFileIOException("无法保存“a.seat”：磁盘已满", null), "保存");
        Assert(friendlyIo == "无法保存“a.seat”：磁盘已满",
            "已转换的友好文件异常应原样保留：" + friendlyIo);

        string classFile = UserErrorText.Describe(
            new ClassFileException("文件内容格式无效：缺少 [End]"), "读取");
        Assert(classFile == "文件内容格式无效：缺少 [End]",
            "班级文件解析异常的中文说明应原样保留：" + classFile);

        string tooLarge = UserErrorText.Describe(
            new InvalidDataException("名单文件过大（超过 32 MB），请拆分后再导入。"), "导入名单");
        Assert(tooLarge.Contains("32 MB") && tooLarge.Contains("请拆分"),
            "名单过大等业务提示应原样保留：" + tooLarge);

        string canceled = UserErrorText.Describe(new OperationCanceledException());
        Assert(canceled.Contains("已取消"), "取消操作应返回明确的中文取消提示：" + canceled);
    }

    private static void UndoNoOpGuards()
    {
        Student original = Student("s1", "张三");
        original.StudentNumber = "001";
        original.Gender = Gender.Male;
        original.Height = 170;
        original.Vision = 5.0;
        original.Group = "一组";
        original.IsLeader = true;
        original.Grade = 90;
        original.Notes = "备注";
        original.CustomProperties["特长"] = "阅读";
        Student copy = Student("s1", "张三");
        StudentFieldCopier.CopyEditableFields(original, copy);
        Assert(!StudentFieldCopier.EditableFieldsDiffer(original, copy),
            "复制后的学生字段应判定为无变化");
        copy.Height = 171;
        Assert(StudentFieldCopier.EditableFieldsDiffer(original, copy),
            "身高变化应判定为有变化");
        copy.Height = 170;
        copy.Vision = double.NaN;
        Assert(StudentFieldCopier.EditableFieldsDiffer(original, copy),
            "视力从已填变为未填应判定为有变化");
        copy.Vision = 5.0;
        copy.CustomProperties["特长"] = "运动";
        Assert(StudentFieldCopier.EditableFieldsDiffer(original, copy),
            "自定义属性值变化应判定为有变化");
        copy.CustomProperties["特长"] = "阅读";
        copy.CustomProperties["额外"] = "保留";
        Assert(!StudentFieldCopier.EditableFieldsDiffer(original, copy),
            "目标额外自定义属性不会被复制删除，应判定为无变化");
        Student nanLeft = Student("n1", "甲");
        Student nanRight = Student("n1", "甲");
        StudentFieldCopier.CopyEditableFields(nanLeft, nanRight);
        Assert(!StudentFieldCopier.EditableFieldsDiffer(nanLeft, nanRight),
            "两侧视力均为未填写 (NaN) 应判定为无变化");
        nanRight.Vision = 4.8;
        Assert(StudentFieldCopier.EditableFieldsDiffer(nanLeft, nanRight),
            "视力从未填写变为已填应判定为有变化");
        Student sourceKey = Student("k1", "乙");
        sourceKey.CustomProperties["Trait"] = "x";
        Student targetKey = Student("k1", "乙");
        targetKey.CustomProperties[" trait "] = "x";
        Assert(!StudentFieldCopier.EditableFieldsDiffer(sourceKey, targetKey),
            "自定义属性键名修剪与忽略大小写后同值应判定为无变化");
        targetKey.CustomProperties[" trait "] = "y";
        Assert(StudentFieldCopier.EditableFieldsDiffer(sourceKey, targetKey),
            "自定义属性键名大小写不同但值不同应判定为有变化");

        BulkEditValues bulk = new()
        {
            SetGender = true, Gender = Gender.Female,
            SetHeight = true, Height = 160,
            SetVision = true, Vision = double.NaN,
            SetGrade = true, Grade = 80,
            SetGroup = true, Group = "二组",
            SetLeader = true, Leader = true
        };
        Student bulkStudent = Student("b1", "李四");
        Assert(bulk.WouldChange(bulkStudent) && bulk.Apply(bulkStudent)
            && bulkStudent.Gender == Gender.Female && bulkStudent.Height == 160
            && double.IsNaN(bulkStudent.Vision) && bulkStudent.Grade == 80
            && bulkStudent.Group == "二组" && bulkStudent.IsLeader,
            "批量修改应正确应用已勾选字段");
        Assert(!bulk.WouldChange(bulkStudent) && !bulk.Apply(bulkStudent),
            "批量修改相同字段值不应判定为有变化");
        BulkEditValues clearGroup = new() { SetGroup = true, Group = null };
        Student ungrouped = Student("b2", "王五");
        Assert(!clearGroup.WouldChange(ungrouped) && !clearGroup.Apply(ungrouped) && ungrouped.Group == "",
            "批量清空本就是空字符串的小组不应判定为有变化");

        Classroom room = new(2, 4);
        Student first = Student("c1", "甲");
        Student second = Student("c2", "乙");
        room.Seats[0, 0].Student = first;
        room.Seats[0, 1].Student = second;
        Assert(UndoChangeGuard.SwapSeatsUnchanged(room.Seats[1, 0], room.Seats[1, 1]),
            "交换两个空座位应判定为无变化");
        Assert(!UndoChangeGuard.SwapSeatsUnchanged(room.Seats[0, 0], room.Seats[0, 1]),
            "交换两名学生应判定为有变化");
        Assert(UndoChangeGuard.SwapSeatsUnchanged(room.Seats[0, 0], room.Seats[0, 0]),
            "同一座位交换应判定为无变化");
        Assert(UndoChangeGuard.AssignStudentUnchanged(room, room.Seats[0, 0], first)
            && !UndoChangeGuard.AssignStudentUnchanged(room, room.Seats[0, 0], second)
            && !UndoChangeGuard.AssignStudentUnchanged(room, room.Seats[1, 0], first)
            && UndoChangeGuard.AssignStudentUnchanged(room, room.Seats[1, 0], null)
            && !UndoChangeGuard.AssignStudentUnchanged(room, room.Seats[0, 0], null),
            "安排学生无变化判定错误");
        room.Seats[1, 1].Student = first;
        Assert(!UndoChangeGuard.AssignStudentUnchanged(room, room.Seats[0, 0], first),
            "同一学生异常重复在两个座位时应视为需要清理的变化");
        room.Seats[1, 1].Student = null;
        Assert(UndoChangeGuard.HasAnySeatedStudent(room), "已有学生入座应判定存在座位占用");
        room.Seats[0, 0].Student = null;
        room.Seats[0, 1].Student = null;
        Assert(!UndoChangeGuard.HasAnySeatedStudent(room), "全部座位为空应判定清空无变化");

        Classroom activeRoom = new(1, 2);
        Assert(UndoChangeGuard.AllSeatsAtActiveState(activeRoom, true)
            && !UndoChangeGuard.AllSeatsAtActiveState(activeRoom, false),
            "全部启用状态下启用应无变化而停用有变化");
        activeRoom.Seats[0, 1].IsActive = false;
        Assert(!UndoChangeGuard.AllSeatsAtActiveState(activeRoom, true),
            "存在停用座位时启用全部应有变化");
        activeRoom.Seats[0, 0].IsActive = false;
        Assert(UndoChangeGuard.AllSeatsAtActiveState(activeRoom, false),
            "全部座位已停用且无学生时停用全部应无变化");
        activeRoom.Seats[0, 1].Student = first;
        Assert(!UndoChangeGuard.AllSeatsAtActiveState(activeRoom, false),
            "停用状态仍残留学生时停用全部应视为有变化");

        Classroom layoutRoom = new(6, 8);
        Assert(UndoChangeGuard.ClassroomLayoutUnchanged(layoutRoom, 6, 8,
            layoutRoom.Direction, layoutRoom.PodiumWidth, layoutRoom.HasDeskmates, layoutRoom.StudentsPerDesk),
            "完全相同布局参数应判定为无变化");
        Assert(!UndoChangeGuard.ClassroomLayoutUnchanged(layoutRoom, 6, 8,
            ClassroomDirection.South, layoutRoom.PodiumWidth, layoutRoom.HasDeskmates, layoutRoom.StudentsPerDesk)
            && !UndoChangeGuard.ClassroomLayoutUnchanged(layoutRoom, 6, 8,
            layoutRoom.Direction, layoutRoom.PodiumWidth, layoutRoom.HasDeskmates, 3)
            && !UndoChangeGuard.ClassroomLayoutUnchanged(layoutRoom, 6, 7,
            layoutRoom.Direction, layoutRoom.PodiumWidth, layoutRoom.HasDeskmates, layoutRoom.StudentsPerDesk),
            "方向/每桌人数/列数变化应判定为有变化");
        Classroom malformedRoom = new(2, 2);
        malformedRoom.DeskmateGroups = [[0]];
        Assert(!UndoChangeGuard.ClassroomLayoutUnchanged(malformedRoom, 2, 2,
            malformedRoom.Direction, malformedRoom.PodiumWidth, malformedRoom.HasDeskmates, malformedRoom.StudentsPerDesk),
            "同桌分组缺少列时应用布局会补齐，应视为有变化");

        Classroom deskRoom = new(2, 4);
        Assert(!UndoChangeGuard.DeskmateToggleUnchanged(deskRoom, 0)
            && UndoChangeGuard.DeskmateToggleUnchanged(deskRoom, 3)
            && UndoChangeGuard.DeskmateResetUnchanged(deskRoom, 2)
            && UndoChangeGuard.DeskmateResetUnchanged(deskRoom, null)
            && !UndoChangeGuard.DeskmateResetUnchanged(deskRoom, 3),
            "同桌切换与默认分组无变化判定错误");
        deskRoom.ToggleDeskmateAdjacent(1);
        Assert(!UndoChangeGuard.DeskmateResetUnchanged(deskRoom, 2),
            "自定义同桌分组恢复默认应判定为有变化");
        deskRoom.HasDeskmates = false;
        Assert(UndoChangeGuard.DeskmateToggleUnchanged(deskRoom, 0),
            "未开启同桌模式时切换同桌应无变化");

        ClassGroup infoClass = new() { Name = "高一(1)班", Grade = "高一", Notes = "原备注" };
        Assert(UndoChangeGuard.ClassInfoUnchanged(infoClass, " 高一(1)班 ", "高一", "原备注")
            && !UndoChangeGuard.ClassInfoUnchanged(infoClass, "高一(2)班", "高一", "原备注")
            && !UndoChangeGuard.ClassInfoUnchanged(infoClass, "高一(1)班", "高二", "原备注")
            && !UndoChangeGuard.ClassInfoUnchanged(infoClass, "高一(1)班", "高一", "新备注")
            && !UndoChangeGuard.ClassInfoUnchanged(infoClass, "高一(1)班", "高一", null),
            "班级信息无变化判定错误");
        SeatingSnapshot snapshot = new() { Name = "快照 A" };
        Assert(UndoChangeGuard.SnapshotRenameUnchanged(snapshot, "快照 A")
            && !UndoChangeGuard.SnapshotRenameUnchanged(snapshot, "快照 B"),
            "快照重命名无变化判定错误");

        Student fixedStudent = Student("f1", "固定生");
        Seat fixedSeat = new(1, 2, true);
        SeatingRule fixedRule = new(RuleType.FixedPosition, "固定位置")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [fixedStudent.Id],
            IsEnabled = true
        };
        fixedRule.TargetRow = 1;
        fixedRule.TargetColumn = 2;
        Assert(UndoChangeGuard.FixedPositionRuleAlreadyMatches(fixedRule, fixedStudent, fixedSeat),
            "同学生同座位已启用固定规则应判定为无变化");
        fixedRule.IsEnabled = false;
        Assert(!UndoChangeGuard.FixedPositionRuleAlreadyMatches(fixedRule, fixedStudent, fixedSeat),
            "已禁用固定规则重新固定应判定为有变化");
        fixedRule.IsEnabled = true;
        fixedRule.TargetColumn = 1;
        Assert(!UndoChangeGuard.FixedPositionRuleAlreadyMatches(fixedRule, fixedStudent, fixedSeat),
            "固定目标座位不同应判定为有变化");
        fixedRule.TargetColumn = 2;
        fixedRule.StudentIds.Add("other");
        Assert(!UndoChangeGuard.FixedPositionRuleAlreadyMatches(fixedRule, fixedStudent, fixedSeat),
            "多人固定规则需拆分重写应判定为有变化");

        SeatingRule enabledRule = new(RuleType.FixedPosition, "规则1") { IsEnabled = true };
        SeatingRule disabledRule = new(RuleType.FixedPosition, "规则2") { IsEnabled = false };
        Assert(UndoChangeGuard.RulesAlreadyAtEnabledState(new List<SeatingRule> { enabledRule }, true)
            && !UndoChangeGuard.RulesAlreadyAtEnabledState(new List<SeatingRule> { enabledRule }, false)
            && !UndoChangeGuard.RulesAlreadyAtEnabledState(new List<SeatingRule> { enabledRule, disabledRule }, true)
            && !UndoChangeGuard.RulesAlreadyAtEnabledState(new List<SeatingRule>(), true),
            "规则批量启停无变化判定错误");

        ClassGroup ruleClass = new();
        SeatingRule composite = new(RuleType.CompositeAnd, "规则组") { IsComposite = true };
        SeatingRule child = new(RuleType.FixedPosition, "子规则") { Usage = RuleUsage.SubRuleOnly };
        ruleClass.Rules.Add(composite);
        ruleClass.Rules.Add(child);
        composite.ChildRuleIds = [child.Id];
        Assert(!UndoChangeGuard.RuleAlreadyStandalone(ruleClass, child),
            "仍被规则组引用的子规则不应判定为独立规则");
        child.Usage = RuleUsage.Standalone;
        Assert(!UndoChangeGuard.RuleAlreadyStandalone(ruleClass, child),
            "仍被规则组引用时即使 Usage 独立也需清理关系");
        composite.ChildRuleIds.Clear();
        Assert(UndoChangeGuard.RuleAlreadyStandalone(ruleClass, child)
            && !UndoChangeGuard.RuleAlreadyStandalone(null, child),
            "独立规则无变化判定错误");

        List<Student> groupStudents = [Student("g1", "甲"), Student("g2", "乙")];
        groupStudents[0].IsLeader = true;
        groupStudents[1].IsLeader = true;
        groupStudents[0].Group = "一组";
        groupStudents[1].Group = "一组";
        Assert(!UndoChangeGuard.AnyLeaderStateChange(groupStudents, true)
            && UndoChangeGuard.AnyLeaderStateChange(groupStudents, false)
            && !UndoChangeGuard.AnyGroupChange(groupStudents, "一组")
            && UndoChangeGuard.AnyGroupChange(groupStudents, "二组"),
            "班干部与小组批量操作无变化判定错误");
    }

    private static void RuleSaveUnchangedGuardMatchesEditorSemantics()
    {
        SeatingRule child = new(RuleType.SameRowRequired, "子规则")
        {
            Id = "rule-child",
            Usage = RuleUsage.SubRuleOnly,
            FolderId = "folder-1"
        };
        SeatingRule standalone = new(RuleType.SameRowRequired, "独立规则") { Id = "rule-alone" };
        SeatingRule outsider = new(RuleType.SameDeskmateAsPrev, "同桌规则") { Id = "rule-outsider" };
        SeatingRule parent = new(RuleType.CompositeAnd, "上级规则组")
        {
            Id = "rule-parent",
            IsComposite = true,
            ChildRuleIds = [child.Id]
        };
        List<SeatingRule> rules = [child, standalone, outsider, parent];
        List<SeatingRule> noParents = [];
        List<SeatingRule> parentList = [parent];

        Assert(UndoChangeGuard.RuleSaveUnchanged(rules, child, RuleTree.CloneRule(child), noParents),
            "字段完全一致的规则保存应判定为无变化，不压空撤销步");

        SeatingRule lostFolder = RuleTree.CloneRule(child);
        lostFolder.FolderId = null;
        Assert(!UndoChangeGuard.RuleSaveUnchanged(rules, child, lostFolder, noParents),
            "草稿丢失规则架归属会把规则甩回根目录，必须按有变化处理");

        SeatingRule renamed = RuleTree.CloneRule(child);
        renamed.Name = "改了名称";
        SeatingRule reprioritized = RuleTree.CloneRule(child);
        reprioritized.Priority = RulePriority.High;
        SeatingRule reparametrized = RuleTree.CloneRule(child);
        reparametrized.Parameters["guardKey"] = "1";
        SeatingRule reorderedStudents = RuleTree.CloneRule(child);
        reorderedStudents.StudentIds = ["s2", "s1"];
        SeatingRule flipped = RuleTree.CloneRule(child);
        flipped.IsEnabled = false;
        Assert(!UndoChangeGuard.RuleSaveUnchanged(rules, child, renamed, noParents)
            && !UndoChangeGuard.RuleSaveUnchanged(rules, child, reprioritized, noParents)
            && !UndoChangeGuard.RuleSaveUnchanged(rules, child, reparametrized, noParents)
            && !UndoChangeGuard.RuleSaveUnchanged(rules, child, reorderedStudents, noParents)
            && !UndoChangeGuard.RuleSaveUnchanged(rules, child, flipped, noParents),
            "名称/优先级/参数/名单顺序/启停变化都应判定为有变化");

        SeatingRule aloneClone = RuleTree.CloneRule(standalone);
        Assert(!UndoChangeGuard.RuleSaveUnchanged(rules, standalone, aloneClone, parentList),
            "独立生效仍挂在上级规则组下时保存会摘除引用，不能按无变化处理");
        Assert(UndoChangeGuard.RuleSaveUnchanged(rules, standalone, RuleTree.CloneRule(standalone), noParents),
            "已独立且确无上级引用时应判定为无变化");

        SeatingRule cleanGroup = new(RuleType.CompositeAnd, "规则组")
        {
            Id = "group-clean",
            IsComposite = true,
            ChildRuleIds = [child.Id]
        };
        SeatingRule dirtyGroup = new(RuleType.CompositeAnd, "规则组")
        {
            Id = "group-dirty",
            IsComposite = true,
            ChildRuleIds = [child.Id, outsider.Id]
        };
        Assert(UndoChangeGuard.RuleSaveUnchanged(rules, cleanGroup, RuleTree.CloneRule(cleanGroup), noParents),
            "子规则参与方式已一致时规则组保存应判定为无变化");
        Assert(!UndoChangeGuard.RuleSaveUnchanged(rules, dirtyGroup, RuleTree.CloneRule(dirtyGroup), noParents),
            "子规则仍需改为“仅作为子规则生效”时应判定为有变化");

        Assert(!UndoChangeGuard.RuleSaveUnchanged(rules, null, RuleTree.CloneRule(child), noParents)
            && !UndoChangeGuard.RuleSaveUnchanged(rules, child, null, noParents),
            "缺少活规则或草稿（新建规则）必须按有变化处理，不能漏压撤销");
    }

    private static void LayoutInputFallbackMatchesCurrent()
    {
        Assert(LayoutInputResolver.Resolve(double.NaN, 4) == 4
            && LayoutInputResolver.Resolve(double.PositiveInfinity, 8) == 8
            && LayoutInputResolver.Resolve(double.NegativeInfinity, 2) == 2,
            "清空或非法数值框输入必须回退到当前已应用布局的值");
        Assert(LayoutInputResolver.Resolve(7.0, 4) == 7
            && LayoutInputResolver.Resolve(3.5, 4) == 4
            && LayoutInputResolver.Resolve(0.0, 4) == 0,
            "有效数值应按既有四舍五入口径解析，不能被回退值覆盖");
    }

    private static void GroupLeaderRangeListNormalizesSyntax()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲"); a.Group = "一组"; a.IsLeader = true;
        var b = Student("b", "乙"); b.Group = "二组";
        var c = Student("c", "丙"); c.Group = "一组";
        var d = Student("d", "丁"); d.Group = "二组";
        List<Student> students = [a, b, c, d];
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[1, 0].Student = c;
        room.Seats[1, 1].Student = d;

        // 第一列一组有干部，第二列二组没有干部；多排/多列列表使用全角数字与全角逗号时
        // 应与半角写法一样逐列划分区域并判为未满足，不能被解析成空区域而静默满足。
        SeatingRule MakeLeaderRule(SeatRangeType range, string value)
        {
            var rule = new SeatingRule(RuleType.GroupLeaderRequired, "多区域干部-" + range)
            {
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Hard,
                SeatRange = range,
                SeatRangeValue = value
            };
            rule.SetParam(SeatingRule.ParamKeys.N, 1);
            return rule;
        }

        foreach ((SeatRangeType range, string fullWidth, string ascii) in new[]
        {
            (SeatRangeType.RowList, "１，２", "1,2"),
            (SeatRangeType.ColumnList, "１，２", "1,2")
        })
        {
            SeatingRule full = MakeLeaderRule(range, fullWidth);
            SeatingRule half = MakeLeaderRule(range, ascii);
            var engine = new RuleEngine(room, students, [full, half]);
            Assert(!engine.EvaluateRule(full) && !engine.EvaluateRule(half),
                "多区域干部规则应检出无干部区域：" + range);
            Assert(engine.GetRulePenalty(full) > 0 && Math.Abs(engine.GetRulePenalty(full) - engine.GetRulePenalty(half)) < 1e-9,
                "全角多区域输入与半角写法的评分不一致：" + range);
            RuleAnalysis analysis = engine.AnalyzeRule(full);
            Assert(analysis.IsScored && !analysis.IsSatisfied && analysis.Deviation > 0
                && analysis.Seats.Count > 0,
                "全角多区域干部规则的违规定位缺失：" + range);
        }
    }

    private static void ByAreaDiagnosisAvoidsStaticConflict()
    {
        // 动态区域硬规则本身可行（求解器已通过），诊断不得按“作用于全班”误报确定冲突或容量不足。
        var room = new Classroom(3, 1);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = a;
        room.Seats[2, 0].Student = b;
        var rule = new SeatingRule(RuleType.MustInSeatRange, "前两排学生坐第一排")
        {
            Id = "byarea-diagnosis",
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前2排",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var solver = new SeatingSolver(room, [a, b], [rule])
        {
            Strength = SolveStrength.Low,
            MaxSeconds = 1,
            Seed = 20261126
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "动态ByArea硬规则应可求解：" + result.Message);
        var cls = new ClassGroup { Classroom = room };
        cls.Students.AddRange([a, b]);
        cls.Rules.Add(rule);
        List<string> diagnosis = SeatingDiagnosis.Build(result, cls, false);
        Assert(!diagnosis.Any(message => message.StartsWith("确定无法同时满足")
                || message.Contains("有效座位只有")),
            "动态ByArea硬规则被诊断误报为确定冲突：" + string.Join(" | ", diagnosis));

        // 停用座位上的学生不参与按区域选择器的正反关系判定，诊断不得据此误报互相矛盾。
        var paused = new Classroom(1, 2);
        var p = Student("p", "丙");
        var q = Student("q", "丁");
        paused.Seats[0, 0].Student = p;
        paused.Seats[0, 1].Student = q;
        paused.Seats[0, 1].IsActive = false;
        var sameRow = new SeatingRule(RuleType.SameRowRequired, "区域同排")
        {
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前1排",
            Priority = RulePriority.Hard
        };
        var forbidRow = new SeatingRule(RuleType.SameRowForbidden, "区域禁同排")
        {
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前1排",
            Priority = RulePriority.Hard
        };
        var pausedCls = new ClassGroup { Classroom = paused };
        pausedCls.Students.AddRange([p, q]);
        pausedCls.Rules.AddRange([sameRow, forbidRow]);
        List<string> pausedDiagnosis = SeatingDiagnosis.Build(new SeatingResult(), pausedCls, false);
        Assert(!pausedDiagnosis.Any(message => message.Contains("互相矛盾")),
            "停用座位学生被诊断计入按区域正反矛盾：" + string.Join(" | ", pausedDiagnosis));
    }

    private static void HistoryIssueDescriptionMatchesInactiveSeatSemantics()
    {
        var room = new Classroom(2, 1);
        var a = Student("a", "甲");
        room.Seats[1, 0].Student = a;
        var snap = new SeatingSnapshot
        {
            Id = "history-inactive-seat",
            Name = "历史停用后排",
            Rows = 2,
            Columns = 1,
            InactiveSeats = [1]
        };
        snap.Assignments.Add(Pair("a", 1, 0));

        var compensation = new SeatingRule(RuleType.RowCompensation, "后排补偿")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Medium,
            HistoryCompareCount = 1
        };
        compensation.SetParam(SeatingRule.ParamKeys.N, 1);
        var consecutive = new SeatingRule(RuleType.NotConsecutiveInSeatRange, "范围连续")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Medium,
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "1"
        };
        consecutive.SetParam(SeatingRule.ParamKeys.Count, 1);

        var engine = new RuleEngine(room, [a], [compensation, consecutive]);
        engine.SetHistorySnapshots([snap]);
        Assert(engine.EvaluateRule(compensation) && engine.EvaluateRule(consecutive),
            "历史停用座位上的记录不应触发补偿或连续违规");
        RuleAnalysis compAnalysis = engine.AnalyzeRule(compensation);
        Assert(compAnalysis.IsSatisfied && compAnalysis.EvaluatedCount == 0
            && compAnalysis.IssueCount == 0 && compAnalysis.Seats.Count == 0,
            "后排补偿诊断仍把历史停用座位计入违规：evaluated=" + compAnalysis.EvaluatedCount
            + " issue=" + compAnalysis.IssueCount + " seats=" + compAnalysis.Seats.Count);
        RuleAnalysis consecAnalysis = engine.AnalyzeRule(consecutive);
        Assert(consecAnalysis.IsSatisfied && consecAnalysis.EvaluatedCount == 1
            && consecAnalysis.IssueCount == 0 && consecAnalysis.Seats.Count == 0,
            "范围连续诊断仍把历史停用座位计入违规：evaluated=" + consecAnalysis.EvaluatedCount
            + " issue=" + consecAnalysis.IssueCount + " seats=" + consecAnalysis.Seats.Count);
    }

    private static int ProfileStudentList()
    {
        foreach (int count in new[] { 300, 3600 })
        {
            List<Student> students = new(count);
            for (int i = 0; i < count; i++)
            {
                Student student = Student("s" + i, "学生" + i.ToString("0000"));
                student.StudentNumber = (i + 1).ToString();
                student.Group = "第" + (i % 8 + 1) + "组";
                students.Add(student);
            }
            Dictionary<string, string> seats = [];
            for (int i = 0; i < Math.Min(count, 48); i++)
                seats[students[i].Id] = (i / 12 + 1) + "排" + (i % 12 + 1) + "列";

            StudentRowProjection.Build(students, seats, new object());
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long allocatedBefore = GC.GetAllocatedBytesForCurrentThread();
            const int runs = 10;
            Stopwatch sw = Stopwatch.StartNew();
            List<StudentRowData> rows = null;
            for (int r = 0; r < runs; r++)
                rows = StudentRowProjection.Build(students, seats, null);
            sw.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - allocatedBefore;
            Console.WriteLine("学生列表行模型投影 count=" + count
                + " runs=" + runs
                + " avg=" + (sw.Elapsed.TotalMilliseconds / runs).ToString("0.000",
                    System.Globalization.CultureInfo.InvariantCulture) + " ms"
                + " allocated/run≈" + ((allocated / runs) / 1024.0).ToString("0.0",
                    System.Globalization.CultureInfo.InvariantCulture) + " KiB"
                + " rows=" + (rows?.Count ?? 0));
        }
        return 0;
    }

    private static void DiagnosisIgnoresDisabledCompositeChildren()
    {
        var cls = new ClassGroup { Classroom = new Classroom(2, 3) };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        cls.Students.Add(a);
        cls.Students.Add(b);
        var childRow = new SeatingRule(RuleType.SameRowRequired, "同排要求")
        {
            Id = "child-row", StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"],
            Usage = RuleUsage.SubRuleOnly, IsEnabled = true
        };
        var childMissing = new SeatingRule(RuleType.MustBeFrontRow, "缺学生")
        {
            Id = "child-missing", StudentSelector = StudentSelectorType.Individual, StudentIds = ["missing"],
            Usage = RuleUsage.SubRuleOnly, IsEnabled = true
        };
        var disabledGroup = new SeatingRule(RuleType.CompositeAnd, "已停用规则组")
        {
            Id = "group", IsComposite = true, IsEnabled = false,
            ChildRuleIds = ["child-row", "child-missing"]
        };
        var forbiddenRow = new SeatingRule(RuleType.SameRowForbidden, "不同排")
        {
            Id = "neg-row", StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"]
        };
        cls.Rules.AddRange([childRow, childMissing, disabledGroup, forbiddenRow]);
        List<string> messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(!messages.Any(m => m.Contains("互相矛盾")), "停用规则组内的子规则仍被诊断为矛盾");
        Assert(!messages.Any(m => m.Contains("已不存在")), "停用规则组内的子规则仍被诊断为学生缺失");
    }

    private static void CompositeCycleAndFolderNormalize()
    {
        string path = TempFile("cycle-normalize.seat");
        var cls = new ClassGroup { Classroom = new Classroom(2, 2) };
        cls.Students.Add(Student("a", "甲"));
        cls.Students.Add(Student("b", "乙"));
        var groupA = new SeatingRule(RuleType.CompositeAnd, "组A")
        {
            Id = "A", IsComposite = true, CompositeOp = CompositeOperator.And,
            Priority = RulePriority.Hard
        };
        var groupB = new SeatingRule(RuleType.CompositeAnd, "组B")
        {
            Id = "B", IsComposite = true, CompositeOp = CompositeOperator.And
        };
        groupA.ChildRuleIds = ["B"];
        groupB.ChildRuleIds = ["A"];
        cls.Rules.Add(groupA);
        cls.Rules.Add(groupB);
        cls.RuleFolders.Add(new RuleFolder { Id = "f1", Name = "架1", ParentId = "f2" });
        cls.RuleFolders.Add(new RuleFolder { Id = "f2", Name = "架2", ParentId = "f1" });
        ClassFileService.Save(cls, path);

        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.LoadWarnings.Any(w => w.Contains("循环引用")),
            "组合规则循环引用未产生警告");
        Assert(loaded.Rules.Any(r => r.HasInvalidCompositeReferences),
            "循环组合规则未标记引用损坏（失败关闭）");
        Assert(!loaded.Rules.All(r => r.Usage == RuleUsage.SubRuleOnly),
            "循环环内规则全部被标记为仅子规则，顶层评价会静默跳过");
        var engine = new RuleEngine(loaded.Classroom, loaded.Students, loaded.Rules);
        Assert(loaded.Rules.Any(r => engine.IsStandaloneRule(r)),
            "循环组合规则没有任何顶层入口");
        engine.EvaluateAllRules(out int hardSatisfied, out int hardTotal, out _, out _, out _);
        Assert(hardTotal >= 1 && hardSatisfied == 0,
            "损坏的循环硬性规则组未按未满足计入统计：" + hardSatisfied + "/" + hardTotal);

        Assert(loaded.LoadWarnings.Any(w => w.Contains("规则架") && w.Contains("循环")),
            "规则架父子循环未产生警告");
        Assert(loaded.RuleFolders.All(f => string.IsNullOrEmpty(f.ParentId)
                || loaded.RuleFolders.Count(p => p.Id == f.ParentId) == 1),
            "规则架存在重复/悬空父级");
        Assert(loaded.RuleFolders.Any(f => string.IsNullOrEmpty(f.ParentId)),
            "规则架循环断开后缺少顶层规则架");
    }

    private static void KnuthSamplingCountsDeadEnds()
    {
        // 12 座 12 人：11 人只能坐 0..10，1 人只能坐 0 或 11，真实方案数 = 11!。
        // Knuth 采样有一半走不通，旧实现丢弃 0 样本会把结果高估约 2 倍。
        List<List<int>> domains = [];
        for (int i = 0; i < 11; i++) domains.Add([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);
        domains.Add([0, 11]);
        SolutionSpaceEstimate estimate = SolutionSpaceEstimator.Estimate(domains, 12, new Random(12345));
        double expected = Math.Log10(39916800); // 11!
        Assert(estimate.Success && estimate.Feasible && !estimate.Exact, "该场景应走采样估算");
        Assert(Math.Abs(estimate.Log10Count - expected) < 0.2,
            "采样估计受死路样本影响偏离 11!：expected 10^" + expected.ToString("0.000")
            + "，actual 10^" + estimate.Log10Count.ToString("0.000"));
    }

    private static void CustomConditionPropertyWithSpaces()
    {
        var student = Student("a", "甲");
        student.CustomProperties["数学 成绩"] = "90";
        student.CustomProperties["Math Score"] = "85";
        Assert(StudentCondition.TryParse("数学 成绩 >= 80", out StudentCondition chinese, out string e1),
            "含空格中文属性条件解析失败：" + e1);
        Assert(chinese.IsMatch(student), "含空格中文自定义属性无法被条件匹配");
        Assert(StudentCondition.TryParse("MathScore >= 80", out StudentCondition english, out string e2),
            "去空格英文属性条件解析失败：" + e2);
        Assert(english.IsMatch(student), "英文自定义属性去空格后无法匹配含空格属性名");
    }

    private static void VisionStringParseStrict()
    {
        Assert(double.IsNaN(VisionHelper.Parse("0", double.NaN)),
            "字符串视力 0 不应被钳位成 3.0");
        Assert(double.IsNaN(VisionHelper.Parse("-1", double.NaN)),
            "负数字符串视力不应被钳位成 3.0");
        Assert(double.IsNaN(VisionHelper.Parse("9.9", double.NaN)),
            "超出 5.3 的字符串视力不应被钳位成 5.3");
        Assert(Math.Abs(VisionHelper.Parse("2.0", double.NaN) - 5.3) < 0.001,
            "合法旧写法 2.0 仍应换算为 5.3");

        string path = TempFile("vision-strict.seat");
        var cls = new ClassGroup { Classroom = new Classroom(2, 2) };
        var a = Student("a", "甲");
        a.Height = 160; a.Vision = 4.9; a.Grade = 80;
        var b = Student("b", "乙");
        b.Height = 165; b.Vision = 5.0; b.Grade = 85;
        cls.Students.Add(a);
        cls.Students.Add(b);
        ClassFileService.Save(cls, path);
        string text = File.ReadAllText(path);
        text = text.Replace("|4.9|", "|0|").Replace("|5.0|", "|9.9|");
        File.WriteAllText(path, text);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Students.All(s => !s.HasVision && double.IsNaN(s.Vision)),
            "损坏的视力字段未按未填写加载，仍被钳位参与规则");
    }

    private static void GenderSelectorCaseInsensitive()
    {
        var male = Student("m", "男"); male.Gender = Gender.Male;
        var female = Student("f", "女"); female.Gender = Gender.Female;
        var other = Student("o", "其他"); other.Gender = Gender.Other;
        SeatingRule Make(string value)
        {
            return new SeatingRule(RuleType.MustBeFrontRow, "按性别")
            {
                StudentSelector = StudentSelectorType.ByGender,
                StudentSelectorValue = value
            };
        }
        Assert(Make("male").IsStudentMatch(male) && Make("MALE").IsStudentMatch(male),
            "按性别选择器未忽略大小写");
        Assert(Make("female").IsStudentMatch(female), "Female 未匹配女生");
        Assert(Make("other").IsStudentMatch(other) && Make("其他").IsStudentMatch(other),
            "按性别选择器无法匹配“其他”");
        Assert(!Make("male").IsStudentMatch(female), "男生选择器误匹配女生");
    }

    private static void IdsWithCommaRoundTrip()
    {
        string path = TempFile("comma-ids.seat");
        var cls = new ClassGroup { Classroom = new Classroom(2, 2) };
        var s = Student("a,b", "甲");
        cls.Students.Add(s);
        var child = new SeatingRule(RuleType.MustBeFrontRow, "子规则")
        {
            Id = "r,1", StudentSelector = StudentSelectorType.Individual, StudentIds = ["a,b"]
        };
        var parent = new SeatingRule(RuleType.CompositeAnd, "组")
        {
            Id = "p,2", IsComposite = true, ChildRuleIds = ["r,1"]
        };
        cls.Rules.Add(child);
        cls.Rules.Add(parent);
        ClassFileService.Save(cls, path);

        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Students.Single().Id == "a,b", "含逗号学生 ID 往返丢失");
        SeatingRule loadedChild = loaded.Rules.Single(r => r.Name == "子规则");
        SeatingRule loadedParent = loaded.Rules.Single(r => r.Name == "组");
        Assert(loadedChild.Id == "r,1" && loadedChild.StudentIds.SequenceEqual(new[] { "a,b" }),
            "规则学生引用含逗号时被拆分：" + string.Join("|", loadedChild.StudentIds));
        Assert(loadedParent.ChildRuleIds.SequenceEqual(new[] { "r,1" }),
            "组合子规则 ID 含逗号时被拆分：" + string.Join("|", loadedParent.ChildRuleIds));
        Assert(!loaded.LoadWarnings.Any(w => w.Contains("无效") || w.Contains("不存在")),
            "含逗号 ID 往返产生了引用清理警告");
    }

    private static void ConsecutiveHistoryOrderedByCreateTime()
    {
        var cls = new ClassGroup { Classroom = new Classroom(3, 2) };
        var a = Student("a", "甲");
        cls.Students.Add(a);
        cls.Classroom.Seats[2, 0].Student = a;
        DateTime baseTime = new DateTime(2026, 1, 1);
        SeatingSnapshot Make(string name, int day, int row)
        {
            var snap = new SeatingSnapshot { Name = name, CreateTime = baseTime.AddDays(day), Rows = 3, Columns = 2 };
            snap.Assignments.Add(Pair("a", row, 0));
            return snap;
        }
        var oldest = Make("旧", 0, 2);   // 最后一排
        var middle = Make("中", 1, 2);   // 最后一排
        var newest = Make("新", 2, 0);   // 最新一轮不在最后一排

        var backRule = new SeatingRule(RuleType.NotBackRowConsecutive, "后排连续")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"]
        };
        backRule.SetParam(SeatingRule.ParamKeys.N, "2");
        var engine = new RuleEngine(cls.Classroom, cls.Students, [backRule]);
        engine.SetHistorySnapshots([oldest, middle, newest]);
        Assert(engine.EvaluateRule(backRule), "连续规则按列表旧顺序误取到最旧两轮快照");

        var rangeRule = new SeatingRule(RuleType.NotConsecutiveInSeatRange, "范围连续")
        {
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            SeatRange = SeatRangeType.BackRows, SeatRangeValue = "1"
        };
        rangeRule.SetParam(SeatingRule.ParamKeys.Count, "2");
        var rangeEngine = new RuleEngine(cls.Classroom, cls.Students, [rangeRule]);
        rangeEngine.SetHistorySnapshots([oldest, middle, newest]);
        Assert(rangeEngine.EvaluateRule(rangeRule), "范围连续规则未按创建时间取最新历史");
    }

    private static void FairnessSingleRowNoDoubleCount()
    {
        var room = new Classroom(1, 3);
        var a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        var snap = new SeatingSnapshot { Rows = 1, Columns = 3 };
        snap.Assignments.Add(Pair("a", 0, 0));
        StudentFairness fairness = FairnessAnalyzer.Analyze(room, [a], [snap]).Single();
        Assert(fairness.FrontCount == 1 && fairness.BackCount == 0,
            "单排快照同时计入前排与后排：前=" + fairness.FrontCount + " 后=" + fairness.BackCount);
        Assert(fairness.ConsecutiveFront == 2 && fairness.ConsecutiveBack == 0,
            "单排连续前后排次数错误：前=" + fairness.ConsecutiveFront + " 后=" + fairness.ConsecutiveBack);
        Assert(fairness.SeatRepeatCount == 1 && fairness.Samples == 1,
            "单排同座重复/样本统计错误：repeat=" + fairness.SeatRepeatCount + " samples=" + fairness.Samples);
    }

    private static void CsvStrayQuoteDoesNotSwallowColumns()
    {
        string csv = "姓名,性别,备注,小组\r\n"
            + "张三,男,备注\"重要,三组\r\n"
            + "李四,女,\"未闭合,二组\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 2, "CSV 记录数错误：" + rows.Count);
        Assert(rows[0].Error == null && rows[0].Student.Group == "三组"
            && rows[0].Student.Notes.Contains("\""),
            "字段中间孤立引号吞掉了后续列：" + (rows[0].Student == null ? "" : rows[0].Student.Group));
        Assert(rows[1].Student.Group == "二组"
            && rows[1].Warnings.Any(w => w.Contains("引号")),
            "未闭合引用字段未按普通文本解析保列");
    }

    private static void LibrarySpacedKeysTrimmed()
    {
        string path = TempFile("library-spaced.seat");
        File.WriteAllText(path,
            "CLSSEAT 3\n\n[Class]\nName = 空格班\nGrade = 七年级\n\n"
            + "[Classroom]\nRows = 6\nColumns = 8\n\n[End]\n");
        LibraryItem item = ClassLibraryService.ReadInfo(path, false);
        Assert(item.ClassName == "空格班" && item.Grade == "七年级",
            "班级库未读取带空格的键值：name=" + item.ClassName + " grade=" + item.Grade);
        Assert(item.Rows == 6 && item.Columns == 8,
            "班级库未读取带空格的布局键值：" + item.Rows + "×" + item.Columns);
    }

    private static void DiagnosisDistanceBoundsSameStudents()
    {
        var cls = new ClassGroup { Classroom = new Classroom(3, 2) };
        foreach (string id in new[] { "a", "b", "c", "d" })
            cls.Students.Add(Student(id, "学生" + id));
        var lower = new SeatingRule(RuleType.DistanceAtLeast, "甲乙远离")
        {
            Priority = RulePriority.Hard, StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        lower.SetParam(SeatingRule.ParamKeys.Distance, "5");
        var upperOther = new SeatingRule(RuleType.DistanceAtMost, "丙丁靠近")
        {
            Priority = RulePriority.Hard, StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["c", "d"]
        };
        upperOther.SetParam(SeatingRule.ParamKeys.Distance, "3");
        cls.Rules.Add(lower);
        cls.Rules.Add(upperOther);
        List<string> messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(!messages.Any(m => m.Contains("不存在同时满足的座位组合")),
            "不同学生组的距离上下限被误判为矛盾：" + string.Join(" | ", messages));

        var upperSame = new SeatingRule(RuleType.DistanceAtMost, "甲乙靠近")
        {
            Priority = RulePriority.Hard, StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"]
        };
        upperSame.SetParam(SeatingRule.ParamKeys.Distance, "3");
        cls.Rules.Remove(upperOther);
        cls.Rules.Add(upperSame);
        messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(messages.Any(m => m.Contains("距离下限 5") && m.Contains("不存在同时满足的座位组合")),
            "同一对学生的距离上下限矛盾未被诊断：" + string.Join(" | ", messages));
    }

    private static void RuleCloneSubtreeIndependent()
    {
        var root = new SeatingRule(RuleType.CompositeAnd, "根规则组")
        {
            Id = "root", IsComposite = true, ChildRuleIds = ["child"], Usage = RuleUsage.Standalone
        };
        var child = new SeatingRule(RuleType.GradeStratification, "子规则")
        {
            Id = "child", IsComposite = true, ChildRuleIds = ["leaf"], Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.High
        };
        child.SetParam(SeatingRule.ParamKeys.Tiers, 4);
        var leaf = new SeatingRule(RuleType.HeightSort, "叶规则")
        {
            Id = "leaf", Usage = RuleUsage.SubRuleOnly
        };
        List<SeatingRule> rules = [root, child, leaf];
        List<SeatingRule> clones = RuleTree.CloneSubtree(rules, root);
        Assert(clones.Count == 3, "子规则树深拷贝数量错误：" + clones.Count);
        SeatingRule rootCopy = clones[0];
        SeatingRule childCopy = clones[1];
        SeatingRule leafCopy = clones[2];
        Assert(rootCopy.Id != "root" && childCopy.Id != "child" && leafCopy.Id != "leaf",
            "深拷贝未重新分配规则 Id");
        Assert(rootCopy.Id != childCopy.Id && childCopy.Id != leafCopy.Id && rootCopy.Id != leafCopy.Id,
            "深拷贝 Id 出现重复");
        Assert(rootCopy.Name == "根规则组 副本" && rootCopy.Usage == RuleUsage.Standalone,
            "根副本名称或参与方式错误：" + rootCopy.Name + "/" + rootCopy.Usage);
        Assert(childCopy.Usage == RuleUsage.SubRuleOnly && leafCopy.Usage == RuleUsage.SubRuleOnly,
            "子规则副本应为仅子规则生效");
        Assert(rootCopy.ChildRuleIds.Count == 1 && rootCopy.ChildRuleIds[0] == childCopy.Id,
            "根副本未把子规则引用映射到新 Id");
        Assert(childCopy.ChildRuleIds.Count == 1 && childCopy.ChildRuleIds[0] == leafCopy.Id,
            "子规则副本未把孙规则引用映射到新 Id");
        Assert(childCopy.GetParamInt(SeatingRule.ParamKeys.Tiers, 0) == 4,
            "深拷贝未复制规则参数");
        childCopy.SetParam(SeatingRule.ParamKeys.Tiers, 7);
        Assert(child.GetParamInt(SeatingRule.ParamKeys.Tiers, 0) == 4,
            "修改副本参数影响了原规则");
        Assert(rootCopy.Priority == root.Priority && childCopy.Priority == child.Priority
            && leafCopy.Priority == leaf.Priority,
            "副本优先级应与源规则一致");

        var cycleA = new SeatingRule(RuleType.CompositeAnd, "环A")
        {
            Id = "cycleA", IsComposite = true, ChildRuleIds = ["cycleB"]
        };
        var cycleB = new SeatingRule(RuleType.CompositeAnd, "环B")
        {
            Id = "cycleB", IsComposite = true, ChildRuleIds = ["cycleA"]
        };
        List<SeatingRule> cycleClones = RuleTree.CloneSubtree([cycleA, cycleB], cycleA);
        Assert(cycleClones.Count == 2, "循环引用子树深拷贝未终止或数量错误");
        Assert(cycleClones[0].ChildRuleIds.Contains(cycleClones[1].Id)
            && cycleClones[1].ChildRuleIds.Contains(cycleClones[0].Id),
            "循环子树副本引用映射不完整");

        // 仅设置组合 RuleType 而 IsComposite=false 的对象，引擎/目录都按规则组处理，
        // 深拷贝也必须连同子规则一起复制并重映射，不能只复制外壳。
        Assert(RuleTree.IsCompositeRule(cycleA) && !RuleTree.IsCompositeRule(leaf) && !RuleTree.IsCompositeRule(null),
            "RuleTree.IsCompositeRule 口径异常");
        var typeOnlyRoot = new SeatingRule(RuleType.CompositeOr, "仅类型组合")
        {
            Id = "type-only-root", IsComposite = false, ChildRuleIds = ["type-only-child"]
        };
        var typeOnlyChild = new SeatingRule(RuleType.MustInSeatRange, "仅类型组合子规则")
        {
            Id = "type-only-child", Usage = RuleUsage.SubRuleOnly
        };
        Assert(RuleTree.IsCompositeRule(typeOnlyRoot), "仅类型为组合的规则未被识别为规则组");
        List<SeatingRule> typeOnlyClones = RuleTree.CloneSubtree([typeOnlyRoot, typeOnlyChild], typeOnlyRoot);
        Assert(typeOnlyClones.Count == 2
            && typeOnlyClones[0].RuleType == RuleType.CompositeOr
            && typeOnlyClones[0].ChildRuleIds.Count == 1
            && typeOnlyClones[0].ChildRuleIds[0] == typeOnlyClones[1].Id
            && typeOnlyClones[1].Usage == RuleUsage.SubRuleOnly,
            "仅类型为组合的规则组深拷贝未包含/重映射子规则");
    }

    private static void SnapshotQueryFilterAndSort()
    {
        // 显式给出创建时间并按“新→旧”排列（`ClassGroup.AddSnapshot` 用 Insert(0, …) 存储，
        // CurrentSnapshotIndex 以 0 为最新）：不依赖构造函数里的 DateTime.Now，
        // 使“默认按时间降序”与“列表原序”在这份常规数据上等价。
        List<SeatingSnapshot> snapshots =
        [
            new SeatingSnapshot
            {
                Name = "期中 优", Description = "硬全过", CreateTime = new DateTime(2026, 12, 5, 16, 0, 0),
                HardTotal = 2, HardSatisfied = 2, SoftTotal = 4, SoftSatisfied = 4, TotalScore = 10
            },
            new SeatingSnapshot
            {
                Name = "期中 差", Description = "有硬违规", CreateTime = new DateTime(2026, 12, 4, 15, 0, 0),
                HardTotal = 2, HardSatisfied = 1, SoftTotal = 4, SoftSatisfied = 1, TotalScore = 30
            },
            new SeatingSnapshot
            {
                Name = "无统计", Description = "未评价", CreateTime = new DateTime(2026, 12, 3, 14, 0, 0),
                HardTotal = 0, SoftTotal = 0
            },
            new SeatingSnapshot
            {
                Name = "月考", Description = "硬全过", CreateTime = new DateTime(2026, 12, 2, 13, 0, 0),
                HardTotal = 3, HardSatisfied = 3, SoftTotal = 2, SoftSatisfied = 1, TotalScore = 20
            },
            new SeatingSnapshot
            {
                Name = "特殊[A", Description = "特殊描述", CreateTime = new DateTime(2026, 12, 1, 12, 0, 0),
                HardTotal = 1, HardSatisfied = 1, SoftTotal = 1, SoftSatisfied = 1, TotalScore = 15
            }
        ];
        List<int> filtered = SeatingSnapshotQuery.DisplayIndices(snapshots, "期中", 0, 0, true);
        Assert(filtered.SequenceEqual([0, 1]), "关键词筛选或默认时间降序错误：" + string.Join(",", filtered));
        List<int> ascending = SeatingSnapshotQuery.DisplayIndices(snapshots, "期中", 0, 0, false);
        Assert(ascending.SequenceEqual([1, 0]), "时间升序错误：" + string.Join(",", ascending));
        List<int> unmet = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 1, 0, true);
        Assert(unmet.SequenceEqual([1]), "仅看未满足硬约束筛选错误：" + string.Join(",", unmet));
        List<int> met = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 2, 0, true);
        Assert(met.SequenceEqual([0, 2, 3, 4]), "仅看硬约束全过筛选错误：" + string.Join(",", met));
        List<int> regex = SeatingSnapshotQuery.DisplayIndices(snapshots, "硬全过", 0, 0, true);
        Assert(regex.SequenceEqual([0, 3]), "描述关键词匹配错误：" + string.Join(",", regex));
        List<int> invalidRegex = SeatingSnapshotQuery.DisplayIndices(snapshots, "特殊[A", 0, 0, true);
        Assert(invalidRegex.SequenceEqual([4]), "无效正则未回退到普通文本包含匹配");
        List<int> scoreDesc = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 0, 2, true);
        Assert(scoreDesc.SequenceEqual([0, 4, 3, 1, 2]),
            "按总罚分降序（罚分低在前、缺统计置后）错误：" + string.Join(",", scoreDesc));
        List<int> scoreAsc = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 0, 2, false);
        Assert(scoreAsc.SequenceEqual([1, 3, 4, 0, 2]),
            "按总罚分升序时缺少统计的快照未保持在最后：" + string.Join(",", scoreAsc));
        List<int> softAsc = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 0, 4, false);
        Assert(softAsc.Last() == 2 && softAsc.SequenceEqual([1, 3, 0, 4, 2]),
            "按软约束满足率升序错误：" + string.Join(",", softAsc));
    }

    private static void SearchFilterSortInteractionProbe()
    {
        // 搜索或筛选把相邻的同级规则隐藏后，上移/下移只改动底层顺序，界面上毫无变化，
        // 与“按优先级/按名称”视图排序属于同一类“操作不可见”情形，可用性判定必须一并禁用。
        Assert(InteractionPolicy.CanMoveRuleUp(1, false), "同级规则可见时应允许上移");
        Assert(!InteractionPolicy.CanMoveRuleUp(1, false, false), "上一条同级规则被筛选隐藏时仍允许上移");
        Assert(!InteractionPolicy.CanMoveRuleUp(1, true, false), "视图排序与相邻项隐藏同时命中时上移应为不可用");
        Assert(!InteractionPolicy.CanMoveRuleUp(0, false, false), "首条规则上移未保持禁用");
        Assert(InteractionPolicy.CanMoveRuleDown(1, 3, false), "下一条同级规则可见时应允许下移");
        Assert(!InteractionPolicy.CanMoveRuleDown(1, 3, false, false), "下一条同级规则被筛选隐藏时仍允许下移");
        Assert(!InteractionPolicy.CanMoveRuleDown(2, 3, false, true), "末条规则下移未保持禁用");
        Assert(!InteractionPolicy.CanMoveRuleDown(-1, 3, false, true), "无效下标下移未保持禁用");
        Assert(InteractionPolicy.CanMoveRuleUp(2, false) && InteractionPolicy.CanMoveRuleDown(0, 2, false),
            "新增可选参数不应改变未传值时的上移/下移默认结论");

        // “按时间”比较创建时间而非列表下标：旧文件或外部改写的列表未必新在前，
        // 否则标签写着“按时间”却按存储顺序显示；创建时间相同则保持列表原序。
        List<SeatingSnapshot> stale =
        [
            new SeatingSnapshot { Name = "最早", CreateTime = new DateTime(2026, 1, 5, 9, 0, 0) },
            new SeatingSnapshot { Name = "最新", CreateTime = new DateTime(2026, 3, 9, 18, 30, 0) },
            new SeatingSnapshot { Name = "并列甲", CreateTime = new DateTime(2026, 2, 1, 12, 0, 0) },
            new SeatingSnapshot { Name = "并列乙", CreateTime = new DateTime(2026, 2, 1, 12, 0, 0) }
        ];
        List<int> newestFirst = SeatingSnapshotQuery.DisplayIndices(stale, "", 0, 0, true);
        Assert(newestFirst.SequenceEqual([1, 2, 3, 0]),
            "按时间降序未按创建时间排列：" + string.Join(",", newestFirst));
        List<int> oldestFirst = SeatingSnapshotQuery.DisplayIndices(stale, "", 0, 0, false);
        Assert(oldestFirst.SequenceEqual([0, 3, 2, 1]),
            "按时间升序未按创建时间排列：" + string.Join(",", oldestFirst));

        // 已按新→旧存储的常见列表不受影响，切换升降序仍严格互为逆序。
        List<SeatingSnapshot> fresh =
        [
            new SeatingSnapshot { Name = "第三", CreateTime = new DateTime(2026, 12, 3, 8, 0, 0) },
            new SeatingSnapshot { Name = "第二", CreateTime = new DateTime(2026, 12, 2, 8, 0, 0) },
            new SeatingSnapshot { Name = "第一", CreateTime = new DateTime(2026, 12, 1, 8, 0, 0) }
        ];
        List<int> freshDesc = SeatingSnapshotQuery.DisplayIndices(fresh, "", 0, 0, true);
        List<int> freshAsc = SeatingSnapshotQuery.DisplayIndices(fresh, "", 0, 0, false);
        Assert(freshDesc.SequenceEqual([0, 1, 2]), "新建快照列表的默认时间降序被改变：" + string.Join(",", freshDesc));
        Assert(freshAsc.SequenceEqual([2, 1, 0]), "时间升降序不互为逆序：" + string.Join(",", freshAsc));

        // 关键词筛选与时间排序可叠加：命中的条目仍按创建时间排列。
        List<int> matched = SeatingSnapshotQuery.DisplayIndices(stale, "并列", 0, 0, true);
        Assert(matched.SequenceEqual([2, 3]), "筛选后的时间排序错误：" + string.Join(",", matched));
    }

    private static void SnapshotSoftRateMissingLast()
    {
        List<SeatingSnapshot> snapshots =
        [
            new SeatingSnapshot { Name = "软全过", HardTotal = 1, HardSatisfied = 1, SoftTotal = 2, SoftSatisfied = 2, TotalScore = 5 },
            new SeatingSnapshot { Name = "仅硬统计", HardTotal = 1, HardSatisfied = 1, SoftTotal = 0, SoftSatisfied = 0, TotalScore = 1 },
            new SeatingSnapshot { Name = "软一半", HardTotal = 1, HardSatisfied = 1, SoftTotal = 2, SoftSatisfied = 1, TotalScore = 9 },
            new SeatingSnapshot { Name = "无统计", HardTotal = 0, SoftTotal = 0 }
        ];
        List<int> desc = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 0, 4, true);
        Assert(desc.SequenceEqual([0, 2, 1, 3]),
            "按软满足率降序时缺软统计快照应排在最后：" + string.Join(",", desc));
        List<int> asc = SeatingSnapshotQuery.DisplayIndices(snapshots, "", 0, 4, false);
        Assert(asc.SequenceEqual([2, 0, 1, 3]),
            "按软满足率升序时缺软统计快照仍应排在最后：" + string.Join(",", asc));
    }

    private static void StudentNumberNaturalSortAndMissingLast()
    {
        Assert(StudentSortHelper.CompareStudentNumber("2", "10") < 0,
            "学号 2 应排在 10 前（自然数字排序）");
        Assert(StudentSortHelper.CompareStudentNumber("A2", "A10") < 0,
            "带字母前缀的学号 2 应排在 10 前");
        Assert(StudentSortHelper.CompareStudentNumber("10", "2") > 0,
            "学号自然排序应对称");
        Assert(StudentSortHelper.CompareStudentNumber("", "1") > 0
            && StudentSortHelper.CompareStudentNumber("  ", "1") > 0,
            "空学号应排在最后");
        Assert(StudentSortHelper.CompareStudentNumber("a01", "A1") != 0,
            "数值相同但写法不同的学号应可稳定区分");

        var s2 = new Student("乙") { Id = "s2", StudentNumber = "2", Height = 170, Grade = 90 };
        var s10 = new Student("甲") { Id = "s10", StudentNumber = "10", Height = 160 };
        var missing = new Student("丙") { Id = "s3", StudentNumber = "", Height = 0 };
        Dictionary<string, int[]> seatIndex = new()
        {
            ["s2"] = new[] { 1, 2 },
            ["s10"] = new[] { 0, 5 }
        };
        Assert(StudentSortHelper.CompareByField(1, s2, s10, seatIndex, true) < 0,
            "学号升序时 2 应在 10 前");
        Assert(StudentSortHelper.CompareByField(1, s2, s10, seatIndex, false) > 0,
            "学号降序时 10 应在 2 前");
        Assert(StudentSortHelper.CompareByField(1, missing, s2, seatIndex, true) > 0
            && StudentSortHelper.CompareByField(1, missing, s2, seatIndex, false) > 0,
            "空学号在升降序下都必须排在最后");
        Assert(StudentSortHelper.CompareByField(4, s2, missing, seatIndex, true) < 0
            && StudentSortHelper.CompareByField(4, s2, missing, seatIndex, false) < 0,
            "未填身高在升降序下都必须排在最后");
        Assert(StudentSortHelper.CompareByField(3, s2, s10, seatIndex, true) < 0
            && StudentSortHelper.CompareByField(3, s2, s10, seatIndex, false) < 0,
            "未填成绩在升降序下都必须排在最后");
        Assert(StudentSortHelper.CompareByField(6, s10, s2, seatIndex, true) < 0,
            "按座位升序时第 0 排应排在第 1 排前");
        Assert(StudentSortHelper.CompareByField(6, s10, s2, seatIndex, false) > 0,
            "按座位降序时第 1 排应排在第 0 排前");
        Assert(StudentSortHelper.CompareByField(6, missing, s10, seatIndex, true) > 0
            && StudentSortHelper.CompareByField(6, missing, s10, seatIndex, false) > 0,
            "未入座学生在升降序下都必须排在最后");
        Assert(StudentSortHelper.SeatRank(missing, seatIndex) == 999999,
            "未入座学生座位排名应固定为最后");
    }

    private static void StudentGroupSortAndUnicodeNumberCompare()
    {
        Dictionary<string, int[]> noSeats = [];
        var padded = new Student("甲") { Id = "g1", Group = " A组 " };
        var other = new Student("乙") { Id = "g2", Group = "B组" };
        var lower = new Student("丙") { Id = "g3", Group = "a组" };
        var upper = new Student("丁") { Id = "g4", Group = "A组" };
        var nullGroup = new Student("戊") { Id = "g5", Group = null };
        var blankGroup = new Student("己") { Id = "g6", Group = " \t " };

        Assert(StudentSortHelper.CompareByField(2, padded, other, noSeats, true) < 0
            && StudentSortHelper.CompareByField(2, padded, other, noSeats, false) > 0,
            "小组排序应忽略首尾空白并与筛选口径一致");
        Assert(StudentSortHelper.CompareByField(2, lower, upper, noSeats, true) == 0
            && StudentSortHelper.CompareByField(2, lower, upper, noSeats, false) == 0,
            "小组排序应忽略大小写，同组学生交给次要排序键");
        Assert(StudentSortHelper.CompareByField(2, nullGroup, blankGroup, noSeats, true) == 0
            && StudentSortHelper.CompareByField(2, nullGroup, blankGroup, noSeats, false) == 0,
            "未分组/空白小组成员之间应视为相等，不能按空白字符抢占顺序");
        Assert(StudentSortHelper.CompareByField(2, blankGroup, padded, noSeats, true) > 0
            && StudentSortHelper.CompareByField(2, blankGroup, padded, noSeats, false) > 0,
            "空白小组在升降序下都必须排在最后");

        Assert(StudentSortHelper.CompareStudentNumber("１０", "12") < 0,
            "全角学号 10 应按数值排在 12 前");
        Assert(StudentSortHelper.CompareStudentNumber("２", "3") < 0,
            "全角学号 2 应与半角数字按同一数值比较");
        Assert(StudentSortHelper.CompareStudentNumber("A１０", "A2") > 0,
            "带字母前缀的全角学号 10 应排在 2 后");
        Assert(StudentSortHelper.CompareStudentNumber("０２", "2") != 0,
            "全角数字去除前导零后数值相同仍需稳定区分写法");
        Assert(StudentSortHelper.CompareStudentNumber("٢", "3") < 0,
            "非 ASCII 十进制数字应按实际数值比较");
    }

    private static void StudentFieldPartialOverwrite()
    {
        var target = new Student("旧名")
        {
            Id = "keep", StudentNumber = "007", Gender = Gender.Female, Height = 165, Vision = 4.8,
            Group = "一组", Grade = 80, Notes = "旧备注", IsLeader = true
        };
        target.CustomProperties = new Dictionary<string, string>
        {
            ["Math Score"] = "70",
            ["保留项"] = "原值"
        };
        var source = new Student("新名")
        {
            Id = "other", StudentNumber = "999", Gender = Gender.Male, Height = 180, Vision = 5.2,
            Group = "二组", Grade = 95, Notes = "新备注", IsLeader = false
        };
        source.CustomProperties = new Dictionary<string, string>
        {
            ["math score"] = "90",
            ["新增项"] = "新值"
        };
        StudentFieldCopier.CopyEditableFields(source, target,
            StudentImportFields.Name | StudentImportFields.Grade | StudentImportFields.CustomProperties);
        Assert(target.Id == "keep" && target.Name == "新名" && target.Grade == 95,
            "部分覆盖未更新姓名/成绩或丢失 Id");
        Assert(target.StudentNumber == "007" && target.Gender == Gender.Female
            && target.Height == 165 && Math.Abs(target.Vision - 4.8) < 1e-9
            && target.Group == "一组" && target.Notes == "旧备注" && target.IsLeader,
            "部分覆盖改动了名单未提供的字段");
        Assert(target.CustomProperties.Count == 3
            && target.CustomProperties["Math Score"] == "90"
            && target.CustomProperties["保留项"] == "原值"
            && target.CustomProperties["新增项"] == "新值",
            "自定义属性覆盖未忽略大小写或丢失未提供项");

        Student all = new Student("旧") { Id = "id2" };
        StudentFieldCopier.CopyEditableFields(source, all);
        Assert(all.Id == "id2" && all.Name == "新名" && all.StudentNumber == "999"
            && all.Gender == Gender.Male && all.Height == 180
            && Math.Abs(all.Vision - 5.2) < 1e-9 && all.Group == "二组"
            && all.Grade == 95 && all.Notes == "新备注" && !all.IsLeader,
            "全量写回字段不完整");
    }

    private static void StudentImportPlannerStrategies()
    {
        var zhang = new Student("张三")
        {
            Id = "s1", StudentNumber = "1001", Height = 160, Vision = 4.6, Notes = "原备注", Group = "一组"
        };
        var li = new Student("李四")
        {
            Id = "s2", StudentNumber = "1002", Height = 155, Vision = 5.0, Notes = "原李四", Group = "原组"
        };
        List<Student> existing = [zhang, li];
        string csv = "姓名,学号,身高,备注,小组\n"
            + "张三,1001,175,新备注,二组\n"
            + "张三,1001,176,重复行,三组\n"
            + "李四,,180,李四备注,\n"
            + "王五,,170,王五备注,一组\n"
            + "王五,,171,王五重复,二组\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 5 && rows.All(r => r.Error == null), "导入测试数据解析失败");

        StudentImportPlan skip = StudentImportPlanner.Build(rows, existing, ImportConflictStrategy.Skip);
        Assert(skip.AddedCount == 1 && skip.OverwrittenCount == 0 && skip.SkippedCount == 4,
            "跳过策略计数错误：" + skip.AddedCount + "/" + skip.OverwrittenCount + "/" + skip.SkippedCount);
        Assert(skip.Actions.Select(a => a.Kind).SequenceEqual([0, 0, 0, 1, 0]),
            "跳过策略动作类型错误");

        StudentImportPlan rename = StudentImportPlanner.Build(rows, existing, ImportConflictStrategy.Rename);
        Assert(rename.AddedCount == 3 && rename.SkippedCount == 2 && rename.OverwrittenCount == 0,
            "改名策略计数错误");
        Assert(rename.Actions[2].FinalName == "李四(2)" && rename.Actions[3].FinalName == "王五"
            && rename.Actions[4].FinalName == "王五(2)",
            "同一批次改名未生成唯一姓名：" + rename.Actions[2].FinalName + "/"
            + rename.Actions[3].FinalName + "/" + rename.Actions[4].FinalName);

        // 三个策略都基于同一批解析行构建；改名计划 Apply 会改写 Row.Student 的姓名，
        // 因此先构建并验证覆盖计划，再应用改名计划。
        StudentImportPlan overwrite = StudentImportPlanner.Build(rows, existing, ImportConflictStrategy.Overwrite);
        Assert(overwrite.AddedCount == 1 && overwrite.OverwrittenCount == 2 && overwrite.SkippedCount == 2,
            "覆盖策略计数错误：" + overwrite.AddedCount + "/" + overwrite.OverwrittenCount + "/" + overwrite.SkippedCount);
        Assert(overwrite.Actions.Select(a => a.Kind).SequenceEqual([2, 0, 2, 1, 0]),
            "覆盖策略动作类型错误");
        Assert(ReferenceEquals(overwrite.Actions[0].Target, zhang)
            && ReferenceEquals(overwrite.Actions[2].Target, li),
            "覆盖策略目标学生匹配错误");

        List<Student> renamed = [];
        StudentImportPlanner.Apply(rename, renamed);
        Assert(renamed.Count == 3 && renamed[0].Name == "李四(2)"
            && renamed[1].Name == "王五" && renamed[2].Name == "王五(2)",
            "改名策略应用结果错误");

        StudentImportPlanner.Apply(overwrite, existing);
        Assert(existing.Count == 3 && ReferenceEquals(existing[0], zhang) && ReferenceEquals(existing[1], li),
            "覆盖应用破坏了原学生对象或新增数量错误");
        Assert(zhang.Id == "s1" && zhang.StudentNumber == "1001" && zhang.Height == 175
            && Math.Abs(zhang.Vision - 4.6) < 1e-9 && zhang.Group == "二组" && zhang.Notes == "新备注",
            "覆盖未按提供字段更新或误改了未提供的视力");
        Assert(li.Id == "s2" && li.StudentNumber == "1002" && li.Height == 180
            && Math.Abs(li.Vision - 5.0) < 1e-9 && li.Group == "原组" && li.Notes == "李四备注",
            "按姓名覆盖时空白学号/小组不应清空原值");
        Assert(existing[2].Name == "王五" && existing[2].Group == "一组",
            "覆盖策略新增学生内容错误");
    }

    private static void ImportIndexAndSeatUsageConsistent()
    {
        var first = new Student(" 张三 ") { Id = "a", StudentNumber = " 1001 " };
        var second = new Student("张三") { Id = "b", StudentNumber = "1001" };
        var taken = new Student("张三(2)") { Id = "c", StudentNumber = "1002" };
        List<Student> existing = [first, second, taken];
        List<StudentImportRow> rows = StudentImportParser.ParseText(
            "姓名,学号\n张三,3001\n张三,3002\n");
        StudentImportPlan rename = StudentImportPlanner.Build(rows, existing, ImportConflictStrategy.Rename);
        Assert(rename.AddedCount == 2 && rename.Actions[0].FinalName == "张三(3)"
            && rename.Actions[1].FinalName == "张三(4)",
            "索引改名未沿用去空白/忽略大小写与已有唯一名判断：" + string.Join("/", rename.Actions.Select(a => a.FinalName)));

        List<StudentImportRow> overwriteRows = StudentImportParser.ParseText(
            "姓名,学号,身高\n张三,1001,188\n");
        StudentImportPlan overwrite = StudentImportPlanner.Build(overwriteRows, existing,
            ImportConflictStrategy.Overwrite);
        Assert(overwrite.OverwrittenCount == 1 && ReferenceEquals(overwrite.Actions[0].Target, first),
            "索引匹配应取名单中第一个去空白/忽略大小写命中的学生");
        StudentImportPlanner.Apply(overwrite, existing);
        Assert(first.Height == 188 && second.Height != 188 && taken.Height != 188,
            "覆盖应用写入了非首个匹配学生");

        // 先新增同 Id 学生再覆盖：Apply 的活对象索引必须同步登记新增项。
        var oldTarget = new Student("目标") { Id = "z", StudentNumber = "9001", Height = 160 };
        List<StudentImportRow> liveRows = StudentImportParser.ParseText(
            "姓名,学号,身高\n目标,9001,177\n");
        StudentImportPlan livePlan = StudentImportPlanner.Build(liveRows, [oldTarget],
            ImportConflictStrategy.Overwrite);
        StudentImportPlan mixedPlan = new() { Strategy = ImportConflictStrategy.Overwrite };
        mixedPlan.Actions.Add(new ImportAction
        {
            Kind = 1,
            FinalName = "新目标",
            Row = new StudentImportRow
            {
                Student = new Student("新目标") { Id = "z", StudentNumber = "9001", Height = 150 },
                Provided = StudentImportFields.Name | StudentImportFields.StudentNumber | StudentImportFields.Height
            }
        });
        mixedPlan.Actions.Add(livePlan.Actions[0]);
        Student added = mixedPlan.Actions[0].Row.Student;
        List<Student> live = [];
        StudentImportPlanner.Apply(mixedPlan, live);
        Assert(live.Count == 1 && ReferenceEquals(live[0], added) && added.Height == 177,
            "覆盖前的同 Id 新增学生应在活对象索引中可被覆盖命中");

        // 重复 Id 无法唯一确定目标时必须跳过；目标引用仍在列表时则直接命中引用。
        var duplicateTarget = new Student("重复") { Id = "d", StudentNumber = "D1", Height = 160 };
        List<StudentImportRow> dupRows = StudentImportParser.ParseText(
            "姓名,学号,身高\n重复,D1,181\n");
        StudentImportPlan dupPlan = StudentImportPlanner.Build(dupRows, [duplicateTarget],
            ImportConflictStrategy.Overwrite);
        var liveDup1 = new Student("重复") { Id = "d", Height = 160 };
        var liveDup2 = new Student("重复2") { Id = "d", Height = 160 };
        List<Student> ambiguous = [liveDup1, liveDup2];
        StudentImportPlanner.Apply(dupPlan, ambiguous);
        Assert(liveDup1.Height == 160 && liveDup2.Height == 160,
            "重复 Id 无法唯一确定覆盖目标时应跳过");
        List<Student> referenced = [duplicateTarget, liveDup2];
        StudentImportPlanner.Apply(dupPlan, referenced);
        Assert(duplicateTarget.Height == 181 && liveDup2.Height == 160,
            "目标引用仍在当前列表时应直接命中引用");

        Classroom room = new(2, 2);
        Student seatedActive = new("甲") { Id = "1" };
        Student seatedInactive = new("乙") { Id = "2" };
        room.Seats[0, 0].Student = seatedActive;
        room.Seats[1, 1].Student = seatedInactive;
        room.Seats[0, 1].IsActive = false;
        room.Seats[1, 1].IsActive = false;
        room.GetSeatUsage(out int activeSeats, out int seatedStudents, out int occupiedActiveSeats);
        Assert(activeSeats == 2 && activeSeats == room.GetActiveSeatCount()
            && seatedStudents == 2 && occupiedActiveSeats == 1,
            "座位占用统计口径与逐项扫描不一致：" + activeSeats + "/" + seatedStudents + "/" + occupiedActiveSeats);
    }

    private static void CrashLogTrimKeepsRecentLines()
    {
        string text = "[2026-01-01 00:00:01] A :: 第一条记录\n"
            + "[2026-01-01 00:00:02] B :: 第二条记录\n"
            + "[2026-01-01 00:00:03] C :: 第三条记录\n";
        string shortTail = CrashLog.TrimNotesTail(text, text.Length + 10);
        Assert(shortTail == text, "未超限日志不应被修改");
        string tail = CrashLog.TrimNotesTail(text, 50);
        Assert(tail.EndsWith("第三条记录\n"), "日志截断后未保留最新记录");
        Assert(!tail.Contains("第一条记录") && !tail.Contains("第二条记录"),
            "日志截断后仍保留已被淘汰的早期记录");
        Assert(tail.StartsWith("["), "日志截断后从半行开始：" + tail);
        Assert(CrashLog.TrimNotesTail(null, 10) == "" && CrashLog.TrimNotesTail("", 10) == "",
            "空日志截断应返回空字符串");
        string noNewline = new string('x', 30);
        Assert(CrashLog.TrimNotesTail(noNewline, 10) == noNewline.Substring(20),
            "无换行日志截断应保留末尾字符");
    }

    private static void CompositeAllChildrenDisabledIsInactive()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        var disabledChild = new SeatingRule(RuleType.SameRowForbidden, "已停用子项")
        {
            Id = "child-off",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard,
            IsEnabled = false
        };
        var group = new SeatingRule(RuleType.CompositeAnd, "子项全停用的规则组")
        {
            Id = "group-off",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [disabledChild.Id],
            Priority = RulePriority.Hard,
            IsEnabled = true
        };
        var engine = new RuleEngine(room, [a, b], [disabledChild, group]);
        Assert(!engine.IsScoredRule(group), "全部子规则停用的规则组仍被判为参与评分");
        Assert(engine.EvaluateRule(group), "全部子规则停用的规则组被判为未满足");
        Assert(engine.GetRulePenalty(group) == 0, "全部子规则停用的规则组仍产生罚分");
        engine.EvaluateAllRules(out int hardSat, out int hardTotal, out int softSat, out int softTotal, out _);
        Assert(hardTotal == 0 && softTotal == 0 && hardSat == 0 && softSat == 0,
            "全部子规则停用的规则组仍计入规则总数：" + hardTotal + "/" + softTotal);

        SeatingResult result = new SeatingSolver(room, [a, b], [disabledChild, group])
        {
            Seed = 20261215, MaxSeconds = 1, Strength = SolveStrength.Low
        }.Solve();
        Assert(result.IsSuccess && result.HardConstraintsTotal == 0 && result.SoftConstraintsTotal == 0
            && result.TotalScore == 0, "停用子项规则组导致求解器产生无法消除的罚分");

        var emptyGroup = new SeatingRule(RuleType.CompositeAnd, "真正空的规则组")
        {
            Id = "group-empty",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [],
            Priority = RulePriority.Hard
        };
        var emptyEngine = new RuleEngine(room, [a, b], [emptyGroup]);
        Assert(emptyEngine.IsScoredRule(emptyGroup) && !emptyEngine.EvaluateRule(emptyGroup),
            "没有子规则的规则组应继续按未满足失败关闭");
    }

    private static void NotFixedPositionAllExceptConsistent()
    {
        var room = new Classroom(1, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = b;
        room.Seats[0, 1].Student = a;
        var rule = new SeatingRule(RuleType.NotFixedPosition, "除甲外不能坐第一排第一列")
        {
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        var engine = new RuleEngine(room, [a, b], [rule]);
        Assert(!engine.EvaluateRule(rule),
            "排除名单中的学生被当成禁止座位目标，实际受约束的乙坐在目标座位却误报满足");
        Assert(engine.CollectViolationsDetailed().Any(v => v.Seats.Any(s => s.StudentId == "b")),
            "禁止座位违规座位未定位到实际目标学生乙");

        (room.Seats[0, 0].Student, room.Seats[0, 1].Student) = (a, b);
        engine.InvalidateCache();
        Assert(engine.EvaluateRule(rule), "乙离开目标座位、甲坐目标座位（被排除）时应满足");

        // 用“固定座位 + 禁止方向”表达同一条规则，行为必须一致。
        rule.RuleType = RuleType.FixedPosition;
        rule.Polarity = RulePolarity.Negative;
        (room.Seats[0, 0].Student, room.Seats[0, 1].Student) = (b, a);
        engine.InvalidateCache();
        Assert(!engine.EvaluateRule(rule), "反向固定座位与 NotFixedPosition 判定不一致");

        var solver = new SeatingSolver(room, [a, b],
        [
            new SeatingRule(RuleType.NotFixedPosition, "乙不能坐第一排第一列")
            {
                StudentSelector = StudentSelectorType.AllExcept,
                StudentIds = ["a"],
                Priority = RulePriority.Hard,
                TargetRow = 0,
                TargetColumn = 0
            }
        ])
        {
            Seed = 20261215, MaxSeconds = 1, Strength = SolveStrength.Low
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "Hard 禁止座位（排除选择器）求解失败：" + result.Message);
        Assert(room.Seats[0, 0].Student?.Id == "a" && room.Seats[0, 1].Student?.Id == "b",
            "Hard 禁止座位（排除选择器）最终布局错误：" + FlattenLayout(room));

        var cls = new ClassGroup { Classroom = new Classroom(1, 2) };
        cls.Students.Add(a);
        cls.Students.Add(b);
        var fixedB = new SeatingRule(RuleType.FixedPosition, "乙固定第一排第一列")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        var forbidB = new SeatingRule(RuleType.NotFixedPosition, "除甲外禁止第一排第一列")
        {
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        cls.Rules.Add(fixedB);
        cls.Rules.Add(forbidB);
        List<string> messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(messages.Any(m => m.Contains("确定无法同时满足")),
            "排除选择器的禁止座位与固定座位冲突未被诊断：" + string.Join(" | ", messages));
    }

    private static void PartialSeatingRangeDeviationConsistent()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        var d = Student("d", "丁");
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        List<Student> students = [a, b, c, d];
        List<string> ids = ["a", "b", "c", "d"];

        var range = new SeatingRule(RuleType.MustInSeatRange, "前排范围")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ids,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        var rangeEngine = new RuleEngine(room, students, [range]);
        Assert(!rangeEngine.EvaluateRule(range), "有学生在范围外时应判未满足");
        ObjectiveVector rangeObjective = rangeEngine.EvaluateObjective();
        Assert(Math.Abs(rangeObjective[RulePriority.Medium].DeviationSum - 0.5) < 1e-9
            && Math.Abs(rangeObjective[RulePriority.Medium].WorstDeviation - 0.5) < 1e-9,
            "范围规则偏差被未入座学生稀释：" + rangeObjective[RulePriority.Medium].DeviationSum);

        var forbid = new SeatingRule(RuleType.NotInSeatRange, "禁止前排范围")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ids,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        ObjectiveVector forbidObjective = new RuleEngine(room, students, [forbid]).EvaluateObjective();
        Assert(Math.Abs(forbidObjective[RulePriority.Medium].DeviationSum - 0.5) < 1e-9,
            "禁止范围规则偏差被未入座学生稀释：" + forbidObjective[RulePriority.Medium].DeviationSum);

        var fixedForbid = new SeatingRule(RuleType.NotFixedPosition, "禁止指定座位")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ids,
            TargetRow = 0,
            TargetColumn = 0,
            Priority = RulePriority.Medium
        };
        ObjectiveVector fixedObjective = new RuleEngine(room, students, [fixedForbid]).EvaluateObjective();
        Assert(Math.Abs(fixedObjective[RulePriority.Medium].DeviationSum - 0.5) < 1e-9,
            "禁止固定座位偏差被未入座学生稀释：" + fixedObjective[RulePriority.Medium].DeviationSum);
    }

    private static void RuleDescriptionUsesCatalogParams()
    {
        var groupMix = new SeatingRule(RuleType.GroupMix, "小组分散")
        {
            StudentSelector = StudentSelectorType.All
        };
        groupMix.SetParam(SeatingRule.ParamKeys.N, 9);
        groupMix.SetParam(SeatingRule.ParamKeys.Distance, 4);
        string groupDesc = groupMix.GetFriendlyDescription([]);
        Assert(groupDesc.Contains("≥ 4 格") && !groupDesc.Contains("≥ 9 格"),
            "小组分散描述误用了残留 N 参数：" + groupDesc);

        var consecutive = new SeatingRule(RuleType.NotConsecutiveInSeatRange, "范围连续")
        {
            StudentSelector = StudentSelectorType.All,
            SeatRange = SeatRangeType.BackRows,
            SeatRangeValue = "1"
        };
        consecutive.SetParam(SeatingRule.ParamKeys.N, 7);
        consecutive.SetParam(SeatingRule.ParamKeys.Count, 2);
        string consecutiveDesc = consecutive.GetFriendlyDescription([]);
        Assert(consecutiveDesc.Contains("≤ 2 次") && !consecutiveDesc.Contains("≤ 7 次"),
            "座位范围连续描述误用了残留 N 参数：" + consecutiveDesc);

        var pairAll = new SeatingRule(RuleType.SameRowRequired, "同排")
        {
            StudentSelector = StudentSelectorType.All,
            StudentIds = []
        };
        string pairSubject = pairAll.GetSubjectSentence([Student("a", "甲"), Student("b", "乙")]);
        Assert(pairSubject.Contains("所有学生"), "作用对象为所有学生的两人规则描述成了占位符：" + pairSubject);

        var otherGender = new SeatingRule(RuleType.MustBeFrontRow, "其他性别")
        {
            StudentSelector = StudentSelectorType.ByGender,
            StudentSelectorValue = "Other"
        };
        Assert(otherGender.GetStudentSelectorDesc() == "其他性别学生",
            "Other 性别选择器描述未识别：" + otherGender.GetStudentSelectorDesc());
        otherGender.StudentSelectorValue = "其他";
        Assert(otherGender.GetStudentSelectorDesc() == "其他性别学生",
            "中文其他性别选择器描述未识别：" + otherGender.GetStudentSelectorDesc());
    }

    private static void PreflightIgnoresInactiveChildRules()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        List<Student> students = [a, b];
        var child = new SeatingRule(RuleType.MustBeFrontRow, "停用组内子项")
        {
            Id = "child-in-disabled",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [],
            Usage = RuleUsage.SubRuleOnly,
            IsEnabled = true
        };
        var disabledGroup = new SeatingRule(RuleType.CompositeAnd, "已停用规则组")
        {
            Id = "group-disabled",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [child.Id],
            IsEnabled = false
        };
        var orphan = new SeatingRule(RuleType.MustBeFrontRow, "未引用子规则")
        {
            Id = "orphan",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [],
            Usage = RuleUsage.SubRuleOnly,
            IsEnabled = true
        };
        var engine = new RuleEngine(room, students, [child, disabledGroup, orphan]);
        List<string> messages = engine.CollectPreflightMessages();
        Assert(!messages.Any(m => m.Contains("名单为空")),
            "预检仍对不参与评价的子规则报警：" + string.Join(" | ", messages));

        var enabledGroup = new SeatingRule(RuleType.CompositeAnd, "启用规则组")
        {
            Id = "group-enabled",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [child.Id],
            IsEnabled = true
        };
        messages = new RuleEngine(room, students, [child, enabledGroup, orphan]).CollectPreflightMessages();
        Assert(messages.Any(m => m.Contains("名单为空")),
            "启用规则组内的异常子规则未出现在预检中：" + string.Join(" | ", messages));
        Assert(messages.Count(m => m.Contains("名单为空")) == 1,
            "未引用的仅子规则仍被预检重复报警：" + string.Join(" | ", messages));
    }

    private static void GroupSelectorBlankDoesNotMatchUngrouped()
    {
        var ungrouped = Student("a", "甲");
        var grouped = Student("b", "乙");
        grouped.Group = "一组";
        var spaced = Student("c", "丙");
        spaced.Group = " 二组 ";
        var rule = new SeatingRule(RuleType.MustInSeatRange, "按小组")
        {
            Id = "group-selector",
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        Assert(!rule.IsStudentMatch(ungrouped),
            "小组选择器为空时不应匹配无分组学生（会误命中全班未分组学生）");
        rule.StudentSelectorValue = "一组";
        Assert(rule.IsStudentMatch(grouped) && !rule.IsStudentMatch(ungrouped) && !rule.IsStudentMatch(spaced),
            "按小组选择器匹配结果不正确");
        rule.StudentSelectorValue = "二组";
        Assert(rule.IsStudentMatch(spaced), "按小组选择器未规范化首尾空白");

        rule.StudentSelectorValue = "";
        var room = new Classroom(1, 1);
        List<string> messages = new RuleEngine(room, [ungrouped, grouped, spaced], [rule])
            .CollectPreflightMessages();
        Assert(messages.Any(m => m.Contains("未填写小组名")),
            "按小组选择器为空时预检未提示：" + string.Join(" | ", messages));

        List<string> options = RuleSelectorOptions.BuildGroupOptions([ungrouped, grouped, spaced], "已删除组");
        Assert(options.Contains("已删除组") && RuleSelectorOptions.IndexOfGroup(options, "已删除组") == options.Count - 1,
            "打开引用已不存在小组的规则时应保留原小组名，不能静默落到其他小组");
        Assert(RuleSelectorOptions.IndexOfGroup(options, "一组") == options.IndexOf("一组"),
            "编辑规则时应正确选中仍存在的小组");
        List<string> emptyOptions = RuleSelectorOptions.BuildGroupOptions([], "旧小组");
        Assert(emptyOptions.Count == 2 && RuleSelectorOptions.IndexOfGroup(emptyOptions, "旧小组") == 1,
            "空班级打开旧小组规则时也应保留原小组名选项");
        rule.StudentSelectorValue = "已删除组";
        messages = new RuleEngine(room, [ungrouped, grouped, spaced], [rule]).CollectPreflightMessages();
        Assert(messages.Any(m => m.Contains("已删除组") && m.Contains("不存在")),
            "按小组选择器引用已不存在小组时预检未提示：" + string.Join(" | ", messages));
    }

    private static void AreaSelectorParsingAndValidationConsistent()
    {
        Assert(SeatingRule.TryParseAreaSelectorRows("前2排", 5, out int first, out int last)
            && first == 0 && last == 1, "前N排解析不正确");
        Assert(SeatingRule.TryParseAreaSelectorRows("后2排", 5, out first, out last)
            && first == 3 && last == 4, "后N排解析不正确");
        Assert(SeatingRule.TryParseAreaSelectorRows("第4-2排", 5, out first, out last)
            && first == 1 && last == 3, "第a-b排倒序未规范化");
        Assert(SeatingRule.TryParseAreaSelectorRows("第2～4排", 5, out first, out last)
            && first == 1 && last == 3, "第a-b排未兼容全角波浪号");
        foreach (string bad in new[] { "", "前0排", "前", "第2排", "第2-3-4排", "第0-2排", "乱写", "前2-3排" })
            Assert(!SeatingRule.IsValidAreaSelectorValue(bad), "无效区域格式被误判为有效：" + bad);

        var room = new Classroom(4, 1);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        var d = Student("d", "丁");
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        room.Seats[2, 0].Student = c;
        room.Seats[3, 0].Student = d;
        List<Student> students = [a, b, c, d];
        var areaRule = new SeatingRule(RuleType.MustInSeatRange, "区域倒序")
        {
            Id = "area-reversed",
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "第4-2排",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        var engine = new RuleEngine(room, students, [areaRule]);
        Assert(!engine.EvaluateRule(areaRule),
            "倒序区域“第4-2排”未按第2~4排匹配坐在第2~4排的学生");
        Assert(Math.Abs(engine.AnalyzeRule(areaRule).Deviation - 1.0) < 1e-9,
            "倒序区域规则偏差与匹配范围不一致：" + engine.AnalyzeRule(areaRule).Deviation);

        areaRule.StudentSelectorValue = "前0排";
        List<string> messages = new RuleEngine(room, students, [areaRule]).CollectPreflightMessages();
        Assert(messages.Any(m => m.Contains("区域格式无法识别")),
            "无效区域格式预检未提示：" + string.Join(" | ", messages));
    }

    private static void RangeSelectorParsingAndPreflight()
    {
        Assert(SeatingRule.TryParseIntRange("160", out int min, out int max) && min == 160 && max == 160,
            "单值范围解析不正确");
        Assert(SeatingRule.TryParseIntRange("175-150", out min, out max) && min == 150 && max == 175,
            "倒序范围解析不正确");
        Assert(SeatingRule.TryParseIntRange("150～170", out min, out max) && min == 150 && max == 170,
            "全角波浪号范围解析不正确");
        foreach (string bad in new[] { "", "150-170-190", "150-", "-170", "abc", "150-abc" })
            Assert(!SeatingRule.TryParseIntRange(bad, out _, out _), "无效整数范围被误判为有效：" + bad);

        var room = new Classroom(2, 1);
        var tall = Student("a", "甲");
        tall.Height = 160;
        tall.Grade = 85;
        var heightRule = new SeatingRule(RuleType.MustInSeatRange, "身高分段")
        {
            Id = "height-bad-range",
            StudentSelector = StudentSelectorType.ByHeightRange,
            StudentSelectorValue = "150-160-170",
            Priority = RulePriority.Medium
        };
        Assert(!heightRule.IsStudentMatch(tall), "多余分段的整数范围不应匹配学生");
        var gradeRule = new SeatingRule(RuleType.MustInSeatRange, "成绩超界")
        {
            Id = "grade-out-of-bounds",
            StudentSelector = StudentSelectorType.ByGradeRange,
            StudentSelectorValue = "120",
            Priority = RulePriority.Medium
        };
        var leaderRule = new SeatingRule(RuleType.MustInSeatRange, "班干部取值无效")
        {
            Id = "leader-bad",
            StudentSelector = StudentSelectorType.ByLeader,
            StudentSelectorValue = "也许",
            Priority = RulePriority.Medium
        };
        var genderRule = new SeatingRule(RuleType.MustInSeatRange, "性别取值无效")
        {
            Id = "gender-bad",
            StudentSelector = StudentSelectorType.ByGender,
            StudentSelectorValue = "未知",
            Priority = RulePriority.Medium
        };
        List<string> messages = new RuleEngine(room, [tall],
            [heightRule, gradeRule, leaderRule, genderRule]).CollectPreflightMessages();
        Assert(messages.Any(m => m.Contains("身高范围格式不正确")),
            "身高范围多余分段未触发预检提示：" + string.Join(" | ", messages));
        Assert(messages.Any(m => m.Contains("成绩范围超出 0-100")),
            "成绩范围超界未触发预检提示：" + string.Join(" | ", messages));
        Assert(messages.Any(m => m.Contains("班干部选择器取值无法识别")),
            "班干部选择器无效取值未触发预检提示：" + string.Join(" | ", messages));
        Assert(messages.Any(m => m.Contains("性别选择器取值无法识别")),
            "性别选择器无效取值未触发预检提示：" + string.Join(" | ", messages));
    }

    private static void AllExceptPairTargetCountConsistent()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        room.Seats[0, 0].Student = c; // 只有 1 名目标学生入座
        List<Student> students = [a, b, c];
        // 排除名单有 3 个 ID（含已不存在学生），实际匹配到的目标只有 c 一人。
        List<string> excludeIds = ["a", "b", "ghost"];
        SeatingRule Make(RuleType type)
        {
            return new SeatingRule(type, type.ToString())
            {
                Id = "all-except-" + type,
                StudentSelector = StudentSelectorType.AllExcept,
                StudentIds = [.. excludeIds],
                Priority = RulePriority.Medium
            };
        }
        SeatingRule[] singleTargetRules =
        [
            Make(RuleType.SameRowRequired),
            Make(RuleType.DistanceLessThan),
            Make(RuleType.DistanceAtLeast),
            Make(RuleType.MultiTogether),
            Make(RuleType.MultiSameDesk)
        ];
        foreach (SeatingRule rule in singleTargetRules)
        {
            var engine = new RuleEngine(room, students, [rule]);
            RuleAnalysis analysis = engine.AnalyzeRule(rule);
            Assert(analysis.IsSatisfied && analysis.Deviation == 0,
                "排除选择器规则目标不足 2 人时不应按排除名单人数判未满足：" + rule.RuleType
                + " deviation=" + analysis.Deviation);
        }

        // 实际有 2 名目标学生时仍按两两关系判定（排除名单 3 个 ID 不干扰）。
        room.Seats[0, 1].Student = b;
        var pairRule = new SeatingRule(RuleType.SameRowRequired, "同排")
        {
            Id = "all-except-pair",
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["a", "ghost1", "ghost2"],
            Priority = RulePriority.Medium
        };
        var pairEngine = new RuleEngine(room, students, [pairRule]);
        Assert(pairEngine.EvaluateRule(pairRule), "同排的两名排除选择器目标学生应满足同排规则");
        room.Seats[0, 1].Student = null;
        room.Seats[1, 1].Student = b;
        pairEngine.InvalidateCache();
        RuleAnalysis pairAnalysis = pairEngine.AnalyzeRule(pairRule);
        Assert(!pairAnalysis.IsSatisfied && pairAnalysis.Deviation > 0,
            "不同排的两名目标学生应判未满足并产生偏差");
    }

    private static void DiagnosisDistanceStrictBounds()
    {
        var cls = new ClassGroup { Classroom = new Classroom(3, 2) };
        cls.Students.Add(Student("a", "学生a"));
        cls.Students.Add(Student("b", "学生b"));
        SeatingRule DistanceRule(RuleType type, int distance)
        {
            var rule = new SeatingRule(type, type.ToString())
            {
                Priority = RulePriority.Hard,
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a", "b"]
            };
            rule.SetParam(SeatingRule.ParamKeys.Distance, distance.ToString());
            return rule;
        }
        List<string> Messages(params SeatingRule[] rules)
        {
            cls.Rules = [.. rules];
            return SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        }

        List<string> messages = Messages(DistanceRule(RuleType.DistanceLessThan, 2),
            DistanceRule(RuleType.DistanceAtLeast, 2));
        Assert(messages.Any(m => m.Contains("距离上限 1") && m.Contains("距离下限 2")
                && m.Contains("不存在同时满足的座位组合")),
            "“距离<2”与“距离≥2”矛盾未被诊断：" + string.Join(" | ", messages));

        messages = Messages(DistanceRule(RuleType.DistanceGreaterThan, 2),
            DistanceRule(RuleType.DistanceAtMost, 2));
        Assert(messages.Any(m => m.Contains("距离下限 3") && m.Contains("距离上限 2")
                && m.Contains("不存在同时满足的座位组合")),
            "“距离>2”与“距离≤2”矛盾未被诊断：" + string.Join(" | ", messages));

        messages = Messages(DistanceRule(RuleType.DistanceGreaterThan, 2),
            DistanceRule(RuleType.DistanceLessThan, 4));
        Assert(!messages.Any(m => m.Contains("不存在同时满足的座位组合")),
            "“距离>2”与“距离<4”存在可行距离 3，不应误报矛盾：" + string.Join(" | ", messages));

        messages = Messages(DistanceRule(RuleType.DistanceLessThan, 1));
        Assert(messages.Any(m => m.Contains("不存在可行组合")),
            "“距离<1”对两名不同学生永不可行，未被诊断：" + string.Join(" | ", messages));
    }

    private static void ParetoToGenomesSortedAndUnique()
    {
        ObjectiveVector MakeLow(int unmet, double sum, double worst)
        {
            ObjectiveVector objective = new();
            objective[RulePriority.Low].UnmetCount = unmet;
            objective[RulePriority.Low].DeviationSum = sum;
            objective[RulePriority.Low].WorstDeviation = worst;
            return objective;
        }
        ObjectiveVector globalBest = MakeLow(1, 0.5, 0.5);
        var population = new ParetoPopulation(4);
        Assert(population.Add([0, 1, 2, 3], MakeLow(1, 0.5, 0.5), globalBest), "Pareto未接纳A");
        Assert(population.Add([3, 2, 1, 0], MakeLow(1, 0.9, 0.3), globalBest), "Pareto未接纳C2");
        Assert(population.Add([2, 3, 0, 1], MakeLow(1, 0.8, 0.4), globalBest), "Pareto未接纳C1");
        Assert(population.Add([1, 0, 3, 2], MakeLow(1, 0.2, 0.8), globalBest), "Pareto未接纳B");

        List<int[]> genomes = population.ToGenomes();
        int[] firstTokens = genomes.Select(g => g[0]).ToArray();
        Assert(firstTokens.SequenceEqual(new[] { 1, 0, 2, 3 }),
            "Pareto导出基因组未按目标升序排列：" + string.Join(",", firstTokens));

        // 相同排列即使目标向量不同也不应重复占用种群名额。
        Assert(!population.Add([0, 1, 2, 3], MakeLow(1, 0.6, 0.4), globalBest),
            "Pareto未按基因组内容拒绝重复个体");
    }

    private static void MultiDeskRepeatLimitPerMate()
    {
        var room = new Classroom(1, 4) { DeskmateGroups = [[0, 1, 2]] };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = c;

        SeatingSnapshot MakeSnapshot(int day, params StudentSeatPair[] pairs)
        {
            var snapshot = new SeatingSnapshot
            {
                Name = "第" + day + "轮",
                CreateTime = new DateTime(2026, 1, day),
                Rows = 1,
                Columns = 4,
                HasDeskmates = true,
                DeskmateGroups = [[0, 1, 2]]
            };
            snapshot.Assignments.AddRange(pairs);
            return snapshot;
        }
        // a 当前与 b、c 同桌：三份快照里 b 出现 2 次、c 出现 1 次。
        // 旧实现按“任意同桌出现”计数会把 a 算成连续重复 3 次。
        SeatingSnapshot snap1 = MakeSnapshot(1, Pair("a", 0, 0), Pair("b", 0, 1), Pair("c", 0, 3));
        SeatingSnapshot snap2 = MakeSnapshot(2, Pair("a", 0, 0), Pair("c", 0, 2), Pair("b", 0, 3));
        SeatingSnapshot snap3 = MakeSnapshot(3, Pair("a", 0, 0), Pair("b", 0, 1), Pair("c", 0, 3));
        List<Student> students = [a, b, c];
        var rule = new SeatingRule(RuleType.DeskmateRepeatLimit, "同桌重复")
        {
            Id = "multi-desk-repeat",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            HistoryCompareCount = 3,
            Priority = RulePriority.Medium
        };
        rule.SetParam(SeatingRule.ParamKeys.MaxRepeat, "2");
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
        var engine = new RuleEngine(room, students, [rule]);
        engine.SetHistorySnapshots([snap1, snap2, snap3]);
        Assert(engine.EvaluateRule(rule),
            "多人同桌中不同同桌的轮次被误累计为同一人重复 3 次");
        Assert(engine.AnalyzeRule(rule).Deviation == 0, "满足时偏差应为 0");

        rule.SetParam(SeatingRule.ParamKeys.MaxRepeat, "1");
        engine.InvalidateCache();
        RuleAnalysis analysis = engine.AnalyzeRule(rule);
        Assert(!analysis.IsSatisfied, "与 b 同桌 2 次超过上限 1 时应判未满足");
        Assert(Math.Abs(analysis.Deviation - 1.0 / 3.0) < 1e-9,
            "多人桌重复偏差应按同一人超出比例计算：" + analysis.Deviation);

        var edgeRule = new SeatingRule(RuleType.NotSameEdgeAsPrev, "不连续坐边")
        {
            StudentSelector = StudentSelectorType.All,
            HistoryCompareCount = 2
        };
        edgeRule.SetParam(SeatingRule.ParamKeys.All, false);
        string edgeDesc = edgeRule.GetFriendlyDescription([]);
        Assert(edgeDesc.Contains("任一") && edgeDesc.Contains("左右边"),
            "边历史规则描述未体现全部/任一对比模式：" + edgeDesc);
    }

    private static void MultiDeskFullAdjacencyMapping()
    {
        var room = new Classroom(2, 8) { DeskmateGroups = [[0, 1, 2, 3], [4, 5, 6], [7]] };
        var students = new List<Student>();
        for (int c = 0; c < 8; c++)
        {
            Student s = Student("s" + c, "学生" + c);
            s.Gender = c % 2 == 0 ? Gender.Male : Gender.Female;
            students.Add(s);
            room.Seats[0, c].Student = s;
        }

        Assert(room.GetDeskmateColumn(0).SequenceEqual(new[] { 1, 2, 3 }),
            "4 人桌第一列未返回其他全部 3 名同桌列");
        Assert(room.GetDeskmateColumns(2).SequenceEqual(new[] { 0, 1, 3 }),
            "4 人桌中间列未返回组内全部其他列");
        Assert(room.GetDeskmateColumn(4).SequenceEqual(new[] { 5, 6 }),
            "3 人桌未返回全部其他成员");
        Assert(room.GetDeskmateColumn(7).Count == 0, "单列组不应存在同桌列");
        Seat first = room.Seats[0, 0];
        Assert(room.GetDeskmateSeats(first).Select(seat => seat.Column).SequenceEqual(new[] { 1, 2, 3 }),
            "GetDeskmateSeats 未返回整桌启用同桌");
        room.Seats[0, 2].IsActive = false;
        Assert(room.GetDeskmateSeats(first).Select(seat => seat.Column).SequenceEqual(new[] { 1, 3 }),
            "停用座位不应出现在同桌座位列表");
        Assert(room.GetDeskmateSeat(first).Column == 1, "兼容单同桌接口应返回第一个启用同桌");
        room.Seats[0, 2].IsActive = true;
        Assert(room.AreDeskmates(0, 3) && !room.AreDeskmates(0, 4) && !room.AreDeskmates(0, 0),
            "多人桌 AreDeskmates 判定口径错误");

        // 快照与当前布局同为 4 人桌：历史同桌与公平统计都应识别完整同桌集合。
        var snap = new SeatingSnapshot
        {
            Name = "整桌历史",
            CreateTime = new DateTime(2026, 2, 1),
            Rows = 2,
            Columns = 8,
            HasDeskmates = true,
            DeskmateGroups = [[0, 1, 2, 3], [4, 5, 6], [7]]
        };
        for (int c = 0; c < 8; c++) snap.Assignments.Add(Pair("s" + c, 0, c));
        var historyRule = new SeatingRule(RuleType.SameDeskmateAsPrev, "保持整桌同桌")
        {
            Polarity = RulePolarity.Positive,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s0"],
            HistoryCompareCount = 1
        };
        historyRule.SetParam(SeatingRule.ParamKeys.All, false);
        var engine = new RuleEngine(room, students, [historyRule]);
        engine.SetHistorySnapshots([snap]);
        Assert(engine.EvaluateRule(historyRule), "4 人桌历史同桌规则未识别组内全部成员");

        List<StudentFairness> fairness = FairnessAnalyzer.Analyze(room, students, [snap]);
        StudentFairness fairness0 = fairness.First(item => item.StudentId == "s0");
        Assert(fairness0.DeskmateRepeatCount == 1,
            "4 人桌公平统计未识别与组内成员重复同桌");

        var mixRule = new SeatingRule(RuleType.GenderMix, "男女同桌")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        mixRule.SetParam(SeatingRule.ParamKeys.Ratio, "1");
        var mixEngine = new RuleEngine(room, students, [mixRule]);
        Assert(mixEngine.EvaluateRule(mixRule), "4 人男女混合桌未被性别搭配规则识别");

        // 当前禁用同桌后，旧同桌关系不应继续生效。
        room.HasDeskmates = false;
        Assert(room.GetDeskmateColumn(0).Count == 0 && room.GetDeskmateSeats(first).Count == 0,
            "关闭同桌模式后仍返回同桌映射");
    }

    private static void MultiDeskGenderBalanceWithinRows()
    {
        var room = new Classroom(1, 6) { DeskmateGroups = [[0, 1, 2], [3, 4, 5]] };
        var students = new List<Student>();
        for (int c = 0; c < 6; c++)
        {
            Student s = Student("g" + c, "学生" + c);
            s.Gender = c < 3 ? Gender.Male : Gender.Female;
            students.Add(s);
            room.Seats[0, c].Student = s;
        }
        var solver = new SeatingSolver(room, students, [])
        {
            Seed = 20261215,
            SearchRandomness = 0
        };
        var placeable = new HashSet<string>(students.Select(s => s.Id));
        InvokeSolver(solver, "BalanceDeskmatesWithinRows", placeable,
            new Dictionary<string, SeatingSolver.AllowedSeatDomain>());
        foreach (List<int> desk in room.DeskmateGroups)
        {
            HashSet<Gender> genders = new(desk.Select(col => room.Seats[0, col].Student.Gender));
            Assert(genders.Count == 2, "多人桌轮换后仍有整桌同性：" + string.Join(",", desk));
        }
        HashSet<string> seated = new(room.GetActiveSeats()
            .Where(seat => seat.Student != null).Select(seat => seat.Student.Id));
        Assert(seated.SetEquals(placeable), "多人桌轮换后学生集合发生变化");
    }

    private static void LnsDeadEndUsesRelocationBacktracking()
    {
        var room = new Classroom(1, 3) { HasDeskmates = false };
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        List<Student> students = [a, b, c];
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = c;
        var alwaysBad = new SeatingRule(RuleType.DistanceAtLeast, "始终未满足")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"],
            Priority = RulePriority.Medium
        };
        alwaysBad.SetParam(SeatingRule.ParamKeys.Distance, "99");
        alwaysBad.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
        var engine = new RuleEngine(room, students, [alwaysBad]);
        var solver = new SeatingSolver(room, students, [alwaysBad])
        {
            Strength = SolveStrength.High,
            Seed = 20261215,
            SearchRandomness = 0
        };
        // 同域大小但互相重叠：a{0,2}, b{1,2}, c{0,1}。
        // 重建顺序 a→b→c 时，a 占 0、b 占 1，c 无直接空座；轻量回溯应把 a 换到 2、c 放到 0。
        SeatingSolver.AllowedSeatDomain fullDomain = SeatingSolver.AllowedSeatDomain.CreateFull(
            room.GetActiveSeats(), room.Rows, room.Columns);
        SetSolverField(solver, "_hardAllowedSeats", new Dictionary<string, SeatingSolver.AllowedSeatDomain>
        {
            ["a"] = RestrictSeatDomain(room, fullDomain, [0, 2]),
            ["b"] = RestrictSeatDomain(room, fullDomain, [1, 2]),
            ["c"] = RestrictSeatDomain(room, fullDomain, [0, 1])
        });
        double[] penalties = new double[RuleEngine.PriorityLevelCount];
        int[] violations = new int[RuleEngine.PriorityLevelCount];
        double[] sums = new double[RuleEngine.PriorityLevelCount];
        double[] worst = new double[RuleEngine.PriorityLevelCount];
        engine.FastEvaluateByPriority(penalties, violations, sums, worst);
        SetSolverArray(solver, "_curPenalties", penalties);
        SetSolverArray(solver, "_curViolations", violations);
        SetSolverArray(solver, "_curDeviationSums", sums);
        SetSolverArray(solver, "_curWorstDeviations", worst);
        SetSolverArray(solver, "_bestPenalties", (double[])penalties.Clone());
        SetSolverArray(solver, "_bestViolations", (int[])violations.Clone());
        SetSolverArray(solver, "_bestDeviationSums", (double[])sums.Clone());
        SetSolverArray(solver, "_bestWorstDeviations", (double[])worst.Clone());
        MethodInfo save = typeof(SeatingSolver).GetMethod("SaveAssignment", BindingFlags.Instance | BindingFlags.NonPublic);
        StudentSeatPair[] best = (StudentSeatPair[])save.Invoke(solver, null);
        List<Seat> movable = (List<Seat>)InvokeSolver(solver, "CollectMovableSeats");
        SetSolverField(solver, "_lnsAttempts", 1);
        var sw = Stopwatch.StartNew();
        bool accepted = (bool)InvokeSolver(solver, "TryDestroyAndRebuildOnce",
            sw, movable, CancellationToken.None, long.MaxValue);
        sw.Stop();
        Assert(!accepted, "目标分数相同的重建不应被误判为严格改进");
        Assert((int)GetSolverField(solver, "_lnsBacktrackSearches") == 1,
            "LNS 死路未触发一次轻量回溯搜索");
        Assert((int)GetSolverField(solver, "_lnsRepairMoves") == 2,
            "LNS 换位回溯未执行 2 次移动（a→空座、c→a 原位）");
        Assert((int)GetSolverField(solver, "_lnsRebuildCompleted") == 1,
            "轻量回溯修复后重建仍被计为未完成");
        AssertLayout(room, ["a", "b", "c"]);
    }

    private static SeatingResult SolveDiagnosticScenario(SeatingQualityDiagnostics.Scenario sc)
        => SolveDiagnosticScenario(sc, out _);

    private static SeatingResult SolveDiagnosticScenario(SeatingQualityDiagnostics.Scenario sc,
        out SeatingSolver solver)
    {
        solver = new SeatingSolver(sc.Room, sc.Students, sc.Rules)
        {
            Strength = sc.Strength,
            MaxSeconds = sc.MaxSeconds,
            Seed = SeatingQualityDiagnostics.FixedSeed,
            SearchRandomness = sc.Randomness,
            UseGeneticAlgorithm = sc.Ga,
            UseParetoPopulation = false
        };
        if (sc.History.Count > 0) solver.SetHistorySnapshots(sc.History);
        return solver.Solve();
    }

    /// <summary>
    /// 收尾“补刀—修复交替”只认未满足规则数的净减少：S5 因交替多满足一条 Medium 规则而被采纳，
    /// S3 交替后没有减少任何层的未满足规则数，整体回滚到交替前的布局与目标。
    /// </summary>
    private static void FinalAlternateRepairAcceptsOnlyFewerUnmetRules()
    {
        var improved = SeatingQualityDiagnostics.BuildS5();
        SeatingResult improvedResult = SolveDiagnosticScenario(improved, out SeatingSolver improvedSolver);
        Assert(improvedResult.IsSuccess
            && improvedResult.HardConstraintsSatisfied == improvedResult.HardConstraintsTotal,
            "收尾交替采纳场景应满足全部硬约束");
        Assert((int)GetSolverField(improvedSolver, "_alternateRepairAttempts") == 1,
            "收尾补刀—修复交替未按预期执行一次");
        Assert((int)GetSolverField(improvedSolver, "_alternateRepairAccepted") == 1,
            "收尾交替未采纳严格减少未满足规则数的修复结果");
        Assert(improvedResult.BestObjective[RulePriority.Medium].UnmetCount == 3,
            "收尾交替采纳后 Medium 未满足规则数偏离预期");
        Assert(improvedResult.BestObjective[RulePriority.Low].UnmetCount == 1
            && improvedResult.BestObjective[RulePriority.Low].DeviationSum <= 0.4643 + 1e-9,
            "收尾交替采纳后低优先级层被额外牺牲");
        Assert(SeatingQualityDiagnostics.LayoutHash(improved.Room) == "279F83BADD5FA575",
            "收尾交替采纳后布局指纹漂移：" + SeatingQualityDiagnostics.LayoutHash(improved.Room));

        var rolledBack = SeatingQualityDiagnostics.BuildS3();
        SeatingResult rolledBackResult = SolveDiagnosticScenario(rolledBack, out SeatingSolver rolledBackSolver);
        Assert(rolledBackResult.IsSuccess
            && rolledBackResult.HardConstraintsSatisfied == rolledBackResult.HardConstraintsTotal,
            "收尾交替回滚场景应满足全部硬约束");
        Assert((int)GetSolverField(rolledBackSolver, "_alternateRepairAttempts") == 1,
            "无改善场景未按预期执行交替尝试");
        Assert((int)GetSolverField(rolledBackSolver, "_alternateRepairAccepted") == 0,
            "未减少未满足规则数时收尾交替仍改写了结果");
        Assert(rolledBackResult.BestObjective[RulePriority.Medium].UnmetCount == 3
            && rolledBackResult.BestObjective[RulePriority.Low].UnmetCount == 2,
            "收尾交替回滚后各层未满足规则数发生变化");
        Assert(SeatingQualityDiagnostics.LayoutHash(rolledBack.Room) == "7861676116A3D8E1",
            "收尾交替回滚后布局指纹漂移：" + SeatingQualityDiagnostics.LayoutHash(rolledBack.Room));
    }

    private static void DeterministicLnsLowMajorOffenderNeighborhood()
    {
        var sc = SeatingQualityDiagnostics.BuildS3();
        SeatingResult result = SolveDiagnosticScenario(sc);
        Assert(result.IsSuccess && result.HardConstraintsSatisfied == result.HardConstraintsTotal,
            "S3 诊断场景应满足全部硬约束");
        Assert(result.BestObjective[RulePriority.Medium].UnmetCount == 3
            && result.BestObjective[RulePriority.Medium].DeviationSum <= 0.3207
            && result.BestObjective[RulePriority.Medium].WorstDeviation <= 0.25 + 1e-9,
            "S3 确定性 Low 重大违规邻域收尾未按预期降低 Medium 偏差");
        Assert(result.BestObjective[RulePriority.Low].UnmetCount == 2,
            "S3 低优先级违规规则数偏离预期");
        Assert(SeatingQualityDiagnostics.LayoutHash(sc.Room) == "7861676116A3D8E1",
            "S3 诊断指纹漂移：" + SeatingQualityDiagnostics.LayoutHash(sc.Room));
        // 收尾交替会多跑一轮有限预算陡降修复；S3 未能减少任何层未满足规则数，布局回滚但评估数计入。
        Assert(result.Evaluations == 34686,
            "S3 评估次数偏离锁定值：" + result.Evaluations);
    }

    private static void DeterministicLnsLowFocusWithAmpleEmptySeats()
    {
        var sc = SeatingQualityDiagnostics.BuildS5();
        SeatingResult result = SolveDiagnosticScenario(sc);
        Assert(result.IsSuccess && result.HardConstraintsSatisfied == result.HardConstraintsTotal,
            "S5 诊断场景应满足全部硬约束");
        // 收尾“补刀—修复交替”在补刀重排后又多满足了一条 Medium 规则，且未增加任何层的未满足规则数。
        Assert(result.BestObjective[RulePriority.Medium].UnmetCount == 3
            && result.BestObjective[RulePriority.Medium].DeviationSum <= 0.111963 + 1e-9
            && result.BestObjective[RulePriority.Medium].WorstDeviation <= 0.045605 + 1e-9,
            "S5 收尾交替后未按预期降低 Medium 偏差：未满足="
            + result.BestObjective[RulePriority.Medium].UnmetCount
            + "，偏差和=" + result.BestObjective[RulePriority.Medium].DeviationSum.ToString("0.######")
            + "，最坏=" + result.BestObjective[RulePriority.Medium].WorstDeviation.ToString("0.######"));
        Assert(result.BestObjective[RulePriority.Low].UnmetCount == 1
            && result.BestObjective[RulePriority.Low].DeviationSum <= 0.4643 + 1e-9,
            "S5 低层规则聚焦未按预期降低 Low 偏差");
        Assert(SeatingQualityDiagnostics.LayoutHash(sc.Room) == "279F83BADD5FA575",
            "S5 诊断指纹漂移：" + SeatingQualityDiagnostics.LayoutHash(sc.Room));
        Assert(result.Evaluations == 50501,
            "S5 评估次数偏离锁定值：" + result.Evaluations);
    }

    private static void FixedBenchmarkDeterministic()
    {
        BenchmarkMetrics tightFirst = SeatingBenchmark.RunTightOverlapScenario();
        BenchmarkMetrics tightSecond = SeatingBenchmark.RunTightOverlapScenario();
        Assert(tightFirst.DeterministicKey == tightSecond.DeterministicKey,
            "固定基准在相同种子与随机度下算法指标不一致");
        Assert(tightFirst.IsSuccess && tightFirst.LnsAttempts == 120,
            "固定基准未执行预期的完整 High LNS 尝试");
        Assert(tightFirst.LayoutHash == "9714EDD6CE240E26",
            "tight-overlap-16 基准指纹漂移：" + tightFirst.LayoutHash);
        Assert(tightFirst.Evaluations == 10503,
            "tight-overlap-16 评估次数偏离锁定值：" + tightFirst.Evaluations);
        Assert(tightFirst.LnsBacktrackSearches > 0 && tightFirst.LnsRepairMoves > 0,
            "紧域固定基准未覆盖 LNS 轻量回溯修复");
        Assert(tightFirst.LnsRebuildCompleted >= 115,
            "紧域固定基准重建完成率异常偏低：" + tightFirst.LnsRebuildCompleted + "/" + tightFirst.LnsAttempts);

        BenchmarkMetrics fixedFirst = SeatingBenchmark.RunFixedScenario();
        BenchmarkMetrics fixedSecond = SeatingBenchmark.RunFixedScenario();
        Assert(fixedFirst.DeterministicKey == fixedSecond.DeterministicKey,
            "fixed-high-30 在相同种子与随机度下算法指标不一致");
        Assert(fixedFirst.IsSuccess && fixedFirst.LnsAttempts == 120,
            "fixed-high-30 未执行预期的完整 High LNS 尝试");
        Assert(fixedFirst.LayoutHash == "C9FA29EBF869B696",
            "fixed-high-30 基准指纹漂移：" + fixedFirst.LayoutHash);
        Assert(fixedFirst.Evaluations == 15441,
            "fixed-high-30 评估次数偏离锁定值：" + fixedFirst.Evaluations);
        Assert(fixedFirst.BestObjective[RulePriority.Low].UnmetCount <= 1
            && fixedFirst.BestObjective[RulePriority.Low].DeviationSum <= 0.2 + 1e-9,
            "fixed-high-30 低优先级层质量未达到优化后水平：未满足="
            + fixedFirst.BestObjective[RulePriority.Low].UnmetCount + "，偏差和="
            + fixedFirst.BestObjective[RulePriority.Low].DeviationSum);
        Assert(fixedFirst.FullEvaluations <= 50,
            "fixed-high-30 的 LNS/修复仍频繁整表失效重算：全量=" + fixedFirst.FullEvaluations);

        BenchmarkMetrics tightVerified = SeatingBenchmark.RunTightOverlapScenario(verifyIncremental: true);
        Assert(tightVerified.VerificationError == null,
            "紧域固定基准增量评价一致性校验失败：" + tightVerified.VerificationError);
        Assert(tightVerified.DeterministicKey == tightFirst.DeterministicKey,
            "开启增量校验后紧域固定基准指标发生变化");
    }

    private static void UndoSavePointTracksLatestSave()
    {
        var tracker = new UndoSavePoint();
        long initial = tracker.SavedToken;
        Assert(initial != 0, "初始保存点令牌不应为 0");
        Assert(tracker.TokenForCurrentState(false) == initial,
            "未修改状态未继承当前保存点");
        Assert(tracker.TokenForCurrentState(true) == 0,
            "已修改状态的撤销快照不应被标为保存点");
        Assert(tracker.IsSaved(initial) && !tracker.IsSaved(0),
            "保存点判断未拒绝空令牌或误判有效令牌");

        long stateA = tracker.TokenForCurrentState(false);
        tracker.MarkSaved();
        long stateB = tracker.TokenForCurrentState(false);
        Assert(stateB != stateA && tracker.IsSaved(stateB) && !tracker.IsSaved(stateA),
            "新保存后旧保存点仍被当成干净状态");

        tracker.Reset();
        Assert(!tracker.IsSaved(stateB) && tracker.IsSaved(tracker.TokenForCurrentState(false)),
            "重置保存点后旧令牌未失效");
    }

    private static void UndoHistoryTransferPreservesStackOrder()
    {
        Stack<string> source = new();
        source.Push("first");
        source.Push("second");
        source.Push("third");
        string[] exported = UndoHistoryTransfer.Export(source);
        Assert(exported.Length == 3 && exported[0] == "third" && exported[1] == "second" && exported[2] == "first",
            "撤销栈导出顺序应从栈顶到栈底");
        Assert(source.Count == 3 && source.Peek() == "third", "导出撤销栈不应修改原栈");

        Stack<string> restored = new();
        restored.Push("stale");
        UndoHistoryTransfer.Import(restored, exported);
        Assert(restored.Count == 3 && restored.Peek() == "third",
            "恢复撤销栈后栈顶应为最近一次可撤销操作");
        restored.Pop();
        Assert(restored.Pop() == "second" && restored.Pop() == "first",
            "恢复撤销栈时操作顺序被颠倒");

        UndoHistoryTransfer.Import(restored, null);
        Assert(restored.Count == 0, "恢复空历史应清空撤销栈");
        Assert(UndoHistoryTransfer.Export(new Stack<string>()).Length == 0
            && UndoHistoryTransfer.Export<string>(null).Length == 0,
            "空栈与空引用应导出为空数组");
    }

    private static void DeferredRefreshGateSkipsHiddenUntilActivated()
    {
        var gate = new DeferredRefreshGate();
        Assert(gate.IsActive && gate.CanRefreshNow() && !gate.IsPending,
            "初始可见页面应允许立即刷新");
        gate.Deactivate();
        Assert(!gate.IsActive && !gate.CanRefreshNow(), "隐藏页面不应立即刷新");
        Assert(!gate.CanRefreshNow() && gate.IsPending && gate.DeferredEvents == 2,
            "隐藏期间多次事件应合并记录待刷新");
        Assert(gate.Activate() && gate.IsActive && !gate.IsPending,
            "重新显示时应报告有待补刷新");
        Assert(gate.CanRefreshNow(), "激活后的可见页面应允许立即刷新");
        gate.Deactivate();
        Assert(!gate.Activate(), "隐藏期间无新事件时激活不应重复补刷新");
        gate.MarkRefreshed();
        Assert(!gate.IsPending, "MarkRefreshed 未清除待刷新标记");
    }

    private static void AsyncOperationGateSerializesConcurrentFlows()
    {
        var gate = new AsyncOperationGate();
        Assert(!gate.IsBusy, "新异步闸门应处于空闲状态");
        Assert(gate.TryEnter(out IDisposable first), "空闲异步闸门应可进入");
        Assert(gate.IsBusy, "进入后应标记忙碌");
        Assert(gate.TryEnter(out IDisposable nested), "同一异步调用链应允许嵌套进入");
        nested.Dispose();
        Assert(gate.IsBusy, "释放嵌套租约不应提前释放外层闸门");
        first.Dispose();
        first.Dispose();
        Assert(!gate.IsBusy, "释放外层租约后应恢复空闲");

        bool asyncEntered = false, asyncNested = false;
        Func<Task> asyncFlow = async () =>
        {
            if (!gate.TryEnter(out IDisposable outer)) return;
            try
            {
                asyncEntered = true;
                await Task.Yield();
                if (gate.TryEnter(out IDisposable inner))
                {
                    asyncNested = true;
                    inner.Dispose();
                }
            }
            finally
            {
                outer.Dispose();
            }
        };
        asyncFlow().GetAwaiter().GetResult();
        Assert(asyncEntered && asyncNested, "跨 await 的同一异步流程应保持持有权并可重入");
        Assert(!gate.IsBusy, "异步流程结束后闸门未释放");

        const int threadWaitMs = 10000;
        using ManualResetEventSlim held = new(false);
        using ManualResetEventSlim attemptDone = new(false);
        Thread holder = new(() =>
        {
            if (!gate.TryEnter(out IDisposable lease))
            {
                attemptDone.Set();
                return;
            }
            try
            {
                held.Set();
                attemptDone.Wait(threadWaitMs);
            }
            finally
            {
                lease.Dispose();
            }
        });
        holder.IsBackground = true;
        holder.Start();
        Assert(held.Wait(threadWaitMs), "持有线程未能进入闸门");
        bool concurrentEntered = true;
        Thread other = new(() =>
        {
            if (gate.TryEnter(out IDisposable lease))
            {
                concurrentEntered = true;
                lease.Dispose();
            }
            else
            {
                concurrentEntered = false;
            }
            attemptDone.Set();
        });
        other.IsBackground = true;
        other.Start();
        Assert(other.Join(threadWaitMs), "并发尝试线程未结束");
        holder.Join(threadWaitMs);
        Assert(!concurrentEntered, "持有期间其他并发调用链不应进入闸门");
        Assert(!gate.IsBusy, "并发拒绝并释放后闸门应回到空闲");
        Assert(gate.TryEnter(out IDisposable again), "并发拒绝并释放后闸门应能重新进入");
        again.Dispose();
    }

    private static UiState MakeComparableUndoState(SeatingSnapshot snapshot, string name)
    {
        UiState state = new()
        {
            Name = name,
            Grade = "二年级",
            Notes = "备注",
            CurrentSnapshotIndex = 0,
            Room = new RoomLayoutState
            {
                Name = "教室",
                Rows = 2,
                Columns = 2,
                Direction = ClassroomDirection.North,
                PodiumWidth = 1,
                HasDeskmates = true,
                StudentsPerDesk = 2,
                Active = new[] { true, true, true, false },
                Labels = new Dictionary<int, string> { [0] = "讲台旁" },
                DeskmateGroups = new List<List<int>> { new() { 0, 1 } }
            }
        };
        state.Assignments["s1"] = new SeatPosition(0, 0);
        state.Snapshots.Add(snapshot);
        Student student = new("甲")
        {
            Id = "s1",
            Gender = Gender.Male,
            Height = 160,
            Vision = 5.0,
            StudentNumber = "01",
            Notes = "说明",
            Group = "一组",
            IsLeader = true,
            Grade = 90
        };
        student.CustomProperties["k"] = "v";
        state.Students.Add(student);
        SeatingRule rule = new(RuleType.VisionPriority, "视力优先")
        {
            Id = "r1",
            Priority = RulePriority.Medium,
            FolderId = "f1",
            StudentIds = ["s1"],
            StudentSelector = StudentSelectorType.Individual,
            StudentSelectorValue = "s1",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "2",
            IsEnabled = true
        };
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "80");
        state.Rules.Add(rule);
        state.RuleFolders.Add(new RuleFolder { Id = "f1", Name = "规则架", ParentId = "" });
        state.Settings["A"] = "1";
        return state;
    }

    private static void UndoStateComparerOnlyIgnoresClassInfo()
    {
        SeatingSnapshot sharedSnapshot = new() { Id = "snap1", Name = "快照" };
        UiState left = MakeComparableUndoState(sharedSnapshot, "旧班级名");
        UiState right = MakeComparableUndoState(sharedSnapshot, "新班级名");
        right.Grade = "三年级";
        right.Notes = "新备注";
        Assert(UndoStateComparer.OnlyClassInfoChanged(left, right),
            "仅班级名称/年级/备注变化时不应清空最近排座结果");
        Assert(!UndoStateComparer.OnlyClassInfoChanged(null, right)
            && !UndoStateComparer.OnlyClassInfoChanged(left, null),
            "空撤销状态不能被判定为仅班级信息变化");

        void MustDetect(Action<UiState> mutate, string message)
        {
            UiState other = MakeComparableUndoState(sharedSnapshot, "新班级名");
            other.Grade = "三年级";
            other.Notes = "新备注";
            mutate(other);
            Assert(!UndoStateComparer.OnlyClassInfoChanged(left, other), message);
        }

        MustDetect(s => s.Room.Active[3] = true, "停用座位变化被误判为仅班级信息变化");
        MustDetect(s => s.Room.Labels[0] = "另一标签", "座位标签变化被误判为仅班级信息变化");
        MustDetect(s => s.Room.DeskmateGroups[0][1] = 0, "同桌分组变化被误判为仅班级信息变化");
        MustDetect(s => s.Room.Direction = ClassroomDirection.South, "教室方向变化被误判为仅班级信息变化");
        MustDetect(s => s.Assignments["s1"] = new SeatPosition(0, 1), "座位分配变化被误判为仅班级信息变化");
        MustDetect(s => s.CurrentSnapshotIndex = 1, "当前快照索引变化被误判为仅班级信息变化");
        MustDetect(s => s.Snapshots[0] = new SeatingSnapshot { Id = "snap1", Name = "快照" },
            "快照列表替换被误判为仅班级信息变化");
        MustDetect(s => s.Students[0].Height = 161, "学生字段变化被误判为仅班级信息变化");
        MustDetect(s => s.Students[0].CustomProperties["k"] = "w", "学生自定义属性变化被误判为仅班级信息变化");
        MustDetect(s => s.Students.Add(new Student("乙") { Id = "s2" }), "学生数量变化被误判为仅班级信息变化");
        MustDetect(s => s.Rules[0].SetParam(SeatingRule.ParamKeys.MinSatisfaction, "81"),
            "规则参数变化被误判为仅班级信息变化");
        MustDetect(s => s.Rules[0].IsEnabled = false, "规则启停变化被误判为仅班级信息变化");
        MustDetect(s => s.Rules.Add(new SeatingRule(RuleType.HeightSort, "新规则") { Id = "r2" }),
            "规则数量变化被误判为仅班级信息变化");
        MustDetect(s => s.RuleFolders[0].Name = "新规则架", "规则架变化被误判为仅班级信息变化");
        MustDetect(s => s.Settings["A"] = "2", "班级级设置变化被误判为仅班级信息变化");
    }

    private static void StartupRecoveryPolicyGuardsSessionAndDirty()
    {
        Assert(!AutoSaveProvenance.CanPersistSessionState(false)
            && AutoSaveProvenance.CanPersistSessionState(true),
            "标签页初始化完成前不得写入会话清单");
        Assert(AutoSaveProvenance.ShouldMarkRestoredTabDirty(true, false),
            "自动保存恢复出的标签必须标记为未保存");
        Assert(!AutoSaveProvenance.ShouldMarkRestoredTabDirty(true, true),
            "已为未保存的恢复标签不应重复推进修订");
        Assert(!AutoSaveProvenance.ShouldMarkRestoredTabDirty(false, false),
            "普通磁盘文件打开不应被标记为未保存");
        Assert(AutoSaveProvenance.ShouldMarkActiveAutoSaveDirty(true, "class.seat", false)
            && AutoSaveProvenance.ShouldMarkActiveAutoSaveDirty(false, "class.seat", true),
            "会话脏标记或正文差异都应把活动自动保存标签判为未保存");
        Assert(!AutoSaveProvenance.ShouldMarkActiveAutoSaveDirty(false, "class.seat", false),
            "与磁盘文件一致且会话干净时不应误标未保存");
        Assert(!AutoSaveProvenance.ShouldMarkActiveAutoSaveDirty(false, null, false),
            "无正式文件且会话干净时不应凭路径为空误标未保存");

        string recovery = TempFile("startup-recovery.seat");
        string autoSave = TempFile("startup-auto.seat");
        string missing = TempFile("startup-recovery-missing.seat");
        File.WriteAllText(recovery, "recovery");
        File.WriteAllText(autoSave, "autosave");
        DateTime baseTime = new(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(autoSave, baseTime);
        File.SetLastWriteTimeUtc(recovery, baseTime.AddSeconds(5));
        Assert(!AutoSaveProvenance.ShouldReuseStartupTabRecovery(true, false, recovery, autoSave),
            "会话标签未标记未保存时不应复用恢复副本");
        Assert(AutoSaveProvenance.ShouldReuseStartupTabRecovery(false, true, recovery, autoSave),
            "没有自动保存兜底时应沿用会话恢复副本");
        Assert(AutoSaveProvenance.ShouldReuseStartupTabRecovery(true, true, recovery, autoSave),
            "恢复副本比自动保存新时应优先恢复副本");
        File.SetLastWriteTimeUtc(recovery, baseTime.AddSeconds(-5));
        Assert(!AutoSaveProvenance.ShouldReuseStartupTabRecovery(true, true, recovery, autoSave),
            "自动保存比恢复副本新时不应让旧恢复副本覆盖");
        File.SetLastWriteTimeUtc(recovery, baseTime);
        Assert(!AutoSaveProvenance.ShouldReuseStartupTabRecovery(true, true, recovery, autoSave),
            "恢复副本与自动保存同时间时不应优先恢复副本");
        Assert(!AutoSaveProvenance.ShouldReuseStartupTabRecovery(false, true, missing, autoSave),
            "恢复副本不存在时不应复用");
    }

    private static void AutoSaveResidueCleanupRemovesOnlyOrphans()
    {
        string directory = Path.Combine(TempRoot, "autosave-cleanup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string baseName = "自动保存.seat";
        string body = Path.Combine(directory, baseName);
        string meta = body + ".meta";
        string backup = body + ".bak";
        string liveTemp = body + ".4242.aaa.tmp";
        string deadTemp = body + ".999999.bbb.tmp";
        string metaTemp = meta + ".7777.ccc.tmp";
        string backupTemp = backup + ".8888.ddd.tmp";
        string malformedTemp = body + ".oops.tmp";
        string unrelatedTemp = Path.Combine(directory, "other.999999.eee.tmp");
        foreach (string path in new[]
                 {
                     body, meta, backup, liveTemp, deadTemp, metaTemp, backupTemp,
                     malformedTemp, unrelatedTemp
                 })
            File.WriteAllText(path, "x");

        int removed = AutoSaveProvenance.CleanupOrphanedTempFiles(directory, baseName,
            pid => pid == 4242);
        Assert(removed == 3, "孤儿自动保存临时文件清理数量不正确：" + removed);
        Assert(!File.Exists(deadTemp) && !File.Exists(metaTemp) && !File.Exists(backupTemp),
            "已退出进程遗留的自动保存/元数据/备份临时文件未清理");
        Assert(File.Exists(liveTemp), "仍在运行的进程正在写入的临时文件不能删除");
        Assert(File.Exists(body) && File.Exists(meta) && File.Exists(backup),
            "自动保存正文、来源元数据与备份文件不能被清理");
        Assert(File.Exists(malformedTemp), "无法解析进程号的临时文件应保守保留");
        Assert(File.Exists(unrelatedTemp), "非自动保存前缀的临时文件不能删除");
        Assert(AutoSaveProvenance.CleanupOrphanedTempFiles(Path.Combine(directory, "missing"),
            baseName, _ => false) == 0, "目录不存在时应安全返回且不抛异常");
    }

    private static void RuleTreeMoveGuardMatchesExecution()
    {
        List<SeatingRule> rules =
        [
            new SeatingRule(RuleType.VisionPriority, "一") { Id = "r1" },
            new SeatingRule(RuleType.HeightSort, "二") { Id = "r2" },
            new SeatingRule(RuleType.GenderMix, "三") { Id = "r3" }
        ];
        List<RuleFolder> folders = [];
        Assert(!RuleTree.CanMoveSibling(rules, folders, rules[0], -1),
            "首条规则不应允许上移");
        Assert(!RuleTree.CanMoveSibling(rules, folders, rules[2], 1),
            "末条规则不应允许下移");
        Assert(!RuleTree.CanMoveSibling(rules, folders, rules[0], 2),
            "非法偏移量不应允许移动");
        Assert(RuleTree.CanMoveSibling(rules, folders, rules[0], 1),
            "首条规则应允许下移");
        Assert(RuleTree.MoveSibling(rules, folders, rules[0], 1)
            && rules[0].Id == "r2" && rules[1].Id == "r1",
            "顶层规则下移结果不正确");

        SeatingRule parent = new(RuleType.CompositeAnd, "规则组")
        {
            Id = "p1", IsComposite = true, CompositeOp = CompositeOperator.And,
            ChildRuleIds = ["c1", "c2"]
        };
        SeatingRule child1 = new(RuleType.VisionPriority, "子一") { Id = "c1" };
        SeatingRule child2 = new(RuleType.HeightSort, "子二") { Id = "c2" };
        rules.Add(parent);
        rules.Add(child1);
        rules.Add(child2);
        Assert(!RuleTree.CanMoveSibling(rules, folders, child1, -1),
            "组合规则首个子规则不应允许上移");
        Assert(RuleTree.CanMoveSibling(rules, folders, child1, 1)
            && RuleTree.MoveSibling(rules, folders, child1, 1)
            && parent.ChildRuleIds[0] == "c2" && parent.ChildRuleIds[1] == "c1",
            "组合子规则下移判定或执行结果不一致");
        Assert(!RuleTree.CanMoveSibling(rules, folders, child1, 1),
            "组合规则最后一个子规则不应允许下移");
    }

    private static void AutoSaveProvenanceGuardsRecovery()
    {
        string autoPath = TempFile("autosave-provenance.seat");
        string targetPath = TempFile("target-class.seat");
        DateTime targetWrite = new(2026, 12, 15, 22, 0, 0, DateTimeKind.Utc);
        DateTime newerWrite = targetWrite.AddMilliseconds(500);
        AutoSaveMetadata meta = new()
        {
            ClassId = "class-A",
            SourcePath = targetPath,
            TabId = "tab-A",
            Revision = 42,
            SavedUtc = newerWrite
        };
        AutoSaveProvenance.Write(autoPath, meta);
        AutoSaveMetadata loaded = AutoSaveProvenance.Read(autoPath);
        Assert(loaded != null && loaded.ClassId == "class-A"
            && AutoSaveProvenance.PathsEqual(loaded.SourcePath, targetPath)
            && loaded.TabId == "tab-A" && loaded.Revision == 42
            && loaded.SavedUtc == newerWrite,
            "自动保存来源元数据往返不一致");
        Assert(AutoSaveProvenance.Read(Path.Combine(TempRoot, "missing-meta.seat")) == null,
            "缺失元数据应返回 null");
        Assert(!File.Exists(autoPath), "元数据不应写入自动保存正文路径");

        // 来源、班级、标签都匹配且自动保存确实更新：允许恢复。
        Assert(AutoSaveProvenance.CanRestoreForTarget(loaded, true, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", targetPath, true),
            "匹配来源且确实更新的自动保存应可恢复");
        // 崩溃窗口内的旧自动保存（早于或等于目标磁盘文件修改时间）不得当成更新。
        Assert(!AutoSaveProvenance.CanRestoreForTarget(loaded, true, targetPath, "class-A", "class-A",
                targetWrite, targetWrite, "tab-A", targetPath, true),
            "与目标文件同时间的旧自动保存不应恢复");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(loaded, true, targetPath, "class-A", "class-A",
                targetWrite.AddSeconds(-2), targetWrite, "tab-A", targetPath, true),
            "早于目标磁盘文件的自动保存不应回退覆盖");
        // 复制标签/另存共享 Class Id 但来源路径或标签不同：不得串写。
        Assert(!AutoSaveProvenance.CanRestoreForTarget(loaded, true,
                TempFile("other-target.seat"), "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", null, false),
            "来源路径不同的自动保存不应恢复到其他文件");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(loaded, true, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-B", targetPath, true),
            "标签 Id 不匹配时自动保存不应串到当前标签");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(loaded, true, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", TempFile("other-session.seat"), false),
            "会话记录的活动路径不匹配时不应恢复");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(loaded, true, targetPath, "class-B", "class-A",
                newerWrite, targetWrite, "tab-A", targetPath, true),
            "班级 Id 不匹配时不应恢复自动保存");
        AutoSaveMetadata staleMeta = new()
        {
            ClassId = "class-A",
            SourcePath = targetPath,
            TabId = "tab-A",
            Revision = 41,
            SavedUtc = targetWrite
        };
        Assert(!AutoSaveProvenance.CanRestoreForTarget(staleMeta, true, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", targetPath, true),
            "来源元数据记录时间不晚于目标文件时不应恢复");

        // 旧版无元数据：只有会话证明同一标签未保存同路径时才兼容兜底。
        Assert(AutoSaveProvenance.CanRestoreForTarget(null, false, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", targetPath, true),
            "旧版有会话未保存凭证的较新自动保存应可兼容恢复");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(null, false, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", targetPath, false),
            "旧版无元数据且会话未标记未保存时不应恢复");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(null, false, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, null, null, true),
            "旧版无元数据且缺少标签凭据时不应恢复");
        Assert(!AutoSaveProvenance.CanRestoreForTarget(null, true, targetPath, "class-A", "class-A",
                newerWrite, targetWrite, "tab-A", targetPath, true),
            "元数据文件存在但无法解析/哈希不一致时不得退回旧版会话兜底");

        // 启动时自动保存归属：必须同时匹配班级、标签与来源路径。
        Assert(AutoSaveProvenance.IsOwnedByTab(loaded, "class-A", "tab-A", targetPath),
            "完全匹配来源的活动标签应接管自动保存");
        Assert(!AutoSaveProvenance.IsOwnedByTab(loaded, "class-A", "tab-B", targetPath),
            "不同标签不得接管自动保存");
        Assert(!AutoSaveProvenance.IsOwnedByTab(loaded, "class-A", "tab-A", TempFile("other.seat")),
            "不同文件路径不得接管自动保存");
        Assert(!AutoSaveProvenance.IsOwnedByTab(null, "class-A", "tab-A", targetPath),
            "缺失元数据时不得直接接管自动保存");

        // 旧版恢复副本：仅 LastClassFile 与被恢复班级 Id 相同才绑定路径，避免另存/覆盖错班。
        Assert(AutoSaveProvenance.SelectLegacyRecoveryPath("class-A", targetPath, "class-A") == targetPath,
            "同班级的旧版恢复副本应绑定原文件路径");
        Assert(AutoSaveProvenance.SelectLegacyRecoveryPath("class-A", targetPath, "class-B") == null,
            "不同班级的旧版恢复副本不得绑定 LastClassFile");
        Assert(AutoSaveProvenance.SelectLegacyRecoveryPath("class-A", targetPath, null) == null
            && AutoSaveProvenance.SelectLegacyRecoveryPath("class-A", "", "class-A") == null,
            "无法确认来源班级时不应绑定旧路径");

        // 文档身份：复制标签/另存到不同路径时生成独立标识。
        string id1 = DocumentIdentity.CreateNewId();
        string id2 = DocumentIdentity.CreateNewId();
        Assert(!string.IsNullOrEmpty(id1) && !string.IsNullOrEmpty(id2) && id1 != id2,
            "新文档 Id 应非空且互不相同");
        Assert(DocumentIdentity.NeedsNewIdentityOnSaveAs(targetPath, TempFile("save-as-new.seat")),
            "另存到不同路径应生成新 Class Id");
        Assert(!DocumentIdentity.NeedsNewIdentityOnSaveAs(targetPath, targetPath)
            && !DocumentIdentity.NeedsNewIdentityOnSaveAs(targetPath, targetPath.ToUpperInvariant()),
            "覆盖当前文件路径不应更换 Class Id");
        Assert(DocumentIdentity.NeedsNewIdentityOnSaveAs(null, targetPath),
            "未保存文档首次保存到文件应建立独立文件身份");

        AutoSaveProvenance.Delete(autoPath);
        Assert(!File.Exists(autoPath) && AutoSaveProvenance.GetMetadataPath(autoPath) != null
            && !File.Exists(AutoSaveProvenance.GetMetadataPath(autoPath)),
            "作废自动保存时应同时清理来源元数据");
    }

    private static void AutoSaveProvenanceValidatesContentHash()
    {
        string autoPath = TempFile("autosave-hash.seat");
        string targetPath = TempFile("target-hash.seat");
        File.WriteAllText(autoPath, "autosave-body-v1");
        string hash1 = AutoSaveProvenance.ComputeContentHash(autoPath);
        Assert(!string.IsNullOrEmpty(hash1) && hash1.Length == 64,
            "自动保存正文 SHA-256 应为 64 位十六进制：" + hash1);
        Assert(AutoSaveProvenance.ComputeContentHash(TempFile("missing-body.seat")) == null,
            "正文不存在时不应计算哈希");
        AutoSaveMetadata meta = new()
        {
            ClassId = "class-A",
            SourcePath = targetPath,
            TabId = "tab-A",
            Revision = 1,
            SavedUtc = new DateTime(2026, 12, 15, 23, 0, 0, DateTimeKind.Utc),
            ContentHash = hash1
        };
        AutoSaveProvenance.Write(autoPath, meta);
        AutoSaveMetadata loaded = AutoSaveProvenance.Read(autoPath);
        Assert(loaded != null && loaded.ContentHash == hash1,
            "元数据记录的正文哈希应能往返并通过一致性校验");

        File.WriteAllText(autoPath, "autosave-body-v2-newer");
        Assert(AutoSaveProvenance.Read(autoPath) == null,
            "正文已更新但元数据哈希仍是旧值时，应判为元数据失效");
        string hash2 = AutoSaveProvenance.ComputeContentHash(autoPath);
        AutoSaveProvenance.Write(autoPath, new AutoSaveMetadata
        {
            ClassId = meta.ClassId,
            SourcePath = meta.SourcePath,
            TabId = meta.TabId,
            Revision = 2,
            SavedUtc = meta.SavedUtc.AddSeconds(1),
            ContentHash = hash2
        });
        AutoSaveMetadata repaired = AutoSaveProvenance.Read(autoPath);
        Assert(repaired != null && repaired.ContentHash == hash2 && repaired.Revision == 2,
            "按新正文重写元数据后应恢复有效");

        AutoSaveProvenance.DeleteMetadata(autoPath);
        Assert(File.Exists(autoPath) && !File.Exists(AutoSaveProvenance.GetMetadataPath(autoPath)),
            "仅清理元数据时不应删除自动保存正文");
    }

    private static void SolutionSpaceEstimateLargeCountsDoNotOverflow()
    {
        // 无约束 100 人 100 座：精确计数 100!，旧实现 double 连乘溢出为 Infinity。
        List<List<int>> full = [];
        List<int> allSeats = [.. Enumerable.Range(0, 100)];
        for (int i = 0; i < 100; i++) full.Add(allSeats);
        SolutionSpaceEstimate exactEstimate = SolutionSpaceEstimator.Estimate(full, 100, new Random(7));
        double expectedLog = 0;
        for (int i = 1; i <= 100; i++) expectedLog += Math.Log10(i);
        Assert(exactEstimate.Success && exactEstimate.Exact && exactEstimate.Feasible,
            "大班精确估算状态异常");
        Assert(double.IsFinite(exactEstimate.Log10Count)
            && Math.Abs(exactEstimate.Log10Count - expectedLog) < 0.01,
            "100! 对数估算溢出或偏差过大：" + exactEstimate.Log10Count);
        Assert(!exactEstimate.Message.Contains("∞") && !exactEstimate.Message.Contains("NaN"),
            "大班精确估算提示出现非有限数值：" + exactEstimate.Message);

        // 200 人 200 座、每人禁止一个座位：走采样分支，单个样本的乘积远超 double 上限。
        List<List<int>> sampling = [];
        for (int i = 0; i < 200; i++)
        {
            List<int> domain = [];
            for (int seat = 0; seat < 200; seat++)
                if (seat != i) domain.Add(seat);
            sampling.Add(domain);
        }
        SolutionSpaceEstimate sampleEstimate = SolutionSpaceEstimator.Estimate(sampling, 200, new Random(7));
        Assert(sampleEstimate.Success && sampleEstimate.Feasible && !sampleEstimate.Exact,
            "大班采样估算状态异常");
        Assert(double.IsFinite(sampleEstimate.Log10Count) && sampleEstimate.Log10Count > 0,
            "大班采样估算溢出为无穷或零：" + sampleEstimate.Log10Count);
        Assert(!sampleEstimate.Message.Contains("∞") && !sampleEstimate.Message.Contains("NaN"),
            "大班采样估算提示出现非有限数值：" + sampleEstimate.Message);
    }

    private static void SolverBoundaryInputsRemainCorrect()
    {
        // 0 人班：正常完成且不产生座位分配。
        var emptyRoom = new Classroom(2, 2);
        SeatingResult emptyResult = new SeatingSolver(emptyRoom, [], []).Solve();
        Assert(emptyResult != null && emptyResult.IsSuccess
            && emptyResult.StopReason == SolveStopReason.Completed
            && emptyResult.Message.Contains("还没有学生"),
            "0 人班应正常完成并说明没有学生：" + emptyResult?.Message);
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 2; c++)
                Assert(emptyRoom.Seats[r, c].Student == null, "0 人班不应产生座位分配");
        var emptyRule = new SeatingRule(RuleType.MustBeFrontRow, "空班前排")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Hard
        };
        emptyRule.SetParam(SeatingRule.ParamKeys.N, 1);
        SeatingResult emptyWithRule = new SeatingSolver(new Classroom(2, 2), [], [emptyRule]).Solve();
        Assert(emptyWithRule.IsSuccess && emptyWithRule.HasHardConstraints
            && emptyWithRule.HardConstraintsTotal == 1 && emptyWithRule.HardConstraintsSatisfied == 1
            && emptyWithRule.RuleAnalyses.Count == 1,
            "0 人班边界结果缺少规则统计：" + emptyWithRule.HardConstraintsSatisfied + "/"
            + emptyWithRule.HardConstraintsTotal + " analyses=" + emptyWithRule.RuleAnalyses.Count);

        // 座位不足与全部停用：明确报告 InfeasibleCount，不抛异常，并保留同口径规则评价。
        var tinyRoom = new Classroom(1, 1);
        var shortFixed = new SeatingRule(RuleType.FixedPosition, "固定甲")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        SeatingResult shortResult = new SeatingSolver(tinyRoom,
            [Student("a", "甲"), Student("b", "乙")], [shortFixed]).Solve();
        Assert(shortResult != null && !shortResult.IsSuccess
            && shortResult.StopReason == SolveStopReason.InfeasibleCount
            && shortResult.Message.Contains("有效座位"),
            "座位不足应报告 InfeasibleCount：" + shortResult?.StopReason + " / " + shortResult?.Message);
        Assert(shortResult.HasHardConstraints && shortResult.HardConstraintsTotal == 1
            && shortResult.HardConstraintsSatisfied == 0 && shortResult.TotalScore > 0
            && shortResult.Violations.Count == 1 && shortResult.RuleAnalyses.Count == 1,
            "座位不足边界结果缺少规则评价统计：" + shortResult.HardConstraintsSatisfied + "/"
            + shortResult.HardConstraintsTotal + " score=" + shortResult.TotalScore
            + " violations=" + shortResult.Violations.Count);

        var disabledRoom = new Classroom(2, 2);
        for (int r = 0; r < 2; r++)
            for (int c = 0; c < 2; c++)
                disabledRoom.Seats[r, c].IsActive = false;
        SeatingResult disabledResult = new SeatingSolver(disabledRoom,
            [Student("d1", "甲")], []).Solve();
        Assert(disabledResult != null && !disabledResult.IsSuccess
            && disabledResult.StopReason == SolveStopReason.InfeasibleCount,
            "全部座位停用时不应误报成功");

        // 多人同桌满座：4×6 教室、每桌 3 人、24 名学生全部落座且同桌评价可运行。
        var multiRoom = new Classroom(4, 6)
        {
            HasDeskmates = true,
            StudentsPerDesk = 3,
            DeskmateGroups = Classroom.GenerateDefaultDeskmateGroups(6, 3)
        };
        List<Student> multiStudents = [];
        for (int i = 0; i < 24; i++)
        {
            var s = Student("m" + i, "同桌" + i);
            s.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            multiStudents.Add(s);
        }
        var genderMix = new SeatingRule(RuleType.GenderMix, "性别搭配")
        {
            Id = "boundary-gender-mix",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        genderMix.ApplyCatalogDefaults();
        SeatingResult multiResult = new SeatingSolver(multiRoom, multiStudents, [genderMix])
        {
            MaxSeconds = 2,
            Seed = 20261215
        }.Solve();
        Assert(multiResult != null && multiResult.StopReason != SolveStopReason.InvalidInput
            && AllStudentsSeatedOnce(multiRoom, multiStudents),
            "多人同桌满座应完整落座");

        // 60×60 稀疏教室：大坐标下不越界、不丢学生。
        var sparseRoom = new Classroom(60, 60);
        List<Student> sparseStudents = [];
        for (int i = 0; i < 30; i++)
        {
            var s = Student("large" + i, "大教室" + i);
            s.Vision = 4.5 + (i % 5) * 0.1;
            sparseStudents.Add(s);
        }
        var vision = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            Id = "boundary-vision",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        vision.ApplyCatalogDefaults();
        var sparseWatch = Stopwatch.StartNew();
        SeatingResult sparseResult = new SeatingSolver(sparseRoom, sparseStudents, [vision])
        {
            MaxSeconds = 1,
            Seed = 20261215
        }.Solve();
        sparseWatch.Stop();
        Assert(sparseResult != null && AllStudentsSeatedOnce(sparseRoom, sparseStudents),
            "60×60 稀疏教室应完整落座");
        Assert(sparseWatch.ElapsedMilliseconds < 10000,
            "60×60 稀疏教室耗时异常：" + sparseWatch.ElapsedMilliseconds + " ms");

        // 60×60 满座（3600 人）：初始化、规则评价与收尾不能因域复制或估算退化为不可接受耗时。
        var fullRoom = new Classroom(60, 60);
        List<Student> fullStudents = new List<Student>(3600);
        for (int i = 0; i < 3600; i++)
        {
            var s = Student("f" + i, "满座" + i);
            s.Height = 150 + i % 40;
            fullStudents.Add(s);
        }
        var fullHeightSort = new SeatingRule(RuleType.HeightSort, "身高梯度")
        {
            Id = "boundary-full-height",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        fullHeightSort.ApplyCatalogDefaults();
        var fullWatch = Stopwatch.StartNew();
        SeatingResult fullResult = new SeatingSolver(fullRoom, fullStudents, [fullHeightSort])
        {
            MaxSeconds = 1,
            Seed = 20261215
        }.Solve();
        fullWatch.Stop();
        Assert(fullResult != null && AllStudentsSeatedOnce(fullRoom, fullStudents),
            "60×60 满座应完整落座");
        Assert(double.IsFinite(fullResult.FeasibleSolutionLog10)
            && !string.IsNullOrEmpty(fullResult.FeasibleSolutionSummary)
            && !fullResult.FeasibleSolutionSummary.Contains("∞")
            && !fullResult.FeasibleSolutionSummary.Contains("NaN"),
            "60×60 满座可行解估算应为有限数值：" + fullResult.FeasibleSolutionSummary);
        Assert(fullWatch.ElapsedMilliseconds < 15000,
            "60×60 满座耗时异常：" + fullWatch.ElapsedMilliseconds + " ms");
    }

    private static bool AllStudentsSeatedOnce(Classroom room, List<Student> students)
    {
        HashSet<string> seen = [];
        int seated = 0;
        for (int r = 0; r < room.Rows; r++)
        {
            for (int c = 0; c < room.Columns; c++)
            {
                Seat seat = room.Seats[r, c];
                Student student = seat.Student;
                if (student == null) continue;
                if (!seat.IsActive) return false;
                if (!seen.Add(student.Id)) return false;
                seated++;
            }
        }
        return seated == students.Count;
    }

    private static void LiveReferenceResolverReturnsLiveObjects()
    {
        Classroom originalRoom = new(2, 2);
        Seat oldSeat = originalRoom.Seats[0, 1];
        Classroom replacedRoom = new(2, 2);
        Seat liveSeat = LiveReferenceResolver.ResolveSeat(replacedRoom, oldSeat);
        Assert(liveSeat != null && ReferenceEquals(liveSeat, replacedRoom.Seats[0, 1])
            && !ReferenceEquals(liveSeat, oldSeat), "撤销/重做替换教室后旧座位引用未解析到活座位");
        Assert(LiveReferenceResolver.ResolveSeat(new Classroom(6, 8), oldSeat) != null,
            "按行列应从当前教室解析出对应座位");
        Assert(LiveReferenceResolver.ResolveSeat(new Classroom(1, 1), oldSeat) == null,
            "越界座位坐标不应解析出座位");
        Assert(LiveReferenceResolver.ResolveSeat(null, oldSeat) == null
            && LiveReferenceResolver.ResolveSeat(originalRoom, null) == null,
            "空教室或空座位应返回 null");

        Student oldStudent = Student("s1", "旧对象");
        Student live = Student("s1", "新对象");
        List<Student> students = [Student("s0", "其他人"), live];
        Assert(ReferenceEquals(LiveReferenceResolver.ResolveStudent(students, oldStudent), live),
            "旧学生引用应按 Id 解析到当前学生列表中的活对象");
        Assert(LiveReferenceResolver.ResolveStudent(students, "missing") == null
            && LiveReferenceResolver.ResolveStudent(students, (Student)null) == null,
            "不存在或空学生引用应返回 null");
    }

    private static void ImportCsvSkipsTitleRowBeforeHeader()
    {
        string csv = "高三(1)班学生名单\r\n"
            + "姓名,性别,身高,学号\r\n"
            + "张三,男,170,001\r\n"
            + "李四,女,160,002\r\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 2, "标题行被当成学生或表头被吞：" + rows.Count);
        Assert(rows[0].Student?.Name == "张三" && rows[1].Student?.Name == "李四",
            "标题行后的表头未能映射学生字段");
        Assert(rows[0].Student?.Height == 170 && rows[1].Student?.StudentNumber == "002",
            "标题行后数据列错位");

        string multiCellTitle = "班级,姓名,性别\r\n"
            + "姓名,性别,身高\r\n"
            + "张三,男,170\r\n";
        List<StudentImportRow> titled = StudentImportParser.ParseText(multiCellTitle);
        Assert(titled.Count == 1 && titled[0].Student?.Name == "张三",
            "含列名的标题行吞掉了真正表头：" + string.Join("|",
                titled.Select(r => r.Student?.Name ?? "<error>")));
        Assert(titled[0].Student?.Height == 170, "真正表头未生效导致身高列错位");
    }

    private static void AreaSelectorRejectsOutOfRangeRows()
    {
        Assert(!SeatingRule.TryParseAreaSelectorRows("前9排", 4, out _, out _),
            "前N排超过实际排数仍应判为无效");
        Assert(!SeatingRule.TryParseAreaSelectorRows("后9排", 4, out _, out _),
            "后N排超过实际排数仍应判为无效");
        Assert(!SeatingRule.TryParseAreaSelectorRows("第2-9排", 4, out _, out _),
            "第a-b排超过实际排数仍应判为无效");
        Assert(SeatingRule.ValidateAreaSelector("第2-4排", 4, out string okProblem) && okProblem == null,
            "范围内区域选择器被误判无效");
        Assert(!SeatingRule.ValidateAreaSelector("第2-9排", 4, out string boundProblem)
            && boundProblem != null && boundProblem.Contains("总排数"),
            "超界区域选择器缺少总排数提示：" + boundProblem);
        Assert(!SeatingRule.ValidateAreaSelector("乱写", 4, out string formatProblem)
            && formatProblem != null && formatProblem.Contains("格式"),
            "格式错误区域选择器提示不正确：" + formatProblem);

        var room = new Classroom(4, 1);
        var a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        var rule = new SeatingRule(RuleType.MustInSeatRange, "区域选择")
        {
            Id = "area-out-of-range",
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "第2-9排",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "2",
            Priority = RulePriority.Medium
        };
        List<string> preflight = new RuleEngine(room, [a], [rule]).CollectPreflightMessages();
        Assert(preflight.Any(m => m.Contains("超出教室实际总排数")),
            "ByArea 超界预检未提示：" + string.Join(" | ", preflight));
    }

    private static void PairRuleChecksAllStudentsBeyondThirty()
    {
        var room = new Classroom(10, 8);
        List<Student> students = [];
        List<string> ids = [];
        for (int i = 0; i < 32; i++)
        {
            Student student = Student("s" + i, "学生" + i);
            students.Add(student);
            ids.Add(student.Id);
        }
        for (int i = 0; i < 30; i++)
            room.Seats[i / 8, i % 8].Student = students[i];
        room.Seats[9, 7].Student = students[30];
        room.Seats[9, 0].Student = students[31];

        var explicitRule = new SeatingRule(RuleType.DistanceAtMost, "显式名单距离")
        {
            Id = "pair-explicit-32",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [.. ids],
            PairAllRequired = true,
            Priority = RulePriority.Hard
        };
        explicitRule.SetParam(SeatingRule.ParamKeys.Distance, "12");
        Assert(!new RuleEngine(room, students, [explicitRule]).EvaluateRule(explicitRule),
            "显式名单超过30人时被截断，漏判最后两名学生的距离违规");

        var autoRule = new SeatingRule(RuleType.DistanceAtMost, "自动选择距离")
        {
            Id = "pair-auto-32",
            StudentSelector = StudentSelectorType.All,
            PairAllRequired = true,
            Priority = RulePriority.Hard
        };
        autoRule.SetParam(SeatingRule.ParamKeys.Distance, "12");
        Assert(!new RuleEngine(room, students, [autoRule]).EvaluateRule(autoRule),
            "自动匹配超过30人时被截断，漏判超限距离违规");
    }

    private static void DiagnosisPairContradictionRequiresSharedPair()
    {
        var cls = new ClassGroup { Classroom = new Classroom(2, 2) };
        cls.Students.Add(Student("a", "甲"));
        cls.Students.Add(Student("b", "乙"));
        cls.Students.Add(Student("c", "丙"));
        cls.Students.Add(Student("d", "丁"));
        var pos = new SeatingRule(RuleType.DeskmatePair, "要求同桌")
        {
            Id = "pos", Priority = RulePriority.Hard,
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["a", "b"]
        };
        var neg = new SeatingRule(RuleType.DeskmateForbidden, "禁止同桌")
        {
            Id = "neg", Priority = RulePriority.Hard,
            StudentSelector = StudentSelectorType.Individual, StudentIds = ["c", "d"]
        };
        cls.Rules.Add(pos);
        cls.Rules.Add(neg);
        List<string> messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(!messages.Any(m => m.Contains("互相矛盾")),
            "作用于不同学生的正反规则被误报矛盾：" + string.Join(" | ", messages));

        neg.StudentIds = ["b", "c"];
        messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(!messages.Any(m => m.Contains("互相矛盾")),
            "仅共享1名学生的正反规则不应构成同一对冲突：" + string.Join(" | ", messages));

        neg.StudentIds = ["a", "b"];
        messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(messages.Any(m => m.Contains("互相矛盾")),
            "共同作用于同一对学生时未诊断正反规则冲突");
    }

    private static void DuplicateStudentIdAmbiguousSeatsCleared()
    {
        string path = TempFile("duplicate-ambiguous-seats.seat");
        var cls = new ClassGroup { Name = "重名ID班", Classroom = new Classroom(3, 3) };
        var first = Student("dup", "首名");
        var second = Student("dup", "次名");
        cls.Students.Add(first);
        cls.Students.Add(second);
        cls.Classroom.Seats[0, 0].Student = first;
        cls.Classroom.Seats[0, 1].Student = first;
        cls.Classroom.Seats[0, 2].Student = first;
        var snap = new SeatingSnapshot { Name = "含重复ID", Rows = 3, Columns = 3 };
        snap.Assignments.Add(Pair("dup", 1, 0));
        cls.Snapshots.Add(snap);
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Students.Count == 2 && loaded.Students[0].Id == "dup"
            && loaded.Students[1].Id != "dup", "重复ID学生未重新编号");
        Assert(ReferenceEquals(loaded.Classroom.Seats[0, 0].Student, loaded.Students[0]),
            "首个座位应确定性归首名学生");
        Assert(loaded.Classroom.Seats[0, 1].Student == null
            && loaded.Classroom.Seats[0, 2].Student == null,
            "后续引用重复ID的座位不应静默绑到第一人");
        Assert(loaded.Snapshots.Count == 1 && loaded.Snapshots[0].Assignments.Count == 0,
            "快照中重复ID座位记录无法唯一归属，应清除而不是绑到第一人");
        Assert(loaded.LoadWarnings.Any(w => w.Contains("重复的学生 ID") && w.Contains("无法唯一确定归属")),
            "缺少重复ID座位归属冲突警告：" + string.Join(" | ", loaded.LoadWarnings));
    }

    private static void ExportBudgetLimitsPixels()
    {
        Assert(ExportBudget.TryComputePixels(500, 400, out int w, out int h, out bool downsampled, out string error)
            && error == null && w == 2000 && h == 1600 && !downsampled,
            "普通尺寸未按4倍导出：" + w + "x" + h + " down=" + downsampled);
        Assert(ExportBudget.TryComputePixels(10000, 10000, out w, out h, out downsampled, out error)
            && error == null && downsampled && (long)w * h <= ExportBudget.MaxPixels
            && w <= ExportBudget.MaxEdge && h <= ExportBudget.MaxEdge && w < 10000 && h < 10000,
            "超大座位图未限制像素/边长或未标记降采样：" + w + "x" + h + " down=" + downsampled);
        Assert(ExportBudget.TryComputePixels(100000, 100, out w, out h, out downsampled, out error)
            && error == null && downsampled && w <= ExportBudget.MaxEdge
            && (long)w * h <= ExportBudget.MaxPixels && w < 100000,
            "极端长宽比未限制边长或未标记降采样：" + w + "x" + h + " down=" + downsampled);
        Assert(ExportBudget.TryComputePixels(500, 400, out w, out h, out error)
            && error == null && w == 2000 && h == 1600,
            "旧签名导出预算结果应与带降采样标记的重载一致");
        Assert(!ExportBudget.TryComputePixels(0, 400, out _, out _, out downsampled, out error)
            && error != null && !downsampled,
            "非法尺寸应返回预算失败且不标记降采样");
    }

    private static void SeatingPrintLayoutPaginatesAndClipsPodium()
    {
        Assert(SeatingPrintLayout.DisplayClassName(null) == "未命名班级"
            && SeatingPrintLayout.DisplayClassName("") == "未命名班级"
            && SeatingPrintLayout.DisplayClassName("高一(1)班") == "高一(1)班"
            && SeatingPrintLayout.TitleText("") == "未命名班级 · 座位表"
            && SeatingPrintLayout.PageLabel(0, 6) == "第 1 / 6 页"
            && SeatingPrintLayout.PageLabel(5, 6) == "第 6 / 6 页",
            "打印/可打印网页标题回退与页码文案应统一");
        DateTime t = new(2026, 12, 19, 9, 30, 0);
        Assert(SeatingPrintLayout.FooterText(1, 6, SeatingPrintLayout.PrintTimeLabel, t)
                == "第 2 / 6 页 · 打印时间 2026-12-19 09:30"
            && SeatingPrintLayout.FooterText(5, 6, SeatingPrintLayout.ExportTimeLabel, t)
                == "第 6 / 6 页 · 导出时间 2026-12-19 09:30",
            "页脚打印时间/导出时间文案格式不一致");

        var north = new Classroom(60, 60);
        var east = new Classroom(60, 60) { Direction = ClassroomDirection.East };
        var south = new Classroom(13, 7) { Direction = ClassroomDirection.South };
        var west = new Classroom(7, 23) { Direction = ClassroomDirection.West };
        Assert(SeatingPrintLayout.GetPageCount(null) == 1
            && SeatingPrintLayout.GetOrthoTotal(null) == 0
            && SeatingPrintLayout.GetPageCount(north) == 6
            && SeatingPrintLayout.GetPageCount(east) == 6
            && SeatingPrintLayout.GetPageCount(south) == 2
            && SeatingPrintLayout.GetPageCount(west) == 3,
            "分页数未按垂直方向每页10行/列计算");
        foreach (Classroom room in new[] { north, east, south, west })
        {
            int total = SeatingPrintLayout.GetOrthoTotal(room);
            int pages = SeatingPrintLayout.GetPageCount(room);
            int covered = 0;
            for (int p = 0; p < pages; p++)
            {
                SeatingPrintLayout.GetPageSlice(room, p, out int start, out int count);
                Assert(start == covered && count == Math.Min(10, total - covered) && count > 0,
                    "分页切片出现缺口/重复/超长：" + room.Direction + " 第" + (p + 1) + "页 "
                    + start + "+" + count);
                covered += count;
            }
            Assert(covered == total, "分页切片未覆盖全部行/列：" + room.Direction + " " + covered + "/" + total);
        }
        SeatingPrintLayout.GetPageSlice(null, 0, out int emptyStart, out int emptyCount);
        Assert(emptyStart == 0 && emptyCount == 0, "空教室分页切片应为空");
        SeatingPrintLayout.GetPageSlice(north, 6, out int beyondStart, out int beyondCount);
        Assert(beyondStart == 60 && beyondCount == 0, "越界页不应返回任何行");

        // 东/西向 60 列、显式自动讲台 36 列居中（0 基第 12..47 列）：
        var east60 = new Classroom(60, 60)
        {
            Direction = ClassroomDirection.East,
            PodiumWidth = 0
        };
        Assert(SeatingPrintLayout.GetPodiumColumns(null) == 0
            && SeatingPrintLayout.GetPodiumColumns(new Classroom(2, 4)) == 4
            && SeatingPrintLayout.GetPodiumColumns(east60) == 36,
            "默认/自动讲台列数计算错误");
        Assert(!SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 0, 10, 54, 0, out _, out _),
            "第 1 页（第 1–10 列）不应出现讲台");
        Assert(!SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 50, 10, 54, 0, out _, out _),
            "第 6 页（第 51–60 列）不应出现讲台");
        Assert(SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 10, 10, 54, 0, out double top1, out double h1)
            && Math.Abs(top1 - 108) < 0.001 && Math.Abs(h1 - 432) < 0.001,
            "第 2 页讲台应只保留与第 13–20 列相交的 8 列：" + top1 + "/" + h1);
        Assert(SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 20, 10, 54, 0, out double top2, out double h2)
            && Math.Abs(top2) < 0.001 && Math.Abs(h2 - 540) < 0.001,
            "第 3 页讲台应完整覆盖本页 10 列：" + top2 + "/" + h2);
        Assert(SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 40, 10, 54, 0, out double top5, out double h5)
            && Math.Abs(top5) < 0.001 && Math.Abs(h5 - 432) < 0.001,
            "第 5 页讲台应只保留与第 41–48 列相交的 8 列：" + top5 + "/" + h5);
        // 座位图带间距时（步长 56、间距 8）与旧整页居中公式一致。
        Assert(SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 0, 60, 56, 8, out double fullTop, out double fullH)
            && Math.Abs(fullTop - 12 * 56) < 0.001 && Math.Abs(fullH - (36 * 56 - 8)) < 0.001,
            "整页讲台居中高度/偏移与座位图公式不一致");
        Assert(SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 10, 10, 56, 8, out double clipTop, out double clipH)
            && Math.Abs(clipTop - (12 * 56 - 10 * 56)) < 0.001
            && Math.Abs(clipH - (20 * 56 - 8 - 12 * 56)) < 0.001,
            "带间距分页讲台切片高度/偏移错误：" + clipTop + "/" + clipH);
        Assert(!SeatingPrintLayout.TryGetVerticalPodiumSegment(null, 0, 10, 54, 0, out _, out _)
            && !SeatingPrintLayout.TryGetVerticalPodiumSegment(north, 0, 10, 54, 0, out _, out _)
            && !SeatingPrintLayout.TryGetVerticalPodiumSegment(east60, 0, 0, 54, 0, out _, out _),
            "空参数/非转置方向/空切片不应产生垂直讲台");
    }

    private static void PrintableHtmlPaginatesLargeClassWithoutLoss()
    {
        var room = new Classroom(60, 60) { PodiumWidth = 0 };
        Student longStudent = Student("long", "超长姓名测试一二三四五六七八九十");
        room.Seats[0, 0].Student = longStudent;
        Student disabledOccupant = Student("off", "停用残留学生");
        room.Seats[50, 59].IsActive = false;
        room.Seats[50, 59].Student = disabledOccupant;
        room.Seats[59, 59].IsActive = false;
        DateTime exportTime = new(2026, 12, 19, 9, 30, 0);
        var expected = new HashSet<(int, int)>();
        for (int r = 0; r < 60; r++)
            for (int c = 0; c < 60; c++) expected.Add((r + 1, c + 1));

        foreach (ClassroomDirection direction in Enum.GetValues(typeof(ClassroomDirection)))
        {
            room.Direction = direction;
            string html = SeatingPrintableHtml.Build(room, "", 2, 5, exportTime);
            Assert(html.Contains("<h1>未命名班级 · 座位表</h1>")
                && html.Contains("text-overflow:ellipsis")
                && html.Contains("table-layout:fixed")
                && html.Contains("overflow:hidden")
                && html.Contains("white-space:nowrap")
                && html.Contains("page-break-after:always")
                && html.Contains(SeatingPrintLayout.ExportTimeLabel + " 2026-12-19 09:30"),
                "可打印网页标题/超长姓名截断/分页打印样式缺失：" + direction);
            string[] pages = html.Split("<div class=\"page\">", StringSplitOptions.None);
            Assert(pages.Length == 7, "60×60 座位表应输出 6 页：" + direction + " 实际 " + (pages.Length - 1));
            var seen = new HashSet<(int, int)>();
            for (int p = 1; p < pages.Length; p++)
            {
                string page = pages[p];
                Assert(page.Contains("<h1>未命名班级 · 座位表</h1>")
                    && page.Contains("第 " + p + " / 6 页")
                    && page.Contains("已入座 2/3599 人")
                    && page.Contains("学生 2 人 · 规则 5 条")
                    && Regex.Matches(page, "<tr>").Count == 10,
                    "可打印网页页眉/页码/页脚/每页行数不一致：" + direction + " 第" + p + "页");
                MatchCollection matches = Regex.Matches(page, "<small>(\\d+)排(\\d+)列</small>");
                Assert(matches.Count == 600,
                    "每页应输出 600 个单元格：" + direction + " 第" + p + "页 实际 " + matches.Count);
                foreach (Match m in matches)
                {
                    var key = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
                    Assert(expected.Contains(key) && seen.Add(key),
                        "可打印网页出现越界/丢失/重复单元格：" + direction + " "
                        + key.Item1 + "排" + key.Item2 + "列");
                }
            }
            Assert(seen.Count == 3600, "可打印网页单元格总数错误：" + direction + " " + seen.Count);
            Assert(Regex.Matches(html, Regex.Escape(longStudent.Name)).Count == 1
                && Regex.Matches(html, Regex.Escape(disabledOccupant.Name + "（已停用）")).Count == 1,
                "长姓名/停用残留学生应在可打印网页中完整保留一次：" + direction);

            if (direction == ClassroomDirection.North)
            {
                Assert(pages[1].Contains("讲 台") && !pages[2].Contains("讲 台"),
                    "北向讲台只应出现在第 1 页");
            }
            else if (direction == ClassroomDirection.South)
            {
                Assert(!pages[1].Contains("讲 台") && pages[6].Contains("讲 台"),
                    "南向讲台只应出现在最后一页");
            }
            else
            {
                Assert(!pages[1].Contains("podium v") && !pages[6].Contains("podium v")
                    && pages[2].Contains("podium v")
                    && pages[2].Contains("height:432px")
                    && pages[2].Contains("margin-top:108px")
                    && pages[3].Contains("height:540px"),
                    "东/西向讲台应按页只保留与列切片相交的部分：" + direction);
            }
        }

        var remainder = new Classroom(23, 3);
        string remainderHtml = SeatingPrintableHtml.Build(remainder, "余数班", 0, 0, exportTime);
        string[] remainderPages = remainderHtml.Split("<div class=\"page\">", StringSplitOptions.None);
        Assert(remainderPages.Length == 4
            && Regex.Matches(remainderPages[1], "<tr>").Count == 10
            && Regex.Matches(remainderPages[2], "<tr>").Count == 10
            && Regex.Matches(remainderPages[3], "<tr>").Count == 3
            && remainderHtml.Contains("第 3 / 3 页"),
            "非整十排/列分页余数页错误");
    }

    private static void ReportSeatTruncationKeepsTotalAndSeatMapComplete()
    {
        var room = new Classroom(8, 8);
        var cls = new ClassGroup { Name = "大班<报告>", Classroom = room };
        for (int i = 0; i < 64; i++)
        {
            Student s = Student("s" + i, "学生" + i);
            cls.Students.Add(s);
            room.Seats[i / 8, i % 8].Student = s;
        }
        var violation = new RuleViolation
        {
            RuleId = "r", RuleName = "范围", Description = "规则<30处>", IsHard = true,
            Penalty = 12, Deviation = 0.5
        };
        for (int i = 0; i < 30; i++)
            violation.Seats.Add(new SeatRef { Row = i / 8, Column = i % 8, StudentId = "s" + i });
        var result = new SeatingResult
        {
            IsSuccess = false, Violations = [violation],
            HardConstraintsTotal = 1, HardConstraintsSatisfied = 0
        };
        string html = SeatingReportHtml.BuildHtml(result, cls, null);
        string plain = SeatingReportHtml.BuildPlainText(result, cls, null);
        MatchCollection htmlSeats = Regex.Matches(html, "第\\d+排第\\d+列");
        MatchCollection plainSeats = Regex.Matches(plain, "第\\d+排第\\d+列");
        Assert(htmlSeats.Count == 12 && plainSeats.Count == 12
            && html.Contains("等 30 处") && plain.Contains("等 30 处"),
            "报告违规座位截断应明确保留总数，实际 html=" + htmlSeats.Count + " plain=" + plainSeats.Count);
        Assert(Regex.Matches(html, "<br>").Count == 64,
            "报告座位图不应因违规列表截断而丢座，实际单元格 " + Regex.Matches(html, "<br>").Count);
        foreach (Student s in cls.Students)
            Assert(html.Contains(s.Name), "报告座位图缺少学生：" + s.Name);
    }

    private static void AtomicExportDoesNotCreateBackup()
    {
        string exportPath = TempFile("export.csv");
        File.WriteAllText(exportPath, "old", new System.Text.UTF8Encoding(true));
        AtomicFile.WriteAllText(exportPath, "new", new System.Text.UTF8Encoding(true), createBackup: false);
        Assert(File.ReadAllText(exportPath).TrimStart('\uFEFF') == "new", "原子导出内容未更新");
        byte[] bomBytes = File.ReadAllBytes(exportPath);
        Assert(bomBytes.Length == 6 && bomBytes[0] == 0xEF && bomBytes[1] == 0xBB && bomBytes[2] == 0xBF,
            "指定带 BOM 编码时原子导出未写入 UTF-8 BOM（常见表格软件会因此乱码）");
        Assert(!File.Exists(exportPath + ".bak"), "用户导出文件不应生成 .bak 备份副本");
        string plainPath = TempFile("export-nobom.csv");
        AtomicFile.WriteAllText(plainPath, "new", new System.Text.UTF8Encoding(false), createBackup: false);
        byte[] plainBytes = File.ReadAllBytes(plainPath);
        Assert(plainBytes.Length == 3 && plainBytes[0] == (byte)'n' && plainBytes[1] == (byte)'e'
            && plainBytes[2] == (byte)'w', "指定不带 BOM 编码时不应额外写入 BOM");
    }

    private static void AutoSaveProvenancePrefersNewerTabRecovery()
    {
        string autoPath = TempFile("prefer-auto.seat");
        string recoveryPath = TempFile("prefer-recovery.seat");
        File.WriteAllText(autoPath, "auto");
        File.WriteAllText(recoveryPath, "recovery");
        DateTime now = DateTime.UtcNow;
        File.SetLastWriteTimeUtc(autoPath, now.AddMinutes(-5));
        File.SetLastWriteTimeUtc(recoveryPath, now);
        Assert(AutoSaveProvenance.ShouldPreferTabRecovery(true, true, true, recoveryPath, autoPath),
            "恢复副本更新且会话标记未保存时应优先恢复副本");
        Assert(!AutoSaveProvenance.ShouldPreferTabRecovery(true, true, true, autoPath, recoveryPath),
            "恢复副本更旧时不应覆盖自动保存");
        Assert(!AutoSaveProvenance.ShouldPreferTabRecovery(false, true, true, recoveryPath, autoPath)
            && !AutoSaveProvenance.ShouldPreferTabRecovery(true, false, true, recoveryPath, autoPath)
            && !AutoSaveProvenance.ShouldPreferTabRecovery(true, true, false, recoveryPath, autoPath),
            "非自动保存恢复、来源不匹配或会话未标记未保存时不应切换恢复来源");
        Assert(!AutoSaveProvenance.ShouldPreferTabRecovery(true, true, true,
                TempFile("missing-recovery.seat"), autoPath)
            && !AutoSaveProvenance.ShouldPreferTabRecovery(true, true, true, recoveryPath, null),
            "恢复副本或自动保存路径缺失时不应优先恢复");
    }

    private static void ImportHeaderWithNameLiteralKeepsData()
    {
        string csv = "姓名,性别,身高\n"
            + "姓名,男,170\n"
            + "李四,女,160\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 2, "真实表头后姓名恰为“姓名”的学生行不应把表头当标题吞掉：" + rows.Count);
        Assert(rows[0].Student?.Name == "姓名" && rows[0].Student?.Height == 170
            && rows[1].Student?.Name == "李四" && rows[1].Student?.Height == 160,
            "表头后的学生数据解析错位");

        string classTitle = "高三(1)班,姓名,性别\n"
            + "姓名,性别,身高\n"
            + "张三,男,170\n";
        List<StudentImportRow> titled = StudentImportParser.ParseText(classTitle);
        Assert(titled.Count == 1 && titled[0].Student?.Name == "张三" && titled[0].Student?.Height == 170,
            "带班名的多格标题行后真正表头应继续生效");
    }

    private static void ImportPlanOverwriteResolvesLiveTargets()
    {
        List<StudentImportRow> rows = StudentImportParser.ParseText(
            "姓名,学号,身高\n张三,1001,180\n");
        var oldStudent = new Student("张三")
        {
            Id = "s1", StudentNumber = "1001", Height = 160
        };
        StudentImportPlan plan = StudentImportPlanner.Build(rows, [oldStudent], ImportConflictStrategy.Overwrite);
        Assert(plan.OverwrittenCount == 1, "测试计划应包含一条覆盖动作");
        var liveStudent = new Student("张三")
        {
            Id = "s1", StudentNumber = "1001", Height = 160
        };
        List<Student> live = [liveStudent];
        StudentImportPlanner.Apply(plan, live);
        Assert(liveStudent.Height == 180, "覆盖动作应写入当前列表中的同 Id 活学生");
        Assert(oldStudent.Height == 160, "撤销/重做遗留的旧学生对象不应被修改");

        var removed = new Student("李四")
        {
            Id = "s2", StudentNumber = "1002", Height = 150
        };
        List<StudentImportRow> removeRows = StudentImportParser.ParseText(
            "姓名,学号,身高\n李四,1002,175\n");
        StudentImportPlan removePlan = StudentImportPlanner.Build(removeRows, [removed],
            ImportConflictStrategy.Overwrite);
        StudentImportPlanner.Apply(removePlan, [liveStudent]);
        Assert(removed.Height == 150 && liveStudent.Height == 180,
            "覆盖目标已不在当前名单时应跳过，不能写回脱钩对象");
    }

    private static Dictionary<string, SeatingSolver.AllowedSeatDomain> FullSeatDomains(
        Classroom room, IEnumerable<Student> students)
    {
        SeatingSolver.AllowedSeatDomain full = SeatingSolver.AllowedSeatDomain.CreateFull(
            room.GetActiveSeats(), room.Rows, room.Columns);
        return students.ToDictionary(student => student.Id, _ => full);
    }

    private static SeatingSolver.AllowedSeatDomain RestrictSeatDomain(Classroom room,
        SeatingSolver.AllowedSeatDomain full, IEnumerable<int> keys)
    {
        ulong[] mask = new ulong[full.WordCount];
        foreach (int key in keys)
        {
            int row = key / 1000;
            int col = key % 1000;
            if (row < 0 || row >= room.Rows || col < 0 || col >= room.Columns) continue;
            int bit = row * room.Columns + col;
            mask[bit >> 6] |= 1UL << (bit & 63);
        }
        return full.Intersect(mask);
    }

    private static int SeatKey(Seat seat)
    {
        return seat.Row * 1000 + seat.Column;
    }

    private static int CompareObjective(ObjectiveVector left, ObjectiveVector right)
    {
        return left.CompareTo(right);
    }

    private static object InvokeSolver(SeatingSolver solver, string name, params object[] arguments)
    {
        MethodInfo method = typeof(SeatingSolver).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(method != null, "找不到求解器入口 " + name);
        return method.Invoke(solver, arguments);
    }

    private static object GetSolverField(SeatingSolver solver, string name)
    {
        FieldInfo field = typeof(SeatingSolver).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(field != null, "找不到求解器字段 " + name);
        return field.GetValue(solver);
    }

    private static void SetSolverField(SeatingSolver solver, string name, object value)
    {
        FieldInfo field = typeof(SeatingSolver).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(field != null, "找不到求解器字段 " + name);
        field.SetValue(solver, value);
    }

    private static void RuleInputNormalizationAndSeatRangeValidation()
    {
        Assert(RuleInput.TryParseIntRange("１５０－１７０", out int min, out int max)
            && min == 150 && max == 170, "全角数字与全角减号整数范围未解析");
        Assert(RuleInput.TryParseIntRange(" １７５ ～ １５０ ", out min, out max)
            && min == 150 && max == 175, "带空格倒序全角整数范围未规范化");
        foreach (string bad in new[] { "１５０－", "－１７０", "１５０—１７０—１９０" })
            Assert(!RuleInput.TryParseIntRange(bad, out _, out _), "无效整数范围被误判有效：" + bad);

        Assert(VisionHelper.TryParseRange("４．６－４．９", out double vmin, out double vmax)
            && Math.Abs(vmin - 4.6) < 1e-9 && Math.Abs(vmax - 4.9) < 1e-9,
            "全角视力范围未规范化");
        Assert(VisionHelper.TryParseRange("5.0～4.6", out vmin, out vmax)
            && Math.Abs(vmin - 4.6) < 1e-9 && Math.Abs(vmax - 5.0) < 1e-9,
            "倒序视力范围未规范化");
        foreach (string bad in new[] { "4.6-", "-4.9", "4.6-4.9-5.0", "9.9", "4.6—" })
            Assert(!VisionHelper.TryParseRange(bad, out _, out _), "无效视力范围被误判有效：" + bad);

        Assert(SeatingRule.TryParseAreaSelectorRows("第２－４排", 5, out int first, out int last)
            && first == 1 && last == 3, "全角区域选择器未规范化");
        Assert(SeatingRule.TryParseAreaSelectorRows("第 4 - 2 排", 5, out first, out last)
            && first == 1 && last == 3, "带空格倒序区域选择器未规范化");
        Assert(SeatingRule.IsSeatInRange(SeatRangeType.SingleSeat, "２，３", 1, 2, 4, 4),
            "全角单个座位未匹配");
        Assert(SeatingRule.IsSeatInRange(SeatRangeType.AreaRange, "３，４－１，２", 1, 2, 4, 4),
            "全角倒序矩形区域未匹配");
        Assert(!SeatingRule.IsSeatInRange(SeatRangeType.SingleSeat, "2 3", 1, 2, 4, 4),
            "缺逗号座位格式不应匹配");

        Assert(RuleInput.ValidateSeatRange(SeatRangeType.OddRows, "", 4, 4, out _),
            "奇偶排座位范围不应要求填写值");
        Assert(RuleInput.ValidateSeatRange(SeatRangeType.AreaRange, "3,4-1,1", 4, 4, out _),
            "倒序矩形区域应视为有效");
        Assert(RuleInput.ValidateSeatRange(SeatRangeType.RowList, "1, 2,2", 4, 4, out _),
            "重复多排列表应视为有效");
        Assert(!RuleInput.ValidateSeatRange(SeatRangeType.RowList, "1,,3", 4, 4, out _),
            "多排列表空项应判格式错误");
        Assert(!RuleInput.ValidateSeatRange(SeatRangeType.SingleSeat, "5,1", 4, 4, out string seatProblem)
            && seatProblem.Contains("超出"), "超界单个座位未判错误");
        Assert(!RuleInput.ValidateSeatRange(SeatRangeType.FrontRows, "５", 4, 4, out string frontProblem)
            && frontProblem.Contains("超出"), "超界前N排未判错误");
        Assert(!RuleInput.ValidateSeatRange(SeatRangeType.AreaRange, "1,1-3,5", 4, 4, out string areaProblem)
            && areaProblem.Contains("超出"), "超界矩形区域未判错误");
        Assert(RuleInput.ValidateSeatRange(SeatRangeType.FrontRows, "２", 0, 0, out _),
            "未知教室尺寸时全角前N排应按格式有效");
    }

    private static void SelectorValidationPreflightDiagnosisConsistent()
    {
        var room = new Classroom(3, 2);
        var grouped = Student("a", "甲");
        grouped.Group = "一组";
        grouped.Grade = 75;
        grouped.Height = 165;
        var other = Student("b", "乙");
        other.Group = "二组";
        other.Grade = 50;
        other.Height = 150;
        List<Student> students = [grouped, other];
        room.Seats[0, 0].Student = grouped;
        room.Seats[1, 0].Student = other;

        var missingGroup = new SeatingRule(RuleType.MustInSeatRange, "不存在小组")
        {
            Id = "missing-group",
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "不存在组",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        Assert(!RuleInput.ValidateSelector(missingGroup, 3, students, out RuleInputIssue groupIssue)
            && groupIssue.Kind == RuleInputIssueKind.SelectorGroupNotFound,
            "不存在的小组未被校验识别");
        List<string> preflight = new RuleEngine(room, students, [missingGroup]).CollectPreflightMessages();
        Assert(preflight.Any(m => m.Contains("不存在") && m.Contains("小组")),
            "不存在小组未出现在预检：" + string.Join(" | ", preflight));
        var cls = new ClassGroup { Classroom = room };
        cls.Students.AddRange(students);
        cls.Rules.Add(missingGroup);
        List<string> diagnosis = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(diagnosis.Any(m => m.Contains("规则输入有误") && m.Contains("小组")),
            "不存在小组未出现在诊断：" + string.Join(" | ", diagnosis));

        var badRange = new SeatingRule(RuleType.MustInSeatRange, "超界范围")
        {
            Id = "bad-range",
            StudentSelector = StudentSelectorType.All,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "9",
            Priority = RulePriority.Medium
        };
        preflight = new RuleEngine(room, students, [badRange]).CollectPreflightMessages();
        Assert(preflight.Any(m => m.Contains("座位范围输入有误")),
            "超界座位范围未出现在预检：" + string.Join(" | ", preflight));
        cls.Rules.Clear();
        cls.Rules.Add(badRange);
        diagnosis = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(diagnosis.Any(m => m.Contains("规则输入有误（座位范围）")),
            "超界座位范围未出现在诊断：" + string.Join(" | ", diagnosis));
        Assert(SeatingRule.IsSeatInRange(SeatRangeType.FrontRows, "9", 2, 0, 3, 2),
            "超大前N排的历史判定语义不应被解析改动破坏");

        var badParam = new SeatingRule(RuleType.GenderMix, "越界比例")
        {
            Id = "bad-param",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        badParam.SetParam(SeatingRule.ParamKeys.Ratio, "1.5");
        Assert(!RuleInput.ValidateParams(badParam, out string paramProblem)
            && paramProblem.Contains("搭配比例"), "越界比例参数未被校验识别");
        preflight = new RuleEngine(room, students, [badParam]).CollectPreflightMessages();
        Assert(preflight.Any(m => m.Contains("规则参数输入有误") && m.Contains("搭配比例")),
            "越界参数未出现在求解预检：" + string.Join(" | ", preflight));
        cls.Rules.Clear();
        cls.Rules.Add(badParam);
        diagnosis = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(diagnosis.Any(m => m.Contains("规则输入有误") && m.Contains("搭配比例")),
            "越界参数未出现在诊断：" + string.Join(" | ", diagnosis));

        var emptyParam = new SeatingRule(RuleType.AvoidOcclusion, "空参数")
        {
            Id = "empty-param",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        emptyParam.SetParam(SeatingRule.ParamKeys.N, "");
        Assert(!RuleInput.ValidateParams(emptyParam, out string emptyProblem)
            && emptyProblem.Contains("不能为空"), "空参数值未被校验识别");

        var badHeight = new SeatingRule(RuleType.MustBeFrontRow, "身高下限")
        {
            Id = "bad-height",
            StudentSelector = StudentSelectorType.ByHeightRange,
            StudentSelectorValue = "０",
            Priority = RulePriority.Medium
        };
        Assert(!RuleInput.ValidateSelector(badHeight, 3, students, out RuleInputIssue heightIssue)
            && heightIssue.Kind == RuleInputIssueKind.SelectorHeightNonPositive,
            "身高范围下限 0 未被校验识别");

        var fullGrade = new SeatingRule(RuleType.MustBeFrontRow, "全角成绩")
        {
            StudentSelector = StudentSelectorType.ByGradeRange,
            StudentSelectorValue = "６０－８０",
            Priority = RulePriority.Medium
        };
        Assert(fullGrade.IsStudentMatch(grouped) && !fullGrade.IsStudentMatch(other),
            "全角成绩范围匹配不正确");

        var excludeMissing = new SeatingRule(RuleType.MustBeFrontRow, "排除悬空")
        {
            Id = "exclude-missing",
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["ghost"],
            Priority = RulePriority.Medium
        };
        preflight = new RuleEngine(room, students, [excludeMissing]).CollectPreflightMessages();
        Assert(preflight.Any(m => m.Contains("排除名单") && m.Contains("不存在")),
            "排除名单包含不存在学生未出现在预检：" + string.Join(" | ", preflight));
    }

    private static void DuplicateRefsLoadAndOrphanUsageNormalized()
    {
        string path = TempFile("duplicate-refs-orphan.seat");
        var cls = new ClassGroup { Classroom = new Classroom(2, 2) };
        var a = Student("a", "甲");
        cls.Students.Add(a);
        var dupIndividual = new SeatingRule(RuleType.MustBeFrontRow, "重复名单")
        {
            Id = "dup-individual",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "a"]
        };
        var child = new SeatingRule(RuleType.MustBeFrontRow, "重复子项")
        {
            Id = "child",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly
        };
        var dupGroup = new SeatingRule(RuleType.CompositeAnd, "重复子规则组")
        {
            Id = "dup-group", IsComposite = true, CompositeOp = CompositeOperator.And,
            ChildRuleIds = [child.Id, child.Id]
        };
        var orphan = new SeatingRule(RuleType.MustBeFrontRow, "孤立子规则")
        {
            Id = "orphan",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly
        };
        cls.Rules.Add(dupIndividual);
        cls.Rules.Add(child);
        cls.Rules.Add(dupGroup);
        cls.Rules.Add(orphan);
        ClassFileService.Save(cls, path);

        ClassGroup loaded = ClassFileService.Load(path);
        SeatingRule loadedIndividual = loaded.Rules.Single(r => r.Id == "dup-individual");
        Assert(loadedIndividual.StudentIds.Count == 1 && loadedIndividual.StudentIds[0] == "a",
            "重复学生名单未去重");
        Assert(!loadedIndividual.HasInvalidStudentReferences,
            "纯重复学生引用不应把规则标记为失败关闭");
        SeatingRule loadedGroup = loaded.Rules.Single(r => r.Id == "dup-group");
        Assert(loadedGroup.ChildRuleIds.Count == 1 && loadedGroup.ChildRuleIds[0] == "child"
            && !loadedGroup.HasInvalidCompositeReferences,
            "纯重复子规则引用不应把规则组标记为失败关闭");
        Assert(loaded.LoadWarnings.Any(w => w.Contains("重复的学生引用"))
            && loaded.LoadWarnings.Any(w => w.Contains("重复的子规则引用")),
            "重复引用去重缺少警告");
        SeatingRule loadedChild = loaded.Rules.Single(r => r.Id == "child");
        Assert(loadedChild.Usage == RuleUsage.SubRuleOnly, "被引用子规则应保持仅子规则");
        SeatingRule loadedOrphan = loaded.Rules.Single(r => r.Id == "orphan");
        Assert(loadedOrphan.Usage == RuleUsage.Standalone,
            "无父规则组引用的仅子规则载入后应恢复独立生效");
        Assert(loaded.LoadWarnings.Any(w => w.Contains("孤立子规则") && w.Contains("独立生效")),
            "孤立子规则恢复缺少警告");
    }

    private static void DuplicateStudentIdsDedupedInRules()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = a;
        room.Seats[1, 1].Student = b;
        List<Student> students = [a, b];

        var duplicatePair = new SeatingRule(RuleType.SameRowRequired, "重复两人")
        {
            Id = "dup-pair",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b", "b"],
            PairAllRequired = true,
            Priority = RulePriority.Medium
        };
        List<string> preflight = new RuleEngine(room, students, [duplicatePair]).CollectPreflightMessages();
        Assert(!preflight.Any(m => m.Contains("至少需要 2 名学生")),
            "去重后仍有两人的规则不应误报人数不足：" + string.Join(" | ", preflight));
        var engine = new RuleEngine(room, students, [duplicatePair]);
        Assert(!engine.EvaluateRule(duplicatePair),
            "重复学生名单不应被重复计入配对而改变判定");

        var selfPair = new SeatingRule(RuleType.SameRowRequired, "同一人重复")
        {
            Id = "self-pair",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "a"],
            Priority = RulePriority.Medium
        };
        preflight = new RuleEngine(room, students, [selfPair]).CollectPreflightMessages();
        Assert(preflight.Any(m => m.Contains("至少需要 2 名学生")),
            "去重后不足两人的两人关系规则未在预检提示：" + string.Join(" | ", preflight));

        var dupFixed = new SeatingRule(RuleType.FixedPosition, "重复固定")
        {
            Id = "dup-fixed",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "a"],
            TargetRow = 0,
            TargetColumn = 0,
            Priority = RulePriority.Medium
        };
        engine = new RuleEngine(room, students, [dupFixed]);
        Assert(engine.EvaluateRule(dupFixed), "重复固定名单不应把同一学生检查成两人冲突");
    }

    private static void ClipboardRuleIntegrityCleaned()
    {
        var child = new SeatingRule(RuleType.MustBeFrontRow, "子项")
        {
            Id = "child",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        var selfGroup = new SeatingRule(RuleType.CompositeAnd, "自引用组")
        {
            Id = "self-group", IsComposite = true, CompositeOp = CompositeOperator.And,
            ChildRuleIds = ["self-group", "child", "child"]
        };
        var folderRule = new SeatingRule(RuleType.MustBeFrontRow, "规则架规则")
        {
            Id = "folder-rule",
            FolderId = "folder-x",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"]
        };
        var cycleA = new SeatingRule(RuleType.CompositeAnd, "环A")
        {
            Id = "cycle-a", IsComposite = true, CompositeOp = CompositeOperator.And, ChildRuleIds = ["cycle-b"]
        };
        var cycleB = new SeatingRule(RuleType.CompositeAnd, "环B")
        {
            Id = "cycle-b", IsComposite = true, CompositeOp = CompositeOperator.And, ChildRuleIds = ["cycle-a"]
        };
        List<SeatingRule> source = [child, selfGroup, folderRule, cycleA, cycleB];
        List<string> warnings = [];
        List<SeatingRule> imported = CrossClassClipboard.ImportRules(source,
            new HashSet<string> { "a" }, warnings, new HashSet<string> { "folder-y" });
        Assert(imported.Count == 5, "剪贴板规则导入数量错误");
        SeatingRule importedSelf = imported.Single(r => r.Name == "自引用组");
        Assert(importedSelf.ChildRuleIds.Count == 1 && importedSelf.HasInvalidCompositeReferences,
            "自引用子规则未移除或未失败关闭");
        Assert(warnings.Any(w => w.Contains("自引用")) && warnings.Any(w => w.Contains("重复")),
            "自引用/重复子规则缺少警告：" + string.Join(" | ", warnings));
        SeatingRule importedFolder = imported.Single(r => r.Name == "规则架规则");
        Assert(string.IsNullOrEmpty(importedFolder.FolderId),
            "目标班不存在的规则架引用未清除");
        Assert(warnings.Any(w => w.Contains("规则架") && w.Contains("不存在")),
            "规则架引用清理缺少警告：" + string.Join(" | ", warnings));
        foreach (SeatingRule rule in imported)
        {
            if (!(rule.IsComposite || RuleTree.IsCompositeType(rule.RuleType))) continue;
            Assert(!RuleTree.CollectDescendantIds(imported, rule).Contains(rule.Id),
                "剪贴板规则循环引用未断开：" + rule.Name);
        }
        Assert(warnings.Any(w => w.Contains("循环引用")),
            "剪贴板循环引用断开缺少警告：" + string.Join(" | ", warnings));
    }

    private static void InactiveSeatsExcludedFromDeskmatesFairnessReport()
    {
        var room = new Classroom(1, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].IsActive = true;
        room.Seats[0, 1].IsActive = false;
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        var snap = new SeatingSnapshot
        {
            Name = "停用同桌", Rows = 1, Columns = 2, HasDeskmates = true,
            DeskmateGroups = [[0, 1]], InactiveSeats = [1]
        };
        snap.Assignments.Add(Pair("a", 0, 0));
        snap.Assignments.Add(Pair("b", 0, 1));

        var sameDeskmate = new SeatingRule(RuleType.SameDeskmateAsPrev, "与上次同桌")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        var engine = new RuleEngine(room, [a, b], [sameDeskmate]);
        engine.SetHistorySnapshots([snap]);
        Assert(!engine.EvaluateRule(sameDeskmate),
            "停用座位上的学生不应被当作当前或历史同桌");

        List<StudentFairness> fairness = FairnessAnalyzer.Analyze(room, [a, b], [snap]);
        StudentFairness fa = fairness.Single(f => f.StudentId == "a");
        StudentFairness fb = fairness.Single(f => f.StudentId == "b");
        Assert(fa.Samples == 1 && fa.DeskmateRepeatCount == 0,
            "停用座位上的同桌不应计入公平统计重复次数：samples=" + fa.Samples
            + " repeat=" + fa.DeskmateRepeatCount);
        Assert(fb.Samples == 0 && fb.AvgRow == 0,
            "停在停用座位上的学生不应计入公平统计样本");

        SnapshotDiff diff = FairnessAnalyzer.Diff(room, [a, b], snap);
        Assert(diff.CurrentSeated == 1 && diff.Unchanged == 1 && diff.Removed == 0,
            "停用座位占用不应计入快照对比：seated=" + diff.CurrentSeated
            + " unchanged=" + diff.Unchanged + " removed=" + diff.Removed);

        var allActiveRoom = new Classroom(1, 2);
        allActiveRoom.Seats[0, 0].Student = a;
        allActiveRoom.Seats[0, 1].Student = b;
        var prevWithInactive = new SeatingSnapshot
        {
            Name = "历史停用座位", Rows = 1, Columns = 2, InactiveSeats = [0]
        };
        prevWithInactive.Assignments.Add(Pair("a", 0, 0));
        prevWithInactive.Assignments.Add(Pair("b", 0, 1));
        SnapshotDiff reactivated = FairnessAnalyzer.Diff(allActiveRoom, [a, b], prevWithInactive);
        Assert(reactivated.CurrentSeated == 2 && reactivated.Added == 1 && reactivated.Unchanged == 1
            && reactivated.Moved == 0 && reactivated.Removed == 0 && reactivated.Moves.Count == 0,
            "历史快照中停用座位的记录应按未入座计入新增，不能算作未变/调整：seated="
            + reactivated.CurrentSeated + " added=" + reactivated.Added + " unchanged=" + reactivated.Unchanged
            + " moved=" + reactivated.Moved + " removed=" + reactivated.Removed);
        Assert(Math.Abs(reactivated.AvgRowDelta) < 1e-9,
            "历史停用座位记录不应参与平均排号变化计算");

        var cls = new ClassGroup { Name = "停用报告", Classroom = room };
        cls.Students.Add(a);
        cls.Students.Add(b);
        string html = SeatingReportHtml.BuildHtml(new SeatingResult(), cls, null);
        Assert(html.Contains("乙（已停用）"), "报告座位图不应隐藏停用座位上的学生");
        Assert(html.Contains("seat inactive"), "停用座位样式丢失");
    }

    private static void ByAreaSelectorIgnoresInactiveSeatStudent()
    {
        var room = new Classroom(1, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 1].IsActive = false;
        var rule = new SeatingRule(RuleType.MustInSeatRange, "区域前排")
        {
            Id = "byarea-inactive",
            StudentSelector = StudentSelectorType.ByArea,
            StudentSelectorValue = "前1排",
            SeatRange = SeatRangeType.SingleSeat,
            SeatRangeValue = "1,1",
            Priority = RulePriority.Medium
        };
        var engine = new RuleEngine(room, [a, b], [rule]);
        Assert(engine.EvaluateRule(rule),
            "按区域选择器不应把停用座位上的学生算入作用对象");
        Assert(Math.Abs(engine.AnalyzeRule(rule).Deviation) < 1e-9,
            "按区域选择器停用座位学生不应稀释偏差");
    }

    private static void HardFixedConflictAndDisabledSeatInfeasible()
    {
        var room = new Classroom(2, 2);
        List<Student> students = [Student("a", "甲"), Student("b", "乙"), Student("c", "丙"), Student("d", "丁")];
        var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
        {
            Id = "fixed-a",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            TargetRow = 0,
            TargetColumn = 0,
            Priority = RulePriority.Hard
        };
        var excludeOthers = new SeatingRule(RuleType.NotFixedPosition, "其他人不坐甲位")
        {
            Id = "exclude-others",
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["a"],
            TargetRow = 0,
            TargetColumn = 0,
            Priority = RulePriority.Hard
        };
        var solver = new SeatingSolver(room, students, [fixedA, excludeOthers]) { Seed = 20261215 };
        SeatingResult ok = solver.Solve();
        Assert(ok.IsSuccess, "固定座位与排除选择器规则共存时应可求解：" + ok.Message);
        Assert(room.Seats[0, 0].Student != null && room.Seats[0, 0].Student.Id == "a",
            "锁定学生未落在固定座位");
        for (int r = 0; r < room.Rows; r++)
            for (int c = 0; c < room.Columns; c++)
                if (!(r == 0 && c == 0) && room.Seats[r, c].Student?.Id == "a")
                    Assert(false, "锁定学生被移到其他座位");

        var disabledRoom = new Classroom(2, 2);
        disabledRoom.Seats[0, 0].IsActive = false;
        var fixedDisabled = new SeatingRule(RuleType.FixedPosition, "固定到停用座位")
        {
            Id = "fixed-disabled",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            TargetRow = 0,
            TargetColumn = 0,
            Priority = RulePriority.Hard
        };
        var disabledSolver = new SeatingSolver(disabledRoom, students, [fixedDisabled]) { Seed = 20261215 };
        SeatingResult failed = disabledSolver.Solve();
        Assert(!failed.IsSuccess, "固定到已停用座位的硬约束不应报告成功");
        var diagnosisCls = new ClassGroup { Classroom = disabledRoom };
        diagnosisCls.Students.AddRange(students);
        diagnosisCls.Rules.Add(fixedDisabled);
        List<string> diagnosis = SeatingDiagnosis.Build(failed, diagnosisCls, false);
        Assert(diagnosis.Any(m => m.Contains("停用")),
            "诊断应指出固定目标座位已停用：" + string.Join(" | ", diagnosis));
    }

    private static void HistoryDeskmateAndGenderMixSolved()
    {
        var room = new Classroom(2, 4);
        var a = Student("a", "甲"); a.Gender = Gender.Male;
        var b = Student("b", "乙"); b.Gender = Gender.Male;
        var c = Student("c", "丙"); c.Gender = Gender.Female;
        var d = Student("d", "丁"); d.Gender = Gender.Female;
        List<Student> students = [a, b, c, d];
        var snap = new SeatingSnapshot
        {
            Name = "上次", Rows = 2, Columns = 4, HasDeskmates = true, DeskmateGroups = [[0, 1], [2, 3]]
        };
        snap.Assignments.Add(Pair("a", 0, 0));
        snap.Assignments.Add(Pair("b", 0, 1));
        snap.Assignments.Add(Pair("c", 0, 2));
        snap.Assignments.Add(Pair("d", 0, 3));
        var noSameDeskmate = new SeatingRule(RuleType.NotSameDeskmateAsPrev, "换同桌")
        {
            Id = "no-same-deskmate",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Hard
        };
        var genderMix = new SeatingRule(RuleType.GenderMix, "同桌男女混合")
        {
            Id = "gender-mix",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Hard
        };
        genderMix.SetParam(SeatingRule.ParamKeys.Ratio, 1);
        var solver = new SeatingSolver(room, students, [noSameDeskmate, genderMix]) { Seed = 20261215 };
        solver.SetHistorySnapshots([snap]);
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess, "历史同桌与性别搭配应能同时满足：" + result.Message);
        var engine = new RuleEngine(room, students, [noSameDeskmate, genderMix]);
        engine.SetHistorySnapshots([snap]);
        Assert(engine.EvaluateRule(noSameDeskmate), "求解结果仍与上次同桌相同");
        Assert(engine.EvaluateRule(genderMix), "求解结果未满足同桌男女搭配");
        for (int r = 0; r < room.Rows; r++)
        {
            for (int desk = 0; desk < 2; desk++)
            {
                int c0 = desk * 2, c1 = desk * 2 + 1;
                Student s0 = room.Seats[r, c0].Student;
                Student s1 = room.Seats[r, c1].Student;
                if (s0 == null || s1 == null) continue;
                Assert(s0.Gender != s1.Gender, "结果出现同性同桌");
            }
        }
    }

    private static void ResultHistoryPolicyAdaptiveLimit()
    {
        Assert(ResultHistoryPolicy.ComputeLimit(0, 0) == 20, "空班级应按默认 20 条");
        Assert(ResultHistoryPolicy.ComputeLimit(100, 120) == 20, "小班级应保持 20 条");
        Assert(ResultHistoryPolicy.ComputeLimit(200, 400) == 20, "200 人/400 座应保持 20 条");
        Assert(ResultHistoryPolicy.ComputeLimit(3600, 3600) == 3, "3600 人满座应降到下限 3 条");
        Assert(ResultHistoryPolicy.ComputeLimit(500, 500) == 16, "500 人班级应保留 16 条");
        Assert(ResultHistoryPolicy.ComputeLimit(2, 3600) == 3, "人数少但大教室也按座位规模降档");
        Assert(ResultHistoryPolicy.ComputeLimit(-5, -1) == 20, "非法负数规模按最小规模处理");
        Assert(ResultHistoryPolicy.DescribeReducedLimit(20) == null, "小班级上限不显示提示");
        string hint = ResultHistoryPolicy.DescribeReducedLimit(3);
        Assert(!string.IsNullOrEmpty(hint) && hint.Contains("3") && hint.Contains("内存"),
            "大班级上限提示应说明条数与内存原因：" + hint);
        Assert(!ResultHistoryPolicy.CanCopyHistory(0) && ResultHistoryPolicy.CanCopyHistory(1)
            && ResultHistoryPolicy.CanCopyHistory(20), "结果历史复制可用状态应仅取决于是否存在结果");
        Assert(ResultHistoryPolicy.DescribeRetentionNote(0, 20) == null
            && ResultHistoryPolicy.DescribeRetentionNote(19, 20) == null,
            "未达结果历史上限不应显示保留上限提示");
        string retained = ResultHistoryPolicy.DescribeRetentionNote(20, 20);
        Assert(!string.IsNullOrEmpty(retained) && retained.Contains("20") && retained.Contains("上限"),
            "达到上限提示应说明保留条数与上限：" + retained);
        string retainedCap = ResultHistoryPolicy.DescribeRetentionNote(25, 20);
        Assert(!string.IsNullOrEmpty(retainedCap) && retainedCap.Contains("20") && !retainedCap.Contains("25"),
            "超过上限时提示应按实际上限截断：" + retainedCap);
    }

    private static void ResultComparisonAndStopReasonText()
    {
        Assert(ResultComparisonFormatter.Describe(null, new SeatingResult()) == "",
            "缺少上次结果时不应生成对比文案");
        Assert(ResultComparisonFormatter.Describe(new SeatingResult(), null) == "",
            "缺少本次结果时不应生成对比文案");
        Assert(ResultComparisonFormatter.FormatSeed(0) == "随机"
            && ResultComparisonFormatter.FormatSeed(-7) == "随机"
            && ResultComparisonFormatter.FormatSeed(1) == "1"
            && ResultComparisonFormatter.FormatSeed(20261215) == "20261215",
            "种子展示应与非正数表示随机的报告口径一致");
        string randomSeedText = ResultComparisonFormatter.Describe(
            new SeatingResult { Seed = 0 }, new SeatingResult { Seed = 200 });
        Assert(randomSeedText.Contains("种子 随机 → 200") && !randomSeedText.Contains("种子 0"),
            "对比文案中的随机种子不应显示为 0：" + randomSeedText);
        string bothRandomText = ResultComparisonFormatter.Describe(
            new SeatingResult { Seed = 0 }, new SeatingResult { Seed = -1 });
        Assert(bothRandomText.Contains("种子 随机 → 随机"),
            "两次均为随机种子时应显示随机 → 随机：" + bothRandomText);

        SeatingResult previous = new()
        {
            Seed = 100,
            TotalScore = 80,
            HardConstraintsSatisfied = 3,
            HardConstraintsTotal = 3,
            SoftConstraintsSatisfied = 4,
            SoftConstraintsTotal = 8,
            ElapsedMilliseconds = 1500
        };
        SeatingResult improved = new()
        {
            Seed = 200,
            TotalScore = 65,
            HardConstraintsSatisfied = 3,
            HardConstraintsTotal = 3,
            SoftConstraintsSatisfied = 5,
            SoftConstraintsTotal = 8,
            ElapsedMilliseconds = 950
        };
        string better = ResultComparisonFormatter.Describe(previous, improved);
        Assert(better.Contains("种子 100 → 200"), "对比文案应显示前后种子：" + better);
        Assert(better.Contains("总罚分 80 → 65（降低 15，改善）"), "应说明罚分下降与改善：" + better);
        Assert(better.Contains("硬约束满足 3 / 3 → 3 / 3") && better.Contains("软约束满足 4 / 8 → 5 / 8"),
            "对比文案应显示硬/软约束满足数变化：" + better);
        Assert(better.Contains("1.5s → 950ms"), "对比文案应格式化耗时：" + better);
        Assert(!better.Contains("规则数量不同"), "规则数量一致时不应附加规则变化提示");

        SeatingResult worse = new()
        {
            Seed = 300,
            TotalScore = 80,
            HardConstraintsSatisfied = 3,
            HardConstraintsTotal = 3,
            SoftConstraintsSatisfied = 4,
            SoftConstraintsTotal = 8,
            ElapsedMilliseconds = 60000
        };
        string equal = ResultComparisonFormatter.Describe(previous, worse);
        Assert(equal.Contains("总罚分 80 → 80（持平）"), "罚分相同应显示持平：" + equal);
        Assert(equal.Contains("1.5s → 1.0分"), "耗时应支持分钟格式：" + equal);

        SeatingResult worseAndRulesChanged = new()
        {
            Seed = 301,
            TotalScore = 90,
            HardConstraintsSatisfied = 2,
            HardConstraintsTotal = 3,
            SoftConstraintsSatisfied = 4,
            SoftConstraintsTotal = 9,
            ElapsedMilliseconds = 300
        };
        string changed = ResultComparisonFormatter.Describe(previous, worseAndRulesChanged);
        Assert(changed.Contains("增加 10，变差"), "罚分增加应说明变差：" + changed);
        Assert(changed.Contains("两次排座的规则数量不同"), "规则数量变化时应提示对比仅供参考：" + changed);

        SeatingResult hardWorseButScoreLower = new()
        {
            Seed = 302,
            TotalScore = 65,
            HardConstraintsSatisfied = 2,
            HardConstraintsTotal = 3,
            SoftConstraintsSatisfied = 5,
            SoftConstraintsTotal = 8,
            ElapsedMilliseconds = 800
        };
        string hardPriority = ResultComparisonFormatter.Describe(previous, hardWorseButScoreLower);
        Assert(hardPriority.Contains("总罚分 80 → 65（降低 15，但硬约束满足减少，整体变差）")
            && !hardPriority.Contains("改善"),
            "罚分下降但硬约束满足减少时不应标为改善：" + hardPriority);

        SeatingResult hardBetterButScoreHigher = new()
        {
            Seed = 303,
            TotalScore = 80,
            HardConstraintsSatisfied = 3,
            HardConstraintsTotal = 3,
            SoftConstraintsSatisfied = 4,
            SoftConstraintsTotal = 8,
            ElapsedMilliseconds = 900
        };
        string hardBetter = ResultComparisonFormatter.Describe(hardWorseButScoreLower, hardBetterButScoreHigher);
        Assert(hardBetter.Contains("总罚分 65 → 80（增加 15，但硬约束满足增加，整体改善）")
            && !hardBetter.Contains("变差"),
            "罚分增加但硬约束满足增加时应按硬约束标为改善：" + hardBetter);

        SeatingResult summarySample = new() { IsSuccess = true, TotalScore = 42 };
        Assert(summarySample.GetSummary().Contains("总罚分：42"),
            "结果摘要应显式列出总罚分：" + summarySample.GetSummary());

        SeatingResult timed = new() { StopReason = SolveStopReason.TimeLimit };
        timed.Strength = SolveStrength.Low;
        Assert(timed.GetStopReasonText() == "达到快速档计算时长上限", "快速档停止原因文案应匹配强度");
        timed.Strength = SolveStrength.Balanced;
        Assert(timed.GetStopReasonText() == "达到均衡档计算时长上限", "均衡档停止原因文案应匹配强度");
        timed.Strength = SolveStrength.High;
        Assert(timed.GetStopReasonText() == "达到强力档计算时长上限", "强力档停止原因文案应匹配强度");
    }

    private static void SolveProgressFormatterText()
    {
        Assert(SolveProgressFormatter.Format(null, 10) == ""
            && SolveProgressFormatter.FormatTooltip(null, 10) == "",
            "null 进度对象应安全返回空串");

        var progress = new SolveProgress
        {
            Stage = "退火",
            ElapsedMilliseconds = 1500,
            HardUnmet = 0,
            HighUnmet = 2,
            MediumUnmet = 1,
            LowUnmet = 0,
            GaGenerations = 0,
            ParetoSize = 0,
            Message = "正在优化软约束"
        };
        string compact = SolveProgressFormatter.Format(progress, 10);
        Assert(compact.Contains("排座中") && compact.Contains("退火")
            && compact.Contains("1.5/10s") && compact.Contains("最高未满足层：High（2）"),
            "紧凑进度文案格式不符合预期：" + compact);
        Assert(!compact.Contains("GA") && !compact.Contains("Pareto"),
            "GA/Pareto 均为 0 时不应显示 0 字段：" + compact);
        string tooltip = SolveProgressFormatter.FormatTooltip(progress, 10);
        Assert(tooltip.Contains(compact) && tooltip.Contains("正在优化软约束"),
            "悬停文本应保留紧凑文案与完整 message：" + tooltip);
        Assert(!compact.Contains("正在优化软约束"),
            "紧凑状态栏文案不应直接拼接长 message：" + compact);

        progress.GaGenerations = 3;
        progress.ParetoSize = 5;
        string withGa = SolveProgressFormatter.Format(progress, 10);
        Assert(withGa.Contains("GA代数 3") && withGa.Contains("Pareto种群 5"),
            "启用 GA/Pareto 时应显示对应字段：" + withGa);
        progress.GaGenerations = 0;
        progress.ParetoSize = 4;
        string withParetoOnly = SolveProgressFormatter.Format(progress, 10);
        Assert(withParetoOnly.Contains("GA代数 0") && withParetoOnly.Contains("Pareto种群 4"),
            "仅 Pareto 大于 0 时也应带 GA/Pareto 字段：" + withParetoOnly);

        var emptyStage = new SolveProgress
        {
            Stage = "",
            ElapsedMilliseconds = 250,
            HardUnmet = 1,
            Message = ""
        };
        string fallback = SolveProgressFormatter.Format(emptyStage, 10);
        Assert(fallback.Contains("求解中") && fallback.Contains("最高未满足层：Hard（1）"),
            "空 Stage 应回退为求解中：" + fallback);
        var allSatisfied = new SolveProgress
        {
            Stage = "完成",
            ElapsedMilliseconds = 900,
            Message = "排座成功"
        };
        Assert(SolveProgressFormatter.Format(allSatisfied, 10).Contains("全部满足"),
            "全部未满足数为 0 时应显示全部满足");
        Assert(SolveProgressFormatter.Format(allSatisfied, 0).Contains("不限"),
            "上限为 0 时应标明不限");
        Assert(SolveProgressFormatter.FormatTooltip(allSatisfied, 10).Contains("排座成功"),
            "自定义 message 应保留在悬停文本中");
        Assert(SeatingSolver.ResolveMaxSeconds(10, SolveStrength.Low) == 5
            && SeatingSolver.ResolveMaxSeconds(10, SolveStrength.Balanced) == 10
            && SeatingSolver.ResolveMaxSeconds(10, SolveStrength.High) == 20,
            "进度上限应使用 ResolveMaxSeconds 按求解强度换算");
    }

    private static void SeatViewportWindowCullingRange()
    {
        // 60 排教室，gridTop=68，座位高 48，间距 8；顶部视口 600 像素 + 96 像素缓冲。
        bool ok = SeatViewportWindow.TryComputeRange(60, 68, 48, 8, 0, 600, 96,
            out int start, out int end);
        Assert(ok, "有效视口应参与裁剪计算");
        Assert(start == 0 && end == 12, "顶部视口应只覆盖前若干排并带缓冲：" + start + ".." + end);
        double viewMin = 0 - 96, viewMax = 600 + 96;
        for (int i = start; i < end; i++)
        {
            double top = 68 + i * 56;
            Assert(top <= viewMax + 0.001 && top + 48 >= viewMin - 0.001,
                "裁剪范围第 " + i + " 排应与带缓冲的可见区域相交");
        }
        Assert(start == 0 || 68 + (start - 1) * 56 + 48 < viewMin - 0.001, "裁剪起点前一排不应可见");
        Assert(end >= 60 || 68 + end * 56 > viewMax + 0.001, "裁剪终点后一排不应可见");

        // 滚动到第 20 排附近：范围应跟随滚动偏移移动，并且不会包含第 0 排。
        double scroll = 68 + 20 * 56 - 200;
        ok = SeatViewportWindow.TryComputeRange(60, 68, 48, 8, scroll, 400, 96,
            out start, out end);
        Assert(ok && start > 0 && start <= 20 && end > 20 && end < 60,
            "滚动后视口范围应位于中部：" + start + ".." + end);
        viewMin = scroll - 96;
        viewMax = scroll + 400 + 96;
        Assert(68 + start * 56 <= viewMax && 68 + start * 56 + 48 >= viewMin,
            "裁剪起点应覆盖视口上沿附近的座位");
        Assert(start == 0 || 68 + (start - 1) * 56 + 48 < viewMin + 0.001, "裁剪起点前一排应在缓冲外");
        Assert(end >= 60 || 68 + end * 56 > viewMax + 0.001, "裁剪终点后一排应在缓冲外");
        Assert(68 + (end - 1) * 56 <= viewMax && 68 + (end - 1) * 56 + 48 >= viewMin,
            "裁剪终点应覆盖视口下沿附近的座位");

        // 视口尺寸无效时返回完整范围并标记 false，供调用方回退全量渲染。
        ok = SeatViewportWindow.TryComputeRange(60, 68, 48, 8, 0, 0, 96, out start, out end);
        Assert(!ok && start == 0 && end == 60, "零视口应安全回退全量渲染");
        ok = SeatViewportWindow.TryComputeRange(60, 68, 48, 8, 0, double.NaN, 96, out start, out end);
        Assert(!ok && start == 0 && end == 60, "异常视口应回退全量渲染");

        // 缓冲远超教室高度时包含全部座位。
        ok = SeatViewportWindow.TryComputeRange(60, 68, 48, 8, 0, 600, 100000, out start, out end);
        Assert(ok && start == 0 && end == 60, "超大缓冲应覆盖全部座位");

        // 空教室返回空范围；滚动到教室下方之外不越界。
        ok = SeatViewportWindow.TryComputeRange(0, 68, 48, 8, 0, 600, 96, out start, out end);
        Assert(ok && start == 0 && end == 0, "空列表范围应为 0..0");
        ok = SeatViewportWindow.TryComputeRange(60, 68, 48, 8, 100000, 600, 96, out start, out end);
        Assert(start >= 0 && end <= 60 && start <= end, "远处滚动范围不得越界：" + start + ".." + end);
        Assert(start == 60 && end == 60, "完全在教室下方时不应创建座位：" + start + ".." + end);

        // 60×60 大教室在常见视口下：横向 36px 座位 / 纵向 30px 座位，裁剪后应远少于 3600 个控件。
        bool rowsOk = SeatViewportWindow.TryComputeRange(60, 68, 30, 8, 0, 600, 60, out int rowStart, out int rowEnd);
        bool colsOk = SeatViewportWindow.TryComputeRange(60, 44, 36, 8, 0, 1000, 72, out int colStart, out int colEnd);
        Assert(rowsOk && colsOk, "60×60 视口范围应计算成功");
        int windowedCells = (rowEnd - rowStart) * (colEnd - colStart);
        Assert(windowedCells > 0 && windowedCells < 3600 / 4,
            "60×60 首屏窗口裁剪后控件数应不足全量的四分之一：" + windowedCells);
    }

    private static void LaunchArgumentHelperFaultTolerance()
    {
        string cwd = Directory.GetCurrentDirectory();
        string expected = Path.GetFullPath(Path.Combine(cwd, "班级 排座.seat"));
        Assert(LaunchArgumentHelper.FindSeatPath("\"" + expected + "\"") == expected,
            "带引号且含空格的路径应完整解析");
        Assert(LaunchArgumentHelper.FindSeatPath("--benchmark \"" + expected + "\" --other") == expected,
            "多参数命令应提取 .seat 路径并忽略诊断参数");
        Assert(LaunchArgumentHelper.FindSeatPath("--benchmark") == null, "诊断参数不应被当作班级文件");
        Assert(LaunchArgumentHelper.FindSeatPath("") == null && LaunchArgumentHelper.FindSeatPath(null) == null,
            "空参数应返回 null");
        Assert(LaunchArgumentHelper.FindSeatPath("C:\\bad\0path.seat") == null,
            "含非法字符的路径应安全失败而不是抛出异常");
        Assert(LaunchArgumentHelper.FindSeatPath("\"unterminated path.seat") != null,
            "未闭合引号容错后仍可解析");
        Assert(LaunchArgumentHelper.NormalizeSeatPathToken(" \"" + expected + "\" ") == expected,
            "单个参数引号与空白应被去除");
        Assert(LaunchArgumentHelper.NormalizeSeatPathToken("notes.txt") == null, "非 .seat 文件应忽略");
        List<string> parts = LaunchArgumentHelper.SplitArguments("one \"two words\" three");
        Assert(parts.Count == 3 && parts[0] == "one" && parts[1] == "two words" && parts[2] == "three",
            "引号参数拆分结果不正确");
    }

    private static void ClipboardTextSanitizesTableFields()
    {
        Assert(ClipboardText.TsvField("张\t三\r\n备注") == "张 三  备注", "TSV 字段应清理制表符与换行");
        Assert(ClipboardText.TsvField(null) == "", "null 字段应输出空串");
        Assert(ClipboardText.SingleLine("a\nb") == "a b", "单行转换应替换换行");
        Assert(ClipboardText.CsvField("普通") == "普通", "普通 CSV 字段不应加引号");
        Assert(ClipboardText.CsvField("含,逗号") == "\"含,逗号\"", "含逗号字段应加引号");
        Assert(ClipboardText.CsvField("含\"引号") == "\"含\"\"引号\"", "引号应双写转义");
        string multiline = ClipboardText.CsvField("a\r\nb");
        Assert(multiline.StartsWith("\"") && multiline.EndsWith("\""), "含换行字段应加引号");
        foreach (string dangerous in new[] { "=1+1", "+cmd", "-2", "@提醒", "\t缩进", "'已有单引号" })
        {
            string guarded = ClipboardText.CsvField(dangerous);
            Assert(guarded.StartsWith("'", StringComparison.Ordinal),
                "表格公式起始字符应补单引号防护：" + dangerous);
        }
        Assert(ClipboardText.CsvField("'已有单引号") == "''已有单引号",
            "已有前导单引号应再补一层，导入端只剥离一层才能还原");
        Assert(ClipboardText.CsvField("=SUM(1,2)") == "\"'=SUM(1,2)\"",
            "公式字段应先补单引号再按 CSV 规则包裹双引号");
        string roundTrip = "姓名,备注\r\n公式同学," + ClipboardText.CsvField("=SUM(1,2)") + "\r\n"
            + "引号同学," + ClipboardText.CsvField("'原文说明") + "\r\n";
        List<StudentImportRow> parsed = StudentImportParser.ParseText(roundTrip);
        Assert(parsed.Count == 2 && parsed[0].Student.Notes == "=SUM(1,2)"
            && parsed[1].Student.Notes == "'原文说明",
            "合并后的 CSV 转义应能被导入解析还原（含公式前缀和原有单引号）");
    }

    private static void SeatingCsvExporterUsesPassedRoomAndSharedEscaping()
    {
        Classroom previewRoom = new(2, 2);
        Student previewStudent = new("预览甲")
        {
            Id = "preview-a",
            StudentNumber = "001",
            Gender = Gender.Female,
            Height = 165,
            Vision = 5.0,
            Group = "一组",
            IsLeader = true,
            Grade = 95,
            Notes = "=重点,含逗号"
        };
        previewRoom.Seats[0, 0].Student = previewStudent;

        Student inactiveStudent = new("停用乙") { Id = "preview-b", Notes = "原备注" };
        previewRoom.Seats[0, 1].IsActive = false;
        previewRoom.Seats[0, 1].Student = inactiveStudent;

        previewRoom.Seats[1, 1].IsActive = false;

        Classroom currentRoom = new(2, 2);
        currentRoom.Seats[0, 0].Student = new Student("当前丙") { Id = "current-c", Notes = "当前备注" };

        string csv = SeatingCsvExporter.BuildCsv(previewRoom);
        string currentCsv = SeatingCsvExporter.BuildCsv(currentRoom);
        string[] lines = csv.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
        Assert(lines.Length == 4 && lines[0] == SeatingCsvExporter.Header,
            "CSV 表头或行数不符合预期（停用空座应跳过）：" + lines.Length);
        Assert(lines[1] == "1,1,预览甲,001,女,165,5.0,一组,是,95,\"'=重点,含逗号\"",
            "预览学生行或统一转义不符合预期：" + lines[1]);
        Assert(lines[2] == "1,2,停用乙,,,,,,否,,原备注；座位已停用",
            "停用座位上的学生不应静默丢失：" + lines[2]);
        Assert(lines[3] == "2,1,,,,,,,,,空座", "启用空座行格式不符合预期：" + lines[3]);
        Assert(csv.Contains("预览甲") && !csv.Contains("当前丙")
            && currentCsv.Contains("当前丙") && !currentCsv.Contains("预览甲"),
            "CSV 导出应完全由传入的教室对象决定，不能混入当前排座或遗漏预览布局");
        Assert(SeatingCsvExporter.BuildCsv(null) == SeatingCsvExporter.Header + Environment.NewLine,
            "空输入应只输出表头而不抛异常");

        List<StudentImportRow> parsed = SeatingImportRows(csv);
        Assert(parsed.Count == 2 && parsed[0].Student.Name == "预览甲"
            && parsed[0].Student.Notes == "=重点,含逗号"
            && parsed[0].Student.StudentNumber == "001"
            && parsed[1].Student.Name == "停用乙" && parsed[1].Student.Notes == "原备注；座位已停用",
            "导出的 CSV 应能被导入器解析并还原公式样式备注与停用备注");
    }

    private static List<StudentImportRow> SeatingImportRows(string csv)
    {
        return StudentImportParser.ParseText(csv).FindAll(row => row.Error == null);
    }

    private static void DefaultDialogDirectoryResolution()
    {
        string root = Path.Combine(Path.GetTempPath(), "ClassSeating.DialogDirTest");
        string docs = Path.Combine(root, "Docs");
        string fallback = Path.Combine(root, "Data");
        string currentFile = Path.Combine(docs, "高一(1)班.seat");

        Assert(DefaultUserDialogDirectory.Resolve(currentFile, "ignored", fallback) == docs,
            "已关联文件的班级应优先沿用文件所在目录");
        Assert(DefaultUserDialogDirectory.Resolve("", "  " + docs + "  ", fallback) == docs,
            "未保存文件应优先使用用户文档目录并去除首尾空白");
        Assert(DefaultUserDialogDirectory.Resolve(null, "", fallback) == fallback,
            "文档目录不可用时应回退到数据目录");
        Assert(DefaultUserDialogDirectory.Resolve("   ", "  ", "  ") == "",
            "全部缺失时应返回空字符串而不是程序目录");
        Assert(DefaultUserDialogDirectory.Resolve("bad\0file.seat", docs, fallback) == docs,
            "非法当前文件路径应安全回退到文档目录");
        Assert(DefaultUserDialogDirectory.ResolveForCurrentUser(currentFile, fallback) == docs,
            "ResolveForCurrentUser 应识别已保存班级目录");

        string unresolved = DefaultUserDialogDirectory.ResolveForCurrentUser("", fallback);
        Assert(!string.IsNullOrWhiteSpace(unresolved), "未保存文件默认目录不应为空");
        Assert(Path.GetFullPath(unresolved) != Path.GetFullPath(AppContext.BaseDirectory),
            "未保存文件默认目录不应落在程序发布目录");
    }

    private static void SnapshotLazyIndexMatchesLinearSemantics()
    {
        StudentSeatPair emptyId = new() { StudentId = "", Row = 0, Column = 0 };
        StudentSeatPair nullId = new() { StudentId = null, Row = 0, Column = 1 };
        StudentSeatPair firstA = new() { StudentId = "a", Row = 1, Column = 0 };
        StudentSeatPair secondA = new() { StudentId = "a", Row = 1, Column = 1 };
        SeatingSnapshot snap = new()
        {
            Rows = 3,
            Columns = 3,
            Assignments = [emptyId, nullId, firstA, secondA]
        };

        Assert(ReferenceEquals(snap.GetStudentSeat("a"), firstA),
            "重复学生记录应返回列表中的第一条，保持旧线性查找语义");
        Assert(ReferenceEquals(snap.GetStudentSeat(""), emptyId),
            "空字符串学生ID不应与 null 混淆");
        Assert(ReferenceEquals(snap.GetStudentSeat(null), nullId),
            "null 学生ID 应匹配 StudentId 为 null 的记录");
        Assert(snap.GetStudentSeat("missing") == null, "不存在的学生应返回 null");
        Assert(ReferenceEquals(snap.FindStudentSeatAt(1, 0), firstA),
            "按座位位置查找应返回第一条记录");
        Assert(ReferenceEquals(snap.FindStudentSeatAt(0, 1), nullId),
            "位置索引应保留 StudentId 为 null 的记录");
        Assert(snap.FindStudentSeatAt(2, 2) == null, "未占用的位置应返回 null");

        StudentSeatPair added = new() { StudentId = "z", Row = 2, Column = 2 };
        snap.Assignments.Add(added);
        Assert(ReferenceEquals(snap.GetStudentSeat("z"), added)
            && ReferenceEquals(snap.FindStudentSeatAt(2, 2), added),
            "同一列表新增记录后惰性索引应按数量变化自动重建");

        SeatingSnapshot replacedSnap = new()
        {
            Rows = 3,
            Columns = 3,
            Assignments = [firstA]
        };
        Assert(ReferenceEquals(replacedSnap.GetStudentSeat("a"), firstA), "初始索引失败");
        replacedSnap.Assignments = [new StudentSeatPair { StudentId = "b", Row = 2, Column = 1 }];
        Assert(replacedSnap.GetStudentSeat("a") == null
            && replacedSnap.GetStudentSeat("b").Row == 2
            && replacedSnap.FindStudentSeatAt(1, 0) == null
            && replacedSnap.FindStudentSeatAt(2, 1).StudentId == "b",
            "替换 Assignments 列表引用后应重建学生与位置索引");
        replacedSnap.Assignments = null;
        Assert(replacedSnap.GetStudentSeat("b") == null && replacedSnap.FindStudentSeatAt(2, 1) == null,
            "Assignments 置空后索引应失效而不是返回旧记录");

        // 位置编码应区分负坐标/大列号，且列数回退与旧判断完全一致。
        SeatingSnapshot negativeSnap = new()
        {
            Rows = 1,
            Columns = 1,
            Assignments = [new StudentSeatPair { StudentId = "neg", Row = -1, Column = 2 }]
        };
        Assert(negativeSnap.FindStudentSeatAt(-1, 2).StudentId == "neg"
            && negativeSnap.FindStudentSeatAt(0, 1) == null,
            "位置索引不应把负坐标/不同列号折叠成同一个键");

        SeatingSnapshot inactive = new() { Rows = 2, Columns = 0, InactiveSeats = [6] };
        Assert(inactive.IsSeatInactive(1, 2, 4), "Columns=0 时应按回退列数判断停用座位");
        Assert(!inactive.IsSeatInactive(1, 2, 3), "回退列数不同导致越界时应返回 false");
        Assert(!inactive.IsSeatInactive(1, 3, 4) && !inactive.IsSeatInactive(-1, 0, 4),
            "越界或负坐标不应命中停用座位");
        inactive.Columns = 3;
        Assert(inactive.IsSeatInactive(2, 0, 4), "快照自身 Columns 优先于回退列数");
        Assert(!inactive.IsSeatInactive(1, 2, 4), "使用快照列数时同一索引应对应新坐标");
        inactive.InactiveSeats.Add(0);
        Assert(inactive.IsSeatInactive(0, 0, 4), "停用座位列表新增后索引应自动重建");
        inactive.InactiveSeats = null;
        Assert(!inactive.IsSeatInactive(0, 0, 4), "停用列表置空后应按未记录处理");

        // 原地同数量替换元素：约定需显式失效索引；失效后应重建为新内容。
        SeatingSnapshot inPlace = new()
        {
            Rows = 2,
            Columns = 2,
            Assignments =
            [
                new StudentSeatPair { StudentId = "a", Row = 0, Column = 0 },
                new StudentSeatPair { StudentId = "b", Row = 0, Column = 1 }
            ]
        };
        Assert(inPlace.GetStudentSeat("a") != null && inPlace.FindStudentSeatAt(1, 1) == null,
            "原地替换前索引初始化失败");
        inPlace.Assignments[0] = new StudentSeatPair { StudentId = "c", Row = 1, Column = 1 };
        inPlace.InvalidateLazyIndexes();
        Assert(inPlace.GetStudentSeat("a") == null
            && inPlace.GetStudentSeat("c")?.Row == 1
            && inPlace.FindStudentSeatAt(0, 0) == null
            && inPlace.FindStudentSeatAt(1, 1)?.StudentId == "c",
            "原地同数量替换 Assignments 后显式失效索引应重建");
        SeatingSnapshot inPlaceInactive = new() { Rows = 2, Columns = 2, InactiveSeats = [0, 1] };
        Assert(inPlaceInactive.IsSeatInactive(0, 0, 2) && inPlaceInactive.IsSeatInactive(0, 1, 2)
            && !inPlaceInactive.IsSeatInactive(1, 1, 2), "停用座位初始索引失败");
        inPlaceInactive.InactiveSeats[0] = 3;
        inPlaceInactive.InvalidateLazyIndexes();
        Assert(!inPlaceInactive.IsSeatInactive(0, 0, 2) && inPlaceInactive.IsSeatInactive(0, 1, 2)
            && inPlaceInactive.IsSeatInactive(1, 1, 2),
            "原地同数量替换 InactiveSeats 后显式失效索引应重建");
    }

    private static void SnapshotPreviewHistoryExcludesSelfAndNewer()
    {
        DateTime baseTime = new(2026, 12, 16, 10, 0, 0, DateTimeKind.Utc);
        SeatingSnapshot Make(string name, int minute, int column)
        {
            var snap = new SeatingSnapshot
            {
                Name = name,
                CreateTime = baseTime.AddMinutes(minute),
                Rows = 1,
                Columns = 3
            };
            snap.Assignments.Add(Pair("a", 0, column));
            return snap;
        }

        // 快照列表新→旧：S3 与 S2 当前座位相同（col=1），S1 在 col=2。
        SeatingSnapshot s3 = Make("S3", 30, 1);
        SeatingSnapshot s2 = Make("S2", 20, 1);
        SeatingSnapshot s1 = Make("S1", 10, 2);
        List<SeatingSnapshot> snapshots = [s3, s2, s1];

        Assert(SeatingSnapshotQuery.SameLayout(s3, s2) && !SeatingSnapshotQuery.SameLayout(s2, s1),
            "快照布局相同判断不符合预期");
        List<SeatingSnapshot> previewS1 = SeatingSnapshotQuery.BuildPreviewHistory(snapshots, 2);
        Assert(previewS1.Count == 0, "预览最早快照 S1 时历史不应包含自身或更新快照，实际：" + previewS1.Count);
        List<SeatingSnapshot> previewS2 = SeatingSnapshotQuery.BuildPreviewHistory(snapshots, 1);
        Assert(previewS2.Count == 1 && ReferenceEquals(previewS2[0], s1),
            "预览 S2 时历史只能包含更旧的 S1（不含自身 S2 与更新的 S3）");
        List<SeatingSnapshot> previewS3 = SeatingSnapshotQuery.BuildPreviewHistory(snapshots, 0);
        Assert(previewS3.Count == 1 && ReferenceEquals(previewS3[0], s1),
            "预览 S3 时与预览同布局的较旧 S2 应按前缀去重，只保留 S1");
        Assert(SeatingSnapshotQuery.BuildPreviewHistory(null, 0).Count == 0
            && SeatingSnapshotQuery.BuildPreviewHistory(snapshots, -1).Count == 0
            && SeatingSnapshotQuery.BuildPreviewHistory(snapshots, 99).Count == 0,
            "非法快照列表或索引应返回空历史");
        Assert(snapshots.Count == 3 && snapshots[0] == s3 && snapshots[1] == s2 && snapshots[2] == s1,
            "构建预览历史不应修改原快照列表");

        // 比预览更旧但布局与预览相同的连续副本按前缀去重，不吞掉真正的上一轮 S1。
        SeatingSnapshot s2Dup = Make("S2 副本", 15, 1);
        List<SeatingSnapshot> withDuplicate = [s3, s2, s2Dup, s1];
        List<SeatingSnapshot> deduped = SeatingSnapshotQuery.BuildPreviewHistory(withDuplicate, 1);
        Assert(deduped.Count == 1 && ReferenceEquals(deduped[0], s1),
            "与预览布局相同的较旧快照应做前缀去重");
        List<SeatingSnapshot> currentBefore = SeatingSnapshotQuery.BuildHistoryBefore(snapshots, 1);
        Assert(currentBefore.Count == 1 && ReferenceEquals(currentBefore[0], s1),
            "当前状态历史锚点口径应与预览一致");

        var sameSeatRule = new SeatingRule(RuleType.SameSeatAsPrev, "与上一轮同座")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            HistoryCompareCount = 1
        };
        var student = Student("a", "甲");

        Classroom MakeRoom(int column)
        {
            var room = new Classroom(1, 3);
            room.Seats[0, column].Student = student;
            return room;
        }

        // 预览 S2：若误含更新且同座的 S3，会被当成上一轮而误判满足；正确历史只有 S1（不同座）→ 不满足。
        var previewEngineS2 = new RuleEngine(MakeRoom(1), [student], [sameSeatRule]);
        previewEngineS2.SetHistorySnapshots(previewS2);
        bool previewS2Satisfied = previewEngineS2.EvaluateRule(sameSeatRule);
        Assert(!previewS2Satisfied,
            "预览 S2 历史只应含更旧 S1，不应把更新且同座的 S3 当作上一轮");

        // 模拟恢复 S2 后的真实评价：使用相同锚点历史，结果应与预览一致。
        var realEngineS2 = new RuleEngine(MakeRoom(1), [student], [sameSeatRule]);
        realEngineS2.SetHistorySnapshots(currentBefore);
        Assert(realEngineS2.EvaluateRule(sameSeatRule) == previewS2Satisfied,
            "恢复 S2 后的真实历史评价应与预览评价一致");

        // 预览 S1：历史为空，SameSeatAsPrev 无依据满足；恢复 S1 后也应一致。
        var previewEngineS1 = new RuleEngine(MakeRoom(2), [student], [sameSeatRule]);
        previewEngineS1.SetHistorySnapshots(previewS1);
        bool previewS1Satisfied = previewEngineS1.EvaluateRule(sameSeatRule);
        Assert(!previewS1Satisfied, "预览 S1 历史为空时 SameSeatAsPrev 不应满足");
        List<SeatingSnapshot> restoredS1History = SeatingSnapshotQuery.BuildHistoryBefore(snapshots, 2);
        var realEngineS1 = new RuleEngine(MakeRoom(2), [student], [sameSeatRule]);
        realEngineS1.SetHistorySnapshots(restoredS1History);
        Assert(restoredS1History.Count == 0
            && realEngineS1.EvaluateRule(sameSeatRule) == previewS1Satisfied,
            "恢复 S1 后的真实历史评价应与预览评价一致（历史为空）");
    }

    private static void SnapshotCurrentStateAndIndexConsistency()
    {
        Student a = Student("a", "甲");
        Student b = Student("b", "乙");
        Classroom room = new(2, 3);
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].IsActive = false;
        room.DeskmateGroups = [[0, 1], [2]];
        SeatingSnapshot exact = SeatingSnapshot.FromClassroom(room, "当前", SnapshotType.Manual);

        Assert(SeatingSnapshotQuery.MatchesClassroom(exact, room),
            "与当前教室完全一致的快照应匹配当前状态");
        Assert(SeatingSnapshotQuery.SnapshotRestoreUnchanged(exact, room, 0, 0),
            "恢复当前且内容一致快照应判定为无变化");
        Assert(!SeatingSnapshotQuery.SnapshotRestoreUnchanged(exact, room, 1, 0)
            && !SeatingSnapshotQuery.SnapshotRestoreUnchanged(exact, room, -1, 0)
            && !SeatingSnapshotQuery.SnapshotRestoreUnchanged(exact, room, 0, -1)
            && !SeatingSnapshotQuery.SnapshotRestoreUnchanged(exact, room, 0, 1),
            "非当前快照或非法索引恢复不应判定为无变化");
        Assert(!SeatingSnapshotQuery.SnapshotRestoreUnchanged(null, room, 0, 0),
            "空快照对象恢复不应判定为无变化");

        ClassroomDirection savedDirection = room.Direction;
        room.Direction = ClassroomDirection.East;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "方向不同不应匹配当前快照");
        room.Direction = savedDirection;

        room.PodiumWidth += 1;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "讲台宽度不同不应匹配当前快照");
        room.PodiumWidth -= 1;

        room.HasDeskmates = !room.HasDeskmates;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "同桌开关不同不应匹配当前快照");
        room.HasDeskmates = !room.HasDeskmates;

        int savedPerDesk = room.StudentsPerDesk;
        room.StudentsPerDesk = savedPerDesk == 2 ? 3 : 2;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "每桌人数不同不应匹配当前快照");
        room.StudentsPerDesk = savedPerDesk;

        room.Seats[0, 1].IsActive = true;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "座位启停不同不应匹配当前快照");
        room.Seats[0, 1].IsActive = false;

        List<List<int>> savedGroups = room.DeskmateGroups;
        room.DeskmateGroups = [[0], [1], [2]];
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "同桌分组不同不应匹配当前快照");
        room.DeskmateGroups = savedGroups;

        room.Seats[1, 0].Student = b;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "当前多出学生不应匹配快照");
        room.Seats[1, 0].Student = null;

        room.Seats[0, 0].Student = b;
        Assert(!SeatingSnapshotQuery.MatchesClassroom(exact, room), "同一座位学生不同不应匹配快照");
        room.Seats[0, 0].Student = a;

        var legacy = new SeatingSnapshot { Rows = 0, Columns = 0, InactiveSeats = null, DeskmateGroups = null };
        legacy.Assignments.Add(Pair("a", 0, 0));
        Assert(SeatingSnapshotQuery.MatchesClassroom(legacy, room),
            "旧快照未记录的布局字段不应导致匹配失败");
        legacy.Assignments.Clear();
        Assert(!SeatingSnapshotQuery.MatchesClassroom(legacy, room),
            "空旧快照不应匹配仍有人就座的教室");

        Classroom emptyRoom = new(1, 2);
        SeatingSnapshot emptySnap = SeatingSnapshot.FromClassroom(emptyRoom, "空教室", SnapshotType.Manual);
        Assert(SeatingSnapshotQuery.MatchesClassroom(emptySnap, emptyRoom),
            "空快照应匹配无人就座的同布局教室");
        Assert(SeatingSnapshotQuery.SnapshotRestoreUnchanged(emptySnap, emptyRoom, 0, 0),
            "恢复当前空快照应判定为无变化");
        var legacyEmpty = new SeatingSnapshot { Rows = 0, Columns = 0, InactiveSeats = null, DeskmateGroups = null };
        Assert(SeatingSnapshotQuery.MatchesClassroom(legacyEmpty, emptyRoom),
            "空旧快照应匹配无人就座的教室");

        DateTime baseTime = new(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc);
        Classroom newerRoom = new(1, 2);
        newerRoom.Seats[0, 1].Student = a;
        SeatingSnapshot newerNonEmpty = SeatingSnapshot.FromClassroom(newerRoom, "更新", SnapshotType.Manual);
        newerNonEmpty.CreateTime = baseTime.AddMinutes(20);
        emptySnap.CreateTime = baseTime.AddMinutes(10);
        Classroom olderRoom = new(1, 2);
        olderRoom.Seats[0, 0].Student = b;
        SeatingSnapshot olderNonEmpty = SeatingSnapshot.FromClassroom(olderRoom, "更旧", SnapshotType.Manual);
        olderNonEmpty.CreateTime = baseTime;
        List<SeatingSnapshot> emptyAnchored = [newerNonEmpty, emptySnap, olderNonEmpty];
        List<SeatingSnapshot> anchoredHistory =
            SeatingSnapshotQuery.BuildHistoryForCurrentState(emptyAnchored, 1, emptyRoom);
        Assert(anchoredHistory.Count == 1 && ReferenceEquals(anchoredHistory[0], olderNonEmpty),
            "恢复空快照后的历史只能取锚点之前快照，不能把更新快照当成上一次");
        List<SeatingSnapshot> anchoredPreview = SeatingSnapshotQuery.BuildPreviewHistory(emptyAnchored, 1);
        Assert(anchoredPreview.Count == anchoredHistory.Count
            && ReferenceEquals(anchoredPreview[0], anchoredHistory[0]),
            "空快照预览与恢复后的历史口径应一致");

        SeatingSnapshot emptyNewer = SeatingSnapshot.FromClassroom(emptyRoom, "空1", SnapshotType.Manual);
        SeatingSnapshot emptyDup = SeatingSnapshot.FromClassroom(emptyRoom, "空2", SnapshotType.Manual);
        List<SeatingSnapshot> prefixList = [emptyNewer, emptyDup, olderNonEmpty];
        List<SeatingSnapshot> prefixHistory =
            SeatingSnapshotQuery.BuildHistoryForCurrentState(prefixList, -1, emptyRoom);
        Assert(prefixHistory.Count == 1 && ReferenceEquals(prefixHistory[0], olderNonEmpty),
            "无当前索引时开头连续空快照应视为与当前相同并去重，不能吞掉真实历史");

        Classroom curRoom = new(1, 2);
        curRoom.Seats[0, 0].Student = a;
        Classroom otherRoom = new(1, 2);
        otherRoom.Seats[0, 1].Student = a;
        SeatingSnapshot sNewer = SeatingSnapshot.FromClassroom(otherRoom, "新", SnapshotType.Manual);
        SeatingSnapshot sMismatchCurrent = SeatingSnapshot.FromClassroom(otherRoom, "失配当前", SnapshotType.Manual);
        SeatingSnapshot sOld = SeatingSnapshot.FromClassroom(otherRoom, "旧", SnapshotType.Manual);
        List<SeatingSnapshot> mismatchList = [sNewer, sMismatchCurrent, sOld];
        List<SeatingSnapshot> mismatchHistory =
            SeatingSnapshotQuery.BuildHistoryForCurrentState(mismatchList, 1, curRoom);
        Assert(mismatchHistory.Count == 3
            && ReferenceEquals(mismatchHistory[0], sNewer)
            && ReferenceEquals(mismatchHistory[1], sMismatchCurrent)
            && ReferenceEquals(mismatchHistory[2], sOld),
            "CurrentSnapshotIndex 指向内容失配快照时，它也应是有效历史，不能无条件跳过");
        Assert(SeatingSnapshotQuery.BuildHistoryForCurrentState(null, -1, curRoom).Count == 0
            && SeatingSnapshotQuery.BuildHistoryForCurrentState(mismatchList, -1, null).Count == 0,
            "空列表或空教室应返回空历史");

        var cls = new ClassGroup();
        var snap0 = new SeatingSnapshot { Id = "0", Name = "0" };
        var snap1 = new SeatingSnapshot { Id = "1", Name = "1" };
        var snap2 = new SeatingSnapshot { Id = "2", Name = "2" };
        cls.Snapshots.Add(snap0);
        cls.Snapshots.Add(snap1);
        cls.Snapshots.Add(snap2);
        cls.CurrentSnapshotIndex = 1;
        cls.RemoveSnapshot(0);
        Assert(cls.Snapshots.Count == 2 && cls.CurrentSnapshotIndex == 0
            && ReferenceEquals(cls.Snapshots[0], snap1),
            "删除当前快照之前的快照后当前索引应随之前移");
        cls.RemoveSnapshot(0);
        Assert(cls.Snapshots.Count == 1 && cls.CurrentSnapshotIndex == -1
            && ReferenceEquals(cls.Snapshots[0], snap2),
            "删除当前快照后当前索引应清空");
        cls.RemoveSnapshot(0);
        Assert(cls.Snapshots.Count == 0 && cls.CurrentSnapshotIndex == -1,
            "删除最后一份快照后当前索引应保持 -1");
        cls.RemoveSnapshot(0);
        Assert(cls.Snapshots.Count == 0 && cls.CurrentSnapshotIndex == -1,
            "对空快照列表删除不应破坏索引");
        cls.AddSnapshot(snap0, 2);
        cls.AddSnapshot(snap1, 2);
        Assert(cls.Snapshots.Count == 2 && cls.CurrentSnapshotIndex == 0
            && ReferenceEquals(cls.Snapshots[0], snap1) && ReferenceEquals(cls.Snapshots[1], snap0),
            "添加快照应按上限保留最新项并标记为当前");
    }

    private static void SnapshotLayoutIndexAndEscapeBoundaries()
    {
        Classroom room = new(2, 6);
        List<List<int>> expectedGroups = [];
        HashSet<int> seenStarts = [];
        for (int c = 0; c < room.Columns; c++)
        {
            List<int> group = room.GetDeskmateGroup(c);
            if (group.Count < 2) continue;
            if (seenStarts.Add(group[0])) expectedGroups.Add(group);
        }
        List<List<int>> layoutGroups = room.GetDeskmateLayoutGroups();
        Assert(layoutGroups.Count == expectedGroups.Count && layoutGroups.Count == 3,
            "同桌底板分组数量与逐列口径不一致");
        for (int i = 0; i < layoutGroups.Count; i++)
            Assert(layoutGroups[i].SequenceEqual(expectedGroups[i]), "同桌底板分组顺序或内容不一致");
        room.HasDeskmates = false;
        Assert(room.GetDeskmateLayoutGroups().Count == 0, "关闭同桌模式不应返回底板分组");

        DateTime baseTime = new(2026, 12, 17, 1, 0, 0, DateTimeKind.Utc);
        SeatingSnapshot MakeEmpty(string name, int minute)
        {
            return new SeatingSnapshot { Name = name, CreateTime = baseTime.AddMinutes(minute) };
        }
        SeatingSnapshot emptyNew = MakeEmpty("新空", 30);
        SeatingSnapshot emptyOld = MakeEmpty("旧空", 20);
        SeatingSnapshot nonEmptyOld = MakeEmpty("旧非空", 10);
        nonEmptyOld.Assignments.Add(Pair("a", 0, 1));
        List<SeatingSnapshot> emptyHistory = SeatingSnapshotQuery.BuildHistoryBefore(
            [emptyNew, emptyOld, nonEmptyOld], 0);
        Assert(emptyHistory.Count == 1 && ReferenceEquals(emptyHistory[0], nonEmptyOld),
            "空布局前缀去重后应保留首个非相同布局快照");

        SeatingSnapshot dupNew = MakeEmpty("重复位置新", 30);
        dupNew.Assignments.Add(Pair("a", 0, 1));
        dupNew.Assignments.Add(Pair("b", 0, 1));
        SeatingSnapshot dupOld = MakeEmpty("重复位置旧", 20);
        dupOld.Assignments.Add(Pair("a", 0, 1));
        dupOld.Assignments.Add(Pair("b", 0, 1));
        Assert(!SeatingSnapshotQuery.SameLayout(dupNew, dupOld), "含重复位置的布局应保守判为不相同");
        List<SeatingSnapshot> dupHistory = SeatingSnapshotQuery.BuildHistoryBefore([dupNew, dupOld], 0);
        Assert(dupHistory.Count == 1 && ReferenceEquals(dupHistory[0], dupOld),
            "锚点含重复位置时不应误去重较旧快照");

        SeatingSnapshot nullNew = MakeEmpty("空记录新", 30);
        nullNew.Assignments.Add(null);
        SeatingSnapshot nullOld = MakeEmpty("空记录旧", 20);
        nullOld.Assignments.Add(null);
        Assert(!SeatingSnapshotQuery.SameLayout(nullNew, nullOld), "含空记录的布局应保守判为不相同");
        List<SeatingSnapshot> nullHistory = SeatingSnapshotQuery.BuildHistoryBefore([nullNew, nullOld], 0);
        Assert(nullHistory.Count == 1 && ReferenceEquals(nullHistory[0], nullOld),
            "锚点含空记录时不应误去重较旧快照");

        string path = TempFile("snapshot-escape.seat");
        var cls = new ClassGroup { Name = "快照转义班" };
        Student specialStudent = Student("s|%2C=;1", "甲");
        cls.Students.Add(specialStudent);
        cls.Classroom.Seats[0, 1].Student = specialStudent;
        var snap = new SeatingSnapshot
        {
            Id = "sp|%2C=;a\r\nb",
            Name = "名称|=%",
            Description = "描述;=%",
            Rows = cls.Classroom.Rows,
            Columns = cls.Classroom.Columns
        };
        snap.Assignments.Add(Pair(specialStudent.Id, 0, 1));
        cls.Snapshots.Add(snap);
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Snapshots.Count == 1 && loaded.Snapshots[0].Id == snap.Id
            && loaded.Snapshots[0].Name == snap.Name
            && loaded.Snapshots[0].Description == snap.Description
            && loaded.Snapshots[0].Assignments.Count == 1
            && loaded.Snapshots[0].Assignments[0].StudentId == specialStudent.Id,
            "快照ID/名称/描述及分配中的特殊字符序列化后未完整还原");
    }

    private static void StartupAutoSavePreservationDecision()
    {
        string startup = Path.Combine(TempRoot, "startup-A.seat");
        string other = Path.Combine(TempRoot, "other-B.seat");
        DateTime autoWrite = new(2026, 12, 16, 22, 0, 0, DateTimeKind.Utc);
        AutoSaveMetadata metaB = new()
        {
            ClassId = "class-B",
            SourcePath = other,
            TabId = "tab-B",
            SavedUtc = autoWrite
        };
        AutoSaveSessionTab tabB = new()
        {
            TabId = "tab-B",
            FilePath = other,
            ClassId = "class-B",
            IsDirty = true
        };
        AutoSaveSessionTab tabA = new()
        {
            TabId = "tab-A",
            FilePath = startup,
            ClassId = "class-A"
        };

        StartupAutoSaveDecision otherClass = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-B", metaB, [tabB], "tab-B", autoWrite);
        Assert(otherClass.Preserve && otherClass.NeedsCopy && !otherClass.AddRecoveryTab
            && otherClass.OwnerTabId == "tab-B",
            "打开另一个班级文件时应把自动保存转存回原标签恢复副本");

        AutoSaveSessionTab tabBNewer = new()
        {
            TabId = "tab-B",
            FilePath = other,
            ClassId = "class-B",
            RecoveryPath = Path.Combine(TempRoot, "tab-B-newer.seat"),
            RecoveryWriteUtc = autoWrite.AddSeconds(5),
            IsDirty = true
        };
        StartupAutoSaveDecision keepNewer = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-B", metaB, [tabBNewer], "tab-B", autoWrite);
        Assert(keepNewer.Preserve && !keepNewer.NeedsCopy && keepNewer.OwnerTabId == "tab-B",
            "原标签已有更新的恢复副本时不应被较旧自动保存覆盖");

        AutoSaveSessionTab tabBOlder = new()
        {
            TabId = "tab-B",
            FilePath = other,
            ClassId = "class-B",
            RecoveryPath = Path.Combine(TempRoot, "tab-B-older.seat"),
            RecoveryWriteUtc = autoWrite.AddSeconds(-5),
            IsDirty = true
        };
        StartupAutoSaveDecision replaceOlder = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-B", metaB, [tabBOlder], "tab-B", autoWrite);
        Assert(replaceOlder.Preserve && replaceOlder.NeedsCopy,
            "原标签恢复副本较旧时仍应保留较新的全局自动保存");

        AutoSaveMetadata metaA = new()
        {
            ClassId = "class-A",
            SourcePath = startup,
            TabId = "tab-A",
            SavedUtc = autoWrite
        };
        StartupAutoSaveDecision sameTarget = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-A", metaA, [tabA], "tab-A", autoWrite);
        Assert(!sameTarget.Preserve, "自动保存属于启动文件本身时不应转存");
        StartupAutoSaveDecision legacySame = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-A", null, [tabA], "tab-A", autoWrite);
        Assert(!legacySame.Preserve, "旧版无元数据且同班级的自动保存仍走原有恢复逻辑");

        AutoSaveMetadata metaDifferentPath = new()
        {
            ClassId = "class-A",
            SourcePath = other,
            TabId = "tab-B",
            SavedUtc = autoWrite
        };
        StartupAutoSaveDecision sameClassOtherPath = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-A", metaDifferentPath, [tabB], "tab-B", autoWrite);
        Assert(sameClassOtherPath.Preserve && sameClassOtherPath.AddRecoveryTab
            && sameClassOtherPath.NeedsCopy && string.IsNullOrEmpty(sameClassOtherPath.OwnerTabId),
            "元数据指向标签班级身份冲突时不得挂该标签，应新增恢复标签");
        string recoveryPathOnConflict = AutoSaveProvenance.ResolveRecoveryTabPath(
            other, "class-A", [tabB], "class-A");
        Assert(sameClassOtherPath.AddRecoveryTab && recoveryPathOnConflict == null,
            "新增恢复标签时若另一标签以不同班级占用该路径，不得复用其正式 FilePath");

        string otherA = Path.Combine(TempRoot, "other-A.seat");
        AutoSaveSessionTab tabOtherA = new()
        {
            TabId = "tab-other-A",
            FilePath = other,
            ClassId = "class-A",
            IsDirty = true
        };
        AutoSaveMetadata metaSameClassOther = new()
        {
            ClassId = "class-A",
            SourcePath = other,
            TabId = "tab-other-A",
            SavedUtc = autoWrite
        };
        StartupAutoSaveDecision sameClassOtherPathOk = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-A", metaSameClassOther, [tabOtherA], "tab-other-A", autoWrite);
        Assert(sameClassOtherPathOk.Preserve && sameClassOtherPathOk.OwnerTabId == "tab-other-A"
            && sameClassOtherPathOk.NeedsCopy,
            "同班级但来源路径不同的自动保存属于其他文档，身份一致时应保留到原标签");

        // 元数据 TabId=tab-A 已不在会话，sessionAutoSaveTabId 指向另一班标签 tab-B：
        // 不得仅凭会话活动标签把 A 的自动保存挂到 B（避免覆盖 B 的 RecoveryPath/正式 FilePath）。
        AutoSaveMetadata metaMissingTab = new()
        {
            ClassId = "class-A",
            SourcePath = otherA,
            TabId = "tab-A",
            SavedUtc = autoWrite
        };
        StartupAutoSaveDecision staleSessionOwner = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-S", "class-A", metaMissingTab, [tabB], "tab-B", autoWrite);
        Assert(staleSessionOwner.Preserve && staleSessionOwner.AddRecoveryTab
            && staleSessionOwner.NeedsCopy && string.IsNullOrEmpty(staleSessionOwner.OwnerTabId),
            "元数据标签缺失时不应无条件按 sessionAutoSaveTabId 挂到班级不一致的标签");

        AutoSaveSessionTab tabAOtherPath = new()
        {
            TabId = "tab-A",
            FilePath = Path.Combine(TempRoot, "wrong-A.seat"),
            ClassId = "class-A",
            IsDirty = true
        };
        StartupAutoSaveDecision pathConflict = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-S", "class-A", metaMissingTab, [tabAOtherPath], "tab-A", autoWrite);
        Assert(pathConflict.Preserve && pathConflict.AddRecoveryTab
            && string.IsNullOrEmpty(pathConflict.OwnerTabId),
            "元数据 TabId 对应标签来源路径不一致时不得挂该标签");

        AutoSaveSessionTab tabAWrongClass = new()
        {
            TabId = "tab-A",
            FilePath = otherA,
            ClassId = "class-B",
            IsDirty = true
        };
        StartupAutoSaveDecision classConflict = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-S", "class-A", metaMissingTab, [tabAWrongClass], "tab-A", autoWrite);
        Assert(classConflict.Preserve && classConflict.AddRecoveryTab
            && string.IsNullOrEmpty(classConflict.OwnerTabId),
            "元数据 TabId 对应标签班级身份冲突时不得挂该标签");

        // 旧版无元数据兼容：可保留 sessionAutoSaveTabId，但标签记录班级 Id 时必须一致。
        AutoSaveSessionTab legacyWrongClass = new()
        {
            TabId = "tab-B",
            FilePath = other,
            ClassId = "class-B"
        };
        StartupAutoSaveDecision legacyMismatch = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-S", "class-A", null, [legacyWrongClass], "tab-B", autoWrite);
        Assert(legacyMismatch.Preserve && legacyMismatch.AddRecoveryTab
            && string.IsNullOrEmpty(legacyMismatch.OwnerTabId),
            "旧版无元数据时 sessionAutoSaveTabId 对应标签班级不一致不应选中");
        AutoSaveSessionTab legacyEmptyClass = new()
        {
            TabId = "tab-C",
            FilePath = other,
            ClassId = ""
        };
        StartupAutoSaveDecision legacyNoClassId = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-S", "class-A", null, [legacyEmptyClass], "tab-C", autoWrite);
        Assert(legacyNoClassId.Preserve && legacyNoClassId.NeedsCopy
            && legacyNoClassId.OwnerTabId == "tab-C",
            "旧版无元数据且标签未记录 ClassId 时应保留会话活动标签兼容路径");

        // PreserveOtherSessionAutoSave 写入前复用的身份校验边界：元数据存在时班级/路径必须一致（空班级不放行）。
        Assert(AutoSaveProvenance.OwnerMatchesAutoSave("class-A", otherA, "class-A", metaMissingTab),
            "标签班级/路径与元数据一致时应允许绑定");
        Assert(!AutoSaveProvenance.OwnerMatchesAutoSave("", otherA, "class-A", metaMissingTab)
            && !AutoSaveProvenance.OwnerMatchesAutoSave("class-B", otherA, "class-A", metaMissingTab)
            && !AutoSaveProvenance.OwnerMatchesAutoSave("class-A", other, "class-A", metaMissingTab),
            "元数据存在时标签班级为空/班级不一致/路径不一致均不得绑定");
        Assert(!AutoSaveProvenance.OwnerMatchesAutoSave("class-A", otherA, "class-A",
                new AutoSaveMetadata { ClassId = "class-B", SourcePath = otherA, TabId = "tab-A" }),
            "元数据班级与自动保存实际班级冲突时不得绑定");
        Assert(AutoSaveProvenance.OwnerMatchesAutoSave("class-A", other, "class-A", null)
            && AutoSaveProvenance.OwnerMatchesAutoSave("", other, "class-A", null)
            && !AutoSaveProvenance.OwnerMatchesAutoSave("class-B", other, "class-A", null),
            "旧版无元数据时标签有班级 Id 须匹配，无班级 Id 允许兼容");

        StartupAutoSaveDecision legacyOwner = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-B", null, [tabB], "tab-B", autoWrite);
        Assert(legacyOwner.Preserve && legacyOwner.NeedsCopy && legacyOwner.OwnerTabId == "tab-B",
            "旧版无元数据时应能通过会话活动标签定位原标签");

        StartupAutoSaveDecision noOwner = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-B", metaB, [tabA], null, autoWrite);
        Assert(noOwner.Preserve && noOwner.AddRecoveryTab && noOwner.NeedsCopy
            && string.IsNullOrEmpty(noOwner.OwnerTabId),
            "找不到原标签且会话非空时应新增恢复标签承载自动保存");
        StartupAutoSaveDecision explicitEmpty = AutoSaveProvenance.DecideStartupFileAutoSave(
            startup, "class-A", "class-B", metaB, [], null, autoWrite, true);
        Assert(!explicitEmpty.Preserve, "用户已显式关闭全部标签时不应复活旧自动保存");
        Assert(AutoSaveProvenance.ResolveRecoveryTabPath(other, "class-A", [tabOtherA], "class-A") == other
            && AutoSaveProvenance.ResolveRecoveryTabPath(other, "class-A", [tabOtherA], null) == other
            && AutoSaveProvenance.ResolveRecoveryTabPath(other, "class-A", [], "class-A") == other,
            "无标签冲突且磁盘班级一致/不可读时应保留恢复标签 FilePath");
        Assert(AutoSaveProvenance.ResolveRecoveryTabPath(other, "class-A", [tabB], "class-A") == null
            && AutoSaveProvenance.ResolveRecoveryTabPath(other, "class-A", [legacyEmptyClass], "class-A") == null,
            "其他标签以不同班级或空班级占用路径时恢复标签应转为未命名标签");
        Assert(AutoSaveProvenance.ResolveRecoveryTabPath(other, "class-A", [], "class-B") == null,
            "磁盘文件班级与自动保存班级不一致时不得绑定正式路径");
        Assert(AutoSaveProvenance.ResolveRecoveryTabPath("", "class-A", [], "class-A") == null
            && AutoSaveProvenance.ResolveRecoveryTabPath(other, "", [], "class-A") == null,
            "缺少来源路径或自动保存班级时应返回 null");
        Assert(!AutoSaveProvenance.DecideStartupFileAutoSave(
                "", "class-A", "class-B", metaB, [tabB], "tab-B", autoWrite).Preserve
            && !AutoSaveProvenance.DecideStartupFileAutoSave(
                startup, "", "class-B", metaB, [tabB], "tab-B", autoWrite).Preserve
            && !AutoSaveProvenance.DecideStartupFileAutoSave(
                startup, "class-A", "", metaB, [tabB], "tab-B", autoWrite).Preserve,
            "缺少启动路径或班级身份时不应误判为需要保留");
    }

    private static void RuleParamValidation()
    {
        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            SeatingRule seeded = new(info.Type, info.Name);
            Assert(RuleInput.ValidateParams(seeded, out string seedProblem),
                "规则目录默认参数未通过校验：" + info.Type + " · " + seedProblem);
            foreach (RuleParamSpec spec in info.Params)
            {
                var bare = new SeatingRule { RuleType = info.Type };
                if (spec.Type == ParamValueType.Int)
                {
                    int expected = int.Parse(spec.DefaultValue, System.Globalization.CultureInfo.InvariantCulture);
                    Assert(bare.GetParamInt(spec.Key, -999) == expected,
                        "缺参整数回退与目录默认不一致：" + info.Type + "." + spec.Key);
                }
                else if (spec.Type == ParamValueType.Double)
                {
                    double expected = double.Parse(spec.DefaultValue, System.Globalization.CultureInfo.InvariantCulture);
                    Assert(Math.Abs(bare.GetParamDouble(spec.Key, -999) - expected) < 1e-9,
                        "缺参小数回退与目录默认不一致：" + info.Type + "." + spec.Key);
                }
                else if (spec.Type == ParamValueType.Bool)
                {
                    bool expected = bool.Parse(spec.DefaultValue);
                    Assert(bare.GetParamBool(spec.Key, !expected) == expected,
                        "缺参布尔回退与目录默认不一致：" + info.Type + "." + spec.Key);
                }
            }
        }
        var bareDistance = new SeatingRule { RuleType = RuleType.DistanceLessThan, StudentSelector = StudentSelectorType.All };
        Assert(bareDistance.GetSentence([]).Contains("距离 < 2 格"), "缺参距离描述未按目录默认值 2 显示");
        var bareMultiApart = new SeatingRule { RuleType = RuleType.MultiApart, StudentSelector = StudentSelectorType.All };
        Assert(bareMultiApart.GetSentence([]).Contains("距离 ≥ 3 格"), "缺参多人分散描述未按目录默认值 3 显示");
        var bareLeader = new SeatingRule { RuleType = RuleType.LeaderPosition, StudentSelector = StudentSelectorType.All };
        Assert(bareLeader.GetSentence([]).Contains("前2排"), "缺参班干部前排描述未按目录默认值 2 显示");
        var bareConsecutive = new SeatingRule { RuleType = RuleType.NotConsecutiveInSeatRange, StudentSelector = StudentSelectorType.All };
        Assert(bareConsecutive.GetSentence([]).Contains("连续 ≤ 2 次"), "缺参连续次数描述未按目录默认值 2 显示");
        var bareHistory = new SeatingRule { RuleType = RuleType.FrontBackBalance, StudentSelector = StudentSelectorType.All };
        Assert(bareHistory.HistoryCompareCount == 5, "缺参前后排均衡统计轮数未按目录默认值 5 回退");

        RuleTypeInfo fixedInfo = RuleCatalog.Get(RuleType.FixedPosition);
        RuleParamSpec rowSpec = fixedInfo.Params.Find(p => p.Key == SeatingRule.ParamKeys.Row);
        var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定座位");
        Assert(RuleInput.ValidateParams(fixedRule, out _), "固定座位默认参数应有效");
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, "");
        Assert(!RuleInput.ValidateParams(fixedRule, out string emptyProblem)
            && emptyProblem == "参数「" + rowSpec.Label + "」不能为空",
            "空参数提示不符合预期：" + emptyProblem);
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, "   ");
        Assert(!RuleInput.ValidateParams(fixedRule, out string blankProblem)
            && blankProblem == "参数「" + rowSpec.Label + "」不能为空",
            "空白参数应视为为空：" + blankProblem);
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, "1.5");
        Assert(!RuleInput.ValidateParams(fixedRule, out string fractionalProblem)
            && fractionalProblem.Contains("整数"), "Int 参数应拒绝小数：" + fractionalProblem);
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, "abc");
        Assert(!RuleInput.ValidateParams(fixedRule, out _), "Int 参数应拒绝非数字文本");
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, "0");
        Assert(!RuleInput.ValidateParams(fixedRule, out _), "低于最小值的参数应被拦截");
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, "31");
        Assert(!RuleInput.ValidateParams(fixedRule, out _), "高于最大值的参数应被拦截");
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, rowSpec.Min.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert(RuleInput.ValidateParams(fixedRule, out _), "数值下边界应有效");
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, rowSpec.Max.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert(RuleInput.ValidateParams(fixedRule, out _), "数值上边界应有效");
        fixedRule.SetParam(SeatingRule.ParamKeys.Row, " 2 ");
        Assert(RuleInput.ValidateParams(fixedRule, out _), "首尾空白包裹的整数应可解析");

        RuleTypeInfo mixInfo = RuleCatalog.Get(RuleType.GenderMix);
        RuleParamSpec ratioSpec = mixInfo.Params.Find(p => p.Key == SeatingRule.ParamKeys.Ratio);
        var mixRule = new SeatingRule(RuleType.GenderMix, "性别搭配");
        foreach (string bad in new[] { "NaN", "Infinity", "-Infinity", "abc" })
        {
            mixRule.SetParam(SeatingRule.ParamKeys.Ratio, bad);
            Assert(!RuleInput.ValidateParams(mixRule, out string numberProblem)
                && numberProblem.Contains("有限数字"), "Double 参数应拒绝非法/非有限值 " + bad
                + "：" + numberProblem);
        }
        mixRule.SetParam(SeatingRule.ParamKeys.Ratio, ratioSpec.Min.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert(RuleInput.ValidateParams(mixRule, out _), "Double 下边界应有效");
        mixRule.SetParam(SeatingRule.ParamKeys.Ratio, ratioSpec.Max.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert(RuleInput.ValidateParams(mixRule, out _), "Double 上边界应有效");
        mixRule.SetParam(SeatingRule.ParamKeys.Ratio, "1.5");
        Assert(!RuleInput.ValidateParams(mixRule, out _), "Double 越界应被拦截");
        mixRule.Parameters["LegacyNote"] = "目录外旧键即使为空白也不拦";
        mixRule.SetParam(SeatingRule.ParamKeys.Ratio, "0.5");
        Assert(RuleInput.ValidateParams(mixRule, out _), "目录外旧参数键不应被拦截");

        var sortRule = new SeatingRule(RuleType.HeightSort, "身高排序");
        RuleParamSpec directionSpec = RuleCatalog.Get(RuleType.HeightSort).Params
            .Find(p => p.Key == SeatingRule.ParamKeys.Direction);
        Assert(RuleInput.ValidateParams(sortRule, out _), "枚举默认值应有效");
        sortRule.SetParam(directionSpec.Key, "侧向");
        Assert(!RuleInput.ValidateParams(sortRule, out string enumProblem)
            && enumProblem.Contains("取值无效"), "枚举参数应拒绝选项外取值：" + enumProblem);
        sortRule.SetParam(directionSpec.Key, directionSpec.Options[^1]);
        Assert(RuleInput.ValidateParams(sortRule, out _), "枚举参数应接受选项值");

        RuleTypeInfo boolInfo = RuleCatalog.All.Find(info =>
            info.Params.Exists(p => p.Type == ParamValueType.Bool));
        Assert(boolInfo != null, "规则目录应包含布尔参数");
        RuleParamSpec boolSpec = boolInfo.Params.Find(p => p.Type == ParamValueType.Bool);
        var boolRule = new SeatingRule(boolInfo.Type, "布尔参数");
        Assert(RuleInput.ValidateParams(boolRule, out _), "布尔默认值应有效");
        boolRule.SetParam(boolSpec.Key, "也许");
        Assert(!RuleInput.ValidateParams(boolRule, out string boolProblem)
            && boolProblem.Contains("True 或 False"), "布尔参数应拒绝非法取值：" + boolProblem);
        boolRule.SetParam(boolSpec.Key, "False");
        Assert(RuleInput.ValidateParams(boolRule, out _), "布尔参数应接受 False");

        var unknownRule = new SeatingRule(RuleType.GenderMix, "未知回退规则") { TypeUnknown = true };
        unknownRule.SetParam(SeatingRule.ParamKeys.Ratio, "NaN");
        Assert(RuleInput.ValidateParams(unknownRule, out _), "目录外未知规则不应阻断保存");
    }

    private static void ImportPreviewPresenterFiltersAndTruncates()
    {
        Student existing = Student("ex1", "张三");
        existing.StudentNumber = "100";
        List<Student> existingStudents = [existing];

        StudentImportRow Row(int line, string name, string number)
        {
            return new StudentImportRow
            {
                LineNumber = line,
                Student = new Student(name) { StudentNumber = number }
            };
        }

        List<StudentImportRow> rows = [];
        rows.Add(Row(1, "张三", "100"));
        rows.Add(Row(2, "张三", "100"));
        StudentImportRow warningRow = Row(3, "王五", "300");
        string longWarning = "自定义属性“家庭住址”与现有名单重名，已保留原值供核对";
        warningRow.Warnings.Add(longWarning);
        rows.Add(warningRow);
        rows.Add(new StudentImportRow { LineNumber = 4, Error = "缺少姓名" });
        for (int i = 0; i < 346; i++)
            rows.Add(Row(5 + i, "学生" + i, (1000 + i).ToString()));

        StudentImportPlan overwritePlan = StudentImportPlanner.Build(rows, existingStudents,
            ImportConflictStrategy.Overwrite);
        Assert(overwritePlan.Actions.Count == 350, "导入计划应包含全部 350 行");
        string firstStatus = overwritePlan.Actions[0].Status;
        StudentImportRow firstRowRef = overwritePlan.Actions[0].Row;
        object firstTargetRef = overwritePlan.Actions[0].Target;
        int warningCountBefore = warningRow.Warnings.Count;

        ImportPreviewView all = ImportPreviewPresenter.Build(overwritePlan, ImportPreviewFilter.All, 300);
        Assert(all.TotalCount == 350 && all.FilteredCount == 350
            && all.VisibleRows.Count == 300 && all.Truncated,
            "350 行预览应截断为前 300 行并保留总数");
        Assert(all.FilterSummary.Contains("共 350 条") && all.FilterSummary.Contains("显示前 300 条")
            && all.FilterSummary.Contains("全部 350 行"),
            "全部筛选截断提示未说明实际导入仍为全量：" + all.FilterSummary);
        Assert(all.VisibleRows[0].IsConflict && !all.VisibleRows[0].HasError
            && all.VisibleRows[2].HasWarning && all.VisibleRows[3].HasError,
            "混合行类型标记不正确");
        Assert(all.VisibleRows[2].TooltipText.Contains("警告：" + longWarning)
            && all.VisibleRows[2].TooltipText == all.VisibleRows[2].Text,
            "预览行 Tooltip 应包含完整未省略的警告文本");
        Assert(all.CountSummary.Contains("新增 347 人") && all.CountSummary.Contains("覆盖 1 人")
            && all.CountSummary.Contains("跳过/无法导入 2 行") && all.CountSummary.Contains("1 行有警告"),
            "预览计数摘要不符合预期：" + all.CountSummary);

        // 只读投影：生成预览不得改动计划、动作、导入行或警告集合。
        Assert(overwritePlan.Actions.Count == 350
            && ReferenceEquals(overwritePlan.Actions[0].Row, firstRowRef)
            && ReferenceEquals(overwritePlan.Actions[0].Target, firstTargetRef)
            && overwritePlan.Actions[0].Status == firstStatus
            && warningRow.Warnings.Count == warningCountBefore,
            "导入预览不应修改导入计划或原始行数据");

        ImportPreviewView conflicts = ImportPreviewPresenter.Build(overwritePlan,
            ImportPreviewFilter.Conflicts, 300);
        Assert(conflicts.FilteredCount == 2 && conflicts.VisibleRows.Count == 2
            && conflicts.VisibleRows[0].Kind == 2 && conflicts.VisibleRows[1].Kind == 0
            && conflicts.FilterSummary == "筛选后 2 条，共 350 条",
            "冲突筛选应同时包含覆盖与跳过的重复行");
        Assert(!conflicts.Truncated, "筛选结果不足上限时不应标记截断");

        StudentImportPlan skipPlan = StudentImportPlanner.Build(rows, existingStudents,
            ImportConflictStrategy.Skip);
        ImportPreviewView skipConflicts = ImportPreviewPresenter.Build(skipPlan,
            ImportPreviewFilter.Conflicts, 300);
        Assert(skipConflicts.FilteredCount == 2
            && skipConflicts.VisibleRows.TrueForAll(row => row.Kind == 0),
            "跳过策略下冲突筛选应包含全部跳过行");

        ImportPreviewView issues = ImportPreviewPresenter.Build(overwritePlan,
            ImportPreviewFilter.Issues, 300);
        Assert(issues.FilteredCount == 2 && issues.VisibleRows.Count == 2
            && issues.VisibleRows[0].HasWarning && issues.VisibleRows[1].HasError
            && !issues.Truncated,
            "问题行筛选应只包含警告与错误行");

        List<StudentImportRow> issueRows = [];
        for (int i = 0; i < 350; i++)
        {
            StudentImportRow row = Row(i + 1, "告警学生" + i, (2000 + i).ToString());
            row.Warnings.Add("提示");
            issueRows.Add(row);
        }
        StudentImportPlan issuePlan = StudentImportPlanner.Build(issueRows, [], ImportConflictStrategy.Skip);
        ImportPreviewView issueTruncated = ImportPreviewPresenter.Build(issuePlan,
            ImportPreviewFilter.Issues, 300);
        Assert(issueTruncated.TotalCount == 350 && issueTruncated.FilteredCount == 350
            && issueTruncated.VisibleRows.Count == 300 && issueTruncated.Truncated
            && issueTruncated.FilterSummary.StartsWith("筛选后 350 条，显示前 300 条，共 350 条")
            && issueTruncated.FilterSummary.Contains("导入仍按全部 350 行处理"),
            "筛选后仍超过上限时截断提示不符合预期：" + issueTruncated.FilterSummary);

        List<StudentImportRow> smallRows = [Row(1, "甲", "1"), Row(2, "乙", "2"), Row(3, "丙", "3")];
        StudentImportPlan smallPlan = StudentImportPlanner.Build(smallRows, [], ImportConflictStrategy.Skip);
        ImportPreviewView small = ImportPreviewPresenter.Build(smallPlan, ImportPreviewFilter.All, 300);
        Assert(small.TotalCount == 3 && small.FilteredCount == 3
            && small.VisibleRows.Count == 3 && !small.Truncated
            && small.FilterSummary == "共 3 条",
            "30 行以内（≤300）不应截断");
        ImportPreviewView empty = ImportPreviewPresenter.Build(null, ImportPreviewFilter.All, 300);
        Assert(empty.VisibleRows.Count == 0 && empty.TotalCount == 0 && !empty.Truncated,
            "空计划应安全返回空预览");
    }

    private static void PrintableHtmlKeepsInactiveOccupants()
    {
        var room = new Classroom(2, 2);
        Student active = Student("a", "张三");
        Student inactiveOccupant = Student("b", "李四");
        room.Seats[0, 0].Student = active;
        room.Seats[0, 1].Student = inactiveOccupant;
        room.Seats[0, 1].IsActive = false;
        room.Seats[1, 0].IsActive = false;
        DateTime exportTime = new(2026, 12, 16, 22, 30, 0);

        string html = SeatingPrintableHtml.Build(room, "高一<1>:班", 2, 3, exportTime);
        Assert(html.Contains("<b>张三</b>"), "正常座位应输出学生姓名");
        Assert(html.Contains("李四（已停用）"),
            "停用座位上的学生必须显示姓名与已停用标记，不能静默隐藏");
        Assert(html.Contains("高一&lt;1&gt;:班"), "班级名称 HTML 转义不正确");
        Assert(html.Contains("已入座 2/3 人") && html.Contains("学生 2 人")
            && html.Contains("规则 3 条"),
            "页脚入座数与容量应计入停在用座位上的学生与占用容量");
        Assert(html.Contains("导出时间 2026-12-16 22:30"),
            "导出时间应按 InvariantCulture 稳定输出");
        Assert(html.Contains("停用<small>1排2列") == false
            && html.Contains("3排") == false,
            "停用但有人或正常单元格不应错误显示为空停用");

        foreach (ClassroomDirection direction in Enum.GetValues(typeof(ClassroomDirection)))
        {
            room.Direction = direction;
            string built = SeatingPrintableHtml.Build(room, "方向测试", 2, 0, exportTime);
            Assert(built.Contains("座位表") && built.Contains("讲台"),
                "方向 " + direction + " 的座位表输出缺少讲台或标题");
        }

        string rawName = "高一<1>:班/测试?*";
        string safe = SeatingPrintableHtml.SanitizeFileName(rawName);
        Assert(safe != rawName && safe.Contains('_')
            && safe.IndexOfAny(Path.GetInvalidFileNameChars()) < 0,
            "导出文件名中的非法字符应被替换：" + safe);
        Assert(SeatingPrintableHtml.SanitizeFileName("   ") == "班级"
            && SeatingPrintableHtml.SanitizeFileName(null) == "班级",
            "空班级名应回退为“班级”");
        Assert(SeatingPrintableHtml.Html("a<b>&\"") == "a&lt;b&gt;&amp;&quot;",
            "HTML 辅助方法转义口径不正确");
    }

    private static void StatsOccupancyAndFormatConsistency()
    {
        // 空班级：已入座 0 / 学生 0，空座 = 可用容量。
        var emptyRoom = new Classroom(2, 3);
        SeatOccupancySummary empty = SeatOccupancySummary.From(emptyRoom, 0);
        Assert(empty.StudentCount == 0 && empty.ActiveSeats == 6 && empty.Seated == 0
            && empty.OccupiedActive == 0 && empty.InactiveOccupied == 0 && empty.Capacity == 6
            && empty.Empty == 6 && empty.Unseated == 0,
            "空班级占用统计错误：" + empty.Seated + "/" + empty.Capacity);
        DateTime exportTime = new(2026, 12, 19, 1, 2, 0);
        string emptyHtml = SeatingPrintableHtml.Build(emptyRoom, "空班", 0, 1, exportTime);
        Assert(emptyHtml.Contains("已入座 0/6 人") && emptyHtml.Contains("学生 0 人")
            && emptyHtml.Contains("规则 1 条"),
            "空班级可打印座位表页脚口径错误");

        // 部分入座 + 停用空座 + 停用占用：
        // 2 排 × 3 列，有效座位 4，停用占用 1，可用容量 5，已入座 3，空座 2，名单 4 人（未入座 1）。
        var room = new Classroom(2, 3);
        var a = Student("a", "甲"); a.Gender = Gender.Male; a.Height = 165; a.Vision = 5.0;
        var b = Student("b", "乙"); b.Gender = Gender.Female; b.Height = 175; b.Vision = 4.5;
        var c = Student("c", "丙"); c.Gender = Gender.Other;
        var d = Student("d", "丁");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].IsActive = false;
        room.Seats[0, 2].Student = c;
        room.Seats[1, 0].IsActive = false;
        room.Seats[1, 1].IsActive = true;
        room.Seats[1, 2].IsActive = true;
        SeatOccupancySummary occ = SeatOccupancySummary.From(room, 4);
        Assert(occ.StudentCount == 4 && occ.ActiveSeats == 4 && occ.Seated == 3
            && occ.OccupiedActive == 2 && occ.InactiveOccupied == 1 && occ.Capacity == 5
            && occ.Empty == 2 && occ.Unseated == 1,
            "部分入座/停用占用统计错误：" + occ.Seated + "/" + occ.Capacity + " 空 " + occ.Empty);
        Assert(occ.Capacity - occ.Seated == occ.Empty,
            "可用容量 - 已入座 应等于空座");
        int capacitySum = 0, seatedSum = 0;
        for (int r = 0; r < room.Rows; r++)
        {
            for (int col = 0; col < room.Columns; col++)
            {
                Seat seat = room.Seats[r, col];
                // 与统计页每排分布/可打印座位表一致：停用但仍有学生的座位计入容量。
                if (seat.IsActive || seat.Student != null) capacitySum++;
                if (seat.Student != null) seatedSum++;
            }
        }
        Assert(capacitySum == occ.Capacity && seatedSum == occ.Seated,
            "每排分布容量/已入座合计与顶部指标口径不一致：" + capacitySum + "/" + seatedSum);
        string partialHtml = SeatingPrintableHtml.Build(room, "边界班", 4, 2, exportTime);
        Assert(partialHtml.Contains("已入座 3/5 人") && partialHtml.Contains("学生 4 人")
            && partialHtml.Contains("丙（已停用）"),
            "部分入座/停用占用的可打印座位表口径错误");

        // 大班级边界：60×60 满座容量下只放 1 人。
        var big = new Classroom(60, 60);
        big.Seats[59, 59].Student = Student("z", "末");
        SeatOccupancySummary bigOcc = SeatOccupancySummary.From(big, 3600);
        Assert(bigOcc.ActiveSeats == 3600 && bigOcc.Seated == 1 && bigOcc.Capacity == 3600
            && bigOcc.Empty == 3599 && bigOcc.Unseated == 3599,
            "大班级占用统计错误：" + bigOcc.Seated + "/" + bigOcc.Capacity + " 空 " + bigOcc.Empty);

        Assert(StatsDisplayFormatter.ConstraintCount(0, 0) == "无"
            && StatsDisplayFormatter.ConstraintCount(2, 3) == "2 / 3",
            "约束计数“无”与数值格式口径不一致");
        Assert(StatsDisplayFormatter.Percent(0, 0) == "0%"
            && StatsDisplayFormatter.Percent(1, 3) == "33%"
            && StatsDisplayFormatter.Percent(2, 3) == "67%"
            && StatsDisplayFormatter.Percent(5, 8) == "63%"
            && StatsDisplayFormatter.Percent(1, 8) == "13%",
            "百分比舍入口径不一致：" + StatsDisplayFormatter.Percent(5, 8) + "/" + StatsDisplayFormatter.Percent(1, 8));
        Assert(StatsDisplayFormatter.AxisTick(3.0) == "3" && StatsDisplayFormatter.AxisTick(3.25) == "3.25"
            && StatsDisplayFormatter.MetricValue(double.NaN) == ""
            && StatsDisplayFormatter.MetricChange(-0.004) == "0.00"
            && StatsDisplayFormatter.MetricChange(0.126) == "+0.13",
            "指标数值/坐标刻度格式不一致");
        Assert(StatsDisplayFormatter.SnapshotShortName(
                new SeatingSnapshot { CreateTime = DateTime.MinValue }, 1) == "#2"
            && StatsDisplayFormatter.SnapshotShortName(
                new SeatingSnapshot { CreateTime = new DateTime(2026, 12, 19, 8, 5, 0) }, 0) == "12-19 08:05",
            "快照简称回退编号或时间格式不一致");

        // 无历史样本时当前排号也应保留 1 位小数，与有样本/提示/报告统一。
        var noSample = new StudentFairness { Name = "戊", Samples = 0, AvgRow = 2.5 };
        Assert(StatsDisplayFormatter.FairnessValue(noSample).Contains("当前第 2.5 排")
            && StatsDisplayFormatter.FairnessTooltip(noSample).Contains("当前第 2.5 排")
            && StatsDisplayFormatter.FairnessReportLine(noSample).Contains("当前第 2.5 排"),
            "无历史样本的当前排号格式应与平均值一致：" + StatsDisplayFormatter.FairnessValue(noSample));

        var randomResult = new SeatingResult { Seed = 0 };
        Assert(SeatingReportHtml.BuildPlainText(randomResult, null, null).Contains("随机种子：随机")
            && SeatingReportHtml.BuildHtml(randomResult, null, null).Contains("<b>随机</b>")
            && SeatingReportHtml.BuildPlainText(new SeatingResult { Seed = 12345 }, null, null).Contains("随机种子：12345"),
            "排座报告随机种子口径不一致");
    }

    private static void GlobalConsistencyBoundaryTexts()
    {
        // 无规则 / 规则全部停用：摘要、对比、报告与统计页统一显示“无”，不出现 0/0。
        var zero = new SeatingResult { Seed = 0 };
        string zeroSummary = zero.GetSummary();
        Assert(zeroSummary.Contains("硬约束：无") && zeroSummary.Contains("软约束：无")
            && !zeroSummary.Contains("0/0") && !zeroSummary.Contains("0 / 0"),
            "零约束结果摘要未统一显示“无”：" + zeroSummary);
        string zeroHtml = SeatingReportHtml.BuildHtml(zero, null, null);
        Assert(zeroHtml.Contains("当前没有配置硬约束")
            && zeroHtml.Contains("<div class=\"card\">硬约束<b>无</b></div>")
            && zeroHtml.Contains("<div class=\"card\">软约束<b>无</b></div>")
            && !zeroHtml.Contains("0 / 0"),
            "零约束 HTML 报告卡片应显示“无”且不出现 0 / 0");
        string zeroPlain = SeatingReportHtml.BuildPlainText(zero, null, null);
        Assert(zeroPlain.Contains("硬约束：无") && zeroPlain.Contains("软约束：无")
            && zeroPlain.Contains("随机种子：随机") && !zeroPlain.Contains("0/0"),
            "零约束文本报告口径不一致：" + zeroPlain);
        string zeroCompare = ResultComparisonFormatter.Describe(zero, new SeatingResult { Seed = 9 });
        Assert(zeroCompare.Contains("硬约束满足 无 → 无") && zeroCompare.Contains("软约束满足 无 → 无")
            && !zeroCompare.Contains("0/0") && !zeroCompare.Contains("规则数量不同"),
            "零约束对比文案应显示“无 → 无”且不提示规则数量不同：" + zeroCompare);

        // 非零约束：统一“s / t”格式；报告状态以实际硬约束总数为准，不依赖调用方额外设置 HasHardConstraints。
        var counted = new SeatingResult
        {
            IsSuccess = true,
            HardConstraintsSatisfied = 1,
            HardConstraintsTotal = 1,
            SoftConstraintsSatisfied = 2,
            SoftConstraintsTotal = 3
        };
        Assert(counted.GetSummary().Contains("硬约束：1 / 1") && counted.GetSummary().Contains("软约束：2 / 3"),
            "非零约束摘要格式不一致：" + counted.GetSummary());
        string countedHtml = SeatingReportHtml.BuildHtml(counted, null, null);
        Assert(countedHtml.Contains("全部硬约束已满足")
            && countedHtml.Contains("<div class=\"card\">硬约束<b>1 / 1</b></div>")
            && countedHtml.Contains("<div class=\"card\">软约束<b>2 / 3</b></div>"),
            "非零约束 HTML 报告状态或卡片格式不一致");
        string countedCompare = ResultComparisonFormatter.Describe(
            new SeatingResult { HardConstraintsSatisfied = 1, HardConstraintsTotal = 2, SoftConstraintsSatisfied = 1, SoftConstraintsTotal = 3 },
            new SeatingResult { HardConstraintsSatisfied = 2, HardConstraintsTotal = 2, SoftConstraintsSatisfied = 2, SoftConstraintsTotal = 3 });
        Assert(countedCompare.Contains("硬约束满足 1 / 2 → 2 / 2")
            && countedCompare.Contains("软约束满足 1 / 3 → 2 / 3"),
            "对比文案约束计数格式不一致：" + countedCompare);

        // 教室布局摘要：无停用占用保持原文案；存在停在用座位上的学生时补充停用占用与可用容量。
        var emptyRoom = new Classroom(2, 3);
        SeatOccupancySummary emptyOcc = SeatOccupancySummary.From(emptyRoom, 0);
        string emptyText = emptyOcc.FormatClassroomSummary(2, 3, "上方");
        Assert(emptyText == "共 2 排 × 3 列，有效座位 6/6，已入座 0 人，空余 6 座。\n讲台在上方。"
            && !emptyText.Contains("停用座位占用"),
            "无停用占用时教室摘要不应增加多余说明：" + emptyText);

        var room = new Classroom(2, 3) { Direction = ClassroomDirection.South };
        Student a = Student("a", "甲");
        Student b = Student("b", "乙");
        Student c = Student("c", "丙");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].Student = c;
        room.Seats[0, 2].IsActive = false;
        room.Seats[1, 0].IsActive = false;
        SeatOccupancySummary occ = SeatOccupancySummary.From(room, 3);
        string roomText = occ.FormatClassroomSummary(room.Rows, room.Columns, "下方");
        Assert(roomText.Contains("有效座位 4/6，已入座 3 人，空余 2 座。")
            && roomText.Contains("停用座位占用 1 人（已计入已入座与可用容量 5 座，不计入空余）。")
            && roomText.Contains("讲台在下方。")
            && occ.Capacity - occ.Seated == occ.Empty,
            "存在停用占用时教室摘要口径不一致：" + roomText);
    }

    private static void WorkflowEmptyStateAndGuidanceTexts()
    {
        // 座位图空状态：无学生优先于无可用座位；正常状态不显示任何空状态标题。
        Assert(WorkflowText.SeatingEmptyTitle(0, 0) == "还没有学生"
            && WorkflowText.SeatingEmptyHint(0, 0).Contains("学生管理")
            && WorkflowText.SeatingEmptyActionLabel(0, 0) == "去学生管理"
            && WorkflowText.SeatingEmptyActionTag(0, 0) == "students",
            "无学生时座位图空状态引导口径错误");
        Assert(WorkflowText.SeatingEmptyTitle(3, 0) == "教室里没有可用座位"
            && WorkflowText.SeatingEmptyHint(3, 0).Contains("教室布局")
            && WorkflowText.SeatingEmptyActionLabel(3, 0) == "去教室布局"
            && WorkflowText.SeatingEmptyActionTag(3, 0) == "classroom",
            "有学生但无可用座位时座位图空状态引导口径错误");
        Assert(WorkflowText.SeatingEmptyTitle(3, 4) == ""
            && WorkflowText.SeatingEmptyHint(3, 4) == ""
            && WorkflowText.SeatingEmptyActionLabel(3, 4) == ""
            && WorkflowText.SeatingEmptyActionTag(3, 4) == "",
            "学生与可用座位均存在时不应显示座位图空状态");
        Assert(WorkflowText.SeatingNoClassTitle == "还没有打开的班级"
            && WorkflowText.SeatingNoClassHint.Contains("新建")
            && WorkflowText.SeatingNoClassHint.Contains("打开"),
            "无班级时座位图空状态提示不完整");

        // 学生页空状态：无数据引导添加/导入，筛选无结果引导清除筛选。
        Assert(WorkflowText.StudentsEmptyTitle(false) == "还没有学生"
            && WorkflowText.StudentsEmptyHint(false).Contains("添加学生")
            && WorkflowText.StudentsEmptyHint(false).Contains("导入名单")
            && WorkflowText.StudentsEmptyTitle(true) == "没有符合条件的学生"
            && WorkflowText.StudentsEmptyHint(true).Contains("清除"),
            "学生页空状态文案口径错误");

        // 规则页空状态提示需与实际按钮/右键入口一致（规则架没有常驻按钮，需提示列表空白处右键）。
        Assert(WorkflowText.RulesEmptyHint(false).Contains("新增规则")
            && WorkflowText.RulesEmptyHint(false).Contains("新建规则组")
            && WorkflowText.RulesEmptyHint(false).Contains("右键")
            && !WorkflowText.RulesEmptyHint(false).Contains("新建规则组/规则架")
            && WorkflowText.RulesEmptyHint(true).Contains("筛选")
            && WorkflowText.RulesNoClassHint.Contains("班级"),
            "规则页空状态引导与实际入口不一致");

        // 班级库空状态：区分没有任何文件与筛选/搜索无匹配。
        Assert(WorkflowText.LibraryEmptyTitle(false) == "还没有班级文件"
            && WorkflowText.LibraryEmptyHint(false).Contains("新建或保存班级")
            && WorkflowText.LibraryEmptyHint(false).Contains("扫描目录")
            && WorkflowText.LibraryEmptyTitle(true) == "没有符合条件的班级文件"
            && WorkflowText.LibraryEmptyHint(true).Contains("筛选")
            && WorkflowText.LibraryEmptyHint(true).Contains("刷新"),
            "班级库空状态文案口径错误");

        // 排座完成说明：有未满足规则时不输出总结；无独立规则时不得误报“所有规则均已满足”。
        Assert(WorkflowText.ArrangeCompletionMessage(1, 0, 0) == "",
            "存在未满足规则时应由违规明细输出，不应输出完成总结");
        string noRules = WorkflowText.ArrangeCompletionMessage(0, 0, 0);
        Assert(noRules.Contains("当前没有独立生效的规则")
            && noRules.Contains("排座规则")
            && !noRules.Contains("所有规则均已满足"),
            "无独立规则排座完成时仍误报所有规则均已满足：" + noRules);
        Assert(WorkflowText.ArrangeCompletionMessage(0, 2, 0) == "所有规则均已满足。"
            && WorkflowText.ArrangeCompletionMessage(0, 0, 2) == "所有规则均已满足。",
            "存在已满足约束时完成说明口径错误");
    }

    private static void CrossSnapshotMetricsIgnoreInactiveSeats()
    {
        // 2 排 × 3 列：c 停在用座位 (1,2)，其余 a(0,0)、b(1,1) 有效。
        var snap = new SeatingSnapshot { Rows = 2, Columns = 3, InactiveSeats = [1 * 3 + 2] };
        snap.Assignments.Add(Pair("a", 0, 0));
        snap.Assignments.Add(Pair("b", 1, 1));
        snap.Assignments.Add(Pair("c", 1, 2));
        Assert(StatsSnapshotMetrics.Compute(snap, "a", null, SnapshotMetricKind.RowNo) == 1,
            "有效座位学生排号计算错误");
        Assert(double.IsNaN(StatsSnapshotMetrics.Compute(snap, "c", null, SnapshotMetricKind.RowNo))
            && double.IsNaN(StatsSnapshotMetrics.Compute(snap, "c", null, SnapshotMetricKind.ColumnNo)),
            "停在用座位上的学生不应产生排号/列号样本");
        double avgRow = StatsSnapshotMetrics.Compute(snap, null, null, SnapshotMetricKind.RowNo);
        double avgCol = StatsSnapshotMetrics.Compute(snap, null, null, SnapshotMetricKind.ColumnNo);
        Assert(Math.Abs(avgRow - 1.5) < 1e-9 && Math.Abs(avgCol - 1.5) < 1e-9,
            "全班平均排号/列号应跳过停用座位学生：期望 1.5，实际 " + avgRow + "/" + avgCol);
        Assert(StatsSnapshotMetrics.Compute(snap, "b", "a", SnapshotMetricKind.DistanceTo) == 2,
            "有效座位学生距离计算错误");
        Assert(double.IsNaN(StatsSnapshotMetrics.Compute(snap, "c", "a", SnapshotMetricKind.DistanceTo))
            && double.IsNaN(StatsSnapshotMetrics.Compute(snap, "b", "c", SnapshotMetricKind.DistanceTo)),
            "停用座位上的统计对象/参照同学不应产生距离样本");
        double avgDistance = StatsSnapshotMetrics.Compute(snap, null, "a", SnapshotMetricKind.DistanceTo);
        Assert(Math.Abs(avgDistance - 2) < 1e-9,
            "全班到参照同学的平均距离应跳过停用座位学生：期望 2，实际 " + avgDistance);
        Assert(double.IsNaN(StatsSnapshotMetrics.Compute(snap, null, "c", SnapshotMetricKind.DistanceTo)),
            "参照同学停在用座位时全班平均距离应无有效样本");
        Assert(double.IsNaN(StatsSnapshotMetrics.Compute(null, "a", null, SnapshotMetricKind.RowNo)),
            "空快照应返回无样本而不是抛异常");
        Assert(double.IsNaN(StatsSnapshotMetrics.Mean([])) && double.IsNaN(StatsSnapshotMetrics.Median([])),
            "空样本平均值/中位数应为无样本");
        Assert(StatsSnapshotMetrics.Median([3, 1, 2]) == 2 && StatsSnapshotMetrics.Median([4, 1, 3, 2]) == 2.5
            && Math.Abs(StatsSnapshotMetrics.Mean([1, 2, 4]) - 7.0 / 3) < 1e-9,
            "平均值/中位数计算错误");
    }

    private static void StatsFairnessOrderingAndBands()
    {
        Assert(FairnessAnalyzer.FrontRowCount(1) == 1 && FairnessAnalyzer.BackRowStart(1) == 1
            && FairnessAnalyzer.BackRowCount(1) == 0
            && FairnessAnalyzer.FrontRowCount(2) == 1 && FairnessAnalyzer.BackRowCount(2) == 1
            && FairnessAnalyzer.FrontRowCount(3) == 1 && FairnessAnalyzer.BackRowStart(3) == 2
            && FairnessAnalyzer.BackRowCount(3) == 1
            && FairnessAnalyzer.FrontRowCount(6) == 2 && FairnessAnalyzer.BackRowStart(6) == 4
            && FairnessAnalyzer.BackRowCount(6) == 2
            && FairnessAnalyzer.FrontRowCount(0) == 1 && FairnessAnalyzer.BackRowCount(0) == 0,
            "公平统计前后排分区口径错误");

        var list = new List<StudentFairness>
        {
            new() { StudentId = "n1", Name = "无样本甲", Samples = 0, AvgRow = 1 },
            new() { StudentId = "b", Name = "乙", Samples = 2, FrontCount = 2, BackCount = 0, AvgRow = 4 },
            new() { StudentId = "a", Name = "甲", Samples = 2, FrontCount = 2, BackCount = 0, AvgRow = 2 },
            new() { StudentId = "c", Name = "丙", Samples = 5, FrontCount = 4, BackCount = 1, AvgRow = 3.5 },
            new() { StudentId = "n2", Name = "无样本乙", Samples = 0, AvgRow = 2 }
        };
        FairnessAnalyzer.SortForDisplay(list);
        Assert(list[0].StudentId == "c" && list[1].StudentId == "a" && list[2].StudentId == "b"
            && list[3].StudentId == "n1" && list[4].StudentId == "n2",
            "公平展示排序应优先差距、平均排号、姓名且无样本列在末尾："
            + string.Join(",", list.ConvertAll(x => x.StudentId)));

        var f = new StudentFairness
        {
            Name = "丁", Samples = 2, FrontCount = 2, BackCount = 0, AvgRow = 2,
            DeskmateRepeatCount = 1, SeatRepeatCount = 2, ConsecutiveFront = 3
        };
        string value = StatsDisplayFormatter.FairnessValue(f);
        string tooltip = StatsDisplayFormatter.FairnessTooltip(f);
        string report = StatsDisplayFormatter.FairnessReportLine(f);
        Assert(value.Contains("同桌重复 1") && value.Contains("同座重复 2")
            && value.Contains("连续前排 3 轮（含当前）")
            && tooltip.Contains("同桌重复 1 次") && tooltip.Contains("同座重复 2 次")
            && tooltip.Contains("当前连续前排 3 轮（含当前）")
            && report.Contains("同桌重复 1 次") && report.Contains("同座重复 2 次")
            && report.Contains("当前连续前排 3 轮（含当前）")
            && !report.Contains("与同一人同桌"),
            "公平数值/悬停/复制文案应统一：" + value + " | " + tooltip + " | " + report);

        var noSample = new StudentFairness { Name = "戊", Samples = 0, AvgRow = 0 };
        Assert(StatsDisplayFormatter.FairnessValue(noSample) == "无历史样本"
            && StatsDisplayFormatter.FairnessTooltip(noSample) == "无历史样本",
            "无样本且未入座的占位文案应统一");
    }

    private static void SnapshotMetricFilterAndDiffSummary()
    {
        var inactiveOnly = new SeatingSnapshot { Rows = 1, Columns = 2, InactiveSeats = [1] };
        inactiveOnly.Assignments.Add(Pair("a", 0, 1));
        Assert(!StatsSnapshotMetrics.HasAnyActiveAssignment(inactiveOnly),
            "只有停在用座位记录的快照不应算有人入座");
        var empty = new SeatingSnapshot();
        Assert(!StatsSnapshotMetrics.HasAnyActiveAssignment(empty)
            && !StatsSnapshotMetrics.HasAnyActiveAssignment(null),
            "空快照不应算有人入座");
        var mixed = new SeatingSnapshot { Rows = 1, Columns = 2, InactiveSeats = [1] };
        mixed.Assignments.Add(Pair("a", 0, 1));
        mixed.Assignments.Add(Pair("b", 0, 0));
        Assert(StatsSnapshotMetrics.HasAnyActiveAssignment(mixed),
            "含有效入座记录的快照应纳入跨快照指标");

        // 2排3列：b 同排右移一列（平移）；c 从第2排前移到第1排；a/d 位置不变。
        var room = new Classroom(2, 3);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        var d = Student("d", "丁");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 2].Student = b;
        room.Seats[0, 1].Student = c;
        room.Seats[1, 0].Student = d;
        var prev = new SeatingSnapshot { Name = "上次", Rows = 2, Columns = 3 };
        prev.Assignments.Add(Pair("a", 0, 0));
        prev.Assignments.Add(Pair("b", 0, 1));
        prev.Assignments.Add(Pair("c", 1, 1));
        prev.Assignments.Add(Pair("d", 1, 0));
        SnapshotDiff diff = FairnessAnalyzer.Diff(room, [a, b, c, d], prev);
        Assert(diff.Moved == 2 && diff.Forward == 1 && diff.Backward == 0 && diff.Sideways == 1
            && diff.Common == 4 && diff.Unchanged == 2,
            "对比汇总应区分前移/后移/平移并统计共同人数：" + diff.Moved + "/" + diff.Forward
            + "/" + diff.Backward + "/" + diff.Sideways);
        Assert(diff.Moves.Count == 2 && diff.Moves[0].Name == "丙" && diff.Moves[1].Name == "乙",
            "对比变动列表应按排号变动幅度降序并稳定排序");
        Assert(StatsDisplayFormatter.MetricChange(-0.0001) == "0.00",
            "平均排号微小负变化不应显示 -0.00");
    }

    private static void StatsPageStateAndReportMetadata()
    {
        Assert(StatsDisplayFormatter.RulePriorityShort(RulePriority.Hard) == "硬性"
            && StatsDisplayFormatter.RulePriorityShort(RulePriority.High) == "高"
            && StatsDisplayFormatter.RulePriorityShort(RulePriority.Medium) == "中"
            && StatsDisplayFormatter.RulePriorityShort(RulePriority.Low) == "低",
            "规则优先级短标签应与规则页一致");
        Assert(StatsDisplayFormatter.RulePriorityName(RulePriority.Hard) == "硬性约束"
            && StatsDisplayFormatter.RulePriorityName(RulePriority.High) == "高优先级"
            && StatsDisplayFormatter.RulePriorityName(RulePriority.Medium) == "中优先级"
            && StatsDisplayFormatter.RulePriorityName(RulePriority.Low) == "低优先级",
            "规则优先级完整名称应区分四级");

        Assert(StatsDisplayFormatter.GenderEmptyMessage(0) == "暂无已入座学生"
            && StatsDisplayFormatter.GenderEmptyMessage(3) == "暂无已填写性别的学生（3 人未填写）",
            "性别空状态应区分无人入座与未填写性别");
        Assert(StatsDisplayFormatter.GenderScope(0, 0, 5) == "按已入座学生统计"
            && StatsDisplayFormatter.GenderScope(2, 0, 5) == "按已入座学生统计（未入座 2 人未计入）"
            && StatsDisplayFormatter.GenderScope(0, 2, 5) == "按已入座学生统计；性别比例按已填写性别的 5 人计算"
            && StatsDisplayFormatter.GenderScope(1, 2, 0) == "按已入座学生统计（未入座 1 人未计入）；未填写性别 2 人未计入比例",
            "性别比例脚注需明确未入座与未填写性别的分母口径");
        Assert(StatsDisplayFormatter.DistributionFooter(0, 0, "视力") == "按已入座学生统计"
            && StatsDisplayFormatter.DistributionFooter(2, 3, "视力") == "按已入座学生统计，未填写视力 3 人未计入，未入座 2 人未计入"
            && StatsDisplayFormatter.DistributionFooter(1, 0, "身高") == "按已入座学生统计，未入座 1 人未计入",
            "视力/身高脚注应统一注明未填写与未入座未计入");

        Assert(StatsDisplayFormatter.MetricRecentHeader(3, 3) == "最近取值（有效 3 份）："
            && StatsDisplayFormatter.MetricRecentHeader(15, 12) == "最近取值（有效 15 份，仅列出最近 12 份，另有 3 份更早记录未列出）："
            && StatsDisplayFormatter.MetricRecentHeader(0, 0) == "最近取值（有效 0 份）：",
            "跨快照最近取值表头不应在未截断时声称最多列出 12 份");

        var first = new Student("甲") { Id = "a" };
        var second = new Student("乙") { Id = "b" };
        string signature = StatsDisplayFormatter.StudentOptionSignature([first, second]);
        Assert(signature.Length > 0
            && signature == StatsDisplayFormatter.StudentOptionSignature(
                [new Student("甲") { Id = "a" }, new Student("乙") { Id = "b" }])
            && signature == StatsDisplayFormatter.StudentOptionSignature([first, null, second]),
            "相同学生 Id/姓名/顺序及空项跳过应生成相同下拉签名");
        Assert(StatsDisplayFormatter.StudentOptionSignature([first, new Student("乙改") { Id = "b" }]) != signature
            && StatsDisplayFormatter.StudentOptionSignature([second, first]) != signature
            && StatsDisplayFormatter.StudentOptionSignature([first]) != signature,
            "姓名、顺序或数量变化必须触发跨快照下拉项重建");
        Assert(StatsDisplayFormatter.StudentOptionSignature(null) == ""
            && StatsDisplayFormatter.StudentOptionSignature([]) == ""
            && StatsDisplayFormatter.StudentOptionSignature([new Student("甲") { Id = null }])
                != StatsDisplayFormatter.StudentOptionSignature([new Student("甲") { Id = "" }]),
            "空名单签名应相同且 null/空 Id 不应混淆");
    }

    private static void StatsRuleAnalysisReusesEvaluationCache()
    {
        var room = new Classroom(2, 3);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        a.Height = 150; a.Vision = 4.2;
        b.Height = 170; b.Vision = 4.8;
        c.Height = 190; c.Vision = 5.0;
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        room.Seats[0, 1].Student = c;
        var students = new List<Student> { a, b, c };
        var height = new SeatingRule(RuleType.HeightSort, "按身高")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        var vision = new SeatingRule(RuleType.VisionPriority, "按视力")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.High
        };
        var fixedRule = new SeatingRule(RuleType.FixedPosition, "甲固定到后排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 1,
            TargetColumn = 2
        };
        var rules = new List<SeatingRule> { height, vision, fixedRule };
        var engine = new RuleEngine(room, students, rules);
        engine.EvaluateAllRules(out _, out _, out _, out _, out _);
        foreach (SeatingRule rule in rules)
        {
            RuleAnalysis cached = engine.AnalyzeRuleUsingCache(rule);
            RuleAnalysis exact = engine.AnalyzeRule(rule);
            AssertRuleAnalysisEquivalent(cached, exact, "EvaluateAllRules 后复用缓存：" + rule.Name);
        }

        // 布局变化后重新全量评价，缓存分析仍必须与公开的精确分析完全一致。
        (room.Seats[0, 0].Student, room.Seats[1, 0].Student) = (b, a);
        engine.InvalidateCache();
        engine.EvaluateAllRules(out _, out _, out _, out _, out _);
        foreach (SeatingRule rule in rules)
        {
            RuleAnalysis cached = engine.AnalyzeRuleUsingCache(rule);
            RuleAnalysis exact = engine.AnalyzeRule(rule);
            AssertRuleAnalysisEquivalent(cached, exact, "布局变化后复用缓存：" + rule.Name);
        }
    }

    private static void SettingsResetDataCardPreservesUserPaths()
    {
        var settings = new AppSettings
        {
            AutoCreateFileOnNewClass = false,
            DataDirectory = @"D:\CustomData",
            RecentFiles = @"C:\a.seat|C:\b.seat",
            Favorites = @"C:\fav.seat",
            LibraryFolders = @"C:\library",
            AutoSaveEnabled = false,
            ThemeMode = "Dark"
        };
        SettingsCatalog.ResetDataCardSettings(settings);
        Assert(settings.AutoCreateFileOnNewClass && new AppSettings().AutoCreateFileOnNewClass,
            "恢复默认值应把数据卡“新建班级时自动创建班级文件”开关复位为默认开启");
        Assert(settings.DataDirectory == @"D:\CustomData"
            && settings.RecentFiles == @"C:\a.seat|C:\b.seat"
            && settings.Favorites == @"C:\fav.seat"
            && settings.LibraryFolders == @"C:\library"
            && !settings.AutoSaveEnabled && settings.ThemeMode == "Dark",
            "复位数据卡开关不得改动自动保存目录、用户路径或其它设置项");
        SettingsCatalog.ResetDataCardSettings(null);
    }

    private static void ReportExportPolicyMatchesStatsLabels()
    {
        Assert(ReportExportPolicy.DefaultFileName == "排座报告.html"
            && ReportExportPolicy.DialogTitle == "保存排座报告",
            "排座报告导出文件名与文件对话框标题应固定且区分于座位表网页导出");
        foreach (RulePriority priority in new[]
        {
            RulePriority.Hard, RulePriority.High, RulePriority.Medium, RulePriority.Low
        })
        {
            string label = ReportExportPolicy.PriorityLabel(priority);
            Assert(label == StatsDisplayFormatter.RulePriorityName(priority)
                && (label == "硬性约束" || label.Contains("优先级")),
                "排座报告优先级文案应与统计页中文口径一致：" + label);
        }

        string root = Path.Combine(Path.GetTempPath(), "ClassSeating.ReportDirTest");
        string currentFile = Path.Combine(root, "高一(1)班.seat");
        Assert(ReportExportPolicy.ResolveDirectory(currentFile, @"D:\Fallback") == root,
            "已保存班级的排座报告导出目录应沿用班级文件所在目录");
        string resolved = ReportExportPolicy.ResolveDirectory("", @"D:\Fallback");
        Assert(!string.IsNullOrWhiteSpace(resolved)
            && Path.GetFullPath(resolved) != Path.GetFullPath(AppContext.BaseDirectory),
            "未保存班级的排座报告导出目录不应落到程序发布目录");

        var result = new SeatingResult { ElapsedMilliseconds = 1500, Seed = 0 };
        string html = SeatingReportHtml.BuildHtml(result, null, null);
        Assert(html.Contains("<div class=\"card\">耗时<b>1.5s</b></div>")
            && !html.Contains("1500 ms"),
            "HTML 报告耗时应与统计页/结果对比共用 FormatElapsed 格式");
    }

    private static void StatsSeatBreakdownBoundariesReconcile()
    {
        // 1) 停用座位残留学生 + 停用空座 + 空座 + 未入座 + 名单多于可用容量 + 同名学生 + 字段部分未填写。
        var room = new Classroom(2, 3);
        var a = Student("a", "甲"); a.Gender = Gender.Male; a.Group = "A"; a.Height = 165; a.Vision = 5.0;
        var b = Student("b", "同名"); b.Gender = Gender.Female; b.Group = "A";
        var c = Student("c", "丙"); c.Gender = Gender.Other; c.Group = "A"; c.Height = 150; c.Vision = 4.2;
        var d = Student("d", "同名"); d.Gender = Gender.Unspecified; d.Group = "B"; d.Height = 185;
        var e = Student("e", "戊"); e.Gender = Gender.Male; e.Group = "B";
        var f = Student("f", "己"); f.Gender = Gender.Male; f.Group = "C";
        var g = Student("g", "庚"); g.Gender = Gender.Female; g.Group = "C";
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[0, 2].IsActive = false;
        room.Seats[0, 2].Student = c; // 停在用座位上的残留学生（不在当前名单中）
        room.Seats[1, 0].IsActive = false; // 停用空座
        room.Seats[1, 2].Student = d; // 有效空座位于 (1,1)
        var roster = new List<Student> { a, b, d, e, f, g };

        SeatOccupancySummary occ = SeatOccupancySummary.From(room, roster.Count);
        Assert(occ.StudentCount == 6 && occ.ActiveSeats == 4 && occ.Seated == 4
            && occ.OccupiedActive == 3 && occ.InactiveOccupied == 1 && occ.Capacity == 5
            && occ.Empty == 1 && occ.Unseated == 2 && occ.Capacity - occ.Seated == occ.Empty,
            "边界占用与预期不一致：" + occ.Seated + "/" + occ.Capacity + " 空 " + occ.Empty);

        StatsSeatBreakdown bd = StatsSeatBreakdown.Build(room, roster);
        Assert(bd.Rows == 2 && bd.Columns == 3
            && bd.Occupancy.StudentCount == occ.StudentCount && bd.Occupancy.ActiveSeats == occ.ActiveSeats
            && bd.Occupancy.Seated == occ.Seated && bd.Occupancy.OccupiedActive == occ.OccupiedActive
            && bd.Occupancy.InactiveOccupied == occ.InactiveOccupied && bd.Occupancy.Capacity == occ.Capacity
            && bd.Occupancy.Empty == occ.Empty && bd.Occupancy.Unseated == occ.Unseated,
            "单次扫描占用汇总与 SeatOccupancySummary 不一致");
        Assert(bd.RowSeated.Length == 2 && bd.RowCapacity.Length == 2
            && bd.RowSeated[0] == 3 && bd.RowCapacity[0] == 3
            && bd.RowSeated[1] == 1 && bd.RowCapacity[1] == 2
            && bd.RowSeated[0] + bd.RowSeated[1] == occ.Seated
            && bd.RowCapacity[0] + bd.RowCapacity[1] == occ.Capacity,
            "每排分布与顶部占用口径不一致：" + string.Join("/", bd.RowSeated) + " vs "
            + string.Join("/", bd.RowCapacity));
        Assert(bd.Male == 1 && bd.Female == 1 && bd.Other == 1 && bd.UnknownGender == 1
            && bd.EmptyActiveSeats == occ.Empty,
            "性别/空座计数与占用口径不一致");
        Assert(bd.VisionCounted == 2 && bd.VisionMissing == 2
            && bd.VisionBands[VisionHelper.Band(5.0)] == 1
            && bd.VisionBands[VisionHelper.Band(4.2)] == 1,
            "视力分布计数错误：已填 " + bd.VisionCounted + " 未填 " + bd.VisionMissing);
        Assert(bd.HeightCounted == 3 && bd.HeightMissing == 1
            && bd.HeightBuckets[0] == 0 && bd.HeightBuckets[1] == 1 && bd.HeightBuckets[2] == 1
            && bd.HeightBuckets[3] == 0 && bd.HeightBuckets[4] == 1,
            "身高分布分档错误");
        Assert(bd.ListedStudents == 6 && bd.GroupOrder.Count == 3
            && bd.GroupTotal["A"] == 3 && bd.GroupSeated["A"] == 3
            && bd.GroupTotal["B"] == 2 && bd.GroupSeated["B"] == 1
            && bd.GroupTotal["C"] == 2 && bd.GroupSeated["C"] == 0
            && bd.GroupSeated["A"] + bd.GroupSeated["B"] + bd.GroupSeated["C"] == occ.Seated,
            "小组分布总数/已入座与占用口径不一致");

        // 可打印座位表 / CSV 与统计占用、停用残余、空座口径一致；未命名班级标题统一回退。
        DateTime exportTime = new(2026, 12, 19, 4, 5, 0);
        string html = SeatingPrintableHtml.Build(room, "", roster.Count, 4, exportTime);
        Assert(html.Contains("<h1>未命名班级 · 座位表</h1>"),
            "可打印座位表未命名班级标题与统计/报告回退不一致");
        Assert(html.Contains("已入座 4/5 人") && html.Contains("学生 6 人")
            && html.Contains("丙（已停用）") && html.Contains("停用<small>2排1列")
            && html.Contains("空<small>2排2列"),
            "可打印座位表边界占用/停用/空座显示不一致");
        string csv = SeatingCsvExporter.BuildCsv(room);
        string[] csvLines = csv.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert(csvLines.Length == 6, "CSV 应导出行数=表头+4个有效/占用座位+1个有效空座，实际 " + csvLines.Length);
        string[] emptySeatCells = csvLines[4].TrimEnd('\r').Split(',');
        Assert(csv.Contains("1,1,甲") && csv.Contains("1,3,丙") && csv.Contains("座位已停用")
            && emptySeatCells.Length == 11 && emptySeatCells[0] == "2" && emptySeatCells[1] == "2"
            && emptySeatCells[10] == "空座" && !csv.Contains("\n2,1,"),
            "CSV 停用残余/停用空座/有效空座口径不一致");

        // 2) 性别/视力/身高全部未填写：已入座但无有效字段。
        var missingRoom = new Classroom(1, 2);
        var x = Student("x", "缺一");
        var y = Student("y", "缺二");
        missingRoom.Seats[0, 0].Student = x;
        missingRoom.Seats[0, 1].Student = y;
        var missingRoster = new List<Student> { x, y };
        StatsSeatBreakdown missingBd = StatsSeatBreakdown.Build(missingRoom, missingRoster);
        Assert(missingBd.Occupancy.Seated == 2 && missingBd.Occupancy.Empty == 0
            && missingBd.Male + missingBd.Female + missingBd.Other == 0 && missingBd.UnknownGender == 2
            && missingBd.VisionCounted == 0 && missingBd.VisionMissing == 2
            && missingBd.HeightCounted == 0 && missingBd.HeightMissing == 2
            && missingBd.GroupOrder.Count == 1 && missingBd.GroupTotal[StatsSeatBreakdown.UngroupedName] == 2
            && missingBd.GroupSeated[StatsSeatBreakdown.UngroupedName] == 2,
            "全字段未填写班级的分布计数错误");
        Assert(StatsDisplayFormatter.GenderEmptyMessage(missingBd.UnknownGender)
                == "暂无已填写性别的学生（2 人未填写）"
            && StatsDisplayFormatter.GenderScope(0, missingBd.UnknownGender, 0)
                .Contains("未填写性别 2 人未计入比例")
            && StatsDisplayFormatter.DistributionFooter(0, missingBd.VisionMissing, "视力")
                == "按已入座学生统计，未填写视力 2 人未计入",
            "全未填写空态脚注与计数不一致");

        // 3) 空班级：无学生时容量/空座/分组/分布均为零或有效座位。
        var emptyRoom = new Classroom(2, 3);
        StatsSeatBreakdown emptyBd = StatsSeatBreakdown.Build(emptyRoom, []);
        Assert(emptyBd.Occupancy.StudentCount == 0 && emptyBd.Occupancy.Seated == 0
            && emptyBd.Occupancy.Capacity == 6 && emptyBd.Occupancy.Empty == 6
            && emptyBd.EmptyActiveSeats == 6 && emptyBd.ListedStudents == 0
            && emptyBd.GroupOrder.Count == 0 && emptyBd.UnknownGender == 0
            && emptyBd.VisionCounted == 0 && emptyBd.VisionMissing == 0
            && emptyBd.HeightCounted == 0 && emptyBd.HeightMissing == 0,
            "空班级分布汇总错误");
        string emptyHtml = SeatingPrintableHtml.Build(emptyRoom, null, 0, 0, exportTime);
        Assert(emptyHtml.Contains("<h1>未命名班级 · 座位表</h1>")
            && emptyHtml.Contains("已入座 0/6 人") && emptyHtml.Contains("学生 0 人"),
            "空班级可打印座位表标题/页脚口径错误");

        // 4) 大班级（60+）：8×8 共 64 格、61 名学生入座、1 个停用空座、2 个有效空座。
        var bigRoom = new Classroom(8, 8);
        var bigRoster = new List<Student>();
        for (int i = 0; i < 61; i++)
        {
            Student s = Student("s" + i, "学生" + i);
            s.Group = "G";
            s.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            s.Height = 150 + (i % 5) * 10;
            s.Vision = 4.5 + (i % 5) * 0.1;
            bigRoster.Add(s);
            bigRoom.Seats[i / 8, i % 8].Student = s;
        }
        bigRoom.Seats[7, 7].IsActive = false; // 剩余空位 (7,5)(7,6) 有效空座，(7,7) 停用空座
        StatsSeatBreakdown bigBd = StatsSeatBreakdown.Build(bigRoom, bigRoster);
        int rowSeatTotal = 0, rowCapTotal = 0;
        for (int r = 0; r < bigBd.Rows; r++)
        {
            rowSeatTotal += bigBd.RowSeated[r];
            rowCapTotal += bigBd.RowCapacity[r];
        }
        Assert(bigBd.Rows == 8 && bigBd.Columns == 8 && bigBd.ListedStudents == 61
            && bigBd.GroupTotal.Count == 1 && bigBd.GroupTotal["G"] == 61 && bigBd.GroupSeated["G"] == 61
            && bigBd.Occupancy.StudentCount == 61 && bigBd.Occupancy.ActiveSeats == 63
            && bigBd.Occupancy.Seated == 61 && bigBd.Occupancy.Capacity == 63
            && bigBd.Occupancy.Empty == 2 && bigBd.Occupancy.Unseated == 0
            && rowSeatTotal == 61 && rowCapTotal == 63
            && bigBd.RowSeated[7] == 5 && bigBd.RowCapacity[7] == 7
            && bigBd.VisionCounted == 61 && bigBd.VisionMissing == 0
            && bigBd.HeightCounted == 61 && bigBd.HeightMissing == 0,
            "60+ 大班级单次扫描分布汇总错误");

        // 5) 报告 HTML/纯文本导出与对话框共用文案：结果消息、历史快照使用状态、字段缺失说明。
        var cls = new ClassGroup { Name = "", Classroom = room };
        foreach (Student s in roster) cls.Students.Add(s);
        var result = new SeatingResult
        {
            Message = "学生数量(6)>可用座位(4) <提示>",
            UsedHistory = true,
            HasHistorySnapshots = true,
            HardConstraintsSatisfied = 0,
            HardConstraintsTotal = 0,
            SoftConstraintsSatisfied = 0,
            SoftConstraintsTotal = 0,
            SkipStats = new Dictionary<string, int> { ["身高"] = 1 }
        };
        Assert(SeatingReportHtml.HistoryUsageText(true, true) == "已参考历史快照"
            && SeatingReportHtml.HistoryUsageText(false, false) == "未使用（无可用历史快照）"
            && SeatingReportHtml.HistoryUsageText(true, false) == "未使用（没有启用历史对比类规则）",
            "历史快照使用状态文案口径不一致");
        string reportHtml = SeatingReportHtml.BuildHtml(result, cls, null);
        string reportPlain = SeatingReportHtml.BuildPlainText(result, cls, null);
        string encodedMessage = "学生数量(6)&gt;可用座位(4) &lt;提示&gt;";
        Assert(reportHtml.Contains(encodedMessage)
            && reportHtml.Contains("历史对比：" + SeatingReportHtml.HistoryUsageText(true, true))
            && reportHtml.Contains(SeatingReportHtml.SkipStatsHint)
            && reportHtml.Contains("身高：跳过 1 名学生"),
            "HTML 报告应包含结果消息、历史使用状态与统一的字段缺失说明");
        Assert(reportPlain.Contains(result.Message)
            && reportPlain.Contains("历史对比：" + SeatingReportHtml.HistoryUsageText(true, true))
            && reportPlain.Contains(SeatingReportHtml.SkipStatsHint),
            "纯文本报告与 HTML/对话框的字段缺失或历史口径不一致");
        Assert(reportHtml.Contains("<h1>排座报告 · 未命名班级</h1>"),
            "空班级名称报告应回退为“未命名班级”");
    }

    private static void FairnessBatchMatchesReference()
    {
        var room = new Classroom(4, 6)
        {
            HasDeskmates = true,
            StudentsPerDesk = 3,
            DeskmateGroups = [[0, 1], [2, 3, 4], [5]]
        };
        var a = Student("a", "甲"); var b = Student("b", "乙");
        var c = Student("c", "丙"); var d = Student("d", "丁");
        var e = Student("e", "戊"); var f = Student("f", "己");
        room.Seats[0, 0].Student = a;
        room.Seats[0, 1].Student = b;
        room.Seats[1, 2].Student = c;
        room.Seats[3, 5].Student = d;
        room.Seats[2, 2].Student = a; // 重复入座：当前座位映射取行优先第一处
        room.Seats[3, 0].IsActive = false;
        room.Seats[3, 0].Student = f; // 停在用座位上的当前学生：不参与当前同桌/连续统计
        var roster = new List<Student> { a, b, c, d, e, f, null };

        List<List<int>> Groups3() => [new List<int> { 0, 1 }, new List<int> { 2, 3, 4 }, new List<int> { 5 }];

        SeatingSnapshot MakeSnapshot(string name, int rows, int cols, bool hasDeskmates,
            List<List<int>> groups, int day, params StudentSeatPair[] pairs)
        {
            SeatingSnapshot snap = new()
            {
                Name = name,
                Rows = rows,
                Columns = cols,
                HasDeskmates = hasDeskmates,
                DeskmateGroups = groups,
                CreateTime = new DateTime(2026, 12, day)
            };
            foreach (StudentSeatPair pair in pairs)
                if (pair != null) snap.Assignments.Add(pair);
            return snap;
        }

        SeatingSnapshot snap0 = MakeSnapshot("同布局", 4, 6, true, Groups3(), 10,
            Pair("a", 0, 5), Pair("b", 0, 4), Pair("c", 1, 2), Pair("d", 3, 0), Pair("e", 2, 1),
            Pair("a", 3, 3));
        snap0.InactiveSeats = [3 * 6 + 1];
        snap0.Assignments.Add(Pair("b", 3, 1)); // 第一条 b 有效；追加一条停在用座位记录
        SeatingSnapshot snap1 = MakeSnapshot("旧记录回退", 0, 0, false, null, 9,
            Pair("a", 2, 1), Pair("b", 2, 2), Pair("c", 2, 3), Pair("d", 0, 0), Pair("e", 0, 1));
        SeatingSnapshot snap2 = MakeSnapshot("无同桌布局", 4, 6, false, null, 8,
            Pair("a", 3, 1), Pair("b", 0, 2), Pair("c", 0, 1), Pair("d", 1, 5), Pair("f", 2, 0));
        SeatingSnapshot snap3 = MakeSnapshot("不同行列", 3, 5, true, [[0, 1], [2, 3], [4]], 7,
            Pair("a", 0, 1), Pair("b", 0, 2), Pair("c", 2, 4), Pair("d", 1, 0), Pair("e", 1, 1));
        snap3.InactiveSeats = [1 * 5 + 1];
        SeatingSnapshot snap4 = MakeSnapshot("空快照", 4, 6, true, null, 6);
        SeatingSnapshot snap5 = MakeSnapshot("首条停用", 4, 6, true, Groups3(), 5,
            Pair("a", 1, 2), Pair("c", 1, 3), Pair("d", 1, 4));
        snap5.InactiveSeats = [1 * 6 + 2];
        snap5.Assignments.Add(Pair("a", 0, 0));
        var history = new List<SeatingSnapshot> { snap0, null, snap1, snap2, snap3, snap4, snap5 };

        // 参考实现：逐项复刻优化前的逐学生/逐快照统计、GetSnapshotDeskmates 集合构造与 Streak 两次遍历。
        Dictionary<string, Seat> currentSeats = new(StringComparer.Ordinal);
        for (int r = 0; r < room.Rows; r++)
            for (int col = 0; col < room.Columns; col++)
            {
                Seat seat = room.Seats[r, col];
                if (seat == null || !seat.IsActive || seat.Student == null) continue;
                if (!currentSeats.ContainsKey(seat.Student.Id)) currentSeats[seat.Student.Id] = seat;
            }
        List<StudentFairness> expected = [];
        var snapshots = history.Where(x => x != null).ToList();
        foreach (Student student in roster)
        {
            if (student == null) continue;
            StudentFairness fairness = new() { StudentId = student.Id, Name = student.Name };
            Seat current = currentSeats.TryGetValue(student.Id, out Seat found) ? found : null;
            HashSet<string> currentMates = current != null ? RefCurrentDeskmates(room, current) : null;
            int rowSum = 0;
            foreach (SeatingSnapshot snap in snapshots)
            {
                StudentSeatPair pair = snap.GetStudentSeat(student.Id);
                if (pair == null) continue;
                if (snap.IsSeatInactive(pair.Row, pair.Column, room.Columns)) continue;
                fairness.Samples++;
                rowSum += pair.Row + 1;
                int rows = snap.Rows > 0 ? snap.Rows : room.Rows;
                int snapFront = FairnessAnalyzer.FrontRowCount(rows);
                int snapBackStart = FairnessAnalyzer.BackRowStart(rows);
                if (pair.Row < snapFront) fairness.FrontCount++;
                if (pair.Row >= snapBackStart) fairness.BackCount++;
                if (current != null && current.Row == pair.Row && current.Column == pair.Column)
                    fairness.SeatRepeatCount++;
                if (currentMates != null && currentMates.Count > 0
                    && RefSameDeskmate(room, snap, student.Id, currentMates))
                    fairness.DeskmateRepeatCount++;
            }
            fairness.AvgRow = fairness.Samples > 0 ? (double)rowSum / fairness.Samples
                : (current != null ? current.Row + 1 : 0);
            if (current != null)
            {
                fairness.ConsecutiveFront = RefStreak(snapshots, room, student.Id, current.Row, true);
                fairness.ConsecutiveBack = RefStreak(snapshots, room, student.Id, current.Row, false);
            }
            expected.Add(fairness);
        }

        List<StudentFairness> actual = FairnessAnalyzer.Analyze(room, roster, history);
        Assert(actual.Count == expected.Count, "公平统计输出人数应与名单一致");
        for (int i = 0; i < actual.Count; i++)
        {
            StudentFairness x = actual[i];
            StudentFairness y = expected[i];
            Assert(x.StudentId == y.StudentId && x.Name == y.Name
                && x.Samples == y.Samples && x.FrontCount == y.FrontCount && x.BackCount == y.BackCount
                && BitConverter.DoubleToInt64Bits(x.AvgRow) == BitConverter.DoubleToInt64Bits(y.AvgRow)
                && x.SeatRepeatCount == y.SeatRepeatCount
                && x.DeskmateRepeatCount == y.DeskmateRepeatCount
                && x.ConsecutiveFront == y.ConsecutiveFront && x.ConsecutiveBack == y.ConsecutiveBack,
                "公平统计批量结果与参考口径不一致：" + x.StudentId);
        }
        FairnessAnalyzer.SortForDisplay(actual);
        FairnessAnalyzer.SortForDisplay(expected);
        Assert(string.Join(",", actual.Select(x => x.StudentId))
            == string.Join(",", expected.Select(x => x.StudentId)),
            "公平统计排序结果应与参考口径一致");
    }

    private static HashSet<string> RefCurrentDeskmates(Classroom room, Seat seat)
    {
        HashSet<string> ids = [];
        if (room == null || seat == null || !seat.IsActive) return ids;
        List<int> group = room.GetDeskmateGroup(seat.Column);
        if (group.Count < 2) return ids;
        foreach (int col in group)
        {
            if (col == seat.Column || col < 0 || col >= room.Columns) continue;
            if (seat.Row < 0 || seat.Row >= room.Rows) continue;
            Seat mate = room.Seats[seat.Row, col];
            if (mate != null && mate.IsActive && mate.Student != null) ids.Add(mate.Student.Id);
        }
        return ids;
    }

    private static HashSet<string> RefSnapshotDeskmates(Classroom room, SeatingSnapshot snap, StudentSeatPair pair)
    {
        HashSet<string> ids = [];
        if (room == null || snap == null || pair == null) return ids;
        bool hasRecordedLayout = snap.Rows > 0 && snap.Columns > 0;
        if (hasRecordedLayout && !snap.HasDeskmates) return ids;
        if (!hasRecordedLayout && !room.HasDeskmates) return ids;
        if (snap.IsSeatInactive(pair.Row, pair.Column, room.Columns)) return ids;
        List<List<int>> groups = snap.DeskmateGroups ?? room.DeskmateGroups;
        List<int> group = [];
        if (groups != null)
        {
            foreach (List<int> candidate in groups)
                if (candidate != null && candidate.Contains(pair.Column)) { group = candidate; break; }
        }
        if (group.Count < 2) return ids;
        int columns = snap.Columns > 0 ? snap.Columns : room.Columns;
        foreach (int col in group)
        {
            if (col == pair.Column || col < 0 || col >= columns) continue;
            if (snap.IsSeatInactive(pair.Row, col, room.Columns)) continue;
            StudentSeatPair mate = snap.FindStudentSeatAt(pair.Row, col);
            if (mate != null && !string.IsNullOrEmpty(mate.StudentId)) ids.Add(mate.StudentId);
        }
        return ids;
    }

    private static bool RefSameDeskmate(Classroom room, SeatingSnapshot snap, string studentId,
        HashSet<string> currentMates)
    {
        if (room == null || snap == null || currentMates == null || currentMates.Count == 0) return false;
        StudentSeatPair before = snap.GetStudentSeat(studentId);
        if (before == null) return false;
        HashSet<string> prevMates = RefSnapshotDeskmates(room, snap, before);
        if (prevMates.Count == 0) return false;
        foreach (string mateId in currentMates)
            if (prevMates.Contains(mateId)) return true;
        return false;
    }

    private static int RefStreak(List<SeatingSnapshot> snapshots, Classroom room,
        string studentId, int currentRow, bool front)
    {
        int frontRows = FairnessAnalyzer.FrontRowCount(room.Rows);
        int backStart = FairnessAnalyzer.BackRowStart(room.Rows);
        bool inBand = front ? currentRow < frontRows : currentRow >= backStart;
        if (!inBand) return 0;
        int streak = 1;
        foreach (SeatingSnapshot snap in snapshots)
        {
            StudentSeatPair pair = snap.GetStudentSeat(studentId);
            if (pair == null) break;
            if (snap.IsSeatInactive(pair.Row, pair.Column, room.Columns)) break;
            int rows = snap.Rows > 0 ? snap.Rows : room.Rows;
            int snapFront = FairnessAnalyzer.FrontRowCount(rows);
            int snapBackStart = FairnessAnalyzer.BackRowStart(rows);
            bool sameBand = front ? pair.Row < snapFront : pair.Row >= snapBackStart;
            if (!sameBand) break;
            streak++;
        }
        return streak;
    }

    private static void CrossSnapshotBatchMatchesReference()
    {
        var a = Student("a", "甲"); var b = Student("b", "乙");
        var c = Student("c", "丙"); var d = Student("d", "丁");
        var students = new List<Student> { a, b, c, d, null };
        var s0 = new SeatingSnapshot { Rows = 2, Columns = 3, InactiveSeats = [2] };
        s0.Assignments.Add(Pair("a", 0, 0));
        s0.Assignments.Add(Pair("b", 0, 1));
        s0.Assignments.Add(Pair("c", 0, 2));
        s0.Assignments.Add(Pair("d", 1, 1));
        var s1 = new SeatingSnapshot { Rows = 2, Columns = 3 };
        s1.Assignments.Add(Pair("a", 0, 1));
        s1.Assignments.Add(Pair("b", 0, 2));
        s1.Assignments.Add(Pair("b", 1, 0));
        s1.Assignments.Add(Pair("d", 1, 2));
        var s2 = new SeatingSnapshot { Rows = 2, Columns = 3, InactiveSeats = [0] };
        s2.Assignments.Add(Pair("c", 0, 0));
        var s3 = new SeatingSnapshot { Rows = 2, Columns = 3 };
        s3.Assignments.Add(Pair("a", 1, 0));
        s3.Assignments.Add(Pair("b", 1, 1));
        s3.Assignments.Add(Pair("c", 1, 2));
        s3.Assignments.Add(Pair("d", 0, 0));
        var s4 = new SeatingSnapshot { Rows = 2, Columns = 3 };
        var snapshots = new List<SeatingSnapshot> { s0, s1, null, s2, s3, s4 };

        SnapshotMetricKind[] kinds =
        [
            SnapshotMetricKind.RowNo, SnapshotMetricKind.ColumnNo,
            SnapshotMetricKind.DistanceTo, SnapshotMetricKind.RowGapTo, SnapshotMetricKind.ColumnGapTo
        ];
        string[] subjects = ["", "a", "b", "c", "d", "missing"];
        string[] anchors = ["a", "b", "d", "", "missing"];
        foreach (SnapshotMetricKind metric in kinds)
        {
            bool metricNeedsAnchor = metric != SnapshotMetricKind.RowNo && metric != SnapshotMetricKind.ColumnNo;
            foreach (string anchorId in anchors)
            {
                foreach (string subjectId in subjects)
                {
                    double[] series = StatsSnapshotMetrics.ComputeSeries(snapshots, subjectId, anchorId, metric);
                    Assert(series.Length == snapshots.Count, "批量序列长度应与快照数一致");
                    for (int i = 0; i < snapshots.Count; i++)
                    {
                        double expectedValue = StatsSnapshotMetrics.Compute(
                            snapshots[i], subjectId, anchorId, metric);
                        bool same = double.IsNaN(expectedValue)
                            ? double.IsNaN(series[i])
                            : BitConverter.DoubleToInt64Bits(expectedValue)
                                == BitConverter.DoubleToInt64Bits(series[i]);
                        Assert(same, "跨快照批量序列与逐份 Compute 不一致：" + metric + "/"
                            + subjectId + "/" + anchorId + "/" + i);
                    }
                }
            }

            foreach (string anchorId in anchors)
            {
                foreach (bool needsAnchor in new[] { false, metricNeedsAnchor })
                {
                    List<StatsSnapshotMetrics.StudentMetricSummary> actual =
                        StatsSnapshotMetrics.BuildStudentSummaries(snapshots, students, anchorId, metric, needsAnchor);
                    List<StatsSnapshotMetrics.StudentMetricSummary> expected = [];
                    foreach (Student s in students)
                    {
                        if (s == null) continue;
                        if (needsAnchor && s.Id == anchorId) continue;
                        List<double> values = [];
                        foreach (SeatingSnapshot snap in snapshots)
                        {
                            double value = StatsSnapshotMetrics.Compute(snap, s.Id, anchorId, metric);
                            if (!double.IsNaN(value)) values.Add(value);
                        }
                        if (values.Count == 0) continue;
                        double min = values[0], max = values[0];
                        foreach (double v in values)
                        {
                            if (v < min) min = v;
                            if (v > max) max = v;
                        }
                        double change = values.Count >= 2 ? values[values.Count - 1] - values[0] : 0;
                        expected.Add(new StatsSnapshotMetrics.StudentMetricSummary
                        {
                            Student = s,
                            Samples = values.Count,
                            Mean = StatsSnapshotMetrics.Mean(values),
                            Median = StatsSnapshotMetrics.Median(values),
                            Min = min,
                            Max = max,
                            Change = change
                        });
                    }
                    Assert(actual.Count == expected.Count,
                        "跨快照批量汇总人数不一致：" + metric + "/" + anchorId + "/" + needsAnchor);
                    for (int i = 0; i < actual.Count; i++)
                    {
                        Assert(ReferenceEquals(actual[i].Student, expected[i].Student)
                            && actual[i].Samples == expected[i].Samples
                            && BitConverter.DoubleToInt64Bits(actual[i].Mean) == BitConverter.DoubleToInt64Bits(expected[i].Mean)
                            && BitConverter.DoubleToInt64Bits(actual[i].Median) == BitConverter.DoubleToInt64Bits(expected[i].Median)
                            && BitConverter.DoubleToInt64Bits(actual[i].Min) == BitConverter.DoubleToInt64Bits(expected[i].Min)
                            && BitConverter.DoubleToInt64Bits(actual[i].Max) == BitConverter.DoubleToInt64Bits(expected[i].Max)
                            && BitConverter.DoubleToInt64Bits(actual[i].Change) == BitConverter.DoubleToInt64Bits(expected[i].Change),
                            "跨快照批量汇总数值与逐学生参考口径不一致：" + metric + "/" + anchorId + "/" + needsAnchor
                            + "/" + i);
                    }
                }
            }
        }
        Assert(StatsSnapshotMetrics.ComputeSeries(null, "a", "a", SnapshotMetricKind.RowNo).Length == 0
            && StatsSnapshotMetrics.BuildStudentSummaries(null, students, "a", SnapshotMetricKind.RowNo, false).Count == 0
            && StatsSnapshotMetrics.BuildStudentSummaries(snapshots, null, "a", SnapshotMetricKind.RowNo, false).Count == 0,
            "跨快照批量接口应对空快照/空名单返回空结果");
    }

    private static void SnapshotListSignatureTracksVisibleItems()
    {
        var s1 = new SeatingSnapshot
        {
            Id = "id1", Name = "快照一", Type = SnapshotType.Manual,
            CreateTime = new DateTime(2026, 12, 1, 8, 0, 0), Description = "说明",
            HardSatisfied = 2, HardTotal = 3, SoftSatisfied = 1, SoftTotal = 2, TotalScore = 12
        };
        s1.Assignments.Add(Pair("a", 0, 0));
        var s2 = new SeatingSnapshot
        {
            Id = "id2", Name = "快照二", Type = SnapshotType.Auto,
            CreateTime = new DateTime(2026, 12, 2, 9, 0, 0), Description = "说明二",
            HardSatisfied = 3, HardTotal = 3, SoftSatisfied = 2, SoftTotal = 2, TotalScore = 0
        };
        s2.Assignments.Add(Pair("b", 0, 1));
        var s3 = new SeatingSnapshot
        {
            Id = "id3", Name = "隐藏后仍不影响", Type = SnapshotType.Generated,
            CreateTime = new DateTime(2026, 12, 3, 10, 0, 0)
        };
        var snapshots = new List<SeatingSnapshot> { s1, s2, s3 };
        List<int> display = [0, 1];
        string baseline = SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true);
        Assert(baseline == SeatingSnapshotQuery.ListSignature(snapshots, [0, 1], 0, true)
            && baseline != SeatingSnapshotQuery.ListSignature(snapshots, [1, 0], 0, true)
            && baseline != SeatingSnapshotQuery.ListSignature(snapshots, display, 1, true)
            && baseline != SeatingSnapshotQuery.ListSignature(snapshots, display, 0, false),
            "快照列表签名应区分显示顺序、当前快照与可编辑状态");
        // 未显示的条目变化不应触发可见列表重建。
        s3.Name = "隐藏条目改名";
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) == baseline,
            "未显示快照的内容变化不应改变可见列表签名");
        s1.Name = "快照一改";
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) != baseline,
            "快照名称变化应改变列表签名");
        s1.Name = "快照一";
        s1.Description = "说明改";
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) != baseline,
            "快照说明变化应改变列表签名");
        s1.Description = "说明";
        s1.TotalScore = 13;
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) != baseline,
            "快照罚分变化应改变列表签名");
        s1.TotalScore = 12;
        s1.CreateTime = s1.CreateTime.AddMinutes(1);
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) != baseline,
            "快照时间变化应改变列表签名");
        s1.CreateTime = new DateTime(2026, 12, 1, 8, 0, 0);
        s1.Assignments.Add(Pair("c", 0, 2));
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) != baseline,
            "快照人数变化应改变列表签名");
        s1.Assignments.RemoveAt(1);
        s1.Type = SnapshotType.Generated;
        Assert(SeatingSnapshotQuery.ListSignature(snapshots, display, 0, true) != baseline,
            "快照类型变化应改变列表签名");
        Assert(SeatingSnapshotQuery.ListSignature(null, null, 0, true) == "1|0|"
            && SeatingSnapshotQuery.ListSignature(snapshots, [99], 0, true).Contains("invalid"),
            "空输入/越界显示索引的签名应稳定且可区分");
    }

    private static void RuleEvaluationDetailOptimizationParity()
    {
        string ReferenceNormalize(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            char[] chars = text.ToCharArray();
            for (int i = 0; i < chars.Length; i++)
            {
                char ch = chars[i];
                if (ch >= '\uFF01' && ch <= '\uFF5E') ch = (char)(ch - 0xFEE0);
                else if (ch == '\u3000') ch = ' ';
                if (ch == '\u2010' || ch == '\u2011' || ch == '\u2012' || ch == '\u2013'
                    || ch == '\u2014' || ch == '\u2015' || ch == '\u2212' || ch == '\uFE63'
                    || ch == '\u301C' || ch == '\uFF0D')
                    ch = '-';
                chars[i] = ch;
            }
            return new string(chars).Trim();
        }
        string[] syntaxInputs =
        [
            null, "", "   ", "第1组", " 第1组 ", "\u3000第１组\u3000", "Grade　>=　８０",
            "150～185", "a—b", "a~b", "ＡＢＣ", "x\u3000y", "\t女\n", "  a~b  "
        ];
        foreach (string input in syntaxInputs)
        {
            string expected = ReferenceNormalize(input);
            Assert(RuleInput.NormalizeSyntax(input) == expected,
                "NormalizeSyntax 快速路径与逐字符参考不一致：" + (input ?? "<null>"));
            Assert(RuleInput.NormalizeRangeSyntax(input) == expected.Replace('~', '-'),
                "NormalizeRangeSyntax 快速路径与逐字符参考不一致：" + (input ?? "<null>"));
        }

        var selectorStudent = Student("sel", "甲");
        selectorStudent.Gender = Gender.Female;
        selectorStudent.Group = "第1组";
        selectorStudent.IsLeader = true;
        selectorStudent.Height = 165;
        selectorStudent.Grade = 88;
        selectorStudent.Vision = 4.5;
        var selectorRule = new SeatingRule(RuleType.MustInSeatRange, "选择器缓存")
        {
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "第1组"
        };
        Assert(selectorRule.IsStudentMatch(selectorStudent), "分组选择器缓存首判不一致");
        selectorRule.StudentSelectorValue = "第2组";
        Assert(!selectorRule.IsStudentMatch(selectorStudent), "分组选择器值修改后未失效");
        selectorRule.StudentSelector = StudentSelectorType.ByGradeRange;
        selectorRule.StudentSelectorValue = "80-90";
        Assert(selectorRule.IsStudentMatch(selectorStudent), "成绩范围选择器缓存首判不一致");
        selectorRule.StudentSelectorValue = "90-100";
        Assert(!selectorRule.IsStudentMatch(selectorStudent), "成绩范围选择器值修改后未失效");
        selectorRule.StudentSelector = StudentSelectorType.ByHeightRange;
        selectorRule.StudentSelectorValue = "150～170";
        Assert(selectorRule.IsStudentMatch(selectorStudent), "全角身高范围选择器缓存不一致");
        selectorStudent.Height = 180;
        Assert(!selectorRule.IsStudentMatch(selectorStudent), "学生身高变化后选择器结果不一致");
        selectorRule.StudentSelector = StudentSelectorType.ByVisionRange;
        selectorRule.StudentSelectorValue = "4.0-4.7";
        Assert(selectorRule.IsStudentMatch(selectorStudent), "视力范围选择器缓存不一致");
        selectorStudent.Vision = 5.0;
        Assert(!selectorRule.IsStudentMatch(selectorStudent), "学生视力变化后选择器结果不一致");
        selectorRule.StudentSelector = StudentSelectorType.ByGender;
        selectorRule.StudentSelectorValue = "女生";
        Assert(selectorRule.IsStudentMatch(selectorStudent), "性别选择器缓存不一致");
        selectorStudent.Gender = Gender.Male;
        Assert(!selectorRule.IsStudentMatch(selectorStudent), "学生性别变化后选择器结果不一致");
        selectorRule.StudentSelector = StudentSelectorType.ByLeader;
        selectorRule.StudentSelectorValue = "True";
        Assert(selectorRule.IsStudentMatch(selectorStudent), "班干部布尔选择器缓存不一致");
        selectorRule.StudentSelectorValue = "否";
        Assert(!selectorRule.IsStudentMatch(selectorStudent), "班干部选择器值修改后未失效");

        var room = new Classroom(2, 20);
        var students = new List<Student>();
        for (int i = 0; i < 20; i++)
        {
            Student s = Student("v" + i, "学生" + i);
            room.Seats[1, i].Student = s;
            students.Add(s);
        }
        for (int i = 0; i < 20; i++)
        {
            Student s = Student("w" + i, "后排" + i);
            room.Seats[0, i].Student = s;
            students.Add(s);
        }
        students.Add(students[0]);
        var rangeRule = new SeatingRule(RuleType.MustInSeatRange, "前排范围")
        {
            Id = "range-detail",
            StudentSelector = StudentSelectorType.All,
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        rangeRule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
        const string expectedRangeDetail =
            "要求坐在指定座位范围，21 人在范围外（学生0 在第2排第1列、学生1 在第2排第2列、学生2 在第2排第3列 等）";

        var plain = new RuleEngine(room, students, [rangeRule]);
        RuleAnalysis plainAnalysis = plain.AnalyzeRule(rangeRule);
        Assert(plainAnalysis.Seats.Count == 20,
            "重复匹配学生不应产生重复违规座位，实际 " + plainAnalysis.Seats.Count);
        for (int i = 0; i < 20; i++)
        {
            SeatRef seat = plainAnalysis.Seats[i];
            Assert(seat.Row == 1 && seat.Column == i && seat.StudentId == "v" + i,
                "违规座位顺序应与首次标记顺序一致，索引 " + i);
        }
        Assert(plainAnalysis.Explanation == expectedRangeDetail,
            "范围规则明细文案或示例截断不一致：" + plainAnalysis.Explanation);

        var cached = new RuleEngine(room, students, [rangeRule]);
        cached.BeginSolveSelectionCache();
        RuleAnalysis cachedAnalysis;
        try
        {
            _ = cached.EvaluateAllRules(out _, out _, out _, out _, out _);
            cachedAnalysis = cached.AnalyzeRuleUsingCache(rangeRule);
        }
        finally
        {
            cached.EndSolveSelectionCache();
        }
        Assert(cachedAnalysis.Seats.Count == plainAnalysis.Seats.Count
            && cachedAnalysis.Explanation == plainAnalysis.Explanation
            && cachedAnalysis.IssueCount == plainAnalysis.IssueCount,
            "求解缓存路径的规则明细应与普通路径完全一致");
        for (int i = 0; i < plainAnalysis.Seats.Count; i++)
        {
            Assert(cachedAnalysis.Seats[i].Row == plainAnalysis.Seats[i].Row
                && cachedAnalysis.Seats[i].Column == plainAnalysis.Seats[i].Column
                && cachedAnalysis.Seats[i].StudentId == plainAnalysis.Seats[i].StudentId,
                "求解缓存路径的违规座位顺序应与普通路径一致");
        }

        List<RuleViolation> detailed = plain.CollectViolationsDetailed();
        Assert(detailed.Count == 1
            && detailed[0].Seats.Count == 20
            && detailed[0].Reason == expectedRangeDetail + "（涉及 20 个座位）",
            "违规报告明细与规则分析明细口径不一致");

        var idRoom = new Classroom(2, 5);
        var idStudents = new List<Student>();
        for (int i = 0; i < 10; i++)
        {
            Student s = Student("s" + i, "生" + i);
            idRoom.Seats[i / 5, i % 5].Student = s;
            idStudents.Add(s);
        }
        var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定位置补全顺序")
        {
            Id = "fixed-detail",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["s7", "s2", "s7", "", "missing", "s0", "s9", "s1", "s3", "s8", "s4", "s5"],
            TargetRow = 1,
            TargetColumn = 4,
            Priority = RulePriority.Hard
        };
        RuleAnalysis fixedAnalysis = new RuleEngine(idRoom, idStudents, [fixedRule]).AnalyzeRule(fixedRule);
        string[] expectedIds = [null, "s7", "s2", "s0", "s1", "s3", "s8", "s4", "s5"];
        Assert(fixedAnalysis.Seats.Count == expectedIds.Length,
            "显式名单座位顺序/缺失重复过滤不一致，实际 " + fixedAnalysis.Seats.Count);
        for (int i = 0; i < expectedIds.Length; i++)
            Assert(fixedAnalysis.Seats[i].StudentId == expectedIds[i],
                "固定座位明细座位顺序不一致，索引 " + i + " 实际 " + fixedAnalysis.Seats[i].StudentId);
    }

    private static void StatsRuleOrderAndReportExportConsistency()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        a.Height = 150; a.Vision = 4.2;
        b.Height = 190; b.Vision = 5.0;
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        var students = new List<Student> { a, b };

        var disabled = new SeatingRule(RuleType.HeightSort, "停用规则")
        {
            Id = "disabled", IsEnabled = false, StudentSelector = StudentSelectorType.All
        };
        var invalid = new SeatingRule(RuleType.MustInSeatRange, "悬空规则")
        {
            Id = "invalid", StudentSelector = StudentSelectorType.Individual, StudentIds = ["ghost"],
            SeatRange = SeatRangeType.FrontRows, SeatRangeValue = "1", Priority = RulePriority.Hard
        };
        var note = new SeatingRule(RuleType.Custom, "备注")
        {
            Id = "note", StudentSelector = StudentSelectorType.ByCustom, StudentSelectorValue = "",
            Priority = RulePriority.Low
        };
        var height = new SeatingRule(RuleType.HeightSort, "按身高")
        {
            Id = "height", StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
        };
        var strict = new SeatingRule(RuleType.MustInSeatRange, "甲前排")
        {
            Id = "strict", StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
            SeatRange = SeatRangeType.FrontRows, SeatRangeValue = "1", Priority = RulePriority.Hard
        };
        var rules = new List<SeatingRule> { disabled, invalid, note, height, strict };
        var engine = new RuleEngine(room, students, rules);
        engine.EvaluateAllRules(out _, out _, out _, out _, out _);

        List<StatsRuleDisplayEntry> entries = StatsRuleDisplay.Build(engine, rules);
        Assert(entries.Count == 4, "独立规则分类应排除停用规则并保留其余 4 条，实际 " + entries.Count);
        Assert(entries[0].Rule.Id == "invalid" && entries[0].InvalidReason != null
            && !entries[0].Scored && entries[0].Analysis == null,
            "无效规则应保持原顺序且标记无效原因");
        Assert(entries[1].Rule.Id == "note" && entries[1].InvalidReason == null
            && !entries[1].Scored && entries[1].Analysis == null,
            "不参与评分的自定义备注应保持原顺序且不分析");
        Assert(entries[2].Rule.Id == "height" && entries[2].Scored && entries[2].Analysis != null
            && entries[2].Analysis.IsGraded && entries[2].Analysis.RuleId == "height",
            "参与评分的宽泛规则应保留原顺序并带分析");
        Assert(entries[3].Rule.Id == "strict" && entries[3].Scored && entries[3].Analysis != null
            && !entries[3].Analysis.IsGraded && entries[3].Analysis.IsSatisfied,
            "参与评分的严格规则应保留原顺序并带分析");
        AssertRuleAnalysisEquivalent(entries[2].Analysis, engine.AnalyzeRule(height),
            "统计页规则分类缓存分析与精确分析");
        AssertRuleAnalysisEquivalent(entries[3].Analysis, engine.AnalyzeRule(strict),
            "统计页严格规则缓存分析与精确分析");
        Assert(entries[2].Analysis.Description == height.GetFriendlyDescription(students)
            && entries[3].Analysis.Description == strict.GetFriendlyDescription(students),
            "统计页/结果详情规则描述应与规则友好描述一致");

        var disabledOnly = new RuleEngine(room, students, [disabled]);
        Assert(StatsRuleDisplay.Build(disabledOnly, [disabled]).Count == 0
            && StatsRuleDisplay.Build(null, rules).Count == 0
            && StatsRuleDisplay.Build(engine, null).Count == 0,
            "无独立生效规则或空参数时规则分类应为空");
    }

    private static void StatsHistoryAndCrossSnapshotBoundaries()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        var c = Student("c", "丙");
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;
        var students = new List<Student> { a, b, c };

        var snapNew = new SeatingSnapshot
        {
            Name = "新", CreateTime = new DateTime(2026, 12, 18, 9, 0, 0), Rows = 2, Columns = 2
        };
        snapNew.Assignments.Add(Pair("b", 1, 1)); // a 未入座

        var snapMid = new SeatingSnapshot
        {
            Name = "中", CreateTime = new DateTime(2026, 12, 18, 8, 0, 0), Rows = 2, Columns = 2
        };
        snapMid.Assignments.Add(Pair("a", 1, 0)); // b 未入座

        var snapOld = new SeatingSnapshot
        {
            Name = "旧", CreateTime = new DateTime(2026, 12, 18, 7, 0, 0), Rows = 2, Columns = 2,
            InactiveSeats = [2] // (1,0) 停用
        };
        snapOld.Assignments.Add(Pair("a", 0, 1));
        snapOld.Assignments.Add(Pair("b", 1, 1));
        snapOld.Assignments.Add(Pair("c", 1, 0)); // 停在用座位，统计时应按未入座跳过
        var snapshots = new List<SeatingSnapshot> { snapNew, snapMid, snapOld };

        // 无当前快照（CurrentSnapshotIndex = -1）但存在历史快照：全部作为历史，不被误排除。
        List<SeatingSnapshot> history = SeatingSnapshotQuery.BuildHistoryForCurrentState(snapshots, -1, room);
        Assert(history.Count == 3 && ReferenceEquals(history[0], snapNew)
            && ReferenceEquals(history[2], snapOld),
            "无当前快照时历史快照应全部保留并保持新→旧顺序");

        // 历史快照跳过未入座/停在用座位记录：samples 只计有效入座次数。
        List<StudentFairness> fairness = FairnessAnalyzer.Analyze(room, students, history);
        StudentFairness fa = fairness.Single(f => f.StudentId == "a");
        StudentFairness fb = fairness.Single(f => f.StudentId == "b");
        StudentFairness fc = fairness.Single(f => f.StudentId == "c");
        Assert(fa.Samples == 2 && Math.Abs(fa.AvgRow - 1.5) < 1e-9
            && fa.FrontCount == 1 && fa.BackCount == 1 && fa.ConsecutiveFront == 1,
            "甲公平统计应跳过未入座快照并汇总有效排号：" + fa.Samples + "/" + fa.AvgRow);
        Assert(fb.Samples == 2 && Math.Abs(fb.AvgRow - 2.0) < 1e-9
            && fb.FrontCount == 0 && fb.BackCount == 2 && fb.ConsecutiveBack == 2,
            "乙公平统计应跳过中间未入座快照：" + fb.Samples + "/" + fb.AvgRow);
        Assert(fc.Samples == 0 && fc.AvgRow == 0,
            "只停在用座位上的历史记录不应计入公平统计样本");

        // 与上一份历史快照对比：新增未入座过的新学生、同排平移、停用座位记录忽略。
        SnapshotDiff diff = FairnessAnalyzer.Diff(room, students, history[0]);
        Assert(diff.CurrentSeated == 2 && diff.Added == 1 && diff.Unchanged == 0 && diff.Moved == 1
            && diff.Forward == 0 && diff.Backward == 0 && diff.Sideways == 1
            && diff.Common == 1 && diff.Removed == 0
            && Math.Abs(diff.AvgRowDelta) < 1e-9,
            "与上一快照对比的未入座/平移/平均排号统计错误：" + diff.Added + "/" + diff.Moved
            + "/" + diff.Common + "/" + diff.AvgRowDelta);

        // 跨快照指标：缺一份快照产生 NaN、单点有效与多点有效（最早/最新均取有效样本）。
        Assert(StatsSnapshotMetrics.Compute(snapOld, "a", null, SnapshotMetricKind.RowNo) == 1
            && StatsSnapshotMetrics.Compute(snapMid, "a", null, SnapshotMetricKind.RowNo) == 2
            && double.IsNaN(StatsSnapshotMetrics.Compute(snapNew, "a", null, SnapshotMetricKind.RowNo)),
            "甲的跨快照排号样本应跳过未入座快照");
        List<double> aValues = [];
        for (int i = snapshots.Count - 1; i >= 0; i--) // 按新→旧保存的逆序（旧→新）取值
        {
            double v = StatsSnapshotMetrics.Compute(snapshots[i], "a", null, SnapshotMetricKind.RowNo);
            if (!double.IsNaN(v)) aValues.Add(v);
        }
        Assert(aValues.Count == 2 && aValues[0] == 1 && aValues[1] == 2
            && StatsSnapshotMetrics.Mean(aValues) == 1.5 && StatsSnapshotMetrics.Median(aValues) == 1.5
            && aValues[aValues.Count - 1] - aValues[0] == 1,
            "多点有效跨快照序列的平均/中位数/变化错误");
        double bMid = StatsSnapshotMetrics.Compute(snapMid, "b", null, SnapshotMetricKind.RowNo);
        Assert(double.IsNaN(bMid)
            && StatsSnapshotMetrics.Compute(snapNew, "b", null, SnapshotMetricKind.RowNo) == 2,
            "乙在缺失快照中应为无样本，其余快照有值");
        Assert(StatsSnapshotMetrics.Mean([2]) == 2 && StatsSnapshotMetrics.Median([2]) == 2,
            "单点有效样本平均值/中位数应为该值");
        Assert(double.IsNaN(StatsSnapshotMetrics.Compute(snapOld, "c", null, SnapshotMetricKind.RowNo))
            && !StatsSnapshotMetrics.HasAnyActiveAssignment(new SeatingSnapshot { Rows = 1, Columns = 1, InactiveSeats = [0], Assignments = [Pair("x", 0, 0)] }),
            "停在用座位记录不应产生指标样本或算作有效快照");

        // 空班级但保留历史快照：当前统计为空、对比把历史有效记录全部计为移除。
        var emptyRoom = new Classroom(2, 2);
        StatsSeatBreakdown emptyBd = StatsSeatBreakdown.Build(emptyRoom, []);
        Assert(emptyBd.Occupancy.StudentCount == 0 && emptyBd.Occupancy.Seated == 0
            && emptyBd.Occupancy.Empty == 4 && emptyBd.GroupOrder.Count == 0,
            "空班级单次扫描汇总错误");
        List<StudentFairness> emptyFairness = FairnessAnalyzer.Analyze(emptyRoom, [], history);
        Assert(emptyFairness.Count == 0, "空班级公平统计不应凭空产生学生行");
        SnapshotDiff emptyDiff = FairnessAnalyzer.Diff(emptyRoom, [], snapOld);
        Assert(emptyDiff.CurrentSeated == 0 && emptyDiff.Removed == 2 && emptyDiff.Added == 0
            && emptyDiff.Common == 0 && emptyDiff.Moves.Count == 0,
            "空班级对比历史快照应仅把历史有效入座（跳过停用座位）计为移除");
    }

    private static void AssertRuleAnalysisEquivalent(RuleAnalysis left, RuleAnalysis right, string context)
    {
        Assert(left != null && right != null, context + " 分析结果为空");
        Assert(left.RuleId == right.RuleId && left.RuleName == right.RuleName
            && left.Description == right.Description && left.Priority == right.Priority
            && left.IsHard == right.IsHard && left.IsScored == right.IsScored
            && left.IsSatisfied == right.IsSatisfied && left.IsGraded == right.IsGraded
            && Math.Abs(left.Deviation - right.Deviation) < 1e-12
            && left.EvaluatedCount == right.EvaluatedCount && left.IssueCount == right.IssueCount
            && left.MetricLabel == right.MetricLabel && left.Explanation == right.Explanation,
            context + " 缓存分析与精确分析字段不一致：cached=" + left.SatisfactionPercentage
            + " exact=" + right.SatisfactionPercentage);
        Assert(left.Seats != null && right.Seats != null && left.Seats.Count == right.Seats.Count,
            context + " 涉及座位数量不一致");
        for (int i = 0; i < left.Seats.Count; i++)
        {
            Assert(left.Seats[i].Row == right.Seats[i].Row
                && left.Seats[i].Column == right.Seats[i].Column
                && left.Seats[i].StudentId == right.Seats[i].StudentId,
                context + " 涉及座位顺序或坐标不一致 index=" + i);
        }
    }

    private static void RulePresetApplicatorClonesAndDedupes()
    {
        RulePreset preset = RulePresets.All()[0];
        Assert(preset != null && preset.Rules.Count > 0, "应存在内置预设");
        int originalCount = preset.Rules.Count;
        List<SeatingRule> first = RulePresetApplicator.Instantiate(preset.Rules, [], false, out int skipped);
        Assert(first.Count == originalCount && skipped == 0, "首次应用应完整添加预设规则");
        Assert(first.TrueForAll(r => preset.Rules.TrueForAll(src => !ReferenceEquals(r, src))),
            "应用预设必须深拷贝，不能共享预设对象");
        Assert(first.TrueForAll(r => preset.Rules.TrueForAll(src => r.Id != src.Id)),
            "预设副本应生成新 Id，避免重复应用产生重复 Id");
        Assert(first.Select(r => r.Id).Distinct().Count() == first.Count, "同批副本 Id 应唯一");

        // 追加相同预设应全部识别为重复并跳过，不增加数量。
        List<SeatingRule> second = RulePresetApplicator.Instantiate(preset.Rules, first, false, out int skipped2);
        Assert(second.Count == 0 && skipped2 == originalCount,
            "重复追加相同预设应跳过全部重复规则，实际新增 " + second.Count + " 跳过 " + skipped2);

        // 修改副本不得影响预设源对象。
        string originalName = preset.Rules[0].Name;
        // 修改副本名称、目录外参数与优先级后，条件本身未变，追加时仍应识别为重复。
        first[0].Name = "已修改副本";
        first[0].SetParam("OnlyForTest", "1");
        first[0].Priority = RulePriority.Low;
        Assert(preset.Rules[0].Name == originalName && !preset.Rules[0].HasParam("OnlyForTest"),
            "修改副本不应污染预设源规则");
        List<SeatingRule> semanticDuplicates = RulePresetApplicator.Instantiate(preset.Rules, first, false,
            out int skippedSemantic);
        Assert(semanticDuplicates.Count == 0 && skippedSemantic == originalCount,
            "条件相同但名称/无关参数/优先级不同的规则未识别为重复：新增 "
            + semanticDuplicates.Count + " 跳过 " + skippedSemantic);

        List<SeatingRule> nullPreset = RulePresetApplicator.Instantiate(null, first, false, out int skippedNull);
        List<SeatingRule> emptyPreset = RulePresetApplicator.Instantiate([], first, false, out int skippedEmpty);
        Assert(nullPreset.Count == 0 && skippedNull == 0 && emptyPreset.Count == 0 && skippedEmpty == 0,
            "空预设应安全返回空列表且不产生重复/错误计数");

        // 清空后替换：应重新生成独立副本。
        List<SeatingRule> replaced = RulePresetApplicator.Instantiate(preset.Rules, first, true, out int skipped3);
        Assert(replaced.Count == originalCount && skipped3 == 0, "替换模式应完整生成预设规则");
        Assert(replaced.TrueForAll(r => first.TrueForAll(old => old.Id != r.Id)),
            "替换生成的副本 Id 不应与旧规则冲突");

        // 预设内部自带重复项也只保留一条。
        List<SeatingRule> duplicateInput = [preset.Rules[0], RuleTree.CloneRule(preset.Rules[0])];
        List<SeatingRule> deduped = RulePresetApplicator.Instantiate(duplicateInput, [], false, out int skipped4);
        Assert(deduped.Count == 1 && skipped4 == 1, "预设内部重复规则应去重");

        // 追加判重与编辑器/预检/诊断口径一致：停用、仅子规则或被规则组引用的等价规则不算生效规则，
        // 不应阻止预设补入一条启用且独立生效的等价规则。
        List<SeatingRule> inactiveExisting = [];
        for (int i = 0; i < preset.Rules.Count; i++)
        {
            SeatingRule copy = RuleTree.CloneRule(preset.Rules[i]);
            copy.Id = "inactive-" + i;
            inactiveExisting.Add(copy);
        }
        inactiveExisting[0].IsEnabled = false;
        inactiveExisting[1].Usage = RuleUsage.SubRuleOnly;
        inactiveExisting[2].Usage = RuleUsage.SubRuleOnly;
        inactiveExisting[3].Usage = RuleUsage.SubRuleOnly;
        var inactiveParent = new SeatingRule(RuleType.CompositeAnd, "引用第 3 条规则的停用组")
        {
            Id = "inactive-group",
            IsComposite = true,
            IsEnabled = false,
            ChildRuleIds = [inactiveExisting[2].Id]
        };
        inactiveExisting.Add(inactiveParent);
        List<SeatingRule> rescued = RulePresetApplicator.Instantiate(
            preset.Rules, inactiveExisting, false, out int skippedRescued);
        Assert(rescued.Count == originalCount && skippedRescued == 0,
            "已停用/仅子规则/被组引用的等价规则不应阻止预设追加：新增 "
            + rescued.Count + " 跳过 " + skippedRescued);
        Assert(rescued.TrueForAll(r => r.IsEnabled && r.Usage == RuleUsage.Standalone),
            "补入的预设规则应为启用且独立生效");
        Assert(inactiveExisting[0].IsEnabled == false
            && inactiveExisting[1].Usage == RuleUsage.SubRuleOnly
            && inactiveExisting[2].Usage == RuleUsage.SubRuleOnly
            && inactiveExisting[3].Usage == RuleUsage.SubRuleOnly
            && inactiveParent.ChildRuleIds.Contains(inactiveExisting[2].Id),
            "追加预设不应改动现有停用/子规则状态");

        // 若已有启用且独立生效的等价顶层规则，则按原口径跳过该条并只补入其余规则。
        SeatingRule activeExisting = RuleTree.CloneRule(preset.Rules[0]);
        activeExisting.Id = "active-existing";
        activeExisting.IsEnabled = true;
        activeExisting.Usage = RuleUsage.Standalone;
        inactiveExisting.Add(activeExisting);
        List<SeatingRule> partial = RulePresetApplicator.Instantiate(
            preset.Rules, inactiveExisting, false, out int skippedPartial);
        Assert(partial.Count == originalCount - 1 && skippedPartial == 1,
            "启用且独立生效的等价顶层规则应只跳过一条：新增 "
            + partial.Count + " 跳过 " + skippedPartial);
    }

    private static void PresetSubPresetCatalogConsistency()
    {
        List<RulePreset> presets = RulePresets.All();
        Assert(presets.Count >= 5, "内置规则预设不完整");
        HashSet<string> globalSignatures = new(StringComparer.Ordinal);
        foreach (RulePreset preset in presets)
        {
            Assert(!string.IsNullOrWhiteSpace(preset.Name) && !string.IsNullOrWhiteSpace(preset.Description),
                "预设缺少名称或说明");
            Assert(preset.Rules != null && preset.Rules.Count > 0, "预设缺少规则：" + preset.Name);
            HashSet<string> localSignatures = new(StringComparer.Ordinal);
            foreach (SeatingRule rule in preset.Rules)
            {
                Assert(rule != null && rule.IsEnabled,
                    "预设规则应默认启用：" + preset.Name + " / " + rule?.Name);
                Assert(!rule.TypeUnknown && !rule.HasInvalidStudentReferences
                    && !rule.HasInvalidCompositeReferences,
                    "预设规则不应带未知类型或失效引用标记：" + preset.Name + " / " + rule.Name);
                Assert(!RuleCatalog.IsNegativeOnlyType(rule.RuleType),
                    "预设应以正向动作 + 方向存储：" + preset.Name + " / " + rule.Name);
                RuleTypeInfo info = RuleCatalog.Get(rule.RuleType);
                Assert(info != null, "预设引用了目录外类型：" + preset.Name + " / " + rule.RuleType);
                Assert(RuleInput.ValidateParams(rule, out string paramProblem),
                    "预设规则参数未通过目录校验：" + preset.Name + " / " + rule.Name + " " + paramProblem);
                Assert(RuleInput.ValidateSelector(rule, 20, null, out RuleInputIssue selectorIssue),
                    "预设规则作用对象取值未通过校验：" + preset.Name + " / " + rule.Name
                    + " " + selectorIssue.Message);
                if (RuleCatalog.UsesSeatRange(rule.RuleType) || info.Subject == RuleSubjectKind.SeatRange)
                {
                    Assert(RuleInput.ValidateSeatRange(rule.SeatRange, rule.SeatRangeValue, 20, 20,
                            out string rangeProblem),
                        "预设规则默认座位范围无效：" + preset.Name + " / " + rule.Name + " " + rangeProblem);
                }
                RuleTypeInfo effective = RuleCatalog.Get(rule.GetEffectiveType());
                if (effective != null)
                {
                    foreach (RuleParamSpec spec in effective.Params)
                        Assert(rule.HasParam(spec.Key),
                            "预设规则缺少目录参数 " + spec.Key + "：" + preset.Name + " / " + rule.Name);
                }
                string signature = rule.GetSemanticSignature();
                Assert(localSignatures.Add(signature),
                    "同一预设内出现等价/重复规则：" + preset.Name + " / " + rule.Name);
                Assert(globalSignatures.Add(signature),
                    "不同预设间出现等价规则：" + preset.Name + " / " + rule.Name);
            }
        }

        RulePreset vision = presets.Find(p => p.Name == "视力保护");
        SeatingRule visionFront = vision?.Rules.Find(r => r.RuleType == RuleType.MustInSeatRange);
        Assert(visionFront != null && visionFront.Polarity == RulePolarity.Positive
            && visionFront.StudentSelector == StudentSelectorType.ByVisionRange
            && visionFront.StudentSelectorValue == "3.0-4.7"
            && visionFront.SeatRange == SeatRangeType.FrontRows && visionFront.SeatRangeValue == "2",
            "视力保护预设的方向、选择器或默认座位范围与目录口径不一致");
        RulePreset discipline = presets.Find(p => p.Name == "纪律优先");
        SeatingRule consecutive = discipline?.Rules.Find(r => r.RuleType == RuleType.NotConsecutiveInSeatRange);
        Assert(consecutive != null && consecutive.Polarity == RulePolarity.Positive
            && consecutive.SeatRange == SeatRangeType.BackRows && consecutive.SeatRangeValue == "1"
            && consecutive.GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2,
            "纪律优先预设的约束方向/座位范围/连续次数与目录口径不一致");

        HashSet<RuleType> selectableTypes = new(RuleCatalog.ByCategory(null).Select(info => info.Type));
        HashSet<string> subIds = new(StringComparer.Ordinal);
        foreach (RuleSubPreset preset in RuleSubPresetCatalog.All)
        {
            Assert(subIds.Add(preset.Id), "规则子预设 Id 重复：" + preset.Id);
            Assert(selectableTypes.Contains(preset.ParentType),
                "子预设应挂在可选通用动作下：" + preset.Id);
            Assert(!RuleTree.IsCompositeType(preset.ParentType),
                "子预设不应挂在规则组下：" + preset.Id);
            Assert(!RuleCatalog.IsNegativeOnlyType(preset.TargetType),
                "子预设目标不能是隐藏的反向别名：" + preset.Id);
            if (RuleCatalog.IsLegacySpecialType(preset.TargetType))
            {
                Assert(preset.ParentType == RuleType.NotConsecutiveInSeatRange
                    && (preset.TargetType == RuleType.SameEdgeAsPrev
                        || preset.TargetType == RuleType.SameCornerAsPrev),
                    "历史边角子预设挂载位置异常：" + preset.Id);
            }
            else
            {
                Assert(selectableTypes.Contains(preset.TargetType),
                    "子预设目标动作不在可选动作列表中：" + preset.Id);
            }
            Assert(preset.ChangesRuleType == (preset.TargetType != preset.ParentType),
                "子预设 ChangesRuleType 与目标动作不一致：" + preset.Id);
            Assert(RuleSubPresetCatalog.ForType(preset.ParentType).Contains(preset),
                "ForType 未返回对应子预设：" + preset.Id);

            SeatingRule built = preset.CreateRule();
            Assert(built.IsEnabled && built.RuleType == preset.TargetType
                && built.Polarity == preset.Polarity,
                "子预设生成规则动作/方向/启用状态错误：" + preset.Id);
            bool builtParamsValid = RuleInput.ValidateParams(built, out string builtParamProblem);
            Assert(!built.TypeUnknown && builtParamsValid,
                "子预设生成规则参数校验失败：" + preset.Id + " " + builtParamProblem);
            Assert(RuleInput.ValidateSelector(built, 20, null, out RuleInputIssue builtSelectorIssue),
                "子预设生成规则作用对象无效：" + preset.Id + " " + builtSelectorIssue.Message);
            RuleTypeInfo targetInfo = RuleCatalog.Get(preset.TargetType);
            Assert(targetInfo != null, "子预设目标类型缺失目录条目：" + preset.Id);
            if (RuleCatalog.UsesSeatRange(preset.TargetType)
                || targetInfo.Subject == RuleSubjectKind.SeatRange)
            {
                Assert(RuleInput.ValidateSeatRange(built.SeatRange, built.SeatRangeValue, 20, 20,
                        out string builtRangeProblem),
                    "子预设生成规则座位范围无效：" + preset.Id + " " + builtRangeProblem);
            }
            foreach (KeyValuePair<string, string> kv in preset.Parameters)
            {
                Assert(built.GetParamString(kv.Key, "") == kv.Value,
                    "子预设参数未写入：" + preset.Id + " " + kv.Key);
            }
            if (preset.SeatRange.HasValue)
            {
                Assert(built.SeatRange == preset.SeatRange.Value
                    && built.SeatRangeValue == preset.SeatRangeValue,
                    "子预设座位范围未写入：" + preset.Id);
            }
            bool expectNegative = preset.Id.StartsWith("not-", StringComparison.Ordinal)
                || preset.Id == "continuous-edges" || preset.Id == "continuous-corners"
                || preset.Id == "distance-at-least" || preset.Id == "distance-at-most";
            Assert(built.IsNegativeDirection == expectNegative,
                "子预设约束方向与名称/目录口径不一致：" + preset.Id);

            var draft = new SeatingRule(RuleType.MustInSeatRange, "草稿规则")
            {
                Id = "draft-id",
                Priority = RulePriority.Hard,
                Description = "保留说明",
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["s1"]
            };
            preset.Apply(draft);
            Assert(draft.Id == "draft-id" && draft.Name == "草稿规则"
                && draft.Priority == RulePriority.Hard && draft.Description == "保留说明"
                && draft.StudentSelector == StudentSelectorType.Individual
                && draft.StudentIds.Count == 1 && draft.StudentIds[0] == "s1"
                && draft.RuleType == preset.TargetType && draft.Polarity == preset.Polarity,
                "子预设应用到草稿丢失既有字段或动作/方向错误：" + preset.Id);
            foreach (KeyValuePair<string, string> kv in preset.Parameters)
            {
                Assert(draft.GetParamString(kv.Key, "") == kv.Value,
                    "子预设应用到草稿未写入参数：" + preset.Id + " " + kv.Key);
            }
        }
    }

    /// <summary>
    /// 只读复核旧 .seat 的类型/参数/动作兼容：加载规范化后保存再加载，
    /// 已知规则语义签名与字段保持等价，未知规则原始类型、参数与说明不丢失。
    /// </summary>
    private static void LegacySeatRoundTripNormalizationStable()
    {
        string path = TempFile("legacy-normalize-audit.seat");
        WriteLegacyRuleFile(path,
            "Rule=Id=alias-dist|Type=DistanceAtLeast|Name=旧距离至少|Priority=High|Selector=Individual|Students=a,b|Params=Distance=2|Description=保持说明",
            "Rule=Id=front|Type=MustBeFrontRow|Name=旧前排|Selector=Individual|Students=a|Numeric=2|Params=|Description=",
            "Rule=Id=consec|Type=NotBackRowConsecutive|Name=旧连续|Selector=Individual|Students=a|Params=Count=2|Description=",
            "Rule=Id=desk37|Type=37|Name=旧同桌|Selector=Individual|Students=a,b|Params=|Description=",
            "Rule=Id=edge|Type=NotSameEdgeAsPrev|Name=旧边|Selector=Individual|Students=a|HistoryCount=2|HistoryAll=0|Params=Edges=四条边|Description=",
            "Rule=Id=future|Type=FutureRuleX|Name=未来规则|Priority=High|Selector=All|Params=FutureParam=保留|Description=未来说明");
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Count == 6, "旧规则加载数量异常：" + loaded.Rules.Count);
        Dictionary<string, SeatingRule> byId = loaded.Rules.ToDictionary(rule => rule.Id);
        Assert(byId["alias-dist"].RuleType == RuleType.DistanceLessThan
            && byId["alias-dist"].Polarity == RulePolarity.Negative
            && byId["alias-dist"].GetParamInt(SeatingRule.ParamKeys.Distance, 0) == 2
            && byId["alias-dist"].Description == "保持说明"
            && byId["alias-dist"].Priority == RulePriority.High,
            "旧距离至少别名未规范或丢失字段");
        Assert(byId["front"].RuleType == RuleType.MustInSeatRange
            && byId["front"].Polarity == RulePolarity.Positive
            && byId["front"].SeatRange == SeatRangeType.FrontRows
            && byId["front"].SeatRangeValue == "2"
            && !byId["front"].HasParam(SeatingRule.ParamKeys.N),
            "旧前后排特例未折叠为座位范围或残留 N");
        Assert(byId["consec"].RuleType == RuleType.NotConsecutiveInSeatRange
            && byId["consec"].Polarity == RulePolarity.Positive
            && byId["consec"].SeatRange == SeatRangeType.BackRows
            && byId["consec"].SeatRangeValue == "1"
            && byId["consec"].GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2
            && !byId["consec"].HasParam(SeatingRule.ParamKeys.N),
            "旧连续后排规则未规范为通用座位范围连续规则");
        Assert(byId["desk37"].RuleType == RuleType.DeskmatePair && !byId["desk37"].TypeUnknown,
            "旧同桌枚举 37 未迁移");
        Assert(byId["edge"].RuleType == RuleType.SameEdgeAsPrev
            && byId["edge"].Polarity == RulePolarity.Negative
            && byId["edge"].GetParamString(SeatingRule.ParamKeys.Edges, "") == "四条边"
            && byId["edge"].GetParamInt(SeatingRule.ParamKeys.Count, 0) == 2
            && !byId["edge"].GetParamBool(SeatingRule.ParamKeys.All, true),
            "旧边角反向别名/参数未规范保留");
        SeatingRule future = byId["future"];
        Assert(future.TypeUnknown && future.OriginalTypeName == "FutureRuleX"
            && future.Priority == RulePriority.High
            && future.Description == "未来说明"
            && future.GetParamString("FutureParam", "") == "保留",
            "未知规则类型/原始参数/说明加载后丢失");

        Dictionary<string, string> signaturesBefore = loaded.Rules.ToDictionary(
            rule => rule.Id, rule => rule.GetSemanticSignature());
        string roundTrip = TempFile("legacy-normalize-audit-roundtrip.seat");
        ClassFileService.Save(loaded, roundTrip);
        string savedText = File.ReadAllText(roundTrip);
        Assert(!savedText.Contains("Type=DistanceAtLeast")
            && !savedText.Contains("Type=MustBeFrontRow")
            && !savedText.Contains("Type=NotBackRowConsecutive")
            && !savedText.Contains("Type=NotSameEdgeAsPrev")
            && !savedText.Contains("Type=37")
            && savedText.Contains("Type=FutureRuleX")
            && savedText.Contains("FutureParam=保留"),
            "规范化保存仍写回旧类型/枚举，或未知规则信息丢失");
        ClassGroup reloaded = ClassFileService.Load(roundTrip);
        Assert(reloaded.Rules.Count == loaded.Rules.Count, "旧规则保存/重载数量变化");
        foreach (SeatingRule rule in reloaded.Rules)
        {
            Assert(signaturesBefore.TryGetValue(rule.Id, out string before)
                && before == rule.GetSemanticSignature(),
                "旧规则规范化保存/重载后语义签名变化：" + rule.Id);
            Assert(rule.Priority == byId[rule.Id].Priority && rule.IsEnabled == byId[rule.Id].IsEnabled,
                "旧规则规范化保存/重载后优先级或启用状态变化：" + rule.Id);
        }
        Assert(reloaded.Rules.Find(rule => rule.Id == "future").OriginalTypeName == "FutureRuleX"
            && reloaded.Rules.Find(rule => rule.Id == "future").Description == "未来说明"
            && reloaded.Rules.Find(rule => rule.Id == "future").GetParamString("FutureParam", "") == "保留",
            "未知规则规范化保存/重载后丢失原始类型、说明或参数");
    }

    private static void SmallExhaustiveSolverSemanticsMatrix()
    {
        static SeatingRule MakeRule(RuleType type, string name, RulePriority priority,
            StudentSelectorType selector, params string[] ids)
        {
            var rule = new SeatingRule(type, name)
            {
                Priority = priority,
                StudentSelector = selector,
                StudentIds = ids == null ? [] : [.. ids]
            };
            rule.ApplyCatalogDefaults();
            return rule;
        }

        static SeatingRule MakeComposite(string name, CompositeOperator op, RulePriority priority,
            params SeatingRule[] children)
        {
            foreach (SeatingRule child in children) child.Usage = RuleUsage.SubRuleOnly;
            var rule = new SeatingRule(RuleType.CompositeAnd, name)
            {
                IsComposite = true,
                CompositeOp = op,
                Priority = priority,
                ChildRuleIds = [.. children.Select(child => child.Id)]
            };
            return rule;
        }

        var scenarios = new List<(string Name, Func<(Classroom Room, List<Student> Students,
            List<SeatingRule> Rules, List<SeatingSnapshot> Snapshots)> Factory)>
        {
            ("禁用座位+固定+同排+排除距离", () =>
            {
                var room = new Classroom(2, 2);
                room.Seats[0, 1].IsActive = false;
                var a = Student("a", "甲"); a.Height = 160; a.Vision = 4.2;
                var b = Student("b", "乙"); b.Height = 150; b.Vision = 4.9;
                var c = Student("c", "丙"); c.Height = 175; c.Vision = 4.5;
                List<Student> students = [a, b, c];
                var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
                };
                var sameRow = MakeRule(RuleType.SameRowRequired, "乙丙同排", RulePriority.Hard,
                    StudentSelectorType.Individual, "b", "c");
                var frontB = MakeRule(RuleType.MustBeFrontRow, "乙前排", RulePriority.Medium,
                    StudentSelectorType.Individual, "b");
                frontB.SetParam(SeatingRule.ParamKeys.N, 1);
                var distance = MakeRule(RuleType.DistanceLessThan, "甲乙靠近", RulePriority.Medium,
                    StudentSelectorType.AllExcept, "c");
                distance.SetParam(SeatingRule.ParamKeys.Distance, 2);
                var height = MakeRule(RuleType.HeightSort, "身高梯度", RulePriority.Low,
                    StudentSelectorType.All);
                List<SeatingRule> rules = [fixedA, sameRow, frontB, distance, height];
                return (room, students, rules, new List<SeatingSnapshot>());
            }),
            ("固定+性别搭配+同桌关系+视力优先", () =>
            {
                var room = new Classroom(2, 2);
                var a = Student("a", "甲"); a.Gender = Gender.Male; a.Vision = 4.6; a.Height = 172;
                var b = Student("b", "乙"); b.Gender = Gender.Male; b.Vision = 4.0; b.Height = 160;
                var c = Student("c", "丙"); c.Gender = Gender.Female; c.Vision = 4.9; c.Height = 158;
                var d = Student("d", "丁"); d.Gender = Gender.Female; d.Vision = 4.5; d.Height = 165;
                List<Student> students = [a, b, c, d];
                var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
                };
                var genderMix = MakeRule(RuleType.GenderMix, "同桌男女搭配", RulePriority.Hard,
                    StudentSelectorType.All);
                genderMix.SetParam(SeatingRule.ParamKeys.Ratio, 1);
                var pairAC = MakeRule(RuleType.DeskmatePair, "甲丙同桌", RulePriority.High,
                    StudentSelectorType.Individual, "a", "c");
                var vision = MakeRule(RuleType.VisionPriority, "视力优先", RulePriority.Medium,
                    StudentSelectorType.All);
                var height = MakeRule(RuleType.HeightSort, "身高梯度", RulePriority.Low,
                    StudentSelectorType.All);
                List<SeatingRule> rules = [fixedA, genderMix, pairAC, vision, height];
                return (room, students, rules, new List<SeatingSnapshot>());
            }),
            ("历史同桌+固定+同桌关系+身高", () =>
            {
                var room = new Classroom(2, 2);
                var a = Student("a", "甲"); a.Height = 168; a.Vision = 4.4;
                var b = Student("b", "乙"); b.Height = 158; b.Vision = 4.8;
                var c = Student("c", "丙"); c.Height = 173; c.Vision = 4.6;
                var d = Student("d", "丁"); d.Height = 152; d.Vision = 4.1;
                List<Student> students = [a, b, c, d];
                var snap = new SeatingSnapshot
                {
                    Name = "上次座位", Rows = 2, Columns = 2, HasDeskmates = true,
                    DeskmateGroups = [[0, 1]], CreateTime = new DateTime(2026, 12, 1)
                };
                snap.Assignments.Add(Pair("a", 0, 0));
                snap.Assignments.Add(Pair("b", 0, 1));
                snap.Assignments.Add(Pair("c", 1, 0));
                snap.Assignments.Add(Pair("d", 1, 1));
                var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
                };
                var changeDesk = MakeRule(RuleType.NotSameDeskmateAsPrev, "更换同桌", RulePriority.Hard,
                    StudentSelectorType.All);
                var pairBD = MakeRule(RuleType.DeskmatePair, "乙丁同桌", RulePriority.High,
                    StudentSelectorType.Individual, "b", "d");
                var height = MakeRule(RuleType.HeightSort, "身高梯度", RulePriority.Low,
                    StudentSelectorType.All);
                List<SeatingRule> rules = [fixedA, changeDesk, pairBD, height];
                return (room, students, rules, new List<SeatingSnapshot> { snap });
            }),
            ("五人禁用座位+同桌+禁止座位+小组集中", () =>
            {
                var room = new Classroom(2, 3);
                room.Seats[1, 2].IsActive = false;
                var a = Student("a", "甲"); a.Gender = Gender.Male; a.Height = 176; a.Vision = 4.3; a.Group = "一";
                var b = Student("b", "乙"); b.Gender = Gender.Male; b.Height = 162; b.Vision = 4.7; b.Group = "一";
                var c = Student("c", "丙"); c.Gender = Gender.Male; c.Height = 170; c.Vision = 4.1; c.Group = "一";
                var d = Student("d", "丁"); d.Gender = Gender.Female; d.Height = 155; d.Vision = 4.9; d.Group = "二";
                var e = Student("e", "戊"); e.Gender = Gender.Female; e.Height = 165; e.Vision = 4.5; e.Group = "二";
                List<Student> students = [a, b, c, d, e];
                var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 2
                };
                var pairBD = MakeRule(RuleType.DeskmatePair, "乙丁同桌", RulePriority.Hard,
                    StudentSelectorType.Individual, "b", "d");
                var forbidD = new SeatingRule(RuleType.NotFixedPosition, "丁不坐角落")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["d"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
                };
                var genderMix = MakeRule(RuleType.GenderMix, "性别搭配", RulePriority.Medium,
                    StudentSelectorType.All);
                genderMix.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
                var groupConcentrate = MakeRule(RuleType.GroupConcentrate, "同组连坐", RulePriority.Medium,
                    StudentSelectorType.All);
                groupConcentrate.SetParam(SeatingRule.ParamKeys.Distance, 2);
                var height = MakeRule(RuleType.HeightSort, "身高梯度", RulePriority.Low,
                    StudentSelectorType.All);
                List<SeatingRule> rules = [fixedA, pairBD, forbidD, genderMix, groupConcentrate, height];
                return (room, students, rules, new List<SeatingSnapshot>());
            }),
            ("六人满座+固定+同桌+禁止前排+组合或", () =>
            {
                var room = new Classroom(2, 3);
                var a = Student("a", "甲"); a.Gender = Gender.Male; a.Height = 178; a.Vision = 4.2;
                var b = Student("b", "乙"); b.Gender = Gender.Male; b.Height = 165; b.Vision = 4.8;
                var c = Student("c", "丙"); c.Gender = Gender.Female; c.Height = 160; c.Vision = 4.9;
                var d = Student("d", "丁"); d.Gender = Gender.Male; d.Height = 172; d.Vision = 4.4;
                var e = Student("e", "戊"); e.Gender = Gender.Female; e.Height = 157; e.Vision = 4.0;
                var f = Student("f", "己"); f.Gender = Gender.Male; f.Height = 175; f.Vision = 4.6;
                List<Student> students = [a, b, c, d, e, f];
                var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
                {
                    StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                    Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
                };
                var pairBC = MakeRule(RuleType.DeskmatePair, "乙丙同桌", RulePriority.Hard,
                    StudentSelectorType.Individual, "b", "c");
                var notFrontD = MakeRule(RuleType.NotInFrontRows, "丁不坐前排", RulePriority.Hard,
                    StudentSelectorType.Individual, "d");
                notFrontD.SetParam(SeatingRule.ParamKeys.N, 1);
                var genderMix = MakeRule(RuleType.GenderMix, "性别搭配", RulePriority.Medium,
                    StudentSelectorType.All);
                genderMix.SetParam(SeatingRule.ParamKeys.Ratio, 0.5);
                var sameRowEF = MakeRule(RuleType.SameRowRequired, "戊己同排", RulePriority.Medium,
                    StudentSelectorType.Individual, "e", "f");
                var sameColumnEF = MakeRule(RuleType.SameColumnRequired, "戊己同列", RulePriority.Medium,
                    StudentSelectorType.Individual, "e", "f");
                var eitherEF = MakeComposite("戊己同排或同列", CompositeOperator.Or,
                    RulePriority.Medium, sameRowEF, sameColumnEF);
                var height = MakeRule(RuleType.HeightSort, "身高梯度", RulePriority.Low,
                    StudentSelectorType.All);
                List<SeatingRule> rules = [fixedA, pairBC, notFrontD, genderMix,
                    sameRowEF, sameColumnEF, eitherEF, height];
                return (room, students, rules, new List<SeatingSnapshot>());
            })
        };

        foreach ((string name, Func<(Classroom Room, List<Student> Students,
            List<SeatingRule> Rules, List<SeatingSnapshot> Snapshots)> factory) in scenarios)
        {
            (Classroom room, List<Student> students, List<SeatingRule> rules,
                List<SeatingSnapshot> snapshots) = factory();
            List<Seat> seats = room.GetActiveSeats();
            Assert(seats.Count >= students.Count && students.Count >= 3,
                name + " 场景座位不足或人数过少");
            room.ClearAllAssignments();
            var exhaustiveEngine = new RuleEngine(room, students, rules);
            exhaustiveEngine.SetHistorySnapshots(snapshots);
            bool[] used = new bool[seats.Count];
            ObjectiveVector best = null;
            long layouts = 0;
            void Search(int index)
            {
                if (index == students.Count)
                {
                    layouts++;
                    exhaustiveEngine.InvalidateCache();
                    ObjectiveVector objective = exhaustiveEngine.EvaluateObjective();
                    if (best == null || objective.CompareTo(best) < 0) best = objective;
                    return;
                }
                for (int i = 0; i < seats.Count; i++)
                {
                    if (used[i]) continue;
                    used[i] = true;
                    seats[i].Student = students[index];
                    Search(index + 1);
                    seats[i].Student = null;
                    used[i] = false;
                }
            }
            Search(0);
            room.ClearAllAssignments();
            Assert(layouts > 0 && best != null, name + " 穷举未产生任何合法分配");

            var solver = new SeatingSolver(room, students, rules)
            {
                Strength = SolveStrength.High,
                MaxSeconds = 0,
                Seed = 20261216
            };
            if (snapshots.Count > 0) solver.SetHistorySnapshots(snapshots);
            SeatingResult result = solver.Solve();
            List<string> seated = room.GetActiveSeats().Where(seat => seat.Student != null)
                .Select(seat => seat.Student.Id).ToList();
            Assert(seated.Count == students.Count && seated.Distinct().Count() == students.Count
                && seated.All(id => students.Any(student => student.Id == id)),
                name + " 求解结果未形成有效完整分配");

            var verifier = new RuleEngine(room, students, rules);
            verifier.SetHistorySnapshots(snapshots);
            verifier.EvaluateAllRules(out int hardSat, out int hardTotal,
                out int softSat, out int softTotal, out _);
            Assert(result.HardConstraintsSatisfied == hardSat && result.HardConstraintsTotal == hardTotal
                && result.SoftConstraintsSatisfied == softSat && result.SoftConstraintsTotal == softTotal,
                name + " 结果统计与独立评价不一致：result="
                + result.HardConstraintsSatisfied + "/" + result.HardConstraintsTotal + " "
                + result.SoftConstraintsSatisfied + "/" + result.SoftConstraintsTotal
                + " independent=" + hardSat + "/" + hardTotal + " " + softSat + "/" + softTotal);
            Assert(verifier.EvaluateObjective().CompareTo(result.BestObjective) == 0,
                name + " 最终布局目标与BestObjective不一致");
            int violatedCount = (hardTotal - hardSat) + (softTotal - softSat);
            Assert(result.ViolatedRules.Count == violatedCount,
                name + " 违规列表数量与独立统计不一致：" + result.ViolatedRules.Count + "/" + violatedCount);
            Assert((result.Violations?.Count ?? 0) == violatedCount,
                name + " 违规明细数量与独立统计不一致：" + (result.Violations?.Count ?? 0) + "/" + violatedCount);
            List<SeatingRule> scoredRules = rules.Where(rule =>
                verifier.IsStandaloneRule(rule) && verifier.IsScoredRule(rule)).ToList();
            Assert(result.RuleAnalyses.Count == scoredRules.Count,
                name + " 规则分析数量与可评分顶层规则数不一致");
            foreach (SeatingRule rule in scoredRules)
            {
                RuleAnalysis analysis = result.RuleAnalyses.Single(item => item.RuleId == rule.Id);
                bool satisfied = verifier.EvaluateRule(rule);
                Assert(analysis.IsSatisfied == satisfied && analysis.IsHard == (rule.Priority == RulePriority.Hard),
                    name + " 规则分析状态与独立评价不一致：" + rule.Name);
            }

            var cls = new ClassGroup { Classroom = room, Students = students, Rules = rules };
            cls.Snapshots.AddRange(snapshots);
            List<string> diagnosis = SeatingDiagnosis.Build(result, cls, false);
            bool hardFeasible = best.Levels[0].UnmetCount == 0;
            if (hardFeasible)
            {
                Assert(result.IsSuccess, name + " 穷举存在硬约束可行解但求解器报告失败：" + result.Message);
                Assert(!diagnosis.Any(message => message.StartsWith("确定无法同时满足")),
                    name + " 硬约束可满足却被诊断为确定冲突：" + string.Join(" | ", diagnosis));
            }
            Assert(result.BestObjective.CompareTo(best) == 0,
                name + " 求解结果未达到穷举最优：solver=" + result.BestObjective
                + " exhaustive=" + best + " layouts=" + layouts);
        }

        // 硬约束确实矛盾的场景：穷举真值的最小硬违规数、求解器失败状态和诊断冲突必须一致。
        {
            var room = new Classroom(2, 2);
            room.Seats[0, 1].IsActive = false;
            var a = Student("a", "甲"); a.Height = 170;
            var b = Student("b", "乙"); b.Height = 160;
            var c = Student("c", "丙"); c.Height = 150;
            List<Student> students = [a, b, c];
            var fixedA = new SeatingRule(RuleType.FixedPosition, "固定甲")
            {
                StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
            };
            var fixedB = new SeatingRule(RuleType.FixedPosition, "固定乙")
            {
                StudentSelector = StudentSelectorType.Individual, StudentIds = ["b"],
                Priority = RulePriority.Hard, TargetRow = 0, TargetColumn = 0
            };
            List<SeatingRule> rules =
            [
                fixedA, fixedB,
                new SeatingRule(RuleType.HeightSort, "身高梯度")
                {
                    StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
                }
            ];
            List<Seat> seats = room.GetActiveSeats();
            room.ClearAllAssignments();
            var exhaustiveEngine = new RuleEngine(room, students, rules);
            bool[] used = new bool[seats.Count];
            ObjectiveVector best = null;
            void Search(int index)
            {
                if (index == students.Count)
                {
                    exhaustiveEngine.InvalidateCache();
                    ObjectiveVector objective = exhaustiveEngine.EvaluateObjective();
                    if (best == null || objective.CompareTo(best) < 0) best = objective;
                    return;
                }
                for (int i = 0; i < seats.Count; i++)
                {
                    if (used[i]) continue;
                    used[i] = true;
                    seats[i].Student = students[index];
                    Search(index + 1);
                    seats[i].Student = null;
                    used[i] = false;
                }
            }
            Search(0);
            room.ClearAllAssignments();
            SeatingResult result = new SeatingSolver(room, students, rules)
            {
                Strength = SolveStrength.High, MaxSeconds = 0, Seed = 20261216
            }.Solve();
            var verifier = new RuleEngine(room, students, rules);
            verifier.EvaluateAllRules(out int hardSat, out int hardTotal,
                out int softSat, out int softTotal, out _);
            Assert(best.Levels[0].UnmetCount == 1,
                "穷举真值应恰有 1 条硬约束无法满足：" + best.Levels[0].UnmetCount);
            Assert(hardTotal == 2 && hardSat == hardTotal - best.Levels[0].UnmetCount
                && result.HardConstraintsSatisfied == hardSat && result.HardConstraintsTotal == hardTotal
                && result.SoftConstraintsSatisfied == softSat && result.SoftConstraintsTotal == softTotal,
                "硬约束矛盾场景的求解统计未达到穷举硬约束最优或与独立统计不一致");
            Assert(!result.IsSuccess, "硬约束矛盾时不应报告排座成功");
            var cls = new ClassGroup { Classroom = room, Students = students, Rules = rules };
            List<string> diagnosis = SeatingDiagnosis.Build(result, cls, false);
            Assert(diagnosis.Any(message => message.StartsWith("确定无法同时满足")),
                "硬约束矛盾场景缺少确定冲突诊断：" + string.Join(" | ", diagnosis));
        }
    }

    private static void RuleBoundaryConsistencyMatrix()
    {
        List<RuleType> leafTypes = RuleCatalog.All
            .Select(info => info.Type)
            .Where(type => !RuleTree.IsCompositeType(type))
            .Distinct()
            .OrderBy(type => (int)type)
            .ToList();
        Assert(leafTypes.Count >= 40 && leafTypes.Contains(RuleType.FixedPosition)
            && leafTypes.Contains(RuleType.Custom), "规则目录边界矩阵漏测规则类型");

        SeatingSnapshot MakeSnapshot(Classroom room, params Student[] students)
        {
            var snap = SeatingSnapshot.FromClassroom(room, "基准", SnapshotType.Manual);
            snap.Id = "boundary-snap-" + Guid.NewGuid().ToString("N");
            snap.CreateTime = new DateTime(2026, 12, 1);
            return snap;
        }

        SeatingRule MakeLeaf(RuleType type, string name, StudentSelectorType selector,
            RulePriority priority, params string[] ids)
        {
            var rule = new SeatingRule(type, name)
            {
                Priority = priority,
                StudentSelector = selector,
                StudentIds = ids == null ? [] : [.. ids]
            };
            if (type == RuleType.FixedPosition || type == RuleType.NotFixedPosition)
            {
                rule.TargetRow = 0;
                rule.TargetColumn = 0;
            }
            return rule;
        }

        List<string> Diagnose(Classroom room, List<Student> students, List<SeatingRule> rules,
            bool success, List<SeatingSnapshot> snapshots = null)
        {
            var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [.. rules] };
            if (snapshots != null) cls.Snapshots.AddRange(snapshots);
            return SeatingDiagnosis.Build(new SeatingResult { IsSuccess = success }, cls, false);
        }

        // 1) 停用规则在所有规则类型上都应被预检、诊断、评分一致忽略。
        {
            var room = new Classroom(2, 2);
            var a = Student("a", "甲"); a.Group = "一"; a.Gender = Gender.Male; a.Height = 165; a.Vision = 4.8; a.Grade = 80; a.IsLeader = true;
            var b = Student("b", "乙"); b.Group = "一"; b.Gender = Gender.Female; b.Height = 155; b.Vision = 4.5; b.Grade = 90;
            List<Student> students = [a, b];
            room.Seats[0, 0].Student = a;
            room.Seats[0, 1].Student = b;
            List<SeatingSnapshot> snapshots = [MakeSnapshot(room, a, b)];
            foreach (RuleType type in leafTypes)
            {
                SeatingRule rule = MakeLeaf(type, "停用-" + type, StudentSelectorType.Individual,
                    RulePriority.Hard);
                rule.IsEnabled = false;
                var engine = new RuleEngine(room, students, [rule]);
                engine.SetHistorySnapshots(snapshots);
                Assert(!engine.IsScoredRule(rule) && !engine.AnalyzeRule(rule).IsScored,
                    "停用规则仍参与评分：" + type);
                Assert(engine.EvaluateRule(rule) && engine.GetRulePenalty(rule) == 0,
                    "停用规则被判违规或产生罚分：" + type);
                engine.EvaluateAllRules(out int hardSat, out int hardTotal,
                    out int softSat, out int softTotal, out _);
                Assert(hardSat == 0 && hardTotal == 0 && softSat == 0 && softTotal == 0,
                    "停用规则仍计入规则总数：" + type);
                List<string> preflight = engine.CollectPreflightMessages();
                Assert(preflight.Count == 0, "停用规则仍出现在预检中：" + type + " -> "
                    + string.Join(" | ", preflight));
                List<string> diagnosis = Diagnose(room, students, [rule], true, snapshots);
                Assert(diagnosis.Count == 0, "停用规则仍出现在诊断中：" + type + " -> "
                    + string.Join(" | ", diagnosis));
            }
        }

        // 2) 启用规则但指定名单为空：除备注型自定义规则外，全部失败关闭且三处口径一致。
        {
            var room = new Classroom(2, 2);
            var a = Student("a", "甲");
            var b = Student("b", "乙");
            List<Student> students = [a, b];
            room.Seats[0, 0].Student = a;
            room.Seats[0, 1].Student = b;
            foreach (RuleType type in leafTypes)
            {
                if (type == RuleType.Custom) continue;
                SeatingRule rule = MakeLeaf(type, "空名单-" + type, StudentSelectorType.Individual,
                    RulePriority.Hard);
                var engine = new RuleEngine(room, students, [rule]);
                engine.SetHistorySnapshots([MakeSnapshot(room, a, b)]);
                Assert(engine.IsScoredRule(rule), "空名单规则应参与评分以失败关闭：" + type);
                Assert(!engine.EvaluateRule(rule), "空名单规则未失败关闭：" + type);
                RuleAnalysis analysis = engine.AnalyzeRule(rule);
                Assert(analysis.IsScored && !analysis.IsSatisfied,
                    "空名单规则分析未标记为未满足：" + type);
                engine.EvaluateAllRules(out int hardSat, out int hardTotal,
                    out int softSat, out int softTotal, out _);
                Assert(hardTotal == 1 && hardSat == 0 && softTotal == 0,
                    "空名单硬规则统计口径错误：" + type + " -> " + hardSat + "/" + hardTotal);
                List<string> preflight = engine.CollectPreflightMessages();
                Assert(preflight.Any(message => message.Contains("名单为空")),
                    "空名单规则缺少预检提示：" + type + " -> " + string.Join(" | ", preflight));
                if (type == RuleType.FixedPosition)
                {
                    Assert(!preflight.Any(message => message.Contains("将被忽略")),
                        "固定座位空名单既称未满足又称将被忽略：" + string.Join(" | ", preflight));
                }
                List<string> diagnosis = Diagnose(room, students, [rule], false);
                Assert(diagnosis.Any(message => message.Contains("名单为空")),
                    "空名单规则缺少诊断提示：" + type + " -> " + string.Join(" | ", diagnosis));
            }
        }

        // 3) 自定义备注（条件为空或未使用 ByCustom）只记录，预检/诊断/评分不得当成违规规则。
        {
            var room = new Classroom(2, 2);
            var a = Student("a", "甲");
            room.Seats[0, 0].Student = a;
            List<Student> students = [a];
            List<SeatingRule> notes =
            [
                new SeatingRule(RuleType.Custom, "条件备注")
                {
                    StudentSelector = StudentSelectorType.ByCustom,
                    StudentSelectorValue = "",
                    Priority = RulePriority.Hard
                },
                new SeatingRule(RuleType.Custom, "名单备注")
                {
                    StudentSelector = StudentSelectorType.Individual,
                    StudentIds = [],
                    Priority = RulePriority.Hard
                }
            ];
            foreach (SeatingRule note in notes)
            {
                var engine = new RuleEngine(room, students, [note]);
                Assert(!engine.IsScoredRule(note), "自定义备注不应参与评分：" + note.Name);
                Assert(engine.EvaluateRule(note) && engine.GetRulePenalty(note) == 0,
                    "自定义备注直接评价不应判违规：" + note.Name);
                Assert(!engine.AnalyzeRule(note).IsScored,
                    "自定义备注分析不应标记为可评分：" + note.Name);
                engine.EvaluateAllRules(out int hardSat, out int hardTotal,
                    out int softSat, out int softTotal, out _);
                Assert(hardTotal == 0 && softTotal == 0 && hardSat == 0 && softSat == 0,
                    "自定义备注不应计入规则总数：" + note.Name);
                List<string> preflight = engine.CollectPreflightMessages();
                Assert(!preflight.Any(message => message.Contains("无法解析") || message.Contains("名单为空")),
                    "自定义备注被预检误报：" + note.Name + " -> " + string.Join(" | ", preflight));
                List<string> diagnosis = Diagnose(room, students, [note], true);
                Assert(!diagnosis.Any(message => message.Contains("无法解析") || message.Contains("名单为空")),
                    "自定义备注被诊断误报：" + note.Name + " -> " + string.Join(" | ", diagnosis));
            }
        }

        // 4) “所有学生 + 显式名单”含无效/不存在引用时，预检称未满足，评分也必须失败关闭。
        {
            var room = new Classroom(2, 2);
            var a = Student("a", "甲");
            var b = Student("b", "乙");
            List<Student> students = [a, b];
            room.Seats[0, 0].Student = a;
            room.Seats[0, 1].Student = b;
            SeatingRule rawGhost = MakeLeaf(RuleType.SameRowRequired, "显式名单含悬空",
                StudentSelectorType.All, RulePriority.Hard, "a", "b", "ghost");
            var rawEngine = new RuleEngine(room, students, [rawGhost]);
            Assert(!rawEngine.EvaluateRule(rawGhost),
                "All+显式名单含不存在学生时规则不应静默满足");
            Assert(!rawEngine.AnalyzeRule(rawGhost).IsSatisfied,
                "All+显式名单含不存在学生时分析不应标记满足");
            Assert(rawEngine.CollectPreflightMessages().Any(message => message.Contains("显式名单")),
                "All+显式名单含悬空学生缺少预检提示");
            Assert(Diagnose(room, students, [rawGhost], false).Any(message => message.Contains("不存在")),
                "All+显式名单含悬空学生缺少诊断提示");

            SeatingRule cleanedFlag = MakeLeaf(RuleType.SameRowRequired, "加载清理标记",
                StudentSelectorType.All, RulePriority.Hard, "a", "b");
            cleanedFlag.HasInvalidStudentReferences = true;
            var cleanedEngine = new RuleEngine(room, students, [cleanedFlag]);
            Assert(!cleanedEngine.EvaluateRule(cleanedFlag),
                "加载时清理过无效引用的 All+显式名单规则未失败关闭");
            List<string> preflight = cleanedEngine.CollectPreflightMessages();
            Assert(preflight.Any(message => message.Contains("显式名单") && message.Contains("未满足")),
                "清理标记规则缺少预检未满足提示：" + string.Join(" | ", preflight));
            List<string> diagnosis = Diagnose(room, students, [cleanedFlag], false);
            Assert(diagnosis.Any(message => message.Contains("无效") || message.Contains("清理")),
                "清理标记规则缺少诊断提示：" + string.Join(" | ", diagnosis));
        }

        // 5) 只有 1 名学生：全类型不得异常；无可判定小组的小组分布规则应一致视为空规则；
        //    显式指定 1 名学生的两人规则应失败关闭并给出提示。
        {
            var room = new Classroom(2, 2);
            var a = Student("a", "甲");
            a.Group = "一"; a.IsLeader = true; a.Gender = Gender.Male;
            a.Height = 165; a.Vision = 4.8; a.Grade = 80;
            List<Student> students = [a];
            room.Seats[0, 0].Student = a;
            List<SeatingSnapshot> snapshots = [MakeSnapshot(room, a)];
            foreach (RuleType type in leafTypes)
            {
                SeatingRule rule = MakeLeaf(type, "单人-" + type, StudentSelectorType.All, RulePriority.Hard);
                var engine = new RuleEngine(room, students, [rule]);
                engine.SetHistorySnapshots(snapshots);
                bool scored = engine.IsScoredRule(rule);
                Assert(scored == (type != RuleType.Custom), "单学生规则评分资格错误：" + type);
                bool satisfied = engine.EvaluateRule(rule);
                RuleAnalysis analysis = engine.AnalyzeRule(rule);
                if (scored)
                {
                    Assert(analysis.IsSatisfied == satisfied && double.IsFinite(analysis.Deviation)
                        && analysis.Deviation >= 0 && analysis.Deviation <= 1,
                        "单学生规则分析不一致：" + type);
                    engine.EvaluateAllRules(out int hardSat, out int hardTotal,
                        out int softSat, out int softTotal, out _);
                    Assert(hardTotal == 1 && hardSat == (satisfied ? 1 : 0) && softTotal == 0,
                        "单学生规则统计不一致：" + type);
                }
                _ = engine.CollectPreflightMessages();
                _ = Diagnose(room, students, [rule], satisfied, snapshots);
            }
            foreach (RuleType type in new[] { RuleType.GroupMix, RuleType.GroupConcentrate })
            {
                SeatingRule rule = MakeLeaf(type, "单人小组-" + type, StudentSelectorType.All, RulePriority.Hard);
                var engine = new RuleEngine(room, students, [rule]);
                Assert(engine.EvaluateRule(rule), "仅 1 名分组学生时没有可判定小组，应视为空规则满足：" + type);
                RuleAnalysis analysis = engine.AnalyzeRule(rule);
                Assert(analysis.IsSatisfied && analysis.Deviation == 0 && analysis.EvaluatedCount == 0,
                    "单人小组规则分析应标记满足且无判定对象：" + type + " dev=" + analysis.Deviation
                    + " evaluated=" + analysis.EvaluatedCount);
            }
            SeatingRule singlePair = MakeLeaf(RuleType.DeskmatePair, "单人两人关系",
                StudentSelectorType.Individual, RulePriority.Hard, "a");
            var pairEngine = new RuleEngine(room, students, [singlePair]);
            Assert(!pairEngine.EvaluateRule(singlePair), "仅指定 1 名学生的两人关系规则未失败关闭");
            Assert(pairEngine.CollectPreflightMessages().Any(message => message.Contains("至少需要 2 名")),
                "仅指定 1 名学生的两人关系规则缺少预检提示");
            Assert(Diagnose(room, students, [singlePair], false)
                    .Any(message => message.Contains("两人关系") && message.Contains("2")),
                "仅指定 1 名学生的两人关系规则缺少诊断提示");
            SeatingRule singlePairAll = MakeLeaf(RuleType.DeskmatePair, "全班单人两人关系",
                StudentSelectorType.All, RulePriority.Hard);
            var pairAllEngine = new RuleEngine(room, students, [singlePairAll]);
            Assert(pairAllEngine.EvaluateRule(singlePairAll),
                "全班仅 1 人时两人关系没有可比较学生对，应视为空规则满足");
        }

        // 6) 规则作用于停用座位、以及停用规则组：三处口径一致。
        {
            var room = new Classroom(2, 2);
            room.Seats[0, 1].IsActive = false;
            var a = Student("a", "甲"); a.Group = "一";
            var b = Student("b", "乙");
            List<Student> students = [a, b];
            room.Seats[0, 0].Student = a;
            room.Seats[1, 0].Student = b;

            SeatingRule fixedDisabled = MakeLeaf(RuleType.FixedPosition, "固定停用座位",
                StudentSelectorType.Individual, RulePriority.Hard, "a");
            fixedDisabled.TargetRow = 0;
            fixedDisabled.TargetColumn = 1;
            var fixedEngine = new RuleEngine(room, students, [fixedDisabled]);
            Assert(!fixedEngine.EvaluateRule(fixedDisabled), "固定在停用座位的规则不应满足");
            Assert(fixedEngine.CollectPreflightMessages().Any(message => message.Contains("停用")),
                "固定停用座位缺少预检提示");
            Assert(Diagnose(room, students, [fixedDisabled], false)
                    .Any(message => message.Contains("停用")),
                "固定停用座位缺少诊断提示");

            SeatingRule rangeDisabled = new SeatingRule(RuleType.MustInSeatRange, "范围停用座位")
            {
                StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                Priority = RulePriority.Hard, SeatRange = SeatRangeType.SingleSeat,
                SeatRangeValue = "1,2"
            };
            var rangeEngine = new RuleEngine(room, students, [rangeDisabled]);
            Assert(!rangeEngine.EvaluateRule(rangeDisabled), "必须坐在停用座位的规则不应满足");
            Assert(rangeEngine.CollectPreflightMessages().Any(message => message.Contains("有效座位只有 0")),
                "必须坐停用座位缺少预检容量提示");
            Assert(Diagnose(room, students, [rangeDisabled], false)
                    .Any(message => message.Contains("有效座位只有 0")),
                "必须坐停用座位缺少诊断容量提示");

            SeatingRule forbidDisabled = new SeatingRule(RuleType.NotInSeatRange, "禁止停用座位")
            {
                StudentSelector = StudentSelectorType.Individual, StudentIds = ["a"],
                Priority = RulePriority.Hard, SeatRange = SeatRangeType.SingleSeat,
                SeatRangeValue = "1,2"
            };
            var forbidEngine = new RuleEngine(room, students, [forbidDisabled]);
            Assert(forbidEngine.EvaluateRule(forbidDisabled), "禁止使用停用座位不应判违规");
            Assert(!Diagnose(room, students, [forbidDisabled], true)
                    .Any(message => message.Contains("确定无法同时满足")),
                "禁止使用停用座位被诊断误报冲突");

            SeatingRule leaderDisabledRange = new SeatingRule(RuleType.GroupLeaderRequired, "停用区域干部")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Hard,
                SeatRange = SeatRangeType.SingleSeat, SeatRangeValue = "1,2"
            };
            var leaderEngine = new RuleEngine(room, students, [leaderDisabledRange]);
            Assert(leaderEngine.EvaluateRule(leaderDisabledRange),
                "区域均停用时没有可判定小组，应视为空规则满足");
            Assert(!Diagnose(room, students, [leaderDisabledRange], true)
                    .Any(message => message.Contains("确定无法同时满足")),
                "区域均停用被诊断误报冲突");

            SeatingRule prohibitAllRows = new SeatingRule(RuleType.NotInFrontRows, "禁止全教室")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Hard
            };
            prohibitAllRows.SetParam(SeatingRule.ParamKeys.N, 2);
            var prohibitEngine = new RuleEngine(room, students, [prohibitAllRows]);
            Assert(!prohibitEngine.EvaluateRule(prohibitAllRows), "禁止全部排的规则不应满足");
            Assert(prohibitEngine.CollectPreflightMessages()
                    .Any(message => message.Contains("有效座位只有 0") && message.Contains("无法同时满足")),
                "反向座位约束无可行座位时缺少预检容量提示");
            Assert(Diagnose(room, students, [prohibitAllRows], false)
                    .Any(message => message.Contains("确定无法同时满足") && message.Contains("有效座位只有 0")),
                "反向座位约束无可行座位时缺少诊断冲突提示");

            SeatingRule child = new SeatingRule(RuleType.MustBeFrontRow, "停用组内空名单")
            {
                Id = "boundary-child", StudentSelector = StudentSelectorType.Individual,
                StudentIds = [], Usage = RuleUsage.SubRuleOnly, Priority = RulePriority.Hard
            };
            SeatingRule disabledGroup = new SeatingRule(RuleType.CompositeAnd, "停用规则组")
            {
                Id = "boundary-disabled-group", IsComposite = true,
                CompositeOp = CompositeOperator.And, ChildRuleIds = [child.Id],
                IsEnabled = false, Priority = RulePriority.Hard
            };
            var groupEngine = new RuleEngine(room, students, [child, disabledGroup]);
            Assert(!groupEngine.IsScoredRule(disabledGroup) && groupEngine.EvaluateRule(disabledGroup),
                "停用规则组仍参与评分或被判未满足");
            groupEngine.EvaluateAllRules(out int gHardSat, out int gHardTotal,
                out int gSoftSat, out int gSoftTotal, out _);
            Assert(gHardSat == 0 && gHardTotal == 0 && gSoftSat == 0 && gSoftTotal == 0,
                "停用规则组仍计入统计");
            Assert(!groupEngine.CollectPreflightMessages().Any(message => message.Contains("名单为空")),
                "停用规则组内子规则仍出现在预检");
            Assert(!Diagnose(room, students, [child, disabledGroup], true).Any(),
                "停用规则组仍出现在诊断");
        }

        // 7) 顶层未知类型/空 ID 规则不参与评分：预检不得声称“将按未满足处理”，诊断不误报。
        {
            var room = new Classroom(2, 2);
            var a = Student("a", "甲");
            List<Student> students = [a];
            room.Seats[0, 0].Student = a;

            SeatingRule unknown = new SeatingRule(RuleType.Custom, "未知类型规则")
            {
                Id = "boundary-unknown", TypeUnknown = true, OriginalTypeName = "FutureRule",
                StudentSelector = StudentSelectorType.Individual, StudentIds = [],
                Priority = RulePriority.Hard
            };
            var unknownEngine = new RuleEngine(room, students, [unknown]);
            Assert(!unknownEngine.IsScoredRule(unknown) && !unknownEngine.AnalyzeRule(unknown).IsScored,
                "未知类型顶层规则应仅保留记录，不参与评分");
            unknownEngine.EvaluateAllRules(out int uHardSat, out int uHardTotal,
                out int uSoftSat, out int uSoftTotal, out _);
            Assert(uHardSat == 0 && uHardTotal == 0 && uSoftSat == 0 && uSoftTotal == 0,
                "未知类型顶层规则仍计入规则总数");
            List<string> unknownPreflight = unknownEngine.CollectPreflightMessages();
            Assert(unknownPreflight.Any(message => message.Contains("无法识别") && message.Contains("不参与评分"))
                && !unknownPreflight.Any(message => message.Contains("将按未满足处理") || message.Contains("名单为空")),
                "未知类型顶层规则预检口径与评分不一致：" + string.Join(" | ", unknownPreflight));
            Assert(!Diagnose(room, students, [unknown], true).Any(),
                "未知类型顶层规则仍出现在诊断");

            SeatingRule noId = MakeLeaf(RuleType.MustBeFrontRow, "空ID规则",
                StudentSelectorType.All, RulePriority.Hard);
            noId.Id = "";
            var noIdEngine = new RuleEngine(room, students, [noId]);
            Assert(!noIdEngine.IsScoredRule(noId) && !noIdEngine.AnalyzeRule(noId).IsScored,
                "空 ID 规则不应参与评分");
            noIdEngine.EvaluateAllRules(out int nHardSat, out int nHardTotal,
                out int nSoftSat, out int nSoftTotal, out _);
            Assert(nHardSat == 0 && nHardTotal == 0 && nSoftSat == 0 && nSoftTotal == 0,
                "空 ID 规则仍计入规则总数");
            List<string> noIdPreflight = noIdEngine.CollectPreflightMessages();
            Assert(noIdPreflight.Any(message => message.Contains("规则 ID 为空") && message.Contains("不参与评分"))
                && !noIdPreflight.Any(message => message.Contains("将按未满足处理")),
                "空 ID 规则预检口径与评分不一致：" + string.Join(" | ", noIdPreflight));
            Assert(!Diagnose(room, students, [noId], true).Any(),
                "空 ID 规则仍出现在诊断");
        }
    }

    private static void SolverScopedCachesMatchUncachedEvaluation()
    {
        Classroom room = new(4, 6) { HasDeskmates = true, StudentsPerDesk = 2 };
        room.ResetDeskmateGroupsToDefault(2);
        List<Student> students = [];
        for (int i = 0; i < 12; i++)
        {
            Student st = new("学生" + i) { Id = "cs" + i };
            st.Gender = i % 2 == 0 ? Gender.Male : Gender.Female;
            st.Vision = 4.0 + ((i * 5) % 11) * 0.1;
            st.Height = 150 + ((i * 7) % 30);
            st.Grade = 60 + ((i * 9) % 35);
            st.Group = "第" + (i % 4 + 1) + "组";
            st.IsLeader = i < 2;
            students.Add(st);
        }
        for (int i = 0; i < students.Count; i++)
            room.Seats[i / 6, i % 6].Student = students[i];

        List<SeatingSnapshot> history = [];
        SeatingSnapshot h1 = SeatingSnapshot.FromClassroom(room, "历史1", SnapshotType.Manual);
        h1.CreateTime = new DateTime(2026, 12, 1, 8, 0, 0);
        history.Add(h1);
        // Second history snapshot rotates seats by one row.
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 6; c++)
                room.Seats[r, c].Student = null;
        for (int i = 0; i < students.Count; i++)
            room.Seats[((i / 6) + 1) % 4, i % 6].Student = students[i];
        SeatingSnapshot h2 = SeatingSnapshot.FromClassroom(room, "历史2", SnapshotType.Manual);
        h2.CreateTime = new DateTime(2026, 12, 2, 8, 0, 0);
        history.Add(h2);
        // Restore initial arrangement before evaluating.
        for (int r = 0; r < 4; r++)
            for (int c = 0; c < 6; c++)
                room.Seats[r, c].Student = null;
        for (int i = 0; i < students.Count; i++)
            room.Seats[i / 6, i % 6].Student = students[i];

        List<SeatingRule> rules =
        [
            new SeatingRule(RuleType.MustInSeatRange, "分组左区")
            {
                StudentSelector = StudentSelectorType.ByGroup,
                StudentSelectorValue = "第1组",
                SeatRange = SeatRangeType.LeftColumns,
                SeatRangeValue = "3",
                Priority = RulePriority.Hard
            },
            new SeatingRule(RuleType.VisionPriority, "视力优先")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            },
            new SeatingRule(RuleType.HeightSort, "身高排序")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            },
            new SeatingRule(RuleType.GenderMix, "男女搭配")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            },
            new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Medium
            },
            new SeatingRule(RuleType.DeskmateHeightLimit, "同桌身高差")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
            },
            new SeatingRule(RuleType.DeskmateGradeBalance, "同桌成绩互补")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low
            },
            new SeatingRule(RuleType.NotSameSeatAsPrev, "不连续同座")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low,
                HistoryCompareCount = 2
            },
            new SeatingRule(RuleType.NotSameDeskmateAsPrev, "不连续同桌")
            {
                StudentSelector = StudentSelectorType.All, Priority = RulePriority.Low,
                HistoryCompareCount = 1
            },
            new SeatingRule(RuleType.DeskmateForbidden, "禁止同桌")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["cs1", "cs2"], Priority = RulePriority.Hard
            },
            new SeatingRule(RuleType.DistanceAtLeast, "保持距离")
            {
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["cs3", "cs4"], Priority = RulePriority.Low
            }
        ];

        RuleEngine reference = new(room, students, rules) { VerifyIncremental = true };
        reference.SetHistorySnapshots(history);
        RuleEngine cached = new(room, students, rules) { VerifyIncremental = true };
        cached.SetHistorySnapshots(history);
        cached.BeginSolveSelectionCache();
        try
        {
            void AssertSame(string context)
            {
                double refScore = reference.EvaluateAllRulesDouble(out int rHardSat, out int rHardTotal,
                    out int rSoftSat, out int rSoftTotal, out _);
                double cacheScore = cached.EvaluateAllRulesDouble(out int cHardSat, out int cHardTotal,
                    out int cSoftSat, out int cSoftTotal, out _);
                Assert(Math.Abs(refScore - cacheScore) <= 1e-9
                    && rHardSat == cHardSat && rHardTotal == cHardTotal
                    && rSoftSat == cSoftSat && rSoftTotal == cSoftTotal,
                    context + " 分数/约束计数不一致");
                AssertObjectiveEqual(cached.EvaluateObjective(), reference.EvaluateObjective(), context);
                Assert(reference.LastVerificationError == null && cached.LastVerificationError == null,
                    context + " 增量校验失败：" + (cached.LastVerificationError ?? reference.LastVerificationError));
            }

            AssertSame("初始评价");
            (room.Seats[0, 0].Student, room.Seats[1, 3].Student) =
                (room.Seats[1, 3].Student, room.Seats[0, 0].Student);
            reference.NotifySeatChange(room.Seats[0, 0], room.Seats[1, 3]);
            cached.NotifySeatChange(room.Seats[0, 0], room.Seats[1, 3]);
            AssertSame("交换两座后");

            // Move a student to an empty seat and back: sort delta must remove old contributions
            // and handle a changed student with no new seat.
            Student moved = room.Seats[0, 0].Student;
            room.Seats[0, 0].Student = null;
            room.Seats[3, 5].Student = moved;
            reference.NotifySeatChange(room.Seats[0, 0], room.Seats[3, 5]);
            cached.NotifySeatChange(room.Seats[0, 0], room.Seats[3, 5]);
            AssertSame("移入空座后");
            room.Seats[3, 5].Student = null;
            room.Seats[0, 0].Student = moved;
            reference.NotifySeatChange(room.Seats[3, 5], room.Seats[0, 0]);
            cached.NotifySeatChange(room.Seats[3, 5], room.Seats[0, 0]);
            AssertSame("移回原座后");

            Seat a = room.Seats[2, 1], b = room.Seats[2, 4], c = room.Seats[1, 5];
            Student sa = a.Student, sb = b.Student, sc = c.Student;
            a.Student = sc; b.Student = sa; c.Student = sb;
            reference.NotifySeatChange(a, b, c);
            cached.NotifySeatChange(a, b, c);
            AssertSame("三循环后");
        }
        finally
        {
            cached.EndSolveSelectionCache();
        }
        AssertSameFinal();
        void AssertSameFinal()
        {
            AssertObjectiveEqual(cached.EvaluateObjective(), reference.EvaluateObjective(), "结束缓存后");
        }
    }

    private static void SolutionSpaceSamplingBitmapMatchesScan()
    {
        List<List<int>> sortedDomains = [];
        for (int i = 0; i < 16; i++)
        {
            List<int> domain = [];
            for (int seat = 0; seat < 20; seat++)
                if (seat != i) domain.Add(seat);
            sortedDomains.Add(domain);
        }
        SolutionSpaceEstimate fast = SolutionSpaceEstimator.Estimate(sortedDomains, 20, new Random(12345));
        Assert(fast.Success && fast.Feasible && !fast.Exact, "位图采样路径应为可行采样估算");
        // 测试内逐项扫描参考实现：与旧 SampleKnuthLog10 相同的随机调用与对数累加。
        Random referenceRandom = new(12345);
        double logSum = double.NegativeInfinity;
        for (int walk = 0; walk < 256; walk++)
        {
            bool[] used = new bool[20];
            double sampleLog = 0;
            bool deadEnd = false;
            foreach (List<int> domain in sortedDomains)
            {
                int available = 0;
                foreach (int seat in domain)
                    if (!used[seat]) available++;
                if (available == 0) { deadEnd = true; break; }
                sampleLog += Math.Log10(available);
                int pick = referenceRandom.Next(available);
                int chosen = -1;
                foreach (int seat in domain)
                {
                    if (used[seat]) continue;
                    if (pick == 0) { chosen = seat; break; }
                    pick--;
                }
                used[chosen] = true;
            }
            if (deadEnd) continue;
            logSum = double.IsNegativeInfinity(logSum)
                ? sampleLog
                : Math.Max(logSum, sampleLog) + Math.Log10(1.0 + Math.Pow(10.0,
                    Math.Min(logSum, sampleLog) - Math.Max(logSum, sampleLog)));
        }
        double referenceLog = logSum - Math.Log10(256);
        Assert(Math.Abs(fast.Log10Count - referenceLog) < 1e-12,
            "位图采样结果与逐项扫描参考不一致：" + fast.Log10Count + " vs " + referenceLog);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        bool canceled = false;
        try
        {
            SolutionSpaceEstimator.EstimateClean(sortedDomains, 20, new Random(7), cts.Token);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        Assert(canceled, "可行解估算未响应取消令牌");
    }

    private static void LargeSortIssueFastPathMatchesPairCount()
    {
        const int rows = 20, columns = 30, count = 600;
        var room = new Classroom(rows, columns);
        List<Student> students = [];
        for (int i = 0; i < count; i++)
        {
            Student student = Student("s" + i, "学生" + i);
            student.Height = 150 + i % 40;
            students.Add(student);
        }
        var rule = new SeatingRule(RuleType.HeightSort, "身高排序")
        {
            Id = "large-sort-issue",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        rule.ApplyCatalogDefaults();
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
        Seat[] seatByStudent = new Seat[count];
        for (int i = 0; i < count; i++)
        {
            int index = (i * 37 + 11) % (rows * columns);
            Seat seat = room.Seats[index / columns, index % columns];
            seat.Student = students[i];
            seatByStudent[i] = seat;
        }
        int expectedComparable = 0, expectedBad = 0;
        HashSet<int> expectedSeats = [];
        double minGap = Math.Max(0, rule.GetParamDouble(SeatingRule.ParamKeys.MinGap, 3.0));
        for (int i = 0; i < count; i++)
        {
            for (int j = i + 1; j < count; j++)
            {
                double gap = students[i].Height - students[j].Height;
                if (Math.Abs(gap) <= minGap + 1e-9) continue;
                expectedComparable++;
                bool iFirst = gap < 0;
                Seat ahead = iFirst ? seatByStudent[i] : seatByStudent[j];
                Seat behind = iFirst ? seatByStudent[j] : seatByStudent[i];
                if (behind.Row >= ahead.Row) continue;
                expectedBad++;
                expectedSeats.Add(ahead.Row * 1000 + ahead.Column);
                expectedSeats.Add(behind.Row * 1000 + behind.Column);
            }
        }
        Assert(expectedComparable > 0 && expectedBad > 0, "测试布局应包含可比对与逆序对");
        var engine = new RuleEngine(room, students, [rule]);
        RuleAnalysis analysis = engine.AnalyzeRule(rule);
        Assert(analysis.IsGraded && !analysis.IsSatisfied, "大规模排序违规应判未满足");
        Assert(analysis.EvaluatedCount == expectedComparable && analysis.IssueCount == expectedBad,
            "大规模排序违规统计与逐对口径不一致：" + analysis.IssueCount + "/" + analysis.EvaluatedCount
            + "，期望 " + expectedBad + "/" + expectedComparable);
        HashSet<int> actualSeats = [.. analysis.Seats.Select(seat => seat.Row * 1000 + seat.Column)];
        Assert(actualSeats.SetEquals(expectedSeats),
            "大规模排序违规座位定位与逐对口径不一致：" + actualSeats.Count + " vs " + expectedSeats.Count);
        Assert(analysis.Explanation.Contains(expectedBad + "/" + expectedComparable),
            "大规模排序违规说明缺少逆序对数量：" + analysis.Explanation);
    }

    private static void LargeHardRangeSolveCompletesAndRespectsDomains()
    {
        const int rows = 60, columns = 60, count = 3600;
        var room = new Classroom(rows, columns);
        List<Student> students = new(count);
        for (int i = 0; i < count; i++)
        {
            Student student = Student("f" + i, "学生" + i);
            student.Group = i < count / 2 ? "左" : "右";
            student.Height = 150 + i % 40;
            students.Add(student);
        }
        var left = new SeatingRule(RuleType.MustInSeatRange, "左半区")
        {
            Id = "large-left",
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "左",
            SeatRange = SeatRangeType.LeftColumns,
            SeatRangeValue = "30",
            Priority = RulePriority.Hard
        };
        var right = new SeatingRule(RuleType.MustInSeatRange, "右半区")
        {
            Id = "large-right",
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "右",
            SeatRange = SeatRangeType.RightColumns,
            SeatRangeValue = "30",
            Priority = RulePriority.Hard
        };
        var solver = new SeatingSolver(room, students, [left, right])
        {
            MaxSeconds = 1,
            Seed = 20261215
        };
        Stopwatch sw = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        sw.Stop();
        Assert(result != null && result.IsSuccess && AllStudentsSeatedOnce(room, students),
            "3600 人硬域分组求解应成功并完整落座");
        foreach (Student student in students)
        {
            Seat seat = room.GetStudentSeat(student);
            Assert(seat != null, "3600 人硬域分组存在未落座学生");
            bool leftGroup = student.Group == "左";
            Assert(leftGroup ? seat.Column < 30 : seat.Column >= 30,
                "3600 人硬域分组学生落到禁止半区：" + student.Name);
        }
        Assert(sw.ElapsedMilliseconds < 5000,
            "3600 人硬域分组求解耗时异常：" + sw.ElapsedMilliseconds + "ms");
    }

    private static void LargeExplicitListSolveUsesIndexedLookup()
    {
        const int rows = 20, columns = 30, count = 599;
        var room = new Classroom(rows, columns);
        List<Student> students = new(count);
        List<string> ids = new(count);
        for (int i = 0; i < count; i++)
        {
            Student student = Student("f" + i, "学生" + i);
            students.Add(student);
            ids.Add(new string(student.Id.ToCharArray()));
        }
        var rule = new SeatingRule(RuleType.NotFixedPosition, "禁止首座")
        {
            Id = "large-explicit",
            StudentSelector = StudentSelectorType.All,
            StudentIds = ids,
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        var solver = new SeatingSolver(room, students, [rule])
        {
            MaxSeconds = 1,
            Seed = 20261215
        };
        Stopwatch sw = Stopwatch.StartNew();
        SeatingResult result = solver.Solve();
        sw.Stop();
        Assert(result != null && result.IsSuccess && AllStudentsSeatedOnce(room, students),
            "599 人显式名单硬规则求解应成功并完整落座");
        Assert(room.Seats[0, 0].Student == null, "显式禁止首座规则未生效");
        Assert(sw.ElapsedMilliseconds < 5000,
            "599 人显式名单硬规则求解耗时异常：" + sw.ElapsedMilliseconds + "ms");
    }

    private static void RuleSiblingMoveMatchesHierarchy()
    {
        SeatingRule Make(string id, string name, string folderId = "")
        {
            return new SeatingRule(RuleType.MustBeFrontRow, name)
            {
                Id = id,
                FolderId = folderId,
                StudentSelector = StudentSelectorType.All
            };
        }
        SeatingRule rootA = Make("rootA", "根A");
        SeatingRule folder1 = Make("folder1", "架1规则1", "f1");
        SeatingRule folder2 = Make("folder2", "架1规则2", "f1");
        SeatingRule rootB = Make("rootB", "根B");
        SeatingRule child1 = Make("c1", "子1");
        SeatingRule child2 = Make("c2", "子2");
        SeatingRule child3 = Make("c3", "子3");
        var parent = new SeatingRule(RuleType.CompositeAnd, "组合")
        {
            Id = "parent",
            IsComposite = true,
            ChildRuleIds = ["c1", "c2", "c3"]
        };
        List<RuleFolder> folders = [new RuleFolder { Id = "f1", Name = "架1", ParentId = "" }];
        List<SeatingRule> rules = [rootA, folder1, folder2, rootB, parent, child1, child2, child3];

        Assert(RuleTree.GetSiblings(rules, folders, rootA).SequenceEqual(new[] { rootA, rootB, parent }),
            "根目录同级规则不应包含规则架内规则");
        Assert(RuleTree.GetSiblings(rules, folders, folder1).SequenceEqual(new[] { folder1, folder2 }),
            "同一规则架内的同级规则顺序错误");
        Assert(RuleTree.GetSiblings(rules, folders, child1).SequenceEqual(new[] { child1, child2, child3 }),
            "子规则同级顺序未按所属规则组 ChildRuleIds 排列");

        Assert(RuleTree.MoveSibling(rules, folders, rootA, 1),
            "根目录规则下移应交换同级根规则");
        Assert(rules[0] == rootB && rules[3] == rootA && rules[1] == folder1 && rules[2] == folder2,
            "根目录规则跨规则架移动时交换了错误的原始位置");
        Assert(RuleTree.GetSiblings(rules, folders, folder1).SequenceEqual(new[] { folder1, folder2 }),
            "根目录规则交换不应改变规则架内规则顺序");
        Assert(!RuleTree.MoveSibling(rules, folders, rootB, -1)
            && !RuleTree.MoveSibling(rules, folders, parent, 1),
            "同级边界仍允许越界移动");

        Assert(RuleTree.MoveSibling(rules, folders, folder1, 1)
            && rules[1] == folder2 && rules[2] == folder1,
            "规则架内规则下移未交换同级规则");
        Assert(RuleTree.GetSiblings(rules, folders, rootA).SequenceEqual(new[] { rootB, rootA, parent }),
            "规则架内规则交换不应改变根目录规则顺序");
        Assert(!RuleTree.MoveSibling(rules, folders, folder2, -1),
            "规则架内首条规则仍可上移");

        Assert(RuleTree.MoveSibling(rules, folders, child1, 1)
            && parent.ChildRuleIds.SequenceEqual(new[] { "c2", "c1", "c3" }),
            "子规则下移未交换所属规则组 ChildRuleIds 顺序");
        Assert(rules[5] == child1 && rules[6] == child2 && rules[7] == child3,
            "子规则移动不应改动规则列表原始顺序");
        Assert(!RuleTree.MoveSibling(rules, folders, child2, -1)
            && !RuleTree.MoveSibling(rules, folders, child3, 1),
            "子规则同级边界仍允许越界移动");

        parent.ChildRuleIds = ["c2", "ghost", "c1", "c3"];
        Assert(RuleTree.GetSiblings(rules, folders, child2).SequenceEqual(new[] { child2, child1, child3 }),
            "子规则同级列表应忽略已缺失的子规则引用");
        Assert(RuleTree.MoveSibling(rules, folders, child2, 1)
            && parent.ChildRuleIds.SequenceEqual(new[] { "c1", "ghost", "c2", "c3" }),
            "子规则交换时未保留缺失引用位置");
    }

    private static void FixedConflictMessagesNameStudentsRulesAndSeats()
    {
        var room = new Classroom(3, 3);
        var a = Student("a", "甲");
        var b = Student("b", "乙");
        List<Student> students = [a, b];
        SeatingRule Fixed(string id, string name, string studentId, int row, int col,
            RulePriority priority = RulePriority.Hard)
        {
            return new SeatingRule(RuleType.FixedPosition, name)
            {
                Id = id,
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = [studentId],
                TargetRow = row,
                TargetColumn = col,
                Priority = priority
            };
        }

        SeatingRule fixedA = Fixed("fix-a", "固定甲", "a", 0, 0);
        SeatingRule fixedB = Fixed("fix-b", "固定乙", "b", 0, 0);
        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [fixedA, fixedB] };
        string diagText = string.Join(" | ", SeatingDiagnosis.Build(
            new SeatingResult { IsSuccess = false }, cls, false));
        Assert(diagText.Contains("确定无法同时满足") && diagText.Contains("第 1 排第 1 列")
            && diagText.Contains("甲") && diagText.Contains("乙")
            && diagText.Contains("固定甲") && diagText.Contains("固定乙"),
            "固定座位座位冲突诊断未指明学生/规则/座位：" + diagText);
        string preflightText = string.Join(" | ",
            new RuleEngine(room, students, [fixedA, fixedB]).CollectPreflightMessages());
        Assert(preflightText.Contains("第1排第1列") && !preflightText.Contains("第0排")
            && preflightText.Contains("甲") && preflightText.Contains("乙")
            && preflightText.Contains("固定甲") && preflightText.Contains("固定乙"),
            "固定座位座位冲突预检坐标错误或缺少学生/规则名：" + preflightText);

        SeatingRule fixedA2 = Fixed("fix-a2", "固定甲二", "a", 1, 2);
        cls.Rules = [fixedA, fixedA2];
        diagText = string.Join(" | ", SeatingDiagnosis.Build(
            new SeatingResult { IsSuccess = false }, cls, false));
        Assert(diagText.Contains("同一名学生“甲”") && diagText.Contains("第 1 排第 1 列")
            && diagText.Contains("第 2 排第 3 列") && diagText.Contains("固定甲")
            && diagText.Contains("固定甲二"),
            "同一学生多处固定的诊断缺少学生/座位/规则信息：" + diagText);
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [fixedA, fixedA2]).CollectPreflightMessages());
        Assert(preflightText.Contains("同一名学生“甲”") && preflightText.Contains("第1排第1列")
            && preflightText.Contains("第2排第3列") && preflightText.Contains("固定甲")
            && preflightText.Contains("固定甲二"),
            "同一学生多处固定的预检缺少学生/座位/规则信息：" + preflightText);

        SeatingRule softA = Fixed("soft-a", "软固定甲", "a", 2, 2, RulePriority.Low);
        SeatingRule softB = Fixed("soft-b", "软固定乙", "b", 2, 2, RulePriority.Low);
        cls.Rules = [softA, softB];
        diagText = string.Join(" | ", SeatingDiagnosis.Build(new SeatingResult(), cls, false));
        Assert(diagText.Contains("偏好冲突") && diagText.Contains("第 3 排第 3 列")
            && diagText.Contains("软固定甲") && diagText.Contains("软固定乙"),
            "软固定座位共用座位诊断缺少规则/座位信息：" + diagText);
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [softA, softB]).CollectPreflightMessages());
        Assert(preflightText.Contains("第3排第3列") && preflightText.Contains("软固定甲")
            && preflightText.Contains("软固定乙"),
            "软固定座位预检缺少规则/座位信息：" + preflightText);
    }

    private static void CompositeStructureDiagnosisMatchesPreflight()
    {
        var room = new Classroom(2, 2);
        var a = Student("a", "甲");
        List<Student> students = [a];
        SeatingRule Leaf(string id, string name, bool enabled = true)
        {
            return new SeatingRule(RuleType.MustBeFrontRow, name)
            {
                Id = id,
                IsEnabled = enabled,
                StudentSelector = StudentSelectorType.All
            };
        }
        List<string> Diagnose(params SeatingRule[] rules)
        {
            var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [.. rules] };
            return SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
        }

        var empty = new SeatingRule(RuleType.CompositeAnd, "空组")
        {
            Id = "empty", IsComposite = true, ChildRuleIds = [], Priority = RulePriority.Hard
        };
        Assert(new RuleEngine(room, students, [empty]).DescribeInvalidRule(empty) != null,
            "空规则组未被 DescribeInvalidRule 识别为无效");
        string diagText = string.Join(" | ", Diagnose(empty));
        string preflightText = string.Join(" | ",
            new RuleEngine(room, students, [empty]).CollectPreflightMessages());
        Assert(diagText.Contains("规则组“空组”还没有子规则") && diagText.Contains("将按未满足处理"),
            "空规则组诊断与 DescribeInvalidRule 口径不一致：" + diagText);
        Assert(preflightText.Contains("没有任何子规则"),
            "空规则组预检提示缺失：" + preflightText);

        SeatingRule good = Leaf("good", "正常子规则");
        var duplicate = new SeatingRule(RuleType.CompositeAnd, "重复组")
        {
            Id = "dup-group", IsComposite = true, ChildRuleIds = ["good", "good"], Priority = RulePriority.Hard
        };
        Assert(new RuleEngine(room, students, [good, duplicate]).DescribeInvalidRule(duplicate) != null,
            "重复子规则组未被 DescribeInvalidRule 识别为无效");
        diagText = string.Join(" | ", Diagnose(good, duplicate));
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [good, duplicate]).CollectPreflightMessages());
        Assert(diagText.Contains("规则组“重复组”") && diagText.Contains("重复的子规则“good”")
            && diagText.Contains("将按未满足处理"),
            "重复子规则组诊断与预检/DescribeInvalidRule 口径不一致：" + diagText);
        Assert(preflightText.Contains("重复或自引用"), "重复子规则组预检未提示：" + preflightText);

        var selfRef = new SeatingRule(RuleType.CompositeAnd, "自引用组")
        {
            Id = "self-group", IsComposite = true, ChildRuleIds = ["self-group"], Priority = RulePriority.Hard
        };
        diagText = string.Join(" | ", Diagnose(selfRef));
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [selfRef]).CollectPreflightMessages());
        Assert(new RuleEngine(room, students, [selfRef]).DescribeInvalidRule(selfRef) != null
            && diagText.Contains("自引用子规则") && preflightText.Contains("重复或自引用"),
            "自引用规则组诊断/预检口径不一致：" + diagText + " | " + preflightText);

        var missing = new SeatingRule(RuleType.CompositeAnd, "缺失组")
        {
            Id = "missing-group", IsComposite = true, ChildRuleIds = ["ghost"], Priority = RulePriority.Hard
        };
        Assert(new RuleEngine(room, students, [missing]).DescribeInvalidRule(missing) != null,
            "缺失子规则组未被 DescribeInvalidRule 识别为无效");
        diagText = string.Join(" | ", Diagnose(missing));
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [missing]).CollectPreflightMessages());
        Assert(diagText.Contains("不存在的子规则（ghost）") && diagText.Contains("缺失组"),
            "缺失子规则组诊断缺少具体子规则 ID：" + diagText);
        Assert(preflightText.Contains("不存在的子规则（ghost）"),
            "缺失子规则组预检缺少具体子规则 ID：" + preflightText);

        var unknownChild = new SeatingRule(RuleType.Custom, "未知子规则") { Id = "unknown-child", TypeUnknown = true };
        var unknownGroup = new SeatingRule(RuleType.CompositeAnd, "未知子组")
        {
            Id = "unknown-group", IsComposite = true, ChildRuleIds = ["unknown-child"], Priority = RulePriority.Hard
        };
        Assert(new RuleEngine(room, students, [unknownChild, unknownGroup]).DescribeInvalidRule(unknownGroup) != null,
            "未知类型子规则组未被 DescribeInvalidRule 识别为无效");
        diagText = string.Join(" | ", Diagnose(unknownChild, unknownGroup));
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [unknownChild, unknownGroup]).CollectPreflightMessages());
        Assert(diagText.Contains("无法识别类型的子规则") && diagText.Contains("未知子组"),
            "未知类型子规则组诊断缺失：" + diagText);
        Assert(preflightText.Contains("无法识别类型的子规则"),
            "未知类型子规则组预检缺失：" + preflightText);

        var flagged = new SeatingRule(RuleType.CompositeAnd, "加载损坏组")
        {
            Id = "flagged-group", IsComposite = true, ChildRuleIds = ["good"],
            HasInvalidCompositeReferences = true, Priority = RulePriority.Hard
        };
        Assert(new RuleEngine(room, students, [good, flagged]).DescribeInvalidRule(flagged) != null,
            "带损坏标记的规则组未被 DescribeInvalidRule 识别为无效");
        diagText = string.Join(" | ", Diagnose(good, flagged));
        preflightText = string.Join(" | ",
            new RuleEngine(room, students, [good, flagged]).CollectPreflightMessages());
        Assert(diagText.Contains("无效或缺失的子规则引用") && diagText.Contains("加载损坏组"),
            "带损坏标记规则组的诊断缺失：" + diagText);
        Assert(preflightText.Contains("清理过无效子规则"), "带损坏标记规则组的预检缺失：" + preflightText);

        SeatingRule disabledChild = Leaf("disabled-child", "停用子规则", enabled: false);
        var validGroup = new SeatingRule(RuleType.CompositeAnd, "有效组")
        {
            Id = "valid-group", IsComposite = true, ChildRuleIds = ["disabled-child"], Priority = RulePriority.Hard
        };
        var validEngine = new RuleEngine(room, students, [disabledChild, validGroup]);
        Assert(validEngine.DescribeInvalidRule(validGroup) == null,
            "子规则全部停用的有效规则组不应被 DescribeInvalidRule 标为无效");
        diagText = string.Join(" | ", Diagnose(disabledChild, validGroup));
        preflightText = string.Join(" | ", validEngine.CollectPreflightMessages());
        Assert(!diagText.Contains("规则组“有效组”"),
            "子规则全部停用的有效规则组被诊断误报：" + diagText);
        Assert(!preflightText.Contains("没有子规则") && !preflightText.Contains("有效组"),
            "子规则全部停用的有效规则组被预检误报：" + preflightText);
    }

    private static void DuplicateRuleMessagesListAllEntries()
    {
        var room = new Classroom(2, 2);
        List<Student> students = [Student("a", "甲")];
        SeatingRule Dup(int index)
        {
            return new SeatingRule(RuleType.MustBeFrontRow, "重复规则" + index)
            {
                Id = "dup" + index,
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Hard
            };
        }
        List<SeatingRule> rules = [Dup(1), Dup(2), Dup(3)];
        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = rules };
        string diagText = string.Join(" | ", SeatingDiagnosis.Build(new SeatingResult(), cls, false));
        Assert(diagText.Contains("共 3 条") && diagText.Contains("重复规则1")
            && diagText.Contains("重复规则2") && diagText.Contains("重复规则3")
            && diagText.Contains("判定条件完全相同"),
            "诊断重复规则提示未列出全部条目：" + diagText);
        string preflightText = string.Join(" | ",
            new RuleEngine(room, students, rules).CollectPreflightMessages());
        Assert(preflightText.Contains("共 3 条") && preflightText.Contains("重复规则1")
            && preflightText.Contains("重复规则2") && preflightText.Contains("重复规则3")
            && preflightText.Contains("判定条件完全相同"),
            "预检重复规则提示未列出全部条目：" + preflightText);
    }


    private static void GroupLeaderAreaPartitionMatchesCatalog()
    {
        SeatingRule MakeLeaderRule(SeatRangeType range, string value)
        {
            var rule = new SeatingRule(RuleType.GroupLeaderRequired, "区域干部-" + range + "-" + value)
            {
                Id = "r19-leader-" + range + "-" + value.Replace(",", "_"),
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Hard,
                SeatRange = range,
                SeatRangeValue = value
            };
            rule.SetParam(SeatingRule.ParamKeys.N, 1);
            return rule;
        }

        List<Student> MakeStudents(int count, string prefix = "s")
        {
            List<Student> list = [];
            for (int i = 0; i < count; i++)
            {
                Student student = Student(prefix + i, "学生" + i);
                student.Group = "一组";
                list.Add(student);
            }
            return list;
        }

        // 前/后 N 排是一个连续区域：同一排内多个座位不能拆成多个区域。
        {
            var room = new Classroom(2, 2);
            List<Student> students = MakeStudents(4);
            students[0].IsLeader = true;
            room.Seats[0, 0].Student = students[0];
            room.Seats[0, 1].Student = students[1];
            room.Seats[1, 0].Student = students[2];
            room.Seats[1, 1].Student = students[3];
            SeatingRule frontAll = MakeLeaderRule(SeatRangeType.FrontRows, "2");
            SeatingRule frontOne = MakeLeaderRule(SeatRangeType.FrontRows, "1");
            var engine = new RuleEngine(room, students, [frontAll, frontOne]);
            Assert(engine.EvaluateRule(frontAll), "前2排应作为一个整体区域评价，同排干部应覆盖全组");
            Assert(engine.EvaluateRule(frontOne), "前1排应作为一个整体区域评价，同排干部应覆盖全组");
        }
        {
            var room = new Classroom(2, 2);
            List<Student> students = MakeStudents(2);
            students[0].IsLeader = true;
            room.Seats[1, 0].Student = students[0];
            room.Seats[1, 1].Student = students[1];
            SeatingRule backOne = MakeLeaderRule(SeatRangeType.BackRows, "1");
            var engine = new RuleEngine(room, students, [backOne]);
            Assert(engine.EvaluateRule(backOne), "后1排应作为一个整体区域评价");
        }
        {
            var room = new Classroom(2, 3);
            List<Student> students = MakeStudents(6);
            students[0].IsLeader = true;
            for (int r = 0; r < 2; r++)
                for (int c = 0; c < 3; c++)
                    room.Seats[r, c].Student = students[r * 3 + c];
            SeatingRule leftTwo = MakeLeaderRule(SeatRangeType.LeftColumns, "2");
            SeatingRule rightTwo = MakeLeaderRule(SeatRangeType.RightColumns, "2");
            var engine = new RuleEngine(room, students, [leftTwo, rightTwo]);
            Assert(engine.EvaluateRule(leftTwo), "左2列连续列段应作为一个整体区域评价");
            // 右2列不含 (0,0) 的干部，整段没有干部，应判未满足。
            Assert(!engine.EvaluateRule(rightTwo), "右2列连续列段缺失干部时应判未满足");
        }
        // 奇数排按每一排分别成区：(0,0) 干部在第一排，第三排两人都无干部。
        {
            var room = new Classroom(3, 2);
            List<Student> students = MakeStudents(4);
            students[0].IsLeader = true;
            room.Seats[0, 0].Student = students[0];
            room.Seats[0, 1].Student = students[1];
            room.Seats[2, 0].Student = students[2];
            room.Seats[2, 1].Student = students[3];
            SeatingRule oddRows = MakeLeaderRule(SeatRangeType.OddRows, "");
            var engine = new RuleEngine(room, students, [oddRows]);
            RuleAnalysis analysis = engine.AnalyzeRule(oddRows);
            Assert(analysis.IsScored && !analysis.IsSatisfied, "奇数排第三排缺干部应判未满足");
            HashSet<string> marked = analysis.Seats.Select(seat => seat.Row + "," + seat.Column).ToHashSet();
            Assert(marked.SetEquals(["2,0", "2,1"]),
                "奇数排应按排成区且只标记缺干部区域，实际标记：" + string.Join(" ", marked));
        }
        // 偶数排同样按每一排成区：第二排有干部应满足。
        {
            var room = new Classroom(2, 2);
            List<Student> students = MakeStudents(2);
            students[0].IsLeader = true;
            room.Seats[1, 0].Student = students[0];
            room.Seats[1, 1].Student = students[1];
            SeatingRule evenRows = MakeLeaderRule(SeatRangeType.EvenRows, "");
            var engine = new RuleEngine(room, students, [evenRows]);
            Assert(engine.EvaluateRule(evenRows), "偶数排第二排同排干部应覆盖全排");
        }
        // 奇数列按每一列分别成区：第一列有干部，第三列无干部。
        {
            var room = new Classroom(2, 3);
            List<Student> students = MakeStudents(4);
            students[0].IsLeader = true;
            room.Seats[0, 0].Student = students[0];
            room.Seats[1, 0].Student = students[1];
            room.Seats[0, 2].Student = students[2];
            room.Seats[1, 2].Student = students[3];
            SeatingRule oddColumns = MakeLeaderRule(SeatRangeType.OddColumns, "");
            var engine = new RuleEngine(room, students, [oddColumns]);
            RuleAnalysis analysis = engine.AnalyzeRule(oddColumns);
            Assert(!analysis.IsSatisfied, "奇数列第三列缺干部应判未满足");
            HashSet<string> marked = analysis.Seats.Select(seat => seat.Row + "," + seat.Column).ToHashSet();
            Assert(marked.SetEquals(["0,2", "1,2"]),
                "奇数列应按列成区且只标记缺干部区域，实际标记：" + string.Join(" ", marked));
        }
        // 偶数列单独选中列时仍按列成区。
        {
            var room = new Classroom(2, 3);
            List<Student> students = MakeStudents(2);
            students[0].IsLeader = true;
            room.Seats[0, 1].Student = students[0];
            room.Seats[1, 1].Student = students[1];
            SeatingRule evenColumns = MakeLeaderRule(SeatRangeType.EvenColumns, "");
            var engine = new RuleEngine(room, students, [evenColumns]);
            Assert(engine.EvaluateRule(evenColumns), "偶数列第二列同列干部应覆盖该列");
        }
    }

    private static void PreflightCapacityCoversCustomAndGroupChildren()
    {
        var room = new Classroom(2, 2);
        List<Student> students = [];
        for (int i = 0; i < 4; i++)
        {
            Student student = Student("c" + i, "学生" + i);
            student.Grade = 80;
            students.Add(student);
            room.Seats[i / 2, i % 2].Student = student;
        }
        SeatingRule MakeCustom(RulePolarity polarity)
        {
            return new SeatingRule(RuleType.Custom, "自定义容量-" + polarity)
            {
                Id = "r19-custom-" + polarity,
                StudentSelector = StudentSelectorType.ByCustom,
                StudentSelectorValue = "Grade >= 60",
                SeatRange = SeatRangeType.SingleSeat,
                SeatRangeValue = "1,1",
                Polarity = polarity,
                Priority = RulePriority.Hard
            };
        }
        SeatingRule positive = MakeCustom(RulePolarity.Positive);
        var positiveEngine = new RuleEngine(room, students, [positive]);
        List<string> positivePreflight = positiveEngine.CollectPreflightMessages();
        Assert(positivePreflight.Any(message => message.Contains("硬约束") && message.Contains("有效座位只有 1")
                && message.Contains("无法同时满足")),
            "正向自定义条件硬约束缺少容量冲突预检：" + string.Join(" | ", positivePreflight));
        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [positive] };
        List<string> positiveDiagnosis = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(positiveDiagnosis.Any(message => message.Contains("确定无法同时满足")
                && message.Contains("有效座位只有 1")),
            "正向自定义条件硬约束诊断缺少容量冲突：" + string.Join(" | ", positiveDiagnosis));

        SeatingRule negative = MakeCustom(RulePolarity.Negative);
        var negativeEngine = new RuleEngine(room, students, [negative]);
        List<string> negativePreflight = negativeEngine.CollectPreflightMessages();
        Assert(negativePreflight.Any(message => message.Contains("硬约束") && message.Contains("有效座位只有 3")
                && message.Contains("无法同时满足")),
            "反向自定义条件硬约束缺少容量冲突预检：" + string.Join(" | ", negativePreflight));
        cls.Rules = [negative];
        List<string> negativeDiagnosis = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(negativeDiagnosis.Any(message => message.Contains("确定无法同时满足")
                && message.Contains("有效座位只有 3")),
            "反向自定义条件硬约束诊断缺少容量冲突：" + string.Join(" | ", negativeDiagnosis));

        // 软 AND 规则组的启用子规则不是独立顶层规则，但其容量冲突仍应出现在预检中。
        var groupRoom = new Classroom(2, 1);
        Student a = Student("ga", "甲");
        Student b = Student("gb", "乙");
        List<Student> groupStudents = [a, b];
        SeatingRule child = new SeatingRule(RuleType.MustInSeatRange, "组内子规则容量")
        {
            Id = "r19-child-range",
            Usage = RuleUsage.SubRuleOnly,
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["ga", "gb"],
            Priority = RulePriority.Medium,
            SeatRange = SeatRangeType.SingleSeat,
            SeatRangeValue = "1,1"
        };
        SeatingRule group = new SeatingRule(RuleType.CompositeAnd, "软规则组")
        {
            Id = "r19-soft-group",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = ["r19-child-range"],
            Priority = RulePriority.Medium
        };
        var groupEngine = new RuleEngine(groupRoom, groupStudents, [child, group]);
        List<string> groupPreflight = groupEngine.CollectPreflightMessages();
        Assert(groupPreflight.Any(message => message.Contains("软约束或非必经分支")
                && message.Contains("有效座位只有 1")),
            "软规则组子规则缺少容量预检：" + string.Join(" | ", groupPreflight));
        var groupCls = new ClassGroup { Classroom = groupRoom, Students = [.. groupStudents], Rules = [child, group] };
        List<string> groupDiagnosis = SeatingDiagnosis.Build(new SeatingResult(), groupCls, false);
        Assert(groupDiagnosis.Any(message => message.Contains("有效座位只有 1")
                && message.Contains("偏好冲突")),
            "软规则组子规则诊断缺少容量偏好冲突：" + string.Join(" | ", groupDiagnosis));
    }

    private static void InvalidCustomConditionReportedAcrossPlaces()
    {
        var room = new Classroom(2, 2);
        Student a = Student("a", "甲"); a.Grade = 90;
        Student b = Student("b", "乙"); b.Grade = 70;
        List<Student> students = [a, b];
        room.Seats[0, 0].Student = a;
        room.Seats[1, 1].Student = b;
        SeatingRule rule = new SeatingRule(RuleType.Custom, "坏条件")
        {
            Id = "r19-bad-custom",
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >=",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Hard
        };
        var engine = new RuleEngine(room, students, [rule]);
        Assert(engine.IsScoredRule(rule), "无法解析的自定义条件仍应参与评分并失败关闭");
        Assert(!engine.EvaluateRule(rule), "无法解析的自定义条件不应被静默判为满足");
        RuleAnalysis analysis = engine.AnalyzeRule(rule);
        Assert(analysis.IsScored && !analysis.IsSatisfied && engine.GetRulePenalty(rule) > 0,
            "无法解析的自定义条件分析未标记违规");
        string reason = engine.DescribeInvalidRule(rule);
        Assert(!string.IsNullOrEmpty(reason) && reason.Contains("自定义条件无法解析"),
            "DescribeInvalidRule 未给出自定义条件解析失败原因：" + reason);
        List<string> preflight = engine.CollectPreflightMessages();
        Assert(preflight.Any(message => message.Contains("自定义条件无法解析")),
            "预检未提示自定义条件无法解析：" + string.Join(" | ", preflight));
        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [rule] };
        List<string> diagnosis = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
        Assert(diagnosis.Any(message => message.Contains("自定义条件")),
            "诊断未提示自定义条件无法解析：" + string.Join(" | ", diagnosis));
    }

    private static void DiagnosisDistanceUsesLegacyPairExplicitIds()
    {
        var cls = new ClassGroup { Classroom = new Classroom(3, 2) };
        foreach (string id in new[] { "a", "b", "c", "d" })
            cls.Students.Add(Student(id, "学生" + id));
        SeatingRule Make(RuleType type, string name, string[] ids, int distance)
        {
            var rule = new SeatingRule(type, name)
            {
                Priority = RulePriority.Hard,
                StudentSelector = StudentSelectorType.All,
                StudentIds = [.. ids],
                PairAllRequired = true
            };
            rule.SetParam(SeatingRule.ParamKeys.Distance, distance.ToString());
            return rule;
        }
        SeatingRule lower = Make(RuleType.DistanceAtLeast, "甲乙远离", ["a", "b"], 5);
        SeatingRule upperOther = Make(RuleType.DistanceAtMost, "丙丁靠近", ["c", "d"], 3);
        cls.Rules = [lower, upperOther];
        List<string> messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(!messages.Any(message => message.Contains("不存在同时满足的座位组合")),
            "旧版全员+不同显式名单的距离规则被误判为同一组矛盾：" + string.Join(" | ", messages));

        SeatingRule upperSame = Make(RuleType.DistanceAtMost, "甲乙靠近", ["a", "b"], 3);
        cls.Rules = [lower, upperSame];
        messages = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(messages.Any(message => message.Contains("距离下限 5") && message.Contains("不存在同时满足的座位组合")),
            "旧版全员+相同显式名单的距离规则矛盾未被诊断：" + string.Join(" | ", messages));
    }

    private static void PairFeasibilityClampsZeroDistanceBound()
    {
        var room = new Classroom(2, 2);
        Student a = Student("a", "甲");
        Student b = Student("b", "乙");
        List<Student> students = [a, b];
        SeatingRule fixedA = new SeatingRule(RuleType.FixedPosition, "甲固定")
        {
            Id = "r19-fixed-a",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 0
        };
        SeatingRule fixedB = new SeatingRule(RuleType.FixedPosition, "乙固定")
        {
            Id = "r19-fixed-b",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b"],
            Priority = RulePriority.Hard,
            TargetRow = 0,
            TargetColumn = 1
        };
        SeatingRule atMostZero = new SeatingRule(RuleType.DistanceAtMost, "距离上限0钳制为1")
        {
            Id = "r19-atmost-zero",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a", "b"],
            Priority = RulePriority.Hard
        };
        atMostZero.SetParam(SeatingRule.ParamKeys.Distance, "0");
        var solver = new SeatingSolver(room, students, [fixedA, fixedB, atMostZero])
        {
            MaxSeconds = 1,
            Strength = SolveStrength.Low,
            Seed = 20261219
        };
        SeatingResult result = solver.Solve();
        Assert(!result.PreflightMessages.Any(message => message.Contains("不存在任何可行组合")),
            "DistanceAtMost=0 按钳制为 1 可行，不应误报成对预检不可行：" + string.Join(" | ", result.PreflightMessages));
        Assert(result.IsSuccess, "相邻固定座位应满足钳制后的距离上限硬约束：" + result.Message);
        var engine = new RuleEngine(room, students, [fixedA, fixedB, atMostZero]);
        Assert(engine.EvaluateRule(atMostZero), "距离上限为 0 的规则应按钳制后的 1 格判定满足");
    }

    private static void ChoiceParameterWhitespaceConsistent()
    {
        var room = new Classroom(2, 1);
        Student tall = Student("tall", "高个"); tall.Height = 180;
        Student shortStudent = Student("short", "矮个"); shortStudent.Height = 150;
        List<Student> students = [tall, shortStudent];
        room.Seats[0, 0].Student = tall;
        room.Seats[1, 0].Student = shortStudent;
        SeatingRule MakeHeight(string direction)
        {
            var rule = new SeatingRule(RuleType.HeightSort, "身高排序")
            {
                Id = "r19-height-" + direction.Trim(),
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Hard
            };
            rule.SetParam(SeatingRule.ParamKeys.Direction, direction);
            return rule;
        }
        SeatingRule padded = MakeHeight(" 降序 ");
        SeatingRule canonical = MakeHeight("降序");
        SeatingRule ascending = MakeHeight("升序");
        Assert(RuleInput.ValidateParams(padded, out string problem),
            "带空白的方向选项应通过参数校验：" + problem);
        Assert(padded.GetSentence(students) == canonical.GetSentence(students)
                && padded.GetSentence(students).Contains("从高到矮"),
            "带空白的方向选项描述未与规范值一致：" + padded.GetSentence(students));
        var paddedEngine = new RuleEngine(room, students, [padded]);
        var canonicalEngine = new RuleEngine(room, students, [canonical]);
        var ascendingEngine = new RuleEngine(room, students, [ascending]);
        Assert(paddedEngine.EvaluateRule(padded), "带空白的“降序”应按降序判定满足（高个在前）");
        Assert(canonicalEngine.EvaluateRule(canonical), "规范“降序”应判定满足");
        Assert(!ascendingEngine.EvaluateRule(ascending), "升序规则在相同布局下应判未满足");
        Assert(Math.Abs(paddedEngine.AnalyzeRule(padded).Deviation
                - canonicalEngine.AnalyzeRule(canonical).Deviation) < 1e-9,
            "带空白选项与规范选项的偏差不一致");

        // 求解器排序链也使用同一去空白选项：空布局应把高个排到前排。
        var solverRoom = new Classroom(2, 1);
        var solver = new SeatingSolver(solverRoom, students, [padded])
        {
            MaxSeconds = 1,
            Strength = SolveStrength.Low,
            Seed = 20261219
        };
        SeatingResult result = solver.Solve();
        var verifyEngine = new RuleEngine(solverRoom, students, [padded]);
        Assert(result.IsSuccess && verifyEngine.EvaluateRule(padded),
            "求解器未按带空白的“降序”选项排出满足布局");

        // 避免遮挡：带空白的“含左右斜后方”必须包含斜后方比较。
        var occRoom = new Classroom(2, 2);
        Student frontTall = Student("ft", "前排高"); frontTall.Height = 190;
        Student frontShort = Student("fs", "前排矮"); frontShort.Height = 150;
        Student back = Student("bk", "后排"); back.Height = 160;
        List<Student> occStudents = [frontTall, frontShort, back];
        occRoom.Seats[0, 0].Student = frontTall;
        occRoom.Seats[0, 1].Student = frontShort;
        occRoom.Seats[1, 1].Student = back;
        SeatingRule MakeOcclusion(string mode)
        {
            var rule = new SeatingRule(RuleType.AvoidOcclusion, "避免遮挡")
            {
                Id = "r19-occ-" + mode.Trim(),
                StudentSelector = StudentSelectorType.All,
                Priority = RulePriority.Medium
            };
            rule.SetParam(SeatingRule.ParamKeys.MaxHeightGap, "10");
            rule.SetParam(SeatingRule.ParamKeys.N, "1");
            rule.SetParam(SeatingRule.ParamKeys.OcclusionMode, mode);
            return rule;
        }
        SeatingRule occPadded = MakeOcclusion(" 含左右斜后方 ");
        SeatingRule occCanonical = MakeOcclusion("含左右斜后方");
        SeatingRule occDefault = MakeOcclusion("仅正后方");
        var occPaddedEngine = new RuleEngine(occRoom, occStudents, [occPadded]);
        var occCanonicalEngine = new RuleEngine(occRoom, occStudents, [occCanonical]);
        var occDefaultEngine = new RuleEngine(occRoom, occStudents, [occDefault]);
        double paddedDeviation = occPaddedEngine.AnalyzeRule(occPadded).Deviation;
        double canonicalDeviation = occCanonicalEngine.AnalyzeRule(occCanonical).Deviation;
        Assert(paddedDeviation > 0 && Math.Abs(paddedDeviation - canonicalDeviation) < 1e-9,
            "带空白的避免遮挡模式偏差与规范值不一致：" + paddedDeviation + " / " + canonicalDeviation);
        Assert(occDefaultEngine.AnalyzeRule(occDefault).Deviation < paddedDeviation,
            "仅正后方模式不应把斜后方高个计入遮挡");
        Assert(occPadded.GetSentence(occStudents).Contains("含左右斜后方")
                && !occPadded.GetSentence(occStudents).Contains(" 含左右斜后方"),
            "避免遮挡描述未去掉选项首尾空白：" + occPadded.GetSentence(occStudents));

        // 历史边/角选项描述同样去空白。
        SeatingRule edgeRule = new SeatingRule(RuleType.SameEdgeAsPrev, "历史边")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["tall"]
        };
        RuleDefaults.Apply(edgeRule);
        edgeRule.SetParam(SeatingRule.ParamKeys.Edges, " 右边 ");
        Assert(RuleInput.ValidateParams(edgeRule, out string edgeProblem),
            "带空白的边选项应通过参数校验：" + edgeProblem);
        string edgeSentence = edgeRule.GetSentence(students);
        Assert(edgeSentence.Contains("· 右边") && !edgeSentence.Contains(" 右边 "),
            "历史边选项描述未去掉首尾空白：" + edgeSentence);
        SeatingRule cornerRule = new SeatingRule(RuleType.SameCornerAsPrev, "历史角")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["tall"]
        };
        RuleDefaults.Apply(cornerRule);
        cornerRule.SetParam(SeatingRule.ParamKeys.Corners, " 左上 ");
        Assert(RuleInput.ValidateParams(cornerRule, out string cornerProblem),
            "带空白的角选项应通过参数校验：" + cornerProblem);
        string cornerSentence = cornerRule.GetSentence(students);
        Assert(cornerSentence.Contains("· 左上") && !cornerSentence.Contains(" 左上 "),
            "历史角选项描述未去掉首尾空白：" + cornerSentence);
    }

    private static void CleanedInvalidReferencesWarnConsistently()
    {
        var room = new Classroom(2, 1);
        Student a = Student("a", "甲");
        Student b = Student("b", "乙");
        List<Student> students = [a, b];
        room.Seats[0, 0].Student = a;
        room.Seats[1, 0].Student = b;

        // 全员+显式名单在加载时被清成空名单并留下标记：引擎失败关闭，预检/诊断/无效原因都提示。
        SeatingRule cleanedAll = new SeatingRule(RuleType.SameRowRequired, "清理后空名单")
        {
            Id = "r19-cleaned-all",
            StudentSelector = StudentSelectorType.All,
            StudentIds = [],
            HasInvalidStudentReferences = true,
            Priority = RulePriority.Hard,
            PairAllRequired = true
        };
        var engine = new RuleEngine(room, students, [cleanedAll]);
        Assert(engine.IsScoredRule(cleanedAll) && !engine.EvaluateRule(cleanedAll),
            "清理过引用的全员显式名单规则未失败关闭");
        Assert(engine.DescribeInvalidRule(cleanedAll) != null,
            "清理过引用的全员显式名单规则未被 DescribeInvalidRule 标为无效");
        List<string> preflight = engine.CollectPreflightMessages();
        Assert(preflight.Any(message => message.Contains("显式名单") && message.Contains("未满足")),
            "清理成空名单后预检缺少未满足提示：" + string.Join(" | ", preflight));
        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [cleanedAll] };
        List<string> diagnosis = SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false);
        Assert(diagnosis.Any(message => message.Contains("显式名单") && message.Contains("无效")),
            "清理成空名单后诊断缺少无效引用提示：" + string.Join(" | ", diagnosis));

        // 全员排除的无效引用只作为已忽略排除项，不应标记为无效规则。
        SeatingRule exceptRule = new SeatingRule(RuleType.MustBeFrontRow, "排除清理")
        {
            Id = "r19-cleaned-except",
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["a"],
            HasInvalidStudentReferences = true,
            Priority = RulePriority.Hard
        };
        exceptRule.SetParam(SeatingRule.ParamKeys.N, "1");
        var exceptEngine = new RuleEngine(room, students, [exceptRule]);
        Assert(exceptEngine.DescribeInvalidRule(exceptRule) == null,
            "全员排除选择器的无效排除项不应把规则标为无效");
        List<string> exceptPreflight = exceptEngine.CollectPreflightMessages();
        Assert(exceptPreflight.Any(message => message.Contains("排除名单") && message.Contains("已忽略")),
            "全员排除清理标记缺少预检已忽略提示：" + string.Join(" | ", exceptPreflight));
        cls.Rules = [exceptRule];
        List<string> exceptDiagnosis = SeatingDiagnosis.Build(new SeatingResult(), cls, false);
        Assert(exceptDiagnosis.Any(message => message.Contains("排除名单") && message.Contains("已忽略")),
            "全员排除清理标记缺少诊断已忽略提示：" + string.Join(" | ", exceptDiagnosis));

        // 载入清理提示应区分失败关闭与已忽略排除项。
        string path = TempFile("r19-cleaned-refs.seat");
        var saveCls = new ClassGroup { Name = "清理引用班", Classroom = room };
        saveCls.Students.Add(a);
        saveCls.Students.Add(b);
        SeatingRule loadRule = new SeatingRule(RuleType.MustBeFrontRow, "载入排除清理")
        {
            Id = "r19-load-except",
            StudentSelector = StudentSelectorType.AllExcept,
            StudentIds = ["ghost", "a"],
            Priority = RulePriority.Hard
        };
        loadRule.SetParam(SeatingRule.ParamKeys.N, "1");
        saveCls.Rules.Add(loadRule);
        ClassFileService.Save(saveCls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Count == 1 && loaded.Rules[0].HasInvalidStudentReferences
                && loaded.Rules[0].StudentIds.Count == 1 && loaded.Rules[0].StudentIds[0] == "a",
            "载入清理未按预期移除无效排除项");
        Assert(loaded.LoadWarnings.Any(warning => warning.Contains("无效排除项已忽略"))
                && !loaded.LoadWarnings.Any(warning => warning.Contains("将按未满足处理")),
            "载入清理排除项提示仍声称按未满足处理：" + string.Join(" | ", loaded.LoadWarnings));
    }

    private static void CustomFrontBackRangeVersusSortDiagnosis()
    {
        var room = new Classroom(2, 2);
        Student a = Student("a", "甲"); a.Grade = 90;
        Student b = Student("b", "乙"); b.Grade = 70;
        List<Student> students = [a, b];
        SeatingRule sort = new SeatingRule(RuleType.VisionPriority, "视力排序")
        {
            Id = "r20-range-sort",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        SeatingRule CustomRange(string id, string name, SeatRangeType range,
            RulePolarity polarity, RulePriority priority)
        {
            return new SeatingRule(RuleType.Custom, name)
            {
                Id = id,
                StudentSelector = StudentSelectorType.ByCustom,
                StudentSelectorValue = "Grade >= 60",
                SeatRange = range,
                SeatRangeValue = "1",
                Polarity = polarity,
                Priority = priority
            };
        }
        var result = new SeatingResult
        {
            IsSuccess = true,
            SoftConstraintsSatisfied = 0,
            SoftConstraintsTotal = 1,
            Violations = [new RuleViolation { RuleId = sort.Id, RuleName = sort.Name }]
        };
        var cls = new ClassGroup { Classroom = room, Students = [.. students] };
        bool HasRangeSortConflict(List<string> messages)
        {
            return messages.Any(message => message.Contains("是硬约束")
                && message.Contains("排序规则只能尽量接近"));
        }

        SeatingRule front = CustomRange("r20-front", "自定义前排", SeatRangeType.FrontRows,
            RulePolarity.Positive, RulePriority.Hard);
        cls.Rules = [front, sort];
        List<string> frontMessages = SeatingDiagnosis.Build(result, cls, false);
        Assert(HasRangeSortConflict(frontMessages)
                && frontMessages.Any(message => message.Contains("自定义前排") && message.Contains("视力排序")),
            "自定义条件正向硬性前排未纳入排序矛盾诊断：" + string.Join(" | ", frontMessages));

        SeatingRule back = CustomRange("r20-back", "自定义后排", SeatRangeType.BackRows,
            RulePolarity.Positive, RulePriority.Hard);
        cls.Rules = [back, sort];
        List<string> backMessages = SeatingDiagnosis.Build(result, cls, false);
        Assert(HasRangeSortConflict(backMessages)
                && backMessages.Any(message => message.Contains("自定义后排") && message.Contains("视力排序")),
            "自定义条件正向硬性后排未纳入排序矛盾诊断：" + string.Join(" | ", backMessages));

        SeatingRule soft = CustomRange("r20-soft", "软自定义前排", SeatRangeType.FrontRows,
            RulePolarity.Positive, RulePriority.Medium);
        cls.Rules = [soft, sort];
        List<string> softMessages = SeatingDiagnosis.Build(result, cls, false);
        Assert(!HasRangeSortConflict(softMessages),
            "软自定义条件前排规则不应被误报为硬约束与排序矛盾：" + string.Join(" | ", softMessages));

        SeatingRule negative = CustomRange("r20-neg", "反向自定义前排", SeatRangeType.FrontRows,
            RulePolarity.Negative, RulePriority.Hard);
        cls.Rules = [negative, sort];
        List<string> negativeMessages = SeatingDiagnosis.Build(result, cls, false);
        Assert(!HasRangeSortConflict(negativeMessages),
            "反向自定义条件（禁止在前排）不应被误报为固定前排与排序矛盾："
            + string.Join(" | ", negativeMessages));

        SeatingRule left = CustomRange("r20-left", "自定义左区", SeatRangeType.LeftColumns,
            RulePolarity.Positive, RulePriority.Hard);
        cls.Rules = [left, sort];
        List<string> leftMessages = SeatingDiagnosis.Build(result, cls, false);
        Assert(!HasRangeSortConflict(leftMessages),
            "非前/后排的自定义硬范围不应触发排序矛盾提示：" + string.Join(" | ", leftMessages));

        SeatingRule standard = new SeatingRule(RuleType.MustBeFrontRow, "标准前排")
        {
            Id = "r20-std-front",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Hard
        };
        standard.SetParam(SeatingRule.ParamKeys.N, "1");
        cls.Rules = [standard, sort];
        List<string> standardMessages = SeatingDiagnosis.Build(result, cls, false);
        Assert(HasRangeSortConflict(standardMessages),
            "标准前排硬约束与排序矛盾提示出现回归：" + string.Join(" | ", standardMessages));
    }

    private static void FixedPositionMissingCoordsDescribePlaceholder()
    {
        var room = new Classroom(2, 2);
        Student a = Student("a", "甲");
        List<Student> students = [a];
        var missing = new SeatingRule
        {
            RuleType = RuleType.FixedPosition,
            Name = "缺少坐标固定",
            Id = "r20-fixed-missing",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard
        };
        string missingSentence = missing.GetSentence(students);
        Assert(missingSentence.Contains("未指定座位")
                && !missingSentence.Contains("第0排") && !missingSentence.Contains("第0列")
                && !missingSentence.Contains("第 0 排") && !missingSentence.Contains("第 0 列"),
            "缺少行列参数的固定座位描述仍显示 0 坐标：" + missingSentence);

        var partial = new SeatingRule
        {
            RuleType = RuleType.FixedPosition,
            Name = "仅填排号固定",
            Id = "r20-fixed-partial",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Priority = RulePriority.Hard
        };
        partial.SetParam(SeatingRule.ParamKeys.Row, "2");
        string partialSentence = partial.GetSentence(students);
        Assert(partialSentence.Contains("未指定座位") && !partialSentence.Contains("第2排第0列"),
            "仅填写排号的固定座位描述未明确占位：" + partialSentence);

        partial.SetParam(SeatingRule.ParamKeys.Column, "3");
        string validSentence = partial.GetSentence(students);
        Assert(validSentence.Contains("第2排第3列") && !validSentence.Contains("未指定座位"),
            "完整坐标的固定座位描述未保持 1 起显示：" + validSentence);

        var cls = new ClassGroup { Classroom = room, Students = [.. students], Rules = [missing] };
        string diagnosis = string.Join(" | ", SeatingDiagnosis.Build(new SeatingResult(), cls, false));
        string preflight = string.Join(" | ",
            new RuleEngine(room, students, [missing]).CollectPreflightMessages());
        Assert(diagnosis.Contains("未指定有效的排号或列号") && preflight.Contains("未指定有效的排号或列号")
                && !diagnosis.Contains("第0排") && !preflight.Contains("第0排"),
            "缺少坐标固定座位的预检/诊断坐标占位不一致：" + diagnosis + " || " + preflight);
    }

    private static void SortIncrementalSameRowFastPathMatchesFull()
    {
        var room = new Classroom(3, 2);
        List<Student> students = [];
        for (int i = 0; i < 6; i++)
        {
            Student student = Student("rs" + i, "排序" + i);
            student.Vision = 4.0 + ((i * 3) % 5) * 0.1;
            student.Height = 150 + ((i * 5) % 7) * 10;
            students.Add(student);
            room.Seats[i / 2, i % 2].Student = student;
        }
        SeatingRule vision = new SeatingRule(RuleType.VisionPriority, "视力排序")
        {
            Id = "r20-sort-vision",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        SeatingRule height = new SeatingRule(RuleType.HeightSort, "身高排序")
        {
            Id = "r20-sort-height",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low
        };
        List<SeatingRule> rules = [vision, height];
        var engine = new RuleEngine(room, students, rules);
        engine.BeginSolveSelectionCache();
        try
        {
            double[] penalties = new double[4];
            int[] violations = new int[4];
            double[] sums = new double[4];
            double[] worst = new double[4];
            engine.FastEvaluateByPriority(penalties, violations, sums, worst);
            void AssertMatchesFresh(string context)
            {
                ObjectiveVector actual = engine.EvaluateObjective();
                var reference = new RuleEngine(room, students, rules);
                ObjectiveVector expected = reference.EvaluateObjective();
                AssertObjectiveEqual(actual, expected, context);
            }

            Seat sameRowA = room.Seats[0, 0];
            Seat sameRowB = room.Seats[0, 1];
            (sameRowA.Student, sameRowB.Student) = (sameRowB.Student, sameRowA.Student);
            engine.NotifySeatChange(sameRowA, sameRowB);
            AssertMatchesFresh("排序增量同排交换快速路径");

            Seat nextRowA = room.Seats[0, 0];
            Seat nextRowB = room.Seats[1, 0];
            (nextRowA.Student, nextRowB.Student) = (nextRowB.Student, nextRowA.Student);
            engine.NotifySeatChange(nextRowA, nextRowB);
            AssertMatchesFresh("排序增量跨排交换重算");
        }
        finally
        {
            engine.EndSolveSelectionCache();
        }
    }

    private static void AccessibilityKeyboardAndTextConsistency()
    {
        Assert(InteractionPolicy.IsContextMenuKey(true, false, false)
            && InteractionPolicy.IsContextMenuKey(false, true, true)
            && !InteractionPolicy.IsContextMenuKey(false, true, false)
            && !InteractionPolicy.IsContextMenuKey(false, false, true)
            && !InteractionPolicy.IsContextMenuKey(false, false, false),
            "菜单键/Shift+F10 判定不一致：只有 Application 或 F10+Shift 才应打开上下文菜单");
        Assert(WorkflowText.StudentItemHelp.Contains("Shift+F10")
            && WorkflowText.StudentItemHelp.Contains("菜单键")
            && WorkflowText.RuleItemHelp.Contains("Enter")
            && WorkflowText.RuleItemHelp.Contains("Shift+F10")
            && WorkflowText.RuleItemHelp.Contains("菜单键")
            && WorkflowText.FolderItemHelp.Contains("Enter")
            && WorkflowText.FolderItemHelp.Contains("Shift+F10")
            && WorkflowText.FolderItemHelp.Contains("菜单键"),
            "学生/规则/规则架列表的读屏帮助未统一说明 Enter、Shift+F10 或菜单键");
        Assert(WorkflowText.SnapshotHint.Contains("菜单键")
            && WorkflowText.SnapshotItemHelp.Contains("Shift+F10")
            && WorkflowText.SnapshotItemHelp.Contains("菜单键")
            && WorkflowText.SnapshotItemHelpText(true).Contains("菜单键")
            && WorkflowText.AboutHelpText().Contains("菜单键")
            && WorkflowText.RulesEmptyHint(false).Contains("菜单键"),
            "快照提示、帮助或规则空状态未与菜单键/Shift+F10 入口保持一致");
        Assert(WorkflowText.RuleEnableCheckName("甲") == "启用规则：甲"
            && WorkflowText.RulePickCheckName("乙") == "多选规则：乙"
            && WorkflowText.RuleCollapseButtonName(true) == "展开子规则"
            && WorkflowText.RuleCollapseButtonName(false) == "收起子规则"
            && WorkflowText.FolderCollapseButtonName(true) == "展开规则架"
            && WorkflowText.FolderCollapseButtonName(false) == "收起规则架"
            && WorkflowText.SortHeaderName("姓名") == "按“姓名”排序"
            && WorkflowText.SnapshotSortDirectionName(true) == "切换快照排序方向，当前降序"
            && WorkflowText.SnapshotSortDirectionName(false) == "切换快照排序方向，当前升序"
            && WorkflowText.StudentSortDirectionName(true) == "切换排序方向，当前升序"
            && WorkflowText.StudentSortDirectionName(false) == "切换排序方向，当前降序"
            && WorkflowText.SeatPickerButtonName(2, 3) == "第 2 排第 3 列",
            "复选框/折叠/排序/座位选择按钮的读屏名称不一致");
    }

    private static void SeatInteractionTextAndImportPlanConsistency()
    {
        // 座位图提示须覆盖左键/拖动/右键/方向键，且各只读状态不得继续宣传可交换或右键菜单。
        Assert(WorkflowText.SeatingChartHint.Contains("拖动") && WorkflowText.SeatingChartHint.Contains("方向键")
            && WorkflowText.SeatingChartHint.Contains("右键"),
            "座位图默认提示缺少拖动/方向键/右键说明：" + WorkflowText.SeatingChartHint);
        string normalActive = WorkflowText.SeatInteractionHint(true, true, false, false, false, false);
        string normalEmpty = WorkflowText.SeatInteractionHint(true, false, false, false, false, false);
        string normalInactive = WorkflowText.SeatInteractionHint(false, false, false, false, false, false);
        string inactiveResidual = WorkflowText.SeatInteractionHint(false, true, false, false, false, false);
        string fixedHint = WorkflowText.SeatInteractionHint(true, true, true, false, false, false);
        string previewHint = WorkflowText.SeatInteractionHint(true, true, false, false, true, false);
        string arrangingHint = WorkflowText.SeatInteractionHint(true, true, false, true, false, false);
        string presentationHint = WorkflowText.SeatInteractionHint(true, true, false, false, false, true);
        Assert(normalActive.Contains("Shift+F10") && normalActive.Contains("编辑信息") && normalActive.Contains("拖动"),
            "可用座位的读屏提示应说明拖动与菜单入口：" + normalActive);
        Assert(normalEmpty.Contains("安排学生") && normalEmpty.Contains("停用座位")
            && !normalEmpty.Contains("编辑信息"),
            "空座提示不应宣传不存在的编辑信息操作：" + normalEmpty);
        Assert(normalInactive.Contains("启用该座位") && !normalInactive.Contains("安排学生")
            && !normalInactive.Contains("停用座位") && !normalInactive.Contains("编辑信息"),
            "停用空座提示应只说明可用菜单项：" + normalInactive);
        Assert(inactiveResidual.Contains("清空该座位") && inactiveResidual.Contains("启用该座位")
            && !inactiveResidual.Contains("安排学生"),
            "停用且有残留学生的提示应说明清空或启用：" + inactiveResidual);
        Assert(fixedHint.Contains("固定") && fixedHint.Contains("取消固定前不能交换"),
            "固定位置学生的提示应说明交换被阻止：" + fixedHint);
        Assert(previewHint.Contains("只读") && !previewHint.Contains("右键、Shift+F10")
            && arrangingHint.Contains("只读") && arrangingHint.Contains("请稍候")
            && presentationHint.Contains("只读") && presentationHint.Contains("Esc"),
            "预览/排座中/演示模式的座位提示未与只读范围一致");
        Assert(previewHint != normalActive && arrangingHint != normalActive && presentationHint != normalActive,
            "只读状态提示不应与正常编辑提示相同");
        Assert(WorkflowText.SeatingPreviewHint.Contains("仅供查看")
            && WorkflowText.SeatingArrangingHint.Contains("只读")
            && WorkflowText.SeatingPresentationHint.Contains("Esc"),
            "座位图下方只读提示文案不一致");
        Assert(WorkflowText.SeatingSelectedHint(2, 3, "甲").Contains("第 2 排第 3 列（甲）")
            && WorkflowText.SeatingSelectedHint(1, 1, "空座").Contains("第 1 排第 1 列（空座）"),
            "选中座位提示格式不一致：" + WorkflowText.SeatingSelectedHint(1, 1, "空座"));
        Assert(WorkflowText.SeatDropOutsideStatus.Contains("未落在座位上")
            && WorkflowText.SeatDropInactiveStatus.Contains("已停用")
            && WorkflowText.SeatDropEmptyStatus.Contains("空座")
            && WorkflowText.SeatDragFixedStatus.Contains("固定"),
            "拖拽无效目标/停用/空座/固定提示不明确");
        Assert(WorkflowText.SnapshotItemHelpText(true).Contains("F2")
            && WorkflowText.SnapshotItemHelpText(true).Contains("Delete")
            && !WorkflowText.SnapshotItemHelpText(false).Contains("F2")
            && WorkflowText.SnapshotItemHelpText(false).Contains("排座"),
            "快照项读屏帮助文本与排座中可编辑范围不一致");

        // 交互状态判断：拖拽/右键在排座中、预览、演示下均不可用；停用座位仍可打开菜单启用。
        Assert(!InteractionPolicy.CanStartSeatDrag(true, true, false, false)
            && !InteractionPolicy.CanStartSeatDrag(true, false, true, false)
            && !InteractionPolicy.CanStartSeatDrag(true, false, false, true)
            && !InteractionPolicy.CanStartSeatDrag(false, false, false, false)
            && InteractionPolicy.CanStartSeatDrag(true, false, false, false),
            "座位拖拽起始条件与排座/预览/演示/停用状态不一致");
        Assert(InteractionPolicy.CanOpenSeatMenu(false, false, false)
            && !InteractionPolicy.CanOpenSeatMenu(true, false, false)
            && !InteractionPolicy.CanOpenSeatMenu(false, true, false)
            && !InteractionPolicy.CanOpenSeatMenu(false, false, true),
            "座位菜单可用性判断不一致");

        // 导入预览主按钮门槛：没有任何新增/覆盖动作时不可导入，避免确认后才提示无事可做。
        Assert(!InteractionPolicy.CanApplyImportPlan(0, 0)
            && !InteractionPolicy.CanApplyImportPlan(-1, 0)
            && InteractionPolicy.CanApplyImportPlan(1, 0)
            && InteractionPolicy.CanApplyImportPlan(0, 2)
            && InteractionPolicy.CanApplyImportPlan(3, 4),
            "导入主按钮门槛判断不一致");
    }

    private static void TypeOnlyCompositeConsumersConsistent()
    {
        var room = new Classroom(1, 1);
        Student a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        List<Student> students = [a];

        var child = new SeatingRule(RuleType.MustBeFrontRow, "甲在前排")
        {
            Id = "type-only-child",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly
        };
        child.SetParam(SeatingRule.ParamKeys.N, "1");
        // 仅设置组合类型、未同步 IsComposite 标志的手工/旧对象：引擎、诊断、目录与编辑器均按规则组处理。
        var group = new SeatingRule(RuleType.CompositeOr, "仅类型或组")
        {
            Id = "type-only-group",
            ChildRuleIds = [child.Id]
        };
        Assert(!group.IsComposite && RuleTree.IsCompositeRule(group),
            "测试前提应为仅设置组合类型而未同步 IsComposite 的对象");
        Assert(group.GetSubjectSentence(students) == "",
            "仅类型组合规则不应带普通规则作用对象主语：" + group.GetSubjectSentence(students));
        string sentence = group.GetSentence(students);
        Assert(!sentence.StartsWith("所有学生", StringComparison.Ordinal)
            && group.GetFriendlyDescription(students).EndsWith("[Or]", StringComparison.Ordinal),
            "仅类型组合规则描述未按规则组与类型运算符显示：" + sentence + " / " + group.GetFriendlyDescription(students));

        var selectorProbe = new SeatingRule(RuleType.CompositeOr, "选择器探针")
        {
            Id = "type-only-selector-probe",
            ChildRuleIds = [child.Id],
            StudentSelector = StudentSelectorType.ByGroup,
            StudentSelectorValue = "不存在的小组"
        };
        Assert(RuleInput.ValidateSelector(selectorProbe, 1, students, out _),
            "仅类型组合规则不应校验普通规则的作用对象选择器");

        var engine = new RuleEngine(room, students, [child, group]);
        engine.EvaluateAllRules(out int hardSat, out int hardTotal, out int softSat, out int softTotal, out _);
        Assert(hardTotal == 0 && softSat == 1 && softTotal == 1,
            "仅类型组合规则顶层统计口径错误：" + hardSat + "/" + hardTotal + " " + softSat + "/" + softTotal);
        List<StatsRuleDisplayEntry> entries = StatsRuleDisplay.Build(engine, [child, group]);
        Assert(entries.Count == 1 && entries[0].Rule == group && entries[0].Scored
            && entries[0].Analysis != null && entries[0].Analysis.IsSatisfied
            && entries[0].Analysis.Description == group.GetFriendlyDescription(students),
            "仅类型组合规则在统计/结果详情中未按规则组正常分析与显示");

        // 诊断判重不得把规则组（含空子规则列表的类型组合）当成两条普通重复规则。
        var emptyA = new SeatingRule(RuleType.CompositeOr, "空组甲") { Id = "empty-type-a" };
        var emptyB = new SeatingRule(RuleType.CompositeOr, "空组乙") { Id = "empty-type-b" };
        var cls = new ClassGroup
        {
            Classroom = room,
            Students = [.. students],
            Rules = [emptyA, emptyB]
        };
        string diagnosis = string.Join(" | ", SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, cls, false));
        Assert(!diagnosis.Contains("判定条件完全相同", StringComparison.Ordinal)
            && diagnosis.Contains("规则组“空组甲”还没有子规则", StringComparison.Ordinal)
            && diagnosis.Contains("规则组“空组乙”还没有子规则", StringComparison.Ordinal),
            "仅类型空规则组被诊断误报为重复普通规则：" + diagnosis);
    }

    private static void CompositeDepthLimitConsistent()
    {
        var room = new Classroom(1, 1);
        Student a = Student("a", "甲");
        room.Seats[0, 0].Student = a;
        List<Student> students = [a];

        static SeatingRule DepthLeaf(string id)
        {
            var leaf = new SeatingRule(RuleType.MustBeFrontRow, "深层叶规则" + id)
            {
                Id = id,
                StudentSelector = StudentSelectorType.Individual,
                StudentIds = ["a"],
                Usage = RuleUsage.SubRuleOnly
            };
            leaf.SetParam(SeatingRule.ParamKeys.N, "1");
            return leaf;
        }

        SeatingRule BuildChain(int compositeLevels, string prefix, List<SeatingRule> rules)
        {
            SeatingRule leaf = DepthLeaf(prefix + "-leaf");
            rules.Add(leaf);
            SeatingRule current = leaf;
            for (int i = compositeLevels - 1; i >= 0; i--)
            {
                var group = new SeatingRule(RuleType.CompositeAnd, prefix + "层" + i)
                {
                    Id = prefix + "-g" + i,
                    IsComposite = true,
                    CompositeOp = CompositeOperator.And,
                    ChildRuleIds = [current.Id],
                    Usage = i == 0 ? RuleUsage.Standalone : RuleUsage.SubRuleOnly
                };
                rules.Add(group);
                current = group;
            }
            return current;
        }

        // 8 层（根深度 0，叶子深度 8）是引擎允许的上限。
        List<SeatingRule> validRules = [];
        SeatingRule validRoot = BuildChain(8, "ok", validRules);
        var validEngine = new RuleEngine(room, students, validRules);
        Assert(validEngine.EvaluateRule(validRoot), "8 层嵌套规则链应正常评价并满足");
        Assert(RuleTree.GetSubtreeMaxDepth(validRules, validRoot) == RuleTree.MaxDepth,
            "8 层规则链的最大子树深度计算错误：" + RuleTree.GetSubtreeMaxDepth(validRules, validRoot));
        Assert(RuleTree.GetMaxAncestorDepth(validRules, "ok-g7") == 7,
            "规则组最大祖先深度计算错误：" + RuleTree.GetMaxAncestorDepth(validRules, "ok-g7"));
        Assert(!validEngine.CollectPreflightMessages().Any(m => m.Contains("嵌套超过", StringComparison.Ordinal)),
            "8 层合规规则链被预检误报嵌套超限");
        var validCls = new ClassGroup
        {
            Classroom = room,
            Students = [.. students],
            Rules = validRules
        };
        Assert(!SeatingDiagnosis.Build(new SeatingResult { IsSuccess = true }, validCls, false)
                .Any(m => m.Contains("嵌套超过", StringComparison.Ordinal)),
            "8 层合规规则链被诊断误报嵌套超限");

        // 编辑校验：在深度 7 的组下再加一个 1 层子组会达到深度 9，超限；加叶子为深度 8，合法。
        var candidateLeaf = new SeatingRule(RuleType.MustBeFrontRow, "候选叶")
        {
            Id = "ok-cand-leaf",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly
        };
        candidateLeaf.SetParam(SeatingRule.ParamKeys.N, "1");
        var candidateGroup = new SeatingRule(RuleType.CompositeAnd, "候选组")
        {
            Id = "ok-cand-group",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [candidateLeaf.Id],
            Usage = RuleUsage.SubRuleOnly
        };
        validRules.Add(candidateLeaf);
        validRules.Add(candidateGroup);
        Assert(RuleTree.WouldExceedMaxDepth(validRules, "ok-g7", false, candidateGroup.Id),
            "编辑校验未识别深度 7 + 1 层候选组将超过 8 层");
        Assert(!RuleTree.WouldExceedMaxDepth(validRules, "ok-g7", false, candidateLeaf.Id),
            "深度 7 组添加叶子恰为 8 层，不应被编辑校验拦截");
        Assert(!RuleTree.WouldExceedMaxDepth(validRules, "ok-g7", true, candidateGroup.Id),
            "本组设为独立生效后从顶层重新计深，不应被误判超限");

        // 9 层：引擎按超过 MaxDepth 的部分未满足失败关闭，预检/诊断/结果详情解释需同步提示。
        List<SeatingRule> deepRules = [];
        SeatingRule deepRoot = BuildChain(9, "deep", deepRules);
        Assert(!new RuleEngine(room, students, deepRules).EvaluateRule(deepRoot),
            "超过 8 层的规则链未被失败关闭为未满足");
        RuleEngine deepEngine = new(room, students, deepRules);
        string preflight = string.Join(" | ", deepEngine.CollectPreflightMessages());
        Assert(preflight.Contains("嵌套超过 " + RuleTree.MaxDepth + " 层", StringComparison.Ordinal)
            && preflight.Contains("精简规则链", StringComparison.Ordinal),
            "超过 8 层规则链缺少预检提示：" + preflight);
        var deepCls = new ClassGroup
        {
            Classroom = room,
            Students = [.. students],
            Rules = deepRules
        };
        string diagnosis = string.Join(" | ", SeatingDiagnosis.Build(new SeatingResult { IsSuccess = false }, deepCls, false));
        Assert(diagnosis.Contains("嵌套超过 " + RuleTree.MaxDepth + " 层", StringComparison.Ordinal)
            && diagnosis.Contains("deep层0", StringComparison.Ordinal),
            "超过 8 层规则链缺少诊断提示：" + diagnosis);
        RuleAnalysis analysis = deepEngine.AnalyzeRule(deepRoot);
        Assert(analysis.IsScored && !analysis.IsSatisfied
            && analysis.Explanation.Contains("过深嵌套", StringComparison.Ordinal),
            "超过 8 层规则链的结果详情解释未说明过深嵌套：" + analysis.Explanation);
    }

    private static void NestedHardAndFixedSeatAndPairPreflight()
    {
        // 多级嵌套硬且：子规则自身是低优先级，仍随硬根作为必经路径锁死固定座位。
        var room = new Classroom(2, 1);
        Student a = Student("a", "矮个甲");
        a.Height = 150;
        Student b = Student("b", "高个乙");
        b.Height = 180;
        var fixedChild = new SeatingRule(RuleType.FixedPosition, "嵌套固定甲后排")
        {
            Id = "nested-fixed",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low,
            TargetRow = 1,
            TargetColumn = 0
        };
        var rowChild = new SeatingRule(RuleType.MustBeFrontRow, "嵌套乙前排")
        {
            Id = "nested-row",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["b"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low
        };
        rowChild.SetParam(SeatingRule.ParamKeys.N, "1");
        var inner = new SeatingRule(RuleType.CompositeAnd, "内层低优先级且")
        {
            Id = "nested-inner",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [fixedChild.Id, rowChild.Id],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low
        };
        var outer = new SeatingRule(RuleType.CompositeAnd, "外层硬且")
        {
            Id = "nested-outer",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [inner.Id],
            Priority = RulePriority.Hard
        };
        var heightSort = new SeatingRule(RuleType.HeightSort, "矮个优先")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        var solver = new SeatingSolver(room, [a, b], [fixedChild, rowChild, inner, outer, heightSort])
        {
            MaxSeconds = 1,
            Strength = SolveStrength.Low,
            Seed = 20261126
        };
        SeatingResult result = solver.Solve();
        Assert(result.IsSuccess && room.Seats[1, 0].Student?.Id == "a"
            && room.Seats[0, 0].Student?.Id == "b",
            "多级嵌套硬且中的固定座位未锁死或子规则优先级影响了根组强度，实际布局=" + FlattenLayout(room));
        Assert(new RuleEngine(room, [a, b], [fixedChild, rowChild, inner, outer]).EvaluateRule(outer),
            "多级嵌套硬且最终未满足");

        // 多级嵌套硬且中的成对硬规则：固定座位导致关系不可行时，求解预检仍须预警。
        var pairRoom = new Classroom(1, 4);
        Student pa = Student("pa", "甲");
        Student pb = Student("pb", "乙");
        var fixedA = new SeatingRule(RuleType.FixedPosition, "嵌套固定甲")
        {
            Id = "nested-pair-fixed-a",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["pa"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low,
            TargetRow = 0,
            TargetColumn = 0
        };
        var fixedB = new SeatingRule(RuleType.FixedPosition, "嵌套固定乙")
        {
            Id = "nested-pair-fixed-b",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["pb"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low,
            TargetRow = 0,
            TargetColumn = 3
        };
        var pair = new SeatingRule(RuleType.DeskmatePair, "嵌套成对硬规则")
        {
            Id = "nested-pair",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["pa", "pb"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low
        };
        var pairInner = new SeatingRule(RuleType.CompositeAnd, "内层成对且")
        {
            Id = "nested-pair-inner",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [fixedA.Id, fixedB.Id, pair.Id],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Low
        };
        var pairOuter = new SeatingRule(RuleType.CompositeAnd, "外层成对硬且")
        {
            Id = "nested-pair-outer",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [pairInner.Id],
            Priority = RulePriority.Hard
        };
        var pairSolver = new SeatingSolver(pairRoom, [pa, pb], [fixedA, fixedB, pair, pairInner, pairOuter])
        {
            MaxSeconds = 1,
            Strength = SolveStrength.Low,
            Seed = 20261126
        };
        SeatingResult pairResult = pairSolver.Solve();
        Assert(pairResult.PreflightMessages.Any(m => m.Contains("嵌套成对硬规则", StringComparison.Ordinal)
                && m.Contains("不存在任何可行组合", StringComparison.Ordinal)),
            "多级嵌套硬且中的成对硬约束未在求解预检预警");
    }

    private static void NestedCompositeUsesOnlyRootPriority()
    {
        var room = new Classroom(2, 1);
        Student a = Student("a", "甲");
        room.Seats[1, 0].Student = a;
        var leaf = new SeatingRule(RuleType.MustBeFrontRow, "甲前排")
        {
            Id = "nested-priority-leaf",
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = ["a"],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard
        };
        leaf.SetParam(SeatingRule.ParamKeys.N, "1");
        var inner = new SeatingRule(RuleType.CompositeAnd, "内层硬组")
        {
            Id = "nested-priority-inner",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [leaf.Id],
            Usage = RuleUsage.SubRuleOnly,
            Priority = RulePriority.Hard
        };
        var root = new SeatingRule(RuleType.CompositeAnd, "外层低优先级组")
        {
            Id = "nested-priority-root",
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [inner.Id],
            Priority = RulePriority.Low
        };
        var engine = new RuleEngine(room, [a], [leaf, inner, root]);
        double penalty = engine.GetRulePenalty(root);
        engine.EvaluateAllRulesDouble(out _, out int hardTotal, out _, out int softTotal, out _);
        Assert(penalty > 0 && penalty < 1000,
            "多级嵌套规则组根罚分被内层/叶子的 Hard 优先级污染：" + penalty);
        Assert(hardTotal == 0 && softTotal == 1,
            "多级嵌套规则组未按最外层根优先级分区：" + hardTotal + "/" + softTotal);
    }

    private static void GlobalUiTextAndShortcutHelpConsistent()
    {
        string help = WorkflowText.AboutHelpText();
        foreach (string key in new[] { "Ctrl+N", "Ctrl+O", "Ctrl+S", "Ctrl+Shift+S", "Ctrl+R", "Ctrl+P",
            "Ctrl+Z", "Ctrl+Y", "F5", "Esc", "Ctrl+T", "Ctrl+W", "Ctrl+Tab", "Ctrl+Shift+Tab",
            "Ctrl+1…7", "Ctrl+F", "F2", "Delete", "Ctrl+A", "Enter" })
            Assert(help.Contains(key), "帮助快捷键列表缺少：" + key);
        Assert(help.Contains("Ctrl+F 聚焦当前页搜索框（学生 / 规则 / 座位图快照 / 设置 / 班级库）"),
            "帮助中的 Ctrl+F 范围未与有搜索框的页面一致：" + help);
        Assert(help.Contains("Ctrl+A 全选当前列表") && help.Contains("快照列表：Enter 恢复")
            && help.Contains("Shift+F10"),
            "帮助未列出学生全选或快照/座位图键盘操作");
        Assert(help.Contains("子规则只随规则组生效") && help.Contains("优先级是唯一的强度控制"),
            "帮助中的规则说明缺失或漂移");
        Assert(help.Contains("Enter 或 F2 编辑选中学生") && help.Contains("最多 8 层")
            && help.Contains("子规则自身优先级仅在独立生效时使用"),
            "帮助未说明学生 Enter 编辑或规则组 8 层/子规则优先级口径");
        Assert(SettingsCatalog.Find("ShowStudentNumber")?.Description.Contains("座位悬停") == true
            && SettingsCatalog.Find("MaxBackups")?.Description.Contains("未保存修改") == true
            && SettingsCatalog.Find("MaxBackups")?.Description.Contains("60 秒") == true,
            "设置描述与实际学号显示/自动备份行为不一致");

        Assert(WorkflowText.NoClassStatus == "请先新建或打开一个班级"
            && WorkflowText.CopyFailedStatus == "复制失败：无法访问剪贴板",
            "无班级/剪贴板失败提示常量不一致");
        Assert(WorkflowText.SnapshotHint.Contains("Enter") && WorkflowText.SnapshotHint.Contains("Ctrl+Z"),
            "快照提示与列表快捷键不一致：" + WorkflowText.SnapshotHint);
        Assert(WorkflowText.SnapshotEmptyHint(true).Contains("筛选条件")
            && WorkflowText.SnapshotEmptyHint(true).Contains("清空搜索")
            && WorkflowText.SnapshotEmptyHint(false).Contains("保存当前布局"),
            "快照空状态提示未区分无快照与筛选无结果");
        Assert(WorkflowText.SettingsEmptyHint().Contains("全部")
            && WorkflowText.SettingsEmptyHint().Contains("关键字"),
            "设置搜索空状态未提示调整关键字或分类");

        Assert(InteractionPolicy.CanUndoRedo(true, false, false)
            && !InteractionPolicy.CanUndoRedo(false, false, false)
            && !InteractionPolicy.CanUndoRedo(true, true, false)
            && !InteractionPolicy.CanUndoRedo(true, false, true),
            "撤销/重做可用性判断与忙碌/排座状态不一致");
    }

    /// <summary>
    /// 端到端主链路（无界面）：新建班级 → 导入名单（重名/空字段/格式容错/覆盖）→ 布局与停用座位 →
    /// 固定/软约束/自定义条件/规则组/规则架/历史快照规则 → 自动排座边界与主求解 → 保存快照 →
    /// 统计口径/复制导出（CSV/HTML/可打印网页）→ 结果对比 → 保存 .seat 重载 → 班级库识别。
    /// </summary>
    private static void EndToEndChainRoundTripAndExports()
    {
        // ---------- 1. 新建班级、班级级设置与名单导入 ----------
        var cls = new ClassGroup { Name = "高一<实验>班", Grade = "高一", Notes = "导入与排座链路" };
        cls.SetSetting(ClassGroup.SettingKeys.AutoSaveSnapshot, false);
        cls.SetSetting(ClassGroup.SettingKeys.MaxSnapshots, 12);
        string csv = "姓名,性别,身高,视力,小组,学号,班干部,成绩,备注,特长\n"
            + "张三,男,162,4.8,第一组,2026001,是,95,\"喜欢,阅读\",阅读\n"
            + "张三,女,,,第二组,2026002,否,,\"重复行\",\n"
            + "李四,女,158,5.0,第一组,2026003,否,88,,\n"
            + "王五,男,999,9.9,第二组,2026004,否,70,身高视力越界,\n"
            + "赵六,,165,abc,第三组,2026005,否,,\n"
            + ",男,170,4.9,第三组,2026007,否,,\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 6 && rows[0].Error == null && rows[5].Error == "缺少姓名",
            "端到端导入应保留 6 行并把缺姓名行标为错误");
        Assert(rows[1].Warnings.Any(w => w.Contains("姓名重复")),
            "批内重名行缺少重复提示：" + string.Join("|", rows[1].Warnings));
        Assert(rows[3].Warnings.Any(w => w.Contains("身高")) && rows[3].Warnings.Any(w => w.Contains("视力"))
            && rows[4].Warnings.Any(w => w.Contains("视力")),
            "非法身高/视力字段缺少警告");
        StudentImportPlan plan = StudentImportPlanner.Build(rows, cls.Students, ImportConflictStrategy.Skip);
        Assert(plan.AddedCount == 4 && plan.SkippedCount == 2,
            "导入计划计数错误：" + plan.AddedCount + "/" + plan.SkippedCount);
        ImportPreviewView preview = ImportPreviewPresenter.Build(plan, ImportPreviewFilter.Issues);
        Assert(preview.TotalCount == 6 && preview.FilteredCount >= 4
            && preview.SummaryText.Contains("新增 4 人"),
            "导入预览与计划计数不一致：" + preview.SummaryText);
        StudentImportPlanner.Apply(plan, cls.Students);
        Assert(cls.Students.Count == 4 && cls.Students.Count(s => s.Name == "张三") == 1,
            "导入应用后学生数量错误或批内重名未跳过");
        Student zhang = cls.Students.Single(s => s.Name == "张三");
        Student li = cls.Students.Single(s => s.Name == "李四");
        Student wang = cls.Students.Single(s => s.Name == "王五");
        Student zhao = cls.Students.Single(s => s.Name == "赵六");
        Assert(zhang.Gender == Gender.Male && zhang.Height == 162
            && Math.Abs(zhang.Vision - 4.8) < 0.001 && zhang.Group == "第一组"
            && zhang.StudentNumber == "2026001" && zhang.IsLeader && zhang.Grade == 95
            && zhang.Notes == "喜欢,阅读" && zhang.CustomProperties.TryGetValue("特长", out string talent)
            && talent == "阅读",
            "首行导入字段/引号备注/自定义属性映射错误");
        Assert(li.Gender == Gender.Female && li.Height == 158 && Math.Abs(li.Vision - 5.0) < 0.001
            && li.Grade == 88 && !li.IsLeader, "李四字段映射错误");
        Assert(wang.Gender == Gender.Male && !wang.HasHeight && !wang.HasVision && wang.Grade == 70,
            "王五越界身高/视力不应写入有效值");
        Assert(!zhao.HasGender && zhao.HasHeight && zhao.Height == 165 && !zhao.HasVision
            && !zhao.HasGrade && zhao.Group == "第三组", "赵六空字段不应被默认值污染");

        List<StudentImportRow> updateRows = StudentImportParser.ParseText("姓名,学号,备注\n李四,2026003,改备注\n");
        StudentImportPlan overwrite = StudentImportPlanner.Build(updateRows, cls.Students,
            ImportConflictStrategy.Overwrite);
        Assert(overwrite.OverwrittenCount == 1, "覆盖策略未命中已有学号");
        StudentImportPlanner.Apply(overwrite, cls.Students);
        Assert(cls.Students.Count == 4 && li.Notes == "改备注" && li.Height == 158
            && Math.Abs(li.Vision - 5.0) < 0.001,
            "导入覆盖不应清空未提供的字段或新增重复学生");

        // ---------- 2. 教室布局、停用座位与历史快照 ----------
        Classroom room = new(3, 4)
        {
            Direction = ClassroomDirection.South,
            PodiumWidth = 2,
            HasDeskmates = true,
            StudentsPerDesk = 2
        };
        room.EnsureDeskmateGroups();
        room.Seats[0, 0].Label = "靠窗";
        room.Seats[0, 0].Student = zhang;
        room.Seats[1, 1].Student = li;
        room.Seats[2, 0].Student = wang;
        room.Seats[2, 1].Student = zhao;
        cls.Classroom = room;
        var oldSnapshot = SeatingSnapshot.FromClassroom(room, "历史布局", SnapshotType.Auto);
        cls.Snapshots.Add(oldSnapshot);
        cls.CurrentSnapshotIndex = -1;
        room.Seats[2, 3].IsActive = false;

        // ---------- 3. 硬/软/自定义/规则组/规则架/历史快照规则 ----------
        var fixedRule = new SeatingRule(RuleType.FixedPosition, "固定李四")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [li.Id],
            Priority = RulePriority.Hard,
            TargetRow = 1,
            TargetColumn = 2
        };
        var rotateRule = new SeatingRule(RuleType.NotSameSeatAsPrev, "张三不坐原位")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [zhang.Id],
            Priority = RulePriority.Medium,
            HistoryCompareCount = 1
        };
        rotateRule.SetParam(SeatingRule.ParamKeys.Count, "1");
        var customRule = new SeatingRule(RuleType.Custom, "优秀坐前排")
        {
            StudentSelector = StudentSelectorType.ByCustom,
            StudentSelectorValue = "Grade >= 90",
            SeatRange = SeatRangeType.FrontRows,
            SeatRangeValue = "1",
            Priority = RulePriority.Medium
        };
        var visionRule = new SeatingRule(RuleType.VisionPriority, "视力优先")
        {
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium,
            FolderId = "folder-soft"
        };
        var childA = new SeatingRule(RuleType.MustBeFrontRow, "王五前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [wang.Id],
            Priority = RulePriority.Medium,
            Usage = RuleUsage.SubRuleOnly
        };
        var childB = new SeatingRule(RuleType.MustBeFrontRow, "赵六前排")
        {
            StudentSelector = StudentSelectorType.Individual,
            StudentIds = [zhao.Id],
            Priority = RulePriority.Medium,
            Usage = RuleUsage.SubRuleOnly
        };
        var groupRule = new SeatingRule(RuleType.CompositeAnd, "前排组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [childA.Id, childB.Id],
            Priority = RulePriority.Medium
        };
        SeatingRule[] allRules = [fixedRule, rotateRule, customRule, visionRule, childA, childB, groupRule];
        foreach (SeatingRule rule in allRules) RuleDefaults.Apply(rule);
        cls.Rules.AddRange(allRules);
        cls.RuleFolders.Add(new RuleFolder { Id = "folder-soft", Name = "软约束", ParentId = "" });

        // ---------- 4. 自动排座（含边界） ----------
        var solver = new SeatingSolver(room, cls.Students, cls.Rules)
        {
            MaxSeconds = 2,
            Seed = 20261219
        };
        solver.SetHistorySnapshots([oldSnapshot]);
        SeatingResult result = solver.Solve();
        Assert(result != null && result.IsSuccess && result.HardConstraintsTotal > 0
            && result.HardConstraintsSatisfied == result.HardConstraintsTotal,
            "端到端主链路固定硬约束求解失败：" + result?.Message);
        Assert(room.Seats[1, 2].Student != null && room.Seats[1, 2].Student.Id == li.Id,
            "硬固定位置规则未把李四放到目标座位");
        Assert(!room.Seats[2, 3].IsActive && room.Seats[2, 3].Student == null,
            "停用座位在求解后被启用或占座");
        HashSet<string> placedIds = [];
        for (int r = 0; r < room.Rows; r++)
        {
            for (int c = 0; c < room.Columns; c++)
            {
                Seat seat = room.Seats[r, c];
                if (seat.Student == null) continue;
                Assert(seat.IsActive, "求解把学生放到了停用座位");
                Assert(placedIds.Add(seat.Student.Id), "求解结果同一学生占用多个座位");
            }
        }
        Assert(placedIds.Count == 4 && placedIds.SetEquals(cls.Students.Select(s => s.Id)),
            "求解结果未完整落座四名学生");

        // 无规则满座、学生多于有效座位、取消令牌三个边界在链路上的表现。
        var fullRoom = new Classroom(2, 2);
        List<Student> fullStudents = [Student("u1", "甲"), Student("u2", "乙"),
            Student("u3", "丙"), Student("u4", "丁")];
        SeatingResult noRule = new SeatingSolver(fullRoom, fullStudents, []).Solve();
        int fullOccupied = 0;
        for (int r = 0; r < fullRoom.Rows; r++)
            for (int c = 0; c < fullRoom.Columns; c++)
                if (fullRoom.Seats[r, c].Student != null) fullOccupied++;
        Assert(noRule != null && noRule.IsSuccess && noRule.StopReason == SolveStopReason.Completed
            && fullOccupied == 4, "无规则满座求解未正常完成落座");

        var tinyRoom = new Classroom(1, 2);
        List<Student> overStudents = [Student("o1", "一"), Student("o2", "二"), Student("o3", "三")];
        tinyRoom.Seats[0, 0].Student = overStudents[0];
        SeatingResult infeasible = new SeatingSolver(tinyRoom, overStudents, []).Solve();
        Assert(infeasible != null && !infeasible.IsSuccess
            && infeasible.StopReason == SolveStopReason.InfeasibleCount
            && tinyRoom.Seats[0, 0].Student == null,
            "学生多于有效座位时应报告 InfeasibleCount 并清理残留座位引用");

        using (CancellationTokenSource cts = new())
        {
            cts.Cancel();
            bool canceled = false;
            try
            {
                new SeatingSolver(new Classroom(2, 2), [Student("c1", "丙")], []).Solve(cts.Token);
            }
            catch (OperationCanceledException)
            {
                canceled = true;
            }
            Assert(canceled, "取消令牌未及时中止求解");
        }

        // ---------- 5. 保存快照 ----------
        SeatingSnapshot saved = SeatingSnapshot.FromClassroom(room, "排座完成", SnapshotType.Generated);
        saved.TotalScore = result.TotalScore;
        saved.HardSatisfied = result.HardConstraintsSatisfied;
        saved.HardTotal = result.HardConstraintsTotal;
        saved.SoftSatisfied = result.SoftConstraintsSatisfied;
        saved.SoftTotal = result.SoftConstraintsTotal;
        saved.Description = result.Message;
        cls.AddSnapshot(saved, 20);
        Assert(cls.Snapshots.Count == 2 && ReferenceEquals(cls.Snapshots[0], saved)
            && ReferenceEquals(cls.Snapshots[1], oldSnapshot) && cls.CurrentSnapshotIndex == 0,
            "快照保存顺序或当前快照索引错误");
        Assert(SeatingSnapshotQuery.MatchesClassroom(saved, room)
            && SeatingSnapshotQuery.SnapshotRestoreUnchanged(saved, room, 0, 0),
            "排座后保存的快照与当前教室不一致");
        Assert(saved.Rows == 3 && saved.Columns == 4 && saved.Direction == ClassroomDirection.South
            && saved.PodiumWidth == 2 && saved.HasDeskmates && saved.StudentsPerDesk == 2
            && saved.InactiveSeats != null && saved.InactiveSeats.Contains(11)
            && saved.Assignments.Count == 4 && saved.DeskmateGroups != null && saved.DeskmateGroups.Count > 0,
            "快照未完整记录布局/停用座位/座位分配/同桌分组");

        // ---------- 6. 统计口径、复制/导出、公平性、结果对比 ----------
        StatsSeatBreakdown breakdown = StatsSeatBreakdown.Build(room, cls.Students);
        SeatOccupancySummary occ = breakdown.Occupancy;
        Assert(occ.StudentCount == 4 && occ.ActiveSeats == 11 && occ.Seated == 4
            && occ.Capacity == 11 && occ.Empty == 7 && occ.Unseated == 0 && occ.InactiveOccupied == 0
            && occ.Capacity - occ.Seated == occ.Empty,
            "端到端统计占用口径错误：" + occ.Seated + "/" + occ.Capacity);
        Assert(breakdown.RowSeated.Sum() == occ.Seated && breakdown.RowCapacity.Sum() == occ.Capacity
            && breakdown.Male == 2 && breakdown.Female == 1 && breakdown.UnknownGender == 1
            && breakdown.Other == 0 && breakdown.VisionCounted == 2 && breakdown.VisionMissing == 2
            && breakdown.HeightCounted == 3 && breakdown.HeightMissing == 1
            && breakdown.HeightBuckets[1] == 1 && breakdown.HeightBuckets[2] == 2
            && breakdown.ListedStudents == 4 && breakdown.GroupTotal["第一组"] == 2
            && breakdown.GroupSeated["第一组"] == 2 && breakdown.GroupTotal["第二组"] == 1
            && breakdown.GroupTotal["第三组"] == 1,
            "统计分布区块与导入/排座数据不一致");
        StudentSeatPair zhangSeat = saved.GetStudentSeat(zhang.Id);
        Assert(zhangSeat != null && StatsSnapshotMetrics.IsActiveAssignment(saved, zhangSeat)
            && StatsSnapshotMetrics.Compute(saved, zhang.Id, null, SnapshotMetricKind.RowNo) == zhangSeat.Row + 1
            && StatsSnapshotMetrics.HasAnyActiveAssignment(saved),
            "跨快照指标未按保存快照的座位计算");
        List<StudentFairness> fairness = FairnessAnalyzer.Analyze(room, cls.Students, [oldSnapshot]);
        Assert(fairness.Count == 4 && fairness.All(f => f.Samples == 1),
            "公平统计未把历史快照中的四名学生计入");
        SnapshotDiff diff = FairnessAnalyzer.Diff(room, cls.Students, oldSnapshot);
        Assert(diff.CurrentSeated == 4 && diff.Added + diff.Moved + diff.Unchanged == 4
            && diff.Removed == 0,
            "快照差异统计与当前已入座/历史记录不一致");
        var previousResult = new SeatingResult
        {
            TotalScore = result.TotalScore + 3,
            HardConstraintsSatisfied = result.HardConstraintsSatisfied,
            HardConstraintsTotal = result.HardConstraintsTotal,
            SoftConstraintsSatisfied = result.SoftConstraintsSatisfied,
            SoftConstraintsTotal = result.SoftConstraintsTotal,
            Seed = 12345,
            ElapsedMilliseconds = 50
        };
        string comparison = ResultComparisonFormatter.Describe(previousResult, result);
        Assert(comparison.Contains("总罚分") && comparison.Contains("降低 3") && comparison.Contains("改善"),
            "结果对比未反映罚分改善：" + comparison);

        List<string> diagnosis = SeatingDiagnosis.Build(result, cls, false);
        string html = SeatingReportHtml.BuildHtml(result, cls, diagnosis);
        string plain = SeatingReportHtml.BuildPlainText(result, cls, diagnosis);
        Assert(html.Contains("排座报告 · 高一&lt;实验&gt;班") && html.Contains("未满足的规则")
            && html.Contains("座位图（红框为违规座位）") && html.Contains("张三") && html.Contains("李四")
            && html.Contains("王五") && html.Contains("赵六")
            && plain.Contains("排座报告 · 高一<实验>班") && plain.Contains("停止原因：")
            && plain.Contains(ResultComparisonFormatter.FormatSeed(result.Seed)),
            "排座报告 HTML/纯文本内容或转义不一致");
        string csvExport = SeatingCsvExporter.BuildCsv(room);
        string[] csvLines = csvExport.Replace("\r\n", "\n").TrimEnd('\n').Split('\n');
        Assert(csvLines.Length == 12 && csvLines[0] == SeatingCsvExporter.Header
            && csvLines.Any(l => l.Contains("张三") && l.Contains("\"喜欢,阅读\""))
            && csvLines.Any(l => l.EndsWith(",空座")),
            "座位 CSV 导出行数/转义/空座标注不一致，实际行数：" + csvLines.Length);
        DateTime exportTime = new(2026, 12, 19, 9, 30, 0);
        string printable = SeatingPrintableHtml.Build(room, cls.Name, cls.Students.Count, cls.Rules.Count, exportTime);
        Assert(printable.Contains("高一&lt;实验&gt;班 · 座位表")
            && printable.Contains("讲台在下方") && printable.Contains("已入座 4/11 人")
            && printable.Contains("学生 4 人 · 规则 " + cls.Rules.Count + " 条")
            && printable.Contains("导出时间 2026-12-19 09:30") && printable.Contains("张三"),
            "可打印座位表的方向/占用/转义/导出时间与统计口径不一致");

        // ---------- 7. 保存 .seat 并重新载入、班级库识别 ----------
        string path = TempFile("e2e-chain.seat");
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.LoadWarnings.Count == 0,
            "正常端到端链路载入产生警告：" + string.Join("|", loaded.LoadWarnings));
        Assert(loaded.Id == cls.Id && loaded.Name == cls.Name && loaded.Grade == cls.Grade
            && loaded.Notes == cls.Notes
            && !loaded.GetSettingBool(ClassGroup.SettingKeys.AutoSaveSnapshot, true)
            && loaded.GetSettingInt(ClassGroup.SettingKeys.MaxSnapshots, 0) == 12,
            "班级信息或班级级设置未完整往返");
        Assert(loaded.Students.Count == 4, "重新载入后学生数量错误");
        Student loadedZhang = loaded.Students.Single(s => s.Name == "张三");
        Student loadedLi = loaded.Students.Single(s => s.Name == "李四");
        Student loadedWang = loaded.Students.Single(s => s.Name == "王五");
        Student loadedZhao = loaded.Students.Single(s => s.Name == "赵六");
        Assert(loadedZhang.Notes == "喜欢,阅读" && loadedZhang.IsLeader
            && loadedZhang.CustomProperties.TryGetValue("特长", out string loadedTalent) && loadedTalent == "阅读"
            && Math.Abs(loadedZhang.Vision - 4.8) < 0.001,
            "学生备注/自定义属性/视力未完整往返");
        Assert(loadedLi.Notes == "改备注" && loadedLi.Height == 158
            && Math.Abs(loadedLi.Vision - 5.0) < 0.001
            && !loadedWang.HasHeight && !loadedWang.HasVision
            && !loadedZhao.HasGender && loadedZhao.Height == 165 && !loadedZhao.HasVision
            && !loadedZhao.HasGrade,
            "覆盖后的字段或空字段在保存/载入后发生漂移");
        Classroom loadedRoom = loaded.Classroom;
        Assert(loadedRoom.Rows == 3 && loadedRoom.Columns == 4
            && loadedRoom.Direction == ClassroomDirection.South && loadedRoom.PodiumWidth == 2
            && loadedRoom.HasDeskmates && loadedRoom.StudentsPerDesk == 2
            && !loadedRoom.Seats[2, 3].IsActive && loadedRoom.Seats[2, 3].Student == null
            && loadedRoom.Seats[0, 0].Label == "靠窗",
            "教室布局/停用座位/座位标签未完整往返");
        Assert(loaded.Snapshots.Count == 2 && loaded.CurrentSnapshotIndex == 0
            && loaded.Snapshots[0].Name == "排座完成" && loaded.Snapshots[0].Type == SnapshotType.Generated
            && loaded.Snapshots[0].Assignments.Count == 4
            && loaded.Snapshots[0].InactiveSeats != null && loaded.Snapshots[0].InactiveSeats.Contains(11)
            && loaded.Snapshots[0].TotalScore == result.TotalScore
            && loaded.Snapshots[0].HardSatisfied == result.HardConstraintsSatisfied
            && SeatingSnapshotQuery.MatchesClassroom(loaded.Snapshots[0], loadedRoom),
            "快照在保存/载入后与保存前不一致");
        Assert(loaded.Rules.Count == cls.Rules.Count && loaded.RuleFolders.Count == 1
            && loaded.RuleFolders[0].Id == "folder-soft" && loaded.RuleFolders[0].Name == "软约束"
            && loaded.Rules.Single(r => r.RuleType == RuleType.VisionPriority).FolderId == "folder-soft",
            "规则/规则架往返不一致");
        SeatingRule loadedGroup = loaded.Rules.Single(r => r.RuleType == RuleType.CompositeAnd);
        Assert(loadedGroup.IsComposite && loadedGroup.ChildRuleIds.Count == 2
            && loadedGroup.ChildRuleIds.All(id => loaded.Rules.Any(r => r.Id == id)),
            "组合规则组往返后子规则引用丢失");
        SeatingRule loadedFixed = loaded.Rules.Single(r => r.RuleType == RuleType.FixedPosition);
        Assert(loadedFixed.TargetRow == 1 && loadedFixed.TargetColumn == 2
            && loadedFixed.StudentIds.SequenceEqual([loadedLi.Id]),
            "固定位置规则往返后坐标或目标学生改变");
        LibraryItem info = ClassLibraryService.ReadInfo(path, false);
        Assert(info.Exists && info.ClassName == cls.Name && info.Grade == cls.Grade
            && info.Rows == 3 && info.Columns == 4 && info.SnapshotCount == 2,
            "班级库元数据读取与保存文件不一致");
        string dir = Path.GetDirectoryName(path);
        List<LibraryItem> items = ClassLibraryService.BuildItems([], [path], [dir], "实验");
        Assert(items.Count == 1 && items[0].ClassName == cls.Name
            && items[0].ListedAsRecent && items[0].ListedFromDirectory,
            "班级库合并最近打开与目录扫描结果异常");
        Assert(ClassLibraryService.BuildItems([], [path], [dir], "不存在的关键词").Count == 0,
            "班级库搜索应过滤不匹配文件");
    }

    /// <summary>
    /// 班级信息编辑与内联改名保持同一口径：名称/年级去首尾空白、备注保留原样，
    /// 修改名称同步结果历史所附带的轻量班级快照，避免历史报告继续显示旧班级名。
    /// </summary>
    private static void ClassInfoEditSyncsResultHistory()
    {
        var cls = new ClassGroup { Name = "旧班级", Grade = "高一", Notes = "旧备注" };
        Assert(UndoChangeGuard.ClassInfoUnchanged(cls, " 旧班级 ", " 高一 ", "旧备注"),
            "仅首尾空白差异应判定为班级信息未变化");
        Assert(!UndoChangeGuard.ClassInfoUnchanged(cls, "新班级", "高一", "旧备注")
            && !UndoChangeGuard.ClassInfoUnchanged(cls, "旧班级", "高二", "旧备注")
            && !UndoChangeGuard.ClassInfoUnchanged(cls, "旧班级", "高一", "新备注"),
            "班级信息任一字段变化都应判定为有变化");

        var historyLatest = new ClassGroup { Name = "旧班级", Grade = "高一", Notes = "旧备注" };
        var historyOlder = new ClassGroup { Name = "旧班级" };
        DateTime before = DateTime.Now.AddSeconds(-1);
        UndoChangeGuard.ApplyClassInfo(cls, " 新班级 ", " 高二 ", null);
        Assert(cls.Name == "新班级" && cls.Grade == "高二" && cls.Notes == ""
            && cls.LastModifyTime >= before,
            "班级信息写回未统一去空白或未刷新修改时间");
        UndoChangeGuard.SyncHistoricalClassName([historyLatest, historyOlder, null], cls.Name);
        Assert(historyLatest.Name == "新班级" && historyOlder.Name == "新班级",
            "结果历史班级快照名称未同步新班级名");
        Assert(historyLatest.Grade == "高一" && historyLatest.Notes == "旧备注",
            "同步结果历史班级名不应改写历史快照的其他信息");
    }

    /// <summary>
    /// 规则架引用不存在时，界面会回退到根目录显示，但文件载入必须清理悬空引用并给出警告，
    /// 避免保存/重载反复携带脏引用且用户毫不知情。
    /// </summary>
    private static void DanglingRuleFolderReferenceNormalized()
    {
        var cls = new ClassGroup { Name = "规则架清理" };
        cls.RuleFolders.Add(new RuleFolder { Id = "f1", Name = "有效规则架", ParentId = "" });
        cls.Rules.Add(new SeatingRule(RuleType.MustBeFrontRow, "有效规则")
        {
            Id = "r1",
            FolderId = " f1 ",
            StudentSelector = StudentSelectorType.All
        });
        cls.Rules.Add(new SeatingRule(RuleType.MustBeFrontRow, "悬空规则")
        {
            Id = "r2",
            FolderId = "missing-folder",
            StudentSelector = StudentSelectorType.All
        });
        string path = TempFile("dangling-folder.seat");
        ClassFileService.Save(cls, path);
        ClassGroup loaded = ClassFileService.Load(path);
        Assert(loaded.Rules.Single(r => r.Id == "r1").FolderId == "f1",
            "有效规则架引用应去首尾空白并保留");
        Assert(string.IsNullOrEmpty(loaded.Rules.Single(r => r.Id == "r2").FolderId),
            "悬空规则架引用未清理");
        Assert(loaded.LoadWarnings.Any(w => w.Contains("规则架不存在") && w.Contains("悬空规则")),
            "清理悬空规则架引用缺少用户警告：" + string.Join("|", loaded.LoadWarnings));

        string cleanPath = TempFile("dangling-folder-clean.seat");
        ClassFileService.Save(loaded, cleanPath);
        ClassGroup reloaded = ClassFileService.Load(cleanPath);
        Assert(reloaded.LoadWarnings.Count == 0 && string.IsNullOrEmpty(reloaded.Rules.Single(r => r.Id == "r2").FolderId),
            "清理后再次保存/载入不应仍产生规则架警告：" + string.Join("|", reloaded.LoadWarnings));
    }

    /// <summary>
    /// “最近打开数量上限”设置降低后应立即对菜单/班级库读取生效，0 按文档默认 10 处理。
    /// </summary>
    private static void RecentFileLimitAppliedImmediately()
    {
        string dir = Path.Combine(TempRoot, "recent-cap-" + Guid.NewGuid().ToString("N"));
        var settings = new AppSettings { MaxRecentFiles = 5 };
        for (int i = 0; i < 7; i++)
            settings.AddRecentFile(Path.Combine(dir, "recent-" + i + ".seat"));
        Assert(settings.GetRecentFiles().Count == 5 && settings.GetRecentFiles()[0].EndsWith("recent-6.seat"),
            "按上限写入最近文件数量错误：" + settings.GetRecentFiles().Count);

        settings.MaxRecentFiles = 2;
        List<string> limited = settings.GetRecentFiles();
        Assert(limited.Count == 2 && limited[0].EndsWith("recent-6.seat")
            && limited[1].EndsWith("recent-5.seat"),
            "降低最近文件上限后读取未立即生效：" + limited.Count);

        List<string> twelve = [];
        for (int i = 0; i < 12; i++) twelve.Add(Path.Combine(dir, "raw-" + i + ".seat"));
        settings.RecentFiles = string.Join("|", twelve);
        settings.MaxRecentFiles = 0;
        Assert(settings.GetRecentFiles().Count == 10,
            "上限为 0 时应按默认 10 个读取：" + settings.GetRecentFiles().Count);

        settings.MaxRecentFiles = 1;
        settings.AddRecentFile(Path.Combine(dir, "newest.seat"));
        List<string> one = settings.GetRecentFiles();
        Assert(one.Count == 1 && one[0].EndsWith("newest.seat"),
            "上限为 1 时添加最近文件未正确裁剪");
    }

    private static void LargeGroupConcentrateHistogramMatchesBruteForce()
    {
        const int rows = 20, columns = 20, count = 360;
        var room = new Classroom(rows, columns);
        int[] groupSizes = [100, 80, 60, 59, 50, 10, 1];
        List<int>[] groupSeats = new List<int>[groupSizes.Length];
        groupSeats[0] = Enumerable.Range(0, 100).ToList();
        groupSeats[1] = Enumerable.Range(100, 80).ToList();
        groupSeats[2] = Enumerable.Range(180, 60).ToList();
        groupSeats[4] = Enumerable.Range(240, 50).ToList();
        groupSeats[5] = [299, 300, 319, 320, 339, 340, 359, 360, 379, 399];
        HashSet<int> taken = [];
        foreach (int groupIndex in new[] { 0, 1, 2, 4, 5 })
            foreach (int seatIndex in groupSeats[groupIndex])
                Assert(taken.Add(seatIndex), "同组相邻测试构造出现重复座位：" + seatIndex);
        List<int> leftover = [];
        for (int seatIndex = 0; seatIndex < rows * columns; seatIndex++)
            if (!taken.Contains(seatIndex)) leftover.Add(seatIndex);
        groupSeats[3] = [];
        for (int k = 0; k < groupSizes[3]; k++)
        {
            int pick = k * (leftover.Count - 1) / (groupSizes[3] - 1);
            int seatIndex = leftover[pick];
            Assert(taken.Add(seatIndex), "同组相邻分散组构造出现重复座位：" + seatIndex);
            groupSeats[3].Add(seatIndex);
        }
        int extraSeat = leftover.First(i => !taken.Contains(i));
        taken.Add(extraSeat);
        groupSeats[6] = [extraSeat];

        List<Student> students = [];
        Dictionary<Student, (int Row, int Column)> positionByStudent = [];
        int number = 0;
        for (int g = 0; g < groupSizes.Length; g++)
        {
            Assert(groupSeats[g].Count == groupSizes[g], "同组相邻测试分组座位数量不一致：" + g);
            foreach (int seatIndex in groupSeats[g])
            {
                Student student = Student("lg" + number, "大班学生" + number);
                student.Group = "第" + (g + 1) + "组";
                students.Add(student);
                int row = seatIndex / columns, column = seatIndex % columns;
                room.Seats[row, column].Student = student;
                positionByStudent[student] = (row, column);
                number++;
            }
        }
        Assert(students.Count == count, "同组相邻测试学生数量错误");

        Dictionary<string, List<Student>> byGroup = [];
        foreach (Student student in students)
        {
            if (!byGroup.TryGetValue(student.Group, out List<Student> list))
                byGroup[student.Group] = list = [];
            list.Add(student);
        }
        Dictionary<string, double> avgByGroup = [];
        foreach (KeyValuePair<string, List<Student>> entry in byGroup)
        {
            if (entry.Value.Count < 2) continue;
            long distance = 0;
            for (int i = 0; i < entry.Value.Count; i++)
            {
                var a = positionByStudent[entry.Value[i]];
                for (int j = i + 1; j < entry.Value.Count; j++)
                {
                    var b = positionByStudent[entry.Value[j]];
                    distance += Math.Abs(a.Row - b.Row) + Math.Abs(a.Column - b.Column);
                }
            }
            long pairs = (long)entry.Value.Count * (entry.Value.Count - 1) / 2;
            avgByGroup[entry.Key] = (double)distance / pairs;
        }
        int target = 0;
        for (int t = 1; t <= 80; t++)
        {
            int badNow = avgByGroup.Values.Count(v => v > t);
            if (badNow > 0 && badNow < avgByGroup.Count)
            {
                target = t;
                break;
            }
        }
        Assert(target > 0 && avgByGroup.Count >= 5, "同组相邻测试应能构造出部分达标与部分未达标小组");

        HashSet<string> badGroups = [.. avgByGroup.Where(kv => kv.Value > target).Select(kv => kv.Key)];
        int expectedBadGroups = badGroups.Count;
        double expectedDeviation = (double)expectedBadGroups / avgByGroup.Count;
        HashSet<int> expectedSeats = [];
        foreach (Student student in students)
        {
            if (!badGroups.Contains(student.Group)) continue;
            var pos = positionByStudent[student];
            expectedSeats.Add(pos.Row * 1000 + pos.Column);
        }

        var rule = new SeatingRule(RuleType.GroupConcentrate, "大班同组相邻")
        {
            Id = "large-group-concentrate",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
        rule.SetParam(SeatingRule.ParamKeys.Distance,
            target.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var engine = new RuleEngine(room, students, [rule]);
        RuleAnalysis analysis = engine.AnalyzeRule(rule);
        Assert(!analysis.IsSatisfied && engine.EvaluateRule(rule) == false, "部分小组未达标时同组相邻不应判满足");
        Assert(Math.Abs(analysis.Deviation - expectedDeviation) <= 1e-9,
            "同组相邻偏差比例与逐对暴力不一致：" + analysis.Deviation + " vs " + expectedDeviation);
        Assert(analysis.Explanation.Contains(expectedBadGroups + "/" + avgByGroup.Count + " 个小组未达到"),
            "同组相邻说明中的未达标组数与逐对暴力不一致：" + analysis.Explanation);
        HashSet<int> actualSeats = [.. analysis.Seats.Select(seat => seat.Row * 1000 + seat.Column)];
        Assert(actualSeats.SetEquals(expectedSeats),
            "同组相邻违规座位与未达标小组成员不一致：" + actualSeats.Count + " vs " + expectedSeats.Count);
    }

    private static void LargeSortIssueFastPathMidScaleMatchesPairCount()
    {
        const int rows = 15, columns = 14, count = 180;
        var room = new Classroom(rows, columns);
        List<Student> students = [];
        for (int i = 0; i < count; i++)
        {
            Student student = Student("ms" + i, "中规模学生" + i);
            student.Height = 145 + ((i * 29 + i * i * 3) % 45);
            students.Add(student);
        }
        var rule = new SeatingRule(RuleType.HeightSort, "中规模身高排序")
        {
            Id = "large-sort-mid",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Medium
        };
        rule.ApplyCatalogDefaults();
        rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
        Seat[] seatByStudent = new Seat[count];
        for (int i = 0; i < count; i++)
        {
            int index = (i * 53 + 7) % (rows * columns);
            Seat seat = room.Seats[index / columns, index % columns];
            Assert(seat.Student == null, "中规模排序测试构造出现重复座位");
            seat.Student = students[i];
            seatByStudent[i] = seat;
        }
        int expectedComparable = 0, expectedBad = 0;
        HashSet<int> expectedSeats = [];
        double minGap = Math.Max(0, rule.GetParamDouble(SeatingRule.ParamKeys.MinGap, 3.0));
        for (int i = 0; i < count; i++)
        {
            for (int j = i + 1; j < count; j++)
            {
                double gap = students[i].Height - students[j].Height;
                if (Math.Abs(gap) <= minGap + 1e-9) continue;
                expectedComparable++;
                bool iFirst = gap < 0;
                Seat ahead = iFirst ? seatByStudent[i] : seatByStudent[j];
                Seat behind = iFirst ? seatByStudent[j] : seatByStudent[i];
                if (behind.Row >= ahead.Row) continue;
                expectedBad++;
                expectedSeats.Add(ahead.Row * 1000 + ahead.Column);
                expectedSeats.Add(behind.Row * 1000 + behind.Column);
            }
        }
        Assert(expectedComparable > 0 && expectedBad > 0, "中规模排序测试布局应包含可比对与逆序对");
        var engine = new RuleEngine(room, students, [rule]);
        RuleAnalysis analysis = engine.AnalyzeRule(rule);
        Assert(!analysis.IsSatisfied && !engine.EvaluateRule(rule), "中规模排序违规应判未满足");
        Assert(analysis.EvaluatedCount == expectedComparable && analysis.IssueCount == expectedBad,
            "中规模排序违规统计与逐对口径不一致：" + analysis.IssueCount + "/" + analysis.EvaluatedCount
            + "，期望 " + expectedBad + "/" + expectedComparable);
        HashSet<int> actualSeats = [.. analysis.Seats.Select(seat => seat.Row * 1000 + seat.Column)];
        Assert(actualSeats.SetEquals(expectedSeats),
            "中规模排序明细违规座位与逐对口径不一致：" + actualSeats.Count + " vs " + expectedSeats.Count);
        HashSet<int> fastSeats = engine.CollectOffenderSeatKeys(rule.Id);
        Assert(fastSeats.SetEquals(expectedSeats),
            "中规模排序求解快速路径违规座位与逐对口径不一致：" + fastSeats.Count + " vs " + expectedSeats.Count);
    }

    private static void LargeHistoryCacheMatchesBruteForce()
    {
        const int rows = 10, columns = 12, count = 120;
        var room = new Classroom(rows, columns) { StudentsPerDesk = 2, HasDeskmates = true };
        room.ResetDeskmateGroupsToDefault(2);
        List<Student> students = [];
        for (int i = 0; i < count; i++)
        {
            Student student = Student("lh" + i, "历史学生" + i);
            student.Height = 150 + i % 30;
            students.Add(student);
            room.Seats[i / columns, i % columns].Student = student;
        }
        SeatingSnapshot BuildSnapshot(string name, DateTime time, Func<int, int> seatIndex)
        {
            var snapshot = new SeatingSnapshot
            {
                Name = name,
                CreateTime = time,
                Rows = rows,
                Columns = columns,
                HasDeskmates = true,
                StudentsPerDesk = 2,
                InactiveSeats = [],
                DeskmateGroups = room.DeskmateGroups.Select(g => new List<int>(g)).ToList()
            };
            for (int i = 0; i < count; i++)
            {
                int index = seatIndex(i);
                snapshot.Assignments.Add(new StudentSeatPair
                {
                    StudentId = students[i].Id,
                    Row = index / columns,
                    Column = index % columns
                });
            }
            return snapshot;
        }
        SeatingSnapshot snap1 = BuildSnapshot("历史同桌不变换座", new DateTime(2026, 2, 1),
            i => (i / columns) * columns + ((i % columns) ^ 1));
        SeatingSnapshot snap2 = BuildSnapshot("历史部分保持原座", new DateTime(2026, 2, 2),
            i => i < 40 ? i : 40 + ((i - 40 + 1) % 80));
        List<SeatingSnapshot> history = [snap1, snap2];

        var snap1StudentSeat = new Dictionary<string, (int Row, int Col)>();
        var snap2StudentSeat = new Dictionary<string, (int Row, int Col)>();
        var snap1SeatStudent = new Dictionary<(int Row, int Col), string>();
        var snap2SeatStudent = new Dictionary<(int Row, int Col), string>();
        foreach (StudentSeatPair pair in snap1.Assignments)
        {
            snap1StudentSeat[pair.StudentId] = (pair.Row, pair.Column);
            snap1SeatStudent[(pair.Row, pair.Column)] = pair.StudentId;
        }
        foreach (StudentSeatPair pair in snap2.Assignments)
        {
            snap2StudentSeat[pair.StudentId] = (pair.Row, pair.Column);
            snap2SeatStudent[(pair.Row, pair.Column)] = pair.StudentId;
        }
        List<int> DeskGroupColumns(int column)
        {
            foreach (List<int> group in room.DeskmateGroups)
                if (group != null && group.Contains(column)) return group;
            return [];
        }
        Dictionary<string, HashSet<string>> currentMates = [];
        foreach (Student student in students)
        {
            Seat seat = room.GetStudentSeat(student);
            HashSet<string> mates = [];
            foreach (int col in DeskGroupColumns(seat.Column))
            {
                if (col == seat.Column || col < 0 || col >= columns) continue;
                Seat mateSeat = room.Seats[seat.Row, col];
                if (mateSeat.IsActive && mateSeat.Student != null && mateSeat.Student.Id != student.Id)
                    mates.Add(mateSeat.Student.Id);
            }
            currentMates[student.Id] = mates;
        }
        bool SameDeskInSnapshot(Dictionary<string, (int Row, int Col)> studentSeat,
            Dictionary<(int Row, int Col), string> seatStudent, SeatingSnapshot snapshot, Student student)
        {
            if (!studentSeat.TryGetValue(student.Id, out var prev)) return false;
            if (snapshot.IsSeatInactive(prev.Row, prev.Col, columns)) return false;
            foreach (int col in DeskGroupColumns(prev.Col))
            {
                if (col == prev.Col || col < 0 || col >= columns) continue;
                if (snapshot.IsSeatInactive(prev.Row, col, columns)) continue;
                if (!seatStudent.TryGetValue((prev.Row, col), out string mateId)) continue;
                if (mateId != student.Id && currentMates[student.Id].Contains(mateId)) return true;
            }
            return false;
        }
        bool[] snap1SameSeat = new bool[count], snap2SameSeat = new bool[count];
        bool[] snap1SameDesk = new bool[count], snap2SameDesk = new bool[count];
        for (int i = 0; i < count; i++)
        {
            Student student = students[i];
            Seat current = room.GetStudentSeat(student);
            var currentKey = (Row: current.Row, Col: current.Column);
            snap1SameSeat[i] = snap1StudentSeat.TryGetValue(student.Id, out var p1)
                && !snap1.IsSeatInactive(p1.Row, p1.Col, columns) && p1 == currentKey;
            snap2SameSeat[i] = snap2StudentSeat.TryGetValue(student.Id, out var p2)
                && !snap2.IsSeatInactive(p2.Row, p2.Col, columns) && p2 == currentKey;
            snap1SameDesk[i] = SameDeskInSnapshot(snap1StudentSeat, snap1SeatStudent, snap1, student);
            snap2SameDesk[i] = SameDeskInSnapshot(snap2StudentSeat, snap2SeatStudent, snap2, student);
        }

        var seatAny = new SeatingRule(RuleType.NotSameSeatAsPrev, "座位任一不同")
        {
            Id = "hist-seat-any",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 2,
            HistoryCompareAll = false
        };
        var seatAll = new SeatingRule(RuleType.NotSameSeatAsPrev, "座位全部不同")
        {
            Id = "hist-seat-all",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 2,
            HistoryCompareAll = true
        };
        var deskAny = new SeatingRule(RuleType.NotSameDeskmateAsPrev, "同桌任一不同")
        {
            Id = "hist-desk-any",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 2,
            HistoryCompareAll = false
        };
        var deskAll = new SeatingRule(RuleType.NotSameDeskmateAsPrev, "同桌全部不同")
        {
            Id = "hist-desk-all",
            StudentSelector = StudentSelectorType.All,
            Priority = RulePriority.Low,
            HistoryCompareCount = 2,
            HistoryCompareAll = true
        };
        List<SeatingRule> rules = [seatAny, seatAll, deskAny, deskAll];
        foreach (SeatingRule rule in rules)
        {
            rule.SetParam(SeatingRule.ParamKeys.MinSatisfaction, "100");
            rule.SetParam(SeatingRule.ParamKeys.Count, "2");
        }
        var cases = new (SeatingRule Rule, bool IsDesk, bool CompareAll)[]
        {
            (seatAny, false, false),
            (seatAll, false, true),
            (deskAny, true, false),
            (deskAll, true, true)
        };
        bool sawPartial = false;
        var expectedByRule = new Dictionary<string, (int Bad, HashSet<int> Seats)>();
        foreach (var testCase in cases)
        {
            int expectedBad = 0;
            HashSet<int> expectedSeatKeys = [];
            for (int i = 0; i < count; i++)
            {
                bool same1 = testCase.IsDesk ? snap1SameDesk[i] : snap1SameSeat[i];
                bool same2 = testCase.IsDesk ? snap2SameDesk[i] : snap2SameSeat[i];
                bool satisfied = testCase.CompareAll ? !(same1 || same2) : !(same1 && same2);
                if (satisfied) continue;
                expectedBad++;
                expectedSeatKeys.Add((i / columns) * 1000 + (i % columns));
            }
            if (expectedBad > 0 && expectedBad < count) sawPartial = true;
            expectedByRule[testCase.Rule.Id] = (expectedBad, expectedSeatKeys);
        }
        Assert(sawPartial, "历史缓存测试应覆盖部分未达标情形");

        var engine = new RuleEngine(room, students, rules);
        engine.SetHistorySnapshots(history);
        void VerifyEngine(RuleEngine target, string phase)
        {
            foreach (var testCase in cases)
            {
                var expected = expectedByRule[testCase.Rule.Id];
                double expectedDeviation = (double)expected.Bad / count;
                RuleAnalysis analysis = target.AnalyzeRule(testCase.Rule);
                Assert(analysis.IsSatisfied == (expected.Bad == 0),
                    phase + "历史规则满足判定与暴力不一致：" + testCase.Rule.Name);
                Assert(Math.Abs(analysis.Deviation - expectedDeviation) <= 1e-9,
                    phase + "历史规则偏差与暴力不一致：" + testCase.Rule.Name + " "
                    + analysis.Deviation + " vs " + expectedDeviation);
                Assert(target.EvaluateRule(testCase.Rule) == (expected.Bad == 0),
                    phase + "历史规则 EvaluateRule 与暴力不一致：" + testCase.Rule.Name);
                HashSet<int> actualSeats = [.. analysis.Seats.Select(seat => seat.Row * 1000 + seat.Column)];
                Assert(actualSeats.SetEquals(expected.Seats),
                    phase + "历史规则违规座位与暴力不一致：" + testCase.Rule.Name);
            }
        }
        VerifyEngine(engine, "普通路径");
        var solveEngine = new RuleEngine(room, students, rules);
        solveEngine.SetHistorySnapshots(history);
        solveEngine.BeginSolveSelectionCache();
        try
        {
            VerifyEngine(solveEngine, "求解缓存路径");
        }
        finally
        {
            solveEngine.EndSolveSelectionCache();
        }
        VerifyEngine(solveEngine, "求解缓存清理后");
        VerifyEngine(engine, "普通路径复验");
    }

    private static void FileCompatibilityRepairsWarnClearly()
    {
        string empty = TempFile("empty-compat.seat");
        File.WriteAllBytes(empty, Array.Empty<byte>());
        ClassFileException emptyError = null;
        try { ClassFileService.Load(empty); }
        catch (ClassFileException ex) { emptyError = ex; }
        Assert(emptyError != null && emptyError.Message.Contains("为空") && emptyError.Message.Contains("0 字节"),
            "空文件未给出明确为空提示：" + (emptyError == null ? "<未抛出异常>" : emptyError.Message));

        string blank = TempFile("blank-compat.seat");
        File.WriteAllText(blank, "   \r\n\t\n");
        ClassFileException blankError = null;
        try { ClassFileService.Load(blank); }
        catch (ClassFileException ex) { blankError = ex; }
        Assert(blankError != null && blankError.Message.Contains("为空"),
            "仅含空白内容的文件未给出明确提示：" + (blankError == null ? "<未抛出异常>" : blankError.Message));

        string legacy = TempFile("abnormal-enums-ids.seat");
        File.WriteAllText(legacy,
            "CLSSEAT 3\n"
            + "[Class]\nId=compat-36\nName=异常提示班\n"
            + "[ClassSettings]\nSetting=OnlyKey\n"
            + "[Classroom]\nRows=61\nColumns=3\nDirection=Sideways\nHasDeskmates=Maybe\n"
            + "StudentsPerDesk=9\nPodiumWidth=999\n"
            + "[Students]\n"
            + "Student=s1|甲|UnknownGender|170|5.0|001|一组|False|90|备注\n"
            + "Student=|无ID|Female|160|5.0|002||True|88|\n"
            + "Student=badonly\n"
            + "StudentProp=bad\n"
            + "[Rules]\n"
            + "Rule=Id=fu|Type=FutureRule|Name=未来|Priority=Extreme|Polarity=Unknown|Usage=Bad"
            + "|Enabled=maybe|Composite=maybe|CompOp=XorBad|Selector=Bad|SeatRange=Bad|PairAll=maybe"
            + "|Students=|Children=|Params=|Description=保留\n"
            + "Rule=Type=SameRowRequired|Name=缺ID规则|Priority=Medium|Selector=All"
            + "|Params=MinSatisfaction=100|Description=\n"
            + "[RuleFolders]\nFolder=Name=缺ID规则架|Parent=\n"
            + "[Snapshots]\n"
            + "Snapshot=Name=损坏快照|Type=BadType|Direction=BadDir|Rows=61|Columns=2"
            + "|HasDeskmates=Maybe|InactiveSeats=abc,0,0,999|DeskmateGroups=0,5,0"
            + "|StudentsPerDesk=9|PodiumWidth=500\n"
            + "SnapshotSeat=snap|s1|0\n"
            + "SnapshotSeat=missingSnap|s1|0|0\n"
            + "[End]\n");
        ClassGroup loaded = ClassFileService.Load(legacy);
        string warnings = string.Join("|", loaded.LoadWarnings);
        Assert(loaded.Classroom.Rows == 60 && loaded.Classroom.Columns == 3
            && loaded.Classroom.Direction == ClassroomDirection.North
            && loaded.Classroom.StudentsPerDesk == 6 && loaded.Classroom.PodiumWidth == 300,
            "异常教室数值/方向未按支持范围修复：" + warnings);
        Assert(warnings.Contains("教室行列数超出支持范围") && warnings.Contains("教室方向值“Sideways”无法识别")
            && warnings.Contains("教室同桌标记“Maybe”无法识别")
            && warnings.Contains("教室每桌人数超出支持范围") && warnings.Contains("教室讲台宽度超出支持范围"),
            "教室异常字段缺少明确载入提示：" + warnings);

        Assert(loaded.Students.Count == 2, "格式不完整的学生记录未被忽略或正常学生丢失：" + loaded.Students.Count);
        Student first = loaded.Students[0];
        Student second = loaded.Students[1];
        Assert(first.Id == "s1" && first.Gender == Gender.Male && !first.IsLeader,
            "学生未知性别/False 班干部回退错误：" + first.Gender + "/" + first.IsLeader);
        Assert(!string.IsNullOrEmpty(second.Id) && second.Id != "s1" && second.IsLeader,
            "缺少 ID 的学生未分配新 ID 或 True 班干部解析错误");
        Assert(warnings.Contains("学生“甲”的性别值“UnknownGender”无法识别")
            && warnings.Contains("发现缺少 ID 的学生，已自动分配新 ID")
            && warnings.Contains("发现格式不完整的学生记录")
            && warnings.Contains("发现格式不完整的学生自定义属性记录")
            && warnings.Contains("发现格式不完整的班级设置记录"),
            "学生/设置异常记录缺少明确载入提示：" + warnings);

        Assert(loaded.Rules.Count == 2, "规则数量异常：" + loaded.Rules.Count);
        SeatingRule future = loaded.Rules.Single(r => r.Name == "未来");
        Assert(future.Id == "fu" && future.TypeUnknown && future.OriginalTypeName == "FutureRule"
            && future.Description == "保留" && future.IsEnabled && !future.IsComposite && future.PairAllRequired
            && future.Priority == RulePriority.Medium && future.Polarity == RulePolarity.Positive
            && future.Usage == RuleUsage.Standalone && future.CompositeOp == CompositeOperator.And
            && future.StudentSelector == StudentSelectorType.All && future.SeatRange == SeatRangeType.BackRows,
            "未知规则或非法枚举/布尔值回退异常");
        SeatingRule missingId = loaded.Rules.Single(r => r.Name == "缺ID规则");
        Assert(!string.IsNullOrEmpty(missingId.Id), "缺少 ID 的规则未分配新 ID");
        Assert(warnings.Contains("规则“未来”的类型“FutureRule”无法识别")
            && warnings.Contains("启用状态“maybe”无法识别")
            && warnings.Contains("组合标记“maybe”无法识别")
            && warnings.Contains("成对全部标记“maybe”无法识别")
            && warnings.Contains("规则“未来”的优先级值“Extreme”无法识别")
            && warnings.Contains("发现缺少 ID 的规则，已自动分配新 ID"),
            "规则异常字段缺少明确载入提示：" + warnings);

        Assert(loaded.RuleFolders.Count == 1 && !string.IsNullOrEmpty(loaded.RuleFolders[0].Id)
            && warnings.Contains("发现缺少 ID 的规则架，已自动分配新 ID"),
            "缺少 ID 的规则架被静默丢弃或未提示：" + warnings);

        Assert(loaded.Snapshots.Count == 1, "快照数量异常：" + loaded.Snapshots.Count);
        SeatingSnapshot snap = loaded.Snapshots[0];
        Assert(!string.IsNullOrEmpty(snap.Id) && snap.Rows == 60 && snap.Columns == 2
            && snap.Type == SnapshotType.Manual && snap.Direction == ClassroomDirection.North
            && snap.HasDeskmates && snap.StudentsPerDesk == 6 && snap.PodiumWidth == 300
            && snap.InactiveSeats != null && snap.InactiveSeats.SequenceEqual([0])
            && snap.DeskmateGroups != null && snap.DeskmateGroups.Count == 1
            && snap.DeskmateGroups[0].SequenceEqual([0]),
            "快照异常字段/坐标/分组清理结果不正确");
        Assert(warnings.Contains("快照“损坏快照”的停用座位记录包含 1 个无效坐标")
            && warnings.Contains("快照“损坏快照”的停用座位序号超出布局范围或重复，已清理 2 项")
            && warnings.Contains("快照“损坏快照”的分组列超出布局范围或重复，已清理 2 项")
            && warnings.Contains("快照“损坏快照”的每桌人数超出支持范围")
            && warnings.Contains("快照“损坏快照”的讲台宽度超出支持范围")
            && warnings.Contains("发现缺少 ID 的快照，已自动分配新 ID")
            && warnings.Contains("发现格式不完整的快照座位记录")
            && warnings.Contains("快照座位记录引用了不存在的快照"),
            "快照异常记录缺少明确载入提示：" + warnings);

        // 60×60 为合法上限：正常文件不应产生任何载入警告，也不应被钳制成更小布局。
        string maxPath = TempFile("max-60x60.seat");
        File.WriteAllText(maxPath,
            "CLSSEAT 3\n[Class]\nId=max60\nName=最大教室班\n[Classroom]\nRows=60\nColumns=60\n[End]\n");
        ClassGroup maxLoaded = ClassFileService.Load(maxPath);
        Assert(maxLoaded.Classroom.Rows == 60 && maxLoaded.Classroom.Columns == 60
            && maxLoaded.LoadWarnings.Count == 0,
            "合法 60×60 上限文件不应产生警告：" + string.Join("|", maxLoaded.LoadWarnings));
    }

    private static void ReplaceFailureErrorMappingIsAccurate()
    {
        foreach (int code in new[] { 112, 39, 8 })
        {
            string message = ClassFileService.DescribeReplaceFailure(@"C:\data\a.seat", code);
            Assert(message.Contains("无法替换文件") && message.Contains("磁盘空间不足")
                && message.Contains("原文件未被修改") && message.Contains("系统错误 " + code),
                "磁盘空间不足替换失败映射不准确：" + message);
            Assert(ClassFileService.DescribeFileError(new IOException(message), "保存", @"C:\data\a.seat") == message,
                "已生成的中文替换失败提示被二次改写：" + message);
        }
        foreach (int code in new[] { 32, 33 })
        {
            string message = ClassFileService.DescribeReplaceFailure("a.seat", code);
            Assert(message.Contains("占用") && message.Contains("关闭占用") && !message.Contains("磁盘空间不足"),
                "文件占用替换失败映射不准确：" + message);
        }
        foreach (int code in new[] { 5, 19 })
        {
            string message = ClassFileService.DescribeReplaceFailure("a.seat", code);
            Assert(message.Contains("只读") && message.Contains("关闭占用") && !message.Contains("磁盘空间不足"),
                "无权限/只读替换失败映射缺少准确说明：" + message);
        }
        foreach (int code in new[] { 2, 3, 123, 206 })
        {
            string message = ClassFileService.DescribeReplaceFailure("a.seat", code);
            Assert(message.Contains("不存在") || message.Contains("路径格式无效"),
                "路径无效替换失败映射不准确：" + message);
        }
        string unknown = ClassFileService.DescribeReplaceFailure("a.seat", 9999);
        Assert(unknown.Contains("无法替换文件") && unknown.Contains("原文件未被修改"),
            "未识别替换错误码缺少保守说明：" + unknown);
    }

    private static void SettingsCorruptBackupAndCloseActionValidation()
    {
        string config = TempFile("settings-close-action.ini");
        File.WriteAllText(config,
            "[General]\nCloseLastTabAction=99\n[AutoSave]\nAutoSaveEnabled=False\n");
        AppSettings invalid = AppSettings.Load(config);
        Assert(!invalid.LoadFailed && invalid.CloseLastTabAction == CloseLastTabAction.CloseWindow
            && !invalid.AutoSaveEnabled,
            "未知关闭动作枚举未被拒绝或配置读取异常：" + invalid.CloseLastTabAction);
        File.WriteAllText(config, "[General]\nCloseLastTabAction=newtab\n");
        Assert(AppSettings.Load(config).CloseLastTabAction == CloseLastTabAction.NewTab,
            "关闭动作有效枚举（忽略大小写）未正确读取");

        string corruptPath = TempFile("settings-corrupt.ini");
        File.WriteAllText(corruptPath, "[General]\nThisIsNotValidLine\nUnknownKey=保留值\n");
        AppSettings settings = AppSettings.Load(corruptPath);
        // 模拟读取异常后进入“损坏配置”状态，并独占锁定让损坏备份无法完成。
        settings.LoadFailed = true;
        settings.LoadError = "模拟读取失败";
        string before = File.ReadAllText(corruptPath);
        bool lockedSaved;
        string lockedError;
        using (FileStream hold = new(corruptPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            lockedSaved = AppSettings.SaveWithError(settings, corruptPath, out lockedError);
        }
        Assert(!lockedSaved && !string.IsNullOrEmpty(lockedError)
            && lockedError.Contains("备份") && lockedError.Contains("取消保存")
            && !lockedError.Contains("IOException"),
            "损坏配置备份失败时应取消保存并给出中文原因：" + lockedError);
        Assert(settings.LoadFailed && File.ReadAllText(corruptPath) == before,
            "损坏配置备份失败后不应覆盖原文件或清除 LoadFailed");
        Assert(!Directory.GetFiles(Path.GetDirectoryName(corruptPath),
                Path.GetFileName(corruptPath) + ".corrupt-*").Any(),
            "备份失败时不应留下伪备份文件");

        Assert(AppSettings.SaveWithError(settings, corruptPath, out string savedError),
            "解除占用后损坏配置应可备份并保存：" + savedError);
        string corruptBackup = Directory.GetFiles(Path.GetDirectoryName(corruptPath),
            Path.GetFileName(corruptPath) + ".corrupt-*").SingleOrDefault();
        Assert(corruptBackup != null && File.ReadAllText(corruptBackup) == before,
            "损坏配置备份内容应保留原始文件");
        Assert(!settings.LoadFailed && settings.LoadError == null
            && File.ReadAllText(corruptPath).Contains("CloseLastTabAction="),
            "保存成功后应清除损坏状态并写入合法配置");
    }

    private static void DataDirectoryTargetAndTabTempCleanup()
    {
        string root = Path.Combine(TempRoot, "data-target-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        Assert(!DataDirectoryPolicy.HasExistingData(root, AppSettings.AutoSaveFileName,
            AppSettings.BackupFolderName), "空目录不应判定为已有数据");
        Assert(!DataDirectoryPolicy.HasExistingData(Path.Combine(root, "missing"),
            AppSettings.AutoSaveFileName, AppSettings.BackupFolderName), "不存在目录不应判定为已有数据");
        File.WriteAllText(Path.Combine(root, "无关.txt"), "x");
        Assert(!DataDirectoryPolicy.HasExistingData(root, AppSettings.AutoSaveFileName,
            AppSettings.BackupFolderName), "只有无关文件时不应判定为已有自动保存数据");

        File.WriteAllText(Path.Combine(root, AppSettings.AutoSaveFileName), "body");
        Assert(DataDirectoryPolicy.HasExistingData(root, AppSettings.AutoSaveFileName,
            AppSettings.BackupFolderName), "存在自动保存正文时未判定为已有数据");
        File.Delete(Path.Combine(root, AppSettings.AutoSaveFileName));
        File.WriteAllText(Path.Combine(root, AppSettings.AutoSaveFileName + ".meta"), "meta");
        Assert(DataDirectoryPolicy.HasExistingData(root, AppSettings.AutoSaveFileName,
            AppSettings.BackupFolderName), "仅存在自动保存元数据时未判定为已有数据");
        File.Delete(Path.Combine(root, AppSettings.AutoSaveFileName + ".meta"));
        string backup = Path.Combine(root, AppSettings.BackupFolderName);
        Directory.CreateDirectory(backup);
        Assert(!DataDirectoryPolicy.HasExistingData(root, AppSettings.AutoSaveFileName,
            AppSettings.BackupFolderName), "空白备份目录不应判定为已有数据");
        File.WriteAllText(Path.Combine(backup, "旧备份.seat"), "backup");
        Assert(DataDirectoryPolicy.HasExistingData(root, AppSettings.AutoSaveFileName,
            AppSettings.BackupFolderName), "备份目录含文件时未判定为已有数据");

        string tabDir = Path.Combine(TempRoot, "tabs-cleanup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tabDir);
        string live = Path.Combine(tabDir, "tab-a.seat.4242.aaa.tmp");
        string dead = Path.Combine(tabDir, "tab-b.seat.999999.bbb.tmp");
        string bodyFile = Path.Combine(tabDir, "tab-c.seat");
        string unrelated = Path.Combine(tabDir, "other.seat.999999.ccc.tmp");
        string malformed = Path.Combine(tabDir, "tab-d.seat.notapid.tmp");
        foreach (string path in new[] { live, dead, bodyFile, unrelated, malformed })
            File.WriteAllText(path, "x");
        int removed = AutoSaveProvenance.CleanupOrphanedTempFilesByPrefix(tabDir, "tab-",
            pid => pid == 4242);
        Assert(removed == 1 && File.Exists(live) && !File.Exists(dead)
            && File.Exists(bodyFile) && File.Exists(unrelated) && File.Exists(malformed),
            "前缀孤儿临时文件清理范围不正确：" + removed);
    }

    private static void ImportLongFieldsAndDuplicateNumberBoundaries()
    {
        string longName = new string('姓', 24);
        string longNumber = "2026" + new string('8', 20);
        string longGroup = new string('组', 23);
        string csv = "姓名,学号,小组,备注\n"
            + "\n"
            + "# 注释行\n"
            + longName + "," + longNumber + "," + longGroup + ",保留备注\n"
            + "缺列同学\n"
            + ",1001,,\n"
            + "甲,9001,一组,\n"
            + "乙,9001,二组,\n";
        List<StudentImportRow> rows = StudentImportParser.ParseText(csv);
        Assert(rows.Count == 5, "空行/注释行/缺姓名行过滤结果异常：" + rows.Count);
        StudentImportRow longRow = rows[0];
        Assert(longRow.Error == null && longRow.Student != null
            && longRow.Student.Name == longName && longRow.Student.StudentNumber == longNumber
            && longRow.Student.Group == longGroup,
            "超长字段不应被截断或阻断导入");
        Assert(longRow.Warnings.Any(w => w.Contains("姓名超过 20 字") && w.Contains("原值"))
            && longRow.Warnings.Any(w => w.Contains("学号超过 20 字"))
            && longRow.Warnings.Any(w => w.Contains("小组超过 20 字")),
            "超长字段缺少明确提示：" + string.Join("|", longRow.Warnings));
        Assert(rows[1].Error == null && rows[1].Student.Name == "缺列同学"
            && rows[1].Student.StudentNumber == "" && rows[1].Student.Group == ""
            && rows[1].Student.Notes == "",
            "缺少可选列时应按空值导入而非报错：" + rows[1].Error);
        Assert(rows[2].Error == "缺少姓名", "空姓名行未按缺少姓名处理：" + rows[2].Error);
        Assert(rows[3].Error == null && rows[3].Student.StudentNumber == "9001"
            && rows[4].Error == null && rows[4].Student.StudentNumber == "9001",
            "较短行/同号行基础解析异常");

        StudentImportPlan skip = StudentImportPlanner.Build(rows, [], ImportConflictStrategy.Skip);
        Assert(skip.AddedCount == 3 && skip.SkippedCount == 2 && skip.Actions[4].Status.Contains("学号重复"),
            "重复学号在跳过策略下未一致提示：" + skip.Actions[4].Status);
        StudentImportPlan overwrite = StudentImportPlanner.Build(rows, [], ImportConflictStrategy.Overwrite);
        Assert(overwrite.AddedCount == 3 && overwrite.SkippedCount == 2,
            "无既有学生时重复学号覆盖策略不应重复新增：" + overwrite.AddedCount + "/" + overwrite.SkippedCount);
    }

    private static void AssertObjectiveMatchesFull(RuleEngine engine, Classroom room,
        List<Student> students, List<SeatingRule> rules, List<SeatingSnapshot> history, string context)
    {
        ObjectiveVector actual = engine.EvaluateObjective();
        var reference = new RuleEngine(room, students, rules);
        reference.SetHistorySnapshots(history);
        ObjectiveVector expected = reference.EvaluateObjective();
        AssertObjectiveEqual(actual, expected, context);
        Assert(engine.LastVerificationError == null,
            context + " 增量校验失败：" + engine.LastVerificationError);
    }

    private static void AssertObjectiveEqual(ObjectiveVector left, ObjectiveVector right, string context)
    {
        Assert(left.Levels.Count == 4 && right.Levels.Count == 4, context + " 目标层数不一致");
        for (int level = 0; level < 4; level++)
        {
            ObjectiveLevelSummary a = left.Levels[level];
            ObjectiveLevelSummary b = right.Levels[level];
            Assert(a.Priority == b.Priority && a.UnmetCount == b.UnmetCount
                && Math.Abs(a.DeviationSum - b.DeviationSum) <= 1e-9
                && Math.Abs(a.WorstDeviation - b.WorstDeviation) <= 1e-9,
                context + " 第" + level + "层增量结果与全量结果不一致");
        }
    }

    /// <summary>
    /// 第38轮：历史标注要同时满足“有可用快照”和“启用了读取快照的规则”，
    /// 统计页的快照顺序也必须与规则引擎一致地按创建时间归一。
    /// </summary>
    private static void SnapshotHistoryUsageAndOrderingProbe()
    {
        // 1) 类型层面：历史对比分类的每个动作都必须识别为需要历史快照（含旧版连续前排/后排）。
        Assert(RuleCatalog.UsesHistorySnapshots(RuleType.SameSeatAsPrev)
            && RuleCatalog.UsesHistorySnapshots(RuleType.NotSameDeskmateAsPrev)
            && RuleCatalog.UsesHistorySnapshots(RuleType.DeskmateRepeatLimit)
            && RuleCatalog.UsesHistorySnapshots(RuleType.FrontBackBalance)
            && RuleCatalog.UsesHistorySnapshots(RuleType.RowCompensation)
            && RuleCatalog.UsesHistorySnapshots(RuleType.NotConsecutiveInSeatRange)
            && RuleCatalog.UsesHistorySnapshots(RuleType.NotBackRowConsecutive)
            && RuleCatalog.UsesHistorySnapshots(RuleType.NotFrontRowConsecutive),
            "历史对比类规则未全部识别为需要历史快照");
        Assert(!RuleCatalog.UsesHistorySnapshots(RuleType.MustBeFrontRow)
            && !RuleCatalog.UsesHistorySnapshots(RuleType.DeskmatePair)
            && !RuleCatalog.UsesHistorySnapshots(RuleType.CompositeAnd)
            && !RuleCatalog.UsesHistorySnapshots(RuleType.CompositeNot),
            "非历史规则或组合容器被误判为需要历史快照");
        foreach (RuleTypeInfo info in RuleCatalog.All)
        {
            if (info == null || info.Category != RuleCatalog.CatHistory) continue;
            Assert(RuleCatalog.UsesHistorySnapshots(info.Type),
                "历史对比分类动作未识别为需要历史快照：" + (info.Name ?? info.Type.ToString()));
        }

        // 2) 规则集合层面：停用、类型未知、仅作为子规则出现等情况都要如实反映。
        Assert(!RuleCatalog.AnyRuleUsesHistory(null)
            && !RuleCatalog.AnyRuleUsesHistory([]),
            "空规则集合不应判定为参考历史快照");
        var plain = new SeatingRule(RuleType.MustBeFrontRow, "前排");
        var historyRule = new SeatingRule(RuleType.SameRowAsPrev, "与上次同排");
        Assert(!RuleCatalog.AnyRuleUsesHistory([plain]), "普通规则被判定为参考历史快照");
        Assert(RuleCatalog.AnyRuleUsesHistory([plain, historyRule]),
            "启用的历史规则未判定为参考历史快照");
        historyRule.IsEnabled = false;
        Assert(!RuleCatalog.AnyRuleUsesHistory([plain, historyRule]),
            "停用的历史规则仍判定为参考历史快照");
        historyRule.IsEnabled = true;
        historyRule.TypeUnknown = true;
        Assert(!RuleCatalog.AnyRuleUsesHistory([historyRule]),
            "类型无法识别的规则仍判定为参考历史快照");
        historyRule.TypeUnknown = false;

        // 组合规则自身不读快照，只有启用的子规则读取时才算“参考历史”；子规则可再嵌套组合。
        var childGroup = new SeatingRule(RuleType.CompositeOr, "子组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.Or,
            ChildRuleIds = [historyRule.Id]
        };
        var rootGroup = new SeatingRule(RuleType.CompositeAnd, "根组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [plain.Id, childGroup.Id]
        };
        List<SeatingRule> nested = [plain, historyRule, childGroup, rootGroup];
        Assert(RuleCatalog.AnyRuleUsesHistory(nested), "嵌套组合里启用的历史子规则未计入");
        historyRule.IsEnabled = false;
        Assert(!RuleCatalog.AnyRuleUsesHistory(nested), "嵌套组合里停用的历史子规则仍计入");
        historyRule.IsEnabled = true;
        // 仅作子规则挂接的历史规则：上级组合引用损坏时既不能单独计入，也谈不上通过组合生效。
        var subHistory = new SeatingRule(RuleType.NotSameSeatAsPrev, "历史子规则");
        var subGroup = new SeatingRule(RuleType.CompositeAnd, "子规则组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [subHistory.Id]
        };
        Assert(RuleCatalog.AnyRuleUsesHistory([plain, subHistory, subGroup]),
            "组合挂接的历史子规则未计入");
        subGroup.HasInvalidCompositeReferences = true;
        Assert(!RuleCatalog.AnyRuleUsesHistory([plain, subHistory, subGroup]),
            "子规则引用损坏的组合仍计入历史判定");
        subGroup.HasInvalidCompositeReferences = false;
        subGroup.IsEnabled = false;
        Assert(!RuleCatalog.AnyRuleUsesHistory([plain, subHistory, subGroup]),
            "停用的组合仍计入其历史子规则");
        subGroup.IsEnabled = true;
        var onlyGroup = new SeatingRule(RuleType.CompositeAnd, "仅组合")
        {
            IsComposite = true,
            CompositeOp = CompositeOperator.And,
            ChildRuleIds = [plain.Id]
        };
        Assert(!RuleCatalog.AnyRuleUsesHistory([plain, onlyGroup]),
            "只挂普通子规则的组合被误判为参考历史");
        // 互相引用的组合必须终止，不能因为规则链成环而卡死。
        var loopA = new SeatingRule(RuleType.CompositeAnd, "环A")
        {
            IsComposite = true,
            ChildRuleIds = []
        };
        var loopB = new SeatingRule(RuleType.CompositeAnd, "环B")
        {
            IsComposite = true,
            ChildRuleIds = []
        };
        loopA.ChildRuleIds.Add(loopB.Id);
        loopB.ChildRuleIds.Add(loopA.Id);
        Assert(!RuleCatalog.AnyRuleUsesHistory([loopA, loopB]), "环形组合链未正确终止");
        var selfGroup = new SeatingRule(RuleType.CompositeNot, "自环")
        {
            IsComposite = true,
            ChildRuleIds = []
        };
        selfGroup.ChildRuleIds.Add(selfGroup.Id);
        selfGroup.ChildRuleIds.Add("");
        Assert(!RuleCatalog.AnyRuleUsesHistory([selfGroup]), "自引用组合未正确终止");

        // 3) 报告文案：三种情况各自准确。
        Assert(SeatingReportHtml.HistoryUsageText(true, true) == "已参考历史快照"
            && SeatingReportHtml.HistoryUsageText(false, false) == "未使用（无可用历史快照）"
            && SeatingReportHtml.HistoryUsageText(true, false) == "未使用（没有启用历史对比类规则）"
            && SeatingReportHtml.HistoryUsageText(false, true) == "已参考历史快照",
            "历史快照标注未区分“无快照”与“有快照但未启用历史规则”");

        // 4) 快照顺序归一：创建时间新→旧，时间相同保持原有先后，空记录剔除。
        var newest = new SeatingSnapshot { Name = "最新", CreateTime = new DateTime(2026, 12, 19, 10, 0, 0) };
        var midLate = new SeatingSnapshot { Name = "较新", CreateTime = new DateTime(2026, 12, 18, 10, 0, 0) };
        var middle = new SeatingSnapshot { Name = "中间", CreateTime = new DateTime(2026, 12, 18, 9, 0, 0) };
        var oldest = new SeatingSnapshot { Name = "最旧", CreateTime = new DateTime(2026, 12, 17, 10, 0, 0) };
        var oldestTwin = new SeatingSnapshot { Name = "同刻最旧", CreateTime = new DateTime(2026, 12, 17, 10, 0, 0) };
        Assert(SeatingSnapshotQuery.OrderNewestFirst(null).Count == 0
            && SeatingSnapshotQuery.OrderNewestFirst([]).Count == 0,
            "空快照列表的顺序归一结果不正确");
        List<SeatingSnapshot> ordered = SeatingSnapshotQuery.OrderNewestFirst(
            [oldest, null, newest, midLate, middle, oldestTwin]);
        Assert(ordered.Count == 5 && ReferenceEquals(ordered[0], newest)
            && ReferenceEquals(ordered[1], midLate) && ReferenceEquals(ordered[2], middle)
            && ReferenceEquals(ordered[3], oldest) && ReferenceEquals(ordered[4], oldestTwin),
            "乱序快照列表未按创建时间稳定归一");
        List<SeatingSnapshot> already = SeatingSnapshotQuery.OrderNewestFirst(
            [newest, midLate, middle, oldest, oldestTwin]);
        Assert(already.Count == 5 && ReferenceEquals(already[0], newest)
            && ReferenceEquals(already[1], midLate) && ReferenceEquals(already[2], middle)
            && ReferenceEquals(already[3], oldest) && ReferenceEquals(already[4], oldestTwin),
            "已按新→旧存储的快照列表归一后顺序被改动");
        // 归一只改顺序，内容与“上一快照对比”依赖的首位必须是最晚创建的那一份。
        Assert(ReferenceEquals(ordered[0], SeatingSnapshotQuery
                .OrderNewestFirst([middle, newest, oldest])[0]),
            "不同入参顺序下最近快照判定不一致");
    }

    private static void SetSolverArray(SeatingSolver solver, string fieldName, Array value)
    {
        FieldInfo field = typeof(SeatingSolver).GetField(fieldName, BindingFlags.Instance | BindingFlags.NonPublic);
        Assert(field != null, "找不到求解器字段 " + fieldName);
        field.SetValue(solver, value);
    }

    private static void RunningLockRulesSingleRead()
    {
        // 解析口径：存在但不可解析 / 三段可解析（含首尾空白与不变文化数字）。
        Assert(RunningLockInfo.Absent.Present == false && RunningLockInfo.Absent.Parsed == false,
            "无标记应为不存在");
        RunningLockInfo empty = RunningLockRules.Parse("");
        Assert(empty.Present && !empty.Parsed, "空文本应视为存在但不可解析");
        Assert(!RunningLockRules.Parse("12|34").Parsed, "两段文本不可解析");
        Assert(!RunningLockRules.Parse("x|1|2").Parsed, "非数字 PID 应视为不可解析");
        Assert(!RunningLockRules.Parse("12|34|abc").Parsed, "非数字心跳应视为不可解析");
        RunningLockInfo ok = RunningLockRules.Parse("  42|1000|2000  ");
        Assert(ok.Parsed && ok.Pid == 42 && ok.StartTicks == 1000 && ok.SavedTicks == 2000,
            "三段文本解析结果不符");

        long now = new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc).Ticks;
        long fresh = now - TimeSpan.FromMinutes(5).Ticks;
        long stale = now - (RunningLockRules.StaleTicks + TimeSpan.FromMinutes(1).Ticks);
        int currentPid = 7000;
        bool abnormal = true;
        bool otherOwns = true;
        bool delete = true;
        bool called = false;

        // 无标记：正常启动、直接接管，不探测进程。
        RunningLockRules.Evaluate(RunningLockInfo.Absent, currentPid, now,
            (pid, ticks) => { called = true; return true; }, out abnormal, out otherOwns, out delete);
        Assert(!abnormal && !otherOwns && !delete && !called, "无标记应为正常启动且不探测进程");

        // 不可解析：删除残留并接管。
        called = false;
        RunningLockRules.Evaluate(empty, currentPid, now,
            (pid, ticks) => { called = true; return true; }, out abnormal, out otherOwns, out delete);
        Assert(!abnormal && !otherOwns && delete && !called, "不可解析标记应删除接管且不探测进程");

        // 属于本进程的残留：删除接管（重复调用 Start 也不会误判为异常退出）。
        called = false;
        RunningLockRules.Evaluate(new RunningLockInfo(true, true, currentPid, 11L, fresh), currentPid, now,
            (pid, ticks) => { called = true; return true; }, out abnormal, out otherOwns, out delete);
        Assert(!abnormal && !otherOwns && delete && !called, "本进程残留应删除接管");

        // 超过 7 天的历史残留：即使对方进程还在也不提示，且不再探测。
        called = false;
        RunningLockRules.Evaluate(new RunningLockInfo(true, true, 8100, 11L, stale), currentPid, now,
            (pid, ticks) => { called = true; return true; }, out abnormal, out otherOwns, out delete);
        Assert(!abnormal && !otherOwns && delete && !called, "过期标记应直接清理且不探测进程");

        // 新鲜标记 + 对方仍在运行：不提示异常，也不接管它的锁。
        called = false;
        RunningLockRules.Evaluate(new RunningLockInfo(true, true, 8100, 4444L, fresh), currentPid, now,
            (pid, ticks) => { called = true; return pid == 8100 && ticks == 4444L; },
            out abnormal, out otherOwns, out delete);
        Assert(!abnormal && otherOwns && !delete && called, "多实例应保留对方标记且不报异常");

        // 新鲜标记 + 进程已消失：判定为上次异常退出，标记由本次覆盖（不提前删除）。
        called = false;
        RunningLockRules.Evaluate(new RunningLockInfo(true, true, 8100, 4444L, fresh), currentPid, now,
            (pid, ticks) => { called = true; return false; }, out abnormal, out otherOwns, out delete);
        Assert(abnormal && !otherOwns && !delete && called, "进程消失应判定异常退出并接管");

        // 存活探测恰好一次：旧实现两次读文件两次探测，合并后不得增加探测次数。
        int probes = 0;
        RunningLockRules.Evaluate(new RunningLockInfo(true, true, 8100, 4444L, fresh), currentPid, now,
            (pid, ticks) => { probes++; return true; }, out abnormal, out otherOwns, out delete);
        Assert(probes == 1, "同一次启动只应探测进程一次");

        // 退出时只删除确实属于本实例的标记。
        Assert(RunningLockRules.BelongsTo(ok, 42, 1000), "标记属于本进程时应允许清理");
        Assert(!RunningLockRules.BelongsTo(ok, 42, 1001), "启动时间不符不得删除他人标记");
        Assert(!RunningLockRules.BelongsTo(empty, 42, 0), "不可解析标记不属于本进程");
        Assert(!RunningLockRules.BelongsTo(RunningLockInfo.Absent, 42, 0), "无标记不属于本进程");
    }

    /// <summary>优化前的座位记录处理口径：Split 后取 4 段，Unescape 后裁剪快照 ID，数字走字符串回退。</summary>
    private static bool ReferenceSeatLine(string line, out string snapshotId, out string studentId,
        out int row, out int column)
    {
        string[] parts = line[("SnapshotSeat=".Length)..].Split('|');
        snapshotId = "";
        studentId = "";
        row = -1;
        column = -1;
        if (parts.Length < 4) return false;
        snapshotId = ReferenceUnescape(parts[0]).Trim();
        studentId = ReferenceUnescape(parts[1]);
        row = ReferencePInt(parts[2], -1);
        column = ReferencePInt(parts[3], -1);
        return true;
    }

    private static string ReferenceUnescape(string text)
    {
        if (text == null) return "";
        return text.Replace("%0A", "\n").Replace("%0D", "\r").Replace("%3B", ";")
            .Replace("%3D", "=").Replace("%7C", "|").Replace("%25", "%");
    }

    private static int ReferencePInt(string text, int fallback)
    {
        if (string.IsNullOrEmpty(text)) return fallback;
        string trimmed = text.Trim();
        if (int.TryParse(trimmed, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v)) return v;
        if (double.TryParse(trimmed, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double d))
            return (int)Math.Round(d);
        return fallback;
    }

    private static void SnapshotSeatParseFieldBoundaries()
    {
        // 优化前的字段口径：Split 取段、Unescape 后裁剪快照 ID、数字走 PInt 的字符串回退。
        // 逐行比对按下标扫描的快速路径与这条参考路径，覆盖多余字段、空白、符号、
        // 小数、科学计数法、超范围、空段与非 ASCII 数字。
        string[] lines =
        [
            "SnapshotSeat=sn1|s1|0|0",
            "SnapshotSeat=sn1|s%7C2|1|1|ignored",
            "SnapshotSeat= sn1 |s1| 1 | 0 ",
            "SnapshotSeat=sn%7C1|s1|4|5",
            "SnapshotSeat=sn1|s1|+1|0e1",
            "SnapshotSeat=sn1|s1|9999999999|abc",
            "SnapshotSeat=sn1|s1|2",
            "SnapshotSeat=sn1|s1||",
            "SnapshotSeat=sn1|s%257C2|-0|0",
            "SnapshotSeat=sn1|s1|1 2|- 1",
            "SnapshotSeat=sn1|s1|1234567890|-123456789",
            "SnapshotSeat=sn1|s1|3.5|3.4",
            "SnapshotSeat=sn1|s1|٣|7",
            "SnapshotSeat=sn1|s1|1|2|3|4",
            "SnapshotSeat=sn1|s1",
            "SnapshotSeat=||||",
            "SnapshotSeat=|s1||0",
            "SnapshotSeat=sn1|姓名 With Space|0|1",
        ];
        foreach (string line in lines)
        {
            bool refOk = ReferenceSeatLine(line, out string refSnap, out string refStudent,
                out int refRow, out int refCol);
            string body = line[("SnapshotSeat=".Length)..];
            bool spanOk = ClassFileService.TrySplitSeatFields(body.AsSpan(),
                out ReadOnlySpan<char> f1, out ReadOnlySpan<char> f2,
                out ReadOnlySpan<char> f3, out ReadOnlySpan<char> f4);
            Assert(refOk == spanOk, "字段数量判定不一致：" + line);
            if (!refOk) continue;
            Assert(ClassFileService.Unescape(f1.ToString()).Trim() == refSnap, "快照 ID 还原不一致：" + line);
            Assert(ClassFileService.UnescapeEqualsTrimmed(refSnap, f1), "快照 ID 归属判定不一致：" + line);
            Assert(ClassFileService.Unescape(f2.ToString()) == refStudent, "学生 ID 还原不一致：" + line);
            int spanRow = ClassFileService.PIntSpan(f3, -1);
            int spanCol = ClassFileService.PIntSpan(f4, -1);
            Assert(spanRow == refRow, "行号解析不一致：" + line + "，实际 " + spanRow + "，期望 " + refRow);
            Assert(spanCol == refCol, "列号解析不一致：" + line + "，实际 " + spanCol + "，期望 " + refCol);
        }

        // 端到端：这些记录写进真实文件后，载入得到的座位与提示仍与优化前一致。
        string path = TempFile("snapshot-seat-boundaries.seat");
        ClassGroup seed = new()
        {
            Id = "boundary-class",
            Name = "边界班级",
            Students = [],
            Rules = [],
            Snapshots = [],
            Classroom = new Classroom(4, 4)
        };
        seed.Students.Add(new Student("甲") { Id = "s1" });
        seed.Students.Add(new Student("乙") { Id = "s2" });
        seed.Students.Add(new Student("丙") { Id = "s3" });
        seed.Students.Add(new Student("丁") { Id = "s4" });
        seed.Students.Add(new Student("戊") { Id = "s5" });
        seed.Students.Add(new Student("己") { Id = "s|2" });
        SeatingSnapshot snap = new() { Id = "sn1", Name = "快照一", Rows = 4, Columns = 4 };
        snap.Assignments.Add(new StudentSeatPair { StudentId = "s1", Row = 0, Column = 0 });
        seed.Snapshots.Add(snap);
        Assert(ClassFileService.Save(seed, path), "写入边界样本失败");

        List<string> fileLines = new(File.ReadAllLines(path));
        int lastSeat = fileLines.FindLastIndex(l => l.StartsWith("SnapshotSeat=", StringComparison.Ordinal));
        Assert(lastSeat >= 0, "样本缺少座位记录");
        fileLines.InsertRange(lastSeat + 1, new[]
        {
            "SnapshotSeat=sn1|s%7C2|1|1|ignored",
            "SnapshotSeat= sn1 |s3| 1 | 2 ",
            "SnapshotSeat=sn%7C1|s4|2|0",
            "SnapshotSeat=sn1|s4|+1|3",
            "SnapshotSeat=sn1|s5|2.4|0.6",
            "SnapshotSeat=sn1|s2|3|3"
        });
        File.WriteAllLines(path, fileLines);

        ClassGroup back = ClassFileService.Load(path);
        Assert(back.Snapshots.Count == 1, "快照数量不符");
        List<StudentSeatPair> pairs = back.Snapshots[0].Assignments;
        string actual = string.Join(";", pairs.ConvertAll(p => p.StudentId + "/" + p.Row + "/" + p.Column));
        Assert(actual == "s1/0/0;s|2/1/1;s3/1/2;s4/1/3;s5/2/1;s2/3/3",
            "座位记录解析结果与优化前口径不一致：" + actual);
        Assert(back.LoadWarnings != null
            && back.LoadWarnings.FindAll(w => w.Contains("不存在的快照")).Count == 1,
            "引用不存在快照的提示应恰好一条");
        Assert(back.LoadWarnings.FindAll(w => w.Contains("字段不足")).Count == 0,
            "本组样本不应出现字段不足提示");

        // 重复载入稳定；回写后再载入的座位字段不变；载入不改源文件。
        string firstText = File.ReadAllText(path);
        ClassGroup again = ClassFileService.Load(path);
        Assert(again.Snapshots[0].Assignments.Count == pairs.Count, "重复载入的座位数量不稳定");
        string roundPath = TempFile("snapshot-seat-rewrite.seat");
        Assert(ClassFileService.Save(back, roundPath), "回写失败");
        ClassGroup twice = ClassFileService.Load(roundPath);
        Assert(twice.Snapshots[0].Assignments.Count == pairs.Count, "往返后座位数量变化");
        for (int i = 0; i < pairs.Count; i++)
        {
            StudentSeatPair a = pairs[i];
            StudentSeatPair b = twice.Snapshots[0].Assignments[i];
            Assert(a.StudentId == b.StudentId && a.Row == b.Row && a.Column == b.Column,
                "往返后座位字段变化（第 " + i + " 条）");
        }
        Assert(File.ReadAllText(path) == firstText, "载入不应改动源文件");
    }

    private sealed class RecordingProgress : IProgress<SolveProgress>
    {
        public readonly List<SolveProgress> Items = [];
        public void Report(SolveProgress value) => Items.Add(value);
    }
}
