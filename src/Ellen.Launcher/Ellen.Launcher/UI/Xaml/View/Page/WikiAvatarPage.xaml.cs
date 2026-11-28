// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.UI.Xaml.Control;
using Ellen.Launcher.ViewModel.Wiki;

namespace Ellen.Launcher.UI.Xaml.View.Page;

public sealed partial class WikiAvatarPage : ScopedPage
{
    public WikiAvatarPage()
    {
        InitializeComponent();
    }

    protected override void LoadingOverride()
    {
        InitializeDataContext<WikiAvatarViewModel>();
    }

    /// <summary>
    /// 命中 Frame 缓存（`WikiAvatarPage.xaml` 根节点上的 `NavigationCacheMode="Required"`）：
    /// 与 WikiMonsterPage 同款，离开视觉树不拆 ViewModel / 容器，二次进入零实例化。
    /// </summary>
    protected override bool PreserveOnUnload => true;
}