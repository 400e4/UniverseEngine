using System.Numerics;
using Universe.Core;

namespace Universe.Rendering;

public static class CameraRelative
{
    public static Vector3 Position(
        ReferenceFrame pointFrame, Vector3d pointMetres,
        ReferenceFrame cameraFrame, Vector3d cameraMetres)
    {
        Vector3d offset = pointFrame.RelativePosition(pointMetres, cameraFrame, cameraMetres);
        return new((float)offset.X, (float)offset.Y, (float)offset.Z);
    }
}
