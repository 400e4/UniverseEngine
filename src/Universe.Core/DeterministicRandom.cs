namespace Universe.Core;

/// <summary>SplitMix64 v1. State wraps modulo 2^64, including when the caller uses checked arithmetic.</summary>
public struct DeterministicRandom(ulong seed)
{
    public const int AlgorithmVersion = 1;
    private ulong _state = seed;

    /// <summary>Starts an indexed stream by mixing an unsigned seed before applying the full index.</summary>
    public static DeterministicRandom ForIndex(uint seed, ulong index) => new(Mix(seed) ^ index);

    public ulong NextUInt64()
    {
        _state = unchecked(_state + 0x9E3779B97F4A7C15UL);
        return Mix(_state);
    }

    public double NextUnitDouble() => (NextUInt64() >> 11) * (1.0 / (1UL << 53));

    internal static ulong Mix(ulong value)
    {
        value = unchecked((value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL);
        value = unchecked((value ^ (value >> 27)) * 0x94D049BB133111EBUL);
        return value ^ (value >> 31);
    }
}
