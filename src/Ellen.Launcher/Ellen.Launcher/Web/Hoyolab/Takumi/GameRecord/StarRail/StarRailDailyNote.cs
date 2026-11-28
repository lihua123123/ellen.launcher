// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.StarRail;

/// <summary>
/// 星穹铁道的实时便笺（开拓力 / 后备开拓力 / 委托 / 模拟宇宙 / 每周活跃）。
/// 接口 <c>game_record/app/hkrpg/api/note</c>。
///
/// 上游数值字段存在「数字或字符串」两种形态（与绝区零便笺的 currency 字段一样），
/// 所以平铺数值一律用 <see cref="JsonElement"/> 承载再统一转换。
/// </summary>
public sealed class StarRailDailyNote
{
    [JsonPropertyName("current_stamina")]
    public JsonElement CurrentStaminaRaw { get; init; }

    [JsonPropertyName("max_stamina")]
    public JsonElement MaxStaminaRaw { get; init; }

    /// <summary>
    /// 距开拓力回满的秒数，已满时为 0。
    /// </summary>
    [JsonPropertyName("stamina_recover_time")]
    public JsonElement StaminaRecoverTimeRaw { get; init; }

    [JsonPropertyName("current_reserve_stamina")]
    public JsonElement CurrentReserveStaminaRaw { get; init; }

    [JsonPropertyName("is_reserve_stamina_full")]
    public bool IsReserveStaminaFull { get; init; }

    /// <summary>
    /// 已派出委托数（上游字段名就是少了 l 的 epedition）。
    /// </summary>
    [JsonPropertyName("accepted_epedition_num")]
    public JsonElement AcceptedExpeditionNumRaw { get; init; }

    [JsonPropertyName("total_expedition_num")]
    public JsonElement TotalExpeditionNumRaw { get; init; }

    [JsonPropertyName("current_rogue_score")]
    public JsonElement CurrentRogueScoreRaw { get; init; }

    [JsonPropertyName("max_rogue_score")]
    public JsonElement MaxRogueScoreRaw { get; init; }

    [JsonPropertyName("current_train_score")]
    public JsonElement CurrentTrainScoreRaw { get; init; }

    [JsonPropertyName("max_train_score")]
    public JsonElement MaxTrainScoreRaw { get; init; }

    /// <summary>
    /// 本周已领取的历战余响奖励次数（weekly_cocoon_cnt），上限 3。
    /// </summary>
    [JsonPropertyName("weekly_cocoon_cnt")]
    public JsonElement WeeklyCocoonCntRaw { get; init; }

    [JsonPropertyName("weekly_cocoon_limit")]
    public JsonElement WeeklyCocoonLimitRaw { get; init; }

    /// <summary>
    /// 差分宇宙（幽囚狱周期）是否已解锁周常积分。
    /// </summary>
    [JsonPropertyName("rogue_tourn_weekly_unlocked")]
    public bool RogueTournWeeklyUnlocked { get; init; }

    [JsonPropertyName("rogue_tourn_weekly_cur")]
    public JsonElement RogueTournWeeklyCurRaw { get; init; }

    [JsonPropertyName("rogue_tourn_weekly_max")]
    public JsonElement RogueTournWeeklyMaxRaw { get; init; }

    [JsonIgnore]
    public int CurrentStamina
    {
        get => (int)ReadInt64(CurrentStaminaRaw);
    }

    [JsonIgnore]
    public int MaxStamina
    {
        get => (int)ReadInt64(MaxStaminaRaw);
    }

    [JsonIgnore]
    public long StaminaRecoverTimeSeconds
    {
        get => ReadInt64(StaminaRecoverTimeRaw);
    }

    [JsonIgnore]
    public string FormattedStamina
    {
        get => $"{CurrentStamina}/{MaxStamina}";
    }

    /// <summary>
    /// 进度条的 Maximum 不能为 0，否则控件会画成「已满」。
    /// </summary>
    [JsonIgnore]
    public int StaminaMax
    {
        get => Math.Max(MaxStamina, 1);
    }

    [JsonIgnore]
    public int StaminaCurrent
    {
        get => CurrentStamina;
    }

    [JsonIgnore]
    public string StaminaLabel
    {
        get => SH.ViewPageDailyNoteStarRailStamina;
    }

    /// <summary>
    /// 开拓力下方的说明：满值时提示已满，否则给出恢复满值的时刻。
    /// </summary>
    [JsonIgnore]
    public string StaminaDescription
    {
        get
        {
            if (StaminaRecoverTimeSeconds <= 0)
            {
                return SH.ViewPageDailyNoteStarRailStaminaFull;
            }

            return SH.FormatViewPageDailyNoteStarRailStaminaRecovering(DateTimeOffset.Now.AddSeconds(StaminaRecoverTimeSeconds));
        }
    }

    [JsonIgnore]
    public int CurrentReserveStamina
    {
        get => (int)ReadInt64(CurrentReserveStaminaRaw);
    }

    /// <summary>
    /// 后备开拓力上限，接口不直接返回，按现行规则为 300。
    /// </summary>
    private const int ReserveStaminaMax = 300;

    [JsonIgnore]
    public string FormattedReserveStamina
    {
        get => $"{CurrentReserveStamina}/{ReserveStaminaMax}";
    }

    [JsonIgnore]
    public int ReserveStaminaCurrent
    {
        get => CurrentReserveStamina;
    }

    [JsonIgnore]
    public int ReserveStaminaProgressMax
    {
        get => ReserveStaminaMax;
    }

    [JsonIgnore]
    public string ReserveStaminaLabel
    {
        get => SH.ViewPageDailyNoteStarRailReserve;
    }

    [JsonIgnore]
    public string ReserveStaminaDescription
    {
        get => IsReserveStaminaFull
            ? SH.ViewPageDailyNoteStarRailStaminaFull
            : SH.ViewPageDailyNoteStarRailReserveStoring;
    }

    [JsonIgnore]
    public int AcceptedExpeditionNum
    {
        get => (int)ReadInt64(AcceptedExpeditionNumRaw);
    }

    [JsonIgnore]
    public int TotalExpeditionNum
    {
        get => (int)ReadInt64(TotalExpeditionNumRaw);
    }

    [JsonIgnore]
    public string FormattedExpedition
    {
        get => $"{AcceptedExpeditionNum}/{TotalExpeditionNum}";
    }

    [JsonIgnore]
    public int ExpeditionCurrent
    {
        get => AcceptedExpeditionNum;
    }

    /// <summary>
    /// 进度条的 Maximum 不能为 0，否则控件会画成「已满」。
    /// </summary>
    [JsonIgnore]
    public int ExpeditionMax
    {
        get => Math.Max(TotalExpeditionNum, 1);
    }

    [JsonIgnore]
    public string ExpeditionLabel
    {
        get => SH.ViewPageDailyNoteStarRailExpedition;
    }

    [JsonIgnore]
    public int CurrentRogueScore
    {
        get => (int)ReadInt64(CurrentRogueScoreRaw);
    }

    [JsonIgnore]
    public int MaxRogueScore
    {
        get => (int)ReadInt64(MaxRogueScoreRaw);
    }

    [JsonIgnore]
    public string FormattedRogue
    {
        get => $"{CurrentRogueScore}/{MaxRogueScore}";
    }

    [JsonIgnore]
    public int RogueCurrent
    {
        get => CurrentRogueScore;
    }

    [JsonIgnore]
    public int RogueMax
    {
        get => Math.Max(MaxRogueScore, 1);
    }

    [JsonIgnore]
    public string RogueLabel
    {
        get => SH.ViewPageDailyNoteStarRailRogue;
    }

    /// <summary>
    /// 模拟宇宙下方的说明：已解锁差分宇宙时给出周常积分进度，否则留空。
    /// </summary>
    [JsonIgnore]
    public string? RogueDescription
    {
        get
        {
            if (!RogueTournWeeklyUnlocked)
            {
                return null;
            }

            return SH.FormatViewPageDailyNoteStarRailRogueTourn(
                (int)ReadInt64(RogueTournWeeklyCurRaw),
                (int)ReadInt64(RogueTournWeeklyMaxRaw));
        }
    }

    [JsonIgnore]
    public int CurrentTrainScore
    {
        get => (int)ReadInt64(CurrentTrainScoreRaw);
    }

    [JsonIgnore]
    public int MaxTrainScore
    {
        get => (int)ReadInt64(MaxTrainScoreRaw);
    }

    [JsonIgnore]
    public string FormattedTrainScore
    {
        get => $"{CurrentTrainScore}/{MaxTrainScore}";
    }

    [JsonIgnore]
    public int TrainScoreCurrent
    {
        get => CurrentTrainScore;
    }

    [JsonIgnore]
    public int TrainScoreMax
    {
        get => Math.Max(MaxTrainScore, 1);
    }

    [JsonIgnore]
    public string TrainScoreLabel
    {
        get => SH.ViewPageDailyNoteStarRailTrain;
    }

    /// <summary>
    /// 后备开拓力只显示当前值（参考游戏内 / Starward 的展示）。
    /// </summary>
    [JsonIgnore]
    public string FormattedReserveStaminaShort
    {
        get => CurrentReserveStamina.ToString();
    }

    [JsonIgnore]
    public string FormattedWeeklyCocoon
    {
        get => $"{(int)ReadInt64(WeeklyCocoonCntRaw)}/{(int)ReadInt64(WeeklyCocoonLimitRaw)}";
    }

    [JsonIgnore]
    public string WeeklyCocoonLabel
    {
        get => SH.ViewPageDailyNoteStarRailWeeklyCocoon;
    }

    /// <summary>
    /// 差分宇宙周期积分（周常），未解锁时显示 0/0。
    /// </summary>
    [JsonIgnore]
    public string FormattedWeeklyPoints
    {
        get => RogueTournWeeklyUnlocked
            ? $"{(int)ReadInt64(RogueTournWeeklyCurRaw)}/{(int)ReadInt64(RogueTournWeeklyMaxRaw)}"
            : "0/0";
    }

    [JsonIgnore]
    public string WeeklyPointsLabel
    {
        get => SH.ViewPageDailyNoteStarRailWeeklyPoints;
    }

    /// <summary>
    /// 进度条的 Maximum 不能为 0，否则控件会画成「已满」。
    /// </summary>
    [JsonIgnore]
    public int WeeklyCocoonCurrent
    {
        get => (int)ReadInt64(WeeklyCocoonCntRaw);
    }

    [JsonIgnore]
    public int WeeklyCocoonProgressMax
    {
        get => Math.Max((int)ReadInt64(WeeklyCocoonLimitRaw), 1);
    }

    [JsonIgnore]
    public int WeeklyPointsCurrent
    {
        get => RogueTournWeeklyUnlocked ? (int)ReadInt64(RogueTournWeeklyCurRaw) : 0;
    }

    [JsonIgnore]
    public int WeeklyPointsProgressMax
    {
        get => Math.Max(RogueTournWeeklyUnlocked ? (int)ReadInt64(RogueTournWeeklyMaxRaw) : 0, 1);
    }

    private static long ReadInt64(JsonElement element)
    {
        return element.ValueKind switch
        {
            JsonValueKind.String => long.TryParse(element.GetString(), out long parsed) ? parsed : 0L,
            JsonValueKind.Number => element.TryGetInt64(out long parsed) ? parsed : 0L,
            _ => 0L,
        };
    }
}
