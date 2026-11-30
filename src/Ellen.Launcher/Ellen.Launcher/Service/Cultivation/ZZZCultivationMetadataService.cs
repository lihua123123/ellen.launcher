// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Metadata.ZZZ;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.Service.Inventory;
using Ellen.Launcher.Service.Cultivation.Offline;
using Ellen.Launcher.Service.Metadata;
using Ellen.Launcher.Service.Notification;
using Ellen.Launcher.Service.User;
using Ellen.Launcher.Web.Hoyolab.Takumi.Binding;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.ZZZ;
using Ellen.Launcher.Web.Response;
using System.Collections.Immutable;
using System.Globalization;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;
using EntityUser = Ellen.Launcher.Model.Entity.User;

namespace Ellen.Launcher.Service.Cultivation;

[Service(ServiceLifetime.Singleton, typeof(IZZZCultivationMetadataService))]
public sealed partial class ZZZCultivationMetadataService : IZZZCultivationMetadataService
{
    // 绝区零丁尼（稀有度 B），不参与材料系列分组。
    private const uint ZzzDennyId = 10U;

    private const uint ZzzWeaponMaxLevel = 60U;

    // 3合1/1分3 固定丁尼消耗：1级 ↔ 2级 为 100，2级 ↔ 3级 为 300。
    private const uint ZzzSynthesisCostLow = 100U;
    private const uint ZzzSynthesisCostHigh = 300U;

    private readonly IServiceScopeFactory serviceScopeFactory;
    private readonly IInventoryRepository inventoryRepository;
    private readonly IUserService userService;
    private readonly IMessenger messenger;
    private readonly ILogger<ZZZCultivationMetadataService> logger;
    private readonly ITaskContext taskContext;
    private readonly IZZZAvatarCacheService zzzAvatarCacheService;
    private readonly IZZZCultivationMaterialCacheService materialCacheService;

    private readonly AsyncLock avatarListLock = new();
    private readonly AsyncLock harvestedMaterialsLock = new();

    private ImmutableArray<ZZZCalculateAvatarBasic>? avatarListCache;
    private readonly Dictionary<uint, Material> harvestedMaterials = [];
    private readonly Dictionary<uint, ZZZAvatarInfo> avatarInfoMap = [];

    /// <summary>skill_type（0 普攻 / 1 特殊 / 2 闪避 / 3 连携 / 5 核心 / 6 支援）→ 技能图标 URL，受 <see cref="harvestedMaterialsLock"/> 保护。</summary>
    private readonly Dictionary<uint, string> skillIcons = [];

    /// <summary>音擎展示信息（id → 名称/图标/稀有度，来自游戏记录 avatar detail 的 weapon 对象），受 <see cref="harvestedMaterialsLock"/> 保护。</summary>
    private readonly Dictionary<uint, ZZZWeaponInfo> weapons = [];

    /// <summary>本地缓存是否已种入内存字典（只加载一次，与内存数据互补）。</summary>
    private bool materialCacheLoaded;

    /// <summary>wiki 技能图标数组下标 → game record skill_type（普攻/闪避/支援/特殊/连携/核心），见 ZZZAvatarViewFactory.BuildSkills。</summary>
    private static readonly uint[] WikiSkillTypeOrder = [0U, 2U, 6U, 1U, 3U, 5U];

    [GeneratedConstructor]
    public partial ZZZCultivationMetadataService(IServiceProvider serviceProvider);

    public async ValueTask<ImmutableArray<ZZZCalculateAvatarBasic>> GetAvatarListAsync(CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        ImmutableArray<ZZZCalculateAvatarBasic> list = default;
        using (await avatarListLock.LockAsync().ConfigureAwait(false))
        {
            if (avatarListCache is { } cached && !cached.IsDefaultOrEmpty)
            {
                return cached;
            }

            // 先从本地缓存种入材料/代理人/技能图标（材料是全局数据，重启后无需重新收割）。
            // 必须在联网前做：登录态缺失或网络失败时，上下文也能从缓存恢复。
            using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
            {
                await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);
            }

            if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
            {
                return default;
            }

            if (await GetFirstZZZGameRoleAsync(userAndUid.User, token).ConfigureAwait(false) is not { } role)
            {
                return default;
            }

            using (IServiceScope scope = serviceScopeFactory.CreateScope())
            {
                ZZZCalculateClient calculateClient = scope.ServiceProvider.GetRequiredService<ZZZCalculateClient>();

                list = await calculateClient
                    .GetAvatarBasicListAsync(userAndUid.User, role.GameUid, role.Region, token)
                    .ConfigureAwait(false);

                if (list.IsDefaultOrEmpty)
                {
                    return default;
                }

                // 条目卡头像与「我的角色」页同源：游戏记录的 role_square_url（横幅图 group_icon_path 仅作回落）。
                Dictionary<uint, string> squareUrlById = await FetchAgentSquareUrlByIdAsync(scope, userAndUid.User, role, token).ConfigureAwait(false);

                foreach (ref readonly ZZZCalculateAvatarBasic basic in list.AsSpan())
                {
                    avatarInfoMap[basic.Avatar.Id] = new ZZZAvatarInfo
                    {
                        Id = basic.Avatar.Id,
                        Name = basic.Avatar.NameMi18n,
                        FullName = basic.Avatar.FullNameMi18n,
                        Icon = squareUrlById.TryGetValue(basic.Avatar.Id, out string? squareUrl) && !string.IsNullOrEmpty(squareUrl)
                            ? squareUrl
                            : basic.Avatar.GroupIconPath,
                        Rarity = basic.Avatar.Rarity,
                    };
                }

                using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
                {
                    SaveMaterialCache();
                }
            }

            avatarListCache = list;
        }

        // 技能图标兜底：本地没有任何来源时，从米游社 wiki 拉一次代理人技能图标并写缓存（锁外做网络请求）。
        await TryLoadSkillIconsFromWikiAsync(token).ConfigureAwait(false);

        return list;
    }

    public async ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcAvatarAsync(uint avatarId, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return default;
        }

        if (await GetFirstZZZGameRoleAsync(userAndUid.User, token).ConfigureAwait(false) is not { } role)
        {
            return default;
        }

        using (IServiceScope scope = serviceScopeFactory.CreateScope())
        {
            ZZZCalculateClient calculateClient = scope.ServiceProvider.GetRequiredService<ZZZCalculateClient>();

            Response<ZZZAvatarCalcConsumption> resp = await calculateClient
                .AvatarCalcAsync(userAndUid.User, role.GameUid, role.Region, avatarId, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ZZZAvatarCalcConsumption? consumption))
            {
                return default;
            }

            Dictionary<uint, ZZZCalculateConsumeItem> merged = [];
            bool harvested = false;
            using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
            {
                await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);

                foreach (ref readonly ZZZCalculateConsumeItem item in consumption.AvatarConsume.AsSpan())
                {
                    MergeConsumeItem(merged, item);
                }

                foreach (ref readonly ZZZCalculateConsumeItem item in consumption.WeaponConsume.AsSpan())
                {
                    MergeConsumeItem(merged, item);
                }

                foreach (ref readonly ZZZCalculateConsumeItem item in consumption.SkillConsume.AsSpan())
                {
                    MergeConsumeItem(merged, item);
                }

                foreach (ZZZCalculateConsumeItem item in merged.Values)
                {
                    harvested |= HarvestMaterial(item);
                }

                if (harvested)
                {
                    SaveMaterialCache();
                }
            }

            ImmutableArray<CalculateItem>.Builder items = ImmutableArray.CreateBuilder<CalculateItem>(merged.Count);
            foreach (ZZZCalculateConsumeItem item in merged.Values)
            {
                items.Add(new CalculateItem
                {
                    Id = item.Id,
                    Name = item.Name,
                    Icon = Uri.TryCreate(item.Icon, UriKind.Absolute, out Uri? icon) ? icon : default!,
                    Num = item.Cnt,
                    Level = RarityToQuality(item.Rarity),
                });
            }

            return (true, items.ToImmutable());
        }
    }

    public async ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcCustomAvatarPlanAsync(ZZZCustomMaterialPlanResult.AvatarPlan plan, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        // 技能顺序（skill_type）：0 普攻 / 1 特殊 / 2 闪避 / 3 连携 / 5 核心 / 6 支援。
        ZZZAvatarCalcPlan calcPlan = new()
        {
            AvatarCurrentLevel = plan.AvatarLevelFrom,
            AvatarLevel = plan.AvatarLevelTo,
            Skills =
            [
                (0U, plan.Skills.AttackTo, plan.Skills.AttackFrom),
                (1U, plan.Skills.SpecialTo, plan.Skills.SpecialFrom),
                (2U, plan.Skills.DodgeTo, plan.Skills.DodgeFrom),
                (3U, plan.Skills.ChainTo, plan.Skills.ChainFrom),
                (5U, plan.Skills.CoreTo, plan.Skills.CoreFrom),
                (6U, plan.Skills.SupportTo, plan.Skills.SupportFrom),
            ],
        };

        (bool succeed, Dictionary<uint, ZZZCalculateConsumeItem> merged, ImmutableDictionary<MaterialId, Material> idMaterialMap) =
            await CalcCustomConsumeAsync(calcPlan, weaponOnly: false, token).ConfigureAwait(false);

        if (!succeed)
        {
            return default;
        }

        if (merged.Count is 0)
        {
            return (true, []);
        }

        return (true, ZZZCustomPlanCalculator.CalculateAvatarConsumption(idMaterialMap, merged.Values, plan));
    }

    public async ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcCustomWeaponPlanAsync(ZZZCustomMaterialPlanResult.WeaponPlan plan, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        // 参考音擎：任一音擎的组件消耗量只与等级段有关；无缓存音擎时用 14155（placeholder）兜底。
        uint referenceWeaponId;
        using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
        {
            await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);
            referenceWeaponId = weapons.Keys.FirstOrDefault();
        }

        if (referenceWeaponId is 0U)
        {
            referenceWeaponId = 14155U;
        }

        // avatar 消耗置零（current=target=1、技能全 1），只取 weapon_consume。
        ZZZAvatarCalcPlan calcPlan = new()
        {
            AvatarCurrentLevel = 1,
            AvatarLevel = 1,
            Skills =
            [
                (0U, 1U, 1U),
                (1U, 1U, 1U),
                (2U, 1U, 1U),
                (3U, 1U, 1U),
                (5U, 1U, 1U),
                (6U, 1U, 1U),
            ],
            Weapon = new ZZZAvatarCalcWeaponPlan
            {
                WeaponId = referenceWeaponId,
                Level = plan.WeaponLevelTo,
                InitLevel = plan.WeaponLevelFrom,
                Promotes = 0U,
            },
        };

        (bool succeed, Dictionary<uint, ZZZCalculateConsumeItem> merged, ImmutableDictionary<MaterialId, Material> idMaterialMap) =
            await CalcCustomConsumeAsync(calcPlan, weaponOnly: true, token).ConfigureAwait(false);

        if (!succeed)
        {
            return default;
        }

        if (merged.Count is 0)
        {
            return (true, []);
        }

        return (true, ZZZCustomPlanCalculator.CalculateWeaponConsumption(idMaterialMap, merged.Values, plan));
    }

    /// <summary>
    /// 自定义计划的云端消耗核心：用参考代理人执行 <paramref name="calcPlan"/>，合并（音擎侧只取
    /// weapon_consume，其余取 avatar_consume + skill_consume）并收割元数据，返回合并消耗与材料字典。
    /// </summary>
    private async ValueTask<(bool Succeed, Dictionary<uint, ZZZCalculateConsumeItem> Merged, ImmutableDictionary<MaterialId, Material> IdMaterialMap)> CalcCustomConsumeAsync(ZZZAvatarCalcPlan calcPlan, bool weaponOnly, CancellationToken token = default)
    {
        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return default;
        }

        if (await GetFirstZZZGameRoleAsync(userAndUid.User, token).ConfigureAwait(false) is not { } role)
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
            return default;
        }

        ImmutableArray<ZZZCalculateAvatarBasic> avatarList = await GetAvatarListAsync(token).ConfigureAwait(false);
        if (avatarList.IsDefaultOrEmpty)
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
            return default;
        }

        using (IServiceScope scope = serviceScopeFactory.CreateScope())
        {
            ZZZCalculateClient calculateClient = scope.ServiceProvider.GetRequiredService<ZZZCalculateClient>();

            // 消耗量只与等级段有关、与代理人无关：用列表里的参考代理人执行计划。
            Response<ZZZAvatarCalcConsumption> resp = await calculateClient
                .AvatarCalcAsync(userAndUid.User, role.GameUid, role.Region, avatarList[0].Avatar.Id, calcPlan, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ZZZAvatarCalcConsumption? consumption))
            {
                return default;
            }

            Dictionary<uint, ZZZCalculateConsumeItem> merged = [];
            bool harvested = false;
            ImmutableDictionary<MaterialId, Material> idMaterialMap;
            using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
            {
                await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);

                if (weaponOnly)
                {
                    foreach (ref readonly ZZZCalculateConsumeItem item in consumption.WeaponConsume.AsSpan())
                    {
                        MergeConsumeItem(merged, item);
                    }
                }
                else
                {
                    foreach (ref readonly ZZZCalculateConsumeItem item in consumption.AvatarConsume.AsSpan())
                    {
                        MergeConsumeItem(merged, item);
                    }

                    foreach (ref readonly ZZZCalculateConsumeItem item in consumption.SkillConsume.AsSpan())
                    {
                        MergeConsumeItem(merged, item);
                    }
                }

                foreach (ZZZCalculateConsumeItem item in merged.Values)
                {
                    harvested |= HarvestMaterial(item);
                }

                if (harvested)
                {
                    SaveMaterialCache();
                }

                idMaterialMap = ImmutableDictionary.CreateRange(harvestedMaterials.Select(pair => KeyValuePair.Create((MaterialId)pair.Key, pair.Value)));
            }

            // merged 为空（等级无变化等）也按成功返回，由调用方按空消耗处理。
            return (true, merged, idMaterialMap);
        }
    }

    public async ValueTask HarvestMaterialsAsync(ZZZAvatarCalcConsumption consumption, ZZZWeapon? weapon = null, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        bool harvested = false;
        using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
        {
            await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);

            foreach (ref readonly ZZZCalculateConsumeItem item in consumption.AvatarConsume.AsSpan())
            {
                harvested |= HarvestMaterial(item);
            }

            foreach (ref readonly ZZZCalculateConsumeItem item in consumption.WeaponConsume.AsSpan())
            {
                harvested |= HarvestMaterial(item);
            }

            foreach (ref readonly ZZZCalculateConsumeItem item in consumption.SkillConsume.AsSpan())
            {
                harvested |= HarvestMaterial(item);
            }

            if (weapon is not null)
            {
                harvested |= HarvestWeapon(weapon);
            }

            if (harvested)
            {
                SaveMaterialCache();
            }
        }
    }

    public async ValueTask<ZZZCultivationMetadataContext> GetContextAsync(CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        // 养成页可能不经过选择弹窗直接打开：头像表为空时先拉一次基础列表。
        // 必须在锁外调用（AsyncLock 不可重入），其内部自带缓存与失败回落，重复调用是安全的。
        if (avatarInfoMap.Count is 0)
        {
            await GetAvatarListAsync(token).ConfigureAwait(false);
        }

        using (await avatarListLock.LockAsync().ConfigureAwait(false))
        using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
        {
            // 兜底：调用方未经过 GetAvatarListAsync（或其提前返回）时，也要从本地缓存恢复元数据。
            await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);

            return new ZZZCultivationMetadataContext
            {
                Materials = [.. harvestedMaterials.Values],
                IdMaterialMap = ImmutableDictionary.CreateRange(harvestedMaterials.Select(pair => KeyValuePair.Create((MaterialId)pair.Key, pair.Value))),
                ResultMaterialIdCombineMap = BuildResultMaterialIdCombineMap(),
                ZZZAvatarMap = avatarInfoMap.ToImmutableDictionary(),
                ZZZWeaponMap = weapons.ToImmutableDictionary(),
                SkillTypeIconMap = skillIcons.ToImmutableDictionary(),
            };
        }
    }

    public async ValueTask SyncInventoryAsync(CultivateProject project, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
        {
            messenger.Send(InfoBarMessage.Warning(SH.MustSelectUserAndUid));
            return;
        }

        if (await GetFirstZZZGameRoleAsync(userAndUid.User, token).ConfigureAwait(false) is not { } role)
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
            return;
        }

        ImmutableArray<ZZZCalculateAvatarBasic> avatarList = await GetAvatarListAsync(token).ConfigureAwait(false);
        if (avatarList.IsDefaultOrEmpty)
        {
            messenger.Send(InfoBarMessage.Warning(SH.ViewModelCultivationZZZNoGameRoleWarning));
            return;
        }

        Dictionary<uint, uint> owned = [];
        bool harvested = false;
        using (IServiceScope scope = serviceScopeFactory.CreateScope())
        {
            ZZZCalculateClient calculateClient = scope.ServiceProvider.GetRequiredService<ZZZCalculateClient>();

            // 循环体内含 await，不能用 ReadOnlySpan 遍历。
            foreach (ZZZCalculateAvatarBasic basic in avatarList)
            {
                Response<ZZZAvatarCalcConsumption> resp = await calculateClient
                    .AvatarCalcAsync(userAndUid.User, role.GameUid, role.Region, basic.Avatar.Id, token)
                    .ConfigureAwait(false);

                if (ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ZZZAvatarCalcConsumption? consumption))
                {
                    using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
                    {
                        await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);

                        foreach (ref readonly ZZZCalculateConsumeItem item in consumption.AvatarConsume.AsSpan())
                        {
                            harvested |= HarvestMaterial(item);
                        }

                        foreach (ref readonly ZZZCalculateConsumeItem item in consumption.WeaponConsume.AsSpan())
                        {
                            harvested |= HarvestMaterial(item);
                        }

                        foreach (ref readonly ZZZCalculateConsumeItem item in consumption.SkillConsume.AsSpan())
                        {
                            harvested |= HarvestMaterial(item);
                        }
                    }

                    if (consumption.UserOwnsMaterials is { } owns)
                    {
                        foreach ((string id, uint count) in owns)
                        {
                            if (uint.TryParse(id, CultureInfo.InvariantCulture, out uint itemId))
                            {
                                owned[itemId] = Math.Max(owned.GetValueOrDefault(itemId), count);
                            }
                        }
                    }
                }

                await Task.Delay(200, token).ConfigureAwait(false);
            }

            // 音擎库存快照：avatar_calc 不带 weapon_info 时服务端不下发音擎材料（音擎能源模块等）的背包快照
            // （实测对照：同角色同计划仅差 weapon_info，带时 user_owns 多出音擎能源模块 301003）。
            // 追加「去重已装备音擎 × 真实升级计划」calc：等值计划实测不下发组件库存（user_owns 仅 300003/301003），
            // 只有升级计划（init_level=1 → level=60）的 user_owns 才含该音擎专精的组件持有量（101022/101032 等）。
            await SnapshotWeaponInventoryAsync(userAndUid.User, role, scope, avatarList, owned, token).ConfigureAwait(false);
        }

        // 收割有新增时把内存字典落盘（整轮同步只写一次，避免逐角色覆盖）。
        if (harvested)
        {
            using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
            {
                SaveMaterialCache();
            }
        }

        if (owned.Count == 0)
        {
            // 服务端没有回任何背包数据时保留原库存，绝不整表清空。
            logger.LogWarning("ZZZ calculator inventory: no owned materials returned, inventory kept unchanged");
            return;
        }

        inventoryRepository.ReplaceInventoryItemRangeByProjectId(
            project.InnerId,
            owned.Select(pair => InventoryItem.From(project.InnerId, pair.Key, pair.Value)));

        // Only aggregate counts: no account identifiers, credentials or response bodies.
        logger.LogInformation("ZZZ calculator inventory: {Count} entries written", owned.Count);
    }

    private async ValueTask<ZZZUserGameRole?> GetFirstZZZGameRoleAsync(EntityUser user, CancellationToken token)
    {
        using (IServiceScope scope = serviceScopeFactory.CreateScope())
        {
            BindingClient bindingClient = scope.ServiceProvider.GetRequiredService<BindingClient>();

            Response<ListWrapper<ZZZUserGameRole>> resp = await bindingClient
                .GetZZZUserGameRolesAsync(user, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ListWrapper<ZZZUserGameRole>? list))
            {
                return default;
            }

            return list.List.FirstOrDefault();
        }
    }

    /// <summary>音擎库存快照的去重上限（防风控）：超出只取前 N 个并告警。</summary>
    private const int ZzzWeaponSnapshotLimit = 30;

    /// <summary>详情缓存缺失时允许补拉代理人详情的上限；超过则只用已有缓存并告警。</summary>
    private const int ZzzWeaponDetailFetchLimit = 10;

    /// <summary>
    /// 追加「去重已装备音擎 × 真实升级计划」avatar_calc，把服务端背包快照中的音擎材料并入 <paramref name="owned"/>。
    /// <para>
    /// 数据源：代理人列表接口不带 weapon 对象，从「我的角色」详情缓存（DetailsJson）离线解析已装备音擎；
    /// 缓存缺失的代理人补拉详情（最多 <see cref="ZzzWeaponDetailFetchLimit"/> 次，超出只用缓存并告警）。
    /// 按（专精, 稀有度）去重——同组音擎的消耗材料系列相同，最多 7 专精 × 3 稀有度 ≈ 21 次；
    /// 升级计划（init_level=1 → level=60）覆盖该音擎全部组件档位，user_owns 回持有的材料（0 值项不下发），
    /// 取最大值并回背包快照，单条失败跳过继续。
    /// </para>
    /// </summary>
    private async ValueTask SnapshotWeaponInventoryAsync(EntityUser user, ZZZUserGameRole role, IServiceScope scope, ImmutableArray<ZZZCalculateAvatarBasic> avatarList, Dictionary<uint, uint> owned, CancellationToken token)
    {
        if (avatarList.IsDefaultOrEmpty)
        {
            return;
        }

        List<ZZZWeapon> weapons = await CollectDistinctEquippedWeaponsAsync(user, role, avatarList, token).ConfigureAwait(false);
        if (weapons.Count is 0)
        {
            logger.LogWarning("ZZZ calculator inventory: no equipped w-engine found, weapon material snapshot skipped");
            return;
        }

        if (weapons.Count > ZzzWeaponSnapshotLimit)
        {
            logger.LogWarning("ZZZ calculator inventory: {Count} distinct w-engines exceed snapshot limit {Limit}, truncated", weapons.Count, ZzzWeaponSnapshotLimit);
            weapons = weapons.Take(ZzzWeaponSnapshotLimit).ToList();
        }

        ZZZCalculateClient calculateClient = scope.ServiceProvider.GetRequiredService<ZZZCalculateClient>();

        bool harvested = false;
        foreach (ZZZWeapon weapon in weapons)
        {
            // 升级计划 1→60：覆盖该音擎（专精/稀有度）全部档位的组件与 XP 材料；weapon_consume 同时用于收割元数据。
            ZZZAvatarCalcPlan plan = new()
            {
                AvatarCurrentLevel = 1,
                AvatarLevel = 1,
                Skills =
                [
                    (0U, 1U, 1U),
                    (1U, 1U, 1U),
                    (2U, 1U, 1U),
                    (3U, 1U, 1U),
                    (5U, 1U, 1U),
                    (6U, 1U, 1U),
                ],
                Weapon = new ZZZAvatarCalcWeaponPlan
                {
                    WeaponId = (uint)weapon.Id,
                    Level = ZzzWeaponMaxLevel,
                    InitLevel = 1U,
                    Promotes = 0U,
                },
            };

            await Task.Delay(200, token).ConfigureAwait(false);

            Response<ZZZAvatarCalcConsumption> resp = await calculateClient
                .AvatarCalcAsync(user, role.GameUid, role.Region, (uint)avatarList[0].Avatar.Id, plan, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ZZZAvatarCalcConsumption? consumption))
            {
                logger.LogWarning("ZZZ calculator inventory: weapon material snapshot calc failed for weapon {WeaponId}, its materials may be missing", weapon.Id);
                continue;
            }

            // 收割本次消耗涉及的材料元数据（各专精×档位组件/XP 材料的 name/icon/rarity），
            // 与 HarvestMaterialsAsync 相同的锁用法；否则背包页按「元数据 ∩ 库存」渲染时缺元数据的组件不显示。
            using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
            {
                await EnsureMaterialCacheLoadedAsync().ConfigureAwait(false);

                foreach (ref readonly ZZZCalculateConsumeItem item in consumption.AvatarConsume.AsSpan())
                {
                    harvested |= HarvestMaterial(item);
                }

                foreach (ref readonly ZZZCalculateConsumeItem item in consumption.WeaponConsume.AsSpan())
                {
                    harvested |= HarvestMaterial(item);
                }

                foreach (ref readonly ZZZCalculateConsumeItem item in consumption.SkillConsume.AsSpan())
                {
                    harvested |= HarvestMaterial(item);
                }
            }

            if (consumption.UserOwnsMaterials is { } owns)
            {
                foreach ((string id, uint count) in owns)
                {
                    if (uint.TryParse(id, CultureInfo.InvariantCulture, out uint itemId))
                    {
                        owned[itemId] = Math.Max(owned.GetValueOrDefault(itemId), count);
                    }
                }
            }
        }

        // 整轮快照只落盘一次（有新增元数据时）。
        if (harvested)
        {
            using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
            {
                SaveMaterialCache();
            }
        }
    }

    /// <summary>
    /// 收集去重后的已装备音擎（按专精 + 稀有度分组各取一把）。
    /// 列表接口无 weapon 对象：优先离线解析「我的角色」详情缓存；缓存未覆盖的代理人补拉详情（最多 <see cref="ZzzWeaponDetailFetchLimit"/> 次）。
    /// </summary>
    private async ValueTask<List<ZZZWeapon>> CollectDistinctEquippedWeaponsAsync(EntityUser user, ZZZUserGameRole role, ImmutableArray<ZZZCalculateAvatarBasic> avatarList, CancellationToken token)
    {
        Dictionary<int, string> detailsById = [];
        if (zzzAvatarCacheService.Load(role.GameUid, role.Region) is { } cache)
        {
            detailsById = cache.DetailsJson;
        }

        List<ZZZWeapon> weapons = [];
        HashSet<string> seenGroups = new(StringComparer.Ordinal);
        HashSet<int> parsedAvatarIds = [];

        void CollectFromDetail(ZZZFullAgent fullAgent, int avatarId)
        {
            parsedAvatarIds.Add(avatarId);

            // 等级 0（未练过）的音擎无升级消耗价值，跳过；其专精若由其它已练音擎覆盖则不受影响。
            if (fullAgent.Weapon is not { Id: > 0, Level: > 0 } weapon)
            {
                return;
            }

            // 按（专精, 稀有度）去重：同组音擎消耗同一材料系列，一次升级计划即可覆盖。
            string group = $"{weapon.Profession}_{weapon.Rarity}";
            if (!seenGroups.Add(group))
            {
                return;
            }

            weapons.Add(weapon);
        }

        foreach ((int avatarId, string detailJson) in detailsById)
        {
            try
            {
                if (JsonSerializer.Deserialize<ZZZAvatarListWrapper<ZZZFullAgent>>(detailJson)?.List.FirstOrDefault() is { } fullAgent)
                {
                    CollectFromDetail(fullAgent, avatarId);
                }
            }
            catch (Exception exception)
            {
                // 单条详情解析失败继续找下一个缓存条目。
                logger.LogDebug(exception, "Failed to parse cached ZZZ agent detail for weapon snapshot");
            }
        }

        // 缓存未覆盖的代理人：数量少（≤上限）时补拉详情补全音擎集合；过多则只用缓存防风控。
        List<uint> uncachedAvatarIds = [.. avatarList.Select(static basic => basic.Avatar.Id).Where(id => !parsedAvatarIds.Contains((int)id))];
        if (uncachedAvatarIds.Count is 0)
        {
            return weapons;
        }

        if (uncachedAvatarIds.Count > ZzzWeaponDetailFetchLimit)
        {
            logger.LogWarning(
                "ZZZ calculator inventory: {Count} agents missing detail cache, exceeding fetch limit {Limit}; weapon snapshot uses cached agents only",
                uncachedAvatarIds.Count,
                ZzzWeaponDetailFetchLimit);
            return weapons;
        }

        foreach (uint avatarId in uncachedAvatarIds)
        {
            Response<JsonElement> detailResponse = await FetchAgentDetailAsync(user, role, (int)avatarId, token).ConfigureAwait(false);
            if (detailResponse.ReturnCode is 0 && detailResponse.Data.ValueKind is JsonValueKind.Object)
            {
                try
                {
                    if (detailResponse.Data.Deserialize<ZZZAvatarListWrapper<ZZZFullAgent>>()?.List.FirstOrDefault() is { } fullAgent)
                    {
                        CollectFromDetail(fullAgent, (int)avatarId);
                    }
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "Failed to parse ZZZ agent detail for weapon snapshot");
                }
            }
        }

        return weapons;
    }

    private async ValueTask<Response<JsonElement>> FetchAgentDetailAsync(EntityUser user, ZZZUserGameRole role, int avatarId, CancellationToken token)
    {
        using (IServiceScope scope = serviceScopeFactory.CreateScope())
        {
            ZZZGameRecordClient gameRecordClient = scope.ServiceProvider.GetRequiredService<ZZZGameRecordClient>();

            await Task.Delay(200, token).ConfigureAwait(false);

            return await gameRecordClient
                .GetZZZAgentInfoAsync(user, role.GameUid, role.Region, avatarId, token)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    /// 从游戏记录拉取代理人正方形头像（role_square_url），构建 id → url 映射。
    /// 失败（网络/返回码/人机验证）不阻塞养成页：返回空映射，调用方回落 basic_list 的横幅图。
    /// </summary>
    private async ValueTask<Dictionary<uint, string>> FetchAgentSquareUrlByIdAsync(IServiceScope scope, EntityUser user, ZZZUserGameRole role, CancellationToken token)
    {
        Dictionary<uint, string> squareUrlById = [];
        try
        {
            ZZZGameRecordClient gameRecordClient = scope.ServiceProvider.GetRequiredService<ZZZGameRecordClient>();

            Response<ZZZAvatarListWrapper<ZZZAvatarBasic>> resp = await gameRecordClient
                .GetZZZAgentsAsync(user, role.GameUid, role.Region, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(resp, scope.ServiceProvider, out ZZZAvatarListWrapper<ZZZAvatarBasic>? wrapper))
            {
                logger.LogWarning("ZZZ game record agent list unavailable, avatar icons fall back to banner images");
                return squareUrlById;
            }

            foreach (ZZZAvatarBasic agent in wrapper.List)
            {
                if (agent.Id > 0 && !string.IsNullOrEmpty(agent.RoleSquareUrl))
                {
                    squareUrlById[(uint)agent.Id] = agent.RoleSquareUrl;
                }
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "ZZZ game record agent list error, avatar icons fall back to banner images");
        }

        return squareUrlById;
    }

    /// <summary>
    /// 构建绝区零材料的「3 合 1」合成配方表（键 = 结果材料 id）。
    /// <para>
    /// 系列分组：材料 id 按 <c>id / 100</c> 同组（如 100111/100121/100131 引燃芯片），
    /// 组内按 id 升序为 1/2/3 级；仅对组内相邻档位（id 差 10）建配方，
    /// 丁尼(10)与其余不成系列的材料跳过。1级→2级 丁尼固定消耗 100，2级→3级 为 300。
    /// </para>
    /// <para>
    /// 这里只登记「低→高」配方：「1 分 3」由合成规划器对 ZzzStandard 类别配方按缺口方向
    /// 逆向推导（1 个高档拆 3 个低档，费用与正向相同，与游戏规则一致）。
    /// 若同时登记双向配方，同一中间档位会同时成为两个配方的结果（重复键），
    /// 且 CultivationService 递归展开原料时会形成引用环。
    /// </para>
    /// </summary>
    private ImmutableDictionary<MaterialId, Combine> BuildResultMaterialIdCombineMap()
    {
        Dictionary<uint, List<Material>> seriesById = [];
        foreach (Material material in harvestedMaterials.Values)
        {
            if (material.Id.Value is ZzzDennyId)
            {
                continue;
            }

            // 家族 = 同属性的全部档位。真实 id 结构：末位是属性（0-7），十位是档位（差 10），
            // 如引燃芯片 100111/100121/100131、先行者认证章 100211/100221/100231、
            // 强攻组件 101010/101020/101030（末位=专精，十位=档位，与芯片同构）。
            // 用 Id/100 分组会把 7 种属性混进同一组，排序后相邻差恒不为 10，一条配方都凑不出来。
            // 仅芯片（1001xx）、认证章（1002xx）与组件（1010xx）是真实档位家族；
            // BOSS 专属掉落（1100xx/1105xx）末位相同纯属巧合（如腥风之握 110001 与赝造离核 110011），
            // 绝不可互转。
            uint group = material.Id.Value / 100;
            if (group is not (1001U or 1002U or 1010U))
            {
                continue;
            }

            uint family = group * 10 + material.Id.Value % 10;
            seriesById.TryAdd(family, []);
            seriesById[family].Add(material);
        }

        Dictionary<MaterialId, Combine> combines = [];
        foreach (List<Material> series in seriesById.Values)
        {
            if (series.Count < 2)
            {
                continue;
            }

            series.Sort(static (x, y) => x.Id.Value.CompareTo(y.Id.Value));
            for (int i = 0; i < series.Count - 1; i++)
            {
                Material low = series[i];
                Material high = series[i + 1];
                if (high.Id.Value - low.Id.Value is not 10)
                {
                    // 中间档缺失，不构成相邻档位对。
                    continue;
                }

                combines[high.Id] = new Combine
                {
                    Id = (CombineId)high.Id.Value,
                    Type = 0U,
                    SubType = 0U,
                    RecipeType = RecipeType.RECIPE_TYPE_COMBINE,
                    Cost = i is 0 ? ZzzSynthesisCostLow : ZzzSynthesisCostHigh,
                    Result = new IdCount { Id = high.Id, Count = 1 },
                    Materials = [new IdCount { Id = low.Id, Count = 3 }],
                };
            }
        }

        return combines.ToImmutableDictionary();
    }

    private static void MergeConsumeItem(Dictionary<uint, ZZZCalculateConsumeItem> merged, ZZZCalculateConsumeItem item)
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

    private bool HarvestMaterial(ZZZCalculateConsumeItem item)
    {
        if (harvestedMaterials.ContainsKey(item.Id))
        {
            return false;
        }

        harvestedMaterials[item.Id] = new Material
        {
            Id = (MaterialId)item.Id,
            Name = item.Name,
            Icon = item.Icon,
            RankLevel = RarityToQuality(item.Rarity),
            ItemType = ItemType.ITEM_MATERIAL,
            TypeDescription = SH.ModelMetadataMaterialCharacterAndWeaponEnhancementMaterial,
        };

        return true;
    }

    /// <summary>收割音擎展示信息；已有名称时跳过，首次为空（离线缓存兜底）时允许后续联网补齐。</summary>
    private bool HarvestWeapon(ZZZWeapon weapon)
    {
        if (weapon.Id <= 0)
        {
            return false;
        }

        uint id = (uint)weapon.Id;
        if (weapons.TryGetValue(id, out ZZZWeaponInfo? existed) && !string.IsNullOrEmpty(existed.Name))
        {
            return false;
        }

        weapons[id] = new ZZZWeaponInfo
        {
            Id = id,
            Name = weapon.Name,
            Icon = weapon.Icon,
            Rarity = !string.IsNullOrEmpty(weapon.Rarity) ? weapon.Rarity : StarToRarity(weapon.Star),
        };

        return true;
    }

    /// <summary>游戏记录音擎 rarity 缺失时按星级折算（S=5 / A=4 / 其余 B）。</summary>
    private static string StarToRarity(int star)
    {
        return star switch
        {
            >= 5 => "S",
            4 => "A",
            _ => "B",
        };
    }

    /// <summary>
    /// 首次调用时从本地缓存种入 <see cref="harvestedMaterials"/> / <see cref="avatarInfoMap"/> / <see cref="skillIcons"/>
    /// （内存已有数据优先于缓存）。调用方必须已持有 <see cref="harvestedMaterialsLock"/>。
    /// </summary>
    private async ValueTask EnsureMaterialCacheLoadedAsync()
    {
        if (materialCacheLoaded)
        {
            return;
        }

        materialCacheLoaded = true;

        ZZZCultivationMaterialCache? cache = materialCacheService.Load();
        if (cache is not null)
        {
            foreach ((uint id, ZzzMaterialCacheEntry entry) in cache.Materials)
            {
                if (!harvestedMaterials.ContainsKey(id))
                {
                    harvestedMaterials[id] = entry.ToMaterial();
                }
            }

            foreach ((uint id, ZzzAvatarCacheEntry entry) in cache.Avatars)
            {
                if (!avatarInfoMap.ContainsKey(id))
                {
                    avatarInfoMap[id] = entry.ToAvatarInfo();
                }
            }

            foreach ((uint id, ZzzWeaponCacheEntry entry) in cache.Weapons)
            {
                if (!weapons.ContainsKey(id))
                {
                    weapons[id] = entry.ToWeaponInfo();
                }
            }

            foreach ((uint skillType, string icon) in cache.SkillIcons)
            {
                skillIcons.TryAdd(skillType, icon);
            }
        }

        // 技能图标兜底：「我的角色」按 uid/region 存过 wiki 技能图标时直接读本地文件（无网络）。
        if (skillIcons.Count is 0)
        {
            await TryLoadSkillIconsFromAvatarCacheAsync().ConfigureAwait(false);
        }
    }

    /// <summary>调用方必须已持有 <see cref="harvestedMaterialsLock"/>；加载失败或 <see cref="materialCacheLoaded"/> 为 false 时不写，防止空快照覆盖缓存。</summary>
    private void SaveMaterialCache()
    {
        if (!materialCacheLoaded)
        {
            return;
        }

        ZZZCultivationMaterialCache cache = new()
        {
            Materials = harvestedMaterials.ToDictionary(static pair => pair.Key, static pair => ZzzMaterialCacheEntry.FromMaterial(pair.Value)),
            Avatars = avatarInfoMap.ToDictionary(static pair => pair.Key, static pair => ZzzAvatarCacheEntry.FromAvatarInfo(pair.Value)),
            Weapons = weapons.ToDictionary(static pair => pair.Key, static pair => ZzzWeaponCacheEntry.FromWeaponInfo(pair.Value)),
            SkillIcons = new Dictionary<uint, string>(skillIcons),
        };

        materialCacheService.Save(cache);
    }

    /// <summary>
    /// 从「我的角色」本地缓存读取 wiki 技能图标，构建全局 skill_type → 图标映射。
    /// 仅本地文件操作；角色缓存不存在时保持为空（条目卡维持占位圆，等 wiki 兜底或下次同步）。
    /// </summary>
    private async ValueTask TryLoadSkillIconsFromAvatarCacheAsync()
    {
        try
        {
            if (await userService.GetCurrentUserAndUidAsync().ConfigureAwait(false) is not { } userAndUid)
            {
                return;
            }

            if (zzzAvatarCacheService.LoadRoles(userAndUid.User.InnerId) is not { } roles)
            {
                return;
            }

            ZZZUserGameRole? role = roles.Roles.FirstOrDefault(r => string.Equals(r.GameUid, roles.SelectedGameUid, StringComparison.Ordinal))
                ?? roles.Roles.FirstOrDefault();
            if (role is null || zzzAvatarCacheService.Load(role.GameUid, role.Region) is not { } cache)
            {
                return;
            }

            // WikiAssets[代理人].SkillIcons 的下标即技能顺序（普攻/闪避/支援/特殊/连携/核心），
            // 对应 game record 的 skill_type 0/2/6/1/3/5，见 ZZZAvatarViewFactory.BuildSkills。
            // 逐个代理人取首个非空的六件套，丁尼等无关项天然不在数组里。
            foreach (ZZZAvatarBasic agent in cache.Agents)
            {
                if (cache.WikiAssets.TryGetValue(agent.Name, out ZZZWikiAssetCache? assets) && assets.SkillIcons.Length > 0)
                {
                    MapWikiSkillIcons(assets.SkillIcons);
                    if (skillIcons.Count >= 6)
                    {
                        break;
                    }
                }
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed to load ZZZ skill icons from avatar cache");
        }
    }

    /// <summary>把 wiki 技能图标数组按下标映射到 skill_type（0/2/6/1/3/5），缺项留空。</summary>
    private void MapWikiSkillIcons(ReadOnlySpan<string> icons)
    {
        ReadOnlySpan<uint> skillTypes = WikiSkillTypeOrder;
        for (int i = 0; i < icons.Length && i < skillTypes.Length; i++)
        {
            if (!string.IsNullOrEmpty(icons[i]))
            {
                skillIcons.TryAdd(skillTypes[i], icons[i]);
            }
        }
    }

    /// <summary>
    /// 技能图标最后兜底：本地（养成缓存/角色缓存）都没有时，用 <see cref="IZZZCinemaImageService"/>
    /// （米游社 wiki 静态接口，无 UI 依赖）按代理人名拉一次并写缓存，之后重启无需再联网。
    /// </summary>
    private async ValueTask TryLoadSkillIconsFromWikiAsync(CancellationToken token)
    {
        bool missing;
        using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
        {
            missing = skillIcons.Count is 0;
        }

        if (!missing)
        {
            return;
        }

        try
        {
            using (IServiceScope scope = serviceScopeFactory.CreateScope())
            {
                IZZZCinemaImageService cinemaImageService = scope.ServiceProvider.GetRequiredService<IZZZCinemaImageService>();

                // 只试前两个代理人：wiki 接口对未收录名字会返回空数组并按名字缓存失败结果。
                foreach (ZZZAvatarInfo avatar in avatarInfoMap.Values.Take(2))
                {
                    ZZZAgentWikiAssets assets = await cinemaImageService.GetAgentAssetsAsync(avatar.FullName, token).ConfigureAwait(false);
                    if (assets.SkillIcons.IsEmpty)
                    {
                        continue;
                    }

                    using (await harvestedMaterialsLock.LockAsync().ConfigureAwait(false))
                    {
                        string[] icons = [.. assets.SkillIcons.Select(static uri => uri.ToString())];
                        for (int i = 0; i < icons.Length && i < WikiSkillTypeOrder.Length; i++)
                        {
                            skillIcons.TryAdd(WikiSkillTypeOrder[i], icons[i]);
                        }

                        SaveMaterialCache();
                    }

                    return;
                }
            }
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Failed to fetch ZZZ wiki skill icons");
        }
    }

    private static QualityType RarityToQuality(string rarity)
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
