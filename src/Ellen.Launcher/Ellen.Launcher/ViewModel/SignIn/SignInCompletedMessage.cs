// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.ViewModel.SignIn;

/// <summary>
/// 自动签到流程结束（有角色状态变化）后广播。
/// 首页签到卡片通常在启动早期就完成首次加载，而自动签到要等元数据初始化与账号恢复之后才执行，
/// 收到该消息后需要重新拉取今日签到状态，避免首屏显示「未签到」、必须下次启动才更新。
/// </summary>
public sealed class SignInCompletedMessage
{
    public static readonly SignInCompletedMessage Instance = new();
}
