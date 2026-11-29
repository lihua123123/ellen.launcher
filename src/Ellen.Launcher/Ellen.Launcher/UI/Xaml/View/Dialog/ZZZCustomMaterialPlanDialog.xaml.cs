// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Ellen.Launcher.Factory.ContentDialog;

namespace Ellen.Launcher.UI.Xaml.View.Dialog;

/// <summary>
/// 绝区零自定义材料计划占位弹窗：设置内容后续补充。
/// </summary>
public sealed partial class ZZZCustomMaterialPlanDialog : ContentDialog
{
    private readonly IContentDialogFactory contentDialogFactory;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial ZZZCustomMaterialPlanDialog(IServiceProvider serviceProvider);

    public async ValueTask ShowPlaceholderAsync()
    {
        await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
        await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false);
    }
}
