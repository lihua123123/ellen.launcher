// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Extensions.Caching.Memory;
using Ellen.Launcher.Core.DependencyInjection.Annotation.HttpClient;
using Ellen.Launcher.Service.Yae.Achievement;
using Ellen.Launcher.Web.Endpoint.Upstream;
using Ellen.Launcher.Web.Request.Builder;
using Ellen.Launcher.Web.Request.Builder.Abstraction;
using System.Net.Http;

namespace Ellen.Launcher.Service.Feature;

[Service(ServiceLifetime.Singleton, typeof(IFeatureService))]
[HttpClient(HttpClientConfiguration.Default)]
public sealed partial class FeatureService : IFeatureService
{
    private readonly IHttpRequestMessageBuilderFactory httpRequestMessageBuilderFactory;
    private readonly IEllenEndpointsFactory ellenEndpointsFactory;
    private readonly IHttpClientFactory httpClientFactory;
    private readonly IMemoryCache memoryCache;

    [GeneratedConstructor]
    public partial FeatureService(IServiceProvider serviceProvider);

    private static readonly TimeSpan FeatureCacheSlidingExpiration = TimeSpan.FromHours(6);

    public async ValueTask<AchievementFieldId?> GetAchievementFieldIdAsync(string tag, CancellationToken token = default)
    {
        string featureName = nameof(AchievementFieldId);
        string cacheKey = $"{nameof(FeatureService)}.{featureName}.{tag}";

        if (memoryCache.TryGetValue(cacheKey, out AchievementFieldId? cached)
            && cached?.NativeConfig is { IsValid: true })
        {
            return cached;
        }

        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory
            .Create()
            .SetRequestUri(ellenEndpointsFactory.Create().Feature($"{featureName}_{tag}"))
            .Get();

        using (HttpClient httpClient = httpClientFactory.CreateClient(nameof(FeatureService)))
        {
            AchievementFieldId? result = (await builder.SendAsync<AchievementFieldId>(httpClient, token).ConfigureAwait(false)).Body;

            if (result?.NativeConfig is not { IsValid: true })
            {
                // 不缓存失败/无效结果：服务端可能尚未发布该版本的特征配置，稍后重试应重新请求。
                Bootstrap.WriteStartupTrace("FeatureFetchFailed", $"{featureName}_{tag} body={(result is null ? "null" : "invalid")}");
                return default;
            }

            memoryCache.Set(cacheKey, result, new MemoryCacheEntryOptions { SlidingExpiration = FeatureCacheSlidingExpiration });
            return result;
        }
    }
}