// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using System.Collections.Immutable;

namespace Ellen.Launcher.Service.Cultivation.Offline;

/// <summary>
/// 旧版自定义材料计划条目的兼容恢复：
/// 这些条目创建时没有保存材料选择，只能按条目里已保存的材料 ID，
/// 用与创建弹窗相同的分类规则反推当时的材料选择，避免用户必须删除重建。
/// </summary>
public static class CustomMaterialSelectionRecovery
{
    // 原质(112001)与无主的命星(104300)不是任何养成材料，需排除。
    private const uint ProtoMaterialId = 112001U;
    private const uint CrownMaterialId = 104319U;

    public static CustomAvatarMaterialSelection? TryRecoverAvatar(IEnumerable<uint> itemIds, CultivationMetadataContext context)
    {
        HashSet<uint> ids = [.. itemIds];
        if (ids.Count is 0)
        {
            return null;
        }

        // 晶石系列：7 种元素各 4 个品质，只要命中其中一个就能确定系列。
        uint gemBaseId = 0U;
        foreach (uint baseId in Lookups.ElementGemBaseIds.Values)
        {
            for (uint offset = 0; offset < 4; offset++)
            {
                if (ids.Contains(baseId + offset))
                {
                    gemBaseId = baseId;
                    break;
                }
            }
        }

        // 角色槽位反推 Boss / 周本，再把未被引用的角色培养素材补进 Boss 候选（与创建弹窗一致）。
        HashSet<uint> bossIds = [];
        HashSet<uint> weeklyBossIds = [];
        foreach (Model.Metadata.Avatar.Avatar avatar in context.IdAvatarMap.Values)
        {
            ImmutableArray<MaterialId> items = avatar.CultivationItems;
            if (items.Length > 1)
            {
                bossIds.Add((uint)items[1]);
            }

            if (items.Length > 5)
            {
                weeklyBossIds.Add((uint)items[5]);
            }
        }

        foreach (uint id in context.Materials
            .Where(static material => material.TypeDescription == SH.ModelMetadataMaterialCharacterLevelUpMaterial)
            .Select(static material => (uint)material.Id)
            .Except(bossIds)
            .Except(weeklyBossIds))
        {
            bossIds.Add(id);
        }

        uint bossMaterialId = 0U;
        uint weeklyBossMaterialId = 0U;
        uint specialtyId = 0U;
        foreach (uint id in ids)
        {
            if (id is CrownMaterialId or ProtoMaterialId)
            {
                continue;
            }

            if (bossIds.Contains(id))
            {
                bossMaterialId = id;
            }

            if (weeklyBossIds.Contains(id))
            {
                weeklyBossMaterialId = id;
            }

            if (context.IdMaterialMap.TryGetValue((MaterialId)id, out Material? material)
                && material.TypeDescription is { } description
                && description.Contains("区域特产"))
            {
                specialtyId = id;
            }
        }

        // 天赋书与怪物掉落：按连续 ID 归系列，命中任一 ID 即可补全整个系列。
        Dictionary<uint, ImmutableArray<uint>> talentSeriesMap = BuildSeriesMap(
            context.Materials
                .Where(static material => material.TypeDescription == SH.ModelMetadataMaterialCharacterTalentMaterial && material.Id != CrownMaterialId)
                .Select(static material => (uint)material.Id),
            3);
        Dictionary<uint, ImmutableArray<uint>> monsterSeriesMap = BuildSeriesMap(
            context.Materials
                .Where(static material => material.TypeDescription == SH.ModelMetadataMaterialCharacterAndWeaponEnhancementMaterial && material.Id > ProtoMaterialId)
                .Select(static material => (uint)material.Id),
            3);

        ImmutableArray<uint> talentBookIds = [];
        ImmutableArray<uint> monsterMaterialIds = [];
        foreach (uint id in ids)
        {
            if (talentBookIds.IsEmpty && talentSeriesMap.TryGetValue(id, out ImmutableArray<uint> talentSeries))
            {
                talentBookIds = talentSeries;
            }

            if (monsterMaterialIds.IsEmpty && monsterSeriesMap.TryGetValue(id, out ImmutableArray<uint> monsterSeries))
            {
                monsterMaterialIds = monsterSeries;
            }
        }

        CustomAvatarMaterialSelection selection = new()
        {
            GemBaseId = gemBaseId,
            BossMaterialId = bossMaterialId,
            SpecialtyId = specialtyId,
            TalentBookIds = talentBookIds,
            MonsterMaterialIds = monsterMaterialIds,
            WeeklyBossMaterialId = weeklyBossMaterialId,
        };

        return selection.IsConfigured ? selection : null;
    }

    public static CustomWeaponMaterialSelection? TryRecoverWeapon(IEnumerable<uint> itemIds, CultivationMetadataContext context)
    {
        HashSet<uint> ids = [.. itemIds];
        if (ids.Count is 0)
        {
            return null;
        }

        Dictionary<uint, ImmutableArray<uint>> ascensionSeriesMap = BuildSeriesMap(
            context.Materials
                .Where(static material => material.TypeDescription == SH.ModelMetadataMaterialWeaponAscensionMaterial)
                .Select(static material => (uint)material.Id),
            4);
        Dictionary<uint, ImmutableArray<uint>> monsterSeriesMap = BuildSeriesMap(
            context.Materials
                .Where(static material => material.TypeDescription == SH.ModelMetadataMaterialCharacterAndWeaponEnhancementMaterial && material.Id > ProtoMaterialId)
                .Select(static material => (uint)material.Id),
            3);

        ImmutableArray<uint> ascensionSeries = [];
        Dictionary<uint, ImmutableArray<uint>> monsterSeriesById = [];
        foreach (uint id in ids)
        {
            if (ascensionSeries.IsEmpty && ascensionSeriesMap.TryGetValue(id, out ImmutableArray<uint> ascension))
            {
                ascensionSeries = ascension;
            }

            if (monsterSeriesMap.TryGetValue(id, out ImmutableArray<uint> monster) && monster.Length > 0)
            {
                monsterSeriesById[monster[0]] = monster;
            }
        }

        if (ascensionSeries.IsEmpty && monsterSeriesById.Count is 0)
        {
            return null;
        }

        // 两个怪物系列按起始 ID 升序对应 A / B 槽。
        ImmutableArray<ImmutableArray<uint>> monsterSeries = [.. monsterSeriesById.OrderBy(static pair => pair.Key).Select(static pair => pair.Value)];

        // 武器品质决定突破材料数量；用武器本材料系列的最高品质 RankLevel 反推。
        QualityType quality = QualityType.QUALITY_ORANGE;
        if (ascensionSeries.Length > 0
            && context.IdMaterialMap.TryGetValue((MaterialId)ascensionSeries[^1], out Material? ascensionMaterial))
        {
            quality = ascensionMaterial.RankLevel;
        }

        CustomWeaponMaterialSelection selection = new()
        {
            Quality = quality,
            AscensionMaterialSeries =
            [
                ascensionSeries,
                monsterSeries.ElementAtOrDefault(0),
                monsterSeries.ElementAtOrDefault(1),
            ],
        };

        return selection.IsConfigured ? selection : null;
    }

    /// <summary>全量材料按「连续 N 个一组」归成系列，并让系列内每个 ID 都能查回完整系列。</summary>
    public static Dictionary<uint, ImmutableArray<uint>> BuildSeriesMap(IEnumerable<uint> ids, int seriesSize)
    {
        Dictionary<uint, ImmutableArray<uint>> map = [];
        ImmutableArray<uint>.Builder current = ImmutableArray.CreateBuilder<uint>(seriesSize);

        foreach (uint id in ids.Order())
        {
            if (current.Count > 0 && (id != current[^1] + 1 || current.Count >= seriesSize))
            {
                RegisterSeries(map, current.ToImmutable());
                current = ImmutableArray.CreateBuilder<uint>(seriesSize);
            }

            current.Add(id);
        }

        if (current.Count > 0)
        {
            RegisterSeries(map, current.ToImmutable());
        }

        return map;
    }

    private static void RegisterSeries(Dictionary<uint, ImmutableArray<uint>> map, ImmutableArray<uint> series)
    {
        foreach (uint id in series)
        {
            map[id] = series;
        }
    }
}
