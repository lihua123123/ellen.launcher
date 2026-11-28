// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.DependencyInjection.Annotation.HttpClient;
using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Service.Geetest;
using Ellen.Launcher.Web.Endpoint.Hoyolab;
using Ellen.Launcher.Web.Hoyolab.DataSigning;
using Ellen.Launcher.Web.Request.Builder;
using Ellen.Launcher.Web.Request.Builder.Abstraction;
using Ellen.Launcher.Web.Response;
using System.Net.Http;

namespace Ellen.Launcher.Web.Hoyolab.Takumi.GameRecord.StarRail;

public interface IStarRailGameRecordClient
{
    /// <summary>
    /// 星穹铁道实时便笺（开拓力 / 委托 / 模拟宇宙 / 每周活跃）。
    /// 与绝区零便笺同一套签名与 Cookie，可能触发 1034 人机验证。
    /// </summary>
    ValueTask<Response<StarRailDailyNote>> GetStarRailNoteAsync(
        User user,
        string uid,
        string server,
        CancellationToken token = default);
}

/// <summary>
/// 星穹铁道战绩客户端（米游社/GameRecord）。
/// </summary>
[Service(ServiceLifetime.Transient, typeof(IStarRailGameRecordClient))]
[HttpClient(HttpClientConfiguration.XRpc)]
[PrimaryHttpMessageHandler(UseCookies = false)]
public sealed partial class StarRailGameRecordClient : IStarRailGameRecordClient
{
    private const string HyperionAppVersion = "2.119.2";

    // 星铁便笺接口只接受移动端米游社形态的请求：桌面 UA 会被直接拒绝（retcode -10001
    // invalid request），且必须携带已成熟的 x-rpc-device_fp（缺失时 retcode 10041）。
    // 对齐 Starward（HyperionStarRailClient.GetStarRailDailyNoteAsync）的实测可用形态。
    private const string HyperionUserAgent = "Mozilla/5.0 (Linux; Android 17) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/157.0.0.0 Mobile Safari/537.36 miHoYoBBS/" + HyperionAppVersion;

    private readonly IHttpRequestMessageBuilderFactory httpRequestMessageBuilderFactory;
    private readonly IApiEndpointsFactory apiEndpointsFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly HttpClient httpClient;

    [GeneratedConstructor]
    public partial StarRailGameRecordClient(IServiceProvider serviceProvider, HttpClient httpClient);

    public async ValueTask<Response<StarRailDailyNote>> GetStarRailNoteAsync(
        User user,
        string uid,
        string server,
        CancellationToken token = default)
    {
        IApiEndpoints apiEndpoints = apiEndpointsFactory.Create(user.IsOversea);
        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory.Create()
            .SetRequestUri(apiEndpoints.GameRecordStarRailNote(uid, server))
            .SetUserCookieAndFpHeader(user, CookieType.Cookie)
            .SetReferer(apiEndpoints.WebStaticReferer())
            .SetHeader("User-Agent", HyperionUserAgent)
            .SetHeader("x-rpc-app_version", HyperionAppVersion)
            .SetHeader("x-rpc-client_type", "5")
            .Get();

        await builder.SignDataAsync(DataSignAlgorithmVersion.Gen2, user.IsOversea ? SaltType.OSX4 : SaltType.X4, false).ConfigureAwait(false);

        Response<StarRailDailyNote>? response = await builder
            .SendAsync<Response<StarRailDailyNote>>(httpClient, token)
            .ConfigureAwait(false);

        // 星穹铁道便笺和绝区零便笺一样可能触发 1034 人机验证，验证后重签重试一次，
        // 否则页面上只会一直显示「暂时无法获取」。
        if (response?.ReturnCode is (int)KnownReturnCode.CODE1034)
        {
            IGeetestService geetestService = serviceProvider.GetRequiredService<IGeetestService>();
            if (await geetestService.TryVerifyXrpcChallengeAsync(user, CardVerificationHeaders.CreateForStarRailNote(), token).ConfigureAwait(false) is { } challenge)
            {
                builder.Resurrect().SetXrpcChallenge(challenge);
                builder.SetHeader("User-Agent", HyperionUserAgent)
                    .SetHeader("x-rpc-app_version", HyperionAppVersion)
                    .SetHeader("x-rpc-client_type", "5");
                await builder.SignDataAsync(DataSignAlgorithmVersion.Gen2, user.IsOversea ? SaltType.OSX4 : SaltType.X4, false).ConfigureAwait(false);
                response = await builder.SendAsync<Response<StarRailDailyNote>>(httpClient, token).ConfigureAwait(false);
            }
        }

        return Response.Response.DefaultIfNull(response);
    }
}
