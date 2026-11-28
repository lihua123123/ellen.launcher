// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Windows.AppNotifications;
using Ellen.Launcher.Core;
using Ellen.Launcher.Core.LifeCycle.InterProcess;
using Ellen.Launcher.Core.LifeCycle.InterProcess.Model;
using System.Diagnostics;

namespace Ellen.Launcher.Service.Notification;

[Service(ServiceLifetime.Singleton, typeof(IToastNotificationService))]
public sealed partial class ToastNotificationService : IToastNotificationService
{
    public void Show(string rawXml, bool suppressDisplay = false)
    {
        if (EllenRuntime.IsProcessElevated)
        {
            Task.Run(() => LaunchToastHelper(rawXml, suppressDisplay)).SafeForget();
        }
        else
        {
            AppNotification notification = new(rawXml);
            notification.SuppressDisplay = suppressDisplay;
            AppNotificationManager.Default.Show(notification);
        }
    }

    public void ShowText(string text)
    {
        string encoded = System.Net.WebUtility.HtmlEncode(text);
        string rawXml = $"""<toast><visual><binding template="ToastGeneric"><text>{encoded}</text></binding></visual></toast>""";
        Show(rawXml);
    }

    private static void LaunchToastHelper(string rawXml, bool suppressDisplay)
    {
        string? exePath = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exePath))
        {
            return;
        }

        try
        {
            ToastNotificationRequest request = new(rawXml, suppressDisplay);
            using ToastNotificationPipeServer pipeServer = new();

            // 经 explorer.exe 降权启动 helper。命令行只能带 exe 路径这一个参数：
            // explorer 会把多余的参数当作第二个要打开的位置，解析失败时直接打开
            // 「文档」文件夹（用户可见 bug）。helper 模式改由 ToastHelperMarker 传递。
            ToastHelperMarker.Mark();
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "explorer.exe",
                    Arguments = $"\"{exePath}\"",
                    UseShellExecute = true,
                });

                pipeServer.TrySendRequest(request);
            }
            finally
            {
                ToastHelperMarker.Clear();
            }
        }
        catch
        {
            // Fire-and-forget: silently ignore if helper fails
        }
    }
}
