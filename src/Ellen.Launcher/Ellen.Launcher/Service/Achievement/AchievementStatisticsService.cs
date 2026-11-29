// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.ViewModel.Achievement;
using System.Collections.Immutable;
using EntityAchievement = Ellen.Launcher.Model.Entity.Achievement;
using MetadataAchievement = Ellen.Launcher.Model.Metadata.Achievement.Achievement;

namespace Ellen.Launcher.Service.Achievement;

[Service(ServiceLifetime.Transient, typeof(IAchievementStatisticsService))]
public sealed partial class AchievementStatisticsService : IAchievementStatisticsService
{
    private const int AchievementCardTakeCount = 2;

    private readonly IAchievementRepository achievementRepository;
    private readonly ITaskContext taskContext;

    [GeneratedConstructor]
    public partial AchievementStatisticsService(IServiceProvider serviceProvider);

    public async ValueTask<ImmutableArray<AchievementStatistics>> GetAchievementStatisticsAsync(AchievementServiceMetadataContext context, CancellationToken token = default)
    {
        await taskContext.SwitchToBackgroundAsync();
        return SynchronizedGetAchievementStatistics(context);
    }

    private ImmutableArray<AchievementStatistics> SynchronizedGetAchievementStatistics(AchievementServiceMetadataContext context)
    {
        ImmutableArray<AchievementStatistics>.Builder results = ImmutableArray.CreateBuilder<AchievementStatistics>();
        foreach (AchievementArchive archive in achievementRepository.GetAchievementArchiveImmutableArray())
        {
            int finishedCount = achievementRepository.GetFinishedAchievementCountByArchiveId(archive.InnerId);
            int totalCount = context.IdAchievementMap.Count;
            ImmutableArray<EntityAchievement> achievements = achievementRepository.GetLatestFinishedAchievementImmutableArrayByArchiveId(archive.InnerId, AchievementCardTakeCount);

            // 元数据可能落后于游戏版本（新成就 id 未收录，如 86117），直接索引会崩；
            // 统计卡片只是展示用，缺元数据的成就跳过即可。
            List<AchievementView> cardViews = [];
            foreach (EntityAchievement entity in achievements)
            {
                if (context.IdAchievementMap.TryGetValue(entity.Id, out MetadataAchievement? metadata))
                {
                    cardViews.Add(AchievementView.Create(entity, metadata));
                }
            }

            results.Add(new()
            {
                DisplayName = archive.Name,
                FinishDescription = AchievementStatistics.Format(finishedCount, totalCount, out _),
                Achievements = [.. cardViews],
            });
        }

        return results.ToImmutable();
    }
}