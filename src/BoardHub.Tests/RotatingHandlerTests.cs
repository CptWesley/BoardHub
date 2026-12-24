using BoardHub.Core.Internal;

namespace BoardHub.Tests;

public class RotatingHandlerTests
{
    private readonly StubTimeProvider _time = new();
    private int _created;

    private RotatingHandler CreateRotatingHandler() => new(
        () =>
        {
            Interlocked.Increment(ref _created);
            return new StubServer();
        },
        TimeSpan.FromMinutes(2),
        _time);

    [Fact]
    public void Handler_IsReplacedOnceItIsTooOld()
    {
        var rotating = CreateRotatingHandler();
        var first = rotating.Get();

        _time.Elapsed = TimeSpan.FromSeconds(119);
        Assert.Same(first, rotating.Get());

        _time.Elapsed = TimeSpan.FromSeconds(120);
        var second = rotating.Get();
        Assert.NotSame(first, second);

        _time.Elapsed = TimeSpan.FromSeconds(239);
        Assert.Same(second, rotating.Get());
        Assert.Equal(2, _created);
    }

    [Fact]
    public void Handler_IsSharedByConcurrentCallers()
    {
        var rotating = CreateRotatingHandler();

        Parallel.For(0, 1000, _ => rotating.Get());

        Assert.Equal(1, _created);
    }

    private sealed class StubTimeProvider : TimeProvider
    {
        public TimeSpan Elapsed { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Elapsed.Ticks;
    }
}
