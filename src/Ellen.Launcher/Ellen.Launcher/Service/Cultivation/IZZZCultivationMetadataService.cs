﻿﻿﻿﻿// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Service.Cultivation.Offline;
using Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;
using Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.ZZZ;
using System.Collections.Immutable;
using CalculateItem = Ellen.Launcher.Web.Hoyolab.Takumi.Event.Calculate.Item;

namespace Ellen.Launcher.Service.Cultivation;

public interface IZZZCultivationMetadataService
{
    ValueTask<ImmutableArray<ZZZCalculateAvatarBasic>> GetAvatarListAsync(CancellationToken token = default);

    /// <summary>
    /// 获取代理人基础列表；<paramref name="forceRefresh"/> 为 true 时绕过进程内缓存重新拉取，
    /// 用于游戏更新后自动纳入新代理人及其新材料。
    /// </summary>
    ValueTask<ImmutableArray<ZZZCalculateAvatarBasic>> GetAvatarListAsync(bool forceRefresh, CancellationToken token = default);

    ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcAvatarAsync(uint avatarId, CancellationToken token = default);

    /// <summary>
    /// 代理人材料计划（自定义/真实通用）：按等级、六类技能等级与所选材料族，用内置静态消耗表离线计算。
    /// </summary>
    ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcCustomAvatarPlanAsync(ZZZCustomMaterialPlanResult.AvatarPlan plan, CancellationToken token = default);

    /// <summary>
    /// 音擎材料计划（自定义/真实通用）：按稀有度、等级与所选组件族，用内置静态消耗表离线计算。
    /// </summary>
    ValueTask<(bool Succeed, ImmutableArray<CalculateItem> Items)> CalcCustomWeaponPlanAsync(ZZZCustomMaterialPlanResult.WeaponPlan plan, CancellationToken token = default);

    ValueTask<ZZZCultivationMetadataContext> GetContextAsync(CancellationToken token = default);

    ValueTask SyncInventoryAsync(CultivateProject project, CancellationToken token = default);

    /// <summary>
    /// 收割「我的角色→养成计算」直连计算器链路的 avatar_calc 消耗（代理人/音擎/技能材料）
    /// 与音擎展示信息（游戏记录 weapon 对象），落盘到养成材料缓存。
    /// 该链路不经过 <see cref="CalcAvatarAsync"/>，必须显式收割，否则条目卡材料显示「？？？」。
    /// </summary>
    ValueTask HarvestMaterialsAsync(ZZZAvatarCalcConsumption consumption, ZZZWeapon? weapon = null, CancellationToken token = default);
}
