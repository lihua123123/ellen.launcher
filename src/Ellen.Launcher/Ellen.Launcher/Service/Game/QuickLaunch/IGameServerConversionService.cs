// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Game.QuickLaunch;

public interface IGameServerConversionService
{
    /// <summary>
    /// 读取用户在首页为某个游戏选择的目标服务器。
    /// </summary>
    GameServerType GetTarget(GameLaunchKind kind);

    void SetTarget(GameLaunchKind kind, GameServerType target);

    /// <summary>
    /// 根据游戏目录的 config.ini / 渠道文件判断当前客户端属于官服还是 B服。
    /// </summary>
    GameServerType DetectCurrent(GameLaunchKind kind, string executablePath);

    /// <summary>
    /// 若客户端与目标服务器不一致则执行转换；一致时直接返回。
    /// 转换完成后，启动器可继续按目标服务器启动游戏。
    /// </summary>
    ValueTask<GameServerConvertResult> EnsureServerAsync(
        GameLaunchKind kind,
        string executablePath,
        GameServerType target,
        IProgress<GameServerConvertProgress>? progress = null,
        CancellationToken token = default);

    /// <summary>
    /// 目标服务器实际要启动的可执行文件（官服 / B服 均启动游戏本体，B服登录窗由游戏自身拉起）。
    /// </summary>
    string ResolveLaunchExecutable(GameLaunchKind kind, string executablePath, GameServerType target);

    /// <summary>
    /// 转换遮罩状态变化：(是否显示, 遮罩文字)。由主窗口订阅并展示全窗口遮罩。
    /// </summary>
    event Action<bool, string?>? OverlayStateChanged;

    void ShowConversionOverlay(GameServerType target);

    void HideConversionOverlay();
}
