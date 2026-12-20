// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Web.Response;

namespace Ellen.Launcher.Web.Hoyolab.Passport;

public interface IPassportClient
{
    ValueTask<Response<UidCookieToken>> GetCookieAccountInfoBySTokenAsync(User user, CancellationToken token = default);

    ValueTask<Response<LTokenWrapper>> GetLTokenBySTokenAsync(User user, CancellationToken token = default);

    ValueTask<Response<UserInfoWrapper>> VerifyLtokenAsync(User user, CancellationToken token = default);

    ValueTask<Response<LoginResult>> LoginBySTokenAsync(Cookie stokenV1, CancellationToken token = default);

    ValueTask<Response<LoginResult>> LoginByGameTokenAsync(UidGameToken account, CancellationToken token = default);

    /// <summary>
    /// 国服账密登录（passport-api /account/ma-cn-passport/app/loginByPassword，XRpc2 头 + device_fp，免 DS）。
    /// </summary>
    ValueTask<(string? Aigis, string? Verify, Response<LoginResult> Response)> LoginByPasswordAsync(string account, string password, string? deviceFp, string? aigis, string? verify, CancellationToken token = default);

    ValueTask<(string? Aigis, Response<MobileCaptcha> Response)> CreateLoginCaptchaAsync(string mobile, string? aigis, CancellationToken token = default);

    ValueTask<Response<LoginResult>> LoginByMobileCaptchaAsync(IPassportMobileCaptchaProvider provider, CancellationToken token = default);

    ValueTask<Response<LoginResult>> LoginByMobileCaptchaAsync(string actionType, string mobile, string captcha, string? aigis, CancellationToken token = default);

    ValueTask<Response<ActionTicketInfo>> GetActionTicketInfoAsync(string ticket, CancellationToken token = default);

    ValueTask<Response.Response> VerifyActionTicketPartlyAsync(string ticket, string captcha, CancellationToken token = default);

    ValueTask<(string? Aigis, Response.Response Response)> CreateEmailCaptchaByActionTicketAsync(string ticket, string? aigis, CancellationToken token = default);

    /// <summary>
    /// 国服新设备登录短信验证：发送验证码（-3101 时响应头 x-rpc-aigis 触发极验）。
    /// </summary>
    ValueTask<(string? Aigis, Response.Response Response)> CreateMobileCaptchaByActionTicketAsync(string actionTicket, string? aigis, string? deviceFp, CancellationToken token = default);

    /// <summary>
    /// 国服新设备登录短信验证：提交验证码（verify_method=1 + mobile_captcha）。
    /// </summary>
    ValueTask<Response.Response> VerifyMobileActionTicketAsync(string actionTicket, string captcha, string? deviceFp, CancellationToken token = default);

    /// <summary>
    /// 国服新设备登录验证通过后换取登录结果（checkRiskVerified）。
    /// </summary>
    ValueTask<Response<LoginResult>> CheckRiskVerifiedAsync(string actionTicket, string? deviceFp, CancellationToken token = default);
}