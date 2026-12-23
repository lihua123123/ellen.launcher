// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core;
using Ellen.Launcher.Core.DependencyInjection.Abstraction;
using Ellen.Launcher.Core.Diagnostics;
using Ellen.Launcher.Factory.Process;
using Ellen.Launcher.Service.Notification;
using Ellen.Launcher.Service.User;
using Ellen.Launcher.Win32.Foundation;
using Ellen.Launcher.Web.Hoyolab.Passport;
using Ellen.Launcher.Web.Response;
using System.IO;
using BindingUser = Ellen.Launcher.ViewModel.User.User;

namespace Ellen.Launcher.Service.Game.QuickLaunch;

[Service(ServiceLifetime.Singleton, typeof(IGameLaunchService))]
public sealed partial class GameLaunchService : IGameLaunchService
{
    private readonly IServiceProvider serviceProvider;
    private readonly IGameInstallationLocator installationLocator;
    private readonly IGameRegistrySessionService registrySession;
    private readonly IGameServerConversionService serverConversion;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;

    /// <summary>
    /// 票据创建失败只提示一次，避免每次启动都弹提示。
    /// </summary>
    private static int hasWarnedAuthTicketFailure;

    private static bool userHasWarnedLoginFailureOnce()
    {
        return Interlocked.CompareExchange(ref hasWarnedAuthTicketFailure, 1, 0) is 0;
    }

    [GeneratedConstructor]
    public partial GameLaunchService(IServiceProvider serviceProvider);

    public ValueTask<GameInstallation> GetInstallationAsync(GameLaunchKind kind, CancellationToken token = default)
    {
        return installationLocator.LocateAsync(kind, token);
    }

    public bool IsRunning(GameLaunchKind kind)
    {
        return kind switch
        {
            GameLaunchKind.Genshin => ProcessFactory.IsRunning([GameConstants.YuanShenProcessName, GameConstants.GenshinImpactProcessName], out _),
            GameLaunchKind.ZenlessZoneZero => ProcessFactory.IsRunning([GameConstants.ZenlessZoneZeroProcessName, "PCGamePlatform"], out _),
            _ => false,
        };
    }

    public async ValueTask<GameLaunchResult> LaunchAsync(GameLaunchKind kind, CancellationToken token = default)
    {
        GameInstallation installation = await installationLocator.LocateAsync(kind, token).ConfigureAwait(false);
        if (!installation.IsInstalled)
        {
            return new(GameLaunchOutcome.NotInstalled);
        }

        if (IsRunning(kind))
        {
            return new(GameLaunchOutcome.AlreadyRunning);
        }

        string executablePath = installation.ExecutablePath!;
        string workingDirectory = installation.InstallDirectory!;
        GameServerType target = serverConversion.GetTarget(kind);

        // 启动前渠道转换：只做「官服 ↔ B服」的客户端文件/配置转换，账号等功能仍按渠道各自判断。
        // 已经就绪时 EnsureServerAsync 直接返回（不触碰磁盘/网络），不会弹出遮罩。
        bool overlayRequested = false;
        InlineProgress<GameServerConvertProgress> convertProgress = new((_) =>
        {
            if (!overlayRequested)
            {
                overlayRequested = true;
                taskContext.InvokeOnMainThread(() => serverConversion.ShowConversionOverlay(target));
            }
        });
        GameServerConvertResult converted = await serverConversion
            .EnsureServerAsync(kind, executablePath, target, convertProgress, token)
            .ConfigureAwait(false);

        if (overlayRequested)
        {
            // 转换完成（或失败）后先把遮罩停留一小会儿再收起，随后才拉起游戏。
            await Task.Delay(250).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
            serverConversion.HideConversionOverlay();
        }

        if (!converted.Ok)
        {
            return new(GameLaunchOutcome.Failed, SH.FormatViewCardLaunchGameServerConvertFailed(GetServerDisplayName(target), converted.Message ?? string.Empty));
        }

        if (converted.Converted)
        {
            await taskContext.SwitchToMainThreadAsync();
            messenger.Send(InfoBarMessage.Success(SH.FormatViewCardLaunchGameServerConverted(GetServerDisplayName(target))));
            await taskContext.SwitchToBackgroundAsync();
        }

        string launchExecutable = serverConversion.ResolveLaunchExecutable(kind, executablePath, target);
        if (!File.Exists(launchExecutable))
        {
            return new(GameLaunchOutcome.Failed, $"找不到可执行文件：{launchExecutable}");
        }

        // B服使用 B站账号体系：不使用米游社账号快照 / login_auth_ticket，也不改注册表登录态。
        string? authTicket = null;
        if (target is GameServerType.Official)
        {
            BindingUser? currentUser = await GetCurrentUserAsync().ConfigureAwait(false);

            // 和 Starward 一样：游戏登录态存在注册表里，启动前把「当前选中的账号」的快照写回注册表，
            // 游戏就会直接登录这个账号；本机还没有该账号快照时退回通行证登录票据（login_auth_ticket）。
            string? loginError;
            (authTicket, loginError) = await ResolveLoginAsync(kind, currentUser, token).ConfigureAwait(false);
            if (!string.IsNullOrEmpty(loginError)
                && userHasWarnedLoginFailureOnce())
            {
                await taskContext.SwitchToMainThreadAsync();
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelLaunchGameCreateAuthTicketFailed, loginError));
                await taskContext.SwitchToBackgroundAsync();
            }
        }

        // B服同样启动游戏本体：绝区零会由内置 PCGameSDK 拉起 B站登录窗，原神走 B站渠道 SDK。
        string arguments = BuildArguments(authTicket);

        try
        {
            await taskContext.SwitchToBackgroundAsync();
            using (IProcess process = ProcessFactory.CreateDirect(arguments, launchExecutable, workingDirectory))
            {
                process.Start();
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is (int)WIN32_ERROR.ERROR_ELEVATION_REQUIRED)
        {
            // 《原神》《绝区零》的可执行文件清单里声明了 requireAdministrator（反作弊驱动需要），
            // 启动器不是管理员时 CreateProcess 会直接失败（ERROR_ELEVATION_REQUIRED）。
            // 退回 ShellExecute + runas，让 UAC 只提权游戏本身 —— Starward 也是这样做的。
            return await LaunchElevatedAsync(kind, arguments, launchExecutable, workingDirectory).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new(GameLaunchOutcome.Failed, ex.Message);
        }

        await NotifyGameStartedAsync(kind).ConfigureAwait(false);
        return new(GameLaunchOutcome.Started);
    }

    private static string GetServerDisplayName(GameServerType server)
    {
        return server is GameServerType.Bilibili ? SH.ViewCardLaunchGameServerBilibili : SH.ViewCardLaunchGameServerOfficial;
    }

    private async ValueTask<GameLaunchResult> LaunchElevatedAsync(GameLaunchKind kind, string arguments, string executablePath, string workingDirectory)
    {
        try
        {
            using (IProcess process = ProcessFactory.CreateUsingShellExecuteRunAs(arguments, executablePath, workingDirectory))
            {
                process.Start();
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode is (int)WIN32_ERROR.ERROR_CANCELLED)
        {
            return new(GameLaunchOutcome.Failed, SH.ViewCardLaunchGameElevationCancelled);
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new(GameLaunchOutcome.Failed, ex.Message);
        }

        await NotifyGameStartedAsync(kind).ConfigureAwait(false);
        return new(GameLaunchOutcome.Started);
    }

    private async ValueTask NotifyGameStartedAsync(GameLaunchKind kind)
    {
        if (kind is GameLaunchKind.Genshin)
        {
            await taskContext.SwitchToMainThreadAsync();
            GameLifeCycle.IsGameRunningProperty.Value = true;
        }
    }

    /// <summary>
    /// 只构造「全屏 + 当前账号登录」需要的参数。
    /// 分辨率与窗口模式参数一律不传：一旦每次启动都传 -screen-width/-screen-height/-popupwindow，
    /// 游戏会持续按启动器给的尺寸锁定窗口，游戏内修改分辨率和窗口模式也不会生效。
    /// </summary>
    private static string BuildArguments(string? authTicket)
    {
        CommandLineBuilder builder = new();

        builder.Append("-screen-fullscreen", 1);

        // 登录票据：用当前账号登录的凭据
        builder.AppendIf(!string.IsNullOrEmpty(authTicket), "login_auth_ticket", authTicket, CommandLineArgumentPrefix.Equal);

        return builder.ToString().Trim();
    }

    /// <summary>
    /// 决定用哪种方式让游戏登录「当前账号」：先用注册表快照切换，失败再用通行证登录票据。
    /// </summary>
    private async ValueTask<(string? Ticket, string? Error)> ResolveLoginAsync(GameLaunchKind kind, BindingUser? user, CancellationToken token)
    {
        if (user is null)
        {
            return (null, null);
        }

        if (TrySwitchRegistrySession(kind, user))
        {
            return (null, null);
        }

        (string? ticket, string? error) = await TryCreateAuthTicketAsync(kind, user, token).ConfigureAwait(false);
        return ticket is null ? (null, error ?? SH.ViewCardLaunchGameAccountNotSaved) : (ticket, null);
    }

    /// <summary>
    /// 读取注册表里当前的登录账号做一次快照，然后把目标账号的快照写回去。
    /// </summary>
    private bool TrySwitchRegistrySession(GameLaunchKind kind, BindingUser user)
    {
        registrySession.Capture(kind, user.IsOversea);

        string? mid = user.Entity.Mid;
        return !string.IsNullOrEmpty(mid) && registrySession.TryApply(kind, user.IsOversea, mid);
    }

    private async ValueTask<BindingUser?> GetCurrentUserAsync()
    {
        using IServiceScope scope = serviceProvider.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IUserService>().GetCurrentUserAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// 为当前米游社账号申请指定游戏的登录票据，失败时返回错误信息但仍然允许正常启动。
    /// </summary>
    private async ValueTask<(string? Ticket, string? Error)> TryCreateAuthTicketAsync(GameLaunchKind kind, BindingUser currentUser, CancellationToken token)
    {
        try
        {
            if (currentUser.SToken is null)
            {
                return (null, SH.ViewModelLaunchGameCreateAuthTicketFailed);
            }

            string gameBiz = (kind, currentUser.IsOversea) switch
            {
                (GameLaunchKind.Genshin, false) => "hk4e_cn",
                (GameLaunchKind.Genshin, true) => "hk4e_global",
                (GameLaunchKind.ZenlessZoneZero, false) => "nap_cn",
                _ => "nap_global",
            };

            using IServiceScope scope = serviceProvider.CreateScope();
            IHoyoPlayPassportClient client = scope.ServiceProvider
                .GetRequiredService<IOverseaSupportFactory<IHoyoPlayPassportClient>>()
                .Create(currentUser.IsOversea);

            Response<AuthTicketWrapper> response = await client
                .CreateAuthTicketAsync(currentUser.Entity, gameBiz, token)
                .ConfigureAwait(false);

            if (ResponseValidator.TryValidateWithoutUINotification(response, out AuthTicketWrapper? wrapper)
                && !string.IsNullOrEmpty(wrapper.Ticket))
            {
                return (wrapper.Ticket, null);
            }

            return (null, response.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            SentrySdk.CaptureException(ex);
            return (null, ex.Message);
        }
    }

    private sealed class InlineProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value)
        {
            handler(value);
        }
    }
}
