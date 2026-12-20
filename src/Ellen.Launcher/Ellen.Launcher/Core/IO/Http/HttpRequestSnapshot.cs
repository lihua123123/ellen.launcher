// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Net.Http;

namespace Ellen.Launcher.Core.IO.Http;

/// <summary>
/// <see cref="HttpRequestMessage"/> 的可重放快照：在首次发送前抓取请求行、请求头、选项与正文，
/// 每次重试/重定向都用它创建全新的请求消息，不再依赖 <c>HttpRequestMessage</c> 的私有字段（原 Resurrect 反射）。
/// </summary>
internal sealed class HttpRequestSnapshot
{
    private readonly HttpMethod method;
    private readonly Uri? requestUri;
    private readonly Version version;
    private readonly HttpVersionPolicy versionPolicy;
    private readonly KeyValuePair<string, string[]>[] headers;
    private readonly KeyValuePair<string, object?>[] options;
    private readonly KeyValuePair<string, string[]>[]? contentHeaders;
    private readonly byte[]? contentBytes;
    private readonly bool hasContent;

    private HttpRequestSnapshot(
        HttpMethod method,
        Uri? requestUri,
        Version version,
        HttpVersionPolicy versionPolicy,
        KeyValuePair<string, string[]>[] headers,
        KeyValuePair<string, object?>[] options,
        bool hasContent,
        KeyValuePair<string, string[]>[]? contentHeaders,
        byte[]? contentBytes)
    {
        this.method = method;
        this.requestUri = requestUri;
        this.version = version;
        this.versionPolicy = versionPolicy;
        this.headers = headers;
        this.options = options;
        this.hasContent = hasContent;
        this.contentHeaders = contentHeaders;
        this.contentBytes = contentBytes;
    }

    public static async ValueTask<HttpRequestSnapshot> CaptureAsync(HttpRequestMessage request, CancellationToken token)
    {
        KeyValuePair<string, string[]>[] headers = request.Headers
            .Select(static header => new KeyValuePair<string, string[]>(header.Key, header.Value.ToArray()))
            .ToArray();

        KeyValuePair<string, object?>[] options = request.Options
            .Select(static pair => new KeyValuePair<string, object?>(pair.Key, pair.Value))
            .ToArray();

        bool hasContent = request.Content is not null;
        KeyValuePair<string, string[]>[]? contentHeaders = null;
        byte[]? contentBytes = null;

        if (request.Content is { } content)
        {
            contentHeaders = content.Headers
                .Select(static header => new KeyValuePair<string, string[]>(header.Key, header.Value.ToArray()))
                .ToArray();
            contentBytes = await content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        }

        return new(request.Method, request.RequestUri, request.Version, request.VersionPolicy, headers, options, hasContent, contentHeaders, contentBytes);
    }

    public HttpRequestMessage Create(Uri? uri = null, HttpMethod? method = null, bool includeContent = true)
    {
        HttpRequestMessage request = new(method ?? this.method, uri ?? requestUri)
        {
            Version = version,
            VersionPolicy = versionPolicy,
        };

        foreach (KeyValuePair<string, string[]> header in headers)
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        foreach (KeyValuePair<string, object?> option in options)
        {
            request.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);
        }

        if (hasContent && includeContent)
        {
            ByteArrayContent content = new(contentBytes ?? []);
            if (contentHeaders is not null)
            {
                foreach (KeyValuePair<string, string[]> header in contentHeaders)
                {
                    content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            request.Content = content;
        }

        return request;
    }
}
