// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Ellen.Launcher.UI.Xaml;
using WinRT;

namespace Ellen.Launcher.ViewModel.Abstraction;

public static class ViewModelSlimExtension
{
    extension(FrameworkElement frameworkElement)
    {
        public void InitializeViewModelSlim<TDataContext>(IServiceProvider serviceProvider)
            where TDataContext : ViewModelSlim
        {
            frameworkElement.Unloaded += OnFrameworkElementUnloaded;
            frameworkElement.InitializeDataContext<TDataContext>(serviceProvider);
        }
    }

    private static void OnFrameworkElementUnloaded(object sender, RoutedEventArgs e)
    {
        FrameworkElement frameworkElement = sender.As<FrameworkElement>();
        frameworkElement.Unloaded -= OnFrameworkElementUnloaded;
        if (frameworkElement.DataContext<ViewModelSlim>() is { } viewModel)
        {
            // 卡片卸载：取消它还在飞的请求，再标记已卸载（防止回调继续改 UI）。
            viewModel.CancelViewOperations();
            viewModel.IsViewUnloaded.Value = true;
        }
    }
}