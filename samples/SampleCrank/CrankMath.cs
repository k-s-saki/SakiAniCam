using System;

namespace SampleCrank
{
    /// <summary>スライダークランクの計算。XZ 平面、クランク中心は原点。時刻だけで決まる。</summary>
    public readonly record struct CrankState(double CrankAngle, double PinX, double PinZ, double RodAngle, double SliderX)
    {
        public const double Radius = 10, RodLength = 36, SecondsPerTurn = 2;

        public static CrankState At(double seconds)
        {
            var angle = seconds / SecondsPerTurn * 2 * Math.PI;
            double x = Radius * Math.Cos(angle), z = Radius * Math.Sin(angle);
            var slider = x + Math.Sqrt(RodLength * RodLength - z * z);
            return new CrankState(angle, x, z, Math.Atan2(-z, slider - x), slider);
        }
    }
}
