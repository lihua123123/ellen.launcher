// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Yae.Achievement;

public sealed class MethodRvaWrapper
{
    [JsonPropertyName("chinese")]
    public MethodRva? Chinese { get; init; }

    [JsonPropertyName("oversea")]
    public MethodRva? Oversea { get; init; }
}