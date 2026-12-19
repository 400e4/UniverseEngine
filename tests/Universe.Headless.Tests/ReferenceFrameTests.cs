using System.Numerics;
using Universe.Core;
using Universe.Rendering;

namespace Universe.Headless.Tests;

public sealed class ReferenceFrameTests
{
    private const double GalacticOffsetMetres = 1e20;
    private const double AstronomicalUnitMetres = 149_597_870_700;

    [Fact]
    public void RelativeOffsetsSurviveGalacticAndPlanetaryAncestors()
    {
        var galactic = new ReferenceFrame();
        var stellar = new ReferenceFrame(galactic, new(GalacticOffsetMetres, 0, 0));
        var planetary = new ReferenceFrame(stellar, new(AstronomicalUnitMetres, 0, 0));
        var camera = new ReferenceFrame(planetary, new(6_371_000, 0, 0));
        var point = new ReferenceFrame(planetary, new(6_371_000, 0, 0));

        Assert.Equal(new Vector3d(0.125, -0.25, 0.5),
            point.RelativePosition(new(1.125, 1.75, 3.5), camera, new(1, 2, 3)));
        Assert.Equal(new Vector3(0.125f, -0.25f, 0.5f),
            CameraRelative.Position(point, new(1.125, 1.75, 3.5), camera, new(1, 2, 3)));
    }

    [Fact]
    public void SiblingsSubtractLargeOriginsBeforeAddingSmallOffsets()
    {
        var root = new ReferenceFrame();
        var first = new ReferenceFrame(root, new(GalacticOffsetMetres, 0, 0));
        var second = new ReferenceFrame(root, new(GalacticOffsetMetres, 0, 0));

        Assert.Equal(new Vector3d(0.125, 0, 0), first.RelativePosition(new(0.125, 0, 0), second, default));
        Assert.Equal(new Vector3d(0.125, 0, 0),
            first.RelativePosition(new(0.125, 0, 0), root, new(GalacticOffsetMetres, 0, 0)));
        Assert.Equal(new Vector3d(-0.125, 0, 0),
            root.RelativePosition(new(GalacticOffsetMetres, 0, 0), first, new(0.125, 0, 0)));
    }

    [Fact]
    public void RelativeVectorUsesTheRotatedObserverBasisAcrossUnequalDepths()
    {
        var root = new ReferenceFrame();
        var quarterTurn = Rotation3d.FromAxisAngle(new(0, 0, 4), Math.PI / 2);
        var star = new ReferenceFrame(root, new(GalacticOffsetMetres, 0, 0));
        var parent = new ReferenceFrame(star, new(AstronomicalUnitMetres, 0, 0), quarterTurn);
        var observer = new ReferenceFrame(parent, new(2, 0, 0), quarterTurn);
        observer = new ReferenceFrame(observer, default, default(Rotation3d));
        var point = new ReferenceFrame(star, new(AstronomicalUnitMetres, 0, 0));

        Vector3d offset = point.RelativePosition(new(0.25, 3, 0), observer, default);
        Assert.InRange(Math.Abs(offset.X + 0.25), 0, 1e-12);
        Assert.InRange(Math.Abs(offset.Y + 1), 0, 1e-12);
        Assert.Equal(0, offset.Z);
    }

    [Fact]
    public void FramesFromSeparateWorldsCannotBeMixed()
    {
        var root = new ReferenceFrame();
        var unrelatedRoot = new ReferenceFrame();

        Assert.Throws<ArgumentException>(() => root.RelativePosition(default, unrelatedRoot, default));
    }
}
