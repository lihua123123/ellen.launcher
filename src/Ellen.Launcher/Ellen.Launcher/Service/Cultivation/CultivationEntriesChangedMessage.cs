// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.Cultivation;

/// <summary>
/// 养成条目集合发生变化（新增/覆盖/删除条目）。
/// 服务层失效条目集合缓存后广播，页面级 <c>CultivationViewModel</c> 据此主动刷新。
/// </summary>
public sealed record CultivationEntriesChangedMessage(Guid ProjectId);
