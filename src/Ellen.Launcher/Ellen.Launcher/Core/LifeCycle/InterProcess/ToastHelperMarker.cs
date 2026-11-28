// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Globalization;
using System.IO;

namespace Ellen.Launcher.Core.LifeCycle.InterProcess;

/// <summary>
/// Toast helper 模式的跨进程标记：提权主进程在用 explorer.exe 降权拉起 helper 前
/// 写入，helper 进程启动时探测并消费。
/// 模式不能用命令行参数传：explorer.exe 会把多余的参数当作第二个要打开的位置，
/// 解析失败时直接打开「文档」文件夹（用户可见 bug）。
/// </summary>
public static class ToastHelperMarker
{
    /// <summary>标记有效期：超时视为崩溃残留，不再进入 helper 探测。</summary>
    private const long FreshnessMs = 15_000;

    private static string FilePath => Path.Combine(Path.GetTempPath(), "EllenLauncher.ToastHelper.flag");

    public static void Mark()
    {
        try
        {
            File.WriteAllText(FilePath, Environment.TickCount64.ToString(CultureInfo.InvariantCulture));
        }
        catch
        {
            // 标记写不进去时 helper 探测不到，toast 退化为静默失败，与原有失败模式一致。
        }
    }

    public static bool IsPending()
    {
        try
        {
            string content = File.ReadAllText(FilePath);
            return Math.Abs(Environment.TickCount64 - long.Parse(content, CultureInfo.InvariantCulture)) < FreshnessMs;
        }
        catch
        {
            return false;
        }
    }

    public static void Clear()
    {
        try
        {
            File.Delete(FilePath);
        }
        catch
        {
            // 删除失败只影响下一次探测的多等 100ms，不影响功能。
        }
    }
}
