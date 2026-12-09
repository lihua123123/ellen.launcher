// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;
using System.Collections.Frozen;
using System.Collections.Immutable;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;

namespace Ellen.Launcher.Service.Cultivation.Offline;

/// <summary>
/// 绝区零自定义材料计划计算器：
/// <para>消耗量来自云端 avatar_calc（消耗只与等级段有关、与代理人无关），本计算器只做材料 id 重映射——</para>
/// <para>用户在弹窗里选定属性芯片 / 职业认证章 / 组件 / Boss / 周本材料族，把云端消耗替换成所选族的对应档位；</para>
/// <para>未选择的材料族从结果剔除，丁尼 / 调查员记录 / 仓鼠笼 / 能源模块等通用材料始终保留。</para>
/// </summary>
public static class ZZZCustomPlanCalculator
{
    // 通用材料（任何模板都保留）：丁尼、资深调查员记录、仓鼠笼访问器、音擎能源模块。
    private static readonly FrozenSet<uint> UniversalMaterialIds = new[]
    {
        10U,      // 丁尼
        300003U,  // 资深调查员记录
        100941U,  // 仓鼠笼访问器
        301003U,  // 音擎能源模块
    }.ToFrozenSet();

    public static ImmutableArray<CalculateItem> CalculateAvatarConsumption(
        ImmutableDictionary<MaterialId, Material> idMaterialMap,
        IEnumerable<ZZZCalculateConsumeItem> consumeItems,
        ZZZCustomMaterialPlanResult.AvatarPlan plan)
    {
        return Calculate(
            idMaterialMap,
            consumeItems,
            attributeMaterialId: plan.AttributeMaterialId,
            professionMaterialId: plan.ProfessionMaterialId,
            componentMaterialId: 0U,
            bossMaterialId: plan.BossMaterialId,
            weeklyBossMaterialId: plan.WeeklyBossMaterialId);
    }

    public static ImmutableArray<CalculateItem> CalculateWeaponConsumption(
        ImmutableDictionary<MaterialId, Material> idMaterialMap,
        IEnumerable<ZZZCalculateConsumeItem> consumeItems,
        ZZZCustomMaterialPlanResult.WeaponPlan plan)
    {
        return Calculate(
            idMaterialMap,
            consumeItems,
            attributeMaterialId: 0U,
            professionMaterialId: 0U,
            componentMaterialId: plan.ProfessionMaterialId,
            bossMaterialId: 0U,
            weeklyBossMaterialId: 0U);
    }

    private static ImmutableArray<CalculateItem> Calculate(
        ImmutableDictionary<MaterialId, Material> idMaterialMap,
        IEnumerable<ZZZCalculateConsumeItem> consumeItems,
        uint attributeMaterialId,
        uint professionMaterialId,
        uint componentMaterialId,
        uint bossMaterialId,
        uint weeklyBossMaterialId)
    {
        Dictionary<uint, (uint Num, Material Material)> merged = [];
        foreach (ZZZCalculateConsumeItem item in consumeItems)
        {
            uint targetId = Remap(item.Id, attributeMaterialId, professionMaterialId, componentMaterialId, bossMaterialId, weeklyBossMaterialId, idMaterialMap);
            if (targetId is 0U)
            {
                // 该材料族未被用户选择，整族剔除。
                continue;
            }

            if (!idMaterialMap.TryGetValue((MaterialId)targetId, out Material? material))
            {
                // 缺元数据（缓存未覆盖）时跳过，避免条目卡显示「??？」。
                continue;
            }

            if (merged.TryGetValue(targetId, out (uint Num, Material Material) existed))
            {
                merged[targetId] = (existed.Num + item.Cnt, material);
            }
            else
            {
                merged[targetId] = (item.Cnt, material);
            }
        }

        ImmutableArray<CalculateItem>.Builder items = ImmutableArray.CreateBuilder<CalculateItem>(merged.Count);
        foreach ((uint id, (uint num, Material material)) in merged)
        {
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

    /// <summary>
    /// 把云端消耗的材料 id 重映射为用户所选族的材料 id。
    /// 返回 0 表示该材料族未被选择（剔除）。
    /// </summary>
    private static uint Remap(
        uint id,
        uint attributeMaterialId,
        uint professionMaterialId,
        uint componentMaterialId,
        uint bossMaterialId,
        uint weeklyBossMaterialId,
        ImmutableDictionary<MaterialId, Material> idMaterialMap)
    {
        if (UniversalMaterialIds.Contains(id))
        {
            return id;
        }

        // Boss 掉落（高维数据 1105xx）与周本材料（活态驱动等 1100xx）是单品，直接替换。
        if (id is >= 110001U and <= 110099U)
        {
            return weeklyBossMaterialId;
        }

        if (id is >= 110500U and <= 110599U)
        {
            return bossMaterialId;
        }

        // 芯片（1001xx，属性）/ 认证章（1002xx，职业）/ 组件（1010xx，音擎）按 (family, id%10) 分族，
        // 族内按品阶排序后按品阶下标对应替换，缺阶取最近低阶。
        uint group = id / 100;
        uint selectionId = group switch
        {
            1001U => attributeMaterialId,
            1002U => professionMaterialId,
            1010U => componentMaterialId,
            _ => 0U,
        };

        if (selectionId is 0U)
        {
            return 0U;
        }

        return MapTier(id, selectionId, idMaterialMap);
    }

    /// <summary>
    /// 在所选材料族内按品阶下标对应替换：
    /// 源族内档位下标（按 id 升序）取目标族同一下标；目标族档位不足时取最高阶。
    /// </summary>
    private static uint MapTier(uint sourceId, uint selectionId, ImmutableDictionary<MaterialId, Material> idMaterialMap)
    {
        ImmutableArray<uint> sourceFamily = CollectFamily(sourceId, idMaterialMap);
        ImmutableArray<uint> targetFamily = CollectFamily(selectionId, idMaterialMap);
        if (targetFamily.IsEmpty)
        {
            // 所选族没有任何档位缓存，退化为直接替换。
            return selectionId;
        }

        int tierIndex = 0;
        for (int i = 0; i < sourceFamily.Length; i++)
        {
            if (sourceFamily[i] == sourceId)
            {
                tierIndex = i;
                break;
            }
        }

        // 源档位下标超出目标族时取最高阶（缺阶取最近低阶由升序覆盖）。
        return targetFamily[Math.Min(tierIndex, targetFamily.Length - 1)];
    }

    /// <summary>收集同族（id/100 同组且末位相同）的全部档位 id，按 id 升序（即品阶低 → 高）。</summary>
    private static ImmutableArray<uint> CollectFamily(uint id, ImmutableDictionary<MaterialId, Material> idMaterialMap)
    {
        uint group = id / 100;
        uint slot = id % 10;
        if (group is not (1001U or 1002U or 1010U))
        {
            return [id];
        }

        ImmutableArray<uint>.Builder family = ImmutableArray.CreateBuilder<uint>(3);
        foreach ((MaterialId materialId, _) in idMaterialMap)
        {
            uint candidate = (uint)materialId;
            if (candidate / 100 == group && candidate % 10 == slot)
            {
                family.Add(candidate);
            }
        }

        family.Sort();
        return family.ToImmutable();
    }
}

/// <summary>弹窗结果：代理人模板与音擎模板各自独立，保存时由 ViewModel 调用云端计算 + 重映射生成材料并新建条目。</summary>
public sealed record ZZZCustomMaterialPlanResult(ZZZCustomMaterialPlanResult.AvatarPlan? Avatar, ZZZCustomMaterialPlanResult.WeaponPlan? Weapon)
{
    /// <summary>代理人侧：等级模板 + 六类技能当前/目标 + 所选材料族（0 = 未选）。</summary>
    public sealed record AvatarPlan
    {
        public required uint AvatarLevelFrom { get; init; }

        public required uint AvatarLevelTo { get; init; }

        public required ZzzSkillLevelValues Skills { get; init; }

        /// <summary>属性芯片系列（所选系列任一档位 id）。</summary>
        public required uint AttributeMaterialId { get; init; }

        /// <summary>职业认证章系列。</summary>
        public required uint ProfessionMaterialId { get; init; }

        /// <summary>Boss 掉落单品（高维数据，1105xx）。</summary>
        public required uint BossMaterialId { get; init; }

        /// <summary>周本材料单品（活态驱动等 BOSS 专属掉落，1100xx）。</summary>
        public required uint WeeklyBossMaterialId { get; init; }
    }

    /// <summary>音擎侧：等级模板 + 所选组件族。</summary>
    public sealed record WeaponPlan
    {
        public required uint WeaponLevelFrom { get; init; }

        public required uint WeaponLevelTo { get; init; }

        /// <summary>组件系列（所选系列任一档位 id）。</summary>
        public required uint ProfessionMaterialId { get; init; }

        /// <summary>音擎稀有度（S/A/B），决定经验表与改造消耗；自定义计划默认 S 级。</summary>
        public string Rank { get; init; } = "S";
    }
}
