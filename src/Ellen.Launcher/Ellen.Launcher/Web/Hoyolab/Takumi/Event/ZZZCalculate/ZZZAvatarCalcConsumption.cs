// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Collections.Immutable;

namespace Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;

public sealed class ZZZAvatarCalcConsumption
{
    [JsonPropertyName("avatar_consume")]
    public ImmutableArray<ZZZCalculateConsumeItem> AvatarConsume { get; set; }

    [JsonPropertyName("weapon_consume")]
    public ImmutableArray<ZZZCalculateConsumeItem> WeaponConsume { get; set; }

    [JsonPropertyName("skill_consume")]
    public ImmutableArray<ZZZCalculateConsumeItem> SkillConsume { get; set; }

    [JsonPropertyName("need_get")]
    public ImmutableArray<ZZZCalculateConsumeItem> NeedGet { get; set; }

    /// <summary>
    /// 服务端账号背包快照（仅与本次计算相关的材料）。
    /// </summary>
    [JsonPropertyName("user_owns_materials")]
    public Dictionary<string, uint>? UserOwnsMaterials { get; set; }
}
