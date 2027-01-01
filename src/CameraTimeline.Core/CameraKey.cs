using System;

namespace CameraTimeline.Core
{
    public enum CameraChannel { Position, Target, Roll, Lens }

    public enum KeySide { In, Out }

    public enum HandleType
    {
        /// <summary>なめらかに通過。前後のキーから求めた傾きでつなぐ。</summary>
        Smooth,
        /// <summary>減速して止まる（キーの後ならゆっくり動き出す）。</summary>
        Stop,
        /// <summary>一定の速さ。隣のキーへ直線で向かう。</summary>
        Linear
    }

    /// <summary>キーの片側の滑らかさ。Strength は区間の長さに対するハンドルの長さ（0～1）。</summary>
    public readonly record struct HandleSettings(HandleType Type, double Strength)
    {
        public const double DefaultStrength = 0.33;
        public static HandleSettings Default => new(HandleType.Smooth, DefaultStrength);

        /// <summary>補間に使うハンドル長。直線では強さを使わない。</summary>
        internal double EffectiveStrength =>
            Type == HandleType.Linear ? 1.0 / 3.0 : Math.Clamp(Strength, 0.0, 1.0);
    }

    public readonly record struct HandlePair(HandleSettings In, HandleSettings Out)
    {
        public static HandlePair Default => new(HandleSettings.Default, HandleSettings.Default);
        public HandleSettings Get(KeySide side) => side == KeySide.In ? In : Out;
        public HandlePair With(KeySide side, HandleSettings value) =>
            side == KeySide.In ? this with { In = value } : this with { Out = value };
    }

    /// <summary>項目ごと・前後ごとの滑らかさ。</summary>
    public sealed record KeyHandles(HandlePair Position, HandlePair Target, HandlePair Roll, HandlePair Lens)
    {
        public static KeyHandles Default { get; } =
            new(HandlePair.Default, HandlePair.Default, HandlePair.Default, HandlePair.Default);

        public HandlePair Get(CameraChannel channel) => channel switch
        {
            CameraChannel.Position => Position,
            CameraChannel.Target => Target,
            CameraChannel.Roll => Roll,
            _ => Lens
        };

        public KeyHandles With(CameraChannel channel, HandlePair pair) => channel switch
        {
            CameraChannel.Position => this with { Position = pair },
            CameraChannel.Target => this with { Target = pair },
            CameraChannel.Roll => this with { Roll = pair },
            _ => this with { Lens = pair }
        };
    }

    public sealed record CameraKey(Guid Id, int Frame, CameraPose Pose, KeyHandles Handles)
    {
        public static CameraKey Create(int frame, CameraPose pose) =>
            new(Guid.NewGuid(), frame, pose, KeyHandles.Default);
    }
}
