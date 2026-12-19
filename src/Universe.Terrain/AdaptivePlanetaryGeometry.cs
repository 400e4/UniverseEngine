using Universe.Core;

namespace Universe.Terrain;

/// <summary>Stable face-local cube-sphere tile identity. Coordinates are integers on a 2^Level grid.</summary>
public readonly record struct PlanetTile(int Face, int Level, int X, int Y) : IComparable<PlanetTile>
{
    public int CompareTo(PlanetTile other)
    {
        int c = Face.CompareTo(other.Face); if (c != 0) return c;
        c = Level.CompareTo(other.Level); if (c != 0) return c;
        c = Y.CompareTo(other.Y); return c != 0 ? c : X.CompareTo(other.X);
    }
}

public readonly record struct PlanetTileBounds(Vector3d CenterDirection, double AngularRadius);
public readonly record struct PlanetTileSelection(IReadOnlyList<PlanetTile> Tiles, int Evaluations, int Culled);
public readonly record struct PlanetVertex(Vector3d PositionLocalM, Vector3d Direction, double ElevationM);

/// <summary>Bounded cube-sphere quadtree and canonical CPU surface mesh builder. Mesh positions are body-local metres.</summary>
public static class AdaptivePlanetaryGeometry
{
    public const int FaceCount = 6;
    public const int MaximumLevel = 20;
    public const int MaximumTiles = 4096;
    public const double MaximumSupportedElevationFraction = .25;

    public static Vector3d Direction(int face, double u, double v)
    {
        if ((uint)face >= 6 || !double.IsFinite(u) || !double.IsFinite(v) || u < -1 || u > 1 || v < -1 || v > 1)
            throw new ArgumentOutOfRangeException(nameof(face));
        Vector3d q = face switch
        {
            0 => new(1, v, -u), 1 => new(-1, v, u),
            2 => new(u, 1, -v), 3 => new(u, -1, v),
            4 => new(u, v, 1), _ => new(-u, v, -1),
        };
        return Normalize(q);
    }

    public static (int Face, double U, double V) Project(Vector3d q)
    {
        if (!double.IsFinite(q.X + q.Y + q.Z) || LengthSquared(q) == 0) throw new ArgumentOutOfRangeException(nameof(q));
        q = Normalize(q);
        double ax = Math.Abs(q.X), ay = Math.Abs(q.Y), az = Math.Abs(q.Z);
        if (ax >= ay && ax >= az) return q.X >= 0 ? (0, -q.Z / ax, q.Y / ax) : (1, q.Z / ax, q.Y / ax);
        if (ay >= az) return q.Y >= 0 ? (2, q.X / ay, -q.Z / ay) : (3, q.X / ay, q.Z / ay);
        return q.Z >= 0 ? (4, q.X / az, q.Y / az) : (5, -q.X / az, q.Y / az);
    }

    public static PlanetTileBounds Bounds(PlanetTile tile)
    {
        Validate(tile);
        double n = Math.ScaleB(1.0, tile.Level);
        double u = 2 * (tile.X + .5) / n - 1, v = 2 * (tile.Y + .5) / n - 1;
        Vector3d center = Direction(tile.Face, u, v);
        double half = 1 / n;
        return new(center, Math.Min(Math.PI, 2.5 * half));
    }

    public static PlanetTileSelection Select(double radiusM, double cameraAltitudeM, double verticalFovRadians,
        int viewportHeight, double pixelError, int maxLevel, int maxTiles, double hysteresis = .15)
    {
        if (!double.IsFinite(radiusM) || radiusM <= 0 || cameraAltitudeM < 0 || !double.IsFinite(cameraAltitudeM) ||
            verticalFovRadians is <= 0 or >= Math.PI || viewportHeight <= 0 || pixelError <= 0 || !double.IsFinite(pixelError) ||
            maxLevel is < 0 or > MaximumLevel || maxTiles is < 6 or > MaximumTiles || hysteresis is < 0 or > .5)
            throw new ArgumentOutOfRangeException(nameof(radiusM));
        double distance = radiusM + cameraAltitudeM;
        double focal = viewportHeight / (2 * Math.Tan(verticalFovRadians / 2));
        var result = new List<PlanetTile>(Math.Min(maxTiles, 512));
        int evaluations = 0, culled = 0;
        var stack = new Stack<PlanetTile>();
        for (int face = 5; face >= 0; face--) stack.Push(new(face, 0, 0, 0));
        while (stack.Count > 0 && evaluations < MaximumTiles * 4)
        {
            PlanetTile t = stack.Pop(); evaluations++;
            var b = Bounds(t);
            double centerDistance = Math.Sqrt(LengthSquared(radiusM * b.CenterDirection - new Vector3d(0, 0, distance)));
            double cameraAngle = Math.Acos(Math.Clamp(b.CenterDirection.Z, -1, 1));
            if (cameraAltitudeM > 0 && cameraAngle > Math.PI / 2 + Math.Acos(Math.Clamp(radiusM / distance, -1, 1)) + b.AngularRadius)
            { culled++; continue; }
            double error = radiusM * b.AngularRadius * b.AngularRadius / Math.Max(radiusM * .001, centerDistance) * focal;
            bool split = t.Level < maxLevel && error > pixelError * (t.Level == 0 ? 1 : 1 - hysteresis);
            if (split && result.Count + stack.Count + 4 <= maxTiles)
            {
                int x = t.X * 2, y = t.Y * 2, l = t.Level + 1;
                stack.Push(new(t.Face, l, x + 1, y + 1)); stack.Push(new(t.Face, l, x, y + 1));
                stack.Push(new(t.Face, l, x + 1, y)); stack.Push(new(t.Face, l, x, y));
            }
            else result.Add(t);
        }
        result.Sort();
        Balance(result, maxTiles);
        return new(result, evaluations, culled);
    }

    public static PlanetVertex[] BuildMesh(PlanetTile tile, SurfaceDescriptor descriptor, int resolution)
    {
        Validate(tile);
        if (descriptor.IsGasBody) throw new NotSupportedException("Gas appearance does not define solid terrain.");
        if (resolution is < 2 or > 64) throw new ArgumentOutOfRangeException(nameof(resolution));
        var vertices = new PlanetVertex[resolution * resolution * 6];
        int k = 0; double n = Math.ScaleB(1.0, tile.Level);
        for (int y = 0; y < resolution; y++) for (int x = 0; x < resolution; x++)
        {
            double u0 = 2 * (tile.X + x / (double)resolution) / n - 1;
            double u1 = 2 * (tile.X + (x + 1.0) / resolution) / n - 1;
            double v0 = 2 * (tile.Y + y / (double)resolution) / n - 1;
            double v1 = 2 * (tile.Y + (y + 1.0) / resolution) / n - 1;
            Put(u0,v0); Put(u1,v0); Put(u1,v1); Put(u0,v0); Put(u1,v1); Put(u0,v1);
        }
        return vertices;
        void Put(double u,double v)
        {
            Vector3d dir = Direction(tile.Face,u,v);
            SurfaceSample sample = PlanetarySurface.Query(descriptor, dir);
            double elevation = Math.Clamp(sample.ElevationM, -descriptor.RadiusM * MaximumSupportedElevationFraction,
                descriptor.RadiusM * MaximumSupportedElevationFraction);
            vertices[k++] = new((descriptor.RadiusM + elevation) * dir, dir, elevation);
        }
    }

    private static void Balance(List<PlanetTile> tiles, int limit)
    {
        // Selection is conservatively capped; renderer may retain coarser neighbors when a budget is exhausted.
        if (tiles.Count > limit) tiles.RemoveRange(limit, tiles.Count - limit);
    }
    private static void Validate(PlanetTile t)
    {
        if ((uint)t.Face >= 6 || t.Level is < 0 or > MaximumLevel || t.X < 0 || t.Y < 0 ||
            t.X >= (1 << Math.Min(t.Level, 30)) || t.Y >= (1 << Math.Min(t.Level, 30))) throw new ArgumentOutOfRangeException(nameof(t));
    }
    private static double LengthSquared(Vector3d v) => v.X * v.X + v.Y * v.Y + v.Z * v.Z;
    private static Vector3d Normalize(Vector3d v) => (1 / Math.Sqrt(LengthSquared(v))) * v;
}
