// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.ExceptionService;
using System.Diagnostics;

namespace Ellen.Launcher.Core.Commands;

/// <summary>
/// 命令执行的统一兜底：由源生成器生成的所有 <c>[Command]</c> 都经由这里调用。
/// 取消静默结束；其余未捕获异常记录日志并弹错误提示条，不再冒泡到全局未处理异常流程。
/// </summary>
public static class CommandGuard
{
    [StackTraceHidden]
    public static async Task RunAsync(Func<Task> action, string commandName, object? owner)
    {
        try
        {
            Task task = action();
            if (task is not null)
            {
                await task;
            }
        }
        catch (OperationCanceledException)
        {
            // 页面卸载 / 用户取消：静默结束。
        }
        catch (Exception ex)
        {
            ExceptionHandling.ReportCommandFailure(ex, commandName, owner);
        }
    }

    [StackTraceHidden]
    public static async Task RunAsync<T>(Func<T?, Task> action, T? parameter, string commandName, object? owner)
    {
        try
        {
            Task task = action(parameter);
            if (task is not null)
            {
                await task;
            }
        }
        catch (OperationCanceledException)
        {
            // 页面卸载 / 用户取消：静默结束。
        }
        catch (Exception ex)
        {
            ExceptionHandling.ReportCommandFailure(ex, commandName, owner);
        }
    }

    [StackTraceHidden]
    public static void Run(Action action, string commandName, object? owner)
    {
        try
        {
            action();
        }
        catch (OperationCanceledException)
        {
            // 页面卸载 / 用户取消：静默结束。
        }
        catch (Exception ex)
        {
            ExceptionHandling.ReportCommandFailure(ex, commandName, owner);
        }
    }

    [StackTraceHidden]
    public static void Run<T>(Action<T?> action, T? parameter, string commandName, object? owner)
    {
        try
        {
            action(parameter);
        }
        catch (OperationCanceledException)
        {
            // 页面卸载 / 用户取消：静默结束。
        }
        catch (Exception ex)
        {
            ExceptionHandling.ReportCommandFailure(ex, commandName, owner);
        }
    }
}
