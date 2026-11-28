// P0 容器实例化探针：记录 ListViewBase.ContainerContentChanging / ItemsRepeater.ElementPrepared
// 的时间点与相邻间隔。7.2.0.8 复盘的教训是「只做 N+1 和后台化，用户仍反馈不跟手」——只有逐容器
// 的实例化间隔才能定位到底卡在哪个模板（单张 40-55ms 是当时的量化结论，本探针用于复核与对比）。
// 只在 StartupProbe 开启（ELLEN_STARTUP_PROBE=<json 路径>）时工作，不影响正常运行。

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace Ellen.Launcher.Service.EnemyArchive;

public static class RealizationProbe
{
    private const int MaxEntriesPerTimeline = 4096;
    private const int MarkStride = 64;
    private const int MaxLayoutTicks = 8192;

    private static readonly object Gate = new();
    private static readonly Dictionary<string, Timeline> Timelines = [];
    private static readonly HashSet<object> HookedControls = [];
    private static readonly List<double> LayoutTicks = [];
    private static bool layoutHooked;

    /// <summary>
    /// 布局 pass 探针：挂 LayoutUpdated，记录每次布局 pass 结束的时刻（StartupProbe 时钟）。
    /// 用途是把 M9 的阻塞块和「这段时间里到底跑没跑布局」对齐：块内 layoutPasses=0 说明占住
    /// 主线程的不是布局（绑定 / 解码 / VM），不为 0 才轮到布局背锅。挂 window.Content 即可覆盖
    /// 整个可视树，不必逐页挂——页面在导航中换掉也不影响（LayoutUpdated 属于根元素）。
    /// </summary>
    public static void AttachLayout(FrameworkElement? root)
    {
        if (!StartupProbe.Enabled || layoutHooked || root is null)
        {
            return;
        }

        layoutHooked = true;
        root.LayoutUpdated += static (_, _) =>
        {
            double ms = StartupProbe.ElapsedMs;
            lock (Gate)
            {
                if (LayoutTicks.Count < MaxLayoutTicks)
                {
                    LayoutTicks.Add(ms);
                }
            }
        };
    }

    /// <summary>区间内的布局 pass 次数（含端点）。</summary>
    public static int CountLayoutPasses(double startMs, double endMs)
    {
        lock (Gate)
        {
            int count = 0;
            foreach (double ms in LayoutTicks)
            {
                if (ms >= startMs && ms <= endMs)
                {
                    count++;
                }
            }

            return count;
        }
    }

    /// <summary>最大的若干个布局 pass 间隔：间隔大 = 这段时间里没有布局在跑（可能是纯等待，也可能是别的活）。</summary>
    public static IReadOnlyList<LayoutGap> TopLayoutGaps(int take)
    {
        lock (Gate)
        {
            return
            [
                .. LayoutTicks
                    .Skip(1)
                    .Zip(LayoutTicks, static (now, prev) => new LayoutGap(now, Math.Round(now - prev, 1)))
                    .OrderByDescending(static g => g.GapMs)
                    .Take(take),
            ];
        }
    }

    /// <summary>
    /// 区间之后最近一次布局 pass 的间隔（ms）；没有则 -1。
    /// LayoutUpdated 是「pass 结束」事件，所以一段很长的布局 pass 会表现为「块内 0 次、块后紧跟 1 次」——
    /// 只看块内次数会把布局误判成「无布局」。这个值配合 <see cref="LastLayoutPassBefore"/> 才能判括住。
    /// </summary>
    public static double FirstLayoutPassAfter(double ms)
    {
        lock (Gate)
        {
            foreach (double tick in LayoutTicks)
            {
                if (tick > ms)
                {
                    return Math.Round(tick - ms, 1);
                }
            }

            return -1;
        }
    }

    /// <summary>区间之前最近一次布局 pass 的间隔（ms）；没有则 -1。</summary>
    public static double LastLayoutPassBefore(double ms)
    {
        lock (Gate)
        {
            double last = -1;
            foreach (double tick in LayoutTicks)
            {
                if (tick >= ms)
                {
                    break;
                }

                last = tick;
            }

            return last < 0 ? -1 : Math.Round(ms - last, 1);
        }
    }

    public static int LayoutTickCount
    {
        get
        {
            lock (Gate)
            {
                return LayoutTicks.Count;
            }
        }
    }

    /// <summary>页面 Loaded 后调用：扫描可视树挂接实例化事件。探针未开启时零开销直接返回。</summary>
    public static void Attach(FrameworkElement root)
    {
        if (!StartupProbe.Enabled)
        {
            return;
        }

        root.Loaded += OnRootLoaded;
    }

    /// <summary>立即重扫可视树（延迟内容/x:Load 的列表进树后由 bench 主动调用；已挂过的控件跳过）。</summary>
    public static void Rescan(FrameworkElement root)
    {
        if (!StartupProbe.Enabled)
        {
            return;
        }

        Walk(root, root.GetType().Name);
    }

    /// <summary>补充挂接单个控件（bench 后期才发现的列表用；已挂过会跳过）。</summary>
    public static void AttachControl(FrameworkElement root, object? control)
    {
        if (!StartupProbe.Enabled || control is null)
        {
            return;
        }

        Hook(root.GetType().Name, control);
    }

    /// <summary>按 key 片段（如页面名）查询「首次实例化」计数（不含重绑）；bench 用相邻两次读数之差验证缓存命中。</summary>
    public static int CountFor(string keyFragment)
    {
        lock (Gate)
        {
            return Timelines.FirstOrDefault(kv => kv.Key.Contains(keyFragment)).Value?.RealizedCount ?? 0;
        }
    }

    /// <summary>汇总：每个「页面:控件」一条，含间隔分布。StartupProbe.Write 与 bench 报告共用。</summary>
    public static IReadOnlyList<RealizationSummary> Summaries()
    {
        lock (Gate)
        {
            return [.. Timelines.Values.Select(BuildSummary)];
        }
    }

    /// <summary>完整时间线（逐容器：序号 / 时刻 / 与上一容器的间隔），供 bench 报告输出。</summary>
    public static IReadOnlyList<RealizationEntry> TimelineEntries()
    {
        lock (Gate)
        {
            return [.. Timelines.Values.SelectMany(static t => t.Entries)];
        }
    }

    private static void OnRootLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement root)
        {
            return;
        }

        root.Loaded -= OnRootLoaded;
        Walk(root, root.GetType().Name);
    }

    private static void Walk(DependencyObject node, string pageName)
    {
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(node, i);
            if (child is ListViewBase or ItemsRepeater)
            {
                Hook(pageName, child);
            }

            Walk(child, pageName);
        }
    }

    private static void Hook(string pageName, object control)
    {
        if (!HookedControls.Add(control))
        {
            return;
        }

        string controlName = control is FrameworkElement { Name: { Length: > 0 } name }
            ? name
            : control.GetType().Name;
        string key = $"{pageName}:{controlName}";

        Timeline timeline;
        lock (Gate)
        {
            if (!Timelines.TryGetValue(key, out timeline!))
            {
                timeline = new Timeline(key);
                Timelines.Add(key, timeline);
            }
        }

        switch (control)
        {
            case ListViewBase list:
                list.ContainerContentChanging += (_, args) =>
                {
                    // phase 0 且不在回收队列。注意：回收容器绑定新条目时 InRecycleQueue 也是 false，
                    // 该事件照样触发——所以必须用容器实例身份去重（见 Record），不能靠这个过滤挡复用。
                    if (args.InRecycleQueue || args.Phase != 0)
                    {
                        return;
                    }

                    Record(timeline, args.ItemContainer);
                };
                break;

            case ItemsRepeater repeater:
                repeater.ElementPrepared += (_, args) => Record(timeline, args.Element);
                break;
        }
    }

    private static void Record(Timeline timeline, object? container)
    {
        double ms = StartupProbe.ElapsedMs;
        lock (Gate)
        {
            if (timeline.Entries.Count >= MaxEntriesPerTimeline)
            {
                return;
            }

            /* 口径：只有容器实例第一次出现才算「实例化」；同一容器再次出现（虚拟化回收后
               重绑新条目）记「重绑」。7.2.0.8 的 40-55ms 单卡成本只适用于前者——
               把两者混在一个计数里会得出「704 个容器被实例化」这类错误结论（实测重绑
               间隔 P50=0.055ms，比实例化便宜三个数量级）。 */
            bool isReuse = container is not null && !timeline.Seen.Add(container);
            int index = timeline.Entries.Count;
            int realized = timeline.RealizedCount;
            double gap = index == 0 ? 0 : ms - timeline.Entries[^1].Ms;
            timeline.Entries.Add(new RealizationEntry(timeline.Key, index, Math.Round(ms, 3), Math.Round(gap, 3), isReuse));

            if (!isReuse)
            {
                timeline.RealizedCount++;
            }

            // 完整时间线不逐条进 marks（几千条会反复触发 JSON 重写）；只记首条和每 64 条一个节拍点，
            // 让 StartupProbe 的 marks 流有时间骨架，分布细节走 Summaries/Timeline。
            if (!isReuse && (realized == 0 || realized % MarkStride == 0))
            {
                StartupProbe.Mark($"realize:{timeline.Key}:{realized}");
            }
        }
    }

    private static RealizationSummary BuildSummary(Timeline timeline)
    {
        // 只统计「首次实例化」事件的间隔——重绑间隔（P50 ~0.05ms）混进来会把分布压成假 0。
        List<double> instantiatedMs = [.. timeline.Entries.Where(static e => !e.IsReuse).Select(static e => e.Ms)];
        List<double> gaps = [.. instantiatedMs.Skip(1).Zip(instantiatedMs, static (now, prev) => now - prev)];
        gaps.Sort(static (a, b) => a.CompareTo(b));

        double Percentile(double p)
        {
            if (gaps.Count == 0)
            {
                return 0;
            }

            int index = Math.Min(gaps.Count - 1, (int)Math.Ceiling(gaps.Count * p) - 1);
            return gaps[Math.Max(0, index)];
        }

        return new RealizationSummary
        {
            Key = timeline.Key,
            Count = timeline.RealizedCount,
            RebindCount = timeline.Entries.Count - timeline.RealizedCount,
            FirstMs = instantiatedMs.Count > 0 ? instantiatedMs[0] : 0,
            LastMs = instantiatedMs.Count > 0 ? instantiatedMs[^1] : 0,
            SpanMs = instantiatedMs.Count > 1 ? instantiatedMs[^1] - instantiatedMs[0] : 0,
            P50GapMs = Math.Round(Percentile(0.5), 3),
            P95GapMs = Math.Round(Percentile(0.95), 3),
            MaxGapMs = Math.Round(gaps.Count > 0 ? gaps[^1] : 0, 3),
        };
    }

    private sealed class Timeline(string key)
    {
        public string Key { get; } = key;
        public List<RealizationEntry> Entries { get; } = [];
        public HashSet<object> Seen { get; } = new(ReferenceEqualityComparer.Instance);
        public int RealizedCount { get; set; }
    }
}

public sealed class RealizationEntry(string key, int index, double ms, double gapMs, bool isReuse)
{
    public string Key { get; } = key;
    public int Index { get; } = index;
    public double Ms { get; } = ms;
    public double GapMs { get; } = gapMs;
    public bool IsReuse { get; } = isReuse;
}

public sealed class RealizationSummary
{
    public string Key { get; init; } = string.Empty;
    public int Count { get; init; }
    public int RebindCount { get; init; }
    public double FirstMs { get; init; }
    public double LastMs { get; init; }
    public double SpanMs { get; init; }
    public double P50GapMs { get; init; }
    public double P95GapMs { get; init; }
    public double MaxGapMs { get; init; }
}

/// <summary>相邻两次布局 pass 的间隔（now = 后一次的时刻，单位 ms，StartupProbe 时钟）。</summary>
public sealed class LayoutGap(double atMs, double gapMs)
{
    public double AtMs { get; } = atMs;
    public double GapMs { get; } = gapMs;
}
