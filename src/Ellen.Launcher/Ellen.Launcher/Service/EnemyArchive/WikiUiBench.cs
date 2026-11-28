// P5 UI 性能探针：ELLEN_WIKI_UI_BENCH=<out.json>
// 真实 WinUI 窗口里导航到敌人图鉴，测：进入页面 → 数据就绪 → 首帧 → 列表滚动帧间隔 → 分类切换 → 深链。
// 只在显式开启时运行；失败会写 error 字段后退出，不伪造数字。

using System.Diagnostics;
using System.IO;
using Ellen.Launcher.Service.Navigation;
using Ellen.Launcher.UI.Xaml.View.Page;
using Ellen.Launcher.ViewModel.Wiki;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace Ellen.Launcher.Service.EnemyArchive;

public static class WikiUiBench
{
    public const string EnvironmentVariable = "ELLEN_WIKI_UI_BENCH";

    /* 构建配置自证：Debug 与 Release 的帧率/首帧不能混着比。
       报告里没有这个字段，就等于默许「拿 Debug 数字当发版数字」。 */
#if DEBUG
    private const string BuildConfiguration = "debug";
#else
    private const string BuildConfiguration = "release";
#endif

    public static bool TryStart(Window window)
    {
        string? output = Environment.GetEnvironmentVariable(EnvironmentVariable);
        if (string.IsNullOrWhiteSpace(output))
        {
            return false;
        }

        _ = RunAsync(window, output);
        return true;
    }

    private static async Task RunAsync(Window window, string outputPath)
    {
        Stopwatch watch = Stopwatch.StartNew();
        // StartupProbe 与 bench 各用各的秒表；记录 bench 启动时 StartupProbe 的读数，两份 marks 才能对齐。
        double probeBaseMs = StartupProbe.Enabled ? StartupProbe.ElapsedMs : -1;
        List<(string Name, double Ms)> marks = [];
        try
        {
            IServiceProvider services = Ioc.Default;
            ITaskContext taskContext = services.GetRequiredService<ITaskContext>();
            INavigationService? navigation = services.GetService(typeof(INavigationService)) as INavigationService;

            await taskContext.SwitchToMainThreadAsync();
            marks.Add(("window-loaded", watch.Elapsed.TotalMilliseconds));

            // 布局 pass 探针挂在窗口根上：M9 的每个阻塞块都能问「这段时间里跑过几次布局」。
            RealizationProbe.AttachLayout(window.Content as FrameworkElement);

            /* 截图尺寸：默认跟窗口一致（4K 全屏截出来的图缩到聊天里看不清）。
               ELLEN_WIKI_UI_BENCH_SIZE=1440x920 可指定，仅影响取证图，不影响任何指标。 */
            if (Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_SIZE") is { Length: > 0 } sizeText)
            {
                string[] parts = sizeText.Split('x', StringSplitOptions.TrimEntries);
                if (parts.Length == 2
                    && int.TryParse(parts[0], out int shotWidth)
                    && int.TryParse(parts[1], out int shotHeight))
                {
                    window.AppWindow.Resize(new Windows.Graphics.SizeInt32(shotWidth, shotHeight));
                }
            }

            if (navigation is null)
            {
                throw new InvalidOperationException("INavigationService 不可用");
            }

            await navigation.NavigateAsync<WikiMonsterPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), false);
            marks.Add(("navigated", watch.Elapsed.TotalMilliseconds));

            /* M9 主线程空档取证（采样本体）：窗口从 navigated 起，覆盖「点进去 → 首屏有内容」全程。
               每次采样带 postAt/runAt、当时页面、前后 mark，尖峰直接钉到具体环节。
               页面名逐样本在 UI 回调里读 Frame.Content 类型名（O(1)，不走可视树，对测量污染可忽略）。 */
            List<double> renderTicks = [];
            List<(double PostAt, double RunAt, double Latency, string Page, string MarkBefore, string MarkAfter, double GcPauseMs, int Gen2)> dispatchSamples = [];
            double stallWindowStartMs = watch.Elapsed.TotalMilliseconds;
            bool stallSamplingStopped = false;
            void OnRenderTick(object? sender, object e)
            {
                renderTicks.Add(watch.Elapsed.TotalMilliseconds);
            }

            CompositionTarget.Rendering += OnRenderTick;
            Task latencyTask = Task.Run(async () =>
            {
                for (int i = 0; i < 160 && !stallSamplingStopped; i++)
                {
                    await Task.Delay(50);
                    TaskCompletionSource enqueued = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    double postAt = watch.Elapsed.TotalMilliseconds;

                    /* GC 采样：660ms 那种「无布局 / 无图片 / 无 mark / 无派发任务」的四无空窗，
                       最典型的成因就是一次阻塞式 GC——堆里刚被塞进几百张位图，恰好在这一刻回收。
                       这一行比 dotnet-trace 便宜三个数量级，先排除它再谈采样器。 */
                    double gcPauseBefore = GC.GetTotalPauseDuration().TotalMilliseconds;
                    int gen2Before = GC.CollectionCount(2);

                    string markBefore = StartupProbe.LastMarkName;
                    string pageNow = "<none>";
                    _ = window.DispatcherQueue.TryEnqueue(() =>
                    {
                        // window.Content 不是 Frame（MainView 多包了一层），且 Frame.Content 是逻辑子元素、
                        // 不一定出现在可视树里——所以要显式找 Frame 再读它的 Content（上一版直接
                        // `(window.Content as Frame)` 恒为 null，整列页面名退化成 <none>）。
                        pageNow = PageNameOf(window.Content as DependencyObject);
                        enqueued.TrySetResult();
                    });
                    await enqueued.Task;
                    double runAt = watch.Elapsed.TotalMilliseconds;
                    double gcPause = GC.GetTotalPauseDuration().TotalMilliseconds - gcPauseBefore;
                    int gen2 = GC.CollectionCount(2) - gen2Before;
                    dispatchSamples.Add((postAt, runAt, runAt - postAt, pageNow, markBefore, StartupProbe.LastMarkName, gcPause, gen2));
                }
            });

            WikiMonsterPage? page = null;
            WikiMonsterViewModel? vm = null;
            for (int i = 0; i < 240; i++)
            {
                await Task.Delay(50);
                await taskContext.SwitchToMainThreadAsync();
                page = FindPage<WikiMonsterPage>(window.Content as DependencyObject);
                vm = page?.DataContext as WikiMonsterViewModel;
                if (vm is not null && (vm.WebMonsters is { Count: > 0 } || (vm.IsLegacyMode && vm.Monsters is not null)))
                {
                    break;
                }
            }

            if (page is null || vm is null)
            {
                throw new InvalidOperationException("12s 内未找到 WikiMonsterPage / ViewModel");
            }

            marks.Add(("data-ready", watch.Elapsed.TotalMilliseconds));

            /* M9 收尾：数据就绪后再采 2s。窗口 = navigated → data-ready → +2s，覆盖「点进去 →
               首屏有内容」全程（上一版从 data-ready 起采，天然漏掉数据阶段，被证伪过一次）。 */
            await Task.Delay(2000);
            stallSamplingStopped = true;
            CompositionTarget.Rendering -= OnRenderTick;
            await latencyTask;
            double stallWindowEndMs = watch.Elapsed.TotalMilliseconds;
            List<double> dispatchLatencies = [.. dispatchSamples.Select(static s => s.Latency)];
            marks.Add(("stall-sample-done", watch.Elapsed.TotalMilliseconds));

            await WaitFramesAsync(taskContext, 2);
            marks.Add(("first-frame", watch.Elapsed.TotalMilliseconds));

            /* 取证用：先切到指定分类再截列表图。
               ELLEN_WIKI_UI_BENCH_CATEGORY=愚人众 → 用来验证「上游没有头像的条目直接留空」。 */
            string? pinnedCategory = Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_CATEGORY");
            if (pinnedCategory is { Length: > 0 } categoryName
                && vm.WebCategories is { Count: > 0 } benchCategories)
            {
                var target = benchCategories.FirstOrDefault(c => c.Name == categoryName);
                if (target is not null)
                {
                    vm.WebSelectedCategory = target;
                    await WaitFramesAsync(taskContext, 2);
                }
            }

            /* 取证用截图①：列表页（滚动/切分类之前，保证是 753 条全量列表顶部）。
               ELLEN_WIKI_UI_BENCH_SHOT=<png>；等 600ms 让图标解码完再截。 */
            string? shotListPath = Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_SHOT");
            if (!string.IsNullOrWhiteSpace(shotListPath))
            {
                try
                {
                    await Task.Delay(600);
                    await CaptureAsync(window, shotListPath).ConfigureAwait(true);
                    marks.Add(("shot-list", watch.Elapsed.TotalMilliseconds));
                }
                catch (Exception ex)
                {
                    marks.Add(($"shot-list-failed:{ex.GetType().Name}", watch.Elapsed.TotalMilliseconds));
                }
            }

            bool web = vm.IsWebMode && vm.WebMonsters is { Count: > 0 };
            ListView? list = page.FindName("WebMonsterList") as ListView;
            // 页面 Loaded 时若列表还在延迟内容里没进树，探针会漏挂；这里补一次（已挂过会跳过）。
            RealizationProbe.AttachControl(page, list!);
            int itemCount = web ? vm.WebMonsters!.Count : vm.Monsters?.Count ?? 0;

            // M4：程序化滚动 30 次，记录 Rendering 帧间隔
            ScrollStats scroll = new();
            if (web && list is not null && itemCount > 0)
            {
                scroll = await MeasureScrollAsync(taskContext, list, itemCount, 30);
            }

            // M5（UI 层）：切换分类，等到列表内容变化 + 2 帧
            double categoryMs = 0;
            int categoryCount = 0;
            if (web && pinnedCategory is null && vm.WebCategories is { Count: > 1 } categories)
            {
                Stopwatch cw = Stopwatch.StartNew();
                vm.WebSelectedCategory = categories[Math.Min(5, categories.Count - 1)];
                await WaitFramesAsync(taskContext, 2);
                categoryMs = cw.Elapsed.TotalMilliseconds;
                categoryCount = vm.WebMonsters?.Count ?? 0;
            }

            // M6（UI 层）：切换选中项（顺带把等级滑块重算一次；深链调试框已移除）
            double deepLinkMs = 0;
            string deepLinkResult = string.Empty;
            if (web && vm.WebMonsters is { Count: > 1 } benchMonsters)
            {
                Stopwatch dw = Stopwatch.StartNew();
                // ELLEN_WIKI_UI_BENCH_ITEM=<name>：按名字选中（取证特定敌人，比如「女士」）
                int pickIndex = Math.Min(1, benchMonsters.Count - 1);
                string? wanted = Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_ITEM");
                if (!string.IsNullOrWhiteSpace(wanted))
                {
                    int hit = benchMonsters.ToList().FindIndex(m => m.Name == wanted);
                    if (hit >= 0)
                    {
                        pickIndex = hit;
                    }
                }

                vm.WebCurrentItem = benchMonsters[pickIndex];
                await WaitFramesAsync(taskContext, 2);
                deepLinkMs = dw.Elapsed.TotalMilliseconds;
                deepLinkResult = vm.WebBaseValueInfo?.CurrentLevelFormatted ?? string.Empty;
            }

            /* 取证用截图②-早：切完选中项立刻截（约 60ms），用来复现「点开敌人闪一下」。
               ELLEN_WIKI_UI_BENCH_SHOT_DETAIL_EARLY=<png>；和 1.6s 后那张对比就知道闪的是哪块。 */
            string? shotDetailEarlyPath = Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_SHOT_DETAIL_EARLY");
            if (!string.IsNullOrWhiteSpace(shotDetailEarlyPath))
            {
                try
                {
                    await Task.Delay(60);
                    await CaptureAsync(window, shotDetailEarlyPath).ConfigureAwait(true);
                    marks.Add(("shot-detail-early", watch.Elapsed.TotalMilliseconds));
                }
                catch (Exception ex)
                {
                    marks.Add(($"shot-detail-early-failed:{ex.GetType().Name}", watch.Elapsed.TotalMilliseconds));
                }
            }

            /* 取证用截图②：详情页（深链之后）。ELLEN_WIKI_UI_BENCH_SHOT_DETAIL=<png>。
               离线且未缓存时这里应是随包 256px 预览 + 一行「离线：显示随包 256px 预览」说明。 */
            string? shotDetailPath = Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_SHOT_DETAIL");
            if (!string.IsNullOrWhiteSpace(shotDetailPath))
            {
                try
                {
                    // 大图（reference*.png）解码比列表小图慢得多，400ms 常常只截到「有版位没画面」。
                    await Task.Delay(1600);
                    await CaptureAsync(window, shotDetailPath).ConfigureAwait(true);
                    marks.Add(("shot-detail", watch.Elapsed.TotalMilliseconds));
                }
                catch (Exception ex)
                {
                    marks.Add(($"shot-detail-failed:{ex.GetType().Name}", watch.Elapsed.TotalMilliseconds));
                }
            }

            /* 取证用截图③：详情页滚到底（一图流 + 技能栏）。
               ELLEN_WIKI_UI_BENCH_SHOT_DETAIL_BOTTOM=<png>；用来证明大图与技能图标真的渲染出来了，
               顶部那张看不到这两块。 */
            string? shotDetailBottomPath = Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_SHOT_DETAIL_BOTTOM");
            if (!string.IsNullOrWhiteSpace(shotDetailBottomPath))
            {
                try
                {
                    if (page.FindName("WebDetailScroll") is ScrollViewer detailScroll)
                    {
                        detailScroll.UpdateLayout();
                        detailScroll.ChangeView(null, detailScroll.ScrollableHeight, null, disableAnimation: true);
                    }

                    await Task.Delay(800);
                    await CaptureAsync(window, shotDetailBottomPath).ConfigureAwait(true);
                    marks.Add(("shot-detail-bottom", watch.Elapsed.TotalMilliseconds));
                }
                catch (Exception ex)
                {
                    marks.Add(($"shot-detail-bottom-failed:{ex.GetType().Name}", watch.Elapsed.TotalMilliseconds));
                }
            }

            /* 静置观察：ELLEN_WIKI_UI_BENCH_SETTLE_MS=6000
               用来确认「后台同步完成」不会再重建列表 —— 重建会让 ListView 重实现、当前项换实例，
               用户看到的就是点开敌人后闪一下。增量必须是 0；>0 说明防抖判据失效。 */
            int rebuildsBeforeSettle = vm.CatalogRebuilds;
            int constSettleMs = 0;
            if (int.TryParse(Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_SETTLE_MS"), out int parsedSettle) && parsedSettle > 0)
            {
                constSettleMs = parsedSettle;
                await Task.Delay(parsedSettle);
                await taskContext.SwitchToMainThreadAsync();
                marks.Add(("settled", watch.Elapsed.TotalMilliseconds));
            }

            int rebuildsAfterSettle = vm.CatalogRebuilds;

            /* M7（P2-3 验证）：AvatarPropertyPage NavigationCacheMode=Required 冷/热两进对比。
               ELLEN_WIKI_UI_BENCH_AVATAR=1 开启。冷进 = 全量实例化；离开（去设置页）再回来 =
               命中 Frame 缓存，新实例化容器数应接近 0，耗时显著低于冷进。 */
            double avatarFirstMs = 0;
            double avatarSecondMs = 0;
            int avatarFirstContainers = 0;
            int avatarSecondNewContainers = 0;
            if (Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_AVATAR") is "1")
            {
                Stopwatch cold = Stopwatch.StartNew();
                await navigation.NavigateAsync<AvatarPropertyPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), false);
                avatarFirstContainers = await AwaitCachedPageStableAsync<AvatarPropertyPage>(taskContext, window, "AvatarPropertyPage");
                avatarFirstMs = cold.Elapsed.TotalMilliseconds;
                marks.Add(("avatar-cold-done", watch.Elapsed.TotalMilliseconds));

                Stopwatch warm = Stopwatch.StartNew();
                await navigation.NavigateAsync<SettingPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), false);
                await navigation.NavigateAsync<AvatarPropertyPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), false);
                _ = await AwaitCachedPageStableAsync<AvatarPropertyPage>(taskContext, window, "AvatarPropertyPage");
                avatarSecondMs = warm.Elapsed.TotalMilliseconds;
                avatarSecondNewContainers = RealizationProbe.CountFor("AvatarPropertyPage") - avatarFirstContainers;
                marks.Add(("avatar-warm-done", watch.Elapsed.TotalMilliseconds));
            }

            /* M8：WikiMonsterPage 缓存热回验证。ELLEN_WIKI_UI_BENCH_WIKI_WARM=1 开启。
               冷进的容器数已在前面 realize marks 里累积，这里只测「去设置页再回来」的回归耗时与新增容器数。 */
            double wikiWarmMs = 0;
            int wikiWarmNewContainers = 0;
            if (Environment.GetEnvironmentVariable("ELLEN_WIKI_UI_BENCH_WIKI_WARM") is "1")
            {
                int wikiContainersBeforeWarm = RealizationProbe.CountFor("WikiMonsterPage");
                Stopwatch warm = Stopwatch.StartNew();
                await navigation.NavigateAsync<SettingPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), false);
                await navigation.NavigateAsync<WikiMonsterPage>(new NavigationExtraData(new DrillInNavigationTransitionInfo()), false);
                _ = await AwaitCachedPageStableAsync<WikiMonsterPage>(taskContext, window, "WikiMonsterPage");
                wikiWarmMs = warm.Elapsed.TotalMilliseconds;
                wikiWarmNewContainers = RealizationProbe.CountFor("WikiMonsterPage") - wikiContainersBeforeWarm;
                marks.Add(("wiki-warm-done", watch.Elapsed.TotalMilliseconds));
            }

            var payload = new
            {
                schema = "wiki-ui-bench-v1",
                generatedAt = DateTimeOffset.Now.ToString("O"),
                build = BuildConfiguration,
                ok = true,
                webMode = vm.IsWebMode,
                itemCount,
                catalogRebuildsBeforeSettle = rebuildsBeforeSettle,
                catalogRebuildsAfterSettle = rebuildsAfterSettle,
                catalogRebuildsDelta = rebuildsAfterSettle - rebuildsBeforeSettle,
                settleMs = constSettleMs,
                // 详情取证：技能图标是否真的解析出 URI（{} 绑定错了不会报错，只能靠这个字段核对）
                currentItem = web ? vm.WebCurrentItem?.Name : null,
                catalogRebuilds = vm.CatalogRebuilds,
                skillCount = web ? vm.WebCurrentItem?.Skills.Count ?? 0 : 0,
                skillIconCount = web ? vm.WebCurrentItem?.Skills.Count(static s => s.HasIcon) ?? 0 : 0,
                skillIconSample = web ? vm.WebCurrentItem?.Skills.FirstOrDefault(static s => s.HasIcon)?.IconUri : null,
                artUri = web ? vm.WebCurrentItem?.ArtUri : null,
                marks = marks.Select(m => new { m.Name, ms = Math.Round(m.Ms, 3) }),
                // 门禁可复核字段：fpsSamples / droppedFrames / durationSeconds（仅 {ok:true} 不认）。
                fpsSamples = scroll.FpsSamples,
                droppedFrames = scroll.DroppedFrames,
                durationSeconds = Math.Round(scroll.DurationMs / 1000.0, 2),
                M4_scroll = new
                {
                    frames = scroll.Frames,
                    avgFrameMs = Math.Round(scroll.AvgMs, 3),
                    p95FrameMs = Math.Round(scroll.P95Ms, 3),
                    maxFrameMs = Math.Round(scroll.MaxMs, 3),
                    realizedContainers = scroll.Realized,
                    scrolls = scroll.Scrolls,
                    droppedFrameThresholdMs = 25.0,
                    note = scroll.Frames == 0 ? "未采到帧（列表未实例化或滚动无重绘）" : "CompositionTarget.Rendering 帧间隔",
                },
                M5_categorySwitch = new { ms = Math.Round(categoryMs, 3), items = categoryCount },
                M6_selectItem = new { ms = Math.Round(deepLinkMs, 3), level = deepLinkResult },
                M7_avatarCache = new
                {
                    firstEntryMs = Math.Round(avatarFirstMs, 3),
                    firstEntryContainers = avatarFirstContainers,
                    secondEntryMs = Math.Round(avatarSecondMs, 3),
                    secondEntryNewContainers = avatarSecondNewContainers,
                },
                M8_wikiCache = new
                {
                    warmMs = Math.Round(wikiWarmMs, 3),
                    newContainers = wikiWarmNewContainers,
                },
                M9_stallProbe = new
                {
                    renderTickIntervals = renderTicks.Zip(renderTicks.Skip(1), static (a, b) => Math.Round(b - a, 1)).Take(30),
                    renderTickCount = renderTicks.Count,
                    dispatchLatencyP50 = dispatchLatencies.Count > 0 ? Math.Round(Percentile(dispatchLatencies, 0.5), 1) : -1,
                    dispatchLatencyP95 = dispatchLatencies.Count > 0 ? Math.Round(Percentile(dispatchLatencies, 0.95), 1) : -1,
                    dispatchLatencyMax = dispatchLatencies.Count > 0 ? Math.Round(dispatchLatencies.Max(), 1) : -1,
                    // 累计延迟 / 窗口长度 = UI 线程被占用的比例。单看 max 会漏掉「十几次 30-60ms」这种
                    // 更常见、也更影响跟手性的形态。
                    dispatchLatencySum = Math.Round(dispatchLatencies.Sum(), 1),
                    dispatchBusyRatio = stallWindowEndMs > stallWindowStartMs
                        ? Math.Round(dispatchLatencies.Sum() / (stallWindowEndMs - stallWindowStartMs), 3)
                        : -1,
                    windowBenchMs = new { start = Math.Round(stallWindowStartMs, 1), end = Math.Round(stallWindowEndMs, 1) },
                    // 窗口内的 GC 停顿时长与 gen2 次数：与 dispatchLatencySum 直接对照即可判断
                    // 「阻塞是 GC 还是业务代码」——两者接近就说明几乎全部时间花在回收上。
                    gcPauseTotalMs = Math.Round(dispatchSamples.Sum(static s => s.GcPauseMs), 1),
                    gen2Total = dispatchSamples.Sum(static s => s.Gen2),
                    // 每次采样：起止时刻 + 当时页面 + 夹住它的两条 mark + 块内布局 pass 次数。
                    // layoutPasses=0 → 这段时间主线程不是在跑布局（绑定/解码/VM/别的控件），
                    // >0 → 布局确实在里面跑，才轮到布局背锅。这是「713ms 是不是布局」的判据。
                    dispatchSamples = dispatchSamples.Select(s => new
                    {
                        postAt = Math.Round(s.PostAt, 1),
                        runAt = Math.Round(s.RunAt, 1),
                        latency = Math.Round(s.Latency, 1),
                        page = s.Page,
                        layoutPasses = probeBaseMs >= 0
                            ? RealizationProbe.CountLayoutPasses(s.PostAt + probeBaseMs, s.RunAt + probeBaseMs)
                            : -1,
                        // LayoutUpdated 是 pass 结束事件：块内 0 次 + 块后紧跟 1 次 = 这段时间被一个长 pass 括住，
                        // 那它大概率就是布局。只看块内次数会把这种情形误判成「无布局」。
                        layoutPassEndedAfterMs = probeBaseMs >= 0
                            ? RealizationProbe.FirstLayoutPassAfter(s.RunAt + probeBaseMs)
                            : -1,
                        layoutPassBeforeMs = probeBaseMs >= 0
                            ? RealizationProbe.LastLayoutPassBefore(s.PostAt + probeBaseMs)
                            : -1,
                        gcPauseMs = Math.Round(s.GcPauseMs, 1),
                        gen2 = s.Gen2,
                        markBefore = s.MarkBefore,
                        markAfter = s.MarkAfter,
                    }),
                    layoutTickCount = RealizationProbe.LayoutTickCount,
                    // 间隔最大的几次布局：atMs 是 StartupProbe 时钟，和 marks 同一把尺。
                    layoutTopGaps = RealizationProbe.TopLayoutGaps(8),
                },
                // 图片归因：A/B（ELLEN_BENCH_NO_IMAGES=1）证明图片占了多少阻塞之后，
                // 这里再回答「那些图片工作是不是给已经离开可视树的控件做的」。
                imageStats = new
                {
                    imagesDisabled = Environment.GetEnvironmentVariable("ELLEN_BENCH_NO_IMAGES") == "1",
                    setSourceCalls = Ellen.Launcher.UI.Xaml.Control.Image.CachedImage.SetSourceCalls,
                    detachedCompletions = Ellen.Launcher.UI.Xaml.Control.Image.CachedImage.DetachedCompletions,
                },
                // P0：把 ScopedPage/ViewModel/容器实例化三类埋点合并进报告，一次运行出齐基线。
                startupProbe = StartupProbe.Enabled
                    ? new
                    {
                        baseMsAtBenchStart = Math.Round(probeBaseMs, 3),
                        marks = StartupProbe.GetMarksSnapshot().Select(static m => new { m.Name, m.Ms }),
                        realizationSummaries = RealizationProbe.Summaries(),
                    }
                    : null,
                realizationTimeline = RealizationProbe.TimelineEntries(),
                // P3 图片归因：逐张附着样本（Ms/名称/解码宽/耗时），与 M9 阻塞块求交。
                imageSamples = StartupProbe.Enabled
                    ? StartupProbe.GetImageSamples().Select(static s => new { s.Ms, s.Name, s.DecodeLength, s.DurationMs, s.FromFile })
                    : null,
                totalMs = Math.Round(watch.Elapsed.TotalMilliseconds, 1),
            };

            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
            File.WriteAllText(outputPath, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(outputPath))!);
                File.WriteAllText(outputPath, JsonSerializer.Serialize(new
                {
                    schema = "wiki-ui-bench-v1",
                    generatedAt = DateTimeOffset.Now.ToString("O"),
                    build = BuildConfiguration,
                    ok = false,
                    error = ex.ToString(),
                    marks = marks.Select(m => new { m.Name, ms = Math.Round(m.Ms, 3) }),
                    totalMs = Math.Round(watch.Elapsed.TotalMilliseconds, 1),
                }, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (IOException)
            {
            }
        }
        finally
        {
            // Environment.Exit 之前强制落盘：最后一段容器实例化数据可能还没被 mark 触发过重写。
            StartupProbe.Flush();
            Environment.Exit(0);
        }
    }

    /// <summary>把窗口内容渲染成 PNG（WinRT RenderTargetBitmap + BitmapEncoder，进程内完成）。</summary>
    private static async Task CaptureAsync(Window window, string path)
    {
        string full = Path.GetFullPath(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);

        Microsoft.UI.Xaml.Media.Imaging.RenderTargetBitmap bitmap = new();
        await bitmap.RenderAsync((UIElement)window.Content);
        Windows.Storage.Streams.IBuffer buffer = await bitmap.GetPixelsAsync();
        byte[] pixels;
        Windows.Security.Cryptography.CryptographicBuffer.CopyToByteArray(buffer, out pixels!);

        Windows.Storage.StorageFolder folder = await Windows.Storage.StorageFolder.GetFolderFromPathAsync(Path.GetDirectoryName(full)!);
        Windows.Storage.StorageFile file = await folder.CreateFileAsync(Path.GetFileName(full), Windows.Storage.CreationCollisionOption.ReplaceExisting);
        using Windows.Storage.Streams.IRandomAccessStream stream = await file.OpenAsync(Windows.Storage.FileAccessMode.ReadWrite);
        Windows.Graphics.Imaging.BitmapEncoder encoder =
            await Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(Windows.Graphics.Imaging.BitmapEncoder.PngEncoderId, stream);
        encoder.SetPixelData(
            Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8,
            /* 用 Ignore 而不是 Premultiplied：XAML 根没有不透明底色，预乘会让整页发灰、图片看着像占位图，
               截图就无法作为「缩略图真的渲染出来」的证据。 */
            Windows.Graphics.Imaging.BitmapAlphaMode.Ignore,
            (uint)bitmap.PixelWidth,
            (uint)bitmap.PixelHeight,
            96,
            96,
            pixels);
        await encoder.FlushAsync();
    }

    private static async Task<ScrollStats> MeasureScrollAsync(ITaskContext taskContext, ListView list, int itemCount, int scrolls)
    {
        List<double> deltas = [];
        double last = -1;
        void OnRendering(object? sender, object e)
        {
            double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency * 1000;
            if (last >= 0)
            {
                deltas.Add(now - last);
            }

            last = now;
        }

        CompositionTarget.Rendering += OnRendering;
        for (int i = 0; i < scrolls; i++)
        {
            int index = (int)((long)i * itemCount / scrolls);
            list.ScrollIntoView(list.Items[index]);
            await Task.Delay(16);
            await taskContext.SwitchToMainThreadAsync();
        }

        await WaitFramesAsync(taskContext, 2);
        CompositionTarget.Rendering -= OnRendering;

        if (deltas.Count == 0)
        {
            return new ScrollStats { Scrolls = scrolls, Realized = list.ItemsPanelRoot?.Children.Count ?? 0 };
        }

        deltas.Sort();
        int p95Index = Math.Min(deltas.Count - 1, (int)Math.Ceiling(deltas.Count * 0.95) - 1);
        double durationMs = deltas.Sum();
        List<double> fpsSamples = [.. deltas.Where(static d => d > 0).Select(static d => Math.Round(1000.0 / d, 1))];
        int dropped = deltas.Count(static d => d > 25.0);
        return new ScrollStats
        {
            Frames = deltas.Count,
            AvgMs = deltas.Average(),
            P95Ms = deltas[p95Index],
            MaxMs = deltas[^1],
            Realized = list.ItemsPanelRoot?.Children.Count ?? 0,
            Scrolls = scrolls,
            FpsSamples = fpsSamples,
            DroppedFrames = dropped,
            DurationMs = durationMs,
        };
    }

    private static async Task WaitFramesAsync(ITaskContext taskContext, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            TaskCompletionSource tick = new(TaskCreationOptions.RunContinuationsAsynchronously);
            void OnRendering(object? sender, object e)
            {
                CompositionTarget.Rendering -= OnRendering;
                tick.TrySetResult();
            }

            CompositionTarget.Rendering += OnRendering;
            // 兜底 150ms：合成器空闲时 CompositionTarget.Rendering 不会触发，兜底太长会把
            // 「渲染 tick 不存在」误报成「主线程被占满」（500ms×2 恰好造出 ~1s 假空档）。
            await Task.WhenAny(tick.Task, Task.Delay(150)).ConfigureAwait(false);
            await taskContext.SwitchToMainThreadAsync();
        }
    }

    private static async Task<int> WaitForRealizationStableAsyncUnused(string keyFragment)
    {
        int last = -1;
        int stable = 0;
        for (int i = 0; i < 100 && stable < 3; i++)
        {
            await Task.Delay(300);
            int count = RealizationProbe.CountFor(keyFragment);
            if (count > 0 && count == last)
            {
                stable++;
            }
            else
            {
                stable = 0;
            }

            last = count;
        }

        return last < 0 ? 0 : last;
    }

    private static double Percentile(List<double> values, double p)
    {
        if (values.Count == 0)
        {
            return 0;
        }

        List<double> sorted = [.. values];
        sorted.Sort();
        int index = Math.Min(sorted.Count - 1, Math.Max(0, (int)Math.Ceiling(sorted.Count * p) - 1));
        return sorted[index];
    }

    /// <summary>
    /// 当前 Frame 承载的页面名（UI 线程）。先找 Frame 读它的 Content 类型——Frame.Content 是逻辑
    /// 子元素，不保证出现在可视树里；找不到 Frame 再退回可视树里的第一个 Page。
    /// </summary>
    private static string PageNameOf(DependencyObject? root)
    {
        if (root is null)
        {
            return "<none>";
        }

        if (FindDescendant<Frame>(root) is { Content: { } frameContent })
        {
            return frameContent.GetType().Name;
        }

        return FindDescendant<Page>(root)?.GetType().Name ?? "<none>";
    }

    private static T? FindDescendant<T>(DependencyObject? root)
        where T : DependencyObject
    {
        if (root is null)
        {
            return null;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindDescendant<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static T? FindPage<T>(DependencyObject? root)
        where T : Page
    {        if (root is null)
        {
            return null;
        }

        if (root is T page)
        {
            return page;
        }

        if (root is Frame { Content: T framePage })
        {
            return framePage;
        }

        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            T? found = FindPage<T>(VisualTreeHelper.GetChild(root, i));
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// M7/M8 助手：等 TPage 的 VM 数据就绪（IsInitialized）→ Rescan 可视树挂接延迟内容里的列表
    /// → 等容器实例化计数稳定。返回最终计数；计数始终为 0 时按稳定判据短路，不再空等 30s。
    /// </summary>
    private static async Task<int> AwaitCachedPageStableAsync<TPage>(ITaskContext taskContext, Window window, string keyFragment)
        where TPage : Page
    {
        bool dataReady = false;
        int last = -1;
        int stable = 0;
        for (int i = 0; i < 200 && stable < (dataReady ? 3 : 8); i++)
        {
            await Task.Delay(100);
            await taskContext.SwitchToMainThreadAsync();

            TPage? page = FindPage<TPage>(window.Content as DependencyObject);
            if (page is null)
            {
                continue;
            }

            if (!dataReady)
            {
                if (page.DataContext is Ellen.Launcher.ViewModel.Abstraction.ViewModel { IsInitialized: true })
                {
                    dataReady = true;
                    RealizationProbe.Rescan(page);
                }

                continue;
            }

            int count = RealizationProbe.CountFor(keyFragment);
            if (count > 0 && count == last)
            {
                stable++;
            }
            else if (count == 0)
            {
                stable++;
            }
            else
            {
                stable = 0;
            }

            last = count;
        }

        return Math.Max(0, last);
    }

    private sealed class ScrollStats
    {
        public int Frames { get; init; }
        public double AvgMs { get; init; }
        public double P95Ms { get; init; }
        public double MaxMs { get; init; }
        public int Realized { get; init; }
        public int Scrolls { get; init; }
        public IReadOnlyList<double> FpsSamples { get; init; } = [];
        public int DroppedFrames { get; init; }
        public double DurationMs { get; init; }
    }
}
