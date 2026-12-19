using System.Collections.Immutable;
using Universe.Core;

namespace Universe.Simulation;

public readonly record struct KeplerianState(Vector3d PositionMetres, Vector3d VelocityMetresPerSecond,
    double PeriodSeconds, double KeplerResidualRadians);

public static class KeplerianOrbit
{
    private const double Tau = 2 * Math.PI;

    /// <summary>Evaluates a bound elliptic orbit at absolute SI simulation time without integrating prior frames.</summary>
    public static KeplerianState Evaluate(KeplerianElements elements, double timeSeconds)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (!double.IsFinite(timeSeconds)) throw new ArgumentOutOfRangeException(nameof(timeSeconds));
        Validate(elements);
        double n = Math.Sqrt(elements.GravitationalParameterM3PerS2
            / elements.SemiMajorAxisMetres / elements.SemiMajorAxisMetres / elements.SemiMajorAxisMetres);
        double period = Tau / n;
        double turns = n * (timeSeconds - elements.EpochSeconds);
        if (!double.IsFinite(turns) || !double.IsFinite(period))
            throw new ArgumentOutOfRangeException(nameof(timeSeconds), "Requested time exceeds the supported finite orbital range.");
        double mean = Math.IEEERemainder(elements.MeanAnomalyAtEpochRadians + turns, Tau);
        double eccentric = SolveEccentricAnomaly(mean, elements.Eccentricity);
        double cosine = Math.Cos(eccentric), sine = Math.Sin(eccentric);
        double beta = Math.Sqrt((1 - elements.Eccentricity) * (1 + elements.Eccentricity));
        double radius = elements.SemiMajorAxisMetres * (1 - elements.Eccentricity * cosine);
        double speedScale = n * elements.SemiMajorAxisMetres / (1 - elements.Eccentricity * cosine);
        double x = elements.SemiMajorAxisMetres * (cosine - elements.Eccentricity);
        double y = elements.SemiMajorAxisMetres * beta * sine;
        double vx = -speedScale * sine;
        double vy = speedScale * beta * cosine;
        var (p, q) = OrbitalBasis(elements);
        Vector3d position = x * p + y * q;
        Vector3d velocity = vx * p + vy * q;
        double residual = eccentric - elements.Eccentricity * sine - mean;
        if (!Finite(position) || !Finite(velocity) || !double.IsFinite(radius + residual))
            throw new ArithmeticException("Orbital evaluation exceeded finite double precision.");
        return new(position, velocity, period, residual);
    }

    internal static (Vector3d Periapsis, Vector3d Transverse) OrbitalBasis(KeplerianElements o)
    {
        (double so, double co) = Math.SinCos(o.AscendingNodeRadians);
        (double si, double ci) = Math.SinCos(o.InclinationRadians);
        (double sw, double cw) = Math.SinCos(o.ArgumentOfPeriapsisRadians);
        return (new(co * cw - so * sw * ci, so * cw + co * sw * ci, sw * si),
            new(-co * sw - so * cw * ci, -so * sw + co * cw * ci, cw * si));
    }

    private static double SolveEccentricAnomaly(double mean, double eccentricity)
    {
        double low = -Math.PI, high = Math.PI;
        double value = eccentricity < .8 ? mean : Math.CopySign(Math.PI, mean == 0 ? 1 : mean);
        for (int i = 0; i < 80; i++)
        {
            double residual = value - eccentricity * Math.Sin(value) - mean;
            if (Math.Abs(residual) <= 2e-15) return value;
            if (residual > 0) high = value; else low = value;
            double derivative = 1 - eccentricity * Math.Cos(value);
            double candidate = value - residual / derivative;
            value = candidate > low && candidate < high && double.IsFinite(candidate)
                ? candidate : low + (high - low) * .5;
        }
        return low + (high - low) * .5;
    }

    private static void Validate(KeplerianElements o)
    {
        if (!double.IsFinite(o.SemiMajorAxisMetres) || o.SemiMajorAxisMetres <= 0
            || !double.IsFinite(o.Eccentricity) || o.Eccentricity < 0 || o.Eccentricity >= 1
            || !double.IsFinite(o.GravitationalParameterM3PerS2) || o.GravitationalParameterM3PerS2 <= 0
            || !double.IsFinite(o.InclinationRadians) || !double.IsFinite(o.AscendingNodeRadians)
            || !double.IsFinite(o.ArgumentOfPeriapsisRadians) || !double.IsFinite(o.MeanAnomalyAtEpochRadians)
            || !double.IsFinite(o.EpochSeconds))
            throw new ArgumentOutOfRangeException(nameof(o), "Only finite, bound elliptic Keplerian elements are supported.");
    }

    private static bool Finite(Vector3d v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
}

public sealed record OrbitBodyState(StableId Id, StableId? ParentId, double TimeSeconds,
    Vector3d PositionInParentMetres, Vector3d VelocityInParentMetresPerSecond,
    Vector3d BarycentricPositionMetres, Vector3d BarycentricVelocityMetresPerSecond,
    StableId? BodyFixedFrameId);

public sealed class OrbitSnapshot(double timeSeconds, ImmutableDictionary<StableId, OrbitBodyState> bodies,
    KinematicFrameTree frames)
{
    public double TimeSeconds { get; } = timeSeconds;
    public ImmutableDictionary<StableId, OrbitBodyState> Bodies { get; } = bodies;
    public KinematicFrameTree Frames { get; } = frames;
}

/// <summary>Pure, deterministic evaluation of a body hierarchy at an arbitrary simulation time.</summary>
public static class OrbitEvaluator
{
    private const uint FixedFrameDomain = 0x46495844; // FIXD
    private const uint FixedFrameVersion = 1;

    public static OrbitSnapshot Evaluate(OrbitHierarchy hierarchy, double timeSeconds)
    {
        ArgumentNullException.ThrowIfNull(hierarchy);
        if (!double.IsFinite(timeSeconds)) throw new ArgumentOutOfRangeException(nameof(timeSeconds));
        var frameDefinitions = new List<KinematicFrameDefinition>(hierarchy.Bodies.Length * 2);
        var localStates = new Dictionary<StableId, (OrbitBodyDefinition Body, Vector3d Position, Vector3d Velocity, StableId? Fixed)>();
        var root = hierarchy.Bodies[0];
        frameDefinitions.Add(new(root.Id, null, default, default, Rotation3d.Identity, default));
        localStates.Add(root.Id, (root, default, default, null));
        var allFrameIds = new HashSet<StableId> { root.Id };
        foreach (var body in hierarchy.Bodies.Skip(1))
        {
            KeplerianState local = body.Orbit is null ? default : KeplerianOrbit.Evaluate(body.Orbit, timeSeconds);
            Vector3d relativePosition = body.PositionScale * local.PositionMetres;
            Vector3d relativeVelocity = body.PositionScale * local.VelocityMetresPerSecond;
            frameDefinitions.Add(new(body.Id, body.ParentId, relativePosition, relativeVelocity,
                Rotation3d.Identity, default));
            StableId? fixedId = null;
            if (body.Spin is { } spin)
            {
                fixedId = StableId.FromSeed(body.Id.Value, FixedFrameDomain, FixedFrameVersion, 0);
                if (!allFrameIds.Add(fixedId.Value)) throw new ArgumentException("Body-fixed frame ID collision.", nameof(hierarchy));
                double phase = Math.IEEERemainder(spin.PhaseAtEpochRadians
                    + spin.AngularVelocityRadiansPerSecond * (timeSeconds - spin.EpochSeconds), Math.Tau);
                if (!double.IsFinite(phase)) throw new ArgumentOutOfRangeException(nameof(timeSeconds));
                double axisLength = Math.Sqrt(spin.AxisInBodyInertial.X * spin.AxisInBodyInertial.X
                    + spin.AxisInBodyInertial.Y * spin.AxisInBodyInertial.Y
                    + spin.AxisInBodyInertial.Z * spin.AxisInBodyInertial.Z);
                Vector3d axis = (1 / axisLength) * spin.AxisInBodyInertial;
                var rotation = spin.BaseOrientation.Compose(Rotation3d.FromAxisAngle(axis, phase));
                var angularVelocity = spin.BaseOrientation.Apply(spin.AngularVelocityRadiansPerSecond * axis);
                frameDefinitions.Add(new(fixedId.Value, body.Id, default, default, rotation, angularVelocity));
            }
            if (!allFrameIds.Add(body.Id)) throw new ArgumentException("Frame ID collision.", nameof(hierarchy));
            localStates.Add(body.Id, (body, relativePosition, relativeVelocity, fixedId));
        }
        var frameTree = new KinematicFrameTree(frameDefinitions);
        var states = ImmutableDictionary.CreateBuilder<StableId, OrbitBodyState>();
        foreach (var entry in localStates.Values)
        {
            var body = entry.Body;
            var absolute = frameTree.Transform(body.Id, root.Id, default);
            states.Add(body.Id, new(body.Id, body.ParentId, timeSeconds, entry.Position, entry.Velocity,
                absolute.PositionMetres, absolute.VelocityMetresPerSecond, entry.Fixed));
        }
        return new(timeSeconds, states.ToImmutable(), frameTree);
    }
}
