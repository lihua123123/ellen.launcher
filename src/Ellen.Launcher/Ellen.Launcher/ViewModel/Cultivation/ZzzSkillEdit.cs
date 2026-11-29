// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.ViewModel.Cultivation;

/// <summary>绝区零条目翻面编辑行：名称 + 当前/目标（NumberBox 双向绑定，保存时读回）。</summary>
public sealed class ZzzSkillEdit(string name, uint from, uint to, uint max)
{
    public string Name { get; } = name;

    public uint Max { get; } = max;

    public double From { get; set; } = from;

    public double To { get; set; } = to;
}
