// Copyright (c) DGP Studio. All rights reserved.

using System.Collections.Immutable;

namespace Ellen.Launcher.ViewModel.Cultivation;

/// <summary>
/// 绝区零电量预估结果：总电量 + 电池数 + 恢复天数 + 分类明细。
/// 电量每小时恢复 10 点（24 小时 240 点），1 电池 = 60 电量。
/// </summary>
public sealed class BatteryStatistics
{
    /// <summary>总电量。</summary>
    public required uint TotalBattery { get; init; }

    /// <summary>电池个数 ceil(TotalBattery / 60)。</summary>
    public required uint BatteryCount { get; init; }

    /// <summary>恢复天数 ceil(TotalBattery / 240)。</summary>
    public required uint Days { get; init; }

    /// <summary>按电量降序的分类明细。</summary>
    public required ImmutableArray<BatteryStatisticsItem> Items { get; init; }
}

/// <summary>
/// 分类行：与原神树脂预估同构（分类名 + 电量 + 电池 + 还需天数）。
/// </summary>
public sealed class BatteryStatisticsItem
{
    /// <summary>分类名（SH 分类文案）。</summary>
    public required string Category { get; init; }

    /// <summary>该分类所需电量（按掉落表换算缺少材料，分类合计后 ceil）。</summary>
    public required uint Battery { get; init; }

    /// <summary>等价电池数 ceil(Battery / 60)。</summary>
    public uint BatteryCount
    {
        get => (uint)Math.Ceiling(Battery / 60d);
    }

    /// <summary>恢复天数 ceil(Battery / 240)。</summary>
    public required uint Days { get; init; }

    /// <summary>「还需 X 天」文案（与树脂预估同款格式键）。</summary>
    public string DaysText
    {
        get => SH.FormatViewModelCultivationResinStatisticsItemRemainDays((int)Days);
    }
}
