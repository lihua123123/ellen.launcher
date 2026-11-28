// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Mvvm.ComponentModel;
using System.Diagnostics;
using Ellen.Launcher.Core.ExceptionService;
using Ellen.Launcher.Core.Property;
using Ellen.Launcher.Service.EnemyArchive;
using Ellen.Launcher.UI.Xaml;
using Ellen.Launcher.Win32.Foundation;

namespace Ellen.Launcher.ViewModel.Abstraction;

public abstract partial class ViewModel : ObservableObject, IViewModel, IDisposable
{
    private bool initializing;

    [ObservableProperty]
    public partial bool IsInitialized { get; protected set; }

    public CancellationToken CancellationToken { get; set; }

    [field: MaybeNull]
    public SemaphoreSlim CriticalSection { get => field ??= new(1); private set; }

    public IDeferContentLoader? DeferContentLoader { get; set; }

    [field: MaybeNull]
    public IProperty<bool> IsViewUnloaded { get => field ??= Property.Create(false); protected set; }

    protected TaskCompletionSource<bool> Initialization { get; set; } = new();

    public virtual void Dispose()
    {
        CriticalSection.Dispose();
    }

    public void Resurrect()
    {
        IsViewUnloaded.Value = false;
        Initialization = new();
    }

    public void Uninitialize()
    {
        try
        {
            IsInitialized = false;
        }
        catch (Exception ex) when (ex.HResult is HRESULT.E_UNEXPECTED)
        {
            // Ignore
        }

        // Must be called before setting IsViewUnloaded to true, we sometime set property value to null in it
        // BindableCustomPropertyProvider will check IsViewUnloaded before SetProperty
        UninitializeOverride();

        IsViewUnloaded.Value = true;
        DeferContentLoader = default;
    }

    /// <summary>
    /// 缓存页（<c>NavigationCacheMode="Required"</c> + <c>PreserveOnUnload</c>）
    /// 返回时 Loading 会重入，XAML 上的 <c>InvokeCommandOnLoadedBehavior</c> 会再次触发 LoadCommand。
    /// 默认 false（数据刷新照常重跑）；重跑会整表重建列表集合、造成返回瞬间卡顿的页面
    /// （如养成计划，数据全部来自本地 DB 的实时集合视图）可覆写为 true 跳过重复加载。
    /// </summary>
    protected virtual bool SkipLoadWhenInitialized => false;

    [Command("LoadCommand")]
    protected virtual async Task LoadAsync()
    {
        try
        {
            if (Interlocked.Exchange(ref initializing, true))
            {
                await Initialization.Task.ConfigureAwait(false);
                return;
            }

            // 缓存页返回时 ViewModel 与数据集合都还活着，重跑一遍 LoadOverrideAsync
            // 只会重建集合（数据库重查 + CurrentItem 变更事件级联），表现为返回/切标签页卡顿。
            if (IsInitialized && SkipLoadWhenInitialized)
            {
                return;
            }

            // P0 数据层埋点：7.2.0.8 量化过 ViewModel 层只有 64-114ms，这里用于复核是否仍然成立。
            bool probe = StartupProbe.Enabled;
            string vmName = probe ? GetType().Name : string.Empty;
            long startTimestamp = probe ? Stopwatch.GetTimestamp() : 0;
            if (probe)
            {
                StartupProbe.Mark($"vm:{vmName}:load-start");
            }

            IsInitialized = await LoadOverrideAsync(CancellationToken).ConfigureAwait(true);

            if (probe)
            {
                double ms = (Stopwatch.GetTimestamp() - startTimestamp) * 1000.0 / Stopwatch.Frequency;
                StartupProbe.Mark($"vm:{vmName}:load-done={Math.Round(ms, 1)}ms");
            }

            Initialization.TrySetResult(IsInitialized);
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Volatile.Write(ref initializing, false);
        }
    }

    /// <summary>
    /// Override this method to implement the loading logic.
    /// </summary>
    /// <param name="token">The same as <see cref="CancellationToken"/></param>
    /// <returns>Is the initialization successful</returns>
    protected virtual ValueTask<bool> LoadOverrideAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return ValueTask.FromResult(true);
    }

    protected virtual void UninitializeOverride()
    {
    }

    protected async ValueTask<IDisposable> EnterCriticalSectionAsync()
    {
        ThrowIfViewDisposed();
        IDisposable disposable = await CriticalSection.EnterAsync(CancellationToken).ConfigureAwait(false);
        ThrowIfViewDisposed();
        return disposable;
    }

    protected void MakeSubViewModel(ReadOnlySpan<ViewModel> subViewModels)
    {
        foreach (ViewModel subViewModel in subViewModels)
        {
            subViewModel.CancellationToken = CancellationToken;
            subViewModel.CriticalSection = CriticalSection;
            subViewModel.IsViewUnloaded = IsViewUnloaded;
        }
    }

    private void ThrowIfViewDisposed()
    {
        if (IsViewUnloaded.Value)
        {
            EllenException.OperationCanceled(SH.ViewModelViewDisposedOperationCancel);
        }
    }
}