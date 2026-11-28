// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.BbsSignReward;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.StarRail;
using Ellen.Launcher.Web.Response;
using EntityUser = Ellen.Launcher.Model.Entity.User;

namespace Ellen.Launcher.ViewModel.DailyNote;

/// <summary>
/// 实时便笺页面上「星穹铁道」那一列的数据：一个星穹铁道角色对应一列。
/// 与绝区零便笺同款做法：不落数据库，每次进页面/点刷新时联网拉取。
/// </summary>
public sealed partial class StarRailNoteEntry : ObservableObject
{
    private readonly IStarRailGameRecordClient gameRecordClient;
    private readonly ITaskContext taskContext;
    private readonly EntityUser user;

    public StarRailNoteEntry(IStarRailGameRecordClient gameRecordClient, ITaskContext taskContext, EntityUser user, SignInGameRole role)
    {
        this.gameRecordClient = gameRecordClient;
        this.taskContext = taskContext;
        this.user = user;

        Role = role;
    }

    public SignInGameRole Role { get; }

    /// <summary>
    /// 所属米游社账号，用于把同一账号下的便笺合并到一张卡里。
    /// </summary>
    public Guid UserId
    {
        get => user.InnerId;
    }

    public string UidText
    {
        get => Role.Uid;
    }

    /// <summary>
    /// 列标题：「昵称 | 区服 | Lv.等级」，与原神 / 绝区零便笺的格式保持一致。
    /// </summary>
    public string RoleDisplay
    {
        get
        {
            if (string.IsNullOrEmpty(Role.Nickname))
            {
                return UidText;
            }

            return $"{Role.Nickname} | {RegionName} | Lv.{Role.Level}";
        }
    }

    /// <summary>
    /// 区服显示名：国服统一显示「星穹列车」，其它服沿用接口给的 region_name。
    /// </summary>
    public string RegionName
    {
        get
        {
            string? mapped = Role.Region switch
            {
                "prod_gf_cn" or "prod_qd_cn" => "星穹列车",
                _ => null,
            };

            return mapped ?? Role.Region;
        }
    }

    [ObservableProperty]
    public partial StarRailDailyNote? Note { get; set; }

    [ObservableProperty]
    public partial DateTimeOffset RefreshTime { get; set; }

    /// <summary>
    /// 最近一次拉取失败时接口返回的信息；成功时为 null。
    /// </summary>
    [ObservableProperty]
    public partial string? ErrorMessage { get; set; }

    partial void OnErrorMessageChanged(string? value)
    {
        OnPropertyChanged(nameof(LoadFailedText));
    }

    public string LoadFailedText
    {
        get => string.IsNullOrWhiteSpace(ErrorMessage)
            ? SH.ViewPageDailyNoteStarRailLoadFailed
            : $"{SH.ViewPageDailyNoteStarRailLoadFailed}（{ErrorMessage}）";
    }

    /// <summary>
    /// 是否已经拿到过一次数据（决定显示内容还是「获取失败」提示）。
    /// </summary>
    public bool HasNote
    {
        get => Note is not null;
    }

    public string RefreshTimeFormatted
    {
        get => RefreshTime == default
            ? SH.ModelEntityDailyNoteNotRefreshed
            : SH.FormatModelEntityDailyNoteRefreshTime(RefreshTime.ToLocalTime());
    }

    public async ValueTask UpdateAsync(CancellationToken token = default)
    {
        Response<StarRailDailyNote> response = await gameRecordClient
            .GetStarRailNoteAsync(user, Role.Uid, Role.Region, token)
            .ConfigureAwait(false);

        if (!ResponseValidator.TryValidateWithoutUINotification(response, out StarRailDailyNote? note))
        {
            await taskContext.SwitchToMainThreadAsync();
            ErrorMessage = response?.Message ?? SH.ViewPageDailyNoteStarRailLoadFailed;
            return;
        }

        await taskContext.SwitchToMainThreadAsync();
        ErrorMessage = null;
        Note = note;
        RefreshTime = DateTimeOffset.Now;
        OnPropertyChanged(nameof(HasNote));
        OnPropertyChanged(nameof(RefreshTimeFormatted));
    }

    partial void OnNoteChanged(StarRailDailyNote? value)
    {
        OnPropertyChanged(nameof(HasNote));
    }
}
