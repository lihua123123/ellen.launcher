// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core.Abstraction;
using Ellen.Launcher.Web.Request.Builder.Abstraction;
using System.Net.Http;
using System.Net.Http.Headers;

namespace Ellen.Launcher.Web.Request.Builder;

public sealed class HttpRequestMessageBuilder :
    IBuilder,
    IHttpRequestMessageBuilder,
    IHttpHeadersBuilder<HttpHeaders>,
    IHttpHeadersBuilder<HttpRequestHeaders>,
    IHttpHeadersBuilder<HttpContentHeaders>,
    IHttpContentBuilder,
    IHttpContentHeadersBuilder,
    IHttpRequestOptionsBuilder,
    IHttpProtocolVersionBuilder,
    IRequestUriBuilder,
    IHttpMethodBuilder
{
    public HttpRequestMessageBuilder(IServiceProvider serviceProvider, HttpContentSerializer httpContentSerializer, HttpRequestMessage? httpRequestMessage = default)
    {
        ServiceProvider = serviceProvider;
        HttpContentSerializer = httpContentSerializer;
        HttpRequestMessage = httpRequestMessage ?? new();
    }

    public HttpRequestMessage HttpRequestMessage
    {
        get;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            field = value;
        }
    }

    public IServiceProvider ServiceProvider { get; }

    public HttpContentSerializer HttpContentSerializer { get; }

    HttpContentHeaders IHttpHeadersBuilder<HttpContentHeaders>.Headers
    {
        get
        {
            ArgumentNullException.ThrowIfNull(Content);
            return Content.Headers;
        }
    }

    HttpHeaders IHttpHeadersBuilder<HttpHeaders>.Headers
    {
        get => Headers;
    }

    public HttpRequestHeaders Headers
    {
        get => HttpRequestMessage.Headers;
    }

    public HttpRequestOptions Options
    {
        get => HttpRequestMessage.Options;
    }

    public HttpContent? Content
    {
        get => HttpRequestMessage.Content;
        set => HttpRequestMessage.Content = value;
    }

    public Version Version
    {
        get => HttpRequestMessage.Version;
        set => HttpRequestMessage.Version = value;
    }

    public Uri? RequestUri
    {
        get => HttpRequestMessage.RequestUri;
        set => HttpRequestMessage.RequestUri = value;
    }

    public HttpMethod Method
    {
        get => HttpRequestMessage.Method;
        set
        {
            ArgumentNullException.ThrowIfNull(value);
            HttpRequestMessage.Method = value;
        }
    }

    internal byte[]? CapturedContentBytes { get; private set; }

    internal KeyValuePair<string, string[]>[]? CapturedContentHeaders { get; private set; }

    internal bool HasCapturedContent { get; private set; }

    /// <summary>
    /// 发送前缓存正文与内容头：发送后请求/内容会被释放，重建请求（<see cref="HttpRequestMessageBuilderExtension"/> 的 Resurrect）时只能靠这份快照。
    /// </summary>
    internal async ValueTask CaptureContentAsync(CancellationToken token)
    {
        if (HasCapturedContent || HttpRequestMessage.Content is not { } content)
        {
            return;
        }

        CapturedContentHeaders = content.Headers
            .Select(static header => new KeyValuePair<string, string[]>(header.Key, header.Value.ToArray()))
            .ToArray();
        CapturedContentBytes = await content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
        HasCapturedContent = true;
    }

    /// <summary>
    /// 用全新的 <see cref="HttpRequestMessage"/> 替换已发送（且已释放）的旧请求，保留方法、地址、版本、请求头、选项与正文。
    /// </summary>
    internal void RebuildHttpRequestMessage()
    {
        HttpRequestMessage previous = HttpRequestMessage;
        HttpRequestMessage fresh = new()
        {
            Method = previous.Method,
            RequestUri = previous.RequestUri,
            Version = previous.Version,
            VersionPolicy = previous.VersionPolicy,
        };

        foreach (KeyValuePair<string, IEnumerable<string>> header in previous.Headers)
        {
            fresh.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        foreach (KeyValuePair<string, object?> option in previous.Options)
        {
            fresh.Options.Set(new HttpRequestOptionsKey<object?>(option.Key), option.Value);
        }

        if (HasCapturedContent)
        {
            ByteArrayContent content = new(CapturedContentBytes ?? []);
            if (CapturedContentHeaders is not null)
            {
                foreach (KeyValuePair<string, string[]> header in CapturedContentHeaders)
                {
                    content.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            fresh.Content = content;
        }
        else if (previous.Content is { } existingContent)
        {
            fresh.Content = existingContent;
        }

        HttpRequestMessage = fresh;
        CapturedContentBytes = null;
        CapturedContentHeaders = null;
        HasCapturedContent = false;
    }

    public override string ToString()
    {
        return HttpRequestMessage.ToString();
    }
}