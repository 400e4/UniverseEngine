namespace Universe.Generation;

/// <summary>The archived JavaScript stellar RNG. State and products wrap modulo 2^32.</summary>
public struct LegacyMulberry32V1(uint seed)
{
    private uint _state = seed;

    public static uint CoerceSeed(double seed) =>
        double.IsFinite(seed) ? unchecked((uint)(long)(Math.Truncate(seed) % 4294967296.0)) : 0;

    public uint NextUInt32()
    {
        unchecked
        {
            _state += 0x6D2B79F5;
            uint value = (_state ^ (_state >> 15)) * (1u | _state);
            value = (value + ((value ^ (value >> 7)) * (61u | value))) ^ value;
            return value ^ (value >> 14);
        }
    }

    public double NextDouble() => NextUInt32() / 4294967296.0;
}
