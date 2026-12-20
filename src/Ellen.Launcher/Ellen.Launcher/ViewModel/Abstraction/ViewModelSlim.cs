// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using Ellen.Launcher.Core;
using Ellen.Launcher.Core.Logging;
using Ellen.Launcher.Core.Property;
using Ellen.Launcher.Service.Navigation;

namespace Ellen.Launcher.ViewModel.Abstraction;

public abstract partial class ViewModelSlim : ObservableObject
{
    private readonly CancellationTokenSource viewCts = new();

    [GeneratedConstructor]
    public partial ViewModelSlim(IServiceProvider serviceProvider);

    [ObservableProperty]
    public partial bool IsInitialized { get; set; }

    /// <summary>
    /// 卡片卸载时取消的网络请求令牌（由 <c>InitializeViewModelSlim</c> 在 Unloaded 时触发）。
    /// </summary>
    public CancellationToken CancellationToken => viewCts.Token;

    public IProperty<bool> IsViewUnloaded { get => field ??= Property.Create(false); }

    protected partial IServiceProvider ServiceProvider { get; }

    [Command("LoadCommand")]
    protected virtual Task LoadAsync()
    {
        return Task.CompletedTask;
    }

    public void CancelViewOperations()
    {
        try
        {
            viewCts.Cancel();
        }
        catch (ObjectDisposedException)
        {
        }
    }
}

public abstract partial class ViewModelSlim<TPage> : ViewModelSlim
    where TPage : Page
{
    [GeneratedConstructor(CallBaseConstructor = true)]
    public partial ViewModelSlim(IServiceProvider serviceProvider);

    [Command("NavigateCommand")]
    protected virtual void Navigate()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI($"Navigate to {TypeNameHelper.GetTypeDisplayName(typeof(TPage), fullName: false)}", "ViewModelSlim.Command"));

        INavigationService navigationService = ServiceProvider.GetRequiredService<INavigationService>();
        navigationService.Navigate<TPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), true);
    }
}