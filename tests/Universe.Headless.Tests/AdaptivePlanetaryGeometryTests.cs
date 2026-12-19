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
        Assert.Equal(a.Tiles.Count, a.Tiles.Distinct().Count());
        Assert.All(a.Tiles, t => Assert.True(t.Level is >= 0 and <= 12));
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
}
