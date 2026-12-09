// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Collections.Immutable;

namespace Ellen.Launcher.Service.Cultivation.Offline;

/// <summary>
/// 绝区零养成消耗静态表（离线计算用）。
/// <para>数据来源：bilibili 绝区零 WIKI 技能升级材料模板、米游社养成统计、wikiwiki.jp 育成/音动机逐级表，已用总量交叉核对：</para>
/// <para>代理人 1→60：900,000 经验（300 资深调查员记录）+ 800,000 丁尼 + 4 初阶 / 32 高阶 / 30 先行者认证章；</para>
/// <para>单个技能 1→12：500,000 丁尼 + 5 基础 / 15 进阶 / 50 特化芯片 + 1 仓鼠笼；</para>
/// <para>核心技 1→7：405,000 丁尼 + 60 高维数据 + 9 周本材料；</para>
/// <para>音擎 S 级 1→60：600,000 经验（200 能源模块）+ 400,000 丁尼 + 4 普通 / 32 增强 / 30 特化组件；</para>
/// <para>音擎 A 级 1→60：480,000 经验（160 能源模块）+ 320,000 丁尼 + 3 普通 / 26 增强 / 24 特化组件。</para>
/// </summary>
public static class ZzzLookups
{
    /// <summary>丁尼。</summary>
    public const uint DennyId = 10U;

    /// <summary>资深调查员记录（3000 经验/个）。</summary>
    public const uint RecordId = 300003U;

    /// <summary>「仓鼠笼」访问器。</summary>
    public const uint HamsterCageId = 100941U;

    /// <summary>音擎能源模块（3000 经验/个）。</summary>
    public const uint EnergyModuleId = 301003U;

    /// <summary>每份经验材料提供的经验值。</summary>
    public const uint ExpPerMaterial = 3000U;

    /// <summary>
    /// 代理人 1→60 逐级经验，下标 = 当前等级 - 1（下标 0 = 1→2，…，下标 58 = 59→60）。
    /// <para>分段总量：1-10=6,000 / 10-20=24,000 / 20-30=60,000 / 30-40=135,000 / 40-50=225,000 / 50-60=450,000，合计 900,000。</para>
    /// </summary>
    public static readonly ImmutableArray<uint> AgentLevelExp =
    [
        50, 150, 250, 400, 600, 800, 1000, 1250, 1500,                     // 1→10
        1800, 1935, 2065, 2200, 2335, 2465, 2600, 2735, 2870, 2995,         // 10→20
        4680, 4975, 5265, 5560, 5855, 6145, 6440, 6735, 7030, 7315,         // 20→30
        10800, 11400, 12000, 12600, 13200, 13800, 14400, 15000, 15600, 16200, // 30→40
        17100, 18300, 19500, 20700, 21900, 23100, 24300, 25500, 26700, 27900, // 40→50
        34200, 36600, 39000, 41400, 43800, 46200, 48600, 51000, 53400, 55800, // 50→60
    ];

    /// <summary>代理人晋阶：触发等级、认证章档位（0 初阶 / 1 高阶 / 2 先行者）、数量、丁尼。</summary>
    public static readonly ImmutableArray<ZzzAscension> AgentAscensions =
    [
        new(10, 0, 4U, 24000U),
        new(20, 1, 12U, 56000U),
        new(30, 1, 20U, 120000U),
        new(40, 2, 10U, 200000U),
        new(50, 2, 20U, 400000U),
    ];

    /// <summary>
    /// 普通技能 1→12 逐级消耗，下标 = 当前等级 - 1（下标 0 = 1→2，…，下标 10 = 11→12）。
    /// </summary>
    public static readonly ImmutableArray<ZzzSkillUpgrade> SkillUpgrades =
    [
        new(0, 2U, 2000U, false),
        new(0, 3U, 3000U, false),
        new(1, 2U, 6000U, false),
        new(1, 3U, 9000U, false),
        new(1, 4U, 12000U, false),
        new(1, 6U, 18000U, false),
        new(2, 5U, 45000U, false),
        new(2, 8U, 67500U, false),
        new(2, 10U, 90000U, false),
        new(2, 12U, 112500U, false),
        new(2, 15U, 135000U, true),
    ];

    /// <summary>
    /// 核心技 1→7 逐级消耗，下标 = 当前等级 - 1（下标 0 = 1→2，…，下标 5 = 6→7）。
    /// </summary>
    public static readonly ImmutableArray<ZzzCoreUpgrade> CoreUpgrades =
    [
        new(0U, 0U, 5000U),
        new(2U, 0U, 12000U),
        new(4U, 0U, 28000U),
        new(9U, 2U, 60000U),
        new(15U, 3U, 100000U),
        new(30U, 4U, 200000U),
    ];

    /// <summary>音擎 S 级逐级经验，下标 = 当前等级（下标 0 = 0→1，下标 59 = 59→60）。</summary>
    public static readonly ImmutableArray<uint> WeaponLevelExpS =
    [
        50, 100, 150, 200, 300, 400, 500, 600, 750, 950,
        1200, 1290, 1380, 1465, 1555, 1640, 1735, 1825, 1910, 2000,
        3120, 3315, 3510, 3705, 3900, 4100, 4295, 4490, 4685, 4880,
        7200, 7600, 8000, 8400, 8800, 9200, 9600, 10000, 10400, 10800,
        11400, 12200, 13000, 13800, 14600, 15400, 16200, 17000, 17800, 18600,
        22800, 24400, 26000, 27600, 29200, 30800, 32400, 34000, 35600, 37200,
    ];

    /// <summary>音擎 A 级逐级经验。</summary>
    public static readonly ImmutableArray<uint> WeaponLevelExpA =
    [
        40, 80, 120, 160, 240, 320, 400, 480, 600, 760,
        960, 1030, 1105, 1170, 1245, 1310, 1390, 1460, 1530, 1600,
        2495, 2650, 2810, 2965, 3120, 3280, 3435, 3590, 3750, 3905,
        5760, 6080, 6400, 6720, 7040, 7360, 7680, 8000, 8320, 8640,
        9120, 9760, 10400, 11040, 11680, 12320, 12960, 13600, 14240, 14880,
        18240, 19520, 20800, 22080, 23360, 24640, 25920, 27200, 28480, 29760,
    ];

    /// <summary>音擎 B 级逐级经验。</summary>
    public static readonly ImmutableArray<uint> WeaponLevelExpB =
    [
        30, 60, 90, 120, 180, 240, 300, 360, 450, 570,
        720, 770, 830, 880, 935, 985, 1040, 1095, 1145, 1200,
        1870, 1990, 2105, 2225, 2340, 2460, 2575, 2695, 2810, 2930,
        4320, 4560, 4800, 5040, 5280, 5520, 5760, 6000, 6240, 6480,
        6840, 7320, 7800, 8280, 8760, 9240, 9720, 10200, 10680, 11160,
        13680, 14640, 15600, 16560, 17520, 18480, 19440, 20400, 21360, 22320,
    ];

    /// <summary>音擎 S 级改造：触发等级、组件档位（0 普通 / 1 增强 / 2 特化）、数量、丁尼。</summary>
    public static readonly ImmutableArray<ZzzAscension> WeaponAscensionsS =
    [
        new(10, 0, 4U, 12000U),
        new(20, 1, 12U, 28000U),
        new(30, 1, 20U, 60000U),
        new(40, 2, 10U, 100000U),
        new(50, 2, 20U, 200000U),
    ];

    /// <summary>音擎 A 级改造。</summary>
    public static readonly ImmutableArray<ZzzAscension> WeaponAscensionsA =
    [
        new(10, 0, 3U, 9600U),
        new(20, 1, 10U, 22400U),
        new(30, 1, 16U, 48000U),
        new(40, 2, 8U, 80000U),
        new(50, 2, 16U, 160000U),
    ];

    /// <summary>音擎 B 级改造。</summary>
    public static readonly ImmutableArray<ZzzAscension> WeaponAscensionsB =
    [
        new(10, 0, 2U, 7200U),
        new(20, 1, 7U, 16800U),
        new(30, 1, 12U, 36000U),
        new(40, 2, 6U, 60000U),
        new(50, 2, 12U, 120000U),
    ];

    /// <summary>累计代理人 [from, to) 所需经验。</summary>
    public static uint SumAgentExp(uint from, uint to)
    {
        from = Math.Clamp(from, 1U, 60U);
        to = Math.Clamp(to, 1U, 60U);

        uint exp = 0;
        for (uint level = from; level < to; level++)
        {
            exp += AgentLevelExp[(int)(level - 1)];
        }

        return exp;
    }

    /// <summary>累计音擎 [from, to) 所需经验。</summary>
    public static uint SumWeaponExp(string? rank, uint from, uint to)
    {
        ImmutableArray<uint> table = rank switch
        {
            "A" => WeaponLevelExpA,
            "B" => WeaponLevelExpB,
            _ => WeaponLevelExpS,
        };

        from = Math.Clamp(from, 0U, 60U);
        to = Math.Clamp(to, 0U, 60U);

        uint exp = 0;
        for (uint level = from; level < to; level++)
        {
            exp += table[(int)level];
        }

        return exp;
    }

    /// <summary>按稀有度取音擎改造表。</summary>
    public static ImmutableArray<ZzzAscension> GetWeaponAscensions(string? rank)
    {
        return rank switch
        {
            "A" => WeaponAscensionsA,
            "B" => WeaponAscensionsB,
            _ => WeaponAscensionsS,
        };
    }
}

/// <summary>晋阶/改造节点：触发等级、材料档位、数量、丁尼。</summary>
public readonly record struct ZzzAscension(uint Level, int Tier, uint Count, uint Denny);

/// <summary>技能升级节点：芯片档位、数量、丁尼、是否额外消耗仓鼠笼。</summary>
public readonly record struct ZzzSkillUpgrade(int Tier, uint Count, uint Denny, bool Hamster);

/// <summary>核心技升级节点：高维数据数量、周本材料数量、丁尼。</summary>
public readonly record struct ZzzCoreUpgrade(uint BossCount, uint WeeklyCount, uint Denny);
