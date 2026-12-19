using System.Numerics;
using Universe.Core;

namespace Universe.Rendering;

public static class CameraRelative
{
    public static Vector3 Position(
        IFramePositionTransform frames, StableId pointFrame, Vector3d pointMetres,
        StableId cameraFrame, Vector3d cameraMetres)
    {
        ArgumentNullException.ThrowIfNull(frames);
        Vector3d offset = frames.RelativePosition(pointFrame, pointMetres, cameraFrame, cameraMetres);
        return new((float)offset.X, (float)offset.Y, (float)offset.Z);
    }

    public static Vector3 Position(
        ReferenceFrame pointFrame, Vector3d pointMetres,
        ReferenceFrame cameraFrame, Vector3d cameraMetres)
    {
        Vector3d offset = pointFrame.RelativePosition(pointMetres, cameraFrame, cameraMetres);
        return new((float)offset.X, (float)offset.Y, (float)offset.Z);
    }
}
