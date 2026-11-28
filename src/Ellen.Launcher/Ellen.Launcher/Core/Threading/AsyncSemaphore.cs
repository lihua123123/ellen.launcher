// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Ellen.Launcher.Core.Threading;

// https://devblogs.microsoft.com/pfxteam/building-async-coordination-primitives-part-5-asyncsemaphore/
[SuppressMessage("", "SH003")]
public sealed class AsyncSemaphore
{
    private readonly Queue<TaskCompletionSource> waiters = [];
    private readonly int maxCount;
    private int currentCount;

    public AsyncSemaphore(int initialCount, int maxCount = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(initialCount);
        currentCount = initialCount;
        this.maxCount = maxCount;
    }

    public Task WaitAsync()
    {
        lock (waiters)
        {
            if (currentCount > 0)
            {
                --currentCount;
                return Task.CompletedTask;
            }

            // RunContinuationsAsynchronously：锁释放时等待者的后续代码必须离开释放线程。
            // 不加的话，Release()（常在 UI 线程）会内联执行下一个等锁者的续体——
            // 图片批量加载时表现为 UI 线程被一串等待者连续抢占。
            TaskCompletionSource waiter = new(TaskCreationOptions.RunContinuationsAsynchronously);
            waiters.Enqueue(waiter);
            return waiter.Task;
        }
    }

    public bool TryWait()
    {
        lock (waiters)
        {
            if (currentCount > 0)
            {
                --currentCount;
                return true;
            }

            return false;
        }
    }

    public int Release()
    {
        TaskCompletionSource? toRelease = default;
        int currentCountForReturn;
        lock (waiters)
        {
            if (waiters.Count > 0)
            {
                toRelease = waiters.Dequeue();
            }
            else
            {
                currentCount = Math.Min(currentCount + 1, maxCount);
            }

            currentCountForReturn = currentCount;
        }

        toRelease?.SetResult();
        return currentCountForReturn;
    }
}