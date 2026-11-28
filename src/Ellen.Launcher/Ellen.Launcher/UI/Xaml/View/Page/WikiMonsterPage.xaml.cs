// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.UI.Xaml.Control;
using Microsoft.UI.Xaml;
using Ellen.Launcher.ViewModel.Wiki;

namespace Ellen.Launcher.UI.Xaml.View.Page;

public sealed partial class WikiMonsterPage : ScopedPage
{
    public WikiMonsterPage()
    {
        InitializeComponent();
    }

    protected override void LoadingOverride()
    {
        InitializeDataContext<WikiMonsterViewModel>();
    }

    /// <summary>
    /// 命中 Frame 缓存（`WikiMonsterPage.xaml` 根节点上的 `NavigationCacheMode="Required"`）：
    /// 753 条敌人列表的容器实现要 ~1.1s，缓存回归时全部复用（M8 实测 0 新容器）。
    /// 目录同步走 VM 内的防抖（CatalogRebuilds 增量判据），VM 随页面一起保活，不需要 NavigationExtraData 重载。
    /// </summary>
    protected override bool PreserveOnUnload => true;
}
