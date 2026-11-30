// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.Database;
using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Service.Cultivation.Consumption;
using Ellen.Launcher.ViewModel.Cultivation;
using System.Collections.ObjectModel;

namespace Ellen.Launcher.Service.Cultivation;

public interface ICultivationService
{
    ValueTask<IAdvancedDbCollectionView<CultivateProject>> GetProjectCollectionAsync();

    ValueTask<IAdvancedDbCollectionView<CultivateProject>> GetProjectCollectionAsync(GachaGameType game);

    ValueTask<bool> EnsureCurrentProjectAsync(IAdvancedDbCollectionView<CultivateProject> projects);

    ValueTask<ObservableCollection<CultivateEntryView>> GetCultivateEntryCollectionAsync(CultivateProject cultivateProject, ICultivationMetadataContext context);

    ValueTask<StatisticsCultivateItemCollection> GetStatisticsCultivateItemCollectionAsync(CultivateProject cultivateProject, ICultivationMetadataContext context, CancellationToken token);

    ValueTask<ResinStatistics> GetResinStatisticsAsync(StatisticsCultivateItemCollection statisticsCultivateItems, CancellationToken token);

    ValueTask RemoveCultivateEntryAsync(Guid entryId);

    /// <summary>就地更新条目等级信息（绝区零翻面编辑只存数值路径），并按项目失效条目集合缓存。</summary>
    ValueTask SaveEntryLevelInformationAsync(CultivateEntryLevelInformation levelInformation);

    /// <summary>就地更新自定义条目的展示名称（null/空白 = 恢复默认分类名），并按项目失效条目集合缓存。</summary>
    ValueTask SaveCultivateEntryCustomNameAsync(Guid entryId, string? customName);

    ValueTask RemoveProjectAsync(CultivateProject project);

    ValueTask<ConsumptionSaveResultKind> SaveConsumptionAsync(InputConsumption inputConsumption);

    void SaveCultivateItem(CultivateItemView item);

    ValueTask<ProjectAddResultKind> TryAddProjectAsync(CultivateProject project);
}