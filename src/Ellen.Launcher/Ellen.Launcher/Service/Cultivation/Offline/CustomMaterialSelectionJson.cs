// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Intrinsic;
using System.Collections.Immutable;
using System.Text.Json;

namespace Ellen.Launcher.Service.Cultivation.Offline;

/// <summary>
/// 原神自定义材料选择与 JSON 之间的转换：创建时序列化入库，编辑等级/技能时反序列化后离线复算。
/// </summary>
public static class CustomMaterialSelectionJson
{
    public static string Serialize(CustomAvatarMaterialSelection selection)
    {
        return JsonSerializer.Serialize(new AvatarSelectionDto(
            selection.GemBaseId,
            selection.BossMaterialId,
            selection.SpecialtyId,
            selection.TalentBookIds.ToArray(),
            selection.MonsterMaterialIds.ToArray(),
            selection.WeeklyBossMaterialId));
    }

    public static CustomAvatarMaterialSelection? DeserializeAvatar(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            AvatarSelectionDto? dto = JsonSerializer.Deserialize<AvatarSelectionDto>(json);
            if (dto is null)
            {
                return null;
            }

            return new CustomAvatarMaterialSelection
            {
                GemBaseId = dto.GemBaseId,
                BossMaterialId = dto.BossMaterialId,
                SpecialtyId = dto.SpecialtyId,
                TalentBookIds = [.. (dto.TalentBookIds ?? [])],
                MonsterMaterialIds = [.. (dto.MonsterMaterialIds ?? [])],
                WeeklyBossMaterialId = dto.WeeklyBossMaterialId,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string Serialize(CustomWeaponMaterialSelection selection)
    {
        return JsonSerializer.Serialize(new WeaponSelectionDto(
            (int)selection.Quality,
            selection.AscensionMaterialSeries.Select(static series => series.ToArray()).ToArray()));
    }

    public static CustomWeaponMaterialSelection? DeserializeWeapon(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            WeaponSelectionDto? dto = JsonSerializer.Deserialize<WeaponSelectionDto>(json);
            if (dto is null)
            {
                return null;
            }

            ImmutableArray<ImmutableArray<uint>> series = [.. (dto.AscensionMaterialSeries ?? []).Select(static ids => ids is null ? default : ImmutableArray.Create(ids))];
            return new CustomWeaponMaterialSelection
            {
                Quality = (QualityType)dto.Quality,
                AscensionMaterialSeries = series,
            };
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private sealed record AvatarSelectionDto(
        uint GemBaseId,
        uint BossMaterialId,
        uint SpecialtyId,
        uint[] TalentBookIds,
        uint[] MonsterMaterialIds,
        uint WeeklyBossMaterialId);

    private sealed record WeaponSelectionDto(int Quality, uint[][] AscensionMaterialSeries);
}
