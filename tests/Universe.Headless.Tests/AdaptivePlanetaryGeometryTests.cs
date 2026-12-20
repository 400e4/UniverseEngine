using Universe.Core;
using Universe.Terrain;

namespace Universe.Headless.Tests;

public sealed class AdaptivePlanetaryGeometryTests
{
    [Fact]
    public void CubeSphereFacesRoundTripAndAgreeAtEdges()
    {
        for (int face = 0; face < 6; face++)
        for (int i = 0; i <= 32; i++)
        {
            double t = -1 + i / 16.0;
            Vector3d q = AdaptivePlanetaryGeometry.Direction(face, 1, t);
            var p = AdaptivePlanetaryGeometry.Project(q);
            Vector3d roundTrip = AdaptivePlanetaryGeometry.Direction(p.Face, p.U, p.V);
            Assert.InRange(Math.Abs(q.X-roundTrip.X)+Math.Abs(q.Y-roundTrip.Y)+Math.Abs(q.Z-roundTrip.Z), 0, 1e-12);
        }
    }

    [Fact]
    public void SelectionIsStableBoundedAndUsesOnlyValidTiles()
    {
        var a = AdaptivePlanetaryGeometry.Select(6e6, 1000, Math.PI / 4, 1080, 2, 12, 256);
        var b = AdaptivePlanetaryGeometry.Select(6e6, 1000, Math.PI / 4, 1080, 2, 12, 256);
        Assert.Equal(a.Tiles, b.Tiles);
        Assert.InRange(a.Tiles.Count, 6, 256);
        Assert.True(a.Tiles.Count == a.Tiles.Distinct().Count(), string.Join(";", a.Tiles.GroupBy(t => t).Where(g => g.Count() > 1).Select(g => $"{g.Key} x{g.Count()}")));
        Assert.All(a.Tiles, t => Assert.True(t.Level is >= 0 and <= 12));
        Assert.True(a.IsBalanced);
        Assert.True(AdaptivePlanetaryGeometry.AreNeighborsBalanced(a.Tiles,12));
        Assert.True(a.Tiles.Select(t=>t.Level).Distinct().Count()>1,"Projected-error selection should retain adaptive levels under the patch budget.");
        Assert.Contains(a.Tiles,t=>AdaptivePlanetaryGeometry.StitchMask(t,a.Tiles,12)!=0);
    }

    [Fact]
    public void MeshUsesCanonicalCpuFieldAndBodyLocalDoublePrecision()
    {
        var descriptor = SurfaceDescriptor.Create(new StableId(0x1234), 42, false, 6e6, 288, .4, .2, .3, .5, .5, .2, .1, 65, 42, 6.5, .7, 100, .4, false);
        var tile = new PlanetTile(4, 3, 2, 5);
        PlanetVertex[] mesh = AdaptivePlanetaryGeometry.BuildMesh(tile, descriptor, 4);
        Assert.Equal(4 * 4 * 6, mesh.Length);
        foreach (var v in mesh)
        {
            Assert.True(double.IsFinite(v.PositionLocalM.X + v.PositionLocalM.Y + v.PositionLocalM.Z));
            var canonical = PlanetarySurface.Query(descriptor, v.Direction);
            Assert.Equal(canonical.ElevationM, v.ElevationM, 8);
            double length = Math.Sqrt(v.PositionLocalM.X*v.PositionLocalM.X + v.PositionLocalM.Y*v.PositionLocalM.Y + v.PositionLocalM.Z*v.PositionLocalM.Z);
            Assert.Equal(descriptor.RadiusM + v.ElevationM, length, 7);
        }
    }

    [Fact]
    public void SelectionTracksAltitudeAndRetainsPreviousRefinementAcrossHysteresisBand()
    {
        var orbital=AdaptivePlanetaryGeometry.Select(6e6,7*6e6,Math.PI/4,1080,2,12,64);
        var near=AdaptivePlanetaryGeometry.Select(6e6,.001*6e6,Math.PI/4,1080,2,12,64);
        Assert.True(near.Tiles.Max(t=>t.Level)>=orbital.Tiles.Max(t=>t.Level));

        var entered=AdaptivePlanetaryGeometry.Select(6e6,1000,Math.PI/4,1080,2,12,256);
        var held=AdaptivePlanetaryGeometry.Select(6e6,1000,Math.PI/4,1080,2,12,256,.15,
            previousTiles:entered.Tiles.ToHashSet());
        Assert.Equal(entered.Tiles,held.Tiles);
        Assert.True(AdaptivePlanetaryGeometry.AreNeighborsBalanced(near.Tiles,12));
    }

    [Fact]
    public void FixedAltitudeCameraOrientationChangesTileSelectionAndReportsRasterScale()
    {
        const double radius=6_000_000, altitude=20_000;
        var radial=new Vector3d(0,0,1);
        var lookingAtBody=AdaptivePlanetaryGeometry.Select(radius,altitude,Math.PI/4,1080,2,12,64,.15,
            radial,cameraForwardDirection:new(0,0,-1),aspectRatio:16.0/9.0,collectDiagnostics:true);
        var lookingAway=AdaptivePlanetaryGeometry.Select(radius,altitude,Math.PI/4,1080,2,12,64,.15,
            radial,cameraForwardDirection:new(0,0,1),aspectRatio:16.0/9.0,collectDiagnostics:true);
        Assert.NotNull(lookingAtBody.Diagnostics);
        Assert.NotNull(lookingAway.Diagnostics);
        Assert.True(lookingAtBody.Tiles.Count>0);
        Assert.Empty(lookingAway.Tiles);
        Assert.True(lookingAway.Diagnostics!.FrustumCulled>0);
        Assert.True(lookingAtBody.Diagnostics!.AcceptedSplits>0);
        Assert.InRange(lookingAtBody.Tiles.Count,1,64);
        Assert.True(AdaptivePlanetaryGeometry.AreNeighborsBalanced(lookingAtBody.Tiles,12));
        Assert.All(lookingAtBody.Diagnostics.FinalTiles,x=>Assert.True(double.IsFinite(x.ProjectedDiameterPixels)&&x.ProjectedDiameterPixels>0));
    }

    [Fact]
    public void NegativeTerrainClearanceUsesActualRadialPositionAndCameraOrientation()
    {
        const double radius=6_000_000, radialAltitude=-120_000;
        var radial=new Vector3d(0,0,1);
        var toward=AdaptivePlanetaryGeometry.Select(radius,radialAltitude,Math.PI/4,1080,2,12,64,.15,
            radial,cameraForwardDirection:new(0,0,-1),collectDiagnostics:true);
        var rotated=AdaptivePlanetaryGeometry.Select(radius,radialAltitude,Math.PI/4,1080,2,12,64,.15,
            radial,cameraForwardDirection:new(1,0,0),collectDiagnostics:true);
        var away=AdaptivePlanetaryGeometry.Select(radius,radialAltitude,Math.PI/4,1080,2,12,64,.15,
            radial,cameraForwardDirection:new(0,0,1),collectDiagnostics:true);
        Assert.InRange(toward.Tiles.Count,1,64);
        Assert.True(toward.Diagnostics!.FinalTiles.All(x=>x.CenterDistanceM>0));
        Assert.NotEqual(toward.Tiles,rotated.Tiles);
        Assert.True(away.Tiles.Count < toward.Tiles.Count);
        Assert.True(away.Diagnostics!.FrustumCulled>0);
        Assert.True(AdaptivePlanetaryGeometry.AreNeighborsBalanced(toward.Tiles,12));
    }

    [Fact]
    public void BenchmarkPreviewSelectionAltitudeUsesRadialCameraDistanceNotSurfaceClearance()
    {
        const double radius=6_000_000, sampledElevation=-1_250, canonicalClearance=200;
        double benchmarkCameraDistance=radius+canonicalClearance+sampledElevation;
        double radialAltitude=AdaptivePlanetaryGeometry.RadialAltitudeFromDistance(radius,benchmarkCameraDistance);
        Assert.Equal(canonicalClearance+sampledElevation,radialAltitude);
        Assert.NotEqual(canonicalClearance,radialAltitude);
        var actual=AdaptivePlanetaryGeometry.Select(radius,radialAltitude,Math.PI/4,1080,2,12,64,
            cameraRadialDirection:new(0,0,1),cameraForwardDirection:new(0,0,-1),collectDiagnostics:true);
        var incorrectlyClearanceBased=AdaptivePlanetaryGeometry.Select(radius,canonicalClearance,Math.PI/4,1080,2,12,64,
            cameraRadialDirection:new(0,0,1),cameraForwardDirection:new(0,0,-1),collectDiagnostics:true);
        Assert.Equal(benchmarkCameraDistance,radius+radialAltitude);
        Assert.NotEqual(actual.Tiles,incorrectlyClearanceBased.Tiles);
        Assert.True(actual.Diagnostics!.FinalTiles.All(t=>double.IsFinite(t.CenterDistanceM)));
    }
}
