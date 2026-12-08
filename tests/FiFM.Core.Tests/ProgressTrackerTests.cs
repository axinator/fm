namespace FiFM.Core.Tests;

/// <summary>
/// Тесты OPS-08: точный прогресс — скорость, ETA, два уровня (общий и файл).
/// Часы подменяются, поэтому вычисления детерминированы.
/// </summary>
public class ProgressTrackerTests
{
    private sealed class Box { public long Now; }
    [Fact]
    public void Speed_IsLinear_FromStart()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(totalBytes: 1000);

        box.Now = 1000; // прошла 1 секунда
        tracker.Report(500);

        var snap = tracker.Snapshot();
        Assert.Equal(500, snap.BytesPerSecond); // 500 байт за 1 с
    }

    [Fact]
    public void Eta_Remaining_DividedBySpeed()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(totalBytes: 1000);

        box.Now = 2000; // 2 секунды
        tracker.Report(250); // скорость 125 Б/с

        var snap = tracker.Snapshot();
        Assert.NotNull(snap.Eta);
        // Осталось 750 Б при 125 Б/с → 6 секунд
        Assert.Equal(6000, snap.Eta!.Value.TotalMilliseconds, precision: 1);
    }

    [Fact]
    public void Eta_Null_WhenTotalUnknown()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(totalBytes: 0); // объём неизвестен

        box.Now = 1000;
        tracker.Report(500);

        var snap = tracker.Snapshot();
        Assert.Null(snap.Eta);
        Assert.Equal(1, snap.OverallFraction); // неизвестный объём → 1
    }

    [Fact]
    public void Eta_Null_WhenCompleted()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(totalBytes: 500);

        box.Now = 1000;
        tracker.Report(500);

        Assert.Null(tracker.Snapshot().Eta);
    }

    [Fact]
    public void TwoLevels_OverallAndCurrentFile()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(totalBytes: 200);

        box.Now = 500;
        tracker.Report(100, currentName: "b.txt", currentFileProcessed: 60, currentFileTotal: 120);

        var snap = tracker.Snapshot();
        Assert.Equal(0.5, snap.OverallFraction, precision: 3);      // 100/200
        Assert.Equal(0.5, snap.CurrentFileFraction, precision: 3);   // 60/120
        Assert.Equal("b.txt", snap.CurrentName);
    }

    [Fact]
    public void CurrentFile_Unknown_FractionIsOne()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(totalBytes: 100);

        box.Now = 100;
        tracker.Report(50);

        Assert.Equal(1, tracker.Snapshot().CurrentFileFraction);
    }

    [Fact]
    public void Reset_ClearsState()
    {
        var box = new Box { Now = 0 };
        var tracker = new ProgressTracker(() => box.Now);
        tracker.Begin(100);
        box.Now = 1000;
        tracker.Report(50);

        tracker.Reset();
        var snap = tracker.Snapshot();
        Assert.Equal(0, snap.ProcessedBytes);
        Assert.Equal(0, snap.BytesPerSecond);
        Assert.Null(snap.Eta);
    }

    [Fact]
    public void Report_WithoutBegin_DoesNotThrow()
    {
        var tracker = new ProgressTracker(() => 0);
        tracker.Report(10); // ленивый старт
        var snap = tracker.Snapshot();
        Assert.Equal(10, snap.ProcessedBytes);
    }

    [Fact]
    public void ZeroElapsed_NoSpeedYet()
    {
        var tracker = new ProgressTracker(() => 42);
        tracker.Begin(100);
        tracker.Report(50); // время не прошло
        var snap = tracker.Snapshot();
        Assert.Equal(0, snap.BytesPerSecond);
        Assert.Null(snap.Eta);
    }
}