// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;

/// <summary>
/// 绝区零养成计算器消耗条目（avatar_consume / skill_consume / need_get 共用）。
/// </summary>
public sealed class ZZZCalculateConsumeItem
{
    [JsonPropertyName("id")]
    public uint Id { get; set; }

    [JsonPropertyName("cnt")]
    public uint Cnt { get; set; }

    [JsonPropertyName("name")]
    public string Name { get; set; } = default!;

    [JsonPropertyName("icon")]
    public string Icon { get; set; } = default!;

    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = default!;
}
