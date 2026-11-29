// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using Ellen.Launcher.Core;
using Ellen.Launcher.Core.ExceptionService;
using Ellen.Launcher.Core.IO;
using Ellen.Launcher.Core.LifeCycle;
using Ellen.Launcher.Core.LifeCycle.InterProcess;
using Ellen.Launcher.Core.Logging;
using Ellen.Launcher.Core.Setting;
using Ellen.Launcher.Factory.Process;
using Ellen.Launcher.Service;
using Ellen.Launcher.UI.Xaml;
using Ellen.Launcher.UI.Xaml.Control.Theme;
using System.Diagnostics;
using System.IO;

namespace Ellen.Launcher;

[Service(ServiceLifetime.Singleton)]
[SuppressMessage("", "SH001", Justification = "The App must be public")]
public sealed partial class App : Application
{
    private const string ConsoleBanner = """
        ----------------------------------------------------------------
          _____                         _    _         _ 
         / ____|                       | |  | |       | |
        | (___   _ __    __ _  _ __    | |__| | _   _ | |_  __ _   ___
         \___ \ | '_ \  / _` || '_ \   |  __  || | | || __|/ _` | / _ \
         ____) || | | || (_| || |_) |_ | |  | || |_| || |_| (_| || (_) |
        |_____/ |_| |_| \__,_|| .__/(_)|_|  |_| \__,_| \__|\__,_| \___/
                              | |
                              |_|
        
        Ellen.Launcher is a open source software developed by DGP Studio.
        Copyright (C) 2022 - 2025 DGP Studio, All Rights Reserved.
        Copyright (C) 2026 SnapHutaoRemasteringProject, All Rights Reserved.
        ----------------------------------------------------------------
        """;

    private readonly IServiceProvider serviceProvider;
    private readonly IAppActivation activation;
    private readonly ILogger<App> logger;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial App(IServiceProvider serviceProvider);

    public App()
    {
        // Fuck Microsoft.
        // Publish without testing.
        throw new NotImplementedException("This constructor is only for XAML compilation.");
    }

    /// <summary>
    /// Shortcut to get the <see cref="AppOptions"/> instance.
    /// </summary>
    public partial AppOptions Options { get; }

    partial void PostConstruct(IServiceProvider serviceProvider)
    {
        ExceptionHandling.Initialize(serviceProvider, this);
    }

    [SuppressMessage("", "SA1202")]
    public new void Exit()
    {
        XamlApplicationLifetime.Exiting = true;
        // 退出取证：排查「应用自动退出」——记录调用栈到 startup-error.log
        Bootstrap.WriteStartupErrorLog(new Exception("App.Exit"), $"App.Exit{Environment.NewLine}{Environment.StackTrace}");
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateInfo("Application exiting", "Ellen"));
        // #114
        //SpinWait.SpinUntil(static () => XamlApplicationLifetime.ActivationAndInitializationCompleted);
        base.Exit();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Service.EnemyArchive.StartupProbe.Mark("onlaunched-enter");

        DebugPatchXamlDiagnosticsRemoveRootObjectFromLVT();

        try
        {
            AppActivationArguments? activatedEventArgs;

            if (RuntimeEnvironment.IsPackaged)
            {
                // Important: You must call AppNotificationManager::Default().Register
                // before calling AppInstance.GetCurrent.GetActivatedEventArgs.
                AppNotificationManager.Default.NotificationInvoked += activation.NotificationInvoked;
                AppNotificationManager.Default.Register();

                // E_INVALIDARG E_OUTOFMEMORY
                activatedEventArgs = AppInstance.GetCurrent().GetActivatedEventArgs();

                PrivateNamedPipeClient packagePipeClient = serviceProvider.GetRequiredService<PrivateNamedPipeClient>();
                if (!Bootstrap.SingleInstanceBypass() && packagePipeClient.TryRedirectActivationTo(activatedEventArgs))
                {
                    SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateInfo("Application exiting on RedirectActivationTo", "Ellen"));
                    XamlApplicationLifetime.ActivationAndInitializationCompleted = true;
                    Exit();

                    // base.Exit() may not fully terminate the process in unpackaged mode,
                    // so force exit to guarantee the new instance terminates completely.
                    SentrySdk.Flush();
                    // 退出取证：第二实例重定向后自杀（正常行为，仅用于区分退出来源）
                    Bootstrap.WriteStartupErrorLog(new Exception("RedirectExit"), "OnLaunched: 重定向到已运行实例，本实例退出");
                    Environment.Exit(0);
                    return;
                }
            }
            else
            {
                // In unpackaged mode, register toast notifications.
                // This must happen before GetActivatedEventArgs() so WASDK can
                // detect notification-based activations.
                if (TryRegisterUnpackagedNotification())
                {
                    try
                    {
                        string displayName =
#if DEBUG
                            "Ellen Launcher Dev";
#else
                            "Ellen Launcher";
#endif
                        string iconPath = System.IO.Path.Combine(AppContext.BaseDirectory, "Assets", "Logo.ico");
                        Uri iconUri = new(iconPath);

                        AppNotificationManager.Default.Register(displayName, iconUri);
                        AppNotificationManager.Default.NotificationInvoked += activation.NotificationInvoked;
                        Service.EnemyArchive.StartupProbe.Mark("notify-register-done");
                    }
                    catch
                    {
                        // Notification registration is best-effort in unpackaged mode
                    }
                }

                // In unpackaged mode, AppNotification APIs are not available.
                // AppInstance.GetCurrent() may also throw in some environments,
                // and cannot reliably distinguish Launch from Protocol activation.
                // We always check command-line args ourselves.
                Service.EnemyArchive.StartupProbe.Mark("onlaunched-notify");

                EllenActivationArguments? unpackagedArgs = TryDetectUnpackagedActivation();

                if (unpackagedArgs is not null)
                {
                    // Try to redirect activation to the already running instance
                    PrivateNamedPipeClient unpackagedPipeClient = serviceProvider.GetRequiredService<PrivateNamedPipeClient>();
                    if (!Bootstrap.SingleInstanceBypass() && unpackagedPipeClient.TryRedirectActivationTo(unpackagedArgs))
                    {
                        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateInfo("Application exiting on RedirectActivationTo", "Ellen"));
                        XamlApplicationLifetime.ActivationAndInitializationCompleted = true;
                        Exit();

                        // base.Exit() may not fully terminate the process in unpackaged mode,
                        // so force exit to guarantee the new instance terminates completely.
                        SentrySdk.Flush();
                        // 退出取证：第二实例重定向后自杀（正常行为，仅用于区分退出来源）
                        Bootstrap.WriteStartupErrorLog(new Exception("RedirectExit"), "OnLaunched: 重定向到已运行实例，本实例退出");
                        Environment.Exit(0);
                        return;
                    }

                    // Redirect failed (no running instance), activate directly
                    unpackagedArgs.IsRedirectTo = false;
                    activation.ActivateAndInitialize(unpackagedArgs);
                    return;
                }

                try
                {
                    activatedEventArgs = AppInstance.GetCurrent().GetActivatedEventArgs();
                }
                catch
                {
                    activatedEventArgs = null;
                }
            }

            if (activatedEventArgs is null)
            {
                // Fallback for unpackaged mode: treat as a simple launch
                activation.ActivateAndInitialize(new() { Kind = EllenActivationKind.Launch, LaunchActivatedArguments = string.Empty });
                return;
            }

            logger.LogInformation($"{ConsoleBanner}");

            // 界面主题已固定为深色：忽略用户保存的 ElementTheme 选项，强制以深色框架主题启动。
            FrameworkTheming.SetTheme(ThemeHelper.ElementToFramework(ElementTheme.Dark));

            // Manually invoke
            SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateInfo("Activate and Initialize", "Application"));
            activation.ActivateAndInitialize(EllenActivationArguments.FromAppActivationArguments(activatedEventArgs));
        }
        catch (Exception ex)
        {
            /* 启动期异常以前只发 Sentry（DSN 为空时等于静默），进程直接 Kill：
               表现成「双击后闪一下就没了、startup-error.log 里什么都没有」。
               必须落盘，否则只能靠猜。 */
            Bootstrap.WriteStartupErrorLog(ex, "Application.OnLaunched");

            SentrySdk.CaptureException(ex);
            SentrySdk.Flush();

            ProcessFactory.KillCurrent();
        }
    }

    /// <summary>
    /// In unpackaged mode, WASDK cannot reliably distinguish Launch from Protocol
    /// activation. Check command-line args ourselves to detect the real kind.
    /// </summary>
    private static EllenActivationArguments? TryDetectUnpackagedActivation()
    {
        string[] cmdArgs = Environment.GetCommandLineArgs();
        string? arg = cmdArgs.Length > 1 ? cmdArgs[1] : null;

        if (arg is null)
        {
            return null;
        }

        if (arg.StartsWith("hutao://", StringComparison.OrdinalIgnoreCase))
        {
            return new()
            {
                Kind = EllenActivationKind.Protocol,
                ProtocolActivatedUri = new Uri(arg),
                IsRedirectTo = true,
            };
        }

        return new()
        {
            Kind = EllenActivationKind.Launch,
            LaunchActivatedArguments = arg,
            IsRedirectTo = true,
        };
    }

    /// <summary>
    /// Create or update a Start Menu shortcut with the app's AUMID so that
    /// WASDK can register the COM toast activator in unpackaged mode.
    /// </summary>
    private static bool TryRegisterUnpackagedNotification()
    {
        // WASDK scans the user's Start Menu Programs for shortcuts to
        // associate the process with a toast activator AUMID.
        string shortcutPath = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            "Ellen.Launcher.lnk");

        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return false;
        }

        try
        {
            if (!File.Exists(shortcutPath))
            {
                string? directory = System.IO.Path.GetDirectoryName(shortcutPath);
                if (directory is not null)
                {
                    Directory.CreateDirectory(directory);
                }
            }
            else if (LocalSetting.Get(SettingKeys.IsUnpackagedNotificationRegistered, false)
                && ShortcutTargets(shortcutPath, exePath))
            {
                // 已经注册过且指向当前 exe：不再每启动重写一次（实测写快捷方式 ~55ms/次）。
                Service.EnemyArchive.StartupProbe.Mark("notify-shortcut-reused");
                return true;
            }

            Service.EnemyArchive.StartupProbe.Mark("notify-shortcut-start");

            // Always overwrite to ensure AUMID and target are up to date
            FileSystem.CreateLinkWithAppUserModelId(exePath, string.Empty, string.Empty, shortcutPath, EllenRuntime.FamilyName);
            LocalSetting.Set(SettingKeys.IsUnpackagedNotificationRegistered, true);
            Service.EnemyArchive.StartupProbe.Mark("notify-shortcut-done");
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>快捷方式是否已指向当前 exe；解析失败一律返回 false（走重写路径，宁可慢也不留坏链）。</summary>
    private static bool ShortcutTargets(string shortcutPath, string exePath)
    {
        try
        {
            string? target = FileSystem.ResolveLink(shortcutPath);
            return target is { Length: > 0 }
                && string.Equals(System.IO.Path.GetFullPath(target), System.IO.Path.GetFullPath(exePath), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    [Conditional("DEBUG")]
    private static void DebugPatchXamlDiagnosticsRemoveRootObjectFromLVT()
    {
        // Extremely dangerous patch to workaround XamlDiagnostics::RemoveRootObjectFromLVT crashing when
        // Window is closed during debugging. at LiveVisualTree.cpp line 423
        // -> if (m_visualTreeCallback && SUCCEEDED(m_visualTreeCallback.As(&xamlRootCallback)))
        // We simply fail this check to skip the rest if block.
        // As a result, Visual Studio Live Visual Tree can leave a DesktopWindowXamlSource without child.
        // But the RuntimeObject is actually closed properly.

        // If no debugger is attached, do not patch. There will be no diagnostics LVT.
        if (Debugger.IsAttached)
        {
            // 74 65            jz      short loc_8E219D
            // 48 8D 55 F0      lea     root, [rbp+50h + p] ; p
            // 48 8B CB         mov     this, rbx; this
            // E8 58 DF FF FF   call    ??$As @UIVisualTreeServiceCallback3@@@?$ComPtr @UIVisualTreeServiceCallback@@@WRL @Microsoft@@QEBAJV ?$ComPtrRef @V?$ComPtr @UIVisualTreeServiceCallback3@@@WRL @Microsoft@@@Details@12@@Z; Microsoft::WRL::ComPtr < IVisualTreeServiceCallback >::As<IVisualTreeServiceCallback3>(Microsoft::WRL::Details::ComPtrRef<Microsoft::WRL::ComPtr<IVisualTreeServiceCallback3>>)
            // 85 C0            test    eax, eax
            // 78 55            js      short loc_8E219D
            // Should be 78 xx (js near)
            Win32.MemoryUtilities.Patch("Microsoft.ui.xaml.dll", 0x0090C1D6, 2, static codes =>
            {
                // Rewrite to jmp
                codes[0] = 0xEB;
            });
        }
    }
}
