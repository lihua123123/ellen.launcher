// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;

public sealed class ZZZCalculateAvatarBasic
{
    [JsonPropertyName("avatar")]
    public ZZZCalculateAvatar Avatar { get; set; } = default!;

    [JsonPropertyName("unlocked")]
    public bool Unlocked { get; set; }

    [JsonPropertyName("is_up")]
    public bool IsUp { get; set; }
}
