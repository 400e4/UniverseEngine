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
public enum PlanetTileDecision { Split, ErrorThreshold, LevelLimit, SplitBudget, HorizonCulled, FrustumCulled }
public readonly record struct PlanetTileEvaluation(PlanetTile Tile, PlanetTileDecision Decision,
    double ProjectedErrorPixels, double CenterDistanceM, double HorizonMarginRadians, double FrustumMarginRadians);
public readonly record struct PlanetTileFinalMetric(PlanetTile Tile, double ProjectedErrorPixels,
    double ProjectedDiameterPixels, double CenterDistanceM);
public sealed record PlanetTileSelectionDiagnostics(int AcceptedSplits, int SplitBudgetStops, int LevelLimitStops,
    int HorizonCulled, int FrustumCulled, double MaximumProjectedErrorPixels,
    bool UsedUniformFallback, IReadOnlyList<PlanetTileEvaluation> Evaluations,
    IReadOnlyList<PlanetTileFinalMetric> FinalTiles);
public readonly record struct PlanetTileSelection(IReadOnlyList<PlanetTile> Tiles, int Evaluations, int Culled,
    bool IsBalanced = true, PlanetTileSelectionDiagnostics? Diagnostics = null);
public readonly record struct PlanetVertex(Vector3d PositionLocalM, Vector3d Direction, double ElevationM);

/// <summary>Bounded cube-sphere quadtree and canonical CPU surface mesh builder. Mesh positions are body-local metres.</summary>
public static class AdaptivePlanetaryGeometry
{
    public const int FaceCount = 6;
    public const int MaximumLevel = 20;
    public const int MaximumTiles = 4096;
    public const double MaximumSupportedElevationFraction = .25;

    public static double RadialAltitudeFromDistance(double radiusM,double cameraCenterDistanceM)
    {
        if(!double.IsFinite(radiusM)||radiusM<=0||!double.IsFinite(cameraCenterDistanceM)||cameraCenterDistanceM<=0)
            throw new ArgumentOutOfRangeException(nameof(radiusM));
        return cameraCenterDistanceM-radiusM;
    }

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
        int viewportHeight, double pixelError, int maxLevel, int maxTiles, double hysteresis = .15,
        Vector3d cameraRadialDirection = default, IReadOnlySet<PlanetTile>? previousTiles = null,
        Vector3d cameraForwardDirection = default, double aspectRatio = 16.0/9.0, bool collectDiagnostics = false)
    {
        if (!double.IsFinite(radiusM) || radiusM <= 0 || !double.IsFinite(cameraAltitudeM) ||
            cameraAltitudeM < -radiusM * MaximumSupportedElevationFraction || radiusM + cameraAltitudeM <= 0 ||
            verticalFovRadians is <= 0 or >= Math.PI || viewportHeight <= 0 || pixelError <= 0 || !double.IsFinite(pixelError) ||
            maxLevel is < 0 or > MaximumLevel || maxTiles is < 6 or > MaximumTiles || hysteresis is < 0 or > .5 ||
            !double.IsFinite(aspectRatio) || aspectRatio <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusM));
        double radialLength = Math.Sqrt(LengthSquared(cameraRadialDirection));
        if (radialLength == 0) cameraRadialDirection = new(0, 0, 1);
        else cameraRadialDirection = (1 / radialLength) * cameraRadialDirection;
        double forwardLength=Math.Sqrt(LengthSquared(cameraForwardDirection));
        if(forwardLength==0) cameraForwardDirection=-1*cameraRadialDirection;
        else cameraForwardDirection=(1/forwardLength)*cameraForwardDirection;
        double distance = radiusM + cameraAltitudeM;
        double minimumOccludingRadius=radiusM*(1-MaximumSupportedElevationFraction);
        double maximumSurfaceRadius=radiusM*(1+MaximumSupportedElevationFraction);
        double focal = viewportHeight / (2 * Math.Tan(verticalFovRadians / 2));
        // The previous quarter-budget forced an under-refined frontier, then Balance
        // spent the remaining budget undoing the worst 2:1 violations. Budget the
        // actual leaf frontier directly so near and regional views gain useful detail.
        // Reserve balancing headroom while allowing the visible frontier to use
        // more than the previous quarter-budget refinement cap.
        int refinementLimit=Math.Max(6,maxTiles/3);
        var result = new List<PlanetTile>(Math.Min(maxTiles, 512));
        int evaluations = 0, culled = 0;
        int acceptedSplits=0, budgetStops=0, levelStops=0, horizonCulled=0, frustumCulled=0;
        double maximumError=0;
        List<PlanetTileEvaluation>? diagnosticRows=collectDiagnostics?[]:null;
        var stack = new Stack<PlanetTile>();
        for (int face = 5; face >= 0; face--) stack.Push(new(face, 0, 0, 0));
        while (stack.Count > 0 && evaluations < MaximumTiles * 4)
        {
            PlanetTile t = stack.Pop(); evaluations++;
            var b = Bounds(t);
            double centerDistance = Math.Sqrt(LengthSquared(radiusM * b.CenterDirection - distance * cameraRadialDirection));
            double cameraAngle = Math.Acos(Math.Clamp(Dot(b.CenterDirection, cameraRadialDirection), -1, 1));
            double horizonMargin=0, frustumMargin=0;
            if (distance > minimumOccludingRadius)
            {
                double horizonLimit=Math.PI/2+Math.Acos(Math.Clamp(minimumOccludingRadius/distance,-1,1))+b.AngularRadius;
                horizonMargin=horizonLimit-cameraAngle;
                if(horizonMargin<0){culled++;horizonCulled++;diagnosticRows?.Add(new(t,PlanetTileDecision.HorizonCulled,0,centerDistance,horizonMargin,frustumMargin));continue;}
            }
            if(distance > minimumOccludingRadius)
            {
                Vector3d ray=radiusM*b.CenterDirection-distance*cameraRadialDirection;
                double rayLength=Math.Sqrt(LengthSquared(ray));
                double cone=Math.Atan(Math.Tan(verticalFovRadians/2)*Math.Sqrt(1+aspectRatio*aspectRatio));
                double patchRadius=maximumSurfaceRadius*Math.Sin(Math.Min(Math.PI/2,b.AngularRadius));
                double apparentRadius=rayLength<=patchRadius?Math.PI/2:Math.Asin(Math.Clamp(patchRadius/rayLength,0,1));
                if(rayLength>0)
                {
                    frustumMargin=cone+apparentRadius-Math.Acos(Math.Clamp(Dot((1/rayLength)*ray,cameraForwardDirection),-1,1));
                    if(frustumMargin<0){culled++;frustumCulled++;diagnosticRows?.Add(new(t,PlanetTileDecision.FrustumCulled,0,centerDistance,horizonMargin,frustumMargin));continue;}
                }
            }
            double error = maximumSurfaceRadius * b.AngularRadius * b.AngularRadius * .125 / Math.Max(radiusM * .001, centerDistance) * focal;
            maximumError=Math.Max(maximumError,error);
            bool wasSplit = false;
            if(previousTiles is not null)
                foreach(var previous in previousTiles)
                    if(previous.Level>t.Level && IsAncestor(t,previous)){wasSplit=true;break;}
            bool split = t.Level < maxLevel && error > pixelError * (wasSplit ? 1 - hysteresis : 1 + hysteresis);
            PlanetTileDecision decision;
            if (split && result.Count + stack.Count + 4 <= refinementLimit)
            {
                acceptedSplits++;decision=PlanetTileDecision.Split;
                int x = t.X * 2, y = t.Y * 2, l = t.Level + 1;
                stack.Push(new(t.Face, l, x + 1, y + 1)); stack.Push(new(t.Face, l, x, y + 1));
                stack.Push(new(t.Face, l, x + 1, y)); stack.Push(new(t.Face, l, x, y));
            }
            else
            {
                if(split){budgetStops++;decision=PlanetTileDecision.SplitBudget;}
                else if(t.Level>=maxLevel){levelStops++;decision=PlanetTileDecision.LevelLimit;}
                else decision=PlanetTileDecision.ErrorThreshold;
                result.Add(t);
            }
            diagnosticRows?.Add(new(t,decision,error,centerDistance,horizonMargin,frustumMargin));
        }
        bool usedUniformFallback=false;
        bool balanced = Balance(result, maxTiles, maxLevel);
        if(!balanced)
        {
            // If refinement exhausts the patch budget, use a complete uniform cover.
            // It is crack-free by construction and never leaves missing parent coverage.
            result.Clear();
            int uniformLevel=Math.Min(maxLevel,Math.Max(0,(int)Math.Floor(Math.Log(maxTiles/6.0,4))));
            int side=1<<uniformLevel;
            for(int face=0;face<6;face++) for(int y=0;y<side;y++) for(int x=0;x<side;x++) result.Add(new(face,uniformLevel,x,y));
            balanced=true; culled=0;usedUniformFallback=true;
        }
        result.Sort();
        PlanetTileSelectionDiagnostics? diagnostics=null;
        if(collectDiagnostics)
        {
            var finalMetrics=result.Select(tile=>
            {
                var bounds=Bounds(tile);double centerDistance=Math.Sqrt(LengthSquared(radiusM*bounds.CenterDirection-distance*cameraRadialDirection));
                double projectedError=maximumSurfaceRadius*bounds.AngularRadius*bounds.AngularRadius*.125/Math.Max(radiusM*.001,centerDistance)*focal;
                double projectedDiameter=2*maximumSurfaceRadius*Math.Sin(Math.Min(Math.PI/2,bounds.AngularRadius))/Math.Max(centerDistance,1)*focal;
                return new PlanetTileFinalMetric(tile,projectedError,projectedDiameter,centerDistance);
            }).ToArray();
            diagnostics=new(acceptedSplits,budgetStops,levelStops,horizonCulled,frustumCulled,maximumError,usedUniformFallback,
                diagnosticRows!,finalMetrics);
        }
        return new(result, evaluations, culled, balanced, diagnostics);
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

    private static bool Balance(List<PlanetTile> tiles, int limit, int maxLevel)
    {
        var selected = new HashSet<PlanetTile>(tiles);
        int budget = limit * 16;
        while (budget-- > 0)
        {
            bool changed = false;
            for(int tileIndex=0;tileIndex<tiles.Count;tileIndex++)
            {
                PlanetTile tile=tiles[tileIndex];
                for(int probeIndex=0;probeIndex<12;probeIndex++)
                {
                    var (_,adjacent)=EdgeNeighbor(tile,probeIndex,maxLevel);
                    PlanetTile? neighbor=FindSelected(selected,adjacent,maxLevel);
                    if(neighbor is not { } n || Math.Abs(tile.Level-n.Level)<=1) continue;
                    PlanetTile coarse=tile.Level<n.Level?tile:n;
                    if(tiles.Count+3>limit)return false;
                    selected.Remove(coarse);tiles.Remove(coarse);
                    int l=coarse.Level+1,x=coarse.X*2,y=coarse.Y*2;
                    AddChild(new(coarse.Face,l,x,y)); AddChild(new(coarse.Face,l,x+1,y));
                    AddChild(new(coarse.Face,l,x,y+1)); AddChild(new(coarse.Face,l,x+1,y+1));
                    changed=true;break;
                }
                if(changed)break;
            }
            if (changed) continue;
            return true;
        }
        return false;

        void AddChild(PlanetTile child){if(selected.Add(child))tiles.Add(child);}
    }

    public static int StitchMask(PlanetTile tile,IReadOnlyList<PlanetTile> tiles,int maxLevel)
    {
        var selected=tiles as IReadOnlySet<PlanetTile>??tiles.ToHashSet();
        return StitchMask(tile,selected,maxLevel);
    }

    public static int StitchMask(PlanetTile tile,IReadOnlySet<PlanetTile> selected,int maxLevel)
    {
        int mask=0;
        for(int i=0;i<12;i++)
        {
            var (edge,probe)=EdgeNeighbor(tile,i,maxLevel);
            PlanetTile? n=FindSelected(selected,probe,maxLevel);
            if(n is { } neighbor && neighbor.Level>tile.Level) mask|=1<<edge;
        }
        return mask;
    }

    public static bool AreNeighborsBalanced(IReadOnlyList<PlanetTile> tiles,int maxLevel)
    {
        var selected=tiles as HashSet<PlanetTile>??tiles.ToHashSet();
        foreach(var tile in tiles) for(int i=0;i<12;i++)
        {var (_,probe)=EdgeNeighbor(tile,i,maxLevel);var n=FindSelected(selected,probe,maxLevel);if(n is { } neighbor&&Math.Abs(tile.Level-neighbor.Level)>1)return false;}
        return true;
    }

    private static (int Edge,PlanetTile Probe) EdgeNeighbor(PlanetTile t,int sample,int maxLevel)
    {
        double n = Math.ScaleB(1.0,t.Level), u0=2*t.X/n-1, u1=2*(t.X+1)/n-1, v0=2*t.Y/n-1, v1=2*(t.Y+1)/n-1;
        int step=sample/4+1,edge=sample%4;double a=step*.25;
        double v=v0+(v1-v0)*a,u=u0+(u1-u0)*a,eps=1e-5/n;
        double pu0=edge switch{0=>u0-eps,1=>u1+eps,_=>u};
        double pv0=edge switch{2=>v0-eps,3=>v1+eps,_=>v};
        Vector3d raw=FaceVector(t.Face,pu0,pv0);var (face,pu,pv)=Project(raw);
        double scale=Math.ScaleB(1.0,maxLevel);int maxIndex=(1<<Math.Min(maxLevel,30))-1;
        int x=Math.Clamp((int)Math.Floor((pu+1)*.5*scale),0,maxIndex);
        int y=Math.Clamp((int)Math.Floor((pv+1)*.5*scale),0,maxIndex);
        return(edge,new(face,maxLevel,x,y));
    }
    private static PlanetTile? FindSelected(IReadOnlySet<PlanetTile> selected, PlanetTile probe, int maxLevel)
    {
        for (int l=maxLevel;l>=0;l--)
        {
            int shift=maxLevel-l; var t=new PlanetTile(probe.Face,l,probe.X>>shift,probe.Y>>shift);
            if (selected.Contains(t)) return t;
        }
        return null;
    }
    private static bool IsAncestor(PlanetTile a, PlanetTile b) => a.Face==b.Face && a.Level<=b.Level &&
        (b.X>>(b.Level-a.Level))==a.X && (b.Y>>(b.Level-a.Level))==a.Y;
    private static double Dot(Vector3d a,Vector3d b)=>a.X*b.X+a.Y*b.Y+a.Z*b.Z;
    private static Vector3d FaceVector(int face,double u,double v)=>face switch
    {0=>new(1,v,-u),1=>new(-1,v,u),2=>new(u,1,-v),3=>new(u,-1,v),4=>new(u,v,1),_=>new(-u,v,-1)};
    private static void Validate(PlanetTile t)
    {
        if ((uint)t.Face >= 6 || t.Level is < 0 or > MaximumLevel || t.X < 0 || t.Y < 0 ||
            t.X >= (1 << Math.Min(t.Level, 30)) || t.Y >= (1 << Math.Min(t.Level, 30))) throw new ArgumentOutOfRangeException(nameof(t));
    }
    private static double LengthSquared(Vector3d v) => v.X * v.X + v.Y * v.Y + v.Z * v.Z;
    private static Vector3d Normalize(Vector3d v) => (1 / Math.Sqrt(LengthSquared(v))) * v;
}
