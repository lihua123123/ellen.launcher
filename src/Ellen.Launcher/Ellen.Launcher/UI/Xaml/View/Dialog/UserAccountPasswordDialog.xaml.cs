// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Ellen.Launcher.Core.DependencyInjection.Abstraction;
using Ellen.Launcher.Factory.ContentDialog;
using Ellen.Launcher.Service.Geetest;
using Ellen.Launcher.Service.Notification;
using Ellen.Launcher.Service.User;
using Ellen.Launcher.Web.Hoyolab.Passport;
using Ellen.Launcher.Web.Response;
using System.Runtime.CompilerServices;
using Windows.System;

namespace Ellen.Launcher.UI.Xaml.View.Dialog;

public sealed partial class UserAccountPasswordDialog : ContentDialog, IPassportPasswordProvider, INotifyPropertyChanged
{
    private readonly IUserVerificationService userVerificationService;
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly IGeetestService geetestService;
    private readonly IUserFingerprintService userFingerprintService;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial UserAccountPasswordDialog(IServiceProvider serviceProvider);

    public event PropertyChangedEventHandler? PropertyChanged;

    public string? Account { get; set => SetProperty(ref field, value); }

    public string? Password
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                IsLoginEnabled = !string.IsNullOrEmpty(value);
                OnPropertyChanged(nameof(IsLoginEnabled));
            }
        }
    }

    public bool IsLoginEnabled { get; private set; }

    public string? Aigis { get; set; }

    public string? Verify { get; set; }

    public async ValueTask<ValueResult<bool, LoginResult?>> LoginAsync(bool isOversea)
    {
        ContentDialogResult result = await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false);
        if (result is ContentDialogResult.Primary)
        {
            return await PrivateLoginAsync(isOversea).ConfigureAwait(false);
        }

        return new(false, default!);
    }

    private async ValueTask<ValueResult<bool, LoginResult?>> PrivateLoginAsync(bool isOversea)
    {
        await contentDialogFactory.TaskContext.SwitchToMainThreadAsync();

        ArgumentNullException.ThrowIfNull(Account);
        ArgumentNullException.ThrowIfNull(Password);

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            Response<LoginResult> response = isOversea
                ? await LoginOverseaAsync(scope).ConfigureAwait(false)
                : await LoginChineseAsync(scope).ConfigureAwait(false);

            bool ok = ResponseValidator.TryValidate(response, serviceProvider, out LoginResult? result);
            return new(ok, result);
        }
    }

    private async ValueTask<Response<LoginResult>> LoginOverseaAsync(IServiceScope scope)
    {
        IHoyoPlayPassportClient hoyoPlayPassportClient = scope.ServiceProvider.GetRequiredService<IOverseaSupportFactory<IHoyoPlayPassportClient>>().Create(true);
        (string? rawSession, string? rawRisk, Response<LoginResult> response) = await hoyoPlayPassportClient.LoginByPasswordAsync(this).ConfigureAwait(false);

        if (await geetestService.TryVerifyAigisSessionAsync(this, rawSession, true).ConfigureAwait(false))
        {
            (_, rawRisk, response) = await hoyoPlayPassportClient.LoginByPasswordAsync(this).ConfigureAwait(false);
        }

        if (await userVerificationService.TryVerifyAsync(this, rawRisk, true).ConfigureAwait(false))
        {
            (_, _, response) = await hoyoPlayPassportClient.LoginByPasswordAsync(this).ConfigureAwait(false);
        }

        return response;
    }

    private async ValueTask<Response<LoginResult>> LoginChineseAsync(IServiceScope scope)
    {
        IPassportClient passportClient = scope.ServiceProvider.GetRequiredService<IOverseaSupportFactory<IPassportClient>>().Create(false);

        // 国服账密登录要求 x-rpc-device_fp；登录前还没有 User 实体，这里现场申请一个匿名指纹。
        string? deviceFp = await userFingerprintService.GetAnonymousFingerprintAsync().ConfigureAwait(false);

        (string? rawSession, string? rawVerify, Response<LoginResult> response) = await passportClient
            .LoginByPasswordAsync(Account!, Password!, deviceFp, Aigis, Verify)
            .ConfigureAwait(false);

        if (await geetestService.TryVerifyAigisSessionAsync(this, rawSession, false).ConfigureAwait(false))
        {
            (_, rawVerify, response) = await passportClient
                .LoginByPasswordAsync(Account!, Password!, deviceFp, Aigis, Verify)
                .ConfigureAwait(false);
        }

        if (response.ReturnCode is -3235 && !string.IsNullOrEmpty(rawVerify))
        {
            // 国服新设备登录：x-rpc-verify -> action_ticket(外层, 换登录结果) + verify_str.ticket(内层, 短信验证)
            if (TryParseChineseRiskHeader(rawVerify, out string actionTicket, out string verifyTicket))
            {
                using (IServiceScope dialogScope = serviceProvider.CreateScope())
                {
                    UserAccountVerificationDialog verificationDialog = await contentDialogFactory
                        .CreateInstanceAsync<UserAccountVerificationDialog>(dialogScope.ServiceProvider)
                        .ConfigureAwait(false);

                    Response<LoginResult>? verified = await verificationDialog
                        .TryValidateChineseAsync(actionTicket, verifyTicket, deviceFp)
                        .ConfigureAwait(false);

                    if (verified is not null)
                    {
                        return verified;
                    }
                }
            }

            serviceProvider.GetRequiredService<IMessenger>().Send(InfoBarMessage.Warning(SH.ViewModelUserPasswordLoginVerificationRequired));
        }

        return response;
    }

    private static bool TryParseChineseRiskHeader(string rawVerify, out string actionTicket, out string verifyTicket)
    {
        actionTicket = string.Empty;
        verifyTicket = string.Empty;

        try
        {
            using JsonDocument document = JsonDocument.Parse(rawVerify);
            if (document.RootElement.TryGetProperty("action_ticket", out JsonElement outerTicket)
                && outerTicket.GetString() is { Length: > 0 } outer)
            {
                actionTicket = outer;
            }

            if (document.RootElement.TryGetProperty("verify_str", out JsonElement verifyStringElement))
            {
                string? verifyString = verifyStringElement.ValueKind is JsonValueKind.String
                    ? verifyStringElement.GetString()
                    : verifyStringElement.GetRawText();

                if (!string.IsNullOrEmpty(verifyString))
                {
                    using JsonDocument inner = JsonDocument.Parse(verifyString);
                    if (inner.RootElement.TryGetProperty("ticket", out JsonElement innerTicket)
                        && innerTicket.GetString() is { Length: > 0 } innerValue)
                    {
                        verifyTicket = innerValue;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // 头部格式异常时交由调用方提示。
        }

        if (actionTicket.Length is 0)
        {
            actionTicket = verifyTicket;
        }

        return actionTicket.Length > 0 && verifyTicket.Length > 0;
    }

    private void OnTextKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
        }
    }

    private void OnTextKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter)
        {
            e.Handled = true;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new(propertyName));
    }

    private bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (!EqualityComparer<T>.Default.Equals(field, value))
        {
            field = value;
            OnPropertyChanged(propertyName);
            return true;
        }

        return false;
    }
}