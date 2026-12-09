// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity.Primitive;
using Ellen.Launcher.Service.Cultivation.Consumption;
using System.Collections.Immutable;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;

namespace Ellen.Launcher.Service.Cultivation;

public sealed class InputConsumption
{
    public required CultivateType Type { get; init; }

    public required uint ItemId { get; init; }

    public required ImmutableArray<CalculateItem> Items { get; init; }

    public required LevelInformation LevelInformation { get; init; }

    public required ConsumptionSaveStrategyKind Strategy { get; init; }

    // 原神自定义材料计划所选材料种类（JSON，仅 CustomAvatarMaterial / CustomWeaponMaterial 使用）。
    public string? CustomSelectionJson { get; init; }

    // 绝区零自定义材料计划所选材料族（仅 CustomZZZAvatarMaterial / CustomZZZWeaponMaterial 使用）。
    public uint ZzzAttributeMaterialId { get; init; }

    public uint ZzzProfessionMaterialId { get; init; }

    public uint ZzzBossMaterialId { get; init; }

    public uint ZzzWeeklyBossMaterialId { get; init; }

    public uint ZzzComponentMaterialId { get; init; }
}