// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Yae.Achievement;

public sealed class NativeConfiguration
{
    [JsonPropertyName("storeCmdId")]
    public uint StoreCmdId { get; init; }

    [JsonPropertyName("achievementCmdId")]
    public uint AchievementCmdId { get; init; }

    [JsonPropertyName("methodRva")]
    public MethodRvaWrapper? MethodRva { get; init; }

    [JsonIgnore]
    public bool IsValid => StoreCmdId is not 0
        && AchievementCmdId is not 0
        && MethodRva is { Chinese: not null, Oversea: not null };
}