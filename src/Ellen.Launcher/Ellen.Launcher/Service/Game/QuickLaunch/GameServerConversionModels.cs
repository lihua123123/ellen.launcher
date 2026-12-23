// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Game.QuickLaunch;

/// <summary>
/// 启动目标服务器：官服 / B服（Bilibili 渠道服）。
/// 仅中文区服支持两者互转；国际服不在此功能范围内。
/// </summary>
public enum GameServerType
{
    Official,
    Bilibili,
}

public sealed record GameServerConvertProgress(string Text, double? Percent = null);

public sealed record GameServerConvertResult(bool Ok, bool Converted, GameServerType Current, string? Message = null);
