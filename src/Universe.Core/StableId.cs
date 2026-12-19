namespace Universe.Core;

/// <summary>Stable seeded identifier within a versioned domain and canonical ordinal space.</summary>
public readonly record struct StableId(ulong Value)
{
    public const int AlgorithmVersion = 1;

    public static StableId FromSeed(ulong seed, uint domain, uint version, ulong ordinal)
    {
        ulong scope = ((ulong)domain << 32) | version;
        return new(DeterministicRandom.Mix(DeterministicRandom.Mix(DeterministicRandom.Mix(seed) ^ scope) ^ ordinal));
    }
}
