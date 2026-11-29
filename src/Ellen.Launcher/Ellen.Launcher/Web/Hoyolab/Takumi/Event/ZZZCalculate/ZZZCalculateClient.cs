// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.DependencyInjection.Annotation.HttpClient;
using Ellen.Launcher.Model.Entity;
using Ellen.Launcher.Web.Endpoint.Hoyolab;
using Ellen.Launcher.Web.Request.Builder;
using Ellen.Launcher.Web.Request.Builder.Abstraction;
using Ellen.Launcher.Web.Response;
using System.Collections.Immutable;
using System.Globalization;
using System.Net.Http;

namespace Ellen.Launcher.Web.Hoyolab.Takumi.Event.ZZZCalculate;

/// <summary>
/// 绝区零养成计算器客户端（nap_cultivate_tool）。
/// 风控头为实测结论：缺 x-rpc-device_id / device_fp / device_name / sys_version / platform 时返回 geetest。
/// </summary>
[HttpClient(HttpClientConfiguration.Default)]
public sealed partial class ZZZCalculateClient
{
    private const string ZZZCalculateReferer = "https://act.mihoyo.com/zzz/event/character-builder/index.html";

    private readonly IHttpRequestMessageBuilderFactory httpRequestMessageBuilderFactory;
    private readonly IApiEndpointsFactory apiEndpointsFactory;
    private readonly IServiceProvider serviceProvider;

    private readonly HttpClient httpClient;

    [GeneratedConstructor]
    public partial ZZZCalculateClient(IServiceProvider serviceProvider, HttpClient httpClient);

    public async ValueTask<ImmutableArray<ZZZCalculateAvatarBasic>> GetAvatarBasicListAsync(User user, string gameUid, string region, CancellationToken token = default)
    {
        IApiEndpoints apiEndpoints = apiEndpointsFactory.Create(user.IsOversea);

        HttpRequestMessageBuilder builder = CreateBuilder(user)
            .SetRequestUri(apiEndpoints.ZZZCalculateAvatarBasicList(gameUid, region))
            .Get();

        Response<ListWrapper<ZZZCalculateAvatarBasic>>? resp = await builder
            .SendAsync<Response<ListWrapper<ZZZCalculateAvatarBasic>>>(httpClient, token)
            .ConfigureAwait(false);

        Response.Response.DefaultIfNull(ref resp);

        if (ResponseValidator.TryValidate(resp, serviceProvider, out ListWrapper<ZZZCalculateAvatarBasic>? wrapper))
        {
            return wrapper.List;
        }

        return default;
    }

    public async ValueTask<Response<ZZZAvatarCalcConsumption>> AvatarCalcAsync(User user, string gameUid, string region, uint avatarId, CancellationToken token = default)
    {
        // 默认计划：当前 1 级直冲满级（60 / 六技能满级）。
        return await AvatarCalcAsync(user, gameUid, region, avatarId, new ZZZAvatarCalcPlan(), token).ConfigureAwait(false);
    }

    public async ValueTask<Response<ZZZAvatarCalcConsumption>> AvatarCalcAsync(User user, string gameUid, string region, uint avatarId, ZZZAvatarCalcPlan plan, CancellationToken token = default)
    {
        ImmutableArray<ZZZAvatarCalcSkillRequest> skills;
        if (plan.Skills is { } skillPlan && !skillPlan.IsDefaultOrEmpty)
        {
            skills = [.. skillPlan.Select(static skill => new ZZZAvatarCalcSkillRequest
            {
                SkillType = (int)skill.SkillType,
                Level = skill.Level,
                InitLevel = skill.InitLevel,
            })];
        }
        else
        {
            skills =
            [
                new() { SkillType = 0, Level = 12, InitLevel = 1 }, // 普通攻击
                new() { SkillType = 1, Level = 12, InitLevel = 1 }, // 特殊技
                new() { SkillType = 2, Level = 12, InitLevel = 1 }, // 闪避
                new() { SkillType = 3, Level = 12, InitLevel = 1 }, // 连携技
                new() { SkillType = 5, Level = 7, InitLevel = 1 },  // 核心技
                new() { SkillType = 6, Level = 12, InitLevel = 1 }, // 支援技
            ];
        }

        ZZZAvatarCalcRequest request = new()
        {
            AvatarId = avatarId,
            AvatarLevel = plan.AvatarLevel,
            AvatarCurrentLevel = plan.AvatarCurrentLevel,
            AvatarCurrentPromotes = 0,
            Skills = skills,
            // weapon_info 形态取自官方 character-builder 前端：{weapon_id, weapon_level, weapon_promotes, weapon_init_level}。
            WeaponInfo = plan.Weapon is { } weapon
                ? new ZZZAvatarCalcWeaponRequest
                {
                    WeaponId = weapon.WeaponId,
                    WeaponLevel = weapon.Level,
                    WeaponPromotes = weapon.Promotes,
                    WeaponInitLevel = weapon.InitLevel,
                }
                : null,
        };

        IApiEndpoints apiEndpoints = apiEndpointsFactory.Create(user.IsOversea);

        HttpRequestMessageBuilder builder = CreateBuilder(user)
            .SetRequestUri(apiEndpoints.ZZZCalculateAvatarCalc(gameUid, region))
            .PostJson(request);

        Response<ZZZAvatarCalcConsumption>? resp = await builder
            .SendAsync<Response<ZZZAvatarCalcConsumption>>(httpClient, token)
            .ConfigureAwait(false);

        return Response.Response.DefaultIfNull(resp);
    }

    private HttpRequestMessageBuilder CreateBuilder(User user)
    {
        return httpRequestMessageBuilderFactory.Create()
            .SetUserCookieAndFpHeader(user, CookieType.Cookie)
            .SetReferer(ZZZCalculateReferer)
            .AddHeader("x-rpc-device_id", Guid.NewGuid().ToString().ToUpperInvariant())
            .AddHeader("x-rpc-device_name", "Chrome 131.0.0.0")
            .AddHeader("x-rpc-sys_version", Environment.OSVersion.VersionString)
            .AddHeader("x-rpc-platform", "2")
            .AddHeader("x-rpc-cultivate_source", "pc")
            .AddHeader("x-rpc-app_version", "1.0.0")
            .AddHeader("x-rpc-lang", "zh-cn");
    }
}
