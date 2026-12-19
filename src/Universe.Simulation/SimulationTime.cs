namespace Universe.Simulation;

/// <summary>Seekable simulation time, independent of wall-clock rendering and fixed-step dispatch.</summary>
public sealed class SimulationTime(double initialSeconds = 0)
{
    private readonly object _gate = new();
    private double _seconds = Validate(initialSeconds, nameof(initialSeconds));
    private double _scale = 1;
    private bool _paused;

    public double Seconds { get { lock (_gate) return _seconds; } }

    public double TimeScale
    {
        get { lock (_gate) return _scale; }
        set { lock (_gate) _scale = Validate(value, nameof(value)); }
    }

    public bool IsPaused
    {
        get { lock (_gate) return _paused; }
        set { lock (_gate) _paused = value; }
    }

    public double Seek(double seconds)
    {
        lock (_gate) return _seconds = Validate(seconds, nameof(seconds));
    }

    public double Advance(TimeSpan elapsed)
    {
        if (elapsed < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(elapsed));
        lock (_gate)
        {
            if (!_paused)
            {
                double next = _seconds + elapsed.TotalSeconds * _scale;
                _seconds = Validate(next, nameof(elapsed));
            }
            return _seconds;
        }
    }

    private static double Validate(double value, string name) => double.IsFinite(value)
        ? value : throw new ArgumentOutOfRangeException(name, "Simulation time and scale must be finite.");
}
