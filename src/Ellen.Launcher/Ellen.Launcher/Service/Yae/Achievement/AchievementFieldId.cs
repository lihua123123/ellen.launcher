// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Yae.Achievement;

public sealed class AchievementFieldId
{
    [JsonPropertyName("id")]
    public int Id { get; init; }

    [JsonPropertyName("status")]
    public int Status { get; init; }

    [JsonPropertyName("currentProgress")]
    public int CurrentProgress { get; init; }

    [JsonPropertyName("totalProgress")]
    public int TotalProgress { get; init; }

    [JsonPropertyName("finishTimestamp")]
    public int FinishTimestamp { get; init; }

    [JsonPropertyName("nativeConfig")]
    public NativeConfiguration? NativeConfig { get; init; }
}