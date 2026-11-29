// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Ellen.Launcher.Core;
using Ellen.Launcher.Model.Intrinsic;
using Ellen.Launcher.Model.Metadata.Item;
using Ellen.Launcher.Model.Primitive;
using System.IO;

namespace Ellen.Launcher.Service.Cultivation;

/// <summary>
/// 绝区零养成材料/代理人元数据的本地缓存：来自 avatar_calc 响应的材料与代理人展示信息，
/// 以及 skill_type → 技能图标映射。材料是全局数据（不分 uid），只存一份。
/// <para>
/// <see cref="ZZZCultivationMetadataService"/> 的 harvestedMaterials/avatarInfoMap 原本是纯内存字典，
/// 重启后清空导致材料名/图标变成「？？？」；落盘后一次联网同步即可永久留存。
/// </para>
/// </summary>
public sealed class ZZZCultivationMaterialCache
{
    public Dictionary<uint, ZzzMaterialCacheEntry> Materials { get; set; } = [];

    public Dictionary<uint, ZzzAvatarCacheEntry> Avatars { get; set; } = [];

    /// <summary>音擎展示信息（weapon_id → 名称/图标/稀有度，来自游戏记录 avatar detail 的 weapon 对象）。</summary>
    public Dictionary<uint, ZzzWeaponCacheEntry> Weapons { get; set; } = [];

    /// <summary>skill_type（0 普攻 / 1 特殊 / 2 闪避 / 3 连携 / 5 核心 / 6 支援）→ 图标 URL。</summary>
    public Dictionary<uint, string> SkillIcons { get; set; } = [];
}

public sealed class ZzzMaterialCacheEntry
{
    public uint Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public QualityType RankLevel { get; set; }

    public ItemType ItemType { get; set; }

    public string? TypeDescription { get; set; }

    public static ZzzMaterialCacheEntry FromMaterial(Material material)
    {
        return new ZzzMaterialCacheEntry
        {
            Id = material.Id.Value,
            Name = material.Name,
            Icon = material.Icon,
            RankLevel = material.RankLevel,
            ItemType = material.ItemType,
            TypeDescription = material.TypeDescription,
        };
    }

    public Material ToMaterial()
    {
        return new Material
        {
            Id = (MaterialId)Id,
            Name = Name,
            Icon = Icon,
            RankLevel = RankLevel,
            ItemType = ItemType,
            TypeDescription = TypeDescription,
        };
    }
}

public sealed class ZzzAvatarCacheEntry
{
    public uint Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string FullName { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public string Rarity { get; set; } = string.Empty;

    public static ZzzAvatarCacheEntry FromAvatarInfo(ZZZAvatarInfo info)
    {
        return new ZzzAvatarCacheEntry
        {
            Id = info.Id,
            Name = info.Name,
            FullName = info.FullName,
            Icon = info.Icon,
            Rarity = info.Rarity,
        };
    }

    public ZZZAvatarInfo ToAvatarInfo()
    {
        return new ZZZAvatarInfo
        {
            Id = Id,
            Name = Name,
            FullName = FullName,
            Icon = Icon,
            Rarity = Rarity,
        };
    }
}

/// <summary>音擎展示信息的缓存条目（weapon_id → 名称/图标/稀有度）。</summary>
public sealed class ZzzWeaponCacheEntry
{
    public uint Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Icon { get; set; } = string.Empty;

    public string Rarity { get; set; } = string.Empty;

    public static ZzzWeaponCacheEntry FromWeaponInfo(ZZZWeaponInfo info)
    {
        return new ZzzWeaponCacheEntry
        {
            Id = info.Id,
            Name = info.Name,
            Icon = info.Icon,
            Rarity = info.Rarity,
        };
    }

    public ZZZWeaponInfo ToWeaponInfo()
    {
        return new ZZZWeaponInfo
        {
            Id = Id,
            Name = Name,
            Icon = Icon,
            Rarity = Rarity,
        };
    }
}

public interface IZZZCultivationMaterialCacheService
{
    ZZZCultivationMaterialCache? Load();

    void Save(ZZZCultivationMaterialCache cache);
}

/// <summary>
/// 养成材料缓存的读写。与「我的角色」缓存同款：.tmp 原子替换、失败仅告警不抛出。
/// 缓存是持久数据，不做过期删除；重新联网同步材料时会整体覆盖。
/// </summary>
[Service(ServiceLifetime.Singleton, typeof(IZZZCultivationMaterialCacheService))]
public sealed partial class ZZZCultivationMaterialCacheService : IZZZCultivationMaterialCacheService
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false,
    };

    private readonly ILogger<ZZZCultivationMaterialCacheService> logger;

    [GeneratedConstructor]
    public partial ZZZCultivationMaterialCacheService(IServiceProvider serviceProvider);

    public ZZZCultivationMaterialCache? Load()
    {
        string path = GetPath();
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            using FileStream stream = File.OpenRead(path);
            ZZZCultivationMaterialCache? cache = JsonSerializer.Deserialize<ZZZCultivationMaterialCache>(stream, SerializerOptions);
            if (cache is null)
            {
                return null;
            }

            // 旧版本/手工改坏的 JSON 可能把字典写成 null，读取时归一化。
            cache.Materials ??= [];
            cache.Avatars ??= [];
            cache.Weapons ??= [];
            cache.SkillIcons ??= [];
            return cache;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to read ZZZ cultivation material cache: {Path}", path);
            return null;
        }
    }

    public void Save(ZZZCultivationMaterialCache cache)
    {
        string path = GetPath();
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string temporaryPath = $"{path}.tmp";
            using (FileStream stream = File.Create(temporaryPath))
            {
                JsonSerializer.Serialize(stream, cache, SerializerOptions);
            }

            File.Move(temporaryPath, path, true);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to save ZZZ cultivation material cache: {Path}", path);
        }
    }

    private static string GetPath()
    {
        // 材料是全局数据，不带 uid，用固定文件名放在与 ZZZAvatarCacheService 同级的缓存目录下。
        return Path.Combine(EllenRuntime.GetDataServerCacheDirectory(), "ZZZ", "Cultivation", "zzz_cultivation_materials.json");
    }
}
