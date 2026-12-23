// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Ellen.Launcher.Service.Game.QuickLaunch;
using Ellen.Launcher.ViewModel.Abstraction;
using Ellen.Launcher.ViewModel.Home;

namespace Ellen.Launcher.UI.Xaml.View.Card;

public sealed partial class LaunchGameCard : UserControl
{
    public LaunchGameCard(IServiceProvider serviceProvider)
    {
        InitializeComponent();
        this.InitializeViewModelSlim<LaunchGameCardViewModel>(serviceProvider);
        PointerEntered += OnPointerEntered;
        Unloaded += OnUnloaded;
    }

    /// <summary>
    /// 鼠标移入时静默刷新一次账号与运行状态（游戏可能刚退出，账号可能刚切换）。
    /// </summary>
    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (DataContext is LaunchGameCardViewModel viewModel && viewModel.RefreshCommand.CanExecute(null))
        {
            viewModel.RefreshCommand.Execute(null);
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        Unloaded -= OnUnloaded;
        (DataContext as LaunchGameCardViewModel)?.StopRunningStatePolling();
    }

    /// <summary>
    /// 服务器选项（官服 / B服）：只在用户点击时写回并持久化，
    /// 不使用控件默认索引，避免覆盖已保存的 B服选择。
    /// </summary>
    private void OnServerOptionTapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: string tag } || DataContext is not LaunchGameCardViewModel viewModel)
        {
            return;
        }

        string[] parts = tag.Split(':', 2);
        if (parts.Length != 2)
        {
            return;
        }

        GameLaunchEntry? entry = parts[0] switch
        {
            "Genshin" => viewModel.GenshinEntry,
            "ZZZ" => viewModel.ZenlessZoneZeroEntry,
            _ => null,
        };

        entry?.SelectServer(parts[1].Equals("Bilibili", StringComparison.OrdinalIgnoreCase)
            ? GameServerType.Bilibili
            : GameServerType.Official);
    }
}
