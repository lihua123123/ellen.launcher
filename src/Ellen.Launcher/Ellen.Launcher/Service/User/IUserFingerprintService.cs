// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Service.User;

public interface IUserFingerprintService
{
    ValueTask TryInitializeAsync(ViewModel.User.User user, CancellationToken token = default, bool forceRefresh = false);

    /// <summary>
    /// 为尚未入库的账号（账密登录阶段）申请一个设备指纹，失败返回 <see langword="null"/>。
    /// </summary>
    ValueTask<string?> GetAnonymousFingerprintAsync(CancellationToken token = default);
}