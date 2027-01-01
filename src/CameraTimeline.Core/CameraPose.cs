using System;
using System.Text.Json.Serialization;

namespace CameraTimeline.Core
{
    public readonly record struct Vec3(double X, double Y, double Z)
    {
        public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);

        [JsonIgnore] public double Length => Math.Sqrt(Dot(this, this));

        public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;

        public static Vec3 Cross(Vec3 a, Vec3 b) =>
            new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);

        public Vec3 Unit()
        {
            var length = Length;
            return length > 1e-12 ? this * (1.0 / length) : default;
        }
    }

    /// <summary>カメラの姿勢。向きは「注視点＋傾き」で持つ（Blender でも同じ構成を再現するため）。</summary>
    public readonly record struct CameraPose(Vec3 Position, Vec3 Target, double RollDegrees, double LensLength)
    {
        public bool IsCloseTo(CameraPose other, double distanceTolerance = 1e-6) =>
            (Position - other.Position).Length <= distanceTolerance
            && (Target - other.Target).Length <= distanceTolerance
            && Math.Abs(RollDegrees - other.RollDegrees) <= 1e-4
            && Math.Abs(LensLength - other.LensLength) <= 1e-4;
    }

    public readonly record struct CameraAxes(Vec3 Forward, Vec3 Right, Vec3 Up);

    public static class CameraMath
    {
        /// <summary>傾き0のとき、カメラの上方向は世界のZ軸に最も近い向きになる。</summary>
        public static CameraAxes GetAxes(CameraPose pose)
        {
            var (forward, right, up) = Level(pose.Position, pose.Target);
            var a = pose.RollDegrees * Math.PI / 180.0;
            double c = Math.Cos(a), s = Math.Sin(a);
            return new CameraAxes(forward, right * c + up * s, up * c - right * s);
        }

        /// <summary>カメラの上方向から傾き（度）を求める。GetAxes の逆。</summary>
        public static double GetRollDegrees(Vec3 position, Vec3 target, Vec3 cameraUp)
        {
            var (_, right, up) = Level(position, target);
            return Math.Atan2(-Vec3.Dot(cameraUp, right), Vec3.Dot(cameraUp, up)) * 180.0 / Math.PI;
        }

        private static (Vec3 Forward, Vec3 Right, Vec3 Up) Level(Vec3 position, Vec3 target)
        {
            var forward = (target - position).Unit();
            if (forward.Length < 0.5) forward = new Vec3(0, 1, 0);
            var right = Vec3.Cross(forward, new Vec3(0, 0, 1));
            // 真上・真下を向くとZ軸が使えないので、Y軸を上とみなす。
            if (right.Length < 1e-6) right = Vec3.Cross(forward, new Vec3(0, 1, 0));
            right = right.Unit();
            return (forward, right, Vec3.Cross(right, forward));
        }
    }
}
