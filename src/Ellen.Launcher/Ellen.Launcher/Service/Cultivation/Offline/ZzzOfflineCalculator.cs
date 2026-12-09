// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using System.Collections.Immutable;
using System.Runtime.InteropServices;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;

namespace Ellen.Launcher.Service.Cultivation.Offline;

/// <summary>
/// 绝区零离线养成计算器：等级/技能等级决定数量（<see cref="ZzzLookups"/> 静态表），
/// 材料种类由条目所选的属性芯片 / 职业认证章 / 音擎组件 / 高维数据 / 周本材料族决定。
/// </summary>
public static class ZzzOfflineCalculator
{
    /// <summary>自定义/真实代理人计划：五个普通技能 + 核心技 + 代理人等级/晋阶。</summary>
    public static ImmutableArray<CalculateItem> CalculateAvatarConsumption(
        ImmutableDictionary<MaterialId, Material> idMaterialMap,
        ZZZCustomMaterialPlanResult.AvatarPlan plan)
    {
        Dictionary<uint, uint> counts = [];

        // 代理人等级：仅消耗资深调查员记录（升级本身不消耗丁尼）。
        uint exp = ZzzLookups.SumAgentExp(plan.AvatarLevelFrom, plan.AvatarLevelTo);
        Add(counts, ZzzLookups.RecordId, CeilDiv(exp, ZzzLookups.ExpPerMaterial));

        // 代理人晋阶：认证章 + 丁尼。
        foreach (ZzzAscension ascension in ZzzLookups.AgentAscensions)
        {
            if (plan.AvatarLevelFrom <= ascension.Level && ascension.Level < plan.AvatarLevelTo)
            {
                Add(counts, ResolveTier(plan.ProfessionMaterialId, ascension.Tier, idMaterialMap), ascension.Count);
                Add(counts, ZzzLookups.DennyId, ascension.Denny);
            }
        }

        // 五个普通技能（普攻/闪避/支援技/特殊技/连携技）：芯片 + 丁尼（11→12 另耗仓鼠笼）。
        ZzzSkillLevelValues skills = plan.Skills;
        CalculateSkill(counts, plan.AttributeMaterialId, skills.AttackFrom, skills.AttackTo, idMaterialMap);
        CalculateSkill(counts, plan.AttributeMaterialId, skills.DodgeFrom, skills.DodgeTo, idMaterialMap);
        CalculateSkill(counts, plan.AttributeMaterialId, skills.SupportFrom, skills.SupportTo, idMaterialMap);
        CalculateSkill(counts, plan.AttributeMaterialId, skills.SpecialFrom, skills.SpecialTo, idMaterialMap);
        CalculateSkill(counts, plan.AttributeMaterialId, skills.ChainFrom, skills.ChainTo, idMaterialMap);

        // 核心技：高维数据 + 周本材料 + 丁尼。
        for (uint level = Math.Max(skills.CoreFrom, 1U); level < Math.Min(skills.CoreTo, 7U); level++)
        {
            ZzzCoreUpgrade upgrade = ZzzLookups.CoreUpgrades[(int)(level - 1)];
            Add(counts, plan.BossMaterialId, upgrade.BossCount);
            Add(counts, plan.WeeklyBossMaterialId, upgrade.WeeklyCount);
            Add(counts, ZzzLookups.DennyId, upgrade.Denny);
        }

        return ToItems(counts, idMaterialMap);
    }

    /// <summary>自定义/真实音擎计划：等级经验 + 改造组件 + 丁尼。</summary>
    public static ImmutableArray<CalculateItem> CalculateWeaponConsumption(
        ImmutableDictionary<MaterialId, Material> idMaterialMap,
        ZZZCustomMaterialPlanResult.WeaponPlan plan)
    {
        Dictionary<uint, uint> counts = [];

        // 音擎等级：仅消耗能源模块。
        uint exp = ZzzLookups.SumWeaponExp(plan.Rank, plan.WeaponLevelFrom, plan.WeaponLevelTo);
        Add(counts, ZzzLookups.EnergyModuleId, CeilDiv(exp, ZzzLookups.ExpPerMaterial));

        // 音擎改造：组件 + 丁尼。
        foreach (ZzzAscension ascension in ZzzLookups.GetWeaponAscensions(plan.Rank))
        {
            if (plan.WeaponLevelFrom <= ascension.Level && ascension.Level < plan.WeaponLevelTo)
            {
                Add(counts, ResolveTier(plan.ProfessionMaterialId, ascension.Tier, idMaterialMap), ascension.Count);
                Add(counts, ZzzLookups.DennyId, ascension.Denny);
            }
        }

        return ToItems(counts, idMaterialMap);
    }

    private static void CalculateSkill(
        Dictionary<uint, uint> counts,
        uint chipFamilyId,
        uint levelFrom,
        uint levelTo,
        ImmutableDictionary<MaterialId, Material> idMaterialMap)
    {
        for (uint level = Math.Max(levelFrom, 1U); level < Math.Min(levelTo, 12U); level++)
        {
            ZzzSkillUpgrade upgrade = ZzzLookups.SkillUpgrades[(int)(level - 1)];
            Add(counts, ResolveTier(chipFamilyId, upgrade.Tier, idMaterialMap), upgrade.Count);
            Add(counts, ZzzLookups.DennyId, upgrade.Denny);

            if (upgrade.Hamster)
            {
                Add(counts, ZzzLookups.HamsterCageId, 1U);
            }
        }
    }

    /// <summary>
    /// 在所选材料族内按档位取 id：族 = 同 (id/100, id%10)，按 id 升序即品阶低 → 高；
    /// 目标族档位不足时取最高阶。选中的 id 为 0（未选族）时返回 0，由上层跳过。
    /// </summary>
    private static uint ResolveTier(uint familySelectionId, int tierIndex, ImmutableDictionary<MaterialId, Material> idMaterialMap)
    {
        if (familySelectionId is 0U)
        {
            return 0U;
        }

        uint group = familySelectionId / 100;
        uint slot = familySelectionId % 10;
        if (group is not (1001U or 1002U or 1010U))
        {
            return familySelectionId;
        }

        List<uint> family = [];
        foreach ((MaterialId materialId, _) in idMaterialMap)
        {
            uint candidate = (uint)materialId;
            if (candidate / 100 == group && candidate % 10 == slot)
            {
                family.Add(candidate);
            }
        }

        if (family.Count is 0)
        {
            return familySelectionId;
        }

        family.Sort();
        return family[Math.Min(tierIndex, family.Count - 1)];
    }

    private static void Add(Dictionary<uint, uint> counts, uint id, uint count)
    {
        if (id is 0U || count is 0U)
        {
            return;
        }

        CollectionsMarshal.GetValueRefOrAddDefault(counts, id, out _) += count;
    }

    private static uint CeilDiv(uint value, uint divisor)
    {
        return value is 0U ? 0U : (value + divisor - 1U) / divisor;
    }

    private static ImmutableArray<CalculateItem> ToItems(Dictionary<uint, uint> counts, ImmutableDictionary<MaterialId, Material> idMaterialMap)
    {
        if (counts.Count is 0)
        {
            return [];
        }

        ImmutableArray<CalculateItem>.Builder items = ImmutableArray.CreateBuilder<CalculateItem>(counts.Count);
        foreach ((uint id, uint num) in counts)
        {
            if (id is 0U || num is 0U)
            {
                continue;
            }

            // 缺元数据（缓存未覆盖）时跳过，避免条目卡显示「？？？」。
            if (!idMaterialMap.TryGetValue((MaterialId)id, out Material? material))
            {
                continue;
            }

            items.Add(new CalculateItem
            {
                Id = id,
                Name = material.Name,
                Icon = Uri.TryCreate(material.Icon, UriKind.Absolute, out Uri? icon) ? icon : default!,
                Num = num,
                Level = material.RankLevel,
            });
        }

        return items.ToImmutable();
    }
}
