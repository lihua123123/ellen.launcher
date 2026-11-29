// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.Xaml.Interactivity;

namespace Ellen.Launcher.UI.Xaml.Behavior.Action;

// 两段式 3D 翻转行为（用于养成计划条目卡正面 ⇄ 背面切换）。
// PlaneProjection 没有背面剔除，单段 0→180 会在后半程露出镜像反面，
// 所以先转到 90°（侧棱，两面均不可见）时交换正/反面 Visibility，再转到目标角度。
// 翻转状态由两面板的 Visibility 承载：容器被 ItemsRepeater 回收重新 realize 时
// 会恢复模板默认值（正面朝上），无需把状态持久化到视图模型。
public sealed class FlipCardAction : DependencyObject, IAction
{
    public static readonly DependencyProperty FrontElementNameProperty = DependencyProperty.Register(
        nameof(FrontElementName), typeof(string), typeof(FlipCardAction), new PropertyMetadata("EntryFrontPanel"));

    public static readonly DependencyProperty BackElementNameProperty = DependencyProperty.Register(
        nameof(BackElementName), typeof(string), typeof(FlipCardAction), new PropertyMetadata("EntryBackPanel"));

    public static readonly DependencyProperty IsAnimatingProperty = DependencyProperty.RegisterAttached(
        "IsAnimating", typeof(bool), typeof(FlipCardAction), new PropertyMetadata(false));

    public string FrontElementName
    {
        get => (string)GetValue(FrontElementNameProperty);
        set => SetValue(FrontElementNameProperty, value);
    }

    public string BackElementName
    {
        get => (string)GetValue(BackElementNameProperty);
        set => SetValue(BackElementNameProperty, value);
    }

    public object? Execute(object? sender, object parameter)
    {
        if (sender is not FrameworkElement root)
        {
            return default;
        }

        if (Equals(root.GetValue(IsAnimatingProperty), true))
        {
            return default;
        }

        if (root.FindName(FrontElementName) is not FrameworkElement front || root.FindName(BackElementName) is not FrameworkElement back)
        {
            return default;
        }

        bool flipToBack = front.Visibility is Visibility.Visible;
        if (!flipToBack && back.Visibility is not Visibility.Visible)
        {
            return default;
        }

        root.SetValue(IsAnimatingProperty, true);

        PlaneProjection frontProjection = GetOrCreateProjection(front);
        PlaneProjection backProjection = GetOrCreateProjection(back);

        Duration halfTurn = new(TimeSpan.FromMilliseconds(150));
        QuadraticEase easeIn = new() { EasingMode = EasingMode.EaseIn };
        QuadraticEase easeOut = new() { EasingMode = EasingMode.EaseOut };

        Storyboard first = new();
        Storyboard second = new();

        // 第一段：两侧都转向 90° 侧棱（此时两面均近似不可见）。
        AddRotation(first, frontProjection, frontProjection.RotationY, 90d, easeIn, halfTurn);
        AddRotation(first, backProjection, backProjection.RotationY, 90d, easeIn, halfTurn);

        // 第二段：翻过侧棱，各自停到对面角度（正面 0⇄180，背面 180⇄0）。
        AddRotation(second, frontProjection, 90d, flipToBack ? 180d : 0d, easeOut, halfTurn);
        AddRotation(second, backProjection, 90d, flipToBack ? 0d : 180d, easeOut, halfTurn);

        first.Completed += (_, _) =>
        {
            front.Visibility = flipToBack ? Visibility.Collapsed : Visibility.Visible;
            back.Visibility = flipToBack ? Visibility.Visible : Visibility.Collapsed;
            second.Begin();
        };
        second.Completed += (_, _) => root.SetValue(IsAnimatingProperty, false);

        first.Begin();
        return default;
    }

    private static void AddRotation(Storyboard storyboard, PlaneProjection projection, double from, double to, EasingFunctionBase easing, Duration duration)
    {
        DoubleAnimation animation = new()
        {
            From = from,
            To = to,
            EasingFunction = easing,
            Duration = duration,
        };
        Storyboard.SetTarget(animation, projection);
        Storyboard.SetTargetProperty(animation, "RotationY");
        storyboard.Children.Add(animation);
    }

    private static PlaneProjection GetOrCreateProjection(FrameworkElement element)
    {
        if (element.Projection is not PlaneProjection projection)
        {
            projection = new PlaneProjection();
            element.Projection = projection;
        }

        return projection;
    }
}
