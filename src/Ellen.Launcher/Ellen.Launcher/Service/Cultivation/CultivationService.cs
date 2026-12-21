// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.Database;
using Ellen.Launcher.Model.Calculable;
using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Model.Entity.Primitive;
using Ellen.Launcher.Model.Entity.Primitive.Converter;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.Service.Cultivation.Consumption;
using Ellen.Launcher.Service.Inventory;
using Ellen.Launcher.Service.Metadata.ContextAbstraction;
using Ellen.Launcher.ViewModel.Cultivation;
using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;
using ModelItem = Ellen.Launcher.Model.Item;

namespace Ellen.Launcher.Service.Cultivation;

[Service(ServiceLifetime.Singleton, typeof(ICultivationService))]
public sealed partial class CultivationService : ICultivationService
{
    private readonly ConcurrentDictionary<Guid, ObservableCollection<CultivateEntryView>> entryCollectionCache = [];
    private readonly AsyncLock entryCollectionLock = new();
    private readonly AsyncLock projectsLock = new();

    private readonly ICultivationResinStatisticsService cultivationResinStatisticsService;
    private readonly ICultivationRepository cultivationRepository;
    private readonly IInventoryRepository inventoryRepository;
    private readonly IMessenger messenger;
    private readonly IServiceProvider serviceProvider;
    private readonly ITaskContext taskContext;

    [GeneratedConstructor]
    public partial CultivationService(IServiceProvider serviceProvider);

    private readonly Dictionary<GachaGameType, IAdvancedDbCollectionView<CultivateProject>> projectsByGame = [];

    /// <summary>原神语境的调用方（日历 / 自动化 / 维基）走无参版本。</summary>
    public ValueTask<IAdvancedDbCollectionView<CultivateProject>> GetProjectCollectionAsync()
    {
        return GetProjectCollectionAsync(GachaGameType.Genshin);
    }

    public async ValueTask<IAdvancedDbCollectionView<CultivateProject>> GetProjectCollectionAsync(GachaGameType game)
    {
        using (await projectsLock.LockAsync().ConfigureAwait(false))
        {
            if (!projectsByGame.TryGetValue(game, out IAdvancedDbCollectionView<CultivateProject>? projects))
            {
                projects = cultivationRepository.GetCultivateProjectCollection(game).ToAdvancedDbCollectionView(serviceProvider);
                projectsByGame[game] = projects;
            }

            return projects;
        }
    }

    public async ValueTask<ObservableCollection<CultivateEntryView>> GetCultivateEntryCollectionAsync(CultivateProject cultivateProject, ICultivationMetadataContext context)
    {
        using (await entryCollectionLock.LockAsync().ConfigureAwait(false))
        {
            if (entryCollectionCache.TryGetValue(cultivateProject.InnerId, out ObservableCollection<CultivateEntryView>? collection))
            {
                return collection;
            }

            await taskContext.SwitchToBackgroundAsync();
            return SynchronizedGetCultivateEntryCollection(cultivateProject, context);
        }

        ObservableCollection<CultivateEntryView> SynchronizedGetCultivateEntryCollection(CultivateProject cultivateProject, ICultivationMetadataContext context)
        {
            bool allMaterialsOpenToday = IsAllMaterialsOpenToday(context, cultivateProject.ServerTimeZoneOffset);

            ImmutableArray<CultivateEntry> entries = cultivationRepository.GetCultivateEntryImmutableArrayIncludingLevelInformationByProjectId(cultivateProject.InnerId);

            // 与统计集合同理：一次 JOIN 取回全部物品，避免每个条目各开一个作用域 + DbContext。
            Dictionary<Guid, List<CultivateItem>> itemsByEntry = [];
            foreach (CultivateItem cultivateItem in cultivationRepository.GetCultivateItemImmutableArrayByProjectId(cultivateProject.InnerId))
            {
                if (!itemsByEntry.TryGetValue(cultivateItem.EntryId, out List<CultivateItem>? bucket))
                {
                    bucket = [];
                    itemsByEntry[cultivateItem.EntryId] = bucket;
                }

                bucket.Add(cultivateItem);
            }

            List<CultivateEntryView> resultEntries = new(entries.Length);

            // 绝区零条目卡技能图标：来自「我的角色」wiki 资产的同款 skill_type → 图标映射。
            ImmutableDictionary<uint, string> zzzSkillIcons = context is IZZZCultivationMetadataContext zzzContext
                ? zzzContext.SkillTypeIconMap
                : ImmutableDictionary<uint, string>.Empty;

            foreach (ref readonly CultivateEntry entry in entries.AsSpan())
            {
                List<CultivateItem> items = itemsByEntry.TryGetValue(entry.InnerId, out List<CultivateItem>? entryItemList) ? entryItemList : [];
                ImmutableArray<CultivateItemView>.Builder entryItems = ImmutableArray.CreateBuilder<CultivateItemView>(items.Count);

                foreach (CultivateItem cultivateItem in items)
                {
                    entryItems.Add(CultivateItemView.Create(cultivateItem, ResolveMaterial(cultivateItem.ItemId), cultivateProject.ServerTimeZoneOffset, allMaterialsOpenToday));
                }

                ModelItem item = entry.Type switch
                {
                    CultivateType.AvatarAndSkill => context.GetAvatarItem(entry.Id),
                    CultivateType.Weapon => context.GetWeaponItem(entry.Id),

                    // 自定义材料计划没有对应的角色/武器元数据，用分类名（或用户自定义名）+ 分类图标构造展示项
                    CultivateType.CustomAvatarMaterial or CultivateType.CustomWeaponMaterial => new ModelItem
                    {
                        Id = entry.Id,
                        Name = CustomEntryName(entry,
                            entry.Type is CultivateType.CustomAvatarMaterial
                                ? SH.ModelEntityPrimitiveCultivateTypeCustomAvatarMaterial
                                : SH.ModelEntityPrimitiveCultivateTypeCustomWeaponMaterial),
                        Icon = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                        Badge = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                        Quality = QualityType.QUALITY_PURPLE,
                    },

                    // 绝区零自定义材料计划：同样没有对应的代理人/音擎元数据，用分类名（或用户自定义名）+ 分类图标构造展示项
                    CultivateType.CustomZZZAvatarMaterial or CultivateType.CustomZZZWeaponMaterial => new ModelItem
                    {
                        Id = entry.Id,
                        Name = CustomEntryName(entry,
                            entry.Type is CultivateType.CustomZZZAvatarMaterial
                                ? SH.ViewModelCultivationZZZCustomAvatarEntryName
                                : SH.ViewModelCultivationZZZCustomWeaponEntryName),
                        Icon = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                        Badge = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                        Quality = QualityType.QUALITY_PURPLE,
                    },

                    // 绝区零代理人：展示信息来自云端 basic_list；context 类型不符（理论上不会发生）时回退到分类名 + 分类图标
                    CultivateType.ZZZAvatar => context is IZZZCultivationMetadataContext zzzAvatarContext && zzzAvatarContext.GetZZZAvatar(entry.Id) is { } zzzAvatar
                        ? new ModelItem
                        {
                            Id = entry.Id,
                            Name = zzzAvatar.FullName,
                            Icon = Uri.TryCreate(zzzAvatar.Icon, UriKind.Absolute, out Uri? zzzIcon) ? zzzIcon : CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Badge = Uri.TryCreate(zzzAvatar.Icon, UriKind.Absolute, out Uri? zzzBadge) ? zzzBadge : CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Quality = ZZZRarityToQuality(zzzAvatar.Rarity),
                        }
                        : new ModelItem
                        {
                            Id = entry.Id,
                            Name = SH.ModelEntityPrimitiveCultivateTypeZZZAvatar,
                            Icon = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Badge = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Quality = QualityType.QUALITY_PURPLE,
                        },

                    // 绝区零音擎：展示信息来自游戏记录 avatar detail 的 weapon 对象（收割后落盘缓存）。
                    CultivateType.ZZZWeapon => context is IZZZCultivationMetadataContext zzzWeaponContext && zzzWeaponContext.GetZzzWeapon(entry.Id) is { } zzzWeapon
                        ? new ModelItem
                        {
                            Id = entry.Id,
                            Name = zzzWeapon.Name,
                            Icon = Uri.TryCreate(zzzWeapon.Icon, UriKind.Absolute, out Uri? zzzWeaponIcon) ? zzzWeaponIcon : CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Badge = Uri.TryCreate(zzzWeapon.Icon, UriKind.Absolute, out Uri? zzzWeaponBadge) ? zzzWeaponBadge : CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Quality = ZZZRarityToQuality(zzzWeapon.Rarity),
                        }
                        : new ModelItem
                        {
                            Id = entry.Id,
                            Name = SH.ModelEntityPrimitiveCultivateTypeZZZWeapon,
                            Icon = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Badge = CultivateTypeIconConverter.CultivateTypeToIconUri(entry.Type),
                            Quality = QualityType.QUALITY_PURPLE,
                        },

                    // TODO: support furniture calc
                    _ => default!,
                };

                CalculableAvatar? calculableAvatar = null;
                CalculableWeapon? calculableWeapon = null;

                switch (entry.Type)
                {
                    case CultivateType.AvatarAndSkill:
                        calculableAvatar = CalculableAvatar.From(context.IdAvatarMap[(AvatarId)entry.Id]);
                        break;
                    case CultivateType.Weapon:
                        calculableWeapon = CalculableWeapon.From(context.IdWeaponMap[(WeaponId)entry.Id]);
                        break;
                }

                resultEntries.Add(CultivateEntryView.Create(entry, item, entryItems.ToImmutable(), calculableAvatar, calculableWeapon, zzzSkillIcons));
            }

            ObservableCollection<CultivateEntryView> result = resultEntries.SortByDescending(e => e.IsToday).ToObservableCollection();
            entryCollectionCache.TryAdd(cultivateProject.InnerId, result);
            return result;

            Material ResolveMaterial(uint itemId) => context switch
            {
                IZZZCultivationMetadataContext => context.IdMaterialMap.TryGetValue((MaterialId)itemId, out Material? material) ? material : Material.Default,
                _ => context.GetMaterial(itemId),
            };

            static string CustomEntryName(CultivateEntry entry, string fallback)
            {
                return string.IsNullOrWhiteSpace(entry.CustomName) ? fallback : entry.CustomName!;
            }
        }
    }

    public async ValueTask<StatisticsCultivateItemCollection> GetStatisticsCultivateItemCollectionAsync(CultivateProject cultivateProject, ICultivationMetadataContext context, CancellationToken token)
    {
        await taskContext.SwitchToBackgroundAsync();
        return SynchronizedGetStatisticsCultivateItemCollection(cultivateProject, context);

        StatisticsCultivateItemCollection SynchronizedGetStatisticsCultivateItemCollection(CultivateProject cultivateProject, ICultivationMetadataContext context)
        {
            bool allMaterialsOpenToday = IsAllMaterialsOpenToday(context, cultivateProject.ServerTimeZoneOffset);

            Dictionary</* ItemId */ uint, StatisticsCultivateItem> resultItems = [];
            Guid projectId = cultivateProject.InnerId;

            /* 一次 JOIN 取回本项目全部养成物品再按 EntryId 分桶。
               原先对每个条目单独查库，条目上百个就是上百次 CreateScope + DbContext，
               而统计集合在每次勾选完成状态、每次改库存后都会重建，这一项是页面卡顿的主要来源。 */
            Dictionary<Guid, List<CultivateItem>> itemsByEntry = [];
            foreach (CultivateItem item in cultivationRepository.GetCultivateItemImmutableArrayByProjectId(projectId))
            {
                if (!itemsByEntry.TryGetValue(item.EntryId, out List<CultivateItem>? items))
                {
                    items = [];
                    itemsByEntry[item.EntryId] = items;
                }

                items.Add(item);
            }

            foreach (CultivateEntry entry in cultivationRepository.GetCultivateEntryImmutableArrayByProjectId(projectId))
            {
                if (!itemsByEntry.TryGetValue(entry.InnerId, out List<CultivateItem>? items))
                {
                    continue;
                }

                foreach (CultivateItem item in items)
                {
                    ref StatisticsCultivateItem? existedItem = ref CollectionsMarshal.GetValueRefOrAddDefault(resultItems, item.ItemId, out _);
                    if (existedItem is null || existedItem.ExcludedFromPresentation)
                    {
                        existedItem = StatisticsCultivateItem.Create(ResolveMaterial(item.ItemId), item, cultivateProject.ServerTimeZoneOffset, allMaterialsOpenToday);
                    }
                    else
                    {
                        existedItem.Count += item.Count;
                    }

                    RecursiveAddMaterialIngredientsByMaterialId(cultivateProject, context, resultItems, item.ItemId, allMaterialsOpenToday);
                }
            }

            foreach (ref readonly InventoryItem inventoryItem in inventoryRepository.GetInventoryItemImmutableArrayByProjectId(projectId).AsSpan())
            {
                ref StatisticsCultivateItem existedItem = ref CollectionsMarshal.GetValueRefOrNullRef(resultItems, inventoryItem.ItemId);
                if (!Unsafe.IsNullRef(in existedItem))
                {
                    existedItem.Current = inventoryItem.Count;
                    continue;
                }

                // 背包有、材料清单没有的材料（如合成原料富余）也要进统计集合：
                // 自动合成规划器以集合为原料池，缺了它们，3合1/1分3 都无从谈起。
                // ExcludedFromPresentation 保证不改变清单展示，只作为合成库存参与计算。
                Material inventoryOnlyMaterial = ResolveMaterial(inventoryItem.ItemId);
                if (inventoryOnlyMaterial is null || ReferenceEquals(inventoryOnlyMaterial, Material.Default))
                {
                    continue;
                }

                StatisticsCultivateItem inventoryOnlyItem = StatisticsCultivateItem.Create(inventoryOnlyMaterial, cultivateProject.ServerTimeZoneOffset, allMaterialsOpenToday);
                inventoryOnlyItem.Current = inventoryItem.Count;
                inventoryOnlyItem.ExcludedFromPresentation = true;
                resultItems.Add(inventoryItem.ItemId, inventoryOnlyItem);
            }

            return new(resultItems);

            Material ResolveMaterial(uint itemId) => context switch
            {
                IZZZCultivationMetadataContext => context.IdMaterialMap.TryGetValue((MaterialId)itemId, out Material? material) ? material : Material.Default,
                _ => context.GetMaterial(itemId),
            };
        }
    }

    public ValueTask<ResinStatistics> GetResinStatisticsAsync(StatisticsCultivateItemCollection statisticsCultivateItems, CancellationToken token)
    {
        return cultivationResinStatisticsService.GetResinStatisticsAsync(statisticsCultivateItems, token);
    }

    public async ValueTask RemoveCultivateEntryAsync(Guid entryId)
    {
        await taskContext.SwitchToBackgroundAsync();
        cultivationRepository.RemoveCultivateEntryById(entryId);
    }

    /// <summary>就地更新条目等级信息（绝区零翻面编辑只存数值路径），并按项目失效条目集合缓存。</summary>
    public async ValueTask SaveEntryLevelInformationAsync(CultivateEntryLevelInformation levelInformation)
    {
        await taskContext.SwitchToBackgroundAsync();
        cultivationRepository.UpdateLevelInformation(levelInformation);
        entryCollectionCache.TryRemove(cultivationRepository.GetCultivateProjectIdByEntryId(levelInformation.EntryId), out _);
    }

    /// <summary>就地更新自定义条目的展示名称（null/空白 = 恢复默认分类名），并按项目失效条目集合缓存。</summary>
    public async ValueTask SaveCultivateEntryCustomNameAsync(Guid entryId, string? customName)
    {
        await taskContext.SwitchToBackgroundAsync();
        cultivationRepository.UpdateCultivateEntryCustomName(entryId, customName);
        entryCollectionCache.TryRemove(cultivationRepository.GetCultivateProjectIdByEntryId(entryId), out _);
    }

    /// <summary>回写绝区零自定义材料计划所选材料族（编辑复算时补齐旧数据），并按项目失效条目集合缓存。</summary>
    public async ValueTask SaveEntryZzzMaterialFamiliesAsync(
        Guid entryId,
        uint attributeMaterialId,
        uint professionMaterialId,
        uint bossMaterialId,
        uint weeklyBossMaterialId,
        uint componentMaterialId)
    {
        await taskContext.SwitchToBackgroundAsync();
        cultivationRepository.UpdateCultivateEntryZzzMaterialFamilies(
            entryId,
            attributeMaterialId,
            professionMaterialId,
            bossMaterialId,
            weeklyBossMaterialId,
            componentMaterialId);
        entryCollectionCache.TryRemove(cultivationRepository.GetCultivateProjectIdByEntryId(entryId), out _);
    }

    /// <summary>
    /// 按条目整体替换养成材料（等级/技能变更后云端复算），同 ItemId 的勾选完成状态保留，
    /// 并按项目失效条目集合缓存、广播条目变更让统计/背包页重建。
    /// </summary>
    public async ValueTask ReplaceEntryItemsAsync(Guid entryId, ImmutableArray<CalculateItem> items, bool broadcast = true)
    {
        await taskContext.SwitchToBackgroundAsync();

        // 保留同材料的勾选状态，新增材料默认未完成。
        HashSet<uint> finishedItemIds = [.. cultivationRepository
            .GetCultivateItemImmutableArrayByEntryId(entryId)
            .Where(static item => item.IsFinished)
            .Select(static item => item.ItemId)];

        Guid projectId = cultivationRepository.GetCultivateProjectIdByEntryId(entryId);

        cultivationRepository.RemoveCultivateItemRangeByEntryId(entryId);

        IEnumerable<CultivateItem> toAdd = items.Select(item =>
        {
            CultivateItem cultivateItem = CultivateItem.From(entryId, item);
            cultivateItem.IsFinished = finishedItemIds.Contains(item.Id);
            return cultivateItem;
        });

        cultivationRepository.AddCultivateItemRange(toAdd);
        entryCollectionCache.TryRemove(projectId, out _);
        if (broadcast)
        {
            messenger.Send(new CultivationEntriesChangedMessage(projectId));
        }
    }

    public void SaveCultivateItem(CultivateItemView item)
    {
        cultivationRepository.UpdateCultivateItem(item.Entity);
    }

    public async ValueTask<ConsumptionSaveResultKind> SaveConsumptionAsync(InputConsumption inputConsumption)
    {
        // No selected project.
        // 维基/角色属性页的 AvatarAndSkill/Weapon 输入永远落原神项目；ZZZAvatar/ZZZWeapon 及 ZZZ 自定义计划输入永远落绝区零项目。
        IAdvancedDbCollectionView<CultivateProject> projects = await GetProjectCollectionAsync(
                inputConsumption.Type is CultivateType.ZZZAvatar or CultivateType.ZZZWeapon
                    or CultivateType.CustomZZZAvatarMaterial or CultivateType.CustomZZZWeaponMaterial
                    ? GachaGameType.ZZZ
                    : GachaGameType.Genshin)
            .ConfigureAwait(false);
        if (!await EnsureCurrentProjectAsync(projects).ConfigureAwait(false))
        {
            return ConsumptionSaveResultKind.NoProject;
        }

        ArgumentNullException.ThrowIfNull(projects.CurrentItem);

        await taskContext.SwitchToBackgroundAsync();

        // PreserveExisting or CreateNewEntry, but no item
        if (inputConsumption is { Strategy: not ConsumptionSaveStrategyKind.OverwriteExisting, Items: [] })
        {
            return ConsumptionSaveResultKind.NoItem;
        }

        // PreserveExisting or OverwriteExisting
        if (inputConsumption.Strategy is not ConsumptionSaveStrategyKind.CreateNewEntry)
        {
            // Check for existing entries
            ImmutableArray<CultivateEntry> entries = cultivationRepository.GetCultivateEntryImmutableArrayByProjectIdAndItemId(projects.CurrentItem.InnerId, inputConsumption.ItemId);

            if (entries.Length > 0)
            {
                if (inputConsumption.Strategy is ConsumptionSaveStrategyKind.PreserveExisting)
                {
                    return ConsumptionSaveResultKind.Skipped;
                }

                if (inputConsumption.Strategy is ConsumptionSaveStrategyKind.OverwriteExisting)
                {
                    foreach (CultivateEntry entry in entries)
                    {
                        cultivationRepository.RemoveLevelInformationByEntryId(entry.InnerId);
                        cultivationRepository.RemoveCultivateItemRangeByEntryId(entry.InnerId);
                        cultivationRepository.RemoveCultivateEntryById(entry.InnerId);
                    }

                    if (inputConsumption.Items is [])
                    {
                        return ConsumptionSaveResultKind.Removed;
                    }
                }
            }
            else
            {
                if (inputConsumption.Items is [])
                {
                    return ConsumptionSaveResultKind.NoItem;
                }
            }
        }

        {
            CultivateEntry entry = CultivateEntry.From(projects.CurrentItem.InnerId, inputConsumption.Type, inputConsumption.ItemId);

            // 绝区零自定义材料计划：保存创建时选定的材料族，后续编辑等级/技能时按原族复算。
            entry.ZzzAttributeMaterialId = inputConsumption.ZzzAttributeMaterialId;
            entry.ZzzProfessionMaterialId = inputConsumption.ZzzProfessionMaterialId;
            entry.ZzzBossMaterialId = inputConsumption.ZzzBossMaterialId;
            entry.ZzzWeeklyBossMaterialId = inputConsumption.ZzzWeeklyBossMaterialId;
            entry.ZzzComponentMaterialId = inputConsumption.ZzzComponentMaterialId;
            entry.CustomSelectionJson = inputConsumption.CustomSelectionJson;

            cultivationRepository.AddCultivateEntry(entry);

            CultivateEntryLevelInformation entryLevelInformation = CultivateEntryLevelInformation.From(entry.InnerId, inputConsumption.Type, inputConsumption.LevelInformation);
            cultivationRepository.AddLevelInformation(entryLevelInformation);

            IEnumerable<CultivateItem> toAdd = inputConsumption.Items.Select(item => CultivateItem.From(entry.InnerId, item));
            cultivationRepository.AddCultivateItemRange(toAdd);

            // The consumption save operation is always performed outside cultivation page
            // and without touching the cache. So we have to invalidate the cache manually.
            entryCollectionCache.TryRemove(projects.CurrentItem.InnerId, out _);

            // 养成页 ViewModel 是缓存页（返回时跳过 Load），不会重查数据库；
            // 广播条目集合变化，让它主动重建条目集合，否则「我的角色」/维基新增条目后页面不刷新。
            messenger.Send(new CultivationEntriesChangedMessage(projects.CurrentItem.InnerId));
        }

        return ConsumptionSaveResultKind.Added;
    }

    public async ValueTask<ProjectAddResultKind> TryAddProjectAsync(CultivateProject project)
    {
        if (string.IsNullOrWhiteSpace(project.Name))
        {
            return ProjectAddResultKind.InvalidName;
        }

        IAdvancedDbCollectionView<CultivateProject> projects = await GetProjectCollectionAsync(project.Game).ConfigureAwait(false);

        if (projects.Source.Any(a => a.Name == project.Name))
        {
            return ProjectAddResultKind.AlreadyExists;
        }

        await taskContext.SwitchToMainThreadAsync();
        projects.Add(project);
        projects.MoveCurrentTo(project);

        return ProjectAddResultKind.Added;
    }

    public async ValueTask RemoveProjectAsync(CultivateProject project)
    {
        IAdvancedDbCollectionView<CultivateProject> projects = await GetProjectCollectionAsync(project.Game).ConfigureAwait(false);

        // Keep this on main thread.
        await taskContext.SwitchToMainThreadAsync();
        projects.Remove(project);

        await taskContext.SwitchToBackgroundAsync();
        entryCollectionCache.TryRemove(project.InnerId, out _);
        cultivationRepository.RemoveCultivateProjectById(project.InnerId);
    }

    public async ValueTask<bool> EnsureCurrentProjectAsync(IAdvancedDbCollectionView<CultivateProject> projects)
    {
        if (projects.CurrentItem is null)
        {
            try
            {
                await taskContext.SwitchToMainThreadAsync();
                projects.MoveCurrentTo(projects.Source.SelectedOrFirstOrDefault());
            }
            catch (InvalidOperationException)
            {
                // Sequence contains more than one matching element
            }

            if (projects.CurrentItem is null)
            {
                return false;
            }
        }

        return true;
    }

    private static void RecursiveAddMaterialIngredientsByMaterialId(CultivateProject cultivateProject, ICultivationMetadataContext context, Dictionary<uint, StatisticsCultivateItem> resultItems, MaterialId materialId, bool allMaterialsOpenToday)
    {
        if (materialId == 104003U)
        {
            foreach (ref readonly MaterialId xpBookId in (ReadOnlySpan<MaterialId>)[104001U, 104002U])
            {
                ref StatisticsCultivateItem? bookItem = ref CollectionsMarshal.GetValueRefOrAddDefault(resultItems, xpBookId, out _);
                bookItem ??= StatisticsCultivateItem.Create(context.GetMaterial(xpBookId), cultivateProject.ServerTimeZoneOffset, allMaterialsOpenToday);
            }

            return;
        }

        if (context.ResultMaterialIdCombineMap.TryGetValue(materialId, out Combine? combine) && combine.RecipeType is RecipeType.RECIPE_TYPE_COMBINE)
        {
            foreach (ref readonly IdCount ingredient in combine.Materials.AsSpan())
            {
                ref StatisticsCultivateItem? ingredientItem = ref CollectionsMarshal.GetValueRefOrAddDefault(resultItems, ingredient.Id, out _);
                ingredientItem ??= StatisticsCultivateItem.Create(context.GetMaterial(ingredient.Id), cultivateProject.ServerTimeZoneOffset, allMaterialsOpenToday);
                RecursiveAddMaterialIngredientsByMaterialId(cultivateProject, context, resultItems, ingredient.Id, allMaterialsOpenToday);
            }
        }
    }

    private static bool IsAllMaterialsOpenToday(ICultivationMetadataContext context, in TimeSpan serverTimeZoneOffset)
    {
        DateOnly today = DateOnly.FromDateTime(DateTimeOffset.Now.ToOffset(serverTimeZoneOffset).DateTime);
        return context.GachaEvents.IsDateInAllMaterialsOpenWindow(today, serverTimeZoneOffset);
    }

    // 绝区零代理人稀有度映射：仅用于 UI 展示，与服务端 HarvestMaterial 的映射各自独立，避免新增公共类型。
    private static QualityType ZZZRarityToQuality(string rarity)
    {
        return rarity switch
        {
            "S" => QualityType.QUALITY_ORANGE,
            "A" => QualityType.QUALITY_PURPLE,
            "B" => QualityType.QUALITY_BLUE,
            "C" => QualityType.QUALITY_GREEN,
            _ => QualityType.QUALITY_PURPLE,
        };
    }
}