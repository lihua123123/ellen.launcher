// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Service.Notification;
using Microsoft.EntityFrameworkCore;
using Microsoft.UI.Xaml;
using Ellen.Launcher.Factory.Process;
using Ellen.Launcher.Win32;
using System.Data.Common;
using System.Diagnostics;
using System.Runtime.CompilerServices;

namespace Ellen.Launcher.Core.ExceptionService;

[Service(ServiceLifetime.Singleton)]
public sealed partial class ExceptionHandling
{
    private readonly ILogger<ExceptionHandling> logger;

    [GeneratedConstructor]
    public partial ExceptionHandling(IServiceProvider serviceProvider);

    private static IServiceProvider? services;
    private static long lastUnhandledNotificationTick;
    private static string? lastUnhandledNotificationKey;

    public static void Initialize(IServiceProvider serviceProvider, Application app)
    {
        services = serviceProvider;
        serviceProvider.GetRequiredService<ExceptionHandling>().Attach(app);
    }

    /// <summary>
    /// 命令（<see cref="Commands.CommandGuard"/>）里未捕获的异常：记录日志/上报并弹错误提示条，应用继续运行。
    /// </summary>
    public static void ReportCommandFailure(Exception exception, string commandName, object? owner)
    {
        string source = owner is null
            ? $"Command.{commandName}"
            : $"Command.{owner.GetType().Name}.{commandName}";

        try
        {
            Bootstrap.WriteStartupErrorLog(exception, source);
            exception.SetSentryMechanism("Ellen.CommandGuard", handled: true);
            SentrySdk.CaptureException(exception);
        }
        catch
        {
            // 记录失败绝不影响后续提示。
        }

        ShowNonFatalError(exception);
    }

    /// <summary>
    /// Kill the current process if the exception is or has a DbException.
    /// As this method does not throw, it should only be used in catch blocks
    /// </summary>
    /// <param name="exception">Incoming exception</param>
    /// <returns>Unwrapped DbException or original exception</returns>
    [StackTraceHidden]
    public static Exception KillProcessOnDbExceptionNoThrow(Exception exception)
    {
        return exception switch
        {
            DbException dbException => KillProcessOnDbException(dbException),
            DbUpdateException { InnerException: DbException dbException2 } => KillProcessOnDbException(dbException2),
            _ => exception,
        };
    }

    [StackTraceHidden]
    private static DbException KillProcessOnDbException(DbException exception)
    {
        EllenNative.Instance.ShowErrorMessage("Warning | 警告", exception.Message);
        ProcessFactory.KillCurrent();
        return exception;
    }

    private static void OnAppUnhandledException(object? sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        Exception? exception = e.Exception;

        if (exception is null)
        {
            return;
        }

        // Record the failure before any handling path can fail on its own.
        Bootstrap.WriteStartupErrorLog(exception, "Application.UnhandledException");
        // W2-1：UI 异常可能被 Handled 恢复，单独计数（UiExceptionCount），不计入致命 CrashCount。
        Bootstrap.RecordCrash("Application.UnhandledException", fatal: false);

        if (XamlApplicationLifetime.Exiting || XamlApplicationLifetime.Exited)
        {
            return;
        }

        // 数据库异常无法保证数据一致性：沿用原逻辑，提示后退出进程。
        if (TryGetFatalDatabaseException(exception, out DbException? dbException))
        {
            e.Handled = true;
            KillProcessOnDbExceptionNoThrow(dbException);
            return;
        }

        // 其余 UI 异常一律按可恢复处理：记录 + 提示条，不结束进程、不弹关闭即退出的异常报告窗。
        e.Handled = true;

        try
        {
            exception.SetSentryMechanism("Microsoft.UI.Xaml.UnhandledException", handled: true);
            SentrySdk.CaptureException(exception, scope =>
            {
                if (ExceptionAttachment.TryGetAttachment(exception, out SentryAttachment? attachment))
                {
                    scope.AddAttachment(attachment);
                }
            });
        }
        catch
        {
            // 遥测失败不影响恢复。
        }

        ShowUnhandledErrorThrottled(exception);
    }

    private static bool TryGetFatalDatabaseException(Exception exception, [NotNullWhen(true)] out DbException? dbException)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is DbException found)
            {
                dbException = found;
                return true;
            }
        }

        dbException = null;
        return false;
    }

    private static void ShowUnhandledErrorThrottled(Exception exception)
    {
        // 同一异常在 3 秒内反复触发（例如布局/绑定循环）只提示一次，避免刷屏。
        string key = $"{exception.GetType().FullName}:{exception.Message}";
        long now = Environment.TickCount64;
        if (key == lastUnhandledNotificationKey && now - lastUnhandledNotificationTick < 3000)
        {
            return;
        }

        lastUnhandledNotificationKey = key;
        lastUnhandledNotificationTick = now;
        ShowNonFatalError(exception);
    }

    private static void ShowNonFatalError(Exception exception)
    {
        try
        {
            IServiceProvider provider = services ?? Ioc.Default;
            if (provider.GetService(typeof(IMessenger)) is IMessenger messenger)
            {
                messenger.Send(InfoBarMessage.Error(exception));
            }
        }
        catch
        {
            // 提示本身失败不能再抛出。
        }
    }

    private void Attach(Application app)
    {
        app.UnhandledException += OnAppUnhandledException;
        ConfigureDebugSettings(app);
    }

    [Conditional("DEBUG")]
    private void ConfigureDebugSettings(Application app)
    {
        app.DebugSettings.FailFastOnErrors = false;

        app.DebugSettings.IsBindingTracingEnabled = true;
        app.DebugSettings.BindingFailed += OnXamlBindingFailed;

        app.DebugSettings.IsXamlResourceReferenceTracingEnabled = true;
        app.DebugSettings.XamlResourceReferenceFailed += OnXamlResourceReferenceFailed;

        app.DebugSettings.LayoutCycleTracingLevel = LayoutCycleTracingLevel.High;
        app.DebugSettings.LayoutCycleDebugBreakLevel = LayoutCycleDebugBreakLevel.High;
    }

    private void OnXamlBindingFailed(object? sender, BindingFailedEventArgs e)
    {
        logger.LogCritical("XAML Binding Failed:{Message}", e.Message);
    }

    private void OnXamlResourceReferenceFailed(DebugSettings sender, XamlResourceReferenceFailedEventArgs e)
    {
        logger.LogCritical("XAML Resource Reference Failed:{Message}", e.Message);
    }
}