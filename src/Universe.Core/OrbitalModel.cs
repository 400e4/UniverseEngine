using System.Collections.Immutable;

namespace Universe.Core;

/// <summary>Elliptical two-body elements at an explicit epoch, in metres, radians, seconds and m^3/s^2.</summary>
public sealed record KeplerianElements(double SemiMajorAxisMetres, double Eccentricity,
    double GravitationalParameterM3PerS2, double InclinationRadians, double AscendingNodeRadians,
    double ArgumentOfPeriapsisRadians, double MeanAnomalyAtEpochRadians, double EpochSeconds = 0);

/// <summary>Rotation about an axis in a body's local inertial basis.</summary>
public sealed record SpinModel(Rotation3d BaseOrientation, Vector3d AxisInBodyInertial,
    double AngularVelocityRadiansPerSecond, double PhaseAtEpochRadians, double EpochSeconds = 0);

/// <summary>One canonical body in a topologically ordered barycentric hierarchy.</summary>
public sealed record OrbitBodyDefinition(StableId Id, string Key, StableId? ParentId, double MassKg,
    KeplerianElements? Orbit = null, double PositionScale = 1, SpinModel? Spin = null);

/// <summary>Immutable input to arbitrary-time two-body evaluation.</summary>
public sealed class OrbitHierarchy
{
    public OrbitHierarchy(IEnumerable<OrbitBodyDefinition> bodies)
    {
        ArgumentNullException.ThrowIfNull(bodies);
        Bodies = bodies.ToImmutableArray();
        if (Bodies.IsDefaultOrEmpty) throw new ArgumentException("An orbit hierarchy needs a root body.", nameof(bodies));
        var ids = new HashSet<StableId>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var seen = new HashSet<StableId>();
        int roots = 0;
        foreach (var body in Bodies)
        {
            ArgumentNullException.ThrowIfNull(body);
            if (string.IsNullOrWhiteSpace(body.Key) || !keys.Add(body.Key))
                throw new ArgumentException("Body keys must be non-empty and unique.", nameof(bodies));
            if (!ids.Add(body.Id)) throw new ArgumentException("Body IDs must be unique.", nameof(bodies));
            if (!double.IsFinite(body.MassKg) || body.MassKg <= 0)
                throw new ArgumentOutOfRangeException(nameof(bodies), "Body masses must be finite and positive.");
            if (!double.IsFinite(body.PositionScale))
                throw new ArgumentOutOfRangeException(nameof(bodies), "Position scales must be finite.");
            if (body.ParentId is null)
            {
                roots++;
                if (body.Orbit is not null || body.Spin is not null)
                    throw new ArgumentException("The barycentric root cannot orbit or spin.", nameof(bodies));
            }
            else if (!seen.Contains(body.ParentId.Value))
                throw new ArgumentException("Bodies must be topologically ordered and reference an earlier parent.", nameof(bodies));
            if (body.Orbit is { } orbit) Validate(orbit, nameof(bodies));
            if (body.Spin is { } spin) Validate(spin, nameof(bodies));
            seen.Add(body.Id);
        }
        if (roots != 1) throw new ArgumentException("An orbit hierarchy must have exactly one barycentric root.", nameof(bodies));
    }

    public ImmutableArray<OrbitBodyDefinition> Bodies { get; }

    private static void Validate(KeplerianElements o, string paramName)
    {
        if (!double.IsFinite(o.SemiMajorAxisMetres) || o.SemiMajorAxisMetres <= 0
            || !double.IsFinite(o.Eccentricity) || o.Eccentricity < 0 || o.Eccentricity >= 1
            || !double.IsFinite(o.GravitationalParameterM3PerS2) || o.GravitationalParameterM3PerS2 <= 0
            || !double.IsFinite(o.InclinationRadians) || !double.IsFinite(o.AscendingNodeRadians)
            || !double.IsFinite(o.ArgumentOfPeriapsisRadians) || !double.IsFinite(o.MeanAnomalyAtEpochRadians)
            || !double.IsFinite(o.EpochSeconds))
            throw new ArgumentOutOfRangeException(paramName, "Only finite, bound elliptic Keplerian elements are supported.");
    }

    private static void Validate(SpinModel spin, string paramName)
    {
        double n = Math.Sqrt(spin.AxisInBodyInertial.X * spin.AxisInBodyInertial.X
            + spin.AxisInBodyInertial.Y * spin.AxisInBodyInertial.Y
            + spin.AxisInBodyInertial.Z * spin.AxisInBodyInertial.Z);
        if (!double.IsFinite(n) || n == 0 || !double.IsFinite(spin.AngularVelocityRadiansPerSecond)
            || !double.IsFinite(spin.PhaseAtEpochRadians) || !double.IsFinite(spin.EpochSeconds))
            throw new ArgumentOutOfRangeException(paramName, "Spin inputs must be finite and have a non-zero axis.");
    }
}

/// <summary>Position and velocity of a point in a frame, expressed in that frame.</summary>
public readonly record struct KinematicState(Vector3d PositionMetres, Vector3d VelocityMetresPerSecond);

/// <summary>Double-precision position conversion contract for camera-relative rendering.</summary>
public interface IFramePositionTransform
{
    Vector3d RelativePosition(StableId pointFrame, Vector3d pointMetres,
        StableId observerFrame, Vector3d observerMetres);
}

/// <summary>Time-dependent parent-relative frame pose, with angular velocity in parent axes.</summary>
public sealed record KinematicFrameDefinition(StableId Id, StableId? ParentId, Vector3d PositionInParentMetres,
    Vector3d VelocityInParentMetresPerSecond, Rotation3d OrientationToParent,
    Vector3d AngularVelocityInParentRadiansPerSecond);

/// <summary>Immutable frame tree evaluated at one simulation time.</summary>
public sealed class KinematicFrameTree : IFramePositionTransform
{
    private readonly ImmutableDictionary<StableId, AbsolutePose> _poses;
    private readonly ImmutableDictionary<StableId, StableId?> _parents;
    private readonly ImmutableDictionary<StableId, KinematicFrameDefinition> _definitions;

    public KinematicFrameTree(IEnumerable<KinematicFrameDefinition> frames)
    {
        ArgumentNullException.ThrowIfNull(frames);
        var frameArray = frames.ToImmutableArray();
        var poses = ImmutableDictionary.CreateBuilder<StableId, AbsolutePose>();
        var parents = ImmutableDictionary.CreateBuilder<StableId, StableId?>();
        int roots = 0;
        foreach (var frame in frameArray)
        {
            ArgumentNullException.ThrowIfNull(frame);
            if (poses.ContainsKey(frame.Id)) throw new ArgumentException("Frame IDs must be unique.", nameof(frames));
            if (!Finite(frame.PositionInParentMetres) || !Finite(frame.VelocityInParentMetresPerSecond)
                || !Finite(frame.AngularVelocityInParentRadiansPerSecond))
                throw new ArgumentException("Frame states must be finite.", nameof(frames));
            AbsolutePose pose;
            if (frame.ParentId is null)
            {
                roots++;
                if (frame.PositionInParentMetres != default || frame.VelocityInParentMetresPerSecond != default
                    || frame.AngularVelocityInParentRadiansPerSecond != default || !IsIdentity(frame.OrientationToParent))
                    throw new ArgumentException("The inertial root must have a zero origin and identity pose.", nameof(frames));
                pose = new(default, default, Rotation3d.Identity, default);
            }
            else
            {
                if (!poses.TryGetValue(frame.ParentId.Value, out var parent))
                    throw new ArgumentException("Frames must be topologically ordered and reference an earlier parent.", nameof(frames));
                Vector3d displacement = parent.Orientation.Apply(frame.PositionInParentMetres);
                pose = new(parent.Position + displacement,
                    parent.Velocity + parent.Orientation.Apply(frame.VelocityInParentMetresPerSecond)
                        + Vector3d.Cross(parent.AngularVelocity, displacement),
                    parent.Orientation.Compose(frame.OrientationToParent),
                    parent.AngularVelocity + parent.Orientation.Apply(frame.AngularVelocityInParentRadiansPerSecond));
            }
            if (!Finite(pose.Position) || !Finite(pose.Velocity) || !Finite(pose.AngularVelocity))
                throw new ArithmeticException("Composed frame state exceeded finite double precision.");
            poses.Add(frame.Id, pose);
            parents.Add(frame.Id, frame.ParentId);
        }
        if (roots != 1) throw new ArgumentException("A frame tree must have exactly one inertial root.", nameof(frames));
        _poses = poses.ToImmutable();
        _parents = parents.ToImmutable();
        _definitions = frameArray.ToImmutableDictionary(x => x.Id);
    }

    public ImmutableArray<StableId> FrameIds => _poses.Keys.ToImmutableArray();

    public KinematicState Transform(StableId from, StableId to, KinematicState state)
    {
        if (!Finite(state.PositionMetres) || !Finite(state.VelocityMetresPerSecond))
            throw new ArgumentOutOfRangeException(nameof(state), "Point state must be finite.");
        var source = Branch(from);
        var observer = Branch(to);
        if (source.Common != observer.Common) throw new ArgumentException("Frames must share a root.");
        Vector3d sourcePoint = source.Orientation.Apply(state.PositionMetres);
        Vector3d displacement = Difference(source.PositionTerms.Append(sourcePoint), observer.PositionTerms);
        Vector3d velocity = Difference(source.VelocityTerms
                .Append(source.Orientation.Apply(state.VelocityMetresPerSecond))
                .Append(Vector3d.Cross(source.AngularVelocity, sourcePoint)),
            observer.VelocityTerms.Append(Vector3d.Cross(observer.AngularVelocity, displacement)));
        return new(observer.Orientation.ApplyInverse(displacement), observer.Orientation.ApplyInverse(velocity));
    }

    public Vector3d RelativePosition(StableId pointFrame, Vector3d pointMetres,
        StableId observerFrame, Vector3d observerMetres) =>
        Transform(pointFrame, observerFrame, new(pointMetres, default)).PositionMetres;

    public Vector3d TransformDirection(StableId from, StableId to, Vector3d direction)
    {
        if (!Finite(direction)) throw new ArgumentOutOfRangeException(nameof(direction));
        return Pose(to).Orientation.ApplyInverse(Pose(from).Orientation.Apply(direction));
    }

    public Rotation3d Orientation(StableId frame) => Pose(frame).Orientation;

    public Vector3d AngularVelocity(StableId frame) => Pose(frame).AngularVelocity;

    private AbsolutePose Pose(StableId id) => _poses.TryGetValue(id, out var pose)
        ? pose : throw new ArgumentException("Unknown frame.", nameof(id));

    private BranchPose Branch(StableId id)
    {
        if (!_definitions.ContainsKey(id)) throw new ArgumentException("Unknown frame.", nameof(id));
        var path = new List<StableId>();
        for (StableId? cursor = id; cursor is not null; cursor = _parents[cursor.Value]) path.Add(cursor.Value);
        return new(path, _definitions);
    }

    private sealed class BranchPose
    {
        public BranchPose(List<StableId> path, ImmutableDictionary<StableId, KinematicFrameDefinition> frames)
        {
            var position = new List<Vector3d>();
            var velocity = new List<Vector3d>();
            var orientation = Rotation3d.Identity;
            Vector3d angularVelocity = default;
            for (int i = path.Count - 2; i >= 0; i--)
            {
                var frame = frames[path[i]];
                Vector3d displacement = orientation.Apply(frame.PositionInParentMetres);
                position.Add(displacement);
                velocity.Add(orientation.Apply(frame.VelocityInParentMetresPerSecond));
                velocity.Add(Vector3d.Cross(angularVelocity, displacement));
                angularVelocity += orientation.Apply(frame.AngularVelocityInParentRadiansPerSecond);
                orientation = orientation.Compose(frame.OrientationToParent);
            }
            Common = path[^1];
            PositionTerms = position;
            VelocityTerms = velocity;
            Orientation = orientation;
            AngularVelocity = angularVelocity;
        }

        public StableId Common { get; }
        public List<Vector3d> PositionTerms { get; }
        public List<Vector3d> VelocityTerms { get; }
        public Rotation3d Orientation { get; }
        public Vector3d AngularVelocity { get; }
    }

    private Vector3d Difference(IEnumerable<Vector3d> positive, IEnumerable<Vector3d> negative)
    {
        var p = positive.ToArray();
        var n = negative.ToArray();
        return new(Sum(p.Select(v => v.X).Concat(n.Select(v => -v.X))),
            Sum(p.Select(v => v.Y).Concat(n.Select(v => -v.Y))),
            Sum(p.Select(v => v.Z).Concat(n.Select(v => -v.Z))));
    }

    private static double Sum(IEnumerable<double> values)
    {
        var expansion = new List<double>();
        foreach (double input in values)
        {
            double x = input;
            var next = new List<double>();
            foreach (double y in expansion)
            {
                double sum = x + y;
                double b = sum - x;
                double error = (x - (sum - b)) + (y - b);
                if (error != 0) next.Add(error);
                x = sum;
            }
            if (x != 0) next.Add(x);
            expansion = next;
        }
        return expansion.Sum();
    }

    private static bool Finite(Vector3d v) => double.IsFinite(v.X) && double.IsFinite(v.Y) && double.IsFinite(v.Z);
    private static bool IsIdentity(Rotation3d rotation)
    {
        const double tolerance = 1e-14;
        return Distance(rotation.Apply(new(1, 0, 0)), new(1, 0, 0)) <= tolerance
            && Distance(rotation.Apply(new(0, 1, 0)), new(0, 1, 0)) <= tolerance
            && Distance(rotation.Apply(new(0, 0, 1)), new(0, 0, 1)) <= tolerance;
    }
    private static double Distance(Vector3d a, Vector3d b)
    {
        Vector3d d = a - b;
        return Math.Sqrt(d.X * d.X + d.Y * d.Y + d.Z * d.Z);
    }
    private sealed record AbsolutePose(Vector3d Position, Vector3d Velocity, Rotation3d Orientation, Vector3d AngularVelocity);
}
