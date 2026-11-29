// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;

public sealed class ZZZCalculateAvatar
{
    [JsonPropertyName("id")]
    public uint Id { get; set; }

    [JsonPropertyName("name_mi18n")]
    public string NameMi18n { get; set; } = default!;

    [JsonPropertyName("full_name_mi18n")]
    public string FullNameMi18n { get; set; } = default!;

    [JsonPropertyName("element_type")]
    public int ElementType { get; set; }

    [JsonPropertyName("avatar_profession")]
    public int AvatarProfession { get; set; }

    /// <summary>S / A 稀有度。</summary>
    [JsonPropertyName("rarity")]
    public string Rarity { get; set; } = default!;

    [JsonPropertyName("group_icon_path")]
    public string GroupIconPath { get; set; } = default!;

    [JsonPropertyName("hollow_icon_path")]
    public string HollowIconPath { get; set; } = default!;

    [JsonPropertyName("rank")]
    public int Rank { get; set; }
}
