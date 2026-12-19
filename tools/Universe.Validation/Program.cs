using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Universe.Generation;
using static Universe.Generation.StellarUnits;

const double EarthMass = 5.9722e24;
var options = ParseArgs(args);
var JsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
var catalogs = Catalogs.Load();
var planetary = catalogs.Planetary;
var secondaries = new SecondarySystemGenerator(planetary, catalogs.Secondary);
if (options.ContainsKey("snapshots"))
{
    var inputs = JsonSerializer.Deserialize<Input[]>(Console.In.ReadToEnd(), JsonOptions) ?? [];
    var systems = inputs.Select(input => secondaries.Generate(input.ToNative())).ToArray();
    Console.WriteLine(JsonSerializer.Serialize(systems.Zip(inputs, (system, input) => Snapshot(system, input)), JsonOptions));
    if (systems.Any(system => SystemValidator.Check(system).Count > 0)) Environment.ExitCode = 1;
    return;
}
if (options.TryGetValue("sweep", out _))
{
    var results = ParameterSweep(secondaries);
    WriteSummary(new
    {
        mode = "parameter-sweep",
        count = results.Cases.Count,
        failedCases = results.Failed,
        cases = results.Cases,
        description = "Deterministic corner and midrange grid over stellar mass, metallicity, disk, lifetime and population mode."
    });
    if (results.Failed > 0) Environment.ExitCode = 1;
    return;
}
int start = GetInt(options, "start", 0), count = GetInt(options, "count", 10000);
if (count < 1 || count > 1_000_000) throw new ArgumentOutOfRangeException(nameof(count));
var timer = Stopwatch.StartNew();
long allocatedBefore = GC.GetTotalAllocatedBytes(true);
var aggregate = new BatchAggregate();
for (int i = 0; i < count; i++)
{
    double seed = (double)start + i;
    var input = new StellarGenerationInput(seed, !options.ContainsKey("manual"),
        GetDouble(options, "mass", 1) * SolarMassKg, GetDouble(options, "metal", 0),
        GetDouble(options, "disk", 3), GetDouble(options, "life", 3) * MyrSeconds);
    var system = secondaries.Generate(input);
    aggregate.Accept(system);
    if (i % 128 == 0) GC.Collect(0, GCCollectionMode.Optimized, false);
}
timer.Stop();
WriteSummary(aggregate.Finish("native-batch", count, timer.Elapsed.TotalSeconds,
    GC.GetTotalAllocatedBytes(true) - allocatedBefore));
if (aggregate.FailedSystems > 0) Environment.ExitCode = 1;

void WriteSummary(object report)
{
    var json = JsonSerializer.Serialize(report, JsonOptions);
    if (options.TryGetValue("report", out var path)) File.WriteAllText(path!, json + Environment.NewLine);
    Console.WriteLine(json);
}

static Dictionary<string, string?> ParseArgs(string[] args)
{
    var result = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
    for (int i = 0; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--", StringComparison.Ordinal)) throw new ArgumentException($"Unexpected argument {args[i]}");
        var key = args[i][2..];
        if (key is "manual" or "sweep" or "snapshots") { result[key] = null; continue; }
        if (++i >= args.Length) throw new ArgumentException($"Missing value for --{key}");
        result[key] = args[i];
    }
    return result;
}
static int GetInt(Dictionary<string, string?> args, string key, int fallback) => args.TryGetValue(key, out var v) ? int.Parse(v!, CultureInfo.InvariantCulture) : fallback;
static double GetDouble(Dictionary<string, string?> args, string key, double fallback) => args.TryGetValue(key, out var v) ? double.Parse(v!, CultureInfo.InvariantCulture) : fallback;

static object Snapshot(SecondarySystem s, Input input)
{
    var current = s.Planets.ToDictionary(p => p.Planet.Ordinal);
    var stars = s.Intrinsic.Stellar;
    var multiple = stars.Multiple;
    var orbitalNodes = OrbitalStability.BuildNodes(s).Select(n => new
    {
        id = n.Id,
        parent = n.ParentId,
        m = n.MassSolar,
        factor = n.Factor,
        o = n.Orbit is null ? null : new Dictionary<string, object?>
        {
            ["a"] = n.Orbit.SemiMajorAxisM,
            ["e"] = n.Orbit.Eccentricity,
            ["mu"] = n.Orbit.GravitationalParameter,
            ["i"] = n.Orbit.InclinationRadians,
            ["Omega"] = n.Orbit.AscendingNodeRadians,
            ["omega"] = n.Orbit.PeriapsisRadians,
            ["M0"] = n.Orbit.MeanAnomalyRadians
        }
    });
    var planets = s.Intrinsic.Planets.Select(p =>
    {
        var sec = current[p.Ordinal];
        return MapPlanet(p, sec);
    });
    var regions = s.MinorBodies.Regions.Select(r => new
    {
        id = RegionName(r.Kind),
        kind = RegionName(r.Kind),
        a = r.InnerM / AuMetres,
        b = r.OuterM / AuMetres,
        mass = r.BudgetKg,
        count = r.Count,
        dwarf = r.HasDwarf ? 1 : 0,
        dm = r.DwarfMassKg,
        allocated = r.AllocatedKg,
        residual = r.ResidualKg,
        density = r.DensityKgPerM3,
        seed = r.LegacySeed,
        samples = new[] { 0L, Math.Max(0, r.TotalCount - 1) }.Distinct().Where(i => i < r.TotalCount).Select(i => MapBody(s.MinorBodies.Materialize(r.Kind, i)))
    });
    return new
    {
        input = new { seed = input.Seed, mass = input.Mass, metal = input.Metal, disk = input.Disk, life = input.Life, population = input.Automatic ? "auto" : "manual" },
        stellar = MapStar(stars.Primary, stars.CurrentHost, input.Automatic),
        multiple = multiple is null ? null : new
        {
            a = multiple.SeparationM / AuMetres,
            e = multiple.Eccentricity,
            outer = multiple.OuterSeparationM / AuMetres,
            mode = multiple.Mode,
            bounds = new object[] { multiple.InnerBoundM / AuMetres, double.IsPositiveInfinity(multiple.OuterBoundM) ? "Infinity" : multiple.OuterBoundM / AuMetres },
            stars = multiple.Stars.Select(star => MapStar(star, star.Properties, true))
        },
        formation = new
        {
            solid = s.Intrinsic.Formation.Disk.SolidKg / EarthMass,
            gas = s.Intrinsic.Formation.Disk.GasKg / EarthMass,
            snow = s.Intrinsic.SnowLineM / AuMetres,
            initial = s.Intrinsic.Formation.InitialCount,
            merged = s.Intrinsic.Formation.Merged,
            ejected = s.Intrinsic.Formation.Ejected,
            lostSolid = s.Intrinsic.Formation.LostSolidKg / EarthMass,
            lostGas = s.Intrinsic.Formation.LostGasKg / EarthMass
        },
        history = s.Intrinsic.History is null ? null : new
        {
            stage = s.Intrinsic.History.Stage,
            lost = s.Intrinsic.History.Lost.Select(x => new { i = x.Ordinal, reason = LossName(x.Reason) })
        },
        planets,
        orbits = orbitalNodes,
        minorBodies = new { host = s.MinorBodies.Host, m = s.MinorBodies.HostMassKg / SolarMassKg, budget = s.MinorBodies.BudgetKg, regions },
        stability = MapStability(OrbitalStability.Audit(s))
    };
}

static object MapStar(StellarState state, StellarProperties current, bool automatic)
{
    var b = state.Birth; var birth = b.Properties;
    var result = new Dictionary<string, object?>
    {
        ["mass"] = current.MassKg / SolarMassKg,
        ["radiusSolar"] = current.RadiusM / SolarRadiusM,
        ["luminosity"] = current.LuminosityW / SolarLuminosityW,
        ["temperature"] = current.TemperatureK,
        ["rgb"] = new[] { current.Rgb.Red, current.Rgb.Green, current.Rgb.Blue },
        ["spectralClass"] = current.Classification.SpectralClass,
        ["subtype"] = current.Classification.Subtype,
        ["luminosityClass"] = current.Classification.LuminosityClass,
        ["age"] = b.AgeSeconds / GyrSeconds,
        ["metal"] = b.MetallicityDex
    };
    if (automatic)
    {
        result["stage"] = state.Stage; result["initialMass"] = birth.MassKg / SolarMassKg;
        result["formationRadius"] = birth.RadiusM / SolarRadiusM; result["formationLuminosity"] = birth.LuminosityW / SolarLuminosityW;
        result["lifetime"] = b.LifetimeSeconds / GyrSeconds; result["disk"] = b.DiskPercent; result["diskLife"] = b.DiskLifetimeSeconds / MyrSeconds;
        result["activity"] = b.Activity; result["peakR"] = state.PeakRadiusM / SolarRadiusM; result["peakL"] = state.PeakLuminosityW / SolarLuminosityW;
    }
    return result;
}

static object MapPlanet(PlanetState p, PlanetSecondaries sec)
{
    var e = p.Precursor; var rotation = MapRotation(sec.Rotation);
    var sat = sec.Satellites;
    return new
    {
        i = p.Ordinal,
        a = p.OrbitM / AuMetres,
        formationAU = e.FormationOrbitM / AuMetres,
        core = e.CoreKg / EarthMass,
        env = e.EnvelopeKg / EarthMass,
        iceMass = e.IceKg / EarthMass,
        birth = e.BirthSeconds / MyrSeconds,
        isolation = e.IsolationKg / EarthMass,
        target = e.EnvelopeTargetKg / EarthMass,
        criticalTime = e.CriticalTimeSeconds / MyrSeconds,
        runaway = e.CriticalTimeSeconds.HasValue ? (bool?)true : null,
        m = p.MassKg / EarthMass,
        radius = p.RadiusM / 6371000,
        g = p.GasFraction,
        ice = p.IceFraction,
        temp = p.TemperatureK,
        birthOrbit = p.BirthOrbitM / AuMetres,
        birthTemp = p.BirthTemperatureK,
        type = p.Class switch { PlanetClass.Rocky => "rocky", PlanetClass.SubNeptune => "subNeptune", _ => "giant" },
        composition = p.Composition == PlanetComposition.VolatileRich ? "volatile-rich" : "rock-dominated",
        thermalRegime = p.ThermalRegime.ToString().ToLowerInvariant(),
        rotation,
        satellites = new
        {
            hill = sat.HillRadiusM / p.RadiusM,
            roche = sat.RocheLimitM / p.RadiusM,
            outer = sat.OuterLimitM / p.RadiusM,
            residual = sat.ResidualMoonBudgetKg / EarthMass,
            stats = new { preserved = sat.Placement.Preserved, moved = sat.Placement.Moved, rejected = sat.Placement.Rejected, rejectedMass = sat.Placement.RejectedMassKg / EarthMass },
            ring = sat.Ring is null ? null : new
            {
                inner = sat.Ring.InnerRadiusM / p.RadiusM,
                outer = sat.Ring.OuterRadiusM / p.RadiusM,
                ice = sat.Ring.IceFraction,
                opacity = sat.Ring.Opacity,
                seed = sat.Ring.LegacySeed,
                mass = sat.Ring.MassKg / EarthMass
            },
            moons = sat.Moons.Select(m => new
            {
                i = m.Ordinal,
                seed = m.LegacySeed,
                m = m.MassKg / EarthMass,
                radius = m.RadiusM / 6371000,
                g = m.GasFraction,
                ice = m.IceFraction,
                composition = m.Composition == PlanetComposition.VolatileRich ? "volatile-rich" : "rock-dominated",
                a = m.HostOrbitM / AuMetres,
                formationAU = m.FormationOrbitM / AuMetres,
                temp = m.TemperatureK,
                orbitR = m.OrbitM / p.RadiusM,
                orbitHours = m.OrbitPeriodSeconds / 3600,
                type = "lua",
                rotation = MapRotation(m.Rotation)
            })
        }
    };
}
static object MapRotation(BodyRotation r) => new
{
    hours = r.PeriodSeconds / 3600,
    orb = r.StellarOrbitPeriodSeconds / 3600,
    tilt = r.AxialTiltRadians * 180 / Math.PI,
    q = r.RotationParameter,
    flattening = r.Flattening,
    locked = r.Locked,
    lockGyr = r.LockTimeSeconds / GyrSeconds,
    phase = r.PhaseRadians,
    omega = r.AngularVelocityRadiansPerSecond,
    angularMomentum = r.AngularMomentumKgM2PerSecond
};
static object MapBody(MinorBody b) => new
{
    id = $"{b.Identity.SystemSeed:R}:{RegionName(b.Identity.Region)}:{b.Identity.Index}",
    parent = b.Parent,
    kind = b.Kind switch { MinorBodyKind.DwarfCandidate => "dwarf candidate", MinorBodyKind.Comet => "comet", _ => "asteroid" },
    massKg = b.MassKg,
    radiusM = b.RadiusM,
    ice = b.IceFraction,
    shape = new[] { b.Shape.X, b.Shape.Y, b.Shape.Z },
    rotationHours = b.RotationPeriodSeconds / 3600,
    o = new Dictionary<string, object?>
    {
        ["a"] = b.Orbit.SemimajorAxisM,
        ["e"] = b.Orbit.Eccentricity,
        ["mu"] = b.Orbit.GravitationalParameterM3PerS2,
        ["i"] = b.Orbit.InclinationRadians,
        ["Omega"] = b.Orbit.AscendingNodeRadians,
        ["omega"] = b.Orbit.ArgumentOfPeriapsisRadians,
        ["M0"] = b.Orbit.MeanAnomalyRadians
    }
};
static object MapStability(StabilityReport s) => new
{
    seed = s.Seed,
    planets = s.Planets,
    moons = s.Moons,
    minPlanet = s.MinPlanet,
    minMoon = s.MinMoon,
    issues = s.Issues.Select(x => new { code = x.Code, ids = x.Ids, value = x.Value, limit = x.Limit, severity = x.Severity == StabilitySeverity.Reject ? "reject" : "warning" }),
    resonances = s.Resonances.Select(x => new { ids = x.Ids, ratio = x.Ratio, target = x.Target }),
    pass = s.Pass
};
static string RegionName(MinorRegionKind kind) => kind.ToString().ToLowerInvariant();
static string LossName(PlanetLossReason reason) => reason switch { PlanetLossReason.Engulfed => "engulfed", PlanetLossReason.Supernova => "supernova", _ => "multiple evolution unresolved" };
static (List<object> Cases, int Failed) ParameterSweep(SecondarySystemGenerator generator)
{
    var output = new List<object>(); int failed = 0;
    foreach (double mass in new[] { .08, .5, 1d, 8, 60 }) foreach (double metal in new[] { -2d, 0, .5 })
        foreach (double disk in new[] { 0d, 3, 10 }) foreach (double life in new[] { .1, 3, 20 }) foreach (bool auto in new[] { false, true })
        {
            try
            {
                var s = generator.Generate(new(31, auto, mass * SolarMassKg, metal, disk, life * MyrSeconds)); var errors = SystemValidator.Check(s);
                if (errors.Count > 0) failed++; output.Add(new { mass, metal, disk, life, mode = auto ? "auto" : "manual", passed = errors.Count == 0, anomalies = errors });
            }
            catch (Exception ex) { failed++; output.Add(new { mass, metal, disk, life, mode = auto ? "auto" : "manual", passed = false, anomalies = new[] { ex.GetType().Name + ": " + ex.Message } }); }
        }
    return (output, failed);
}
sealed record Input(double Seed, bool Automatic = true, double Mass = 1, double Metal = 0, double Disk = 3, double Life = 3)
{ public StellarGenerationInput ToNative() => new(Seed, Automatic, Mass * SolarMassKg, Metal, Disk, Life * MyrSeconds); }
sealed record Catalogs(PlanetarySystemGenerator Planetary, SecondaryBodyCatalog Secondary)
{
    public static Catalogs Load() { Stream Open(string n) => File.OpenRead(Path.Combine("assets", "config", n)); using var stars = Open("stellar.v1.json"); using var disk = Open("disk.v1.json"); using var formation = Open("formation.v1.json"); using var planets = Open("planet.v1.json"); using var secondary = Open("secondary-bodies.v1.json"); return new(new(StellarCatalog.Load(stars), DiskCatalog.Load(disk), FormationCatalog.Load(formation), PlanetCatalog.Load(planets)), SecondaryBodyCatalog.Load(secondary)); }
}
sealed class BatchAggregate
{
    private readonly Process process = Process.GetCurrentProcess(); private long peakWorkingSetBytes;
    private readonly Dictionary<string, long> anomalies = new(), stabilityIssues = new(), planetCounts = new(), starStages = new(), spectralClasses = new(), multipleModes = new(); private int failures, systems, planetCount, moonCount, stabilityRejectSystems; private double massMin = double.PositiveInfinity, massMax = 0, tempMin = double.PositiveInfinity, tempMax = 0, planetMean; private object? seed31;
    public int FailedSystems => failures;
    public void Accept(SecondarySystem s) { systems++; peakWorkingSetBytes = Math.Max(peakWorkingSetBytes, process.WorkingSet64); var errors = SystemValidator.Check(s); if (errors.Count > 0) failures++; foreach (var e in errors) anomalies[e] = anomalies.GetValueOrDefault(e) + 1; var audit = OrbitalStability.Audit(s); if (!audit.Pass) stabilityRejectSystems++; foreach (var issue in audit.Issues) stabilityIssues[issue.Code] = stabilityIssues.GetValueOrDefault(issue.Code) + 1; var star = s.Intrinsic.Stellar.CurrentHost; massMin = Math.Min(massMin, star.MassKg / SolarMassKg); massMax = Math.Max(massMax, star.MassKg / SolarMassKg); tempMin = Math.Min(tempMin, star.TemperatureK); tempMax = Math.Max(tempMax, star.TemperatureK); string stage = s.Intrinsic.Stellar.Primary.Stage ?? "manual"; starStages[stage] = starStages.GetValueOrDefault(stage) + 1; string spectral = $"{star.Classification.SpectralClass}{star.Classification.Subtype}"; spectralClasses[spectral] = spectralClasses.GetValueOrDefault(spectral) + 1; if (s.Intrinsic.Stellar.Multiple is { } multiple) multipleModes[multiple.Mode] = multipleModes.GetValueOrDefault(multiple.Mode) + 1; planetCount += s.Intrinsic.Planets.Length; planetMean += (s.Intrinsic.Planets.Length - planetMean) / systems; planetCounts[s.Intrinsic.Planets.Length.ToString(CultureInfo.InvariantCulture)] = planetCounts.GetValueOrDefault(s.Intrinsic.Planets.Length.ToString(CultureInfo.InvariantCulture)) + 1; moonCount += s.Planets.Sum(x => x.Satellites.Moons.Length); if (s.Intrinsic.Stellar.Formation.Seed == 31) seed31 = new { seed = 31, stage = s.Intrinsic.Stellar.Primary.Stage, massSolar = star.MassKg / SolarMassKg, temperatureK = star.TemperatureK, spectralClass = star.Classification.SpectralClass, subtype = star.Classification.Subtype, radiusSolar = star.RadiusM / SolarRadiusM }; }
    public object Finish(string mode, int count, double seconds, long allocated) => new { mode, count, systems, failedSystems = failures, anomalies, stabilityRejectSystems, stabilityIssues, planets = planetCount, moons = moonCount, planetCountDistribution = planetCounts, starStageCounts = starStages, spectralClassCounts = spectralClasses, multipleModeCounts = multipleModes, starMassSolar = new { min = massMin, max = massMax }, starTemperatureK = new { min = tempMin, max = tempMax }, meanPlanetsPerSystem = planetMean, seed31, elapsedSeconds = seconds, systemsPerSecond = count / Math.Max(seconds, 1e-9), allocatedBytes = allocated, observedPeakWorkingSetBytes = peakWorkingSetBytes };
}
static class SystemValidator
{
    public static List<string> Check(SecondarySystem s)
    {
        var errors = new List<string>();
        void Finite(double x, string label) { if (!double.IsFinite(x)) errors.Add(label + " nonfinite"); }
        var p = s.Intrinsic;
        var stellar = p.Stellar;
        foreach (var state in stellar.Multiple?.Stars ?? [stellar.Primary]) { var x = state.Properties; Finite(x.MassKg, "star mass"); Finite(x.RadiusM, "star radius"); Finite(x.LuminosityW, "star luminosity"); Finite(x.TemperatureK, "star temperature"); Finite(x.Rgb.Red, "star RGB"); Finite(x.Rgb.Green, "star RGB"); Finite(x.Rgb.Blue, "star RGB"); }
        Finite(p.Formation.Disk.SolidKg, "disk solids"); Finite(p.Formation.Disk.GasKg, "disk gas"); Finite(p.Formation.Disk.SnowLineM, "snow line");
        foreach (var planet in p.BirthPlanets) { Finite(planet.MassKg, "birth planet mass"); Finite(planet.OrbitM, "birth orbit"); if (planet.Id.Value == 0) errors.Add("empty planet ID"); }
        foreach (var planet in p.Planets) { Finite(planet.MassKg, "planet mass"); Finite(planet.RadiusM, "planet radius"); Finite(planet.TemperatureK, "planet temperature"); Finite(planet.GasFraction, "planet gas fraction"); Finite(planet.IceFraction, "planet ice fraction"); if (!(planet.MassKg > 0 && planet.RadiusM > 0 && planet.OrbitM > 0 && planet.GasFraction is >= 0 and <= 1 && planet.IceFraction is >= 0 and <= 1)) errors.Add("invalid planet range"); }
        var ids = new HashSet<Universe.Core.StableId>();
        foreach (var planet in p.BirthPlanets) if (!ids.Add(planet.Id)) errors.Add("duplicate planet stable ID");
        foreach (var sec in s.Planets) { var x = sec.Satellites; if (x.Moons.Select(m => m.Id).Distinct().Count() != x.Moons.Length) errors.Add("duplicate moon ID"); foreach (var m in x.Moons) { if (!ids.Add(m.Id)) errors.Add("duplicate stable ID"); Finite(m.MassKg, "moon mass"); Finite(m.RadiusM, "moon radius"); Finite(m.OrbitM, "moon orbit"); Finite(m.Rotation.PeriodSeconds, "moon rotation"); if (m.OrbitM < x.RocheLimitM || m.OrbitM > x.OuterLimitM) errors.Add("moon outside native placement bounds"); } if (x.Ring is { } ring) { if (!ids.Add(ring.Id)) errors.Add("duplicate stable ID"); Finite(ring.MassKg, "ring mass"); if (!(ring.InnerRadiusM > sec.Planet.RadiusM && ring.OuterRadiusM > ring.InnerRadiusM)) errors.Add("invalid ring geometry"); } }
        if (p.Planets.Select(x => x.Id).Distinct().Count() != p.Planets.Length) errors.Add("duplicate planet ID");
        foreach (var region in s.MinorBodies.Regions) { double tol = 1e-12 * Math.Max(1, region.BudgetKg); if (Math.Abs(region.AllocatedKg + region.ResidualKg - region.BudgetKg) > tol) errors.Add("minor region mass budget"); var indexes = new HashSet<long>(); if (region.Count > 0) { indexes.Add(0); indexes.Add(region.Count - 1); } if (region.HasDwarf) indexes.Add(region.Count); foreach (long index in indexes) { var body = s.MinorBodies.Materialize(region.Kind, index); Finite(body.Orbit.SemimajorAxisM, "minor orbit"); if (body.Identity.Index != index) errors.Add("minor index mismatch"); if (!ids.Add(body.Id)) errors.Add("duplicate stable ID"); } }
        BudgetCheck(p.Formation.SolidBudget, p.Formation.Disk.RawSolidKg, errors);
        BudgetCheck(p.Formation.GasBudget, p.Formation.Disk.RawGasKg, errors);
        if (!OrbitalStability.Audit(s).Pass) errors.Add("source orbital stability reject");
        return errors;
    }
    private static void BudgetCheck(FormationMassBudget b, double raw, List<string> errors) { double tol = 1e-10 * Math.Max(1, b.InitialPoolKg); if (Math.Abs(raw - b.UnallocatedKg - b.InitialPoolKg) > tol) errors.Add("formation raw budget"); if (Math.Abs(b.InitialPoolKg - b.RemainingPoolKg - b.AccretedKg - b.PoolDecayKg) > tol) errors.Add("formation mass accounting"); }
}
