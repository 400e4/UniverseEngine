namespace Universe.Simulation;

/// <summary>Immutable fixed-step time, expressed as an exact number of ticks.</summary>
public readonly record struct SimulationTick(long Index, int TicksPerSecond)
{
    public double Seconds => (double)Index / TicksPerSecond;
}

/// <summary>Accumulates elapsed wall time and dispatches a bounded number of fixed steps per call.</summary>
public sealed class FixedStepClock
{
    private readonly int _ticksPerSecond;
    private readonly int _maxStepsPerAdvance;
    private long _pendingUnits;
    private long _index;

    public FixedStepClock(int ticksPerSecond, int maxStepsPerAdvance)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ticksPerSecond);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxStepsPerAdvance);
        _ticksPerSecond = ticksPerSecond;
        _maxStepsPerAdvance = maxStepsPerAdvance;
    }

    public SimulationTick Current => new(_index, _ticksPerSecond);

    public int Advance(TimeSpan elapsed, Action<SimulationTick> update)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(elapsed, TimeSpan.Zero);
        ArgumentNullException.ThrowIfNull(update);

        _pendingUnits = checked(_pendingUnits + elapsed.Ticks * _ticksPerSecond);
        int completed = 0;
        while (completed < _maxStepsPerAdvance && _pendingUnits >= TimeSpan.TicksPerSecond)
        {
            var next = new SimulationTick(checked(_index + 1), _ticksPerSecond);
            update(next);
            _index = next.Index;
            _pendingUnits -= TimeSpan.TicksPerSecond;
            completed++;
        }

        return completed;
    }
}
