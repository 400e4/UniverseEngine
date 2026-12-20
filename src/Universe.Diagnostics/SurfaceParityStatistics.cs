namespace Universe.Diagnostics;

/// <summary>Finite-only, version-specific audit statistics for explicit validation batches.</summary>
public sealed class SurfaceParityStatistics
{
    private readonly Dictionary<int, Dictionary<string, FieldStatistics>> _versions = [];
    public void Add(int version, string field, double cpu, double gpu, double tolerance, object reproduction)
    {
        if (!double.IsFinite(cpu) || !double.IsFinite(gpu))
            throw new InvalidOperationException($"Non-finite v{version} {field}: CPU={cpu}, GPU={gpu}.");
        if (!double.IsFinite(tolerance) || tolerance < 0) throw new ArgumentOutOfRangeException(nameof(tolerance));
        if (!_versions.TryGetValue(version, out var fields)) _versions[version] = fields = [];
        if (!fields.TryGetValue(field, out var statistics)) fields[field] = statistics = new();
        statistics.Add(Math.Abs(cpu - gpu), reproduction);
    }
    public object Report() => _versions.OrderBy(v => v.Key).ToDictionary(v => $"v{v.Key}", v =>
        v.Value.OrderBy(f => f.Key).ToDictionary(f => f.Key, f => f.Value.Summary()));
    public sealed class FieldStatistics
    {
        private readonly List<double> _errors = [];
        private object? _worst;
        private double _maximum = -1;
        public void Add(double error, object reproduction)
        {
            _errors.Add(error);
            if (error > _maximum) { _maximum = error; _worst = reproduction; }
        }
        public object Summary()
        {
            double[] sorted = _errors.Order().ToArray();
            double At(double p) => sorted[Math.Clamp((int)Math.Ceiling(p * sorted.Length) - 1, 0, sorted.Length - 1)];
            return new { count = sorted.Length, mean = sorted.Average(), p95 = At(.95), p99 = At(.99), max = sorted[^1], worstReproduction = _worst };
        }
    }
}
