using System.Text.Json;
using Universe.Core;
using Universe.Terrain;
using Xunit.Abstractions;

namespace Universe.Headless.Tests;

public sealed class PlanetarySurfaceTests(ITestOutputHelper output)
{
    [Fact]
    public void SourceAppearanceInputsAreDeterministicAndBodyFixed()
    {
        var body = new SurfaceBodyProperties(new StableId(3901), 42, false, 1, 0, .02,
            6_000_000, 288, 24, 23.4*Math.PI/180, false);
        var first = SurfaceDescriptor.FromBody(body);
        var second = SurfaceDescriptor.FromBody(body);
        Assert.Equal(first.SourceRockColor, second.SourceRockColor);
        Assert.Equal(first.SourceAccentColor, second.SourceAccentColor);
        Assert.Equal(first.SourceGasColor, second.SourceGasColor);
        Assert.Equal(first.SourceIceTint, second.SourceIceTint);
        Assert.Equal(new Vector3d(.52,.19,.075), first.SourceRockColor);
        Assert.Equal(new Vector3d(.65,.53,.30), first.SourceAccentColor);
        Assert.InRange(Math.Abs(first.Geo-.2841552644968033),0,1e-12);
        Assert.InRange(Math.Abs(first.Water-.1521472420141869),0,1e-12);
        Assert.InRange(Math.Abs(first.SourceGasColor.X-.5484167473583925),0,1e-12);
        Assert.InRange(Math.Abs(first.SourceIceTint.Z-.6505832253815607),0,1e-12);
        Assert.InRange(Math.Abs(first.SourceLiquidAbsorption.X-.6721958427029533),0,1e-12);
        Assert.InRange(Math.Abs(first.SourceLiquidScatter.Y-.09731902849421224),0,1e-12);
        Assert.InRange(first.SourceIceCover, 0, 1);
        Assert.InRange(first.SourceLiquidAbsorption.X, .65, 1.71);
        Assert.InRange(first.SourceLiquidScatter.Z, .11, .21);
    }

    [Fact]
    public void VersionTwoReliefHasMetricCapAndIceProxy()
    {
        var d=SurfaceDescriptor.FromBody(new SurfaceBodyProperties(new StableId(35),42,false,1,0,.02,6_000_000,288,24,.4,false));
        foreach(double radius in new[]{250_000d,1_700_000d,6_000_000d,70_000_000d})
        foreach(int i in Enumerable.Range(0,64))
        {
            var q=SurfaceCoordinates.FromLatitudeLongitude(-89+178d*i/63,i*137.507764);
            var v2=d with { RadiusM=radius };var v1=v2 with { FieldVersion=1 };
            Assert.InRange(Math.Abs(PlanetarySurface.Query(v2,q).ElevationM-PlanetarySurface.Query(v1,q).ElevationM),0,4751);
        }
        var point=new Vector3d(1,0,1);
        double legacy=PlanetarySurface.Query(d with { FieldVersion=1 },point).ElevationM;
        double rock=PlanetarySurface.Query(d with { IceFraction=0 },point).ElevationM-legacy;
        double ice=PlanetarySurface.Query(d with { IceFraction=1 },point).ElevationM-legacy;
        Assert.InRange(Math.Abs(ice-rock*.5),0,1);
    }

    [Fact]
    public void MaterialModelIsDeterministicBoundedAndPhysicallyDriven()
    {
        var baseSurface = SurfaceDescriptor.Create(new StableId(350), 42, false, 6_000_000, 285,
            .35, .2, .45, .4, .5, .3, .2, 65, 42, 6.5, .7, 100, .4, false) with { IceFraction = .1 };
        var q = SurfaceCoordinates.FromLatitudeLongitude(18, 179.999);
        var descriptor = PlanetaryMaterialDescriptor.FromSurface(baseSurface);
        var field = PlanetarySurface.Query(baseSurface, q);
        var first = PlanetaryMaterial.Query(descriptor, field, q);
        Assert.Equal(first, PlanetaryMaterial.Query(descriptor, field, q));
        Assert.All(new[] { first.AlbedoR, first.AlbedoG, first.AlbedoB, first.Roughness, first.Rock, first.IronProxy,
            first.Basalt, first.Sediment, first.Regolith, first.Ice }, x => Assert.True(double.IsFinite(x) && x is >= 0 and <= 1));
        Assert.InRange(Math.Abs(first.Rock + first.IronProxy + first.Basalt + first.Sediment + first.Regolith + first.Ice - 1), 0, 1e-12);
        var hot = baseSurface with { SurfaceTemperatureK = 700, IceFraction = 0, Water = .05, Volcanic = .95 };
        var cold = baseSurface with { SurfaceTemperatureK = 80, IceFraction = .95, Water = .8 };
        var hotMaterial = PlanetaryMaterial.Query(PlanetaryMaterialDescriptor.FromSurface(hot), PlanetarySurface.Query(hot, q), q);
        var coldMaterial = PlanetaryMaterial.Query(PlanetaryMaterialDescriptor.FromSurface(cold), PlanetarySurface.Query(cold, q), q);
        Assert.True(hotMaterial.Basalt > first.Basalt);
        Assert.True(coldMaterial.Ice > hotMaterial.Ice);
        var dry = baseSurface with { Water = 0, Erosion = 0 };
        var wet = baseSurface with { Water = .9, Erosion = .95 };
        Assert.NotEqual(PlanetaryMaterial.Query(PlanetaryMaterialDescriptor.FromSurface(dry), PlanetarySurface.Query(dry, q) with { OceanMask = 0 }, q).Sediment,
            PlanetaryMaterial.Query(PlanetaryMaterialDescriptor.FromSurface(wet), PlanetarySurface.Query(wet, q) with { OceanMask = 0 }, q).Sediment);
        Assert.Throws<NotSupportedException>(() => PlanetaryMaterial.Query(descriptor with { Version = 2 }, field, q));
    }

    [Fact]
    public void VersionTwoSeedAtlasIsDiverseAndRadiusUsesMetres()
    {
        var baseDescriptor=SurfaceDescriptor.FromBody(new SurfaceBodyProperties(new StableId(35),42,false,1,0,.02,6_000_000,288,24,.4,false));
        var signatures=new HashSet<string>();
        foreach(int seed in new[]{-1,0,14,31,42,99999})
        {
            var d=baseDescriptor with { Seed=seed };
            var samples=Enumerable.Range(0,96).Select(i=>PlanetarySurface.QueryGeographic(d,-89+178d*i/95,i*137.507764)).ToArray();
            Assert.All(samples,x=>{Assert.True(double.IsFinite(x.ElevationM));Assert.InRange(x.HeightFraction,-.25,.25);Assert.Equal(x.HeightFraction*d.RadiusM,x.ElevationM);});
            Assert.True(samples.Max(x=>x.ElevationM)-samples.Min(x=>x.ElevationM)>1000);
            signatures.Add(string.Join(",",samples.Take(8).Select(x=>x.HeightFraction.ToString("R",System.Globalization.CultureInfo.InvariantCulture))));
            var q=new Vector3d(1,1,1);
            var a=PlanetarySurface.Query(d,q);var b=PlanetarySurface.Query(d with { RadiusM=1_700_000 },q);
            Assert.InRange(Math.Abs(a.HeightFraction-b.HeightFraction),0,.019);
            Assert.Equal(b.HeightFraction*1_700_000,b.ElevationM);
        }
        Assert.Equal(6,signatures.Count);
    }

    [Fact]
    public void CommittedVersionTwoCheckpointsRemainStable()
    {
        using var doc=JsonDocument.Parse(File.ReadAllText("morphology.v2.json"));
        foreach(var row in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            var descriptor=row.GetProperty("descriptor").Deserialize<SurfaceDescriptor>()!;
            foreach(var point in row.GetProperty("samples").EnumerateArray())
            {
                var q=point.GetProperty("direction").Deserialize<Vector3d>();
                var expected=point.GetProperty("sample").Deserialize<SurfaceSample>();
                var actual=PlanetarySurface.Query(descriptor,q);
                Assert.InRange(Math.Abs(expected.ElevationM-actual.ElevationM),0,descriptor.RadiusM*2e-7);
                Assert.Equal(expected.MacroRelief,actual.MacroRelief);
                Assert.Equal(expected.BasinRelief,actual.BasinRelief);
                Assert.Equal(expected.ChainRelief,actual.ChainRelief);
            }
        }
    }

    [Fact]
    public void VersionTwoMorphologyIsDeterministicContinuousBoundedAndDiverse()
    {
        var descriptor = SurfaceDescriptor.Create(new StableId(35), 42, false, 6_000_000, 288, .4, .2, .3, .5, .5, .2, .1, 65, 42, 6.5, .7, 100, .4, false);
        var v2 = descriptor with { FieldVersion = 2 };
        var v1 = descriptor with { FieldVersion = 1 };
        var directions = Enumerable.Range(0, 512).Select(i => SurfaceCoordinates.FromLatitudeLongitude(-89.5 + 179.0 * i / 511, i * 137.507764)).ToArray();
        var values = directions.Select(q => PlanetarySurface.Query(v2, q).HeightFraction).ToArray();
        Assert.Equal(values, directions.Select(q => PlanetarySurface.Query(v2, q).HeightFraction));
        Assert.True(values.Max() - values.Min() > .004, "Expected multiscale relief diversity over the documented 512 point sphere sample.");
        Assert.All(values, h => Assert.InRange(h, -.25, .25));
        Assert.Equal(PlanetarySurface.Query(v1, new Vector3d(0, 1, 0)).HeightFraction,
            PlanetarySurface.Query(descriptor with { FieldVersion = 1 }, new Vector3d(0, 1, 0)).HeightFraction);
        var seamA = PlanetarySurface.Query(v2, new Vector3d(1, 1e-7, 1));
        var seamB = PlanetarySurface.Query(v2, new Vector3d(1, -1e-7, 1));
        Assert.InRange(Math.Abs(seamA.HeightFraction - seamB.HeightFraction), 0, 1e-4);
        output.WriteLine($"N3.4 v2 6000 km body, 512 Fibonacci-like directions: range {values.Min():G6}..{values.Max():G6}; seam delta {Math.Abs(seamA.HeightFraction-seamB.HeightFraction):G6}.");
    }

    [Fact]
    public void ArchivedSurfaceFixturesMatchAllFields()
    {
        var worstErrors = new Dictionary<string, double>(StringComparer.Ordinal);
        int caseCount = 0, sampleCount = 0;
        using var fixture = JsonDocument.Parse(File.ReadAllText("surface-fixtures.v1.json"));
        foreach (var row in fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            caseCount++;
            var body = row.GetProperty("body");
            var v = row.GetProperty("visual");
            double N(string name) => v.GetProperty(name).GetDouble();
            var seed = body.GetProperty("seed").GetInt32();
            var d = SurfaceDescriptor.FromBody(new SurfaceBodyProperties(
                new StableId((ulong)(seed + 1001)), seed, body.GetProperty("kind").GetString() == "gas",
                body.GetProperty("massEarth").GetDouble(), body.GetProperty("gasFraction").GetDouble(),
                body.GetProperty("iceFraction").GetDouble(), body.GetProperty("radiusKm").GetDouble() * 1000,
                body.GetProperty("temperatureK").GetDouble(), body.GetProperty("rotationHours").GetDouble(),
                body.GetProperty("tiltDegrees").GetDouble() * Math.PI / 180, N("climateLocked") != 0));
            // Archived source fixture remains an explicit v1 compatibility check.
            d = d with { FieldVersion = SurfaceDescriptor.LegacyFieldVersion };
            foreach (var (field, actual) in new[] { ("surfaceTemp", d.SurfaceTemperatureK), ("water", d.Water), ("air", d.Air), ("geo", d.Geo), ("age", d.Age), ("morph", d.Morph), ("erosion", d.Erosion), ("volcanic", d.Volcanic) })
                Assert.InRange(Math.Abs(actual - N(field)), 0, 2e-5);
            foreach (var sample in row.GetProperty("samples").EnumerateArray())
            {
                sampleCount++;
                var q = sample.GetProperty("point").GetProperty("q"); var expected = sample.GetProperty("output");
                var actual = PlanetarySurface.EvaluateAppearanceField(d, new Vector3d(q[0].GetDouble(), q[1].GetDouble(), q[2].GetDouble()));
                void Near(string key, double got, double tolerance)
                {
                    var exp = expected.GetProperty(key).GetDouble();
                    double error = Math.Abs(got - exp);
                    if (!worstErrors.TryGetValue(key, out double worst) || error > worst) worstErrors[key] = error;
                    Assert.True(error <= tolerance, $"{body.GetProperty("id").GetString()} {sample.GetProperty("point").GetProperty("id").GetString()} {key}: expected {exp:R}, got {got:R}, error {error:R}, tolerance {tolerance:R}");
                }
                Near("edge", actual.Edge, 2e-5); Near("warpX", actual.WarpX, 2e-6); Near("warpY", actual.WarpY, 2e-6); Near("warpZ", actual.WarpZ, 2e-6);
                Near("land", actual.Land, 2e-5); Near("continental", actual.Continental, 2e-5); Near("upland", actual.Upland, 2e-5); Near("mountain", actual.Mountain, 2e-5); Near("drainage", actual.Drainage, 2e-5); Near("ridge", actual.Ridge, 2e-5); Near("fine", actual.Fine, 2e-5); Near("province", actual.Province, 2e-5); Near("coastNoise", actual.CoastNoise, 2e-5); Near("base", actual.BaseHeight, 2e-5); Near("craters", actual.Craters, 2e-5); Near("height", actual.HeightFraction, 2e-5); Near("temperature", actual.TemperatureK, 2e-3); Near("ocean", actual.OceanMask, 2e-5);
            }
        }
        output.WriteLine($"Surface source parity: {caseCount} cases, {sampleCount} directions; worst absolute errors by field: {JsonSerializer.Serialize(worstErrors)}");
    }

    [Fact]
    public void BatchAndScalarAreOrderIndependentAndGasHasNoSolidSurface()
    {

        var d = SurfaceDescriptor.Create(new StableId(1), 42, false, 6e6, 288, .4, .2, .3, .5, .5, .2, .1, 65, 42, 6.5, .7, 100, .4, false);
        Vector3d[] q = [new(0, 1, 0), new(0, 0, 1), new(1, 0, 0)]; SurfaceSample[] batch = new SurfaceSample[q.Length];
        PlanetarySurface.QueryBatch(d, q, batch);
        Assert.Equal(PlanetarySurface.Query(d, q[2]), batch[2]);
        Assert.Equal(batch[0], PlanetarySurface.Query(d, q[0]));
        var gas = d with { IsGasBody = true };
        Assert.Throws<NotSupportedException>(() => PlanetarySurface.Query(gas, q[0]));
        Assert.Throws<ArgumentOutOfRangeException>(() => PlanetarySurface.Query(d, new Vector3d(0, 0, 0)));
    }

    [Fact]
    public void NonzeroSeasonalPhasesMatchTargetedArchivedSourceProbes()
    {
        using var probes = JsonDocument.Parse(File.ReadAllText("surface-season-probes.v1.json"));
        using var sourceFixture = JsonDocument.Parse(File.ReadAllText("surface-fixtures.v1.json"));
        var sourceRows = sourceFixture.RootElement.GetProperty("cases").EnumerateArray()
            .ToDictionary(item => item.GetProperty("body").GetProperty("id").GetString()!, StringComparer.Ordinal);
        foreach (var row in probes.RootElement.GetProperty("cases").EnumerateArray())
        {
            var body = row.GetProperty("bodyId").GetString()!;
            var seed = row.GetProperty("seed").GetInt32();
            var sourceBody = sourceRows[body];
            var bodyProperties = sourceBody.GetProperty("body");
            var visual = sourceBody.GetProperty("visual");
            var descriptor = SurfaceDescriptor.FromBody(new SurfaceBodyProperties(
                new StableId((ulong)(seed + 1001)), seed, bodyProperties.GetProperty("kind").GetString() == "gas",
                bodyProperties.GetProperty("massEarth").GetDouble(), bodyProperties.GetProperty("gasFraction").GetDouble(),
                bodyProperties.GetProperty("iceFraction").GetDouble(), bodyProperties.GetProperty("radiusKm").GetDouble() * 1000,
                bodyProperties.GetProperty("temperatureK").GetDouble(), bodyProperties.GetProperty("rotationHours").GetDouble(),
                bodyProperties.GetProperty("tiltDegrees").GetDouble() * Math.PI / 180,
                row.GetProperty("climateLocked").GetBoolean()));
            descriptor = descriptor with { FieldVersion = SurfaceDescriptor.LegacyFieldVersion };
            var point = row.GetProperty("pointId").GetString();
            var sourcePoint = sourceBody.GetProperty("samples").EnumerateArray()
                .Single(item => item.GetProperty("point").GetProperty("id").GetString() == point).GetProperty("point").GetProperty("q");
            var direction = new Vector3d(sourcePoint[0].GetDouble(), sourcePoint[1].GetDouble(), sourcePoint[2].GetDouble());
            var expected = row.GetProperty("output");
            var actual = PlanetarySurface.EvaluateAppearanceField(descriptor, direction, row.GetProperty("season").GetDouble());
            Assert.InRange(Math.Abs(actual.TemperatureK - expected.GetProperty("temperature").GetDouble()), 0, 2e-3);
            Assert.InRange(Math.Abs(actual.HeightFraction - expected.GetProperty("height").GetDouble()), 0, 2e-5);
            Assert.InRange(Math.Abs(actual.OceanMask - expected.GetProperty("ocean").GetDouble()), 0, 2e-5);
        }
    }

    [Fact]
    public void GeographicPolesAndAntimeridianAreCanonicalAndQueriesAreThreadSafe()
    {
        var descriptor = SurfaceDescriptor.Create(new StableId(0x1234), 42, false, 6_000_000, 288, .4, .2, .3, .5, .5, .2, .1, 65, 42, 6.5, .7, 100, .4, false);
        Assert.Equal(new Vector3d(0, 1, 0), SurfaceCoordinates.FromLatitudeLongitude(90, 37));
        Assert.Equal(new Vector3d(0, -1, 0), SurfaceCoordinates.FromLatitudeLongitude(-90, -91));
        Assert.Equal(SurfaceCoordinates.FromLatitudeLongitude(0, -180), SurfaceCoordinates.FromLatitudeLongitude(0, 180));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceCoordinates.FromLatitudeLongitude(90.001, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceCoordinates.FromLatitudeLongitude(0, double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => SurfaceDescriptor.FromBody(new SurfaceBodyProperties(new StableId(4), 1, false, 1, 1.01, .1, 6e6, 288, 24, 0, false)));
        Assert.Equal(0, SurfaceDescriptor.Create(new StableId(2), 100000, false, 6e6, 288, .2, .2, .2, .2, .2, .2, .2, 65, 42, 6.5, .7, 100, .4, false).Seed);
        Assert.Equal(-1, SurfaceDescriptor.Create(new StableId(3), -1, false, 6e6, 288, .2, .2, .2, .2, .2, .2, .2, 65, 42, 6.5, .7, 100, .4, false).Seed);
        var directions = Enumerable.Range(0, 128).Select(i => SurfaceCoordinates.FromLatitudeLongitude(-89 + i * 178.0 / 127, i * 137.5)).ToArray();
        var expected = directions.Select(q => PlanetarySurface.Query(descriptor, q)).ToArray();
        Assert.Throws<NotSupportedException>(() => PlanetarySurface.Query(descriptor with { FieldVersion = 99 }, directions[0]));
        Parallel.For(0, directions.Length, i => Assert.Equal(expected[i], PlanetarySurface.Query(descriptor, directions[i])));
        Assert.Equal(expected[17], PlanetarySurface.QueryGeographic(descriptor, -89 + 17 * 178.0 / 127, 17 * 137.5));
    }
}
