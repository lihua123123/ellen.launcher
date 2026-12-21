// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Ellen.Launcher.Core.Database;
using Ellen.Launcher.Core.ExceptionService;
using Ellen.Launcher.Core.Logging;
using Ellen.Launcher.Domain.Cultivation;
using Ellen.Launcher.Factory.ContentDialog;
using Ellen.Launcher.Model;
using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Model.Entity.Primitive;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata.Converter;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.Service.AvatarInfo;
using Ellen.Launcher.Service.Backpack;
using Ellen.Launcher.Service.Cultivation;
using Ellen.Launcher.Service.Cultivation.Consumption;
using Ellen.Launcher.Service.Cultivation.Offline;
using Ellen.Launcher.Service.Game.Island;
using Ellen.Launcher.Service.Inventory;
using Ellen.Launcher.Service.Metadata;
using Ellen.Launcher.Service.Metadata.ContextAbstraction;
using Ellen.Launcher.Service.Navigation;
using Ellen.Launcher.Service.Notification;
using Ellen.Launcher.Service.User;
using Ellen.Launcher.Service.Yae;
using Ellen.Launcher.UI.Xaml.Control.AutoSuggestBox;
using Ellen.Launcher.UI.Xaml.Data;
using Ellen.Launcher.UI.Xaml.View.Dialog;
using Ellen.Launcher.ViewModel.Game;
using Ellen.Launcher.Web.Hoyolab.Takumi.Binding;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.ZZZ;
using Ellen.Launcher.Web.Response;
using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using AvatarPromotionDelta = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.AvatarPromotionDelta;
using CalculateBatchConsumption = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.BatchConsumption;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;
using DetailedCharacter = Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.Avatar.DetailedCharacter;
using PromotionDelta = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.PromotionDelta;

namespace Ellen.Launcher.ViewModel.Cultivation;

[SuppressMessage("", "CA1001")]
[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Scoped)]
public sealed partial class CultivationViewModel : Abstraction.ViewModel, IRecipient<CultivationEntriesChangedMessage>
{
    private readonly ExclusiveTokenProvider exclusiveTokenProvider = new();

    /// <summary>统计重建的串行闸门，配合 <see cref="statisticsRefreshQueued"/> 做高频刷新合并。</summary>
    private readonly SemaphoreSlim statisticsRefreshGate = new(1, 1);

    private int statisticsRefreshQueued;

    private readonly IBackpackService backpackService;
    private readonly AvatarInfoRepositoryOperation avatarInfoRepositoryOperation;
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IEmbeddedYaeGate embeddedYaeGate;
    private readonly ICultivationService cultivationService;
    private readonly IZZZBatteryStatisticsService zzzBatteryStatisticsService;
    private readonly IZZZCultivationMetadataService zzzCultivationMetadataService;
    private readonly INavigationService navigationService;
    private readonly IInventoryService inventoryService;
    private readonly IServiceProvider serviceProvider;
    private readonly IMetadataService metadataService;
    private readonly ITaskContext taskContext;
    private readonly IUserFingerprintService userFingerprintService;
    private readonly IUserService userService;
    private readonly IYaeService yaeService;
    private readonly IMessenger messenger;

    private CultivationMetadataContext? metadataContext;

    private bool suppressCurrentProjectChangedHandling;

    [GeneratedConstructor]
    public partial CultivationViewModel(IServiceProvider serviceProvider);

    public IAdvancedDbCollectionView<CultivateProject>? Projects
    {
        get;
        set
        {
            AdvancedCollectionViewCurrentChanged.Detach(field, OnCurrentProjectChanged);
            SetProperty(ref field, value);
            AdvancedCollectionViewCurrentChanged.Attach(field, OnCurrentProjectChanged);
        }
    }

    /// <summary>
    /// 可切换的游戏（原神 / 绝区零）
    /// </summary>
    public ImmutableArray<NameValue<GachaGameType>> Games { get; } =
    [
        new(SH.ViewPageGachaLogGameGenshin, GachaGameType.Genshin),
        new(SH.ViewPageGachaLogGameZZZ, GachaGameType.ZZZ),
    ];

    /// <summary>
    /// 当前选中的游戏
    /// </summary>
    [ObservableProperty]
    public partial NameValue<GachaGameType> SelectedGame { get; set; } = new(SH.ViewPageGachaLogGameGenshin, GachaGameType.Genshin);

    /// <summary>
    /// 是否处于绝区零模式
    /// </summary>
    [ObservableProperty]
    public partial bool IsZZZMode { get; set; }

    [ObservableProperty]
    public partial ImmutableArray<InventoryItemView> InventoryItems { get; set; } = [];

    [ObservableProperty]
    public partial IAdvancedCollectionView<CultivateEntryView>? CultivateEntries { get; set; }

    [ObservableProperty]
    public partial bool EntriesUpdating { get; set; }

    [ObservableProperty]
    public partial bool IncompleteFirst { get; set; }

    [ObservableProperty]
    public partial bool AutoSynthesisPreview { get; set; }

    [ObservableProperty]
    public partial ObservableCollection<StatisticsCultivateItem>? StatisticsItems { get; set; }

    [ObservableProperty]
    public partial ResinStatistics? ResinStatistics { get; set; }

    /// <summary>绝区零电量预估（ZZZ 模式下计算；原神模式下为 null）。</summary>
    [ObservableProperty]
    public partial BatteryStatistics? BatteryStatistics { get; set; }

    [ObservableProperty]
    public partial SearchData? SearchData { get; set; }

    /// <summary>外层标签页索引：0 = 材料清单，1 = 背包物品。</summary>
    [ObservableProperty]
    public partial int SelectedTabIndex { get; set; }

    /// <summary>材料清单内层标签页索引：0 = 养成条目，1 = 材料统计。</summary>
    [ObservableProperty]
    public partial int SelectedMaterialTabIndex { get; set; }

    private const int TabMaterialList = 0;
    private const int TabInventory = 1;
    private const int MaterialTabEntry = 0;
    private const int MaterialTabStatistics = 1;

    /// <summary>
    /// 缓存页返回时跳过重复加载：Projects / CultivateEntries / StatisticsItems 都是绑定本地 DB
    /// 的实时集合视图，离开页面时也保持最新；重跑 LoadOverrideAsync 只会重查数据库、触发
    /// CurrentItem 变更级联整表重建（这正是「切走再切回、点养成物品标签卡顿」的来源）。
    /// </summary>
    protected override bool SkipLoadWhenInitialized => true;

    /// <summary>统计集合与背包视图是否已过期。只有对应标签页可见时才会真正重建。</summary>
    private bool statisticsDirty = true;

    private bool inventoryDirty = true;

    private bool IsStatisticsVisible => SelectedTabIndex is TabMaterialList && SelectedMaterialTabIndex is MaterialTabStatistics;

    private bool IsInventoryVisible => SelectedTabIndex is TabInventory;

    partial void OnSelectedTabIndexChanged(int value)
    {
        PublishVisibleTabAsync().SafeForget();
    }

    partial void OnSelectedMaterialTabIndexChanged(int value)
    {
        PublishVisibleTabAsync().SafeForget();
    }

    /// <summary>
    /// 按需发布当前可见标签页的数据。
    /// </summary>
    /// <remarks>
    /// 与背包页同一套做法：Pivot 会 measure 它持有的每一个 PivotItem，如果进页面就把
    /// 养成条目、材料统计、背包物品三份数据同时发出去，三个列表会一起实例化一屏容器
    /// 并同时发起图片加载。所以这里只构建当前可见的那一页，其余标记为过期，
    /// 等用户真正切过去时再算。
    /// </remarks>
    private async ValueTask PublishVisibleTabAsync()
    {
        await taskContext.SwitchToMainThreadAsync();

        if (IsInventoryVisible)
        {
            if (inventoryDirty)
            {
                await RefreshInventoryItemsCoreAsync().ConfigureAwait(false);
            }

            return;
        }

        if (IsStatisticsVisible && statisticsDirty)
        {
            await RefreshStatisticsItemsCoreAsync().ConfigureAwait(false);
        }
    }

    protected override async ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        if (!await metadataService.InitializeAsync().ConfigureAwait(false))
        {
            return false;
        }

        metadataContext = await metadataService.GetContextAsync<CultivationMetadataContext>(token).ConfigureAwait(false);
        SearchData searchData = SearchData.CreateForCultivation();

        using (await EnterCriticalSectionAsync().ConfigureAwait(false))
        {
            IAdvancedDbCollectionView<CultivateProject> projects = await cultivationService.GetProjectCollectionAsync(SelectedGame.Value).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            Projects = projects;
            Projects.MoveCurrentTo(Projects.Source.SelectedOrFirstOrDefault());
        }

        // Force update when re-entering the page
        if (Projects.CurrentItem is not null && CultivateEntries is null)
        {
            await UpdateEntryCollectionAsync(Projects.CurrentItem).ConfigureAwait(false);
        }
        else if (Projects.CurrentItem is not null && StatisticsItems is null)
        {
            await UpdateStatisticsItemsAsync().ConfigureAwait(false);
        }

        await taskContext.SwitchToMainThreadAsync();
        SearchData = searchData;

        return true;
    }

    protected override void UninitializeOverride()
    {
        using (Projects?.SuppressChangeCurrentItem())
        {
            Projects = default;
        }

        if (AutoSynthesisPreview)
        {
            StatisticsItems = null;
            ResinStatistics = null;
            AutoSynthesisPreview = false;
        }
    }

    private void OnCurrentProjectChanged(object? sender, object? e)
    {
        if (suppressCurrentProjectChangedHandling)
        {
            return;
        }

        UpdateEntryCollectionAsync(Projects?.CurrentItem).SafeForget();
    }

    public void Receive(CultivationEntriesChangedMessage message)
    {
        OnCultivationEntriesChangedAsync(message).SafeForget();
    }

    /// <summary>
    /// 「我的角色」/维基保存条目后服务层广播的刷新入口：养成页是缓存页（返回时跳过 Load），
    /// 不订阅这条消息的话，页面在后台新增条目后仍持有旧条目集合。
    /// </summary>
    private async ValueTask OnCultivationEntriesChangedAsync(CultivationEntriesChangedMessage message)
    {
        await taskContext.SwitchToMainThreadAsync();

        // 页面未初始化 / 没有选中项目 / 变化不属于当前项目时直接忽略。
        if (!IsInitialized || Projects?.CurrentItem is not { } project || project.InnerId != message.ProjectId)
        {
            return;
        }

        statisticsDirty = true;
        inventoryDirty = true;
        await UpdateEntryCollectionAsync(project).ConfigureAwait(false);
    }

    /// <summary>
    /// 切换游戏：换用对应游戏的项目集合，并复位当前项目
    /// </summary>
    partial void OnSelectedGameChanged(NameValue<GachaGameType> value)
    {
        IsZZZMode = value.Value is GachaGameType.ZZZ;
        SwitchGameAsync(value.Value).SafeForget();
    }

    private async ValueTask SwitchGameAsync(GachaGameType game)
    {
        try
        {
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                suppressCurrentProjectChangedHandling = true;

                IAdvancedDbCollectionView<CultivateProject> projects = await cultivationService.GetProjectCollectionAsync(game).ConfigureAwait(false);
                await taskContext.SwitchToMainThreadAsync();

                Projects = projects;
                Projects.MoveCurrentTo(Projects.Source.SelectedOrFirstOrDefault());
                statisticsDirty = true;
                inventoryDirty = true;
            }
        }
        finally
        {
            suppressCurrentProjectChangedHandling = false;
        }

        if (Projects?.CurrentItem is not null)
        {
            await UpdateEntryCollectionAsync(Projects.CurrentItem).ConfigureAwait(false);
        }
        else
        {
            await taskContext.SwitchToMainThreadAsync();
            CultivateEntries = null;
            StatisticsItems = null;
            ResinStatistics = null;
            BatteryStatistics = null;
            InventoryItems = [];
            await PublishVisibleTabAsync().ConfigureAwait(false);
        }
    }

    [Command("AddProjectCommand")]
    private async Task AddProjectAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Add project", "CultivationViewModel.Command"));

        CultivateProjectDialog dialog = await contentDialogFactory.CreateInstanceAsync<CultivateProjectDialog>(serviceProvider).ConfigureAwait(false);
        (bool isOk, CultivateProject project) = await dialog.CreateProjectAsync().ConfigureAwait(false);

        if (!isOk)
        {
            return;
        }

        project.Game = SelectedGame.Value;

        InfoBarMessage message = await cultivationService.TryAddProjectAsync(project).ConfigureAwait(false) switch
        {
            ProjectAddResultKind.Added => InfoBarMessage.Success(SH.ViewModelCultivationProjectAdded),
            ProjectAddResultKind.InvalidName => InfoBarMessage.Information(SH.ViewModelCultivationProjectInvalidName),
            ProjectAddResultKind.AlreadyExists => InfoBarMessage.Information(SH.ViewModelCultivationProjectAlreadyExists),
            _ => throw EllenException.NotSupported(),
        };

        messenger.Send(message);
    }

    /// <summary>
    /// 添加自定义材料计划：弹窗里输入等级模板参数并自选材料种类，
    /// 数量由离线计算器按既有等级模板算表推导，落在两个自定义养成条目上。
    /// 后续的统计、合成展开和背包抵扣都沿用现有规则。
    /// </summary>
    [Command("AddCustomMaterialCommand")]
    private async Task AddCustomMaterialAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Add custom material plan", "CultivationViewModel.Command"));

        CustomMaterialPlanDialog dialog = await contentDialogFactory
            .CreateInstanceAsync<CustomMaterialPlanDialog>(serviceProvider)
            .ConfigureAwait(false);
        (bool isOk, CustomMaterialPlanResult result) = await dialog.SelectAsync().ConfigureAwait(false);
        if (!isOk)
        {
            return;
        }

        if (result.AvatarDelta is { } avatarDelta && result.AvatarSelection is { } avatarSelection)
        {
            ImmutableArray<CalculateItem> items = OfflineCalculator.CalculateCustomAvatarConsumption(avatarDelta, avatarSelection);
            await SaveCustomMaterialsAsync(
                    items,
                    LevelInformation.From(avatarDelta),
                    CultivateType.CustomAvatarMaterial,
                    customSelectionJson: CustomMaterialSelectionJson.Serialize(avatarSelection))
                .ConfigureAwait(false);
        }

        if (result.WeaponDelta is { } weaponDelta && result.WeaponSelection is { } weaponSelection)
        {
            ImmutableArray<CalculateItem> items = OfflineCalculator.CalculateCustomWeaponConsumption(weaponDelta, weaponSelection);
            await SaveCustomMaterialsAsync(
                    items,
                    LevelInformation.From(weaponDelta),
                    CultivateType.CustomWeaponMaterial,
                    customSelectionJson: CustomMaterialSelectionJson.Serialize(weaponSelection))
                .ConfigureAwait(false);
        }

        await taskContext.SwitchToMainThreadAsync();
        messenger.Send(InfoBarMessage.Success(SH.ViewModelCultivationCustomMaterialAdded));
        await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
    }

    private async ValueTask SaveCustomMaterialsAsync(
        ImmutableArray<CalculateItem> items,
        LevelInformation levelInformation,
        CultivateType type,
        uint zzzAttributeMaterialId = 0,
        uint zzzProfessionMaterialId = 0,
        uint zzzBossMaterialId = 0,
        uint zzzWeeklyBossMaterialId = 0,
        uint zzzComponentMaterialId = 0,
        string? customSelectionJson = null)
    {
        if (items.IsEmpty)
        {
            return;
        }

        await cultivationService.SaveConsumptionAsync(new InputConsumption
        {
            Type = type,
            ItemId = 0,
            Items = items,
            LevelInformation = levelInformation,
            Strategy = ConsumptionSaveStrategyKind.CreateNewEntry,
            ZzzAttributeMaterialId = zzzAttributeMaterialId,
            ZzzProfessionMaterialId = zzzProfessionMaterialId,
            ZzzBossMaterialId = zzzBossMaterialId,
            ZzzWeeklyBossMaterialId = zzzWeeklyBossMaterialId,
            ZzzComponentMaterialId = zzzComponentMaterialId,
            CustomSelectionJson = customSelectionJson,
        }).ConfigureAwait(false);
    }

    /// <summary>
    /// 添加绝区零自定义材料计划：弹窗里输入等级/技能模板并自选材料族，
    /// 数量由内置静态消耗表离线推导（材料 id 按所选材料族映射），
    /// 代理人侧与音擎侧分别落在两个自定义养成条目上。
    /// </summary>
    [Command("AddZZZCustomMaterialCommand")]
    private async Task AddZZZCustomMaterialAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Add ZZZ custom material plan", "CultivationViewModel.Command"));

        ZZZCustomMaterialPlanDialog dialog = await contentDialogFactory
            .CreateInstanceAsync<ZZZCustomMaterialPlanDialog>(serviceProvider)
            .ConfigureAwait(false);
        (bool isOk, ZZZCustomMaterialPlanResult result) = await dialog.SelectAsync().ConfigureAwait(false);
        if (!isOk)
        {
            return;
        }

        if (result.Avatar is { } avatarPlan)
        {
            (bool succeed, ImmutableArray<CalculateItem> items) = await zzzCultivationMetadataService
                .CalcCustomAvatarPlanAsync(avatarPlan)
                .ConfigureAwait(false);

            if (!succeed || items.IsEmpty)
            {
                return;
            }

            await SaveCustomMaterialsAsync(
                items,
                LevelInformation.FromZZZ(avatarPlan.AvatarLevelFrom, avatarPlan.AvatarLevelTo, avatarPlan.Skills),
                CultivateType.CustomZZZAvatarMaterial,
                zzzAttributeMaterialId: avatarPlan.AttributeMaterialId,
                zzzProfessionMaterialId: avatarPlan.ProfessionMaterialId,
                zzzBossMaterialId: avatarPlan.BossMaterialId,
                zzzWeeklyBossMaterialId: avatarPlan.WeeklyBossMaterialId).ConfigureAwait(false);
        }

        if (result.Weapon is { } weaponPlan)
        {
            (bool succeed, ImmutableArray<CalculateItem> items) = await zzzCultivationMetadataService
                .CalcCustomWeaponPlanAsync(weaponPlan)
                .ConfigureAwait(false);

            if (!succeed || items.IsEmpty)
            {
                return;
            }

            await SaveCustomMaterialsAsync(
                items,
                LevelInformation.FromZZZWeapon(weaponPlan.WeaponLevelFrom, weaponPlan.WeaponLevelTo),
                CultivateType.CustomZZZWeaponMaterial,
                zzzComponentMaterialId: weaponPlan.ProfessionMaterialId).ConfigureAwait(false);
        }

        await taskContext.SwitchToMainThreadAsync();
        messenger.Send(InfoBarMessage.Success(SH.ViewModelCultivationCustomMaterialAdded));
        await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
    }

    [Command("RemoveProjectCommand")]
    private async Task RemoveProjectAsync(CultivateProject? project)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove project", "CultivationViewModel.Command"));

        if (project is null)
        {
            return;
        }

        ContentDialogResult result = await contentDialogFactory
            .CreateForConfirmCancelAsync(
                SH.ViewModelCultivationRemoveProjectTitle,
                SH.ViewModelCultivationRemoveProjectContent)
            .ConfigureAwait(false);

        if (result is not ContentDialogResult.Primary)
        {
            return;
        }

        await cultivationService.RemoveProjectAsync(project).ConfigureAwait(false);
        await taskContext.SwitchToMainThreadAsync();
        Projects?.MoveCurrentToFirst();
    }

    /// <summary>
    /// 按当前项目所属游戏取养成元数据上下文：绝区零项目走云端计算器上下文，
    /// 其余（原神）走本地元数据。返回 null 时各调用方按原逻辑清空或跳过。
    /// </summary>
    private async ValueTask<ICultivationMetadataContext?> GetCurrentMetadataContextAsync()
    {
        if (Projects?.CurrentItem is not { } project)
        {
            return null;
        }

        return project.Game switch
        {
            GachaGameType.ZZZ => await zzzCultivationMetadataService.GetContextAsync().ConfigureAwait(false),
            _ => metadataContext,
        };
    }

    private async ValueTask UpdateEntryCollectionAsync(CultivateProject? project)
    {
        if (project is null)
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        EntriesUpdating = true;

        try
        {
            ICultivationMetadataContext? context = await GetCurrentMetadataContextAsync();
            if (context is null)
            {
                return;
            }

            ObservableCollection<CultivateEntryView> entries = await cultivationService
                .GetCultivateEntryCollectionAsync(project, context)
                .ConfigureAwait(false);

            await taskContext.SwitchToMainThreadAsync();

            IAdvancedCollectionView<CultivateEntryView> entriesView = entries.AsAdvancedCollectionView();
            CultivateEntries = entriesView;

            // 条目变了，统计和背包都可能过期；只重建当前可见的那一页。
            statisticsDirty = true;
            inventoryDirty = true;

            await PublishVisibleTabAsync().ConfigureAwait(false);
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            EntriesUpdating = false;
        }
    }

    /// <summary>
    /// 重命名自定义材料计划条目：弹窗输入新名称，留空确认 = 恢复默认分类名。
    /// 仅对四类自定义条目生效（按钮已按 Type 控制可见性，这里再兜底校验）。
    /// </summary>
    [Command("RenameEntryCommand")]
    private async Task RenameEntryAsync(CultivateEntryView? entryView)
    {
        await taskContext.SwitchToMainThreadAsync();

        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Rename entry", "CultivationViewModel.Command"));

        if (entryView?.Entry is not { } entry)
        {
            return;
        }

        if (entry.Type is not (CultivateType.CustomAvatarMaterial or CultivateType.CustomWeaponMaterial
            or CultivateType.CustomZZZAvatarMaterial or CultivateType.CustomZZZWeaponMaterial))
        {
            return;
        }

        RenameCultivateEntryDialog dialog = await contentDialogFactory
            .CreateInstanceAsync<RenameCultivateEntryDialog>(serviceProvider)
            .ConfigureAwait(false);
        (bool isOk, string name) = await dialog.SelectAsync(entry.CustomName ?? string.Empty).ConfigureAwait(false);
        if (!isOk)
        {
            return;
        }

        await cultivationService
            .SaveCultivateEntryCustomNameAsync(entry.InnerId, string.IsNullOrWhiteSpace(name) ? null : name)
            .ConfigureAwait(false);

        await taskContext.SwitchToMainThreadAsync();
        messenger.Send(InfoBarMessage.Success(SH.ViewModelCultivationEntryModifySuccess));
        await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
    }

    [Command("RemoveEntryCommand")]
    private async Task RemoveEntryAsync(CultivateEntryView? entry)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Remove entry", "CultivationViewModel.Command"));

        if (entry is not null)
        {
            ArgumentNullException.ThrowIfNull(CultivateEntries);
            CultivateEntries.Remove(entry);
            await cultivationService.RemoveCultivateEntryAsync(entry.EntryId).ConfigureAwait(false);
            await UpdateStatisticsItemsAsync().ConfigureAwait(false);
        }
    }

    [Command("FinishStateCommand")]
    private async Task UpdateFinishedStateAsync(CultivateItemView? item)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Toggle item finish state", "CultivationViewModel.Command"));

        if (item is not null)
        {
            item.IsFinished = !item.IsFinished;
            cultivationService.SaveCultivateItem(item);
            await UpdateStatisticsItemsAsync().ConfigureAwait(false);
        }
    }

    [Command("SaveInventoryItemCommand")]
    private async Task SaveInventoryItemAsync(InventoryItemView? inventoryItem)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Save inventory item", "CultivationViewModel.Command"));

        if (inventoryItem is not null)
        {
            inventoryService.SaveInventoryItem(inventoryItem);
            await UpdateStatisticsItemsAsync().ConfigureAwait(false);
        }
    }

    [Command("RefreshInventoryByEmbeddedYaeCommand")]
    private async Task RefreshInventoryByEmbeddedYaeAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI("Refresh inventory", "CultivationViewModel.Command", [("source", "Embedded Yae")]));

        if (Projects?.CurrentItem is not { } project || project.Game is GachaGameType.ZZZ || metadataContext is null)
        {
            return;
        }

        if (!await embeddedYaeGate.EnsureElevatedAsync().ConfigureAwait(false))
        {
            return;
        }

        if (!await embeddedYaeGate.EnsureConfirmedAsync().ConfigureAwait(false))
        {
            return;
        }

        using (await EnterCriticalSectionAsync().ConfigureAwait(false))
        {
            EmbeddedYaeLaunchExecutionViewModel viewModel = serviceProvider.GetRequiredService<EmbeddedYaeLaunchExecutionViewModel>();
            if (!await viewModel.InitializeAsync().ConfigureAwait(false))
            {
                return;
            }

            RefreshOptions options = RefreshOptions.CreateForEmbeddedYae(project, yaeService, viewModel);
            await inventoryService.RefreshInventoryAsync(options).ConfigureAwait(false);

            await UpdateInventoryItemsAsync().ConfigureAwait(false);
            await UpdateStatisticsItemsAsync().ConfigureAwait(false);
        }
    }

    [Command("RefreshInventoryByCalculatorCommand")]
    private async Task RefreshInventoryByCalculatorAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI("Refresh inventory", "CultivationViewModel.Command", [("source", "Web Calculator")]));

        if (Projects?.CurrentItem is not { } project)
        {
            return;
        }

        if (project.Game is GachaGameType.ZZZ)
        {
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                ContentDialog dialog = await contentDialogFactory
                    .CreateForIndeterminateProgressAsync(SH.ViewModelCultivationZZZInventorySyncProgress)
                    .ConfigureAwait(false);

                using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
                {
                    await zzzCultivationMetadataService.SyncInventoryAsync(project).ConfigureAwait(false);

                    await UpdateInventoryItemsAsync().ConfigureAwait(false);
                    await UpdateStatisticsItemsAsync().ConfigureAwait(false);
                }
            }

            // 与原神保持一致：同步完成不弹提示条（进度对话框关闭即视为完成）。
            return;
        }

        if (metadataContext is null)
        {
            return;
        }

        using (await EnterCriticalSectionAsync().ConfigureAwait(false))
        {
            ContentDialog dialog = await contentDialogFactory
                .CreateForIndeterminateProgressAsync(SH.ViewModelCultivationRefreshInventoryProgress)
                .ConfigureAwait(false);

            using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
            {
                await inventoryService.RefreshInventoryAsync(RefreshOptions.CreateForWebCalculator(project, metadataContext)).ConfigureAwait(false);

                await UpdateInventoryItemsAsync().ConfigureAwait(false);
                await UpdateStatisticsItemsAsync().ConfigureAwait(false);
            }
        }
    }

    [Command("RefreshInventoryByBackpackArchiveCommand")]
    private async Task RefreshInventoryByBackpackArchiveAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI("Refresh inventory", "CultivationViewModel.Command", [("source", "Backpack Archive")]));

        if (Projects?.CurrentItem is not { } project || project.Game is GachaGameType.ZZZ || metadataContext is null)
        {
            return;
        }

        BackpackArchivePickerDialog dialog = await contentDialogFactory.CreateInstanceAsync<BackpackArchivePickerDialog>(serviceProvider).ConfigureAwait(false);
        (bool isOk, BackpackArchive archive) = await dialog.GetSelectedArchiveAsync().ConfigureAwait(false);

        if (!isOk || archive is null)
        {
            return;
        }

        using (await EnterCriticalSectionAsync().ConfigureAwait(false))
        {
            ContentDialog waitDialog = await contentDialogFactory
                .CreateForIndeterminateProgressAsync(SH.ViewModelCultivationRefreshInventoryProgress)
                .ConfigureAwait(false);

            using (await contentDialogFactory.BlockAsync(waitDialog).ConfigureAwait(false))
            {
                ImmutableArray<BackpackItem> backpackItems = backpackService.GetBackpackItemImmutableArrayByArchiveId(archive.InnerId);
                inventoryService.SaveInventoryItemsFromBackpackArchive(project, backpackItems, metadataContext);

                await UpdateInventoryItemsAsync().ConfigureAwait(false);
                await UpdateStatisticsItemsAsync().ConfigureAwait(false);
            }
        }
    }

    [Command("SyncAvatarInfoByHoyolabGameRecordCommand")]
    private async Task SyncAvatarInfoByHoyolabGameRecordAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI("Sync avatar info", "CultivationViewModel.Command", [("source", "Hoyolab game record")]));

        if (Projects?.CurrentItem is not { } project || CultivateEntries is null)
        {
            return;
        }

        if (project.Game is GachaGameType.ZZZ)
        {
            await SyncZzzAvatarInfoAsync(project).ConfigureAwait(false);
            return;
        }

        if (metadataContext is not { } context)
        {
            return;
        }

        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        try
        {
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                ContentDialog progressDialog = await contentDialogFactory
                    .CreateForIndeterminateProgressAsync(SH.ViewModelCultivationSyncAvatarInfoProgress)
                    .ConfigureAwait(false);

                int updated = 0;
                int skipped = 0;

                using (await contentDialogFactory.BlockAsync(progressDialog).ConfigureAwait(false))
                {
                    ImmutableArray<CultivateEntryView> entries = [.. CultivateEntries.Source];

                    (ImmutableArray<Model.Entity.AvatarInfo> avatarInfos, bool fetched) = await avatarInfoRepositoryOperation
                        .UpdateDbAvatarInfosAsync(userAndUid, CancellationToken)
                        .ConfigureAwait(false);

                    if (!fetched)
                    {
                        // 拉取/校验失败时 ResponseValidator 已弹错误 InfoBar，保留既有计划不动。
                        return;
                    }

                    Dictionary<AvatarId, DetailedCharacter> characterMap = [];
                    foreach (ref readonly Model.Entity.AvatarInfo avatarInfo in avatarInfos.AsSpan())
                    {
                        if (avatarInfo.Info2 is { } character)
                        {
                            characterMap[character.Base.Id] = character;
                        }
                    }

                    if (characterMap.Count is 0)
                    {
                        messenger.Send(InfoBarMessage.Information(SH.ViewModelCultivationSyncAvatarInfoNoCharacter));
                        return;
                    }

                    foreach (CultivateEntryView entryView in entries)
                    {
                        if (entryView.Type is not Model.Entity.Primitive.CultivateType.AvatarAndSkill)
                        {
                            continue;
                        }

                        if (entryView.Entry.LevelInformation is not { } levelInfo)
                        {
                            ++skipped;
                            continue;
                        }

                        if (!characterMap.TryGetValue(entryView.Id, out DetailedCharacter? character))
                        {
                            ++skipped;
                            continue;
                        }

                        if (!context.IdAvatarMap.TryGetValue(entryView.Id, out Model.Metadata.Avatar.Avatar? avatar))
                        {
                            ++skipped;
                            continue;
                        }

                        if (avatar.SkillDepot.CompositeSkillsNoInherents is not [{ } skillA, { } skillE, { } skillQ, ..])
                        {
                            ++skipped;
                            continue;
                        }

                        if (levelInfo.AvatarLevelTo is 0U || levelInfo.SkillALevelTo is 0U || levelInfo.SkillELevelTo is 0U || levelInfo.SkillQLevelTo is 0U)
                        {
                            ++skipped;
                            continue;
                        }

                        // The game record skill id matches the metadata proud skill id.
                        // 用 GroupBy 兜底：接口若返回重复 skill_id 不能让整次同步抛异常。
                        FrozenDictionary<SkillId, SkillLevel> talents = character.Skills
                            .GroupBy(static s => s.SkillId)
                            .ToFrozenDictionary(static g => g.Key, static g => g.First().Level);

                        // 战绩接口的天赋等级是含命座加成的显示值（3 命 +3 元素战技、5 命 +3 元素爆发、
                        // 达达利亚固有天赋 +1 普攻），养成消耗只认基础等级：用显示值会让「当前 11（8+3）→ 目标 10」
                        // 显示成降级，材料也算成 0。元数据命座数对不上（旅行者占位）时按无加成处理。
                        ConstellationExtraLevels.TryCompute(
                            avatar.SkillDepot,
                            character.Constellations,
                            out _,
                            out FrozenDictionary<SkillId, SkillLevel> extraLevels);

                        if (!talents.TryGetValue(skillA.Id, out SkillLevel talentA)
                            || !talents.TryGetValue(skillE.Id, out SkillLevel talentE)
                            || !talents.TryGetValue(skillQ.Id, out SkillLevel talentQ))
                        {
                            ++skipped;
                            continue;
                        }

                        AvatarPromotionDelta delta = new()
                        {
                            AvatarId = avatar.Id,
                            AvatarLevelCurrent = Math.Min((uint)character.Base.Level, levelInfo.AvatarLevelTo),
                            AvatarLevelTarget = levelInfo.AvatarLevelTo,
                            AvatarPromoteLevel = character.Base.PromoteLevel,
                            SkillList =
                            [
                                new PromotionDelta { Id = skillA.GroupId, LevelCurrent = Math.Min(ToBaseTalentLevel(talentA, extraLevels, skillA.Id), levelInfo.SkillALevelTo), LevelTarget = levelInfo.SkillALevelTo },
                                new PromotionDelta { Id = skillE.GroupId, LevelCurrent = Math.Min(ToBaseTalentLevel(talentE, extraLevels, skillE.Id), levelInfo.SkillELevelTo), LevelTarget = levelInfo.SkillELevelTo },
                                new PromotionDelta { Id = skillQ.GroupId, LevelCurrent = Math.Min(ToBaseTalentLevel(talentQ, extraLevels, skillQ.Id), levelInfo.SkillQLevelTo), LevelTarget = levelInfo.SkillQLevelTo },
                            ],
                        };

                        LevelInformation levelInformation = LevelInformation.From(delta);
                        if (IsSameLevelInformation(levelInfo, levelInformation))
                        {
                            ++skipped;
                            continue;
                        }

                        CalculateBatchConsumption batchConsumption = OfflineCalculator.CalculateWikiAvatarConsumption(delta, avatar);
                        if (batchConsumption.OverallConsume.IsEmpty)
                        {
                            // 等级/天赋已达到或超过计划目标（delta 已夹到目标值，From == To）时材料自然是空的；
                            // 不能因此跳过，否则当前等级永远停在创建计划时的旧值（例如实际 90 仍显示 60）。
                            // 保留条目但写回达到目标后的等级信息并清掉旧材料；未能证明全部达标的空结果仍跳过，避免误清。
                            if (IsAllTargetsReached(levelInformation))
                            {
                                CopyLevelInformation(levelInfo, levelInformation);
                                await cultivationService.SaveEntryLevelInformationAsync(levelInfo).ConfigureAwait(false);
                                await cultivationService.ReplaceEntryItemsAsync(entryView.Entry.InnerId, [], broadcast: false).ConfigureAwait(false);
                                ++updated;
                                continue;
                            }

                            ++skipped;
                            continue;
                        }

                        InputConsumption input = new()
                        {
                            Type = Model.Entity.Primitive.CultivateType.AvatarAndSkill,
                            ItemId = avatar.Id,
                            Items = batchConsumption.OverallConsume,
                            LevelInformation = levelInformation,
                            Strategy = ConsumptionSaveStrategyKind.OverwriteExisting,
                        };

                        await cultivationService.SaveConsumptionAsync(input).ConfigureAwait(false);
                        ++updated;
                    }

                    await UpdateEntryCollectionAsync(project).ConfigureAwait(false);
                }

                InfoBarMessage message = updated > 0
                    ? InfoBarMessage.Success(SH.FormatViewModelCultivationSyncAvatarInfoCompleted(updated, skipped))
                    : skipped > 0
                        ? InfoBarMessage.Information(SH.ViewModelCultivationSyncAvatarInfoNoChanges)
                        : InfoBarMessage.Information(SH.ViewModelCultivationSyncAvatarInfoNoCharacter);

                messenger.Send(message);
            }
        }
        catch (OperationCanceledException)
        {
            // 页面卸载/取消：保留计划不动。
        }
    }

    /// <summary>
    /// 绝区零模式「同步角色信息」：拉取米游社绝区零战绩，把当前等级与六类技能等级
    /// 写回当前项目全部 ZZZ 条目的 From 值（To 不动，材料维持建条目快照）。
    /// </summary>
    private async ValueTask SyncZzzAvatarInfoAsync(CultivateProject project)
    {
        try
        {
        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        using (await EnterCriticalSectionAsync().ConfigureAwait(false))
        {
            ContentDialog progressDialog = await contentDialogFactory
                .CreateForIndeterminateProgressAsync(SH.ViewModelCultivationSyncAvatarInfoProgress)
                .ConfigureAwait(false);

            int updated = 0;
            int skipped = 0;

            using (await contentDialogFactory.BlockAsync(progressDialog).ConfigureAwait(false))
            {
                ImmutableArray<CultivateEntryView> entries = [.. CultivateEntries!.Source];

                await taskContext.SwitchToBackgroundAsync();

                // 米游社要求 x-rpc-device_fp 必须是「已注册」的设备指纹：实测缺失或未注册的随机值
                // 一律返回 10041。指纹为空时先补打一次；仍被 10041 拒绝时强制重打并重试一次
                // （只重试基础列表这一条，重试成功后批量详情自然带上新指纹）。
                Ellen.Launcher.ViewModel.User.User? bindingUser = await userService.GetCurrentUserAsync().ConfigureAwait(false);

                if (!userAndUid.User.IsOversea
                    && bindingUser is not null
                    && string.IsNullOrEmpty(userAndUid.User.Fingerprint))
                {
                    await userFingerprintService.TryInitializeAsync(bindingUser, CancellationToken).ConfigureAwait(false);
                }

                if (await GetFirstZZZGameRoleAsync(userAndUid.User).ConfigureAwait(false) is not { } role)
                {
                    messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
                    return;
                }

                using (IServiceScope scope = serviceProvider.CreateScope())
                {
                    IZZZGameRecordClient gameRecordClient = scope.ServiceProvider.GetRequiredService<IZZZGameRecordClient>();

                    Response<ZZZAvatarListWrapper<ZZZAvatarBasic>> basicResponse = await gameRecordClient
                        .GetZZZAgentsAsync(userAndUid.User, role.GameUid, role.Region, CancellationToken)
                        .ConfigureAwait(false);

                    if (basicResponse.ReturnCode is 10041 && !userAndUid.User.IsOversea && bindingUser is not null)
                    {
                        await userFingerprintService
                            .TryInitializeAsync(bindingUser, CancellationToken, forceRefresh: true)
                            .ConfigureAwait(false);

                        basicResponse = await gameRecordClient
                            .GetZZZAgentsAsync(userAndUid.User, role.GameUid, role.Region, CancellationToken)
                            .ConfigureAwait(false);
                    }

                    if (!ResponseValidator.TryValidate(basicResponse, scope.ServiceProvider, out ZZZAvatarListWrapper<ZZZAvatarBasic>? basicWrapper))
                    {
                        messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
                        return;
                    }

                    Dictionary<uint, ZZZAvatarBasic> basicById = [];
                    foreach (ZZZAvatarBasic basic in basicWrapper.List)
                    {
                        basicById[(uint)basic.Id] = basic;
                    }

                    // 游戏记录 avatar detail 的武器当前等级（weapon_id → level），供 ZZZWeapon 条目同步 WeaponLevelFrom。
                    Dictionary<uint, uint> weaponLevelById = [];
                    HashSet<uint> fetchedAvatarIds = [];

                    // 循环体内含 await，不能用 ReadOnlySpan 遍历；只对条目涉及的代理人拉详情，防风控每次请求后等待。
                    async ValueTask<ZZZFullAgent?> FetchAgentDetailAsync(uint avatarId, CancellationToken token)
                    {
                        Response<JsonElement> detailResponse = await gameRecordClient
                            .GetZZZAgentInfoAsync(userAndUid.User, role.GameUid, role.Region, (int)avatarId, token)
                            .ConfigureAwait(false);

                        await Task.Delay(200, token).ConfigureAwait(false);

                        if (detailResponse.ReturnCode is 0 && detailResponse.Data.ValueKind is JsonValueKind.Object)
                        {
                            try
                            {
                                return detailResponse.Data.Deserialize<ZZZAvatarListWrapper<ZZZFullAgent>>()?.List.FirstOrDefault();
                            }
                            catch
                            {
                                // 单条详情解析失败时仅跳过技能同步，等级行照常写回。
                            }
                        }

                        return null;
                    }

                    foreach (CultivateEntryView entryView in entries)
                    {
                        if (entryView.Type is not Model.Entity.Primitive.CultivateType.ZZZAvatar
                            || entryView.Entry.LevelInformation is not { } levelInfo
                            || !basicById.TryGetValue(entryView.Id, out ZZZAvatarBasic? basic))
                        {
                            if (entryView.Type is not Model.Entity.Primitive.CultivateType.ZZZWeapon)
                            {
                                ++skipped;
                            }

                            continue;
                        }

                        fetchedAvatarIds.Add(entryView.Id);
                        ZZZFullAgent? fullAgent = await FetchAgentDetailAsync(entryView.Id, CancellationToken).ConfigureAwait(false);

                        if (fullAgent?.Weapon is { } weapon && weapon.Id > 0)
                        {
                            weaponLevelById.TryAdd((uint)weapon.Id, (uint)weapon.Level);
                        }

                        levelInfo.AvatarLevelFrom = (uint)basic.Level;

                        if (fullAgent is not null)
                        {
                            // skill_type 映射：0→普攻、1→特殊技、2→闪避、3→连携技、5→核心技、6→支援技；找不到的技能跳过。
                            // 战绩接口给的是含影画加成的显示值，落库前折算成基础等级：否则「当前 13 → 目标 12」
                            // 会显示成降级，翻面编辑框又按 12 上限截断，两边对不上（见 ZzzSkillLevelRules）。
                            foreach (ZZZSkill skill in fullAgent.Skills)
                            {
                                uint baseLevel = ZzzSkillLevelRules.ToBaseLevel((uint)skill.SkillType, skill.Level, fullAgent.Rank);

                                switch (skill.SkillType)
                                {
                                    case 0: levelInfo.ZzzSkillAttackFrom = baseLevel; break;
                                    case 1: levelInfo.ZzzSkillSpecialFrom = baseLevel; break;
                                    case 2: levelInfo.ZzzSkillDodgeFrom = baseLevel; break;
                                    case 3: levelInfo.ZzzSkillChainFrom = baseLevel; break;
                                    case 5: levelInfo.ZzzSkillCoreFrom = baseLevel; break;
                                    case 6: levelInfo.ZzzSkillSupportFrom = baseLevel; break;
                                }
                            }
                        }

                        await cultivationService.SaveEntryLevelInformationAsync(levelInfo).ConfigureAwait(false);
                        ++updated;
                    }

                    // 音擎条目（ZZZWeapon）：把 WeaponLevelFrom 更新为游戏记录的武器当前等级，目标等级（To）不动。
                    // 代理人条目详情顺带收集了武器等级；持有者没有代理人条目时，对未拉过详情的代理人补拉，直到全部解析。
                    List<CultivateEntryView> unresolvedWeaponEntries = [];
                    foreach (CultivateEntryView entryView in entries)
                    {
                        if (entryView.Type is Model.Entity.Primitive.CultivateType.ZZZWeapon && entryView.Entry.LevelInformation is not null)
                        {
                            if (weaponLevelById.TryGetValue(entryView.Id, out uint weaponLevel))
                            {
                                entryView.Entry.LevelInformation!.WeaponLevelFrom = weaponLevel;
                                await cultivationService.SaveEntryLevelInformationAsync(entryView.Entry.LevelInformation!).ConfigureAwait(false);
                                ++updated;
                            }
                            else
                            {
                                unresolvedWeaponEntries.Add(entryView);
                            }
                        }
                    }

                    foreach (uint avatarId in basicById.Keys)
                    {
                        if (unresolvedWeaponEntries.Count is 0 || fetchedAvatarIds.Contains(avatarId))
                        {
                            continue;
                        }

                        fetchedAvatarIds.Add(avatarId);
                        ZZZFullAgent? agentDetail = await FetchAgentDetailAsync(avatarId, CancellationToken).ConfigureAwait(false);

                        if (agentDetail?.Weapon is { } weapon && weapon.Id > 0)
                        {
                            weaponLevelById.TryAdd((uint)weapon.Id, (uint)weapon.Level);
                        }

                        for (int i = unresolvedWeaponEntries.Count - 1; i >= 0; i--)
                        {
                            if (weaponLevelById.TryGetValue(unresolvedWeaponEntries[i].Id, out uint weaponLevel))
                            {
                                unresolvedWeaponEntries[i].Entry.LevelInformation!.WeaponLevelFrom = weaponLevel;
                                await cultivationService.SaveEntryLevelInformationAsync(unresolvedWeaponEntries[i].Entry.LevelInformation!).ConfigureAwait(false);
                                unresolvedWeaponEntries.RemoveAt(i);
                                ++updated;
                            }
                        }
                    }

                    skipped += unresolvedWeaponEntries.Count;
                }

                await UpdateEntryCollectionAsync(project).ConfigureAwait(false);
            }

            InfoBarMessage message = updated > 0
                ? InfoBarMessage.Success(SH.FormatViewModelCultivationSyncAvatarInfoCompleted(updated, skipped))
                : skipped > 0
                    ? InfoBarMessage.Information(SH.ViewModelCultivationSyncAvatarInfoNoChanges)
                    : InfoBarMessage.Information(SH.ViewModelCultivationSyncAvatarInfoNoCharacter);

            messenger.Send(message);
        }
            }
        catch (OperationCanceledException)
        {
            // 页面卸载/取消：保留计划不动。
        }
    }

    private async ValueTask<ZZZUserGameRole?> GetFirstZZZGameRoleAsync(Model.Entity.User user)
    {
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            BindingClient bindingClient = scope.ServiceProvider.GetRequiredService<BindingClient>();

            Response<ListWrapper<ZZZUserGameRole>> resp = await bindingClient
                .GetZZZUserGameRolesAsync(user, CancellationToken)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ListWrapper<ZZZUserGameRole>? list))
            {
                return default;
            }

            return list.List.FirstOrDefault();
        }
    }

    private static bool IsAllTargetsReached(LevelInformation info)
    {
        return info.AvatarLevelFrom >= info.AvatarLevelTo
            && info.SkillALevelFrom >= info.SkillALevelTo
            && info.SkillELevelFrom >= info.SkillELevelTo
            && info.SkillQLevelFrom >= info.SkillQLevelTo
            && info.AvatarLevelTo is not 0U;
    }

    private static void CopyLevelInformation(CultivateEntryLevelInformation target, LevelInformation source)
    {
        target.AvatarLevelFrom = source.AvatarLevelFrom;
        target.AvatarLevelTo = source.AvatarLevelTo;
        target.AvatarIsPromoting = source.AvatarIsPromoting;
        target.SkillALevelFrom = source.SkillALevelFrom;
        target.SkillALevelTo = source.SkillALevelTo;
        target.SkillELevelFrom = source.SkillELevelFrom;
        target.SkillELevelTo = source.SkillELevelTo;
        target.SkillQLevelFrom = source.SkillQLevelFrom;
        target.SkillQLevelTo = source.SkillQLevelTo;
    }

    /// <summary>把含命座加成的天赋等级折算成基础等级（下限 1）。</summary>
    private static uint ToBaseTalentLevel(SkillLevel total, FrozenDictionary<SkillId, SkillLevel> extraLevels, SkillId skillId)
    {
        uint level = (uint)total;
        uint extra = extraLevels.TryGetValue(skillId, out SkillLevel bonus) ? (uint)bonus : 0U;
        return level > extra ? level - extra : 1U;
    }

    private static bool IsSameLevelInformation(CultivateEntryLevelInformation current, LevelInformation updated)
    {
        return current.AvatarLevelFrom == updated.AvatarLevelFrom
            && current.AvatarLevelTo == updated.AvatarLevelTo
            && current.AvatarIsPromoting == updated.AvatarIsPromoting
            && current.SkillALevelFrom == updated.SkillALevelFrom
            && current.SkillALevelTo == updated.SkillALevelTo
            && current.SkillELevelFrom == updated.SkillELevelFrom
            && current.SkillELevelTo == updated.SkillELevelTo
            && current.SkillQLevelFrom == updated.SkillQLevelFrom
            && current.SkillQLevelTo == updated.SkillQLevelTo;
    }

    [Command("ClearInventoryCommand")]
    private async Task ClearInventoryAsync(CultivateProject? project)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Clear inventory", "CultivationViewModel.Command"));

        if (project is null)
        {
            return;
        }

        ContentDialogResult result = await contentDialogFactory
            .CreateForConfirmCancelAsync(
                SH.ViewModelCultivationClearInventoryTitle,
                SH.ViewModelCultivationClearInventoryContent)
            .ConfigureAwait(false);

        if (result is not ContentDialogResult.Primary)
        {
            return;
        }

        ContentDialog dialog = await contentDialogFactory
            .CreateForIndeterminateProgressAsync(SH.ViewModelCultivationClearInventoryProgress)
            .ConfigureAwait(false);
        using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
        {
            inventoryService.RemoveInventoryItems(project);

            await UpdateInventoryItemsAsync().ConfigureAwait(false);
            await UpdateStatisticsItemsAsync().ConfigureAwait(false);
        }
    }

    [Command("RefreshStatisticsItemsCommand")]
    private async Task UpdateStatisticsItemsAsync()
    {
        statisticsDirty = true;
        await PublishVisibleTabAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 重建统计集合（串行 + 合并）。
    /// </summary>
    /// <remarks>
    /// 勾选完成状态、拖动库存数量框都会连续触发重建，而一次重建要重算 500 多条统计。
    /// 这里保证同一时刻只跑一个重建，期间到来的请求只记一次、跑完再补一轮：
    /// 既不会堆积上百个并发重建，最终结果也对应最后一次操作。
    /// </remarks>
    private async ValueTask RefreshStatisticsItemsCoreAsync()
    {
        Interlocked.Increment(ref statisticsRefreshQueued);
        await statisticsRefreshGate.WaitAsync().ConfigureAwait(false);
        try
        {
            while (Interlocked.Exchange(ref statisticsRefreshQueued, 0) > 0)
            {
                await BuildAndPublishStatisticsAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            statisticsRefreshGate.Release();
        }
    }

    private async ValueTask BuildAndPublishStatisticsAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI("Refresh statistics items", "CultivationViewModel.Command"));

        await taskContext.SwitchToMainThreadAsync();

        // 离开统计页后不再白算；保留 dirty 标记，等用户切回来再算。
        if (!IsStatisticsVisible)
        {
            return;
        }

        ObservableCollection<StatisticsCultivateItem>? previous = StatisticsItems;

        if (Projects?.CurrentItem is not { } project)
        {
            StatisticsItems = null;
            ResinStatistics = null;
            BatteryStatistics = null;
            statisticsDirty = false;
            return;
        }

        ICultivationMetadataContext? context = await GetCurrentMetadataContextAsync();
        if (context is null)
        {
            return;
        }

        await taskContext.SwitchToBackgroundAsync();

        CancellationToken token = exclusiveTokenProvider.GetNewToken();
        StatisticsCultivateItemCollection statistics;
        ResinStatistics? resinStatistics;
        BatteryStatistics? batteryStatistics;
        try
        {
            statistics = await cultivationService.GetStatisticsCultivateItemCollectionAsync(project, context, token).ConfigureAwait(false);
            if (AutoSynthesisPreview)
            {
                statistics.AutoSynthesize(context.ResultMaterialIdCombineMap);
            }

            if (project.Game is GachaGameType.ZZZ)
            {
                // 绝区零没有树脂概念：计算电量预估，树脂保持为空。
                resinStatistics = null;
                batteryStatistics = await zzzBatteryStatisticsService.GetBatteryStatisticsAsync(statistics, context, token).ConfigureAwait(false);
            }
            else
            {
                batteryStatistics = null;
                resinStatistics = await cultivationService.GetResinStatisticsAsync(statistics, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (IncompleteFirst)
        {
            statistics.SortAsIncompleteFirst();
        }

        await taskContext.SwitchToMainThreadAsync();

        /* 内容与当前已发布的完全一致时直接跳过赋值。
           重新赋 ItemsSource 会让列表把已实例化的卡片全部拆掉重建、滚动位置被拉回顶部，
           而勾选一个完成状态其实并不会改变统计数字（Current 来自背包、Count 来自条目），
           这条路径就是最常见的情况。 */
        if (previous is not null && IsSameStatistics(previous, statistics))
        {
            statisticsDirty = false;
            return;
        }

        StatisticsItems = statistics.ToObservableCollection();
        ResinStatistics = resinStatistics;
        BatteryStatistics = batteryStatistics;
        statisticsDirty = false;
    }

    private static bool IsSameStatistics(ObservableCollection<StatisticsCultivateItem> previous, StatisticsCultivateItemCollection next)
    {
        int index = 0;
        foreach (StatisticsCultivateItem item in next)
        {
            if (item.ExcludedFromPresentation)
            {
                continue;
            }

            if (index >= previous.Count)
            {
                return false;
            }

            StatisticsCultivateItem old = previous[index++];
            if (!old.Inner.Id.Equals(item.Inner.Id) || old.Count != item.Count || old.Current != item.Current)
            {
                return false;
            }
        }

        return index == previous.Count;
    }

    private async ValueTask UpdateInventoryItemsAsync()
    {
        inventoryDirty = true;
        await PublishVisibleTabAsync().ConfigureAwait(false);
    }

    private async ValueTask RefreshInventoryItemsCoreAsync()
    {
        if (Projects?.CurrentItem is not { } project)
        {
            await taskContext.SwitchToMainThreadAsync();
            InventoryItems = [];
            inventoryDirty = false;
            return;
        }

        ICultivationMetadataContext? context = await GetCurrentMetadataContextAsync();
        if (context is null)
        {
            await taskContext.SwitchToMainThreadAsync();
            InventoryItems = [];
            inventoryDirty = false;
            return;
        }

        /* 这一步包含一次库存查询 + 对一万多个材料的枚举判定，原先整段跑在 UI 线程上，
           切到背包页或刷新库存时会明显卡一下。视图对象是纯 CLR 对象，构造放后台即可。 */
        await taskContext.SwitchToBackgroundAsync();
        ImmutableArray<InventoryItemView> items = inventoryService.GetInventoryItemViews(context, project, SaveInventoryItemCommand);

        await taskContext.SwitchToMainThreadAsync();
        InventoryItems = items;
        inventoryDirty = false;
    }

    [Command("ModifyEntryCommand")]
    private async Task ModifyEntryAsync(CultivateEntryView? entryView)
    {
        await taskContext.SwitchToMainThreadAsync();

        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Modify entry", "CultivationViewModel.Command"));

        if (entryView?.Entry is not { } entry)
        {
            return;
        }

        if (entry.Type is Model.Entity.Primitive.CultivateType.ZZZAvatar or Model.Entity.Primitive.CultivateType.CustomZZZAvatarMaterial
            or Model.Entity.Primitive.CultivateType.ZZZWeapon or Model.Entity.Primitive.CultivateType.CustomZZZWeaponMaterial)
        {
            if (entry.LevelInformation is not { } zzzInfo)
            {
                return;
            }

            // NumberBox 输入非法时 Value 可能是 NaN，统一夹取到合法区间（NaN 归最低档）。
            static uint ClampToUint(double value, uint min, uint max)
            {
                return (uint)Math.Clamp(double.IsFinite(value) ? value : min, min, max);
            }

            bool isWeapon = entry.Type is Model.Entity.Primitive.CultivateType.ZZZWeapon or Model.Entity.Primitive.CultivateType.CustomZZZWeaponMaterial;

            if (isWeapon)
            {
                zzzInfo.WeaponLevelFrom = ClampToUint(entryView.ZzzLevelFrom, 1, 60);
                zzzInfo.WeaponLevelTo = ClampToUint(entryView.ZzzLevelTo, 1, 60);
            }
            else
            {
                zzzInfo.AvatarLevelFrom = ClampToUint(entryView.ZzzLevelFrom, 1, 60);
                zzzInfo.AvatarLevelTo = ClampToUint(entryView.ZzzLevelTo, 1, 60);

                if (entryView.ZzzSkillEdits is { } skillEdits)
                {
                    foreach (ZzzSkillEdit skillEdit in skillEdits)
                    {
                        uint from = ClampToUint(skillEdit.From, 1, skillEdit.Max);
                        uint to = ClampToUint(skillEdit.To, 1, skillEdit.Max);
                        switch (skillEdit.Name)
                        {
                            case CultivateEntryView.ZzzSkillNameAttack: zzzInfo.ZzzSkillAttackFrom = from; zzzInfo.ZzzSkillAttackTo = to; break;
                            case CultivateEntryView.ZzzSkillNameDodge: zzzInfo.ZzzSkillDodgeFrom = from; zzzInfo.ZzzSkillDodgeTo = to; break;
                            case CultivateEntryView.ZzzSkillNameSupport: zzzInfo.ZzzSkillSupportFrom = from; zzzInfo.ZzzSkillSupportTo = to; break;
                            case CultivateEntryView.ZzzSkillNameSpecial: zzzInfo.ZzzSkillSpecialFrom = from; zzzInfo.ZzzSkillSpecialTo = to; break;
                            case CultivateEntryView.ZzzSkillNameChain: zzzInfo.ZzzSkillChainFrom = from; zzzInfo.ZzzSkillChainTo = to; break;
                            case CultivateEntryView.ZzzSkillNameCore: zzzInfo.ZzzSkillCoreFrom = from; zzzInfo.ZzzSkillCoreTo = to; break;
                        }
                    }
                }
            }

            // 按编辑后的等级/技能用内置静态表离线复算材料，成功后才落库，避免「数值变了材料没变」。
            (bool recalculated, ImmutableArray<CalculateItem> recalculatedItems, ZzzMaterialFamilies families) =
                await RecalculateZzzEntryAsync(entry, entryView, zzzInfo).ConfigureAwait(false);

            if (!recalculated)
            {
                // 本地材料缓存为空（尚未拉取过代理人数据）时无法离线计算，重建条目让界面回到库内旧值。
                await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
                return;
            }

            await cultivationService.SaveEntryLevelInformationAsync(zzzInfo).ConfigureAwait(false);

            if (families.PersistFamilies)
            {
                await cultivationService.SaveEntryZzzMaterialFamiliesAsync(
                    entry.InnerId,
                    families.Attribute,
                    families.Profession,
                    families.Boss,
                    families.Weekly,
                    families.Component).ConfigureAwait(false);
            }

            await cultivationService.ReplaceEntryItemsAsync(entry.InnerId, recalculatedItems).ConfigureAwait(false);

            await taskContext.SwitchToMainThreadAsync();
            messenger.Send(InfoBarMessage.Success(SH.ViewModelCultivationEntryModifySuccess));

            await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
            return;
        }

        // 原神自定义材料计划：按编辑后的角色/技能/武器等级，用创建时保存的材料选择离线复算。
        if (entry.Type is CultivateType.CustomAvatarMaterial or CultivateType.CustomWeaponMaterial)
        {
            if (entry.LevelInformation is not { } customInfo)
            {
                return;
            }

            static uint ClampToUint(double value, uint min, uint max)
            {
                return (uint)Math.Clamp(double.IsFinite(value) ? value : min, min, max);
            }

            AvatarPromotionDelta customDelta = new();
            ImmutableArray<CalculateItem> customItems;

            if (entry.Type is CultivateType.CustomAvatarMaterial)
            {
                customInfo.AvatarLevelFrom = ClampToUint(entryView.CustomAvatarLevelFrom, 1, 90);
                customInfo.AvatarLevelTo = ClampToUint(entryView.CustomAvatarLevelTo, 1, 90);

                if (entryView.CustomSkillEdits is { } skillEdits)
                {
                    foreach (ZzzSkillEdit skillEdit in skillEdits)
                    {
                        uint from = ClampToUint(skillEdit.From, 1, skillEdit.Max);
                        uint to = ClampToUint(skillEdit.To, 1, skillEdit.Max);
                        switch (skillEdit.Name)
                        {
                            case CultivateEntryView.GenshinSkillNameA: customInfo.SkillALevelFrom = from; customInfo.SkillALevelTo = to; break;
                            case CultivateEntryView.GenshinSkillNameE: customInfo.SkillELevelFrom = from; customInfo.SkillELevelTo = to; break;
                            case CultivateEntryView.GenshinSkillNameQ: customInfo.SkillQLevelFrom = from; customInfo.SkillQLevelTo = to; break;
                        }
                    }
                }

                customDelta.AvatarId = 1U;
                customDelta.AvatarLevelCurrent = customInfo.AvatarLevelFrom;
                customDelta.AvatarLevelTarget = customInfo.AvatarLevelTo;
                customDelta.AvatarPromoteLevel = (uint)BaseValueInfoConverter.GetPromoteLevel(customInfo.AvatarLevelFrom, 100U, true);
                customDelta.SkillList =
                [
                    new PromotionDelta { Id = 1U, LevelCurrent = customInfo.SkillALevelFrom, LevelTarget = customInfo.SkillALevelTo },
                    new PromotionDelta { Id = 2U, LevelCurrent = customInfo.SkillELevelFrom, LevelTarget = customInfo.SkillELevelTo },
                    new PromotionDelta { Id = 3U, LevelCurrent = customInfo.SkillQLevelFrom, LevelTarget = customInfo.SkillQLevelTo },
                ];

                CustomAvatarMaterialSelection? selection = CustomMaterialSelectionJson.DeserializeAvatar(entry.CustomSelectionJson);
                if (selection is null || !selection.IsConfigured)
                {
                    // 旧版条目没有保存材料选择：按条目已有的材料 ID 反推，避免必须删除重建。
                    selection = metadataContext is { } recoveryContext
                        ? CustomMaterialSelectionRecovery.TryRecoverAvatar(entryView.Items.Select(static item => item.Entity.ItemId), recoveryContext)
                        : null;
                }

                if (selection is null || !selection.IsConfigured)
                {
                    messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning));
                    await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
                    return;
                }

                customItems = OfflineCalculator.CalculateCustomAvatarConsumption(customDelta, selection);
            }
            else
            {
                customInfo.WeaponLevelFrom = ClampToUint(entryView.CustomWeaponLevelFrom, 1, 90);
                customInfo.WeaponLevelTo = ClampToUint(entryView.CustomWeaponLevelTo, 1, 90);

                customDelta.Weapon = new PromotionDelta
                {
                    Id = 1U,
                    LevelCurrent = customInfo.WeaponLevelFrom,
                    LevelTarget = customInfo.WeaponLevelTo,
                    WeaponPromoteLevel = (uint)BaseValueInfoConverter.GetPromoteLevel(customInfo.WeaponLevelFrom, 90U, true),
                };

                CustomWeaponMaterialSelection? selection = CustomMaterialSelectionJson.DeserializeWeapon(entry.CustomSelectionJson);
                if (selection is null || !selection.IsConfigured)
                {
                    // 旧版条目没有保存材料选择：按条目已有的材料 ID 反推，避免必须删除重建。
                    selection = metadataContext is { } recoveryContext
                        ? CustomMaterialSelectionRecovery.TryRecoverWeapon(entryView.Items.Select(static item => item.Entity.ItemId), recoveryContext)
                        : null;
                }

                if (selection is null || !selection.IsConfigured)
                {
                    messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning));
                    await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
                    return;
                }

                customItems = OfflineCalculator.CalculateCustomWeaponConsumption(customDelta, selection);
            }

            if (customItems.IsEmpty)
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddNoConsumptionWarning));
                await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
                return;
            }

            await cultivationService.SaveEntryLevelInformationAsync(customInfo).ConfigureAwait(false);
            await cultivationService.ReplaceEntryItemsAsync(entry.InnerId, customItems).ConfigureAwait(false);

            await taskContext.SwitchToMainThreadAsync();
            messenger.Send(InfoBarMessage.Success(SH.ViewModelCultivationEntryModifySuccess));

            await UpdateEntryCollectionAsync(Projects?.CurrentItem).ConfigureAwait(false);
            return;
        }

        if (metadataContext is null || Projects?.CurrentItem is null)
        {
            return;
        }

        AvatarPromotionDelta delta = new();

        switch (entry.Type)
        {
            case Model.Entity.Primitive.CultivateType.AvatarAndSkill:
                {
                    if (entryView.Avatar is not { } calculableAvatar)
                    {
                        return;
                    }

                    delta.AvatarId = calculableAvatar.AvatarId;
                    delta.AvatarLevelCurrent = Math.Clamp(calculableAvatar.LevelCurrent, calculableAvatar.LevelMin, calculableAvatar.LevelMax);
                    delta.AvatarLevelTarget = Math.Clamp(calculableAvatar.LevelTarget, calculableAvatar.LevelMin, calculableAvatar.LevelMax);
                    delta.AvatarPromoteLevel = calculableAvatar.PromoteLevel;
                    delta.SkillList = calculableAvatar.Skills.SelectAsArray(static skill => new PromotionDelta
                    {
                        Id = skill.GroupId,
                        LevelCurrent = Math.Clamp(skill.LevelCurrent, skill.LevelMin, skill.LevelMax),
                        LevelTarget = Math.Clamp(skill.LevelTarget, skill.LevelMin, skill.LevelMax),
                    });

                    break;
                }

            case Model.Entity.Primitive.CultivateType.Weapon:
                {
                    if (entryView.Weapon is not { } calculableWeapon)
                    {
                        return;
                    }

                    delta.Weapon = new PromotionDelta
                    {
                        Id = calculableWeapon.WeaponId,
                        LevelCurrent = Math.Clamp(calculableWeapon.LevelCurrent, calculableWeapon.LevelMin, calculableWeapon.LevelMax),
                        LevelTarget = Math.Clamp(calculableWeapon.LevelTarget, calculableWeapon.LevelMin, calculableWeapon.LevelMax),
                        WeaponPromoteLevel = calculableWeapon.PromoteLevel,
                    };

                    break;
                }

            default:
                return;
        }

        CalculateBatchConsumption batchConsumption;
        InputConsumption input;

        switch (entry.Type)
        {
            case Model.Entity.Primitive.CultivateType.AvatarAndSkill:
                {
                    Model.Metadata.Avatar.Avatar avatar = metadataContext.IdAvatarMap[entry.Id];

                    batchConsumption = OfflineCalculator.CalculateWikiAvatarConsumption(delta, avatar);

                    if (batchConsumption.OverallConsume.IsEmpty)
                    {
                        messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddNoConsumptionWarning));
                        return;
                    }

                    input = new()
                    {
                        Type = Model.Entity.Primitive.CultivateType.AvatarAndSkill,
                        ItemId = avatar.Id,
                        Items = batchConsumption.OverallConsume,
                        LevelInformation = LevelInformation.From(delta),
                        Strategy = ConsumptionSaveStrategyKind.OverwriteExisting,
                    };

                    break;
                }

            case Model.Entity.Primitive.CultivateType.Weapon:
                {
                    Model.Metadata.Weapon.Weapon weapon = metadataContext.IdWeaponMap[entry.Id];

                    batchConsumption = OfflineCalculator.CalculateWikiWeaponConsumption(delta, weapon);

                    if (batchConsumption.OverallConsume.IsEmpty)
                    {
                        messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddNoConsumptionWarning));
                        return;
                    }

                    input = new()
                    {
                        Type = Model.Entity.Primitive.CultivateType.Weapon,
                        ItemId = weapon.Id,
                        Items = batchConsumption.OverallConsume,
                        LevelInformation = LevelInformation.From(delta),
                        Strategy = ConsumptionSaveStrategyKind.OverwriteExisting,
                    };

                    break;
                }

            default:
                return;
        }

        ConsumptionSaveResultKind result = await cultivationService.SaveConsumptionAsync(input).ConfigureAwait(false);

        InfoBarMessage? message = result switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.NoItem => InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => InfoBarMessage.Success(SH.ViewModelCultivationEntryModifySuccess),
            _ => null,
        };

        await taskContext.SwitchToMainThreadAsync();

        if (message is not null)
        {
            messenger.Send(message);
        }

        CultivateProject? currentProject = Projects?.CurrentItem;

        await UpdateEntryCollectionAsync(currentProject).ConfigureAwait(false);
    }

    /// <summary>绝区零条目的材料族（<see cref="PersistFamilies"/>=true 时回写库内，便于下次编辑直接复用）。</summary>
    private readonly record struct ZzzMaterialFamilies(bool PersistFamilies, uint Attribute, uint Profession, uint Boss, uint Weekly, uint Component);

    /// <summary>
    /// 按编辑后的等级/技能离线复算绝区零条目材料：
    /// 材料族优先取条目已持久化的 id，旧条目从现有材料反推；
    /// 真实代理人/音擎的材料族由创建时的云端结果推断（与自定义条目同一套静态消耗表）。
    /// </summary>
    private async ValueTask<(bool Succeeded, ImmutableArray<CalculateItem> Items, ZzzMaterialFamilies Families)> RecalculateZzzEntryAsync(
        CultivateEntry entry,
        CultivateEntryView entryView,
        CultivateEntryLevelInformation zzzInfo)
    {
        switch (entry.Type)
        {
            case CultivateType.CustomZZZAvatarMaterial:
            case CultivateType.ZZZAvatar:
                {
                    uint attribute = entry.ZzzAttributeMaterialId is not 0U ? entry.ZzzAttributeMaterialId : InferZzzMaterialFamily(entryView, static id => id / 100 is 1001U);
                    uint profession = entry.ZzzProfessionMaterialId is not 0U ? entry.ZzzProfessionMaterialId : InferZzzMaterialFamily(entryView, static id => id / 100 is 1002U);
                    uint boss = entry.ZzzBossMaterialId is not 0U ? entry.ZzzBossMaterialId : InferZzzMaterialFamily(entryView, static id => id is >= 110500U and <= 110599U);
                    uint weekly = entry.ZzzWeeklyBossMaterialId is not 0U ? entry.ZzzWeeklyBossMaterialId : InferZzzMaterialFamily(entryView, static id => id is >= 110001U and <= 110099U);

                    ZZZCustomMaterialPlanResult.AvatarPlan plan = new()
                    {
                        AvatarLevelFrom = zzzInfo.AvatarLevelFrom,
                        AvatarLevelTo = zzzInfo.AvatarLevelTo,
                        Skills = new ZzzSkillLevelValues
                        {
                            AttackFrom = zzzInfo.ZzzSkillAttackFrom,
                            AttackTo = zzzInfo.ZzzSkillAttackTo,
                            DodgeFrom = zzzInfo.ZzzSkillDodgeFrom,
                            DodgeTo = zzzInfo.ZzzSkillDodgeTo,
                            SupportFrom = zzzInfo.ZzzSkillSupportFrom,
                            SupportTo = zzzInfo.ZzzSkillSupportTo,
                            SpecialFrom = zzzInfo.ZzzSkillSpecialFrom,
                            SpecialTo = zzzInfo.ZzzSkillSpecialTo,
                            ChainFrom = zzzInfo.ZzzSkillChainFrom,
                            ChainTo = zzzInfo.ZzzSkillChainTo,
                            CoreFrom = zzzInfo.ZzzSkillCoreFrom,
                            CoreTo = zzzInfo.ZzzSkillCoreTo,
                        },
                        AttributeMaterialId = attribute,
                        ProfessionMaterialId = profession,
                        BossMaterialId = boss,
                        WeeklyBossMaterialId = weekly,
                    };

                    (bool succeed, ImmutableArray<CalculateItem> items) = await zzzCultivationMetadataService
                        .CalcCustomAvatarPlanAsync(plan)
                        .ConfigureAwait(false);

                    return (succeed, items, new(true, attribute, profession, boss, weekly, 0U));
                }

            case CultivateType.CustomZZZWeaponMaterial:
            case CultivateType.ZZZWeapon:
                {
                    uint component = entry.ZzzComponentMaterialId is not 0U ? entry.ZzzComponentMaterialId : InferZzzMaterialFamily(entryView, static id => id / 100 is 1010U);

                    // 真实音擎按元数据里的稀有度选经验/改造表；自定义计划无稀有度，默认 S 级。
                    string rank = "S";
                    if (entry.Type is CultivateType.ZZZWeapon
                        && await GetCurrentMetadataContextAsync().ConfigureAwait(false) is IZZZCultivationMetadataContext zzzContext
                        && zzzContext.GetZzzWeapon(entry.Id) is { } weaponInfo
                        && !string.IsNullOrEmpty(weaponInfo.Rarity))
                    {
                        rank = weaponInfo.Rarity;
                    }

                    ZZZCustomMaterialPlanResult.WeaponPlan plan = new()
                    {
                        WeaponLevelFrom = zzzInfo.WeaponLevelFrom,
                        WeaponLevelTo = zzzInfo.WeaponLevelTo,
                        ProfessionMaterialId = component,
                        Rank = rank,
                    };

                    (bool succeed, ImmutableArray<CalculateItem> items) = await zzzCultivationMetadataService
                        .CalcCustomWeaponPlanAsync(plan)
                        .ConfigureAwait(false);

                    return (succeed, items, new(true, 0U, 0U, 0U, 0U, component));
                }

            default:
                return (false, default, default);
        }
    }

    /// <summary>旧版本条目未持久化材料族时，从条目现有材料 id 反推族（同族任一档位即可）。</summary>
    private static uint InferZzzMaterialFamily(CultivateEntryView entryView, Func<uint, bool> belongsToFamily)
    {
        foreach (CultivateItemView item in entryView.Items)
        {
            uint itemId = item.Entity.ItemId;
            if (belongsToFamily(itemId))
            {
                return itemId;
            }
        }

        return 0U;
    }

    [Command("NavigateToPageCommand")]
    private void NavigateToPage(string? typeString)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory2.CreateUI($"Navigate to {typeString}", "CultivationViewModel.Command"));

        if (typeString is not null)
        {
            Type? pageType = Type.GetType(typeString);
            ArgumentNullException.ThrowIfNull(pageType);
            navigationService.Navigate(pageType, NavigationExtraData.Default, true);
        }
    }

    [Command("FilterCommand")]
    private async Task ApplyFilterAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Filter", "CultivationViewModel.Command"));

        ICultivationMetadataContext? context = await GetCurrentMetadataContextAsync();
        IAdvancedCollectionView<CultivateEntryView>? entries = CultivateEntries;
        if (entries is null || context is null)
        {
            return;
        }

        await taskContext.SwitchToMainThreadAsync();

        entries.Filter = CultivateEntryViewFilter.Compile(SearchData, context);
        entries.Refresh();
    }
}