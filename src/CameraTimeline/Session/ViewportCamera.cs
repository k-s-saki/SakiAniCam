using CameraTimeline.Core;
using Rhino.Display;
using Rhino.Geometry;

namespace CameraTimeline.Session
{
    /// <summary>Rhino のビューポートと CameraPose の変換。</summary>
    internal static class ViewportCamera
    {
        public static Vec3 ToVec3(Point3d p) => new(p.X, p.Y, p.Z);
        public static Vec3 ToVec3(Vector3d v) => new(v.X, v.Y, v.Z);
        public static Point3d ToPoint(Vec3 v) => new(v.X, v.Y, v.Z);
        public static Vector3d ToVector(Vec3 v) => new(v.X, v.Y, v.Z);

        public static CameraPose Read(RhinoViewport viewport)
        {
            Vec3 position = ToVec3(viewport.CameraLocation), target = ToVec3(viewport.CameraTarget);
            return new CameraPose(position, target,
                CameraMath.GetRollDegrees(position, target, ToVec3(viewport.CameraY)), viewport.Camera35mmLensLength);
        }

        public static void Apply(RhinoViewport viewport, CameraPose pose)
        {
            viewport.SetCameraLocations(ToPoint(pose.Target), ToPoint(pose.Position));
            viewport.CameraUp = ToVector(CameraMath.GetAxes(pose).Up);
            viewport.Camera35mmLensLength = pose.LensLength;
        }
    }
}
