using Universe.Core;

namespace Universe.Terrain;

/// <summary>Explicit generated body properties used to resolve the source appearance inputs.</summary>
public readonly record struct SurfaceBodyProperties(
    StableId Id, int Seed, bool IsGasBody, double MassEarth, double GasFraction,
    double IceFraction, double RadiusM, double SurfaceTemperatureK,
    double RotationPeriodHours, double AxialTiltRadians, bool ClimateLocked);

/// <summary>Versioned, immutable body-local inputs resolved from generated body properties.</summary>
public sealed record SurfaceDescriptor(
    StableId BodyId, int FieldVersion, int Seed, bool IsGasBody,
    double RadiusM, double SurfaceTemperatureK, double Water, double Air, double Geo,
    double Age, double Morph, double Erosion, double Volcanic, double LatitudeCoolingK,
    double SeasonAmplitudeK, double LapseRateKPerKm, double HeatTransport,
    double TidalContrastK, double ClimateTilt, bool ClimateLocked,
    double ContinentRelief, double CoastRoughness, double MountainRelief,
    double ValleyDepth)
{
    public double IceFraction { get; init; }
    public Vector3d SourceRockColor { get; init; }
    public Vector3d SourceAccentColor { get; init; }
    public Vector3d SourceGasColor { get; init; }
    public Vector3d SourceIceTint { get; init; }
    public Vector3d SourceLiquidAbsorption { get; init; }
    public Vector3d SourceLiquidScatter { get; init; }
    public double SourceIceCover { get; init; }
    public const int CurrentFieldVersion = 2;
    public const int LegacyFieldVersion = 1;

    /// <summary>Resolves the G4.5.2 query inputs from explicit N1 body properties.</summary>
    public static SurfaceDescriptor FromBody(SurfaceBodyProperties body)
    {
        RequireFinite(body.MassEarth, nameof(body.MassEarth));
        RequireFinite(body.GasFraction, nameof(body.GasFraction));
        RequireFinite(body.IceFraction, nameof(body.IceFraction));
        RequireFinite(body.RotationPeriodHours, nameof(body.RotationPeriodHours));
        RequireFinite(body.AxialTiltRadians, nameof(body.AxialTiltRadians));
        if (body.MassEarth <= 0 || body.GasFraction is < 0 or > 1 || body.IceFraction is < 0 or > 1 || body.RotationPeriodHours <= 0)
            throw new ArgumentOutOfRangeException(nameof(body), "Mass and fractions must be non-negative and rotation period positive.");
        Positive(body.RadiusM, nameof(body.RadiusM));
        Positive(body.SurfaceTemperatureK, nameof(body.SurfaceTemperatureK));

        var random = new SurfaceResolveRandom(body.Seed);
        const double gasStart = .015, gasFull = .25, escapeMass = .4;
        const double traceWater = .002, secondaryPressure = 1.8, greenhouse = 32;
        const double waterDepthScale = 4, erosionScale = 1.4;
        double Clamp(double x) => Math.Clamp(x, 0, 1);
        double gasCover = Clamp((body.GasFraction - gasStart) / (gasFull - gasStart));
        double retention = Clamp(body.MassEarth / escapeMass) * Clamp(500 / body.SurfaceTemperatureK);
        double inventory = body.IceFraction * .65 + traceWater * random.NextDouble() * retention;
        double pressure = (body.GasFraction * 200 + secondaryPressure * retention * (.2 + random.NextDouble() * 1.8))
            * Math.Exp(-Math.Max(0, body.SurfaceTemperatureK - 550) / 400);
        double surfaceTemperature = body.SurfaceTemperatureK + greenhouse * Math.Log(1 + pressure);
        double liquid = Clamp((surfaceTemperature - 265) / 20) * Clamp((390 - surfaceTemperature) / 35) * Clamp(pressure / .08);
        double water = Clamp(inventory * waterDepthScale + Math.Sqrt(inventory) * .8) * liquid * (1 - gasCover);
        double air = Clamp(Math.Log(1 + pressure) * .23);
        double geo = Clamp(body.MassEarth / 3) * random.NextDouble();
        double age = random.NextDouble();
        double erosion = Clamp((water * 2 + air * .5) * erosionScale);
        double volcanic = geo * (1 - age) * (1 - water);
        ReadOnlySpan<Vector3d> minerals = [new(.48,.43,.36), new(.52,.19,.075), new(.19,.21,.24), new(.65,.53,.30), new(.42,.32,.48), new(.28,.43,.39)];
        Vector3d rockColor = minerals[Math.Min(minerals.Length - 1, (int)(random.NextDouble() * minerals.Length))];
        Vector3d accentColor = minerals[Math.Min(minerals.Length - 1, (int)(random.NextDouble() * minerals.Length))];
        double warm = Clamp((surfaceTemperature - 150) / 350);
        double gasMix = Clamp(warm * .65 + random.NextDouble() * .35);
        Vector3d gasColor = Mix(new(.35,.65,.85), new(.83,.63,.37), gasMix);
        double morph = random.NextDouble();
        double iceMix = random.NextDouble();
        Vector3d iceTint = Mix(new(.35,.49,.59), new(.78,.77,.66), iceMix);
        (Vector3d absorption, Vector3d scatter) = ResolveLiquid(body.Seed, geo, air, water, body.RotationPeriodHours);

        var resolved = Create(body.Id, body.Seed, body.IsGasBody, body.RadiusM, surfaceTemperature,
            water, air, geo, age, morph, erosion, volcanic, 65, 42, 6.5, .7, 100,
            Math.Sin(body.AxialTiltRadians), body.ClimateLocked);
        return resolved with { IceFraction = body.IceFraction, SourceRockColor = rockColor, SourceAccentColor = accentColor,
            SourceGasColor = gasColor, SourceIceTint = iceTint, SourceLiquidAbsorption = absorption, SourceLiquidScatter = scatter,
            SourceIceCover = Math.Clamp(inventory*5,0,1)*Math.Clamp((290-surfaceTemperature)/75,0,1) };
    }

    public static SurfaceDescriptor Create(StableId bodyId, int seed, bool isGasBody,
        double radiusM, double surfaceTemperatureK, double water, double air, double geo,
        double age, double morph, double erosion, double volcanic, double latitudeCoolingK,
        double seasonAmplitudeK, double lapseRateKPerKm, double heatTransport,
        double tidalContrastK, double climateTiltRadians, bool climateLocked,
        double continentRelief = .034, double coastRoughness = .19,
        double mountainRelief = .012, double valleyDepth = .004)
    {
        if (bodyId.Value == 0) throw new ArgumentException("A stable body ID is required.", nameof(bodyId));
        Positive(radiusM, nameof(radiusM)); Positive(surfaceTemperatureK, nameof(surfaceTemperatureK));
        Range(water, 0, 1, nameof(water)); Range(air, 0, 1, nameof(air));
        Range(geo, 0, 1, nameof(geo)); Range(age, 0, 1, nameof(age)); Range(morph, 0, 1, nameof(morph));
        Range(erosion, 0, 1, nameof(erosion)); Range(volcanic, 0, 1, nameof(volcanic));
        Positive(latitudeCoolingK, nameof(latitudeCoolingK)); Positive(seasonAmplitudeK, nameof(seasonAmplitudeK));
        Positive(lapseRateKPerKm, nameof(lapseRateKPerKm)); Range(heatTransport, 0, 1, nameof(heatTransport));
        Positive(tidalContrastK, nameof(tidalContrastK)); Finite(climateTiltRadians, nameof(climateTiltRadians));
        Positive(continentRelief, nameof(continentRelief)); Positive(coastRoughness, nameof(coastRoughness));
        Positive(mountainRelief, nameof(mountainRelief)); Positive(valleyDepth, nameof(valleyDepth));
        return new(bodyId, CurrentFieldVersion, NormalizeSeed(seed), isGasBody, radiusM,
            surfaceTemperatureK, water, air, geo, age, morph, erosion, volcanic,
            latitudeCoolingK, seasonAmplitudeK, lapseRateKPerKm, heatTransport, tidalContrastK,
            climateTiltRadians, climateLocked, continentRelief, coastRoughness, mountainRelief, valleyDepth);
    }

    private static int NormalizeSeed(int seed) => seed % 100000;
    private static Vector3d Mix(Vector3d a, Vector3d b, double t) => new(
        a.X + (b.X-a.X)*t, a.Y + (b.Y-a.Y)*t, a.Z + (b.Z-a.Z)*t);
    private static (Vector3d Absorption, Vector3d Scatter) ResolveLiquid(int seed, double geo, double air, double water, double rotationHours)
    {
        var r = new SurfaceResolveRandom(unchecked(seed ^ 0x3f58ac));
        double iron = Math.Clamp(Math.Pow(r.NextDouble(),3)*geo*2,0,1);
        double sediment = Math.Clamp(Math.Pow(r.NextDouble(),2)*(.3+geo),0,1);
        double mineral = Math.Clamp(Math.Pow(r.NextDouble(),3),0,1);
        _ = Math.Clamp(air*(.35+.65*Math.Sqrt(24/rotationHours))*(.5+.5*r.NextDouble()),0,1);
        Vector3d absorption = new(.65+iron*.06,.12+iron*.45,.045+iron*1.1);
        Vector3d scatter = new(.012+iron*.24+sediment*.23+mineral*.04,
            .045+iron*.09+sediment*.17+mineral*.20,.11+iron*.025+sediment*.075+mineral*.075);
        _ = water;
        return (absorption,scatter);
    }
    private static void RequireFinite(double x, string n) { if (!double.IsFinite(x)) throw new ArgumentOutOfRangeException(n); }
    private static void Positive(double x, string n) { Finite(x, n); if (x <= 0) throw new ArgumentOutOfRangeException(n); }
    private static void Range(double x, double lo, double hi, string n) { Finite(x, n); if (x < lo || x > hi) throw new ArgumentOutOfRangeException(n); }
    private static void Finite(double x, string n) { if (!double.IsFinite(x)) throw new ArgumentOutOfRangeException(n); }

    private struct SurfaceResolveRandom(int seed)
    {
        private uint _state = unchecked((uint)seed);
        public double NextDouble()
        {
            unchecked
            {
                _state += 0x6D2B79F5;
                uint value = (_state ^ (_state >> 15)) * (1u | _state);
                value = (value + ((value ^ (value >> 7)) * (61u | value))) ^ value;
                return (value ^ (value >> 14)) / 4294967296.0;
            }
        }
    }
}

/// <summary>CPU surface fields. Height is relative to radius; elevation is metres.</summary>
public readonly record struct SurfaceSample(
    double WarpX, double WarpY, double WarpZ, double Edge, double Land,
    double Continental, double Upland, double Mountain, double Drainage, double Ridge,
    double Fine, double Province, double CoastNoise, double BaseHeight, double Craters,
    double HeightFraction, double ElevationM, double TemperatureK, double OceanMask,
    double MacroRelief = 0, double BasinRelief = 0, double ChainRelief = 0);

/// <summary>Geographic conversion: latitude in degrees, north +Y, longitude 0 at +Z and positive toward +X.</summary>
public static class SurfaceCoordinates
{
    public static Vector3d FromLatitudeLongitude(double latitudeDegrees, double longitudeDegrees)
    {
        if (!double.IsFinite(latitudeDegrees) || latitudeDegrees < -90 || latitudeDegrees > 90)
            throw new ArgumentOutOfRangeException(nameof(latitudeDegrees));
        if (!double.IsFinite(longitudeDegrees)) throw new ArgumentOutOfRangeException(nameof(longitudeDegrees));
        double longitude = longitudeDegrees % 360;
        if (longitude > 180) longitude -= 360;
        if (longitude < -180) longitude += 360;
        if (Math.Abs(latitudeDegrees) == 90) return new(0, Math.CopySign(1, latitudeDegrees), 0);
        if (Math.Abs(longitude) == 180) longitude = -180;
        double lat = latitudeDegrees * Math.PI / 180, lon = longitude * Math.PI / 180;
        double c = Math.Cos(lat);
        return new(Math.Sin(lon) * c, Math.Sin(lat), Math.Cos(lon) * c);
    }
}
/// <summary>Stateless G4.5.2 FieldCPU v1 evaluator in body-fixed coordinates.</summary>
public static class PlanetarySurface
{
    private readonly record struct Float3(float X, float Y, float Z);
    private const int Q = 4096;
    private static float F(double x) => (float)x;
    private static uint Hash(int x, int y, int z)
    {
        unchecked
        {
            uint h = (uint)((int)((uint)x * 0x8da6b343u) ^ (int)((uint)y * 0xd8163841u) ^ (int)((uint)z * 0xcb1ab31fu));
            h = (h ^ (h >> 16)) * 0x7feb352du; h = (h ^ (h >> 15)) * 0x846ca68bu;
            return (h ^ (h >> 16)) >> 8;
        }
    }
    private static double Rand(int x, int y, int z) => Hash(x, y, z) / 16777216.0;
    private static int KHash(int x, int y, int z) { unchecked { uint h = (uint)((int)((uint)x * 0x8da6b343u) ^ (int)((uint)y * 0xd8163841u) ^ (int)((uint)z * 0xcb1ab31fu)); h = (h ^ (h >> 16)) * 0x7feb352du; h = (h ^ (h >> 15)) * 0x846ca68bu; return (int)((h ^ (h >> 16)) >> 20); } }
    private static int Lerp(int a, int b, int t) => (int)Math.Floor((a * (double)(Q - t) + b * (double)t + 2048) / Q);
    private static int Smooth(int t) { int u = (int)Math.Floor((t * (double)t + 2048) / Q); return (int)Math.Floor((u * (double)(3 * Q - 2 * t) + 2048) / Q); }
    private static int Noise(int px, int py, int pz)
    {
        int ix = (int)Math.Floor(px / (double)Q), iy = (int)Math.Floor(py / (double)Q), iz = (int)Math.Floor(pz / (double)Q);
        int x = Smooth(px - ix * Q), y = Smooth(py - iy * Q), z = Smooth(pz - iz * Q);
        int H(int a, int b, int c) => KHash(ix + a, iy + b, iz + c);
        return Lerp(Lerp(Lerp(H(0, 0, 0), H(1, 0, 0), x), Lerp(H(0, 1, 0), H(1, 1, 0), x), y), Lerp(Lerp(H(0, 0, 1), H(1, 0, 1), x), Lerp(H(0, 1, 1), H(1, 1, 1), x), y), z);
    }
    private static int Noise(int[] p) => Noise(p[0], p[1], p[2]);
    private static int Fbm(int x, int y, int z)
    {
        int value = 0;
        for (int i = 0; i < 5; i++)
        {
            value += Noise(x, y, z) * (16 >> i);
            x = unchecked(x * 2 + 70861); y = unchecked(y * 2 + 70861); z = unchecked(z * 2 + 70861);
        }
        return value;
    }
    private static int Fbm(int[] p) => Fbm(p[0], p[1], p[2]);
    private static int FbmShifted(int[] p, int shift) => Fbm(unchecked(p[0] + shift), unchecked(p[1] + shift), unchecked(p[2] + shift));
    private static float Fb(int[] p) => F(Fbm(p) / 131072.0);
    private static float Fb(float[] p) => F(Fbm(p.Select(x => (int)Math.Floor(x * 4096 + .5)).ToArray()) / 131072.0);
    private static float[] Add(float[] a, float[] b) => [F(a[0] + F(b[0])), F(a[1] + F(b[1])), F(a[2] + F(b[2]))];
    private static float[] Mul(float[] a, float s) => [F(a[0] * F(s)), F(a[1] * F(s)), F(a[2] * F(s))];
    private static float[] Sub(float[] a, float[] b) => Add(a, Mul(b, -1));
    private static float Len(float[] a) => F(Math.Sqrt(F(F(F(a[0] * a[0]) + F(a[1] * a[1])) + F(a[2] * a[2]))));
    private static float[] Norm(float[] a) => Mul(a, F(1 / Len(a)));
    private static float Mix(float a, float b, float t) => F(F(F(a) * F(1 - F(t))) + F(F(b) * F(t)));
    private static float Sm(float a, float b, float x) { float t = F(Math.Clamp(F(F(x - a) / F(b - a)), 0, 1)); return F(F(t * t) * F(3 - F(2 * t))); }
    private static int[] Canon(float[] q, float seed, int f) => new[] { 0, 1, 2 }.Select(i => (int)Math.Floor((Math.Floor(q[i] * 1048576) + Math.Floor(Rand((int)seed, 101 + i, 0) * 2097152)) * f / 256 + .5)).ToArray();
    private static Float3 Site(int i, float seed) { float z = F(Rand(i, (int)seed, 3) * 2 - 1), a = F(Rand(i, (int)seed, 8) * F(6.283185f)), r = F(Math.Sqrt(F(1 - F(z * z)))); return new(F(F(Math.Cos(a)) * r), z, F(F(Math.Sin(a)) * r)); }
    private static float SiteDistance(float[] a, Float3 b)
    {
        float x = F(a[0] + F(-b.X)), y = F(a[1] + F(-b.Y)), z = F(a[2] + F(-b.Z));
        return F(Math.Sqrt(F(F(F(x * x) + F(y * y)) + F(z * z))));
    }
    private static float Impact(float[] q, float seed, SurfaceDescriptor d, float baseHeight)
    {
        float h = baseHeight; int[] impact = Canon(q, seed, 36);
        for (int i = 0; i < 48; i++) { int j = i + 20; float hr = F(Rand(j, (int)seed, 41)), rad = F(F(.018f) + F(F(.20f) * F(F(hr * hr) * hr))); float distance = F(SiteDistance(q, Site(j, seed)) / rad); distance = F(distance * (1 + .22 * (F(FbmShifted(impact, j * 4096) / 131072.0) - .5))); float strength = (float)((Rand(j, (int)seed, 19) <= .25 + .7 * d.Age ? 1 : 0) * (1 - d.Erosion * .96) * (1 - d.Volcanic * .8)); double bowl = -(1 - Sm(.12f, 1, distance)) + .32 * Math.Exp(-Math.Pow(Math.Abs(distance - 1) * 7, 2)) + .22 * Math.Exp(-distance * distance * 65) * Sm(.06f, .16f, rad); h = F(h + rad * .10f * (float)(strength * bowl)); }
        return h;
    }
    private static float DrainNoise(float[] q, float seed) { float a = Fbm(Canon(q, seed, 4)); int[] p = Canon(q, seed, 12); for (int i = 0; i < 3; i++) p[i] = unchecked(p[i] + (int)Math.Floor((a * 3 + 16) / 32)); return Noise(p) / 4096f; }

    /// <summary>Queries solid terrain for a rocky or icy body, in body-fixed coordinates.</summary>
    public static SurfaceSample Query(SurfaceDescriptor descriptor, Vector3d direction, double season = 0)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.FieldVersion is not (SurfaceDescriptor.LegacyFieldVersion or SurfaceDescriptor.CurrentFieldVersion)) throw new NotSupportedException($"Unsupported surface field version {descriptor.FieldVersion}.");
        if (descriptor.IsGasBody) throw new NotSupportedException("Gas bodies do not expose solid surface geography.");
        return EvaluateSourceField(descriptor, direction, season);
    }

    /// <summary>Evaluates the archived scalar appearance field, including gas bodies. This is not a solid terrain claim for gas bodies.</summary>
    public static SurfaceSample EvaluateAppearanceField(SurfaceDescriptor descriptor, Vector3d direction, double season = 0)
    {
        ArgumentNullException.ThrowIfNull(descriptor);
        if (descriptor.FieldVersion is not (SurfaceDescriptor.LegacyFieldVersion or SurfaceDescriptor.CurrentFieldVersion))
            throw new NotSupportedException($"Unsupported surface field version {descriptor.FieldVersion}.");
        return EvaluateSourceField(descriptor, direction, season);
    }
    private static SurfaceSample EvaluateSourceField(SurfaceDescriptor d, Vector3d direction, double season)
    {
        ArgumentNullException.ThrowIfNull(d);

        if (!double.IsFinite(season) || !float.IsFinite(F(season)) || !double.IsFinite(direction.X) || !double.IsFinite(direction.Y) || !double.IsFinite(direction.Z)) throw new ArgumentOutOfRangeException(nameof(direction));
        double magnitude = Math.Sqrt(direction.X * direction.X + direction.Y * direction.Y + direction.Z * direction.Z);
        if (magnitude == 0 || !double.IsFinite(magnitude)) throw new ArgumentOutOfRangeException(nameof(direction));
        float[] q = [F(direction.X / magnitude), F(direction.Y / magnitude), F(direction.Z / magnitude)];
        float seed = F(d.Seed % 100000), seas = F(season);
        float[] s = Add(q, new[] { 0, 1, 2 }.Select(i => Rand((int)seed, 101 + i, 0) * 2).ToArray().Select(x => (float)x).ToArray());
        int[] canon = Canon(q, seed, 5); float[] warpNoise = new[] { 0, 31, 71 }.Select(k => Fb(canon.Select(x => unchecked(x + k * 4096)).ToArray())).ToArray();
        float[] w = Norm(Add(q, Mul(Add(warpNoise, new float[] { -.5f, -.5f, -.5f }), .16f)));
        float fine = Fb(Mul(s, 43));
        int[] wi = Canon(q, seed, 5); float[] raw = new[] { 0, 1, 2 }.Select(i => { double y = q[i] * 8388608, k = Math.Floor(y), round = y - k == .5 ? k + ((long)k & 1) : Math.Round(y); return F(round + Math.Floor((Fbm(wi.Select(x => unchecked(x + new[] { 0, 31, 71 }[i] * 4096)).ToArray()) - 65536) * 256 / 25.0 + .5)); }).ToArray();
        double ul = Math.Sqrt(raw.Sum(x => Math.Pow(x / 8388608.0, 2)));
        var near = Enumerable.Range(0, 12).Select(i => { Float3 c = Site(i, seed); int[] ci = [(int)Math.Round(c.X * 8388608, MidpointRounding.ToEven), (int)Math.Round(c.Y * 8388608, MidpointRounding.ToEven), (int)Math.Round(c.Z * 8388608, MidpointRounding.ToEven)]; double dist = Math.Sqrt(Enumerable.Range(0, 3).Sum(k => Math.Pow(raw[k] / 8388608.0 / ul - ci[k] / 8388608.0, 2))); return (c, ci, dist); }).OrderBy(x => x.dist).ToArray();
        var ca = near[0].ci; var cb = near[1].ci; double dot = Enumerable.Range(0, 3).Sum(i => (double)raw[i] * (ca[i] - cb[i])) / 70368744177664.0; double nn = Enumerable.Range(0, 3).Sum(i => (double)cb[i] * cb[i] - (double)ca[i] * ca[i]) / 70368744177664.0; float edge = F(Math.Abs((2 * dot / ul + nn) / Math.Max(near[0].dist + near[1].dist, 1e-8))), ridge = F(Math.Exp(-edge * 35) * d.Geo), province = Fb(Mul(s, 3.5f)), land = -1;
        for (int j = 0; j < 7; j++) if (j <= 2 + d.Morph * 4) { int k = j + 80; float size = F(.43 + .48 * Rand(k, (int)seed, 9)); land = Math.Max(land, 1 - SiteDistance(w, Site(k, seed)) / size); }
        float coast = Fb(Mul(s, 13)); land = F(land + d.CoastRoughness * (coast - .45f) * 2); float continental = Sm(-.30f, .36f, land), upland = Sm(.05f, .5f, land), mountain = F(Math.Exp(-edge * 28) * d.Geo * upland * (.3 + .7 * Fb(Mul(s, 19)))); float drainage = F(Math.Pow(Math.Max(0, 1 - Math.Abs(DrainNoise(q, seed) - .5) * 2), 9));
        float h = (continental - .48f) * (float)d.ContinentRelief + mountain * (float)d.MountainRelief + (fine - .5f) * .003f * (1 - (float)d.Erosion * .8f) - drainage * (float)d.ValleyDepth * (float)d.Erosion * upland;
        h = Mix(h, (province - .5f) * .025f + ridge * (.004f + .009f * Fb(Mul(s, 18))) + (fine - .5f) * .004f * (1 - (float)d.Erosion * .85f), 1 - Sm(.005f, .09f, (float)d.Water)); float baseHeight = h; h = Impact(q, seed, d, h); float crater = h - baseHeight, sea = -.013f + (float)Math.Sqrt(d.Water) * .030f, transport = Math.Clamp((float)d.Air * (float)d.HeatTransport, 0, .95f); float t = (float)d.SurfaceTemperatureK + (float)d.LatitudeCoolingK * (.33f - Math.Abs(q[1]) * Math.Abs(q[1])) * (1 - transport * .6f) + (float)Math.Sin(seas * 6.2831853f) * (float)d.ClimateTilt * q[1] * (float)d.SeasonAmplitudeK * (1 - transport * .5f) - Math.Min(75, Math.Max(0, h - sea) * (float)(d.RadiusM / 1000) * (float)d.LapseRateKPerKm * .12f) + q[2] * (float)d.TidalContrastK * (1 - transport) * (d.ClimateLocked ? 1 : 0);
        if (!double.IsFinite(d.IceFraction) || d.IceFraction is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(d.IceFraction));
        float macroField = 0, basinField = 0, chainField = 0;
        if (d.FieldVersion == SurfaceDescriptor.CurrentFieldVersion)
        {
            // Version 2 adds broad warped provinces, regional basin relief and a
            // coherent ridge network. Radius-relative amplitudes are capped
            // by a 250 km reference radius; these are morphology proxies, not tectonic plates.
            float macro = macroField = Fb(Mul(s, .72f));
            float basin = basinField = Fb(Mul(Add(s, new float[] { 17.25f, -8.5f, 4.75f }), 1.35f));
            float chain = chainField = Fb(Mul(Add(s, new float[] { -3.5f, 11.75f, 22.0f }), 5.25f));
            float climateDamp = (float)Math.Clamp(1 - d.Erosion * .55, .2, 1);
            float rocky = d.IsGasBody ? 0 : 1;
            float extra = rocky * (macro - .5f) * .018f + rocky * (basin - .5f) * .006f * climateDamp
                + rocky * ridge * (.3f + .7f * chain) * .006f * (1 - (float)d.Age * .45f);
            float reliefScale = (float)(Math.Min(1, 250_000 / d.RadiusM) * (1 - .5 * d.IceFraction));
            extra = F(extra * reliefScale);
            h = F(h + extra); t = F(t - Math.Min(18, Math.Max(0, extra) * (float)(d.RadiusM / 1000) * (float)d.LapseRateKPerKm * .08f));
        }
        return new(w[0], w[1], w[2], edge, land, continental, upland, mountain, drainage, ridge, fine, province, coast, baseHeight, crater, h, h * d.RadiusM, t, d.Water >= .015 ? 1 - Sm(sea - .0005f, sea + .0005f, h) : 0, macroField, basinField, chainField);
    }
    public static SurfaceSample QueryGeographic(SurfaceDescriptor descriptor, double latitudeDegrees, double longitudeDegrees, double season = 0) =>
        Query(descriptor, SurfaceCoordinates.FromLatitudeLongitude(latitudeDegrees, longitudeDegrees), season);

    public static void QueryBatch(SurfaceDescriptor descriptor, ReadOnlySpan<Vector3d> directions, Span<SurfaceSample> destination, double season = 0)
    {
        if (destination.Length < directions.Length) throw new ArgumentException("Destination is shorter than directions.", nameof(destination));
        for (int i = 0; i < directions.Length; i++) destination[i] = Query(descriptor, directions[i], season);
    }
}
