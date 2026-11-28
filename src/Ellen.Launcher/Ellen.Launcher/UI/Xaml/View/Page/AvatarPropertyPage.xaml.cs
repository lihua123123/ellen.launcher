// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media.Animation;
using Ellen.Launcher.UI.Xaml.Control;
using Ellen.Launcher.ViewModel.AvatarProperty;

namespace Ellen.Launcher.UI.Xaml.View.Page;

public sealed partial class AvatarPropertyPage : ScopedPage
{
    public AvatarPropertyPage()
    {
        InitializeComponent();
    }

    protected override void LoadingOverride()
    {
        InitializeDataContext<AvatarPropertyViewModel>();
    }

    /// <summary>
    /// 命中 Frame 缓存（`AvatarPropertyPage.xaml` 根节点上的 `NavigationCacheMode="Required"`）：
    /// 养成页是全应用 XAML 树最重的页面（83.7 KB XAML、20+ 个嵌套 ItemsControl，7.2.0.8 复盘量化的
    /// 40-55ms/条目就出自这类模板）。离开视觉树时不拆 ViewModel / DI 作用域，第二次进入直接复用
    /// 已实例化的树。本页从导航栏进入（MainView.xaml 只带 NavigateTo，无 extra data），角色切换
    /// 走页内 VM 属性，不需要 NavigationExtraData 重载；LoadCommand 会在再次 Loaded 时照常触发，
    /// 缓存回归时 LoadOverrideAsync 重跑一遍数据刷新，与 BackpackPage 行为一致。
    /// </summary>
    protected override bool PreserveOnUnload => true;

    private void AvatarPropertyToggle_Checked(object sender, RoutedEventArgs e)
    {
        AnimateAvatarPropertyArrow(180);
    }

    private void AvatarPropertyToggle_Unchecked(object sender, RoutedEventArgs e)
    {
        AnimateAvatarPropertyArrow(0);
    }

    private void AnimateAvatarPropertyArrow(double angle)
    {
        if (AvatarPropertyArrowRotation is null)
        {
            return;
        }

        DoubleAnimation animation = new()
        {
            To = angle,
            Duration = new Duration(TimeSpan.FromMilliseconds(180)),
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
            EnableDependentAnimation = true,
        };

        Storyboard.SetTarget(animation, AvatarPropertyArrowRotation);
        Storyboard.SetTargetProperty(animation, nameof(Microsoft.UI.Xaml.Media.RotateTransform.Angle));

        Storyboard storyboard = new();
        storyboard.Children.Add(animation);
        storyboard.Begin();
    }
}