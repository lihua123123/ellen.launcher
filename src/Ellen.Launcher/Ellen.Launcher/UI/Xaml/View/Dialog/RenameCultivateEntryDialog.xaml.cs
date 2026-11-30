// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Ellen.Launcher.Factory.ContentDialog;

namespace Ellen.Launcher.UI.Xaml.View.Dialog;

/// <summary>
/// 养成条目重命名弹窗：仅自定义材料计划条目使用，留空确认 = 恢复默认分类名。
/// 文本在「点击确认」的同步回调里捕获，避免弹窗关闭后内容被重置导致读到空值。
/// </summary>
public sealed partial class RenameCultivateEntryDialog : ContentDialog
{
    private readonly IContentDialogFactory contentDialogFactory;

    private string capturedName = string.Empty;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial RenameCultivateEntryDialog(IServiceProvider serviceProvider);

    public string EntryName { get; set; } = string.Empty;

    public async ValueTask<ValueResult<bool, string>> SelectAsync(string initialName)
    {
        await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();
        EntryName = initialName;
        Bindings.Update();

        ContentDialogResult result = await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false);
        if (result is not ContentDialogResult.Primary)
        {
            return new(false, default!);
        }

        return new(true, capturedName.Trim());
    }

    private void OnPrimaryButtonClick(ContentDialog sender, ContentDialogButtonClickEventArgs args)
    {
        capturedName = EntryNameTextBox.Text ?? string.Empty;
    }
}
