// Copyright (c) DGP Studio. All rights reserved.

using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.ViewModel.Cultivation;
using System.Collections.Immutable;

namespace Ellen.Launcher.Service.Cultivation;

public interface IZZZBatteryStatisticsService
{
    ValueTask<BatteryStatistics> GetBatteryStatisticsAsync(StatisticsCultivateItemCollection statisticsCultivateItems, ICultivationMetadataContext context, CancellationToken token = default);
}

/// <summary>
/// 绝区零「电量预估」（ZZZ 版树脂预估）：电量每小时恢复 10 点（24 小时 240 点），
/// 1 电池 = 60 电量。掉落组合为官方数据的期望值（区间取均值）。
/// 明细按官方六大分类聚合（与树脂预估同构）：基础材料 / 代理人晋升 / 音擎改装 / 代理人技能 / 专业挑战室 / 恶名狩猎。
/// 每个材料直接按「缺口 ÷ 期望」计算（不做 1 分 3 / 3 合 1 的系列富余折算——
/// 合成分解只由统计页的自动合成预览开关触发，Current 变化后这里自然跟着变）；
/// 仅认证章「特化」、组件 / 芯片「基础」这类无直掉档位，缺口 ×3 并入相邻直掉档
/// 按相邻档期望计算（这是掉落结构的换算，不是合成分解）。
/// 每周 60 电量挑战前 3 次免费，本期估算忽略（与树脂估算口径一致）。
/// </summary>
[Service(ServiceLifetime.Scoped, typeof(IZZZBatteryStatisticsService))]
public sealed partial class ZZZBatteryStatisticsService : IZZZBatteryStatisticsService
{
    // 绝区零丁尼（与 StatisticsCultivateItemCollection 的特判一致）。
    private const uint ZzzDennyItemId = 10U;

    // 每 20 电量的期望掉落数。
    private const double InvestigatorRecordExpectation = 3.5D;   // 资深/正式调查员记录 各 3-4
    private const double EngineModuleExpectation = 4.5D;         // 音擎能源模块 / 变频音擎电源 各 4-5
    private const double DennyExpectation = 25000D;              // 25000 丁尼（= 1250/电量）
    private const double JuniorCertificationExpectation = 1D;    // 初阶认证章 1
    private const double SeniorCertificationExpectation = 1.5D;  // 高阶认证章 1-2
    private const double SpecializedComponentExpectation = 1D;   // 特化型组件 1
    private const double EnhancedComponentExpectation = 3.5D;    // 增强型组件 3-4
    private const double SpecializedChipExpectation = 1D;        // 特化芯片 1
    private const double EnhancedChipExpectation = 2.5D;         // 增强芯片 2-3
    private const double CoreSkillItemExpectation = 2.5D;        // 每 40 电量 5 个（5/40 = 2.5/20电）

    private readonly ILogger<ZZZBatteryStatisticsService> logger;
    private readonly ITaskContext taskContext;

    [GeneratedConstructor]
    public partial ZZZBatteryStatisticsService(IServiceProvider serviceProvider);

    public async ValueTask<BatteryStatistics> GetBatteryStatisticsAsync(StatisticsCultivateItemCollection statisticsCultivateItems, ICultivationMetadataContext context, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();

        Dictionary<BatteryCategory, double> categoryBatteries = new();

        foreach (StatisticsCultivateItem item in statisticsCultivateItems)
        {
            MaterialKind kind = Classify(item.Inner, out int tier);
            if (kind is MaterialKind.None)
            {
                continue;
            }

            // 缺口 = 需求 − 库存，无缺口跳过（与树脂口径一致）。
            if (item.Count <= item.Current)
            {
                continue;
            }

            uint gap = item.Count - item.Current;
            double battery = kind switch
            {
                MaterialKind.Denny => gap / DennyExpectation * 20D,
                MaterialKind.InvestigatorRecord => gap / InvestigatorRecordExpectation * 20D,
                MaterialKind.EngineModule => gap / EngineModuleExpectation * 20D,
                MaterialKind.CertificationBadge => tier switch
                {
                    // 特化认证章无直掉：缺口 ×3 并入高阶后按高阶期望计算。
                    3 => gap * 3D / SeniorCertificationExpectation * 20D,
                    2 => gap / SeniorCertificationExpectation * 20D,
                    _ => gap / JuniorCertificationExpectation * 20D,
                },
                MaterialKind.Component => tier switch
                {
                    // 基础组件无直掉：缺口 ×3 并入增强后按增强期望计算。
                    1 => gap * 3D / EnhancedComponentExpectation * 20D,
                    3 => gap / SpecializedComponentExpectation * 20D,
                    _ => gap / EnhancedComponentExpectation * 20D,
                },
                MaterialKind.Chip => tier switch
                {
                    // 基础芯片无直掉：缺口 ×3 并入增强后按增强期望计算。
                    1 => gap * 3D / EnhancedChipExpectation * 20D,
                    3 => gap / SpecializedChipExpectation * 20D,
                    _ => gap / EnhancedChipExpectation * 20D,
                },
                MaterialKind.CoreSkillItem => gap / CoreSkillItemExpectation * 20D,
                MaterialKind.CoreSkillItemAdvanced => gap * 60D,
                _ => 0D,
            };

            AddBattery(categoryBatteries, ToCategory(kind), battery);
        }

        ImmutableArray<BatteryStatisticsItem>.Builder items = ImmutableArray.CreateBuilder<BatteryStatisticsItem>();
        uint totalBattery = 0U;
        foreach (KeyValuePair<BatteryCategory, double> pair in categoryBatteries)
        {
            uint battery = ClampToUint(Math.Ceiling(pair.Value));
            if (battery is 0U)
            {
                continue;
            }

            totalBattery += battery;
            items.Add(new BatteryStatisticsItem
            {
                Category = GetCategoryName(pair.Key),
                Battery = battery,
                Days = ClampToUint(Math.Ceiling(battery / 240D)),
            });
        }

        return new BatteryStatistics
        {
            TotalBattery = totalBattery,
            BatteryCount = ClampToUint(Math.Ceiling(totalBattery / 60D)),
            Days = ClampToUint(Math.Ceiling(totalBattery / 240D)),
            Items = items.OrderByDescending(static i => i.Battery).ToImmutableArray(),
        };
    }

    /// <summary>按材料名称分类并解析档位（认证章：初阶=1/高阶=2/特化=3；组件、芯片：基础=1/增强=2/特化=3；核心技按 RankLevel 区分高低档）。无法分类时记一次日志（防止漏报）并返回 None 跳过。</summary>
    private MaterialKind Classify(Material material, out int tier)
    {
        tier = 0;

        // 丁尼按 id 特判，不依赖名称。
        if (material.Id == ZzzDennyItemId)
        {
            return MaterialKind.Denny;
        }

        string name = material.Name;

        if (name.Contains("调查员记录", StringComparison.Ordinal))
        {
            // 资深 / 正式调查员记录的期望相同（各 3-4）。
            return MaterialKind.InvestigatorRecord;
        }

        if (name.Contains("音擎能源模块", StringComparison.Ordinal) || name.Contains("变频音擎电源", StringComparison.Ordinal))
        {
            return MaterialKind.EngineModule;
        }

        if (name.Contains("认证章", StringComparison.Ordinal))
        {
            // 档位：初阶 = 1、高阶 = 2、特化 = 3（特化无直掉）。
            if (!TryParseTier(name, "特化", "高阶", "初阶", out tier))
            {
                // 无档位词的认证章无法确定期望，跳过。
                return NotClassified(material);
            }

            return MaterialKind.CertificationBadge;
        }

        if (name.Contains("组件", StringComparison.Ordinal))
        {
            // 档位：基础 = 1、增强 = 2、特化 = 3（基础无直掉）；解析失败按基础档处理。
            if (!TryParseTier(name, "特化", "增强", "基础", out tier))
            {
                tier = 1;
            }

            return MaterialKind.Component;
        }

        if (name.Contains("芯片", StringComparison.Ordinal))
        {
            // 档位：基础 = 1、增强 = 2、特化 = 3（基础无直掉）；解析失败按基础档处理。
            if (!TryParseTier(name, "特化", "增强", "基础", out tier))
            {
                tier = 1;
            }

            return MaterialKind.Chip;
        }

        if (name.Contains("核心", StringComparison.Ordinal))
        {
            // 核心技培养物品：A 级（橙）为高等级核心技物品（每 60 电量 1 个，恶名狩猎），
            // 其余为普通核心技物品（每 40 电量 5 个，专业挑战室）。
            return material.RankLevel is QualityType.QUALITY_ORANGE
                ? MaterialKind.CoreSkillItemAdvanced
                : MaterialKind.CoreSkillItem;
        }

        return NotClassified(material);
    }

    /// <summary>
    /// 解析档位：名称包含的档位词决定档位（t3 → t2 → t1 依次匹配）。
    /// </summary>
    private static bool TryParseTier(string name, string tier3Word, string tier2Word, string tier1Word, out int tier)
    {
        if (name.Contains(tier3Word, StringComparison.Ordinal))
        {
            tier = 3;
            return true;
        }

        if (name.Contains(tier2Word, StringComparison.Ordinal))
        {
            tier = 2;
            return true;
        }

        if (name.Contains(tier1Word, StringComparison.Ordinal))
        {
            tier = 1;
            return true;
        }

        tier = 0;
        return false;
    }

    private MaterialKind NotClassified(Material material)
    {
        // 无法分类：记一次名称防止漏报，跳过。
        logger.LogWarning("电量预估：无法分类的材料「{Name}」（Id: {Id}），已跳过", material.Name, material.Id);
        return MaterialKind.None;
    }

    /// <summary>细粒度材料归入官方六大分类：丁尼 / 调查员记录 / 音擎能源均属基础材料。</summary>
    private static BatteryCategory ToCategory(MaterialKind kind)
    {
        return kind switch
        {
            MaterialKind.Denny or MaterialKind.InvestigatorRecord or MaterialKind.EngineModule => BatteryCategory.BasicMaterial,
            MaterialKind.CertificationBadge => BatteryCategory.AgentPromotion,
            MaterialKind.Component => BatteryCategory.WEngineTuning,
            MaterialKind.Chip => BatteryCategory.AgentSkill,
            MaterialKind.CoreSkillItem => BatteryCategory.ProfessionalChallenge,
            _ => BatteryCategory.NotoriousHunt,
        };
    }

    private static void AddBattery(Dictionary<BatteryCategory, double> categoryBatteries, BatteryCategory category, double battery)
    {
        categoryBatteries[category] = (categoryBatteries.TryGetValue(category, out double existing) ? existing : 0D) + battery;
    }

    private static string GetCategoryName(BatteryCategory category)
    {
        return category switch
        {
            BatteryCategory.BasicMaterial => SH.ViewModelBatteryCategoryBasicMaterial,
            BatteryCategory.AgentPromotion => SH.ViewModelBatteryCategoryAgentPromotion,
            BatteryCategory.WEngineTuning => SH.ViewModelBatteryCategoryWEngineTuning,
            BatteryCategory.AgentSkill => SH.ViewModelBatteryCategoryAgentSkill,
            BatteryCategory.ProfessionalChallenge => SH.ViewModelBatteryCategoryProfessionalChallenge,
            BatteryCategory.NotoriousHunt => SH.ViewModelBatteryCategoryNotoriousHunt,
            _ => string.Empty,
        };
    }

    private static uint ClampToUint(double value)
    {
        return value >= uint.MaxValue ? uint.MaxValue : (uint)value;
    }

    /// <summary>细粒度材料种类（电量换算的期望值与档位规则按此区分），None 表示无法分类。</summary>
    private enum MaterialKind
    {
        None,
        Denny,
        InvestigatorRecord,
        EngineModule,
        CertificationBadge,
        Component,
        Chip,
        CoreSkillItem,
        CoreSkillItemAdvanced,
    }

    /// <summary>官方六大分类（Flyout 明细行）。</summary>
    private enum BatteryCategory
    {
        BasicMaterial,
        AgentPromotion,
        WEngineTuning,
        AgentSkill,
        ProfessionalChallenge,
        NotoriousHunt,
    }
}
