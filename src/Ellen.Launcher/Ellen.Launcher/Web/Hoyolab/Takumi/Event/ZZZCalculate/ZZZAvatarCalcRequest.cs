// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Collections.Immutable;

namespace Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;

public sealed class ZZZAvatarCalcSkillRequest
{
    [JsonPropertyName("skill_type")]
    public int SkillType { get; set; }

    [JsonPropertyName("level")]
    public uint Level { get; set; }

    [JsonPropertyName("init_level")]
    public uint InitLevel { get; set; }
}

public sealed class ZZZAvatarCalcWeaponRequest
{
    [JsonPropertyName("weapon_id")]
    public uint WeaponId { get; init; }

    [JsonPropertyName("weapon_level")]
    public uint WeaponLevel { get; init; }

    [JsonPropertyName("weapon_promotes")]
    public uint WeaponPromotes { get; init; }

    [JsonPropertyName("weapon_init_level")]
    public uint WeaponInitLevel { get; init; }
}

public sealed class ZZZAvatarCalcRequest
{
    [JsonPropertyName("avatar_id")]
    public required uint AvatarId { get; init; }

    [JsonPropertyName("avatar_level")]
    public uint AvatarLevel { get; init; }

    [JsonPropertyName("avatar_current_level")]
    public uint AvatarCurrentLevel { get; init; }

    [JsonPropertyName("avatar_current_promotes")]
    public uint AvatarCurrentPromotes { get; init; }

    [JsonPropertyName("skills")]
    public ImmutableArray<ZZZAvatarCalcSkillRequest> Skills { get; init; }

    [JsonPropertyName("weapon_info")]
    public ZZZAvatarCalcWeaponRequest? WeaponInfo { get; init; }
}

/// <summary>
/// 绝区零养成计算计划：等级从 <see cref="AvatarCurrentLevel"/> 升到 <see cref="AvatarLevel"/>，
/// 技能逐项指定 (skill_type, 目标等级, 当前等级)；<see cref="Skills"/> 为 null 时使用默认满级计划。
/// </summary>
public sealed record ZZZAvatarCalcPlan
{
    public uint AvatarCurrentLevel { get; init; } = 1;

    public uint AvatarLevel { get; init; } = 60;

    /// <summary>(skill_type, targetLevel, currentLevel)；null 用默认满级计划。</summary>
    public ImmutableArray<(uint SkillType, uint Level, uint InitLevel)>? Skills { get; init; }

    /// <summary>音擎养成计划（weapon_id/目标等级/当前等级/promotes）；null 表示不带 weapon_info。</summary>
    public ZZZAvatarCalcWeaponPlan? Weapon { get; init; }
}

public sealed record ZZZAvatarCalcWeaponPlan
{
    public uint WeaponId { get; init; }

    public uint Level { get; init; } = 60;

    public uint InitLevel { get; init; } = 1;

    public uint Promotes { get; init; }
}
