// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Ellen.Launcher.Core.DependencyInjection.Abstraction;
using Ellen.Launcher.Core.Logging;
using Ellen.Launcher.Factory.ContentDialog;
using Ellen.Launcher.Service.Geetest;
using Ellen.Launcher.Service.Notification;
using Ellen.Launcher.Web.Hoyolab.Passport;
using Ellen.Launcher.Web.Response;
using System.Runtime.CompilerServices;
using Windows.System;

namespace Ellen.Launcher.UI.Xaml.View.Dialog;

public sealed partial class UserAccountVerificationDialog : ContentDialog, IAigisProvider, INotifyPropertyChanged
{
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly IGeetestService geetestService;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;

    private string? ticket;
    private bool isOversea;
    private string? chineseActionTicket;
    private string? chineseDeviceFp;
    private bool chineseSmsMode;
    private string titleText = SH.ViewDialogUserAccountVerificationTitle;

    [GeneratedConstructor(InitializeComponent = true)]
    public partial UserAccountVerificationDialog(IServiceProvider serviceProvider);

    public event PropertyChangedEventHandler? PropertyChanged;

    public string TitleText { get => titleText; set => SetProperty(ref titleText, value); }

    public string? Email { get; set => SetProperty(ref field, value); }

    public string? Captcha
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                IsLoginEnabled = !string.IsNullOrEmpty(value) && value.Length is 6;
                OnPropertyChanged(nameof(IsLoginEnabled));
            }
        }
    }

    public bool IsLoginEnabled { get; private set; }

    public string? Aigis { get; set; }

    public async ValueTask<bool> TryValidateAsync(string ticket, bool isOversea)
    {
        this.ticket = ticket;
        this.isOversea = isOversea;

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            IPassportClient passportClient = scope.ServiceProvider.GetRequiredService<IOverseaSupportFactory<IPassportClient>>().Create(isOversea);
            Response<ActionTicketInfo> resp;
            try
            {
                resp = await passportClient.GetActionTicketInfoAsync(ticket).ConfigureAwait(false);
            }
            catch (NotSupportedException)
            {
                // 国服 PassportClient 的账号验证接口目前是 NotSupportedException 桩，
                // 直接提示而不是让异常冒到全局异常窗（否则会杀进程）。
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelUserVerificationUnsupported));
                return false;
            }

            if (!ResponseValidator.TryValidate(resp, serviceProvider, out ActionTicketInfo? actionTicketInfo))
            {
                return false;
            }

            taskContext.InvokeOnMainThread(() => Email = actionTicketInfo.UserInfo.Email);
            messenger.Send(InfoBarMessage.Information(SH.ViewDialogUserAccountVerificationEmailCaptchaSent));

            ContentDialogResult result = await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false);
            if (result is not ContentDialogResult.Primary)
            {
                return false;
            }

            ArgumentNullException.ThrowIfNull(Captcha);

            try
            {
                Response resp1 = await passportClient.VerifyActionTicketPartlyAsync(ticket, Captcha).ConfigureAwait(false);
                if (!ResponseValidator.TryValidate(resp1, serviceProvider))
                {
                    return false;
                }

                Response<ActionTicketInfo> resp2 = await passportClient.GetActionTicketInfoAsync(ticket).ConfigureAwait(false);
                if (!ResponseValidator.TryValidate(resp2, serviceProvider, out actionTicketInfo))
                {
                    return false;
                }

                return actionTicketInfo.VerifyInfo.Status is VerifyStatus.StatusVerified;
            }
            catch (NotSupportedException)
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelUserVerificationUnsupported));
                return false;
            }
        }
    }

    /// <summary>
    /// 国服新设备登录（-3235）：短信验证码 -> verifyActionTicketPartly -> checkRiskVerified 换取登录结果。
    /// </summary>
    public async ValueTask<Response<LoginResult>?> TryValidateChineseAsync(string actionTicket, string verifyTicket, string? deviceFp, CancellationToken token = default)
    {
        this.ticket = verifyTicket;
        this.isOversea = false;
        this.chineseActionTicket = actionTicket;
        this.chineseDeviceFp = deviceFp;
        this.chineseSmsMode = true;
        TitleText = SH.ViewDialogUserAccountVerificationSmsTitle;
        Email = SH.ViewDialogUserAccountVerificationSmsHint;

        ContentDialogResult result = await contentDialogFactory.EnqueueAndShowAsync(this).ShowTask.ConfigureAwait(false);
        if (result is not ContentDialogResult.Primary)
        {
            return null;
        }

        ArgumentNullException.ThrowIfNull(Captcha);

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            IPassportClient passportClient = scope.ServiceProvider.GetRequiredService<IOverseaSupportFactory<IPassportClient>>().Create(false);

            Response verifyResponse = await passportClient
                .VerifyMobileActionTicketAsync(verifyTicket, Captcha, deviceFp, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(verifyResponse, serviceProvider))
            {
                return null;
            }

            Response<LoginResult> loginResponse = await passportClient
                .CheckRiskVerifiedAsync(actionTicket, deviceFp, token)
                .ConfigureAwait(false);

            if (!ResponseValidator.TryValidate(loginResponse, serviceProvider, out LoginResult? loginResult)
                || string.IsNullOrEmpty(loginResult?.Token?.Token))
            {
                return null;
            }

            return loginResponse;
        }
    }

    [Command("SendEmailCaptchaCommand")]
    private async Task SendEmailCaptchaAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Send captcha", "UserAccountVerificationDialog.Command"));

        ArgumentNullException.ThrowIfNull(ticket);

        if (chineseSmsMode)
        {
            using (IServiceScope scope = serviceProvider.CreateScope())
            {
                IPassportClient passportClient = scope.ServiceProvider.GetRequiredService<IOverseaSupportFactory<IPassportClient>>().Create(false);
                try
                {
                    (string? rawSession, Response response) = await passportClient
                        .CreateMobileCaptchaByActionTicketAsync(ticket, Aigis, chineseDeviceFp)
                        .ConfigureAwait(false);

                    if (await geetestService.TryVerifyAigisSessionAsync(this, rawSession, false).ConfigureAwait(false))
                    {
                        (_, response) = await passportClient
                            .CreateMobileCaptchaByActionTicketAsync(ticket, Aigis, chineseDeviceFp)
                            .ConfigureAwait(false);
                    }

                    if (ResponseValidator.TryValidate(response, serviceProvider))
                    {
                        messenger.Send(InfoBarMessage.Information(SH.ViewDialogUserAccountVerificationEmailCaptchaSent));
                        await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                    }
                }
                catch (NotSupportedException)
                {
                    messenger.Send(InfoBarMessage.Warning(SH.ViewModelUserVerificationUnsupported));
                }
            }

            return;
        }

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            IPassportClient passportClient = scope.ServiceProvider.GetRequiredService<IOverseaSupportFactory<IPassportClient>>().Create(isOversea);
            try
            {
                (string? rawSession, Response response) = await passportClient.CreateEmailCaptchaByActionTicketAsync(ticket, Aigis).ConfigureAwait(false);

                if (await geetestService.TryVerifyAigisSessionAsync(this, rawSession, isOversea).ConfigureAwait(false))
                {
                    (_, response) = await passportClient.CreateEmailCaptchaByActionTicketAsync(ticket, Aigis).ConfigureAwait(false);
                }

                if (ResponseValidator.TryValidate(response, serviceProvider))
                {
                    messenger.Send(InfoBarMessage.Information(SH.ViewDialogUserAccountVerificationEmailCaptchaSent));
                    await Task.Delay(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
                }
            }
            catch (NotSupportedException)
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelUserVerificationUnsupported));
            }
        }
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