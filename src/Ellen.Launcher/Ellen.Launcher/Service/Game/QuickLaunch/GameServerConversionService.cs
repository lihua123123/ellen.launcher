// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Service.Game.FileSystem;
using Ellen.Launcher.Service.Game.Package;
using Ellen.Launcher.Service.Game.Package.Advanced;
using Ellen.Launcher.Service.Game.Scheme;
using Ellen.Launcher.Web.Hoyolab.HoyoPlay.Connect.Branch;
using Ellen.Launcher.Web.Hoyolab.HoyoPlay.Connect.ChannelSDK;
using Ellen.Launcher.Web.Hoyolab.HoyoPlay.Connect.DeprecatedFile;
using System.IO;
using System.Net.Http;

namespace Ellen.Launcher.Service.Game.QuickLaunch;

/// <summary>
/// 启动前客户端渠道转换（仅中文服官服 ↔ B服，原神 / 绝区零）。
///
/// 原神：走 HoyoPlay/Sophon 官方分支清单，切换渠道 SDK 与差异文件，再改 config.ini 的渠道字段。
/// 绝区零：B服 = 国服资源 + 官方渠道叠加层（PCGameSDK / sdk_pkg_version / BLPlatform64 登录窗），
///         随启动器内置叠加层，切换时只增删这些文件并改 config.ini；B服登录窗由 PCGamePlatform.exe 拉起。
/// 只负责让「启动游戏」落到目标服务器；账号 / 抽卡 / 便笺 / 签到等功能仍按各自渠道判断，不在本服务范围。
/// </summary>
[Service(ServiceLifetime.Singleton, typeof(IGameServerConversionService))]
public sealed partial class GameServerConversionService : IGameServerConversionService
{
    private const string ConvertFolderName = "GameConvert";
    private const string ZzzOverlayResourceRelativePath = "Resource/GameConvert/ZZZ";

    private readonly IServiceProvider serviceProvider;
    private readonly LaunchOptions launchOptions;
    private readonly ITaskContext taskContext;

    public event Action<bool, string?>? OverlayStateChanged;

    [GeneratedConstructor]
    public partial GameServerConversionService(IServiceProvider serviceProvider);

    public GameServerType GetTarget(GameLaunchKind kind)
    {
        string value = kind switch
        {
            GameLaunchKind.Genshin => launchOptions.GenshinServer.Value,
            GameLaunchKind.ZenlessZoneZero => launchOptions.ZZZServer.Value,
            _ => nameof(GameServerType.Official),
        };

        return Enum.TryParse(value, true, out GameServerType target) ? target : GameServerType.Official;
    }

    public void SetTarget(GameLaunchKind kind, GameServerType target)
    {
        string value = target.ToString();
        switch (kind)
        {
            case GameLaunchKind.Genshin:
                launchOptions.GenshinServer.Value = value;
                break;
            case GameLaunchKind.ZenlessZoneZero:
                launchOptions.ZZZServer.Value = value;
                break;
        }
    }

    public GameServerType DetectCurrent(GameLaunchKind kind, string executablePath)
    {
        string gameDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty;
        if (gameDirectory.Length == 0)
        {
            return GameServerType.Official;
        }

        Dictionary<string, string> ini = GameChannelConfig.ReadGeneral(Path.Combine(gameDirectory, GameConstants.ConfigFileName));
        ini.TryGetValue("channel", out string? channel);

        bool hasSdk = File.Exists(GetPcGameSdkPath(kind, gameDirectory));
        bool hasZzzPlatform = kind is GameLaunchKind.ZenlessZoneZero
            && File.Exists(ZzzBilibiliChannelConverter.GetPlatformPath(gameDirectory));

        return channel == "14" || hasSdk || hasZzzPlatform
            ? GameServerType.Bilibili
            : GameServerType.Official;
    }

    public string ResolveLaunchExecutable(GameLaunchKind kind, string executablePath, GameServerType target)
    {
        // B服登录窗（PCGamePlatform.exe）由游戏本体加载 PCGameSDK.dll 后通过 IPC 拉起并传入渠道上下文；
        // 直接启动 PCGamePlatform.exe 会因缺少 IPC 在十几秒后静默退出。所以这里始终启动游戏本体。
        return executablePath;
    }

    public async ValueTask<GameServerConvertResult> EnsureServerAsync(
        GameLaunchKind kind,
        string executablePath,
        GameServerType target,
        IProgress<GameServerConvertProgress>? progress = null,
        CancellationToken token = default)
    {
        string gameDirectory = Path.GetDirectoryName(executablePath) ?? string.Empty;
        if (gameDirectory.Length == 0 || !Directory.Exists(gameDirectory))
        {
            return new(false, false, GameServerType.Official, "游戏目录不存在");
        }

        GameServerType current = DetectCurrent(kind, executablePath);
        if (IsReadyForTarget(kind, gameDirectory, target))
        {
            return new(true, false, current);
        }

        try
        {
            switch (kind)
            {
                case GameLaunchKind.Genshin:
                    await ConvertGenshinAsync(gameDirectory, executablePath, current, target, progress, token).ConfigureAwait(false);
                    break;
                case GameLaunchKind.ZenlessZoneZero:
                    await Task.Run(() => ConvertZenelessZoneZero(gameDirectory, target, progress, token), token).ConfigureAwait(false);
                    break;
                default:
                    return new(false, false, current, "不支持的游戏");
            }

            GameServerType after = DetectCurrent(kind, executablePath);
            return IsReadyForTarget(kind, gameDirectory, target)
                ? new(true, true, after)
                : new(false, true, after, "转换后校验未通过（渠道文件或 config.ini 未落到目标服务器）");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, false, DetectCurrent(kind, executablePath), ex.Message);
        }
    }

    private static bool IsReadyForTarget(GameLaunchKind kind, string gameDirectory, GameServerType target)
    {
        if (kind is GameLaunchKind.ZenlessZoneZero)
        {
            return ZzzBilibiliChannelConverter.IsConverted(gameDirectory, target);
        }

        Dictionary<string, string> ini = GameChannelConfig.ReadGeneral(Path.Combine(gameDirectory, GameConstants.ConfigFileName));
        ini.TryGetValue("channel", out string? channel);
        bool hasSdk = File.Exists(GetPcGameSdkPath(kind, gameDirectory));

        if (target is GameServerType.Bilibili)
        {
            return channel == "14" && hasSdk;
        }

        return channel == "1" && !hasSdk;
    }

    /* ===================== 原神：HoyoPlay Sophon 渠道转换 ===================== */

    private async ValueTask ConvertGenshinAsync(
        string gameDirectory,
        string executablePath,
        GameServerType current,
        GameServerType target,
        IProgress<GameServerConvertProgress>? progress,
        CancellationToken token)
    {
        progress?.Report(new("正在查询原神渠道清单…"));

        await taskContext.SwitchToMainThreadAsync();
        _ = launchOptions.PerformGamePathEntrySynchronization(executablePath);
        await taskContext.SwitchToBackgroundAsync();

        const string LockTrace = $"{nameof(GameServerConversionService)}.{nameof(ConvertGenshinAsync)}";
        if (launchOptions.TryGetGameFileSystem(LockTrace, out IGameFileSystem? fileSystem) is not GameFileSystemErrorKind.None
            || fileSystem is null)
        {
            throw new InvalidOperationException("无法访问原神游戏目录（路径未设置或被占用）");
        }

        using (fileSystem)
        {
            LaunchScheme currentScheme = current is GameServerType.Bilibili
                ? new LaunchSchemeBilibili(SubChannelType.Default)
                : new LaunchSchemeChinese(ChannelType.Official, SubChannelType.Official);
            LaunchScheme targetScheme = target is GameServerType.Bilibili
                ? new LaunchSchemeBilibili(SubChannelType.Default)
                : new LaunchSchemeChinese(ChannelType.Official, SubChannelType.Official);

            IHoyoPlayService hoyoPlay = serviceProvider.GetRequiredService<IHoyoPlayService>();
            if (await hoyoPlay.TryGetBranchesAsync(currentScheme).ConfigureAwait(false) is not (true, { } currentBranches))
            {
                throw new InvalidOperationException("获取当前渠道分支清单失败，请检查网络后重试");
            }

            if (await hoyoPlay.TryGetBranchesAsync(targetScheme).ConfigureAwait(false) is not (true, { } targetBranches))
            {
                throw new InvalidOperationException("获取目标渠道分支清单失败，请检查网络后重试");
            }

            if (await hoyoPlay.TryGetChannelSDKsAsync(targetScheme).ConfigureAwait(false) is not (true, { } channelSdks))
            {
                throw new InvalidOperationException("获取目标渠道 SDK 清单失败，请检查网络后重试");
            }

            if (await hoyoPlay.TryGetDeprecatedFileConfigurationsAsync(targetScheme).ConfigureAwait(false) is not (true, { } deprecatedFileConfigs))
            {
                throw new InvalidOperationException("获取目标渠道废弃文件清单失败，请检查网络后重试");
            }

            IHttpClientFactory httpClientFactory = serviceProvider.GetRequiredService<IHttpClientFactory>();
            using HttpClient httpClient = httpClientFactory.CreateClient(GamePackageService.HttpClientName);

            progress?.Report(new(target is GameServerType.Bilibili ? "正在下载/替换 B服渠道组件…" : "正在恢复官服组件…"));
            PackageConverterContext converterContext = new(currentScheme, targetScheme, fileSystem)
            {
                HttpClient = httpClient,
                Progress = new Progress<PackageConvertStatus>(status =>
                {
                    double? percent = status.IsIndeterminate ? null : Math.Clamp(status.Percent * 100, 0, 100);
                    progress?.Report(new(string.IsNullOrEmpty(status.Description) ? status.Name : $"{status.Name} ({status.Description})", percent));
                }),
                CurrentBranch = currentBranches.GetMainBranch(currentScheme.GameId),
                TargetBranch = targetBranches.GetMainBranch(targetScheme.GameId),
                Token = token,
            };

            IPackageConverter packageConverter = serviceProvider.GetRequiredService<IPackageConverter>();
            if (!await packageConverter.EnsureGameResourceAsync(converterContext).ConfigureAwait(false))
            {
                throw new InvalidOperationException("游戏资源转换失败");
            }

            progress?.Report(new(target is GameServerType.Bilibili ? "正在安装 B服 SDK…" : "正在清理 B服 SDK…"));
            PackageConverterDeprecationContext deprecationContext = new(
                httpClient,
                fileSystem,
                channelSdks.GameChannelSDKs?.SingleOrDefault(),
                deprecatedFileConfigs.DeprecatedFileConfigurations?.SingleOrDefault(),
                token);
            await packageConverter.EnsureDeprecatedFilesAndSDKAsync(deprecationContext).ConfigureAwait(false);

            progress?.Report(new("正在写入渠道配置…"));
            ApplyGenshinConfig(gameDirectory, current, target);
        }
    }

    private static void ApplyGenshinConfig(string gameDirectory, GameServerType current, GameServerType target)
    {
        string configPath = Path.Combine(gameDirectory, GameConstants.ConfigFileName);
        string snapshotPath = Path.Combine(GetConvertFolder(GameLaunchKind.Genshin), "official-config.json");

        if (target is GameServerType.Bilibili)
        {
            GameChannelConfig.SaveOfficialSnapshotIfOfficial(configPath, snapshotPath, current is GameServerType.Official);
            GameChannelConfig.Patch(configPath, new Dictionary<string, string?>
            {
                ["channel"] = "14",
                ["sub_channel"] = "0",
                ["cps"] = "bilibili",
                ["game_biz"] = "hk4e_cn",
            });
            return;
        }

        Dictionary<string, string> restored = GameChannelConfig.LoadOfficialWithDefaults(snapshotPath, new Dictionary<string, string>
        {
            ["channel"] = "1",
            ["sub_channel"] = "1",
            ["cps"] = "hyp_mihoyo",
            ["game_biz"] = "hk4e_cn",
        });
        GameChannelConfig.Patch(configPath, new Dictionary<string, string?>
        {
            ["channel"] = restored["channel"],
            ["sub_channel"] = restored["sub_channel"],
            ["cps"] = restored["cps"],
            ["game_biz"] = restored["game_biz"],
            ["uapc"] = null,
        });
    }

    /* ===================== 绝区零：B服渠道叠加层 ===================== */

    public void ShowConversionOverlay(GameServerType target)
    {
        string shortName = target is GameServerType.Bilibili ? "B" : "官";
        OverlayStateChanged?.Invoke(true, SH.FormatViewCardLaunchGameConvertingOverlay(shortName));
    }

    public void HideConversionOverlay()
    {
        OverlayStateChanged?.Invoke(false, null);
    }

    private static void ConvertZenelessZoneZero(
        string gameDirectory,
        GameServerType target,
        IProgress<GameServerConvertProgress>? progress,
        CancellationToken token)
    {
        string resourceDirectory = InstalledLocation.GetAbsolutePath(ZzzOverlayResourceRelativePath);
        string convertFolder = GetConvertFolder(GameLaunchKind.ZenlessZoneZero);
        string cacheRoot = Path.Combine(convertFolder, "Bilibili");
        ZzzBilibiliChannelConverter.Convert(
            gameDirectory,
            target,
            resourceDirectory,
            cacheRoot,
            (text, percent) => progress?.Report(new(text, percent)),
            token);
    }

    /* ===================== 路径工具 ===================== */

    private static string GetPcGameSdkPath(GameLaunchKind kind, string gameDirectory)
    {
        return kind is GameLaunchKind.ZenlessZoneZero
            ? ZzzBilibiliChannelConverter.GetPcGameSdkPath(gameDirectory)
            : Path.Combine(gameDirectory, GameConstants.PCGameSDKFilePath);
    }

    private static string GetConvertFolder(GameLaunchKind kind)
    {
        string directory = Path.Combine(EllenRuntime.GetDataServerCacheDirectory(), ConvertFolderName, kind.ToString());
        Directory.CreateDirectory(directory);
        return directory;
    }
}
