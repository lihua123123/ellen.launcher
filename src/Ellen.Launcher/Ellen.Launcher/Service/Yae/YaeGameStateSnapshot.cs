// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Win32;

namespace Ellen.Launcher.Service.Yae;

/// <summary>
/// Embedded Yae 以 800×450 窗口启动游戏提取数据，游戏会把窗口设置写回 Unity PlayerPrefs 注册表，
/// 同时启动时可能切换 MIHOYOSDK 登录态。在 Yae 调用前快照、结束后恢复，避免污染用户原有的显示设置与登录账号。
/// </summary>
internal sealed class YaeGameStateSnapshot : IDisposable
{
    private const string ChineseSubKey = @"Software\miHoYo\原神";
    private const string OverseaSubKey = @"Software\miHoYo\Genshin Impact";
    private const string SdkChineseValueName = "MIHOYOSDK_ADL_PROD_CN_h3123967166";
    private const string SdkOverseaValueName = "MIHOYOSDK_ADL_PROD_OVERSEA_h1158948810";
    private const string DisplayValuePrefix1 = "Screenmanager";
    private const string DisplayValuePrefix2 = "UnitySelectMonitor";

    private readonly string fullKeyName;
    private readonly string sdkValueName;
    private readonly Dictionary<string, SavedRegistryValue> savedValues = [];
    private bool restored;

    private YaeGameStateSnapshot(bool isOversea)
    {
        string subKey = isOversea ? OverseaSubKey : ChineseSubKey;
        fullKeyName = @"HKEY_CURRENT_USER\" + subKey;
        sdkValueName = isOversea ? SdkOverseaValueName : SdkChineseValueName;
        SubKey = subKey;
    }

    private string SubKey { get; }

    public static YaeGameStateSnapshot Capture(bool isOversea)
    {
        YaeGameStateSnapshot snapshot = new(isOversea);
        snapshot.CaptureCore();
        return snapshot;
    }

    public void Dispose()
    {
        Restore();
    }

    public void Restore()
    {
        if (restored)
        {
            return;
        }

        restored = true;

        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(SubKey, writable: true);
            if (key is not null)
            {
                foreach (string name in key.GetValueNames())
                {
                    if (IsTracked(name) && !savedValues.ContainsKey(name))
                    {
                        key.DeleteValue(name, throwOnMissingValue: false);
                    }
                }
            }

            foreach ((string name, SavedRegistryValue saved) in savedValues)
            {
                Registry.SetValue(fullKeyName, name, saved.Value, saved.Kind);
            }
        }
        catch
        {
            // 恢复失败只影响用户下次启动看到的状态，不应覆盖 Yae 结果或抛出未处理异常。
            Bootstrap.WriteStartupTrace("YaeStateRestoreFailed", "Failed to restore game registry state after Embedded Yae.");
        }
    }

    private bool IsTracked(string name)
    {
        return string.Equals(name, sdkValueName, StringComparison.Ordinal)
            || name.StartsWith(DisplayValuePrefix1, StringComparison.Ordinal)
            || name.StartsWith(DisplayValuePrefix2, StringComparison.Ordinal);
    }

    private void CaptureCore()
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(SubKey, writable: false);
            if (key is null)
            {
                return;
            }

            foreach (string name in key.GetValueNames())
            {
                if (!IsTracked(name))
                {
                    continue;
                }

                object? value = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                if (value is null)
                {
                    continue;
                }

                savedValues[name] = new(value, key.GetValueKind(name));
            }
        }
        catch
        {
            // 快照失败时退化为不恢复，但不能阻止 Yae 同步本身。
        }
    }

    private sealed record SavedRegistryValue(object Value, RegistryValueKind Kind);
}
