// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.UI.Xaml.Data;
using Ellen.Launcher.ViewModel.AvatarProperty;

namespace Ellen.Launcher.Service.AvatarInfo.Factory;

[Service(ServiceLifetime.Transient, typeof(ISummaryFactory))]
public sealed partial class SummaryFactory : ISummaryFactory
{
    private readonly ITaskContext taskContext;

    [GeneratedConstructor]
    public partial SummaryFactory(IServiceProvider serviceProvider);

    public async ValueTask<Summary> CreateAsync(SummaryFactoryMetadataContext context, IEnumerable<Model.Entity.AvatarInfo> avatarInfos, CancellationToken token)
    {
        await taskContext.SwitchToBackgroundAsync();

        // 旅行者（空/荧，按元素拆成 14 个条目）固定排在列表最末尾；
        // 分区键放最前，非旅行者在原有排序链里的相对顺序逐字节不变。
        IOrderedEnumerable<AvatarView> avatars = avatarInfos
            .Where(a => a.Info2 is not null)
            .Select(a => SummaryAvatarFactory.Create(context, a))
            .OrderBy(a => a.IsTraveler)
            .ThenByDescending(a => a.Quality)
            .ThenByDescending(a => a.LevelNumber)
            .ThenBy(a => a.Element)
            .ThenBy(a => a.Weapon?.WeaponType)
            .ThenByDescending(a => a.FetterLevel);

        return Summary.Create(avatars.AsAdvancedCollectionView());
    }
}