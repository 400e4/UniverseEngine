using Universe.Core;

namespace Universe.Headless.Tests;

public sealed class DeterminismTests
{
    [Fact]
    public void SplitMix64VersionOneMatchesGoldenSequence()
    {
        var random = new DeterministicRandom(0);
        ulong[] expected =
        [
            0xE220A8397B1DCDAF, 0x6E789E6AA1B965F4, 0x06C45D188009454F,
            0xF88BB8A8724C81EC, 0x1B39896A51A8749B,
        ];

        Assert.Equal(1, DeterministicRandom.AlgorithmVersion);
        foreach (ulong value in expected)
            Assert.Equal(value, random.NextUInt64());
    }

    [Fact]
    public void UnitDoubleUsesHigh53BitsAndStaysHalfOpen()
    {
        var random = new DeterministicRandom(0);
        Assert.Equal(0.8833108082136426, random.NextUnitDouble());
        random = new DeterministicRandom(ulong.MaxValue);
        for (int i = 0; i < 1000; i++)
        {
            double sample = random.NextUnitDouble();
            Assert.True(sample >= 0 && sample < 1);
        }
    }

    [Fact]
    public void StableIdDoesNotDependOnTraversalOrRandomState()
    {
        var expected = new StableId(0x8367E031655091E9);
        Assert.Equal(1, StableId.AlgorithmVersion);
        Assert.Equal(expected, StableId.FromSeed(42, 7, 1, 123));

        _ = StableId.FromSeed(42, 7, 1, 122);
        _ = StableId.FromSeed(42, 7, 1, 124);
        Assert.Equal(expected, StableId.FromSeed(42, 7, 1, 123));
        Assert.NotEqual(expected, StableId.FromSeed(43, 7, 1, 123));
        Assert.NotEqual(expected, StableId.FromSeed(42, 8, 1, 123));
        Assert.NotEqual(expected, StableId.FromSeed(42, 7, 2, 123));
        Assert.NotEqual(expected, StableId.FromSeed(42, 7, 1, 124));
    }
}
