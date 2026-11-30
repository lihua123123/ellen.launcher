// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.UI.Xaml.Data.Converter;
using Ellen.Launcher.Web.Endpoint.Upstream;

namespace Ellen.Launcher.Model.Metadata.Converter;

public sealed partial class ItemIconConverter : ValueConverter<string, Uri>, IIconNameToUriConverter
{
    public static Uri IconNameToUri(string name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return default!;
        }

        /* 绝区零材料的 Icon 是米哈游 CDN 的绝对地址（darkmatter 哈希名 / game_record 路径），
           无法按资源名拼 {Root}/static/raw/...，直接透传；亦可被 LauncherAssetMirror 命中自建镜像 */
        if (Uri.TryCreate(name, UriKind.Absolute, out Uri? uri) && uri.Scheme is "https" or "http")
        {
            return uri;
        }

        return name.StartsWith("UI_RelicIcon_", StringComparison.Ordinal)
            ? RelicIconConverter.IconNameToUri(name)
            : StaticResourcesEndpoints.StaticRaw("ItemIcon", $"{name}.png").ToUri();
    }

    public override Uri Convert(string from)
    {
        return IconNameToUri(from);
    }
}