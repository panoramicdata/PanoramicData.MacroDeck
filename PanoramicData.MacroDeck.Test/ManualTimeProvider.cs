namespace PanoramicData.MacroDeck.Test;

/// <summary>A clock whose timers fire only when a test says so.</summary>
internal sealed class ManualTimeProvider : TimeProvider
{
	private DateTimeOffset _now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

	public List<ManualTimer> Timers { get; } = [];

	public override DateTimeOffset GetUtcNow()
	{
		return _now;
	}

	public void Advance(TimeSpan time)
	{
		_now += time;
	}

	public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
	{
		var timer = new ManualTimer(callback, state, period);
		Timers.Add(timer);
		return timer;
	}
}

/// <summary>A timer that runs its callback on <see cref="Fire"/>, even after it is disposed, as a late tick can.</summary>
internal sealed class ManualTimer(TimerCallback callback, object? state, TimeSpan period) : ITimer
{
	public TimeSpan Period { get; private set; } = period;

	public bool Disposed { get; private set; }

	public void Fire()
	{
		callback(state);
	}

	public bool Change(TimeSpan dueTime, TimeSpan period)
	{
		Period = period;
		return true;
	}

	public void Dispose()
	{
		Disposed = true;
	}

	public ValueTask DisposeAsync()
	{
		Disposed = true;
		return ValueTask.CompletedTask;
	}
}
