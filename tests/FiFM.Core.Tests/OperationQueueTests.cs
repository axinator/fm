namespace FiFM.Core.Tests;

/// <summary>
/// Тесты OPS-01/OPS-02: очередь фоновых операций — порядок, последовательность,
/// отмена, повтор, пауза/возобновление, прогресс.
/// </summary>
public class OperationQueueTests
{
    private static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 2000)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        while (!condition() && sw.ElapsedMilliseconds < timeoutMs)
            await Task.Delay(10);
        Assert.True(condition(), "Условие не выполнилось за отведённое время");
    }

    [Fact]
    public async Task Enqueue_ExecutesSequentially_InOrder()
    {
        using var queue = new OperationQueue();
        var order = new List<int>();
        using var done = new ManualResetEventSlim();

        for (int i = 0; i < 3; i++)
        {
            int index = i;
            queue.Enqueue($"op-{i}", async (ct, _) =>
            {
                order.Add(index);
                await Task.Delay(5, ct);
            });
        }
        queue.Enqueue("final", (ct, _) => { done.Set(); return Task.CompletedTask; });

        await WaitUntilAsync(() => done.IsSet);
        Assert.Equal(new[] { 0, 1, 2 }, order); // строго последовательно
    }

    [Fact]
    public async Task Work_ReceivesCancellation_andProgress()
    {
        using var queue = new OperationQueue();

        queue.Enqueue("with-progress", async (ct, progress) =>
        {
            progress.Report(new OperationProgress(5, 10, "file.txt"));
            await Task.Delay(5, ct);
        });

        await WaitUntilAsync(() => queue.Items.All(i => i.Status is OperationStatus.Completed or OperationStatus.Failed));
        Assert.Equal(OperationStatus.Completed, queue.Items[0].Status);
        Assert.Equal(new OperationProgress(5, 10, "file.txt"), queue.Items[0].Progress);
    }

    [Fact]
    public async Task Cancel_RunningItem_MarksCancelled()
    {
        using var queue = new OperationQueue();
        var started = new ManualResetEventSlim();

        var item = queue.Enqueue("slow", async (ct, _) =>
        {
            started.Set();
            await Task.Delay(5000, ct); // будет отменено
        });

        await WaitUntilAsync(() => started.IsSet);
        queue.Cancel(item);

        await WaitUntilAsync(() => item.Status == OperationStatus.Cancelled);
        Assert.Equal(OperationStatus.Cancelled, item.Status);
    }

    [Fact]
    public async Task Cancel_QueuedItem_NeverRuns()
    {
        using var queue = new OperationQueue();
        var ran = false;

        // Первая операция держит очередь
        queue.Enqueue("blocker", async (ct, _) => { await Task.Delay(20, ct); });
        var second = queue.Enqueue("second", (ct, _) => { ran = true; return Task.CompletedTask; });
        queue.Cancel(second);

        await WaitUntilAsync(() => !queue.IsRunning || second.Status == OperationStatus.Cancelled);
        Assert.Equal(OperationStatus.Cancelled, second.Status);
        Assert.False(ran);
    }

    [Fact]
    public async Task Retry_FailsFirstAttempt_SucceedsOnSecond()
    {
        using var queue = new OperationQueue();
        int attempts = 0;

        var item = queue.Enqueue("flaky", (ct, _) =>
        {
            attempts++;
            if (attempts == 1) throw new IOException("временная ошибка");
            return Task.CompletedTask;
        }, maxAttempts: 2);

        await WaitUntilAsync(() => item.Status is OperationStatus.Completed or OperationStatus.Failed);
        Assert.Equal(OperationStatus.Completed, item.Status);
        Assert.Equal(2, item.Attempts);
    }

    [Fact]
    public async Task Retry_Exhausted_MarksFailed()
    {
        using var queue = new OperationQueue();

        var item = queue.Enqueue("always-fails", (ct, _) =>
        {
            throw new InvalidOperationException("постоянная ошибка");
        }, maxAttempts: 2);

        await WaitUntilAsync(() => item.Status is OperationStatus.Completed or OperationStatus.Failed);
        Assert.Equal(OperationStatus.Failed, item.Status);
        Assert.Equal(2, item.Attempts);
        Assert.IsType<InvalidOperationException>(item.Error);
    }

    [Fact]
    public async Task Pause_BlocksExecution_UntilResume()
    {
        using var queue = new OperationQueue();
        var ran = false;
        // Первая операция удерживает воркер, пока тест не снимет удержку —
        // так пауза гарантированно ставится до deque второй операции
        var hold = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        queue.Enqueue("hold", async (ct, _) =>
        {
            using var reg = ct.Register(() => hold.TrySetResult(true));
            await hold.Task;
        });

        var item = queue.Enqueue("pausable", (ct, _) =>
        {
            ran = true;
            return Task.CompletedTask;
        });
        item.Pause();
        await Task.Delay(30);
        Assert.False(ran); // воркер занят первой операцией

        hold.TrySetResult(true); // воркер берёт pausable и упирается в барьер паузы
        await Task.Delay(30);
        Assert.False(ran);
        Assert.Equal(OperationStatus.Running, item.Status);

        item.Resume();
        await WaitUntilAsync(() => ran);
        Assert.Equal(OperationStatus.Completed, item.Status);
    }

    [Fact]
    public async Task CancelAll_StopsQueue()
    {
        using var queue = new OperationQueue();

        queue.Enqueue("one", async (ct, _) => { await Task.Delay(20, ct); });
        var slow = queue.Enqueue("slow", async (ct, _) => { await Task.Delay(5000, ct); });
        queue.Enqueue("after", (ct, _) => Task.CompletedTask);

        await WaitUntilAsync(() => slow.Status == OperationStatus.Running);
        queue.CancelAll();

        await WaitUntilAsync(() => queue.Items.All(i =>
            i.Status is OperationStatus.Completed or OperationStatus.Cancelled or OperationStatus.Failed));
        Assert.Equal(OperationStatus.Cancelled, slow.Status);
    }

    [Fact]
    public async Task Events_Fire_EnqueuedStartedFinished()
    {
        using var queue = new OperationQueue();
        var events = new List<string>();
        var finished = new ManualResetEventSlim();

        queue.Enqueue("a", (ct, _) => Task.CompletedTask);
        queue.Enqueued += i => events.Add("enqueued:" + i.Title);
        queue.Started += i => events.Add("started:" + i.Title);
        queue.Finished += i => { events.Add("finished:" + i.Title); finished.Set(); };

        // Первая операция могла уже стартовать до подписки — ждём следующую
        queue.Enqueue("b", (ct, _) => Task.CompletedTask);
        await WaitUntilAsync(() => finished.IsSet);

        Assert.Contains("started:b", events);
        Assert.Contains("finished:b", events);
    }
}