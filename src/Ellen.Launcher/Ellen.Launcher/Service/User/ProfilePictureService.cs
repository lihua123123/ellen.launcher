// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Service.Metadata;
using Ellen.Launcher.Service.Metadata.ContextAbstraction;
using Ellen.Launcher.Web.Enka;
using Ellen.Launcher.Web.Enka.Model;
using Ellen.Launcher.Web.Hoyolab.Takumi.Binding;
using Microsoft.Extensions.Logging;
using ProfilePicture = Ellen.Launcher.Model.Metadata.Avatar.ProfilePicture;

namespace Ellen.Launcher.Service.User;

[Service(ServiceLifetime.Singleton, typeof(IProfilePictureService))]
public sealed partial class ProfilePictureService : IProfilePictureService
{
    private readonly IUidProfilePictureRepository uidProfilePictureRepository;
    private readonly IMetadataService metadataService;
    private readonly IServiceProvider serviceProvider;
    private readonly ITaskContext taskContext;
    private readonly ILogger<ProfilePictureService> logger;

    private readonly Lock syncRoot = new();

    [GeneratedConstructor]
    public partial ProfilePictureService(IServiceProvider serviceProvider);

    public async ValueTask TryInitializeAsync(ViewModel.User.User user, CancellationToken token = default)
    {
        foreach (UserGameRole userGameRole in user.UserGameRoles)
        {
            try
            {
                UidProfilePicture? profilePicture;
                lock (syncRoot)
                {
                    profilePicture = uidProfilePictureRepository.SingleUidProfilePictureOrDefaultByUid(userGameRole.GameUid);
                }

                if (profilePicture is not null)
                {
                    if (await TryAttachProfilePictureToUserGameRoleAsync(userGameRole, profilePicture, token).ConfigureAwait(false))
                    {
                        continue;
                    }
                }

                // Force update
                await RefreshUserGameRoleAsync(userGameRole, token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // 头像只是装饰性信息，任何失败都不能打断用户初始化/登录链路
                logger.LogWarning(ex, "初始化账号头像失败，已跳过：{Uid}", userGameRole.GameUid);
            }
        }
    }

    public async ValueTask RefreshUserGameRoleAsync(UserGameRole userGameRole, CancellationToken token = default)
    {
        EnkaResponse? enkaResponse;
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            EnkaClient enkaClient = scope.ServiceProvider.GetRequiredService<EnkaClient>();

            enkaResponse =
                await enkaClient.GetForwardPlayerInfoAsync(userGameRole, token).ConfigureAwait(false) ??
                await enkaClient.GetPlayerInfoAsync(userGameRole, token).ConfigureAwait(false);
        }

        if (enkaResponse is { PlayerInfo.ProfilePicture: { } innerProfilePicture })
        {
            UidProfilePicture profilePicture = UidProfilePicture.From(userGameRole, innerProfilePicture);

            // We don't use DbTransaction here because it's rather complicated
            // to handle transaction over multiple DbContext
            lock (syncRoot)
            {
                uidProfilePictureRepository.DeleteUidProfilePictureByUid(userGameRole.GameUid);
                uidProfilePictureRepository.UpdateUidProfilePicture(profilePicture);
            }

            await TryAttachProfilePictureToUserGameRoleAsync(userGameRole, profilePicture, token).ConfigureAwait(false);
        }
    }

    private async ValueTask<bool> TryAttachProfilePictureToUserGameRoleAsync(UserGameRole userGameRole, UidProfilePicture cache, CancellationToken token = default)
    {
        if (cache.RefreshTime.AddDays(15) < DateTimeOffset.Now)
        {
            return false;
        }

        if (!await metadataService.InitializeAsync().ConfigureAwait(false))
        {
            return false;
        }

        UserMetadataContext context = await metadataService.GetContextAsync<UserMetadataContext>(token).ConfigureAwait(false);

        await taskContext.SwitchToMainThreadAsync();

        // Most common to most rare
        // 元数据可能不完整或滞后（新头像框 / 首次启动未下载完）：找不到时回退强制刷新，不能 Single 直接抛
        if (cache.ProfilePictureId is not 0U)
        {
            ProfilePicture? profilePicture = context.ProfilePictures
                .SingleOrDefault(p => p.Id == cache.ProfilePictureId);
            if (profilePicture is null)
            {
                return false;
            }

            userGameRole.ProfilePictureIcon = profilePicture.Icon;
            return true;
        }

        if (cache.AvatarId is not 0U)
        {
            ProfilePicture? profilePicture = context.ProfilePictures
                .SingleOrDefault(p => p.UnlockType is ProfilePictureUnlockBy.Avatar && p.UnlockParameter == cache.AvatarId);
            if (profilePicture is null)
            {
                return false;
            }

            userGameRole.ProfilePictureIcon = profilePicture.Icon;
            return true;
        }

        if (cache.CostumeId is not 0U)
        {
            ProfilePicture? profilePicture = context.ProfilePictures
                .SingleOrDefault(p => p.UnlockType is ProfilePictureUnlockBy.Costume && p.UnlockParameter == cache.CostumeId);
            if (profilePicture is null)
            {
                return false;
            }

            userGameRole.ProfilePictureIcon = profilePicture.Icon;
            return true;
        }

        return false;
    }
}