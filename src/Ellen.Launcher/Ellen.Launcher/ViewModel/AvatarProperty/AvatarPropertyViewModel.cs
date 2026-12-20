﻿﻿﻿// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.WinUI.Collections;
using Microsoft.UI.Xaml.Controls;
using Ellen.Launcher.Core.Logging;
using Ellen.Launcher.Core.Setting;
using Ellen.Launcher.Domain.Cultivation;
using Ellen.Launcher.Factory.ContentDialog;
using Ellen.Launcher.Model;
using Ellen.Launcher.Model.Calculable;
using Ellen.Launcher.Model.Entity.Primitive;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata.ZZZ;
using Ellen.Launcher.Service;
using Ellen.Launcher.Service.AvatarInfo;
using Ellen.Launcher.Service.AvatarInfo.Factory;
using Ellen.Launcher.Service.Cultivation;
using Ellen.Launcher.Service.Cultivation.Consumption;
using Ellen.Launcher.Service.Cultivation.Offline;
using Ellen.Launcher.Service.Metadata;
using Ellen.Launcher.Service.Metadata.ContextAbstraction;
using Ellen.Launcher.Service.Notification;
using Ellen.Launcher.Service.User;
using Ellen.Launcher.UI.Xaml.Control.AutoSuggestBox;
using Ellen.Launcher.UI.Xaml.Data;
using Ellen.Launcher.UI.Xaml.View.Dialog;
using Ellen.Launcher.ViewModel.Cultivation;
using Ellen.Launcher.ViewModel.User;
using Ellen.Launcher.Web.Hoyolab.Takumi.Binding;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.ZZZ;
using Ellen.Launcher.Web.Response;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using CalculatorAvatarPromotionDelta = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.AvatarPromotionDelta;
using CalculatorBatchConsumption = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.BatchConsumption;
using CalculatorConsumption = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Consumption;
using CalculatorItemHelper = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.ItemHelper;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;

namespace Ellen.Launcher.ViewModel.AvatarProperty;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Scoped)]
public sealed partial class AvatarPropertyViewModel : Abstraction.ViewModel, IRecipient<UserAndUidChangedMessage>, IDisposable
{
    private readonly ExclusiveTokenProvider refreshTokenProvider = new();
    private readonly AvatarPropertyViewModelScopeContext scopeContext;
    private readonly ILogger<AvatarPropertyViewModel> logger;

    private readonly List<SearchToken> genshinFilterTokens = [];
    private readonly List<SearchToken> zzzFilterTokens = [];
    private SummaryFactoryMetadataContext? metadataContext;
    private SearchData? zzzEmptySearchData;
    private bool suppressZZZRoleChanged;
    private bool wasZZZSummaryVisible;
    private int zzzLoadGeneration;

    /// <summary>缓存命中后自动校准新代理人的最小间隔，避免页面来回切换时反复请求游戏记录接口。</summary>
    private const long ZzzAutoRefreshIntervalMilliseconds = 5 * 60 * 1000;
    private long lastZzzAutoRefreshTimestamp;
    private ImmutableArray<NameValue<AvatarPropertySortDescriptionKind>>? genshinSortDescriptionKinds;
    private ImmutableArray<NameValue<AvatarPropertySortDescriptionKind>>? zzzSortDescriptionKinds;
    private NameValue<AvatarPropertySortDescriptionKind>? sortDescriptionKind;

    /// <summary>
    /// 养成计算用：当前 ZZZ 角色列表对应的代理人详情（等级/技能来自游戏记录），
    /// 随代理人加载（缓存/联网）整体替换，key 为代理人 id。
    /// </summary>
    private readonly Dictionary<uint, ZZZFullAgent> zzzAgentDetails = [];

    [GeneratedConstructor]
    public partial AvatarPropertyViewModel(IServiceProvider serviceProvider);

    [ObservableProperty]
    public partial Summary? Summary { get; set; }

    [ObservableProperty]
    public partial SearchData? SearchData { get; set; }

    /// <summary>
    /// 可切换的游戏（原神 / 绝区零）
    /// </summary>
    public ImmutableArray<NameValue<GachaGameType>> Games { get; } =
    [
        new(SH.ViewPageGachaLogGameGenshin, GachaGameType.Genshin),
        new(SH.ViewPageGachaLogGameZZZ, GachaGameType.ZZZ),
    ];

    [ObservableProperty]
    public partial NameValue<GachaGameType> SelectedGame { get; set; } = new(SH.ViewPageGachaLogGameGenshin, GachaGameType.Genshin);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PropertyHeader))]
    public partial bool IsZZZMode { get; set; }

    public string PropertyHeader => IsZZZMode
        ? SH.ViewPageAvatarPropertyHeaderZZZ
        : SH.ViewPageAvatarPropertyHeader;

    /// <summary>
    /// 米游社绑定的绝区零角色（区服为 prod_gf_cn 等字符串，不能复用原神 Region）。
    /// </summary>
    [ObservableProperty]
    public partial ObservableCollection<ZZZUserGameRole> ZZZRoles { get; set; } = [];

    [ObservableProperty]
    public partial ZZZUserGameRole? SelectedZZZRole { get; set; }

    [ObservableProperty]
    public partial bool IsZZZLoading { get; set; }

    private Summary? genshinSummary;

    public string FormattedTotalAvatarCount { get => SH.FormatViewModelAvatarPropertyTotalAvatarCountHint(Summary?.Avatars.Count ?? 0); }

    /// <summary>
    /// ZZZ 无数据时，把同一个搜索/筛选 token 框放到页面上方，保证空状态入口不丢。
    /// </summary>
    public bool IsZZZEmptySearchVisible => IsZZZMode && Summary is null;

    public SearchData? ZZZEmptySearchData => zzzEmptySearchData;

    public ObservableCollection<SearchToken>? ZZZEmptyFilterTokens => IsZZZMode && Summary is null ? zzzEmptySearchData?.FilterTokens : null;

    public ImmutableArray<NameValue<AvatarPropertySortDescriptionKind>> SortDescriptionKinds
    {
        get => IsZZZMode
            ? zzzSortDescriptionKinds ??= CreateZZZSortDescriptionKinds()
            : genshinSortDescriptionKinds ??= CreateGenshinSortDescriptionKinds();
    }

    private string CurrentSortDescriptionSettingKey => IsZZZMode
        ? SettingKeys.AvatarPropertySortDescriptionKindZZZ
        : SettingKeys.AvatarPropertySortDescriptionKind;

    // TODO: Replace with IObservableProperty
    public NameValue<AvatarPropertySortDescriptionKind>? SortDescriptionKind
    {
        get
        {
            if (sortDescriptionKind is null)
            {
                AvatarPropertySortDescriptionKind saved = UnsafeLocalSetting.Get(CurrentSortDescriptionSettingKey, AvatarPropertySortDescriptionKind.Default);
                sortDescriptionKind = Selection.Initialize(SortDescriptionKinds, saved) ?? SortDescriptionKinds[0];
            }

            return sortDescriptionKind;
        }

        set
        {
            if (value is not null && SetProperty(ref sortDescriptionKind, value))
            {
                UnsafeLocalSetting.Set(CurrentSortDescriptionSettingKey, value.Value);
                PrivateSortAvatars();
            }
        }
    }

    partial void OnSelectedGameChanged(NameValue<GachaGameType> value)
    {
        SwitchGameAsync(value.Value).SafeForget();
    }

    partial void OnIsZZZModeChanged(bool value)
    {
        // 原神/绝区零使用各自的排序项与设置键，切换时丢弃缓存的选择，避免把
        // 绝区零的「影画解锁层数」或已删除的「好感度」带到另一边。
        sortDescriptionKind = null;
        OnPropertyChanged(nameof(SortDescriptionKinds));
        OnPropertyChanged(nameof(SortDescriptionKind));
        OnPropertyChanged(nameof(IsZZZEmptySearchVisible));
        OnPropertyChanged(nameof(ZZZEmptySearchData));
        OnPropertyChanged(nameof(ZZZEmptyFilterTokens));
    }

    partial void OnSummaryChanged(Summary? value)
    {
        bool hasSummary = value is not null;
        OnPropertyChanged(nameof(IsZZZEmptySearchVisible));
        OnPropertyChanged(nameof(ZZZEmptyFilterTokens));

        if (IsZZZMode && zzzEmptySearchData is not null && SearchData is not null)
        {
            // 空状态与内容区是两个 token 框，各自包装自己的集合；只在 null ↔ 有内容
            // 的边界搬运已选 token，普通刷新（有内容 → 有内容）不能清掉用户筛选。
            // 规则：当前可见框里已有 token 时以它为准；只有它是空的时候才从隐藏框补。
            if (!hasSummary && wasZZZSummaryVisible)
            {
                if (zzzEmptySearchData.FilterTokens.Count is 0)
                {
                    ReplaceFilterTokens(zzzEmptySearchData.FilterTokens, SearchData.FilterTokens);
                }

                SearchData.FilterToken = null;
                RemoveAllFilterTokens(SearchData.FilterTokens);
            }
            else if (hasSummary && !wasZZZSummaryVisible)
            {
                if (zzzEmptySearchData.FilterTokens.Count > 0)
                {
                    ReplaceFilterTokens(SearchData.FilterTokens, zzzEmptySearchData.FilterTokens);
                    RemoveAllFilterTokens(zzzEmptySearchData.FilterTokens);
                }

                zzzEmptySearchData.FilterToken = null;
            }
        }

        wasZZZSummaryVisible = hasSummary;
    }

    private static void ReplaceFilterTokens(ObservableCollection<SearchToken> target, IEnumerable<SearchToken> source)
    {
        if (ReferenceEquals(target, source))
        {
            return;
        }

        RemoveAllFilterTokens(target);
        foreach (SearchToken token in source)
        {
            if (!target.Contains(token))
            {
                target.Add(token);
            }
        }
    }

    private static void RemoveAllFilterTokens(ObservableCollection<SearchToken> target)
    {
        while (target.Count > 0)
        {
            target.RemoveAt(target.Count - 1);
        }
    }

    private static ImmutableArray<NameValue<AvatarPropertySortDescriptionKind>> CreateGenshinSortDescriptionKinds()
    {
        return
        [
            .. ImmutableCollectionsNameValue.FromEnum<AvatarPropertySortDescriptionKind>(
                    static type => type.GetLocalizedDescription(SH.ResourceManager, CultureInfo.CurrentCulture) ?? string.Empty)
                .Where(static option => option.Value is not (
                    AvatarPropertySortDescriptionKind.ZZZActivatedConstellationCount
                    or AvatarPropertySortDescriptionKind.ZZZElementMastery)),
        ];
    }

    private static ImmutableArray<NameValue<AvatarPropertySortDescriptionKind>> CreateZZZSortDescriptionKinds()
    {
        ImmutableArray<NameValue<AvatarPropertySortDescriptionKind>> all = ImmutableCollectionsNameValue.FromEnum<AvatarPropertySortDescriptionKind>(
            static type => type.GetLocalizedDescription(SH.ResourceManager, CultureInfo.CurrentCulture) ?? string.Empty);

        AvatarPropertySortDescriptionKind[] order =
        [
            AvatarPropertySortDescriptionKind.Default,
            AvatarPropertySortDescriptionKind.LevelNumber,
            AvatarPropertySortDescriptionKind.Quality,
            AvatarPropertySortDescriptionKind.ZZZActivatedConstellationCount,
            AvatarPropertySortDescriptionKind.MaxHp,
            AvatarPropertySortDescriptionKind.CurAttack,
            AvatarPropertySortDescriptionKind.CurDefense,
            AvatarPropertySortDescriptionKind.ZZZElementMastery,
        ];

        return [.. order.Select(kind => all.Single(option => option.Value == kind))];
    }

    partial void OnSelectedZZZRoleChanged(ZZZUserGameRole? value)
    {
        if (!suppressZZZRoleChanged && IsZZZMode && value is not null)
        {
            LoadZZZAgentsAsync(value).SafeForget();
        }
    }

    public void Receive(UserAndUidChangedMessage message)
    {
        if (message.UserAndUid is not { } userAndUid)
        {
            return;
        }

        CancellationToken token = refreshTokenProvider.GetNewToken();
        WeakReference<AvatarPropertyViewModel> weakThis = new(this);

        // 1. We need to wait for the view initialization (mainly for metadata context).
        // 2. We need to refresh summary data. otherwise, the view can be un-synced.
        Initialization.Task.ContinueWith(
            static (init, state) =>
            {
                if (!init.Result)
                {
                    return;
                }

                (UserAndUid userAndUid, WeakReference<AvatarPropertyViewModel> weakThis) = Unsafe.Unbox<(UserAndUid, WeakReference<AvatarPropertyViewModel>)>(state!);
                if (weakThis.TryGetTarget(out AvatarPropertyViewModel? viewModel) && !viewModel.IsViewUnloaded.Value)
                {
                    if (viewModel.IsZZZMode)
                    {
                        viewModel.LoadZZZRolesAsync().SafeForget();
                    }
                    else
                    {
                        viewModel.PrivateRefreshAsync(userAndUid, RefreshOptionKind.None, viewModel.CancellationToken).SafeForget();
                    }
                }
            },
            (userAndUid, weakThis),
            token,
            TaskContinuationOptions.None,
            TaskScheduler.Current);
    }

    public override void Dispose()
    {
        refreshTokenProvider.Dispose();
        base.Dispose();
    }

    protected override async ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        if (!await scopeContext.MetadataService.InitializeAsync().ConfigureAwait(false))
        {
            return false;
        }

        metadataContext = await scopeContext.MetadataService.GetContextAsync<SummaryFactoryMetadataContext>(token).ConfigureAwait(false);

        if (await scopeContext.UserService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is { } userAndUid)
        {
            using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(token, refreshTokenProvider.GetNewToken());
            await PrivateRefreshAsync(userAndUid, RefreshOptionKind.None, linkedCts.Token).ConfigureAwait(false);
        }

        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        SearchData ??= SearchData.CreateForAvatarProperty();

        return true;
    }

    private async Task SwitchGameAsync(GachaGameType game)
    {
        bool isZZZ = game is GachaGameType.ZZZ;
        SearchData ??= SearchData.CreateForAvatarProperty();
        if (isZZZ)
        {
            zzzEmptySearchData ??= SearchData.CreateForZZZAvatarProperty();
        }

        // SearchData/FilterTokens 始终是同一个对象：AutoSuggestTokenBox 包装过 ItemsSource 后
        // 再替换整个 SearchData 不会重新绑定，所以这里只原地换 token 候选与已选 token。
        List<SearchToken> currentTokens = IsZZZMode ? zzzFilterTokens : genshinFilterTokens;
        currentTokens.Clear();
        currentTokens.AddRange(SearchData.FilterTokens);

        List<SearchToken> targetTokens = isZZZ ? zzzFilterTokens : genshinFilterTokens;
        SearchData.SetAvailableTokens(isZZZ ? SearchTokens.GetForZZZAvatarProperty() : SearchTokens.GetForAvatarProperty());

        // 不要用 Clear()：它会发 Reset，AutoSuggestTokenBox 的 InterspersedObservableCollection
        // 对 Reset 有已知的 ListView 视觉树重复异常；逐项 Remove 走 Add/Remove 通知更安全。
        while (SearchData.FilterTokens.Count > 0)
        {
            SearchData.FilterTokens.RemoveAt(SearchData.FilterTokens.Count - 1);
        }

        foreach (SearchToken token in targetTokens)
        {
            SearchData.FilterTokens.Add(token);
        }

        SearchData.FilterToken = null;
        IsZZZMode = isZZZ;

        if (!isZZZ)
        {
            // 让还在后台跑的 ZZZ 请求作废，避免它把原神的 Summary 覆盖掉。
            Interlocked.Increment(ref zzzLoadGeneration);
            IsZZZLoading = false;
            Summary = genshinSummary;
            IsInitialized = true;
            ApplyFilter();
            return;
        }

        // 切到绝区零时不清空 Summary / IsInitialized：保持内容树可见（StandardView 不切换到空态），
        // 角色列表短暂显示原神数据 + 顶部加载指示，等代理人缓存数据就绪后整体替换。
        // 之前每次切换都把整页内容树拆掉重建（IsInitialized=false → StandardView 空态 →
        // 数据就绪再重建全部卡片），这是「切换到绝区零长时间卡顿」的主要来源。
        genshinSummary ??= Summary;
        if (Summary is null && zzzEmptySearchData is not null)
        {
            // Summary 本来就是 null 时不会触发 OnSummaryChanged，这里补一次搬运。
            // 空状态框是当前可见的权威来源：它已有 token 时不要用隐藏的主框覆盖。
            if (zzzEmptySearchData.FilterTokens.Count is 0)
            {
                ReplaceFilterTokens(zzzEmptySearchData.FilterTokens, SearchData.FilterTokens);
            }

            RemoveAllFilterTokens(SearchData.FilterTokens);
        }

        await LoadZZZRolesAsync().ConfigureAwait(false);
    }

    private async Task LoadZZZRolesAsync(bool forceRefresh = false)
    {
        int generation = Interlocked.Increment(ref zzzLoadGeneration);
        await SetZZZLoadingAsync(true).ConfigureAwait(false);

        try
        {
            UserAndUid? userAndUid = await scopeContext.UserService.GetCurrentUserAndUidAsync().ConfigureAwait(false);
            if (userAndUid is null)
            {
                await ApplyZZZEmptyStateAsync(generation, InfoBarMessage.Warning(SH.ViewPageAvatarPropertyZZZNeedLogin)).ConfigureAwait(false);
                return;
            }

            await scopeContext.TaskContext.SwitchToBackgroundAsync();
            ZZZRoleCache? roleCache = scopeContext.ZZZAvatarCacheService.LoadRoles(userAndUid.User.InnerId);

            // 角色列表也走缓存优先：断网/重启时仍能回到上次的角色与代理人缓存。
            if (!forceRefresh && roleCache is { Roles.Count: > 0 })
            {
                ZZZUserGameRole cachedSelected = roleCache.Roles.FirstOrDefault(role => role.GameUid == roleCache.SelectedGameUid) ?? roleCache.Roles[0];
                if (!await ApplyZZZRolesAsync(roleCache.Roles, cachedSelected, generation).ConfigureAwait(false))
                {
                    return;
                }

                await LoadZZZAgentsAsync(userAndUid, cachedSelected, forceRefresh: false, generation).ConfigureAwait(false);
                return;
            }

            Response<ListWrapper<ZZZUserGameRole>> response = await scopeContext.BindingClient
                .GetZZZUserGameRolesAsync(userAndUid.User, CancellationToken)
                .ConfigureAwait(false);

            if (!IsCurrentZZZLoad(generation))
            {
                return;
            }

            if (!ResponseValidator.TryValidateWithoutUINotification(response, scopeContext.ServiceProvider, out ListWrapper<ZZZUserGameRole>? roleWrapper))
            {
                logger.LogWarning("Failed to refresh ZZZ roles: {Code} {Message}", response.ReturnCode, response.Message);

                if (roleCache is { Roles.Count: > 0 })
                {
                    ZZZUserGameRole cachedSelected = roleCache.Roles.FirstOrDefault(role => role.GameUid == roleCache.SelectedGameUid) ?? roleCache.Roles[0];
                    if (!await ApplyZZZRolesAsync(roleCache.Roles, cachedSelected, generation).ConfigureAwait(false))
                    {
                        return;
                    }

                    await LoadZZZAgentsAsync(userAndUid, cachedSelected, forceRefresh, generation).ConfigureAwait(false);
                }
                else
                {
                    await ApplyZZZEmptyStateAsync(
                        generation,
                        InfoBarMessage.Error(WithZZZFailureReason(SH.ViewPageAvatarPropertyZZZLoadFailed, FormatZZZFailureReason(response.ReturnCode, response.Message))),
                        preserveSummary: true).ConfigureAwait(false);
                }

                return;
            }

            ZZZUserGameRole[] roles = [.. roleWrapper.List];
            string? preferredUid = SelectedZZZRole?.GameUid;
            ZZZUserGameRole? selected = roles.FirstOrDefault(role => role.GameUid == preferredUid) ?? roles.FirstOrDefault();

            if (!await ApplyZZZRolesAsync(roles, selected, generation).ConfigureAwait(false))
            {
                return;
            }

            if (selected is null)
            {
                await ApplyZZZEmptyStateAsync(generation, InfoBarMessage.Warning(SH.ViewPageAvatarPropertyZZZNoRole)).ConfigureAwait(false);
                return;
            }

            await scopeContext.TaskContext.SwitchToBackgroundAsync();
            if (!IsCurrentZZZLoad(generation))
            {
                return;
            }

            scopeContext.ZZZAvatarCacheService.SaveRoles(new ZZZRoleCache
            {
                UserInnerId = userAndUid.User.InnerId,
                UpdatedAt = DateTimeOffset.UtcNow,
                Roles = [.. roles],
                SelectedGameUid = selected.GameUid,
            });

            await LoadZZZAgentsAsync(userAndUid, selected, forceRefresh, generation).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load ZZZ roles.");
            await ApplyZZZEmptyStateAsync(generation, InfoBarMessage.Error(ex), preserveSummary: true).ConfigureAwait(false);
        }
        finally
        {
            if (IsCurrentZZZLoad(generation))
            {
                await SetZZZLoadingAsync(false).ConfigureAwait(false);
            }
        }
    }

    private async Task LoadZZZAgentsAsync(ZZZUserGameRole role)
    {
        int generation = Interlocked.Increment(ref zzzLoadGeneration);
        UserAndUid? userAndUid = await scopeContext.UserService.GetCurrentUserAndUidAsync().ConfigureAwait(false);
        if (userAndUid is null)
        {
            await ApplyZZZEmptyStateAsync(generation, InfoBarMessage.Warning(SH.ViewPageAvatarPropertyZZZNeedLogin)).ConfigureAwait(false);
            return;
        }

        // 记住用户手动选择的角色，避免下次启动又跳回第一个。
        await scopeContext.TaskContext.SwitchToBackgroundAsync();
        ZZZRoleCache? roleCache = scopeContext.ZZZAvatarCacheService.LoadRoles(userAndUid.User.InnerId);
        if (roleCache is not null && !string.Equals(roleCache.SelectedGameUid, role.GameUid, StringComparison.Ordinal))
        {
            roleCache.SelectedGameUid = role.GameUid;
            scopeContext.ZZZAvatarCacheService.SaveRoles(roleCache);
        }

        await LoadZZZAgentsAsync(userAndUid, role, forceRefresh: false, generation).ConfigureAwait(false);
    }

    private static Uri? SelectCinemaImage(ImmutableArray<Uri> images, int rank)
    {
        if (images.IsDefaultOrEmpty)
        {
            return null;
        }

        int index = rank <= 2 ? 0 : rank <= 5 ? 1 : 2;
        return images[Math.Min(index, images.Length - 1)];
    }

    private async Task LoadZZZAgentsAsync(UserAndUid userAndUid, ZZZUserGameRole role, bool forceRefresh = false, int? generation = null)
    {
        int loadGeneration = generation ?? Interlocked.Increment(ref zzzLoadGeneration);
        await SetZZZLoadingAsync(true).ConfigureAwait(false);
        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        if (!IsCurrentZZZLoad(loadGeneration))
        {
            return;
        }

        // 已有缓存/旧角色时保持内容可见，避免「同步角色信息」造成整页闪一下。
        if (Summary is null)
        {
            IsInitialized = false;
        }

        ZZZAvatarCache? cache = null;
        bool cacheApplied = false;

        try
        {
            await scopeContext.TaskContext.SwitchToBackgroundAsync();
            cache = scopeContext.ZZZAvatarCacheService.Load(role.GameUid, role.Region);
            if (cache is not null)
            {
                cacheApplied = await ApplyZZZCacheAsync(cache, loadGeneration).ConfigureAwait(false);
            }

            if (!IsCurrentZZZLoad(loadGeneration))
            {
                return;
            }

            // 缓存是持久数据：有缓存先直接显示；随后做一次轻量校准，
            // 只拉取代理人基础列表，发现新版本 / 新抽到的代理人时再补拉其详情并合并。
            if (!forceRefresh && cacheApplied)
            {
                await SetZZZLoadingAsync(false).ConfigureAwait(false);
                await TryRefreshNewZZZAgentsAsync(userAndUid, role, cache!, loadGeneration).ConfigureAwait(false);
                return;
            }

            Response<ZZZAvatarListWrapper<ZZZAvatarBasic>>? fetchedResponse = await FetchZZZAgentsWithDeviceFpRetryAsync(userAndUid, role, loadGeneration).ConfigureAwait(false);
            if (fetchedResponse is null || !IsCurrentZZZLoad(loadGeneration))
            {
                return;
            }

            Response<ZZZAvatarListWrapper<ZZZAvatarBasic>> response = fetchedResponse;

            if (!ResponseValidator.TryValidateWithoutUINotification(response, scopeContext.ServiceProvider, out ZZZAvatarListWrapper<ZZZAvatarBasic>? basicWrapper))
            {
                string failureReason = FormatZZZFailureReason(response.ReturnCode, response.Message);
                logger.LogWarning("Failed to refresh ZZZ agents: {Code} {Message}", response.ReturnCode, response.Message);

                if (!cacheApplied)
                {
                    await ApplyZZZEmptyStateAsync(loadGeneration, InfoBarMessage.Error(WithZZZFailureReason(SH.ViewPageAvatarPropertyZZZLoadFailed, failureReason)), preserveSummary: true).ConfigureAwait(false);
                }
                else if (forceRefresh)
                {
                    await ShowZZZRefreshFailedUsingCacheAsync(loadGeneration, failureReason).ConfigureAwait(false);
                }

                return;
            }

            ZZZAvatarBasic[] basics = [.. basicWrapper.List];
            if (basics.Length is 0)
            {
                if (!cacheApplied)
                {
                    await ApplyZZZEmptyStateAsync(loadGeneration, InfoBarMessage.Warning(SH.ViewPageAvatarPropertyZZZNoRole)).ConfigureAwait(false);
                }

                return;
            }

            ConcurrentDictionary<int, string> detailsJson = [];
            ConcurrentDictionary<uint, ZZZFullAgent> agentDetails = [];
            ConcurrentDictionary<string, ZZZWikiAssetCache> wikiAssets = new(StringComparer.Ordinal);
            AvatarView[] views = new AvatarView[basics.Length];
            using SemaphoreSlim gate = new(4);
            await Task.WhenAll(basics.Select(async (basic, index) =>
            {
                await gate.WaitAsync(CancellationToken).ConfigureAwait(false);
                try
                {
                    Response<JsonElement> detailResponse = await scopeContext.ZZZGameRecordClient
                        .GetZZZAgentInfoAsync(userAndUid.User, role.GameUid, role.Region, basic.Id, CancellationToken)
                        .ConfigureAwait(false);

                    if (detailResponse.ReturnCode is 0 && detailResponse.Data.ValueKind is JsonValueKind.Object)
                    {
                        try
                        {
                            ZZZAvatarListWrapper<ZZZFullAgent>? wrapper = detailResponse.Data.Deserialize<ZZZAvatarListWrapper<ZZZFullAgent>>();
                            if (wrapper?.List.FirstOrDefault() is { } fullAgent)
                            {
                                ZZZAgentWikiAssets assets = await scopeContext.ZZZCinemaImageService
                                    .GetAgentAssetsAsync(basic.Name, CancellationToken)
                                    .ConfigureAwait(false);
                                SaveWikiAssets(wikiAssets, basic.Name, assets);
                                detailsJson[basic.Id] = detailResponse.Data.GetRawText();
                                agentDetails[(uint)fullAgent.Id] = fullAgent;
                                AvatarView fullView = ZZZAvatarViewFactory.Create(fullAgent, assets.SkillIcons);
                                if (SelectCinemaImage(assets.CinemaImages, fullAgent.Rank) is { } cinema)
                                {
                                    fullView.NameCard = cinema;
                                }

                                views[index] = fullView;
                                return;
                            }
                        }
                        catch
                        {
                            // 单条详情解析失败时退回简略数据，不影响整个列表。
                        }
                    }

                    AvatarView basicView = ZZZAvatarViewFactory.CreateBasic(basic);
                    ZZZAgentWikiAssets basicAssets = await scopeContext.ZZZCinemaImageService
                        .GetAgentAssetsAsync(basic.Name, CancellationToken)
                        .ConfigureAwait(false);
                    SaveWikiAssets(wikiAssets, basic.Name, basicAssets);
                    if (SelectCinemaImage(basicAssets.CinemaImages, basic.Rank) is { } basicCinema)
                    {
                        basicView.NameCard = basicCinema;
                    }

                    views[index] = basicView;
                }
                catch
                {
                    views[index] = ZZZAvatarViewFactory.CreateBasic(basic);
                }
                finally
                {
                    gate.Release();
                }
            })).ConfigureAwait(false);

            if (!IsCurrentZZZLoad(loadGeneration))
            {
                return;
            }

            if (!await ApplyZZZViewsAsync(views, agentDetails, loadGeneration).ConfigureAwait(false))
            {
                return;
            }

            await scopeContext.TaskContext.SwitchToBackgroundAsync();
            if (!IsCurrentZZZLoad(loadGeneration))
            {
                return;
            }

            SaveMergedZZZCache(cache, role, basics, detailsJson, wikiAssets);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to load ZZZ agents for {Uid}.", role.GameUid);

            if (!cacheApplied && cache is not null)
            {
                cacheApplied = await ApplyZZZCacheAsync(cache, loadGeneration).ConfigureAwait(false);
            }

            if (!cacheApplied)
            {
                await ApplyZZZEmptyStateAsync(loadGeneration, InfoBarMessage.Error(ex), preserveSummary: true).ConfigureAwait(false);
            }
            else if (forceRefresh)
            {
                await ShowZZZRefreshFailedUsingCacheAsync(loadGeneration).ConfigureAwait(false);
            }
        }
        finally
        {
            if (IsCurrentZZZLoad(loadGeneration))
            {
                await SetZZZLoadingAsync(false).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// 缓存命中后的轻量自动校准：只请求代理人基础列表，与缓存比对；
    /// 发现新代理人（新版本上线 / 新抽到）时仅为这些新条目补拉详情与 wiki 素材，合并进列表与缓存。
    /// 没有新代理人时不触发任何 UI 重建，也不会重复拉取旧代理人的详情。
    /// </summary>
    private async ValueTask TryRefreshNewZZZAgentsAsync(UserAndUid userAndUid, ZZZUserGameRole role, ZZZAvatarCache cache, int generation)
    {
        long now = Environment.TickCount64;
        if (now - Interlocked.Read(ref lastZzzAutoRefreshTimestamp) < ZzzAutoRefreshIntervalMilliseconds)
        {
            return;
        }

        Interlocked.Exchange(ref lastZzzAutoRefreshTimestamp, now);

        try
        {
            Response<ZZZAvatarListWrapper<ZZZAvatarBasic>>? fetchedResponse = await FetchZZZAgentsWithDeviceFpRetryAsync(userAndUid, role, generation).ConfigureAwait(false);
            if (fetchedResponse is null || !IsCurrentZZZLoad(generation))
            {
                return;
            }

            if (!ResponseValidator.TryValidateWithoutUINotification(fetchedResponse, scopeContext.ServiceProvider, out ZZZAvatarListWrapper<ZZZAvatarBasic>? basicWrapper))
            {
                // 缓存已经展示，校准失败时静默等待下次启动或用户手动同步。
                return;
            }

            ZZZAvatarBasic[] basics = [.. basicWrapper.List];
            HashSet<int> cachedIds = [.. cache.Agents.Select(static agent => agent.Id)];
            ZZZAvatarBasic[] newAvatars = [.. basics.Where(basic => !cachedIds.Contains(basic.Id))];
            if (newAvatars.Length is 0)
            {
                return;
            }

            logger.LogInformation("ZZZ avatar auto refresh: {Count} new agent(s) detected for {Uid}.", newAvatars.Length, role.GameUid);

            ConcurrentDictionary<int, string> detailsJson = [];
            ConcurrentDictionary<uint, ZZZFullAgent> newDetails = [];
            ConcurrentDictionary<string, ZZZWikiAssetCache> wikiAssets = new(StringComparer.Ordinal);
            ConcurrentDictionary<int, AvatarView> newViews = [];
            using SemaphoreSlim gate = new(2);
            await Task.WhenAll(newAvatars.Select(async basic =>
            {
                await gate.WaitAsync(CancellationToken).ConfigureAwait(false);
                try
                {
                    Response<JsonElement> detailResponse = await scopeContext.ZZZGameRecordClient
                        .GetZZZAgentInfoAsync(userAndUid.User, role.GameUid, role.Region, basic.Id, CancellationToken)
                        .ConfigureAwait(false);

                    if (detailResponse.ReturnCode is 0 && detailResponse.Data.ValueKind is JsonValueKind.Object)
                    {
                        try
                        {
                            ZZZAvatarListWrapper<ZZZFullAgent>? wrapper = detailResponse.Data.Deserialize<ZZZAvatarListWrapper<ZZZFullAgent>>();
                            if (wrapper?.List.FirstOrDefault() is { } fullAgent)
                            {
                                ZZZAgentWikiAssets assets = await scopeContext.ZZZCinemaImageService
                                    .GetAgentAssetsAsync(basic.Name, CancellationToken)
                                    .ConfigureAwait(false);
                                SaveWikiAssets(wikiAssets, basic.Name, assets);
                                detailsJson[basic.Id] = detailResponse.Data.GetRawText();
                                newDetails[(uint)fullAgent.Id] = fullAgent;
                                AvatarView fullView = ZZZAvatarViewFactory.Create(fullAgent, assets.SkillIcons);
                                if (SelectCinemaImage(assets.CinemaImages, fullAgent.Rank) is { } cinema)
                                {
                                    fullView.NameCard = cinema;
                                }

                                newViews[basic.Id] = fullView;
                                return;
                            }
                        }
                        catch
                        {
                            // 单条详情解析失败时退回简略数据。
                        }
                    }

                    ZZZAgentWikiAssets basicAssets = await scopeContext.ZZZCinemaImageService
                        .GetAgentAssetsAsync(basic.Name, CancellationToken)
                        .ConfigureAwait(false);
                    SaveWikiAssets(wikiAssets, basic.Name, basicAssets);
                    AvatarView basicView = ZZZAvatarViewFactory.CreateBasic(basic);
                    if (SelectCinemaImage(basicAssets.CinemaImages, basic.Rank) is { } basicCinema)
                    {
                        basicView.NameCard = basicCinema;
                    }

                    newViews[basic.Id] = basicView;
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    logger.LogDebug(ex, "Failed to refresh new ZZZ agent {AgentId}.", basic.Id);
                }
                finally
                {
                    gate.Release();
                }
            })).ConfigureAwait(false);

            if (!IsCurrentZZZLoad(generation) || newViews.IsEmpty)
            {
                return;
            }

            Dictionary<uint, ZZZFullAgent> agentDetails = [];
            AvatarView[] views = new AvatarView[basics.Length];
            for (int index = 0; index < basics.Length; index++)
            {
                ZZZAvatarBasic basic = basics[index];
                if (newViews.TryGetValue(basic.Id, out AvatarView? newView))
                {
                    views[index] = newView;
                    continue;
                }

                (AvatarView cachedView, ZZZFullAgent? cachedAgent) = CreateViewFromCache(basic, cache);
                views[index] = cachedView;
                if (cachedAgent is not null)
                {
                    agentDetails[(uint)cachedAgent.Id] = cachedAgent;
                }
            }

            foreach ((uint id, ZZZFullAgent agent) in newDetails)
            {
                agentDetails[id] = agent;
            }

            if (!await ApplyZZZViewsAsync(views, agentDetails, generation).ConfigureAwait(false))
            {
                return;
            }

            await scopeContext.TaskContext.SwitchToBackgroundAsync();
            if (!IsCurrentZZZLoad(generation))
            {
                return;
            }

            SaveMergedZZZCache(cache, role, basics, detailsJson, wikiAssets);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to auto refresh ZZZ avatar cache for {Uid}.", role.GameUid);
        }
    }

    private async Task<bool> ApplyZZZCacheAsync(ZZZAvatarCache cache, int generation)
    {
        Dictionary<uint, ZZZFullAgent> agentDetails = [];
        AvatarView[] views = new AvatarView[cache.Agents.Count];
        for (int index = 0; index < cache.Agents.Count; index++)
        {
            ZZZAvatarBasic basic = cache.Agents[index];
            (views[index], ZZZFullAgent? agent) = CreateViewFromCache(basic, cache);
            if (agent is not null)
            {
                agentDetails[(uint)agent.Id] = agent;
            }
        }

        return await ApplyZZZViewsAsync(views, agentDetails, generation).ConfigureAwait(false);
    }

    private async Task<bool> ApplyZZZViewsAsync(AvatarView[] views, IReadOnlyDictionary<uint, ZZZFullAgent> agentDetails, int generation)
    {
        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        if (!IsCurrentZZZLoad(generation))
        {
            return false;
        }

        // 列表提交成功后才替换养成计算用的详情缓存，保证与当前展示的角色一致。
        zzzAgentDetails.Clear();
        foreach ((uint id, ZZZFullAgent agent) in agentDetails)
        {
            zzzAgentDetails[id] = agent;
        }

        Summary summary = Summary.Create(views.Where(static view => view is not null).ToImmutableArray().AsAdvancedCollectionView());
        Summary = summary;
        PrivateSortAvatars();
        ApplyFilter();
        summary.Avatars.MoveCurrentToFirst();
        IsInitialized = true;
        return true;
    }

    private void SaveMergedZZZCache(
        ZZZAvatarCache? previous,
        ZZZUserGameRole role,
        ZZZAvatarBasic[] basics,
        ConcurrentDictionary<int, string> detailsJson,
        ConcurrentDictionary<string, ZZZWikiAssetCache> wikiAssets)
    {
        Dictionary<int, string> mergedDetails = previous?.DetailsJson is { } oldDetails ? new(oldDetails) : [];
        foreach ((int id, string json) in detailsJson)
        {
            mergedDetails[id] = json;
        }

        Dictionary<string, ZZZWikiAssetCache> mergedWikiAssets = previous?.WikiAssets is { } oldAssets
            ? new(oldAssets, StringComparer.Ordinal)
            : new(StringComparer.Ordinal);

        foreach ((string name, ZZZWikiAssetCache assets) in wikiAssets)
        {
            mergedWikiAssets[name] = assets;
        }

        scopeContext.ZZZAvatarCacheService.Save(new ZZZAvatarCache
        {
            GameUid = role.GameUid,
            Region = role.Region,
            UpdatedAt = DateTimeOffset.UtcNow,
            Agents = [.. basics],
            DetailsJson = mergedDetails,
            WikiAssets = mergedWikiAssets,
        });
    }

    private async Task<bool> ApplyZZZRolesAsync(IReadOnlyList<ZZZUserGameRole> roles, ZZZUserGameRole? selected, int generation)
    {
        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        if (!IsCurrentZZZLoad(generation))
        {
            return false;
        }

        ZZZRoles = new ObservableCollection<ZZZUserGameRole>(roles);
        suppressZZZRoleChanged = true;
        try
        {
            SelectedZZZRole = selected;
        }
        finally
        {
            suppressZZZRoleChanged = false;
        }

        return true;
    }

    private async Task ApplyZZZEmptyStateAsync(int generation, InfoBarMessage? message, bool preserveSummary = false)
    {
        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        if (!IsCurrentZZZLoad(generation))
        {
            return;
        }

        if (!preserveSummary)
        {
            Summary = null;
        }

        IsInitialized = true;
        if (message is not null)
        {
            scopeContext.Messenger.Send(message);
        }
    }

    /// <summary>
    /// 米游社要求 x-rpc-device_fp 必须是「已注册」的设备指纹：实测缺失或未注册的随机值
    /// 一律返回 10041（原神 index 则是 5003）。指纹为空时先补打一次；仍被 10041 拒绝时
    /// 强制重打并重试一次（只重试基础列表这一条，重试成功后批量详情自然带上新指纹）。
    /// </summary>
    private async Task<Response<ZZZAvatarListWrapper<ZZZAvatarBasic>>?> FetchZZZAgentsWithDeviceFpRetryAsync(UserAndUid userAndUid, ZZZUserGameRole role, int loadGeneration)
    {
        Ellen.Launcher.ViewModel.User.User? bindingUser = await scopeContext.UserService.GetCurrentUserAsync().ConfigureAwait(false);

        if (!userAndUid.User.IsOversea
            && bindingUser is not null
            && string.IsNullOrEmpty(userAndUid.User.Fingerprint))
        {
            await scopeContext.UserFingerprintService.TryInitializeAsync(bindingUser, CancellationToken).ConfigureAwait(false);
            if (!IsCurrentZZZLoad(loadGeneration))
            {
                return null;
            }
        }

        Response<ZZZAvatarListWrapper<ZZZAvatarBasic>> response = await scopeContext.ZZZGameRecordClient
            .GetZZZAgentsAsync(userAndUid.User, role.GameUid, role.Region, CancellationToken)
            .ConfigureAwait(false);

        if (!IsCurrentZZZLoad(loadGeneration)
            || userAndUid.User.IsOversea
            || bindingUser is null
            || response.ReturnCode is not 10041)
        {
            return response;
        }

        string previousFingerprint = userAndUid.User.Fingerprint ?? string.Empty;
        await scopeContext.UserFingerprintService
            .TryInitializeAsync(bindingUser, CancellationToken, forceRefresh: true)
            .ConfigureAwait(false);

        if (!IsCurrentZZZLoad(loadGeneration)
            || string.IsNullOrEmpty(userAndUid.User.Fingerprint)
            || string.Equals(userAndUid.User.Fingerprint, previousFingerprint, StringComparison.Ordinal))
        {
            return response;
        }

        return await scopeContext.ZZZGameRecordClient
            .GetZZZAgentsAsync(userAndUid.User, role.GameUid, role.Region, CancellationToken)
            .ConfigureAwait(false);
    }

    private async Task ShowZZZRefreshFailedUsingCacheAsync(int generation, string? reason = null)
    {
        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        if (!IsCurrentZZZLoad(generation))
        {
            return;
        }

        scopeContext.Messenger.Send(InfoBarMessage.Warning(WithZZZFailureReason(SH.ViewPageAvatarPropertyZZZRefreshFailedUsingCache, reason)));
    }

    private static string FormatZZZFailureReason(int returnCode, string? message)
    {
        if (returnCode is 0)
        {
            return string.Empty;
        }

        return $"{returnCode} {message}".Trim();
    }

    private static string WithZZZFailureReason(string baseMessage, string? reason)
    {
        return string.IsNullOrEmpty(reason) ? baseMessage : $"{baseMessage}（{reason}）";
    }

    private async Task SetZZZLoadingAsync(bool value)
    {
        await scopeContext.TaskContext.SwitchToMainThreadAsync();
        IsZZZLoading = value;
    }

    private bool IsCurrentZZZLoad(int generation)
    {
        return IsZZZMode && generation == Volatile.Read(ref zzzLoadGeneration);
    }

    private static (AvatarView View, ZZZFullAgent? Agent) CreateViewFromCache(ZZZAvatarBasic basic, ZZZAvatarCache cache)
    {
        cache.WikiAssets.TryGetValue(basic.Name, out ZZZWikiAssetCache? assets);
        ImmutableArray<Uri> skillIcons = ToUris(assets?.SkillIcons);
        ImmutableArray<Uri> cinemaImages = ToUris(assets?.CinemaImages);

        if (cache.DetailsJson.TryGetValue(basic.Id, out string? detailJson))
        {
            try
            {
                ZZZAvatarListWrapper<ZZZFullAgent>? wrapper = JsonSerializer.Deserialize<ZZZAvatarListWrapper<ZZZFullAgent>>(detailJson);
                if (wrapper?.List.FirstOrDefault() is { } fullAgent)
                {
                    AvatarView fullView = ZZZAvatarViewFactory.Create(fullAgent, skillIcons);
                    if (SelectCinemaImage(cinemaImages, fullAgent.Rank) is { } cinema)
                    {
                        fullView.NameCard = cinema;
                    }

                    return (fullView, fullAgent);
                }
            }
            catch
            {
                // 缓存中的单条详情损坏时退回简略视图。
            }
        }

        AvatarView basicView = ZZZAvatarViewFactory.CreateBasic(basic);
        if (SelectCinemaImage(cinemaImages, basic.Rank) is { } basicCinema)
        {
            basicView.NameCard = basicCinema;
        }

        return (basicView, null);
    }

    private static ImmutableArray<Uri> ToUris(string[]? values)
    {
        if (values is not { Length: > 0 })
        {
            return [];
        }

        ImmutableArray<Uri>.Builder builder = ImmutableArray.CreateBuilder<Uri>(values.Length);
        foreach (string value in values)
        {
            if (Uri.TryCreate(value, UriKind.Absolute, out Uri? uri))
            {
                builder.Add(uri);
            }
        }

        return builder.ToImmutable();
    }

    private static void SaveWikiAssets(ConcurrentDictionary<string, ZZZWikiAssetCache> target, string agentName, ZZZAgentWikiAssets assets)
    {
        target[agentName] = new ZZZWikiAssetCache
        {
            CinemaImages = [.. assets.CinemaImages.Select(static uri => uri.ToString())],
            SkillIcons = [.. assets.SkillIcons.Select(static uri => uri.ToString())],
        };
    }

    [Command("RefreshFromHoyolabGameRecordCommand")]
    private async Task RefreshByHoyolabGameRecordAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Refresh", "AvatarPropertyViewModel.Command"));

        if (IsZZZMode)
        {
            // 同步同时刷新角色列表与代理人；LoadZZZRolesAsync 内部会用 forceRefresh 传给代理人。
            // 与原神同步同款：模态进度弹窗锁定交互直到数据读取完成——之前只转小圈，
            // 拉取期间用户可以切角色/切游戏，和 IsCurrentZZZLoad 的代次守卫打架。
            try
            {
                ContentDialog dialog = await scopeContext.ContentDialogFactory
                    .CreateForIndeterminateProgressAsync(SH.ViewModelAvatarPropertyFetch)
                    .ConfigureAwait(false);

                using (await scopeContext.ContentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
                {
                    await LoadZZZRolesAsync(forceRefresh: true).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
            }

            return;
        }

        if (await scopeContext.UserService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is { } userAndUid)
        {
            using CancellationTokenSource linkedCts = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken, refreshTokenProvider.GetNewToken());
            await PrivateRefreshAsync(userAndUid, RefreshOptionKind.RequestFromHoyolabGameRecord, linkedCts.Token).ConfigureAwait(false);
        }
    }

    [SuppressMessage("", "SH003")]
    private async Task PrivateRefreshAsync(UserAndUid userAndUid, RefreshOptionKind optionKind, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(metadataContext);

        try
        {
            Summary? summary;
            using (await EnterCriticalSectionAsync().ConfigureAwait(false))
            {
                ContentDialog dialog = await scopeContext.ContentDialogFactory
                    .CreateForIndeterminateProgressAsync(SH.ViewModelAvatarPropertyFetch)
                    .ConfigureAwait(false);
                token.ThrowIfCancellationRequested();

                using (await scopeContext.ContentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
                {
                    token.ThrowIfCancellationRequested();
                    summary = await scopeContext.AvatarInfoService
                        .GetSummaryAsync(metadataContext, userAndUid, optionKind, token)
                        .ConfigureAwait(false);
                }
            }

            await scopeContext.TaskContext.SwitchToMainThreadAsync();
            token.ThrowIfCancellationRequested();
            genshinSummary = summary;
            if (!IsZZZMode)
            {
                Summary = summary;
                PrivateSortAvatars();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Failed to refresh avatar summary.");
            scopeContext.Messenger.Send(InfoBarMessage.Error(ex));
        }
    }

    private void PrivateSortAvatars()
    {
        ArgumentNullException.ThrowIfNull(SortDescriptionKind);
        if (Summary?.Avatars is not { } avatars)
        {
            return;
        }

        using (avatars.DeferRefresh())
        {
            avatars.SortDescriptions.Clear();
            foreach (ref readonly SortDescription sd in AvatarPropertySortDescriptions.Get(SortDescriptionKind.Value).AsSpan())
            {
                avatars.SortDescriptions.Add(sd);
            }
        }

        avatars.MoveCurrentToFirst();
    }

    [Command("CultivateCommand")]
    private async Task CultivateAsync(AvatarView? avatar)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Cultivate", "AvatarPropertyViewModel.Command"));

        if (avatar is null)
        {
            return;
        }

        if (IsZZZMode)
        {
            // 绝区零没有原神式的武器/培养元数据：当前值来自游戏记录，目标由弹窗选择，材料走云端养成计算器。
            await CultivateZzzAsync(avatar).ConfigureAwait(false);
            return;
        }

        if (avatar.IsMetadataSynthesized)
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelAvatarPropertyPlayerCultivateUnsupported));
            return;
        }

        if (avatar.Weapon is null)
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelAvatarPropertyCalculateWeaponNull));
            return;
        }

        CalculableOptions options = new(avatar, avatar.Weapon);
        CultivatePromotionDeltaDialog dialog = await scopeContext.ContentDialogFactory
            .CreateInstanceAsync<CultivatePromotionDeltaDialog>(scopeContext.ServiceProvider, options)
            .ConfigureAwait(false);

        if (await dialog.GetPromotionDeltaAsync().ConfigureAwait(false) is not (true, { } deltaOptions))
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(metadataContext);
        CalculatorBatchConsumption batchConsumption = OfflineCalculator.CalculateBatchConsumption(deltaOptions.Delta, metadataContext);

        if (!await SaveCultivationAsync(batchConsumption.Items.Single(), deltaOptions).ConfigureAwait(false))
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning));
        }
    }

    [Command("AddAvatarToPlanCommand")]
    private async Task AddAvatarToPlanAsync(AvatarView? avatar)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("AddAvatarToPlan", "AvatarPropertyViewModel.Command"));

        if (avatar is null)
        {
            return;
        }

        if (avatar.IsMetadataSynthesized)
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelAvatarPropertyPlayerCultivateUnsupported));
            return;
        }

        CalculableOptions options = new(avatar, null);
        CultivatePromotionDeltaDialog dialog = await scopeContext.ContentDialogFactory
            .CreateInstanceAsync<CultivatePromotionDeltaDialog>(scopeContext.ServiceProvider, options)
            .ConfigureAwait(false);

        if (await dialog.GetPromotionDeltaAsync().ConfigureAwait(false) is not (true, { } deltaOptions))
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(metadataContext);
        ArgumentNullException.ThrowIfNull(avatar.Weapon);

        ICalculable weapon = avatar.Weapon.ToCalculable();
        deltaOptions.Delta.Weapon = new()
        {
            Id = avatar.Weapon!.Id,
            LevelCurrent = weapon.LevelCurrent,
            LevelTarget = weapon.LevelCurrent,
        };

        CalculatorBatchConsumption batchConsumption = OfflineCalculator.CalculateBatchConsumption(deltaOptions.Delta, metadataContext);

        if (!await SaveAvatarOnlyCultivationAsync(batchConsumption.Items.Single(), deltaOptions).ConfigureAwait(false))
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning));
        }
    }

    [Command("AddWeaponToPlanCommand")]
    private async Task AddWeaponToPlanAsync(AvatarView? avatar)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("AddWeaponToPlan", "AvatarPropertyViewModel.Command"));

        if (avatar is null || avatar.Weapon is null)
        {
            if (avatar is null) return;
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelAvatarPropertyCalculateWeaponNull));
            return;
        }

        CalculableOptions options = new(null, avatar.Weapon);
        CultivatePromotionDeltaDialog dialog = await scopeContext.ContentDialogFactory
            .CreateInstanceAsync<CultivatePromotionDeltaDialog>(scopeContext.ServiceProvider, options)
            .ConfigureAwait(false);

        if (await dialog.GetPromotionDeltaAsync().ConfigureAwait(false) is not (true, { } deltaOptions))
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(metadataContext);

        deltaOptions.Delta.AvatarId = avatar.Id;
        deltaOptions.Delta.AvatarLevelCurrent = avatar.LevelNumber;
        deltaOptions.Delta.AvatarLevelTarget = avatar.LevelNumber;
        deltaOptions.Delta.SkillList = [];

        CalculatorBatchConsumption batchConsumption = OfflineCalculator.CalculateBatchConsumption(deltaOptions.Delta, metadataContext);

        if (!await SaveWeaponOnlyCultivationAsync(batchConsumption.Items.Single(), deltaOptions).ConfigureAwait(false))
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning));
        }
    }
    [Command("BatchCultivateCommand")]
    private async Task BatchCultivateAsync(bool full)
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI($"Batch cultivate, full: {full}", "AvatarPropertyViewModel.Command"));

        if (Summary is not { Avatars: { } avatars })
        {
            return;
        }

        if (IsZZZMode)
        {
            // 绝区零批量固定「当前 → 满级」，策略固定覆盖已有，材料走云端养成计算器。
            await BatchCultivateZzzAsync(full, avatars).ConfigureAwait(false);
            return;
        }

        ImmutableArray<AvatarView> targetAvatars;

        if (!full)
        {
            AvatarPropertyMultiAvatarCultivateSelectDialog selectDialog = await scopeContext.ContentDialogFactory
                .CreateInstanceAsync<AvatarPropertyMultiAvatarCultivateSelectDialog>(scopeContext.ServiceProvider)
                .ConfigureAwait(false);

            await scopeContext.TaskContext.SwitchToMainThreadAsync();
            selectDialog.Avatars = avatars;
            if (!await selectDialog.SelectAvatarsAsync().ConfigureAwait(false))
            {
                return;
            }

            if (!selectDialog.SelectedAvatars.Any())
            {
                scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelAvatarPropertyBatchCultivateNoSelectedAvatar));
                return;
            }

            targetAvatars = selectDialog.SelectedAvatars;
        }
        else
        {
            targetAvatars = [.. avatars.Source];
        }

        CultivatePromotionDeltaBatchDialog dialog = await scopeContext.ContentDialogFactory
            .CreateInstanceAsync<CultivatePromotionDeltaBatchDialog>(scopeContext.ServiceProvider)
            .ConfigureAwait(false);

        if (await dialog.GetPromotionDeltaBaselineAsync().ConfigureAwait(false) is not (true, { } baseline))
        {
            return;
        }

        ArgumentNullException.ThrowIfNull(baseline.Delta.Weapon);

        ContentDialog progressDialog = await scopeContext.ContentDialogFactory
            .CreateForIndeterminateProgressAsync(SH.ViewModelAvatarPropertyBatchCultivateProgressTitle)
            .ConfigureAwait(false);

        BatchCultivateResult result = default;
        using (await scopeContext.ContentDialogFactory.BlockAsync(progressDialog).ConfigureAwait(false))
        {
            ImmutableArray<CalculatorAvatarPromotionDelta>.Builder deltasBuilder = ImmutableArray.CreateBuilder<CalculatorAvatarPromotionDelta>();
            foreach (AvatarView avatar in targetAvatars)
            {
                if (avatar.IsMetadataSynthesized)
                {
                    ++result.SkippedCount;
                    continue;
                }

                if (!baseline.Delta.TryGetNonErrorCopy(avatar, out CalculatorAvatarPromotionDelta? copy))
                {
                    ++result.SkippedCount;
                    continue;
                }

                deltasBuilder.Add(copy);
            }

            ImmutableArray<CalculatorAvatarPromotionDelta> deltas = deltasBuilder.ToImmutable();

            ArgumentNullException.ThrowIfNull(metadataContext);
            CalculatorBatchConsumption batchConsumption = OfflineCalculator.CalculateBatchConsumption(deltas, metadataContext);

            foreach ((CalculatorConsumption consumption, CalculatorAvatarPromotionDelta delta) in batchConsumption.Items.Zip(deltas))
            {
                if (!await SaveCultivationAsync(consumption, new(delta, baseline.Strategy), true).ConfigureAwait(false))
                {
                    break;
                }

                ++result.SucceedCount;
            }
        }

        InfoBarMessage message = result.SkippedCount > 0
            ? InfoBarMessage.Warning(SH.FormatViewModelCultivationBatchAddIncompleted(result.SucceedCount, result.SkippedCount))
            : InfoBarMessage.Success(SH.FormatViewModelCultivationBatchAddCompleted(result.SucceedCount, result.SkippedCount));

        scopeContext.Messenger.Send(message);
    }

    /// <summary>未获取到代理人详情（等级/技能）时的提示；暂无对应资源键，沿用代码内硬编码中文的先例。</summary>
    private const string ZzzCultivateNoDetailWarning = "未获取到该代理人的详细数据，请先同步角色信息";

    // skill_type 映射：0=普攻、1=特殊技、2=闪避、3=连携技、5=核心技、6=支援技；核心技上限 7，其余 12。
    private const uint ZzzSkillTypeAttack = 0;
    private const uint ZzzSkillTypeDodge = 2;
    private const uint ZzzSkillTypeSupport = 6;
    private const uint ZzzSkillTypeSpecial = 1;
    private const uint ZzzSkillTypeChain = 3;
    private const uint ZzzSkillTypeCore = 5;

    private const uint ZzzAvatarMaxLevel = 60;

    private const uint ZzzWeaponMaxLevel = 60;

    /// <summary>六技能目标等级（普攻/闪避/支援/特殊/连携/核心），单人来自弹窗选择，批量固定满级。</summary>
    private sealed record ZzzSkillTargets(uint Attack, uint Dodge, uint Support, uint Special, uint Chain, uint Core);

    private static readonly ZzzSkillTargets ZzzFullLevelSkillTargets = new(12, 12, 12, 12, 12, 7);

    private async Task CultivateZzzAsync(AvatarView avatar)
    {
        if (!zzzAgentDetails.TryGetValue(avatar.Id, out ZZZFullAgent? agent))
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(ZzzCultivateNoDetailWarning));
            return;
        }

        ZZZCultivateDeltaDialog dialog = await scopeContext.ContentDialogFactory
            .CreateInstanceAsync<ZZZCultivateDeltaDialog>(scopeContext.ServiceProvider, CreateZzzCultivateDeltaOptions(avatar, agent))
            .ConfigureAwait(false);

        if (await dialog.GetZzzCultivateDeltaAsync().ConfigureAwait(false) is not (true, { } result))
        {
            return;
        }

        (bool isOk, UserAndUid? userAndUid, ZZZUserGameRole? role) = await ResolveFirstZzzGameRoleAsync().ConfigureAwait(false);
        if (!isOk || userAndUid is null || role is null)
        {
            return;
        }

        ZzzSkillTargets targets = new(result.AttackTarget, result.DodgeTarget, result.SupportTarget, result.SpecialTarget, result.ChainTarget, result.CoreTarget);

        ZZZAvatarCalcPlan plan = CreateZzzAvatarCalcPlan(agent, result.AvatarLevelTarget, targets, result.WeaponLevelTarget);

        ImmutableArray<CalculateItem> items;
        ImmutableArray<CalculateItem> weaponItems;
        ZZZAvatarCalcConsumption? consumption;
        using (IServiceScope scope = scopeContext.ServiceScopeFactory.CreateScope())
        {
            IServiceProvider scopedProvider = scope.ServiceProvider;
            ZZZCalculateClient calculateClient = scopedProvider.GetRequiredService<ZZZCalculateClient>();

            Response<ZZZAvatarCalcConsumption> calcResponse = await calculateClient
                .AvatarCalcAsync(userAndUid.User, role.GameUid, role.Region, avatar.Id, plan, CancellationToken)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(calcResponse, scopedProvider, out consumption))
            {
                return;
            }

            items = MergeZzzConsumeItems(consumption);
            weaponItems = MergeZzzWeaponConsumeItems(consumption);
        }

        // 直连计算器的链路必须显式收割材料与音擎元数据（不经过养成元数据服务的 CalcAvatarAsync），
        // 否则音擎材料不在上下文里，条目卡显示「？？？」。
        await HarvestZzzMaterialsAsync(consumption, plan, agent).ConfigureAwait(false);

        ZzzWeaponPlanSave? weaponPlan = plan.Weapon is not null && agent.Weapon is { } equipped
            ? new ZzzWeaponPlanSave((uint)equipped.Id, (uint)equipped.Level, plan.Weapon.Level, weaponItems)
            : null;

        await SaveZzzCultivationAsync(
            avatar.Id,
            (uint)agent.Level,
            result.AvatarLevelTarget,
            CreateZzzSkillLevelValues(agent, targets),
            result.Strategy,
            items,
            weaponPlan,
            isBatch: false).ConfigureAwait(false);
    }

    private async Task BatchCultivateZzzAsync(bool full, IAdvancedCollectionView<AvatarView> avatars)
    {
        ImmutableArray<AvatarView> targetAvatars;
        if (!full)
        {
            AvatarPropertyMultiAvatarCultivateSelectDialog selectDialog = await scopeContext.ContentDialogFactory
                .CreateInstanceAsync<AvatarPropertyMultiAvatarCultivateSelectDialog>(scopeContext.ServiceProvider)
                .ConfigureAwait(false);

            await scopeContext.TaskContext.SwitchToMainThreadAsync();
            selectDialog.Avatars = avatars;
            if (!await selectDialog.SelectAvatarsAsync().ConfigureAwait(false))
            {
                return;
            }

            if (!selectDialog.SelectedAvatars.Any())
            {
                scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelAvatarPropertyBatchCultivateNoSelectedAvatar));
                return;
            }

            targetAvatars = selectDialog.SelectedAvatars;
        }
        else
        {
            targetAvatars = [.. avatars.Source];
        }

        ContentDialogResult confirm = await scopeContext.ContentDialogFactory
            .CreateForConfirmCancelAsync(SH.ViewModelCultivationZZZCultivateBatchTitle, SH.ViewModelCultivationZZZCultivateBatchConfirm)
            .ConfigureAwait(false);

        if (confirm is not ContentDialogResult.Primary)
        {
            return;
        }

        (bool isOk, UserAndUid? userAndUid, ZZZUserGameRole? role) = await ResolveFirstZzzGameRoleAsync().ConfigureAwait(false);
        if (!isOk || userAndUid is null || role is null)
        {
            return;
        }

        ContentDialog progressDialog = await scopeContext.ContentDialogFactory
            .CreateForIndeterminateProgressAsync(SH.ViewModelAvatarPropertyBatchCultivateProgressTitle)
            .ConfigureAwait(false);

        BatchCultivateResult result = default;
        using (await scopeContext.ContentDialogFactory.BlockAsync(progressDialog).ConfigureAwait(false))
        {
            using IServiceScope scope = scopeContext.ServiceScopeFactory.CreateScope();
            IServiceProvider scopedProvider = scope.ServiceProvider;
            ZZZCalculateClient calculateClient = scopedProvider.GetRequiredService<ZZZCalculateClient>();

            foreach (AvatarView avatar in targetAvatars)
            {
                if (!zzzAgentDetails.TryGetValue(avatar.Id, out ZZZFullAgent? agent))
                {
                    ++result.SkippedCount;
                    continue;
                }

                ZZZAvatarCalcPlan plan = CreateZzzAvatarCalcPlan(agent, ZzzAvatarMaxLevel, ZzzFullLevelSkillTargets, ZzzWeaponMaxLevel);

                Response<ZZZAvatarCalcConsumption> calcResponse = await calculateClient
                    .AvatarCalcAsync(userAndUid.User, role.GameUid, role.Region, avatar.Id, plan, CancellationToken)
                    .ConfigureAwait(false);

                if (!ResponseValidator.TryValidate(calcResponse, scopedProvider, out ZZZAvatarCalcConsumption? consumption))
                {
                    break;
                }

                // 直连计算器的链路必须显式收割材料与音擎元数据，否则条目卡材料显示「？？？」。
                await HarvestZzzMaterialsAsync(consumption, plan, agent).ConfigureAwait(false);

                ZzzWeaponPlanSave? weaponPlan = plan.Weapon is not null && agent.Weapon is { } equipped
                    ? new ZzzWeaponPlanSave((uint)equipped.Id, (uint)equipped.Level, plan.Weapon.Level, MergeZzzWeaponConsumeItems(consumption))
                    : null;

                if (!await SaveZzzCultivationAsync(
                    avatar.Id,
                    (uint)agent.Level,
                    ZzzAvatarMaxLevel,
                    CreateZzzSkillLevelValues(agent, ZzzFullLevelSkillTargets),
                    ConsumptionSaveStrategyKind.OverwriteExisting,
                    MergeZzzConsumeItems(consumption),
                    weaponPlan,
                    isBatch: true).ConfigureAwait(false))
                {
                    break;
                }

                ++result.SucceedCount;

                // 云端养成计算器有风控，批量请求之间留出间隔。
                await Task.Delay(200, CancellationToken).ConfigureAwait(false);
            }
        }

        InfoBarMessage message = result.SkippedCount > 0
            ? InfoBarMessage.Warning(SH.FormatViewModelCultivationBatchAddIncompleted(result.SucceedCount, result.SkippedCount))
            : InfoBarMessage.Success(SH.FormatViewModelCultivationBatchAddCompleted(result.SucceedCount, result.SkippedCount));

        scopeContext.Messenger.Send(message);
    }

    /// <summary>解析当前用户绑定的第一个绝区零游戏角色；失败时发送警告。</summary>
    private async ValueTask<(bool IsOk, UserAndUid? UserAndUid, ZZZUserGameRole? Role)> ResolveFirstZzzGameRoleAsync()
    {
        if (await scopeContext.UserService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
            return (false, null, null);
        }

        Response<ListWrapper<ZZZUserGameRole>> roleResponse = await scopeContext.BindingClient
            .GetZZZUserGameRolesAsync(userAndUid.User, CancellationToken)
            .ConfigureAwait(false);

        if (!ResponseValidator.TryValidateWithoutUINotification(roleResponse, scopeContext.ServiceProvider, out ListWrapper<ZZZUserGameRole>? roleWrapper)
            || roleWrapper.List.FirstOrDefault() is not { } role)
        {
            scopeContext.Messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
            return (false, null, null);
        }

        return (true, userAndUid, role);
    }

    /// <summary>音擎子计划（武器目标>当前时与代理人条目分开成卡保存）。</summary>
    private sealed record ZzzWeaponPlanSave(uint WeaponId, uint LevelFrom, uint LevelTo, ImmutableArray<CalculateItem> Items);

    private async ValueTask<bool> SaveZzzCultivationAsync(
        uint avatarId,
        uint avatarLevelFrom,
        uint avatarLevelTo,
        ZzzSkillLevelValues skills,
        ConsumptionSaveStrategyKind strategy,
        ImmutableArray<CalculateItem> items,
        ZzzWeaponPlanSave? weaponPlan,
        bool isBatch)
    {
        ConsumptionSaveResultKind saveKind = await scopeContext.CultivationService.SaveConsumptionAsync(new InputConsumption
        {
            Type = CultivateType.ZZZAvatar,
            ItemId = avatarId,
            Items = items,
            LevelInformation = LevelInformation.FromZZZ(avatarLevelFrom, avatarLevelTo, skills),
            Strategy = strategy,
        }).ConfigureAwait(false);

        InfoBarMessage? message = saveKind switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.Skipped => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveSkippedHint),
            ConsumptionSaveResultKind.NoItem => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => isBatch ? default : InfoBarMessage.Success(SH.ViewModelCultivationEntryAddSuccess),
            _ => default,
        };

        if (message is not null)
        {
            scopeContext.Messenger.Send(message);
        }

        bool succeed = saveKind is not ConsumptionSaveResultKind.NoProject;

        // 音擎目标>当前：音擎单独成卡（与原神武器条目同逻辑），材料只含 weapon_consume。
        if (weaponPlan is not { } plan || !succeed)
        {
            return succeed;
        }

        ConsumptionSaveResultKind weaponSaveKind = await scopeContext.CultivationService.SaveConsumptionAsync(new InputConsumption
        {
            Type = CultivateType.ZZZWeapon,
            ItemId = plan.WeaponId,
            Items = plan.Items,
            LevelInformation = LevelInformation.FromZZZWeapon(plan.LevelFrom, plan.LevelTo),
            Strategy = strategy,
        }).ConfigureAwait(false);

        InfoBarMessage? weaponMessage = weaponSaveKind switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.Skipped => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveSkippedHint),
            ConsumptionSaveResultKind.NoItem => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => isBatch ? default : InfoBarMessage.Success(SH.ViewModelCultivationEntryAddSuccess),
            _ => default,
        };

        if (weaponMessage is not null)
        {
            scopeContext.Messenger.Send(weaponMessage);
        }

        return succeed && weaponSaveKind is not ConsumptionSaveResultKind.NoProject;
    }

    /// <summary>收割「我的角色」直连计算器链路的材料与音擎元数据，落盘到养成材料缓存。</summary>
    private async ValueTask HarvestZzzMaterialsAsync(ZZZAvatarCalcConsumption consumption, ZZZAvatarCalcPlan plan, ZZZFullAgent agent)
    {
        using (IServiceScope scope = scopeContext.ServiceScopeFactory.CreateScope())
        {
            IZZZCultivationMetadataService metadataService = scope.ServiceProvider.GetRequiredService<IZZZCultivationMetadataService>();

            // plan.Weapon 为 null 表示音擎目标≤当前未下发 weapon_info，此时不收割音擎元数据。
            await metadataService.HarvestMaterialsAsync(consumption, plan.Weapon is not null ? agent.Weapon : null, CancellationToken).ConfigureAwait(false);
        }
    }

    private static ZZZCultivateDeltaOptions CreateZzzCultivateDeltaOptions(AvatarView avatar, ZZZFullAgent agent)
    {
        return new ZZZCultivateDeltaOptions
        {
            AvatarName = avatar.Name,
            AvatarIcon = avatar.Icon,
            AvatarQuality = avatar.Quality,
            AvatarLevelCurrent = (uint)agent.Level,
            Weapon = agent.Weapon is { } weapon && weapon.Id > 0
                ? new ZZZCultivateDeltaWeapon
                {
                    Name = weapon.Name,
                    Icon = Uri.TryCreate(weapon.Icon, UriKind.Absolute, out Uri? weaponIcon) ? weaponIcon : default!,
                    CurrentLevel = Math.Clamp((uint)weapon.Level, 1U, ZzzWeaponMaxLevel),
                }
                : null,
            Skills =
            [
                CreateZzzCultivateDeltaSkill(avatar, agent, ZzzSkillTypeAttack, CultivateEntryView.ZzzSkillNameAttack),
                CreateZzzCultivateDeltaSkill(avatar, agent, ZzzSkillTypeDodge, CultivateEntryView.ZzzSkillNameDodge),
                CreateZzzCultivateDeltaSkill(avatar, agent, ZzzSkillTypeSupport, CultivateEntryView.ZzzSkillNameSupport),
                CreateZzzCultivateDeltaSkill(avatar, agent, ZzzSkillTypeSpecial, CultivateEntryView.ZzzSkillNameSpecial),
                CreateZzzCultivateDeltaSkill(avatar, agent, ZzzSkillTypeChain, CultivateEntryView.ZzzSkillNameChain),
                CreateZzzCultivateDeltaSkill(avatar, agent, ZzzSkillTypeCore, CultivateEntryView.ZzzSkillNameCore),
            ],
        };
    }

    private static ZZZCultivateDeltaSkill CreateZzzCultivateDeltaSkill(AvatarView avatar, ZZZFullAgent agent, uint skillType, string fallbackName)
    {
        ZZZSkill? skill = agent.Skills.FirstOrDefault(candidate => candidate.SkillType == (int)skillType);
        string? title = skill?.Items.FirstOrDefault()?.Title;
        string name = string.IsNullOrEmpty(title) ? fallbackName : title;

        return new ZZZCultivateDeltaSkill
        {
            SkillType = skillType,
            Name = name,
            Icon = GetZzzSkillIcon(avatar, title),
            CurrentLevel = GetZzzSkillCurrentLevel(agent, skillType),
            MaxLevel = GetZzzSkillMaxLevel(skillType),
        };
    }

    private static Uri? GetZzzSkillIcon(AvatarView avatar, string? skillTitle)
    {
        if (string.IsNullOrEmpty(skillTitle))
        {
            return null;
        }

        // avatar.Skills 由 ZZZAvatarViewFactory 按同一份代理人详情生成，技能名称一致。
        return avatar.Skills.FirstOrDefault(view => string.Equals(view.Name, skillTitle, StringComparison.Ordinal))?.Icon;
    }

    private static uint GetZzzSkillCurrentLevel(ZZZFullAgent agent, uint skillType)
    {
        if (agent.Skills.FirstOrDefault(candidate => candidate.SkillType == (int)skillType) is not { } skill || skill.Level <= 0)
        {
            return 1U;
        }

        // 游戏记录的技能等级是含影画加成的显示值，而 avatar_calc 的 init_level 必须传基础值，
        // 直接传显示值（如 +2 后的 13）会被服务端按越界拒绝（-400005）。
        // 折算规则见 ZzzSkillLevelRules（核心技不受影画影响，非核心技按层数 +2/+4）。
        return ZzzSkillLevelRules.ToBaseLevel(skillType, skill.Level, agent.Rank);
    }

    private static uint GetZzzSkillMaxLevel(uint skillType)
    {
        return ZzzSkillLevelRules.MaxLevel(skillType);
    }

    private static ZZZAvatarCalcPlan CreateZzzAvatarCalcPlan(ZZZFullAgent agent, uint avatarLevelTarget, ZzzSkillTargets targets, uint? weaponLevelTarget)
    {
        ImmutableArray<(uint SkillType, uint Level, uint InitLevel)> skills =
        [
            (ZzzSkillTypeAttack, targets.Attack, GetZzzSkillCurrentLevel(agent, ZzzSkillTypeAttack)),
            (ZzzSkillTypeDodge, targets.Dodge, GetZzzSkillCurrentLevel(agent, ZzzSkillTypeDodge)),
            (ZzzSkillTypeSupport, targets.Support, GetZzzSkillCurrentLevel(agent, ZzzSkillTypeSupport)),
            (ZzzSkillTypeSpecial, targets.Special, GetZzzSkillCurrentLevel(agent, ZzzSkillTypeSpecial)),
            (ZzzSkillTypeChain, targets.Chain, GetZzzSkillCurrentLevel(agent, ZzzSkillTypeChain)),
            (ZzzSkillTypeCore, targets.Core, GetZzzSkillCurrentLevel(agent, ZzzSkillTypeCore)),
        ];

        // 音擎：游戏记录的等级就是基础值（无影画加成）。目标不高于当前时不下发 weapon_info，
        // 服务端对等值升级同样返回 0 条 weapon_consume，这里直接省略。
        ZZZAvatarCalcWeaponPlan? weapon = null;
        if (weaponLevelTarget is { } target && agent.Weapon is { } equipped && target > (uint)equipped.Level)
        {
            weapon = new ZZZAvatarCalcWeaponPlan
            {
                WeaponId = (uint)equipped.Id,
                Level = Math.Clamp(target, (uint)equipped.Level + 1, ZzzWeaponMaxLevel),
                InitLevel = Math.Clamp((uint)equipped.Level, 1U, ZzzWeaponMaxLevel),
            };
        }

        return new ZZZAvatarCalcPlan
        {
            AvatarCurrentLevel = (uint)agent.Level,
            AvatarLevel = avatarLevelTarget,
            Skills = skills,
            Weapon = weapon,
        };
    }

    private static ZzzSkillLevelValues CreateZzzSkillLevelValues(ZZZFullAgent agent, ZzzSkillTargets targets)
    {
        return new ZzzSkillLevelValues
        {
            AttackFrom = GetZzzSkillCurrentLevel(agent, ZzzSkillTypeAttack),
            AttackTo = targets.Attack,
            DodgeFrom = GetZzzSkillCurrentLevel(agent, ZzzSkillTypeDodge),
            DodgeTo = targets.Dodge,
            SupportFrom = GetZzzSkillCurrentLevel(agent, ZzzSkillTypeSupport),
            SupportTo = targets.Support,
            SpecialFrom = GetZzzSkillCurrentLevel(agent, ZzzSkillTypeSpecial),
            SpecialTo = targets.Special,
            ChainFrom = GetZzzSkillCurrentLevel(agent, ZzzSkillTypeChain),
            ChainTo = targets.Chain,
            CoreFrom = GetZzzSkillCurrentLevel(agent, ZzzSkillTypeCore),
            CoreTo = targets.Core,
        };
    }

    private static ImmutableArray<CalculateItem> MergeZzzConsumeItems(ZZZAvatarCalcConsumption consumption)
    {
        // 代理人条目只含代理人等级与技能消耗（音擎消耗单独成卡，见 MergeZzzWeaponConsumeItems）；
        // 两者可能重叠同一材料（丁尼/突破材料），同 id 取较大数量。
        Dictionary<uint, ZZZCalculateConsumeItem> merged = [];
        foreach (ref readonly ZZZCalculateConsumeItem item in consumption.AvatarConsume.AsSpan())
        {
            MergeZzzConsumeItem(merged, item);
        }

        foreach (ref readonly ZZZCalculateConsumeItem item in consumption.SkillConsume.AsSpan())
        {
            MergeZzzConsumeItem(merged, item);
        }

        ImmutableArray<CalculateItem>.Builder items = ImmutableArray.CreateBuilder<CalculateItem>(merged.Count);
        foreach (ZZZCalculateConsumeItem item in merged.Values)
        {
            items.Add(CreateZzzCalculateItem(item));
        }

        return items.MoveToImmutable();
    }

    private static ImmutableArray<CalculateItem> MergeZzzWeaponConsumeItems(ZZZAvatarCalcConsumption consumption)
    {
        // 音擎条目只含 weapon_consume（音擎改装材料），与代理人条目分开保存。
        ImmutableArray<CalculateItem>.Builder items = ImmutableArray.CreateBuilder<CalculateItem>(consumption.WeaponConsume.Length);
        foreach (ref readonly ZZZCalculateConsumeItem item in consumption.WeaponConsume.AsSpan())
        {
            items.Add(CreateZzzCalculateItem(item));
        }

        return items.MoveToImmutable();
    }

    private static CalculateItem CreateZzzCalculateItem(ZZZCalculateConsumeItem item)
    {
        return new CalculateItem
        {
            Id = item.Id,
            Name = item.Name,
            Icon = Uri.TryCreate(item.Icon, UriKind.Absolute, out Uri? icon) ? icon : default!,
            Num = item.Cnt,
            Level = item.Rarity switch
            {
                "S" => QualityType.QUALITY_ORANGE,
                "A" => QualityType.QUALITY_PURPLE,
                "B" => QualityType.QUALITY_BLUE,
                "C" => QualityType.QUALITY_GREEN,
                _ => QualityType.QUALITY_PURPLE,
            },
        };
    }

    private static void MergeZzzConsumeItem(Dictionary<uint, ZZZCalculateConsumeItem> merged, ZZZCalculateConsumeItem item)
    {
        if (merged.TryGetValue(item.Id, out ZZZCalculateConsumeItem? existed))
        {
            if (item.Cnt > existed.Cnt)
            {
                merged[item.Id] = item;
            }
        }
        else
        {
            merged.Add(item.Id, item);
        }
    }

    private async ValueTask<bool> SaveAvatarOnlyCultivationAsync(CalculatorConsumption consumption, CultivatePromotionDeltaOptions options, bool isBatch = false)
    {
        LevelInformation levelInformation = LevelInformation.From(options.Delta);

        InputConsumption avatarInput = new()
        {
            Type = CultivateType.AvatarAndSkill,
            ItemId = options.Delta.AvatarId,
            Items = CalculatorItemHelper.Merge(consumption.AvatarConsume, consumption.AvatarSkillConsume),
            LevelInformation = levelInformation,
            Strategy = options.Strategy,
        };

        ConsumptionSaveResultKind avatarSaveKind = await scopeContext.CultivationService.SaveConsumptionAsync(avatarInput).ConfigureAwait(false);

        InfoBarMessage? avatarMessage = avatarSaveKind switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.Skipped => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveSkippedHint),
            ConsumptionSaveResultKind.NoItem => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => isBatch ? default : InfoBarMessage.Success(SH.ViewModelCultivationEntryAddSuccess),
            _ => default,
        };

        if (avatarMessage is not null)
        {
            scopeContext.Messenger.Send(avatarMessage);
        }

        return avatarSaveKind is not ConsumptionSaveResultKind.NoProject;
    }

    private async ValueTask<bool> SaveWeaponOnlyCultivationAsync(CalculatorConsumption consumption, CultivatePromotionDeltaOptions options, bool isBatch = false)
    {
        LevelInformation levelInformation = LevelInformation.From(options.Delta);

        ArgumentNullException.ThrowIfNull(options.Delta.Weapon);

        InputConsumption weaponInput = new()
        {
            Type = CultivateType.Weapon,
            ItemId = options.Delta.Weapon.Id,
            Items = consumption.WeaponConsume,
            LevelInformation = levelInformation,
            Strategy = options.Strategy,
        };

        ConsumptionSaveResultKind weaponSaveKind = await scopeContext.CultivationService.SaveConsumptionAsync(weaponInput).ConfigureAwait(false);
        InfoBarMessage? weaponMessage = weaponSaveKind switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.Skipped => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveSkippedHint),
            ConsumptionSaveResultKind.NoItem => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => isBatch ? default : InfoBarMessage.Success(SH.ViewModelCultivationEntryAddSuccess),
            _ => default,
        };

        if (weaponMessage is not null)
        {
            scopeContext.Messenger.Send(weaponMessage);
        }

        return weaponSaveKind is not ConsumptionSaveResultKind.NoProject;
    }
    /// <returns><see langword="true"/> if we can continue saving consumptions, otherwise <see langword="false"/>.</returns>
    private async ValueTask<bool> SaveCultivationAsync(CalculatorConsumption consumption, CultivatePromotionDeltaOptions options, bool isBatch = false)
    {
        LevelInformation levelInformation = LevelInformation.From(options.Delta);

        InputConsumption avatarInput = new()
        {
            Type = CultivateType.AvatarAndSkill,
            ItemId = options.Delta.AvatarId,
            Items = CalculatorItemHelper.Merge(consumption.AvatarConsume, consumption.AvatarSkillConsume),
            LevelInformation = levelInformation,
            Strategy = options.Strategy,
        };

        ConsumptionSaveResultKind avatarSaveKind = await scopeContext.CultivationService.SaveConsumptionAsync(avatarInput).ConfigureAwait(false);

        InfoBarMessage? avatarMessage = avatarSaveKind switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.Skipped => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveSkippedHint),
            ConsumptionSaveResultKind.NoItem => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => isBatch ? default : InfoBarMessage.Success(SH.ViewModelCultivationEntryAddSuccess),
            _ => default,
        };

        if (avatarMessage is not null)
        {
            scopeContext.Messenger.Send(avatarMessage);
        }

        if (avatarSaveKind is ConsumptionSaveResultKind.NoProject)
        {
            return false;
        }

        ArgumentNullException.ThrowIfNull(options.Delta.Weapon);

        InputConsumption weaponInput = new()
        {
            Type = CultivateType.Weapon,
            ItemId = options.Delta.Weapon.Id,
            Items = consumption.WeaponConsume,
            LevelInformation = levelInformation,
            Strategy = options.Strategy,
        };

        ConsumptionSaveResultKind weaponSaveKind = await scopeContext.CultivationService.SaveConsumptionAsync(weaponInput).ConfigureAwait(false);
        InfoBarMessage? weaponMessage = weaponSaveKind switch
        {
            ConsumptionSaveResultKind.NoProject => InfoBarMessage.Warning(SH.ViewModelCultivationEntryAddWarning),
            ConsumptionSaveResultKind.Skipped => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveSkippedHint),
            ConsumptionSaveResultKind.NoItem => isBatch ? default : InfoBarMessage.Information(SH.ViewModelCultivationConsumptionSaveNoItemHint),
            ConsumptionSaveResultKind.Added => isBatch ? default : InfoBarMessage.Success(SH.ViewModelCultivationEntryAddSuccess),
            _ => default,
        };

        if (weaponMessage is not null)
        {
            scopeContext.Messenger.Send(weaponMessage);
        }

        return weaponSaveKind is not ConsumptionSaveResultKind.NoProject;
    }

    [Command("ExportToTextCommand")]
    private async Task ExportToTextAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Export as text to ClipBoard", "AvatarPropertyViewModel.Command"));

        if (Summary is not { Avatars.CurrentItem: { } avatar })
        {
            return;
        }

        InfoBarMessage message = await scopeContext.ClipboardProvider.SetTextAsync(AvatarViewTextTemplating.GetTemplatedText(avatar)).ConfigureAwait(false)
            ? InfoBarMessage.Success(SH.ViewModelAvatatPropertyExportTextSuccess)
            : InfoBarMessage.Warning(SH.ViewModelAvatatPropertyExportTextError);

        scopeContext.Messenger.Send(message);
    }

    [Command("ExportAllToTextCommand")]
    private async Task ExportAllToTextAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Export all as text to ClipBoard", "AvatarPropertyViewModel.Command"));

        if (Summary is not { Avatars: { } avatars })
        {
            return;
        }

        StringBuilder stringBuilder = new();

        foreach (AvatarView avatar in avatars)
        {
            stringBuilder.AppendLine(AvatarViewTextTemplating.GetTemplatedText(avatar));
        }

        InfoBarMessage message = await scopeContext.ClipboardProvider.SetTextAsync(stringBuilder.ToString()).ConfigureAwait(false)
            ? InfoBarMessage.Success(SH.ViewModelAvatatPropertyExportTextSuccess)
            : InfoBarMessage.Warning(SH.ViewModelAvatatPropertyExportTextError);

        scopeContext.Messenger.Send(message);
    }

    [Command("FilterCommand")]
    private void ApplyFilter()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Filter", "AvatarPropertyViewModel.Command"));

        if (Summary is not { Avatars: { } avatars })
        {
            return;
        }

        // 原神/绝区零共用同一个 AutoSuggestTokenBox；SearchData 按游戏切换，
        // 绝区零的“职业/属性”就是普通搜索 token，和角色名关键词一起生效。
        avatars.Filter = AvatarViewFilter.Compile(SearchData);

        OnPropertyChanged(nameof(FormattedTotalAvatarCount));

        if (avatars.CurrentItem is null)
        {
            avatars.MoveCurrentToFirst();
        }
    }
}