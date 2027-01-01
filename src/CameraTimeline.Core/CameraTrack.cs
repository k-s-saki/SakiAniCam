using System;
using System.Collections.Generic;
using System.Linq;

namespace CameraTimeline.Core
{
    /// <summary>キーの並びとその補間。不変。編集は新しいインスタンスを返す。</summary>
    public sealed class CameraTrack
    {
        public static CameraTrack Empty { get; } = new(Array.Empty<CameraKey>());

        private readonly CameraKey[] _keys;

        /// <summary>同じフレームのキーが複数あれば、後のものを残す。</summary>
        public CameraTrack(IEnumerable<CameraKey> keys) =>
            _keys = keys.GroupBy(k => k.Frame).Select(g => g.Last()).OrderBy(k => k.Frame).ToArray();

        public IReadOnlyList<CameraKey> Keys => _keys;
        public bool IsEmpty => _keys.Length == 0;

        public CameraKey? At(int frame) => Array.Find(_keys, k => k.Frame == frame);
        public CameraKey? Find(Guid id) => Array.Find(_keys, k => k.Id == id);
        public int IndexOf(Guid id) => Array.FindIndex(_keys, k => k.Id == id);
        public CameraKey? Previous(int frame) => Array.FindLast(_keys, k => k.Frame < frame);
        public CameraKey? Next(int frame) => Array.Find(_keys, k => k.Frame > frame);

        /// <summary>現在のフレームにキーを打つ。既存なら姿勢だけを更新し、滑らかさは残す。</summary>
        public CameraTrack Put(int frame, CameraPose pose)
        {
            var old = At(frame);
            return new CameraTrack(_keys.Where(k => k.Frame != frame)
                .Append(old == null ? CameraKey.Create(frame, pose) : old with { Pose = pose }));
        }

        public CameraTrack Replace(CameraKey key) =>
            new(_keys.Select(k => k.Id == key.Id ? key : k));

        public CameraTrack Remove(Guid id) => new(_keys.Where(k => k.Id != id));

        /// <summary>キーを別のフレームへ移す。移動先に他のキーがあれば動かさない。</summary>
        public CameraTrack Move(Guid id, int frame)
        {
            var key = Find(id);
            return key == null || At(frame) != null ? this : Replace(key with { Frame = frame });
        }

        /// <summary>キーを複製する。複製先が埋まっていれば、次の空きフレームを使う。空きがなければ null。</summary>
        public CameraKey? MakeCopy(Guid id, int frame, int lastFrame)
        {
            var key = Find(id);
            while (key != null && frame <= lastFrame)
            {
                if (At(frame) == null) return key with { Id = Guid.NewGuid(), Frame = frame };
                frame++;
            }
            return null;
        }

        public CameraTrack Add(CameraKey key) => new(_keys.Append(key));

        /// <summary>指定フレームの姿勢。キーの範囲外は端のキーの姿勢で止まる。キーがなければ null。</summary>
        public CameraPose? Evaluate(double frame)
        {
            if (_keys.Length == 0) return null;
            if (frame <= _keys[0].Frame) return _keys[0].Pose;
            if (frame >= _keys[^1].Frame) return _keys[^1].Pose;

            var i = 0;
            while (frame >= _keys[i + 1].Frame) i++;
            CameraKey a = _keys[i], b = _keys[i + 1];
            CameraKey p = i > 0 ? _keys[i - 1] : a, q = i + 2 < _keys.Length ? _keys[i + 2] : b;

            var position = Blend(CameraChannel.Position);
            var target = Blend(CameraChannel.Target);
            var roll = Blend(CameraChannel.Roll);
            var lens = Blend(CameraChannel.Lens);
            return new CameraPose(
                position.Apply(k => k.Pose.Position), target.Apply(k => k.Pose.Target),
                roll.Apply(k => k.Pose.RollDegrees), Math.Max(1.0, lens.Apply(k => k.Pose.LensLength)));

            SegmentBlend Blend(CameraChannel channel) => new(p, a, b, q,
                a.Handles.Get(channel).Out, b.Handles.Get(channel).In, frame);
        }

        /// <summary>1フレームあたりの変化量。速さのグラフ用。</summary>
        public double Speed(CameraChannel channel, double frame)
        {
            if (Evaluate(frame - 0.5) is not { } a || Evaluate(frame + 0.5) is not { } b) return 0;
            return channel switch
            {
                CameraChannel.Position => (b.Position - a.Position).Length,
                CameraChannel.Target => (b.Target - a.Target).Length,
                CameraChannel.Roll => Math.Abs(b.RollDegrees - a.RollDegrees),
                _ => Math.Abs(b.LensLength - a.LensLength)
            };
        }
    }

    /// <summary>
    /// 1区間の3次ベジェ。横軸はフレーム、縦軸は値。Blender の F カーブと同じ形なので、
    /// 両端のハンドルをそのまま移せる。
    /// 値は4つのキー（前・始・終・次）の重み付き和として求める。
    /// </summary>
    internal readonly struct SegmentBlend
    {
        private readonly CameraKey _p, _a, _b, _q;
        private readonly double _wp, _wa, _wb, _wq;

        public SegmentBlend(CameraKey p, CameraKey a, CameraKey b, CameraKey q,
            HandleSettings start, HandleSettings end, double frame)
        {
            (_p, _a, _b, _q) = (p, a, b, q);
            double d = b.Frame - a.Frame;
            double h0 = start.EffectiveStrength, h1 = end.EffectiveStrength;
            var u = SolveParameter((frame - a.Frame) / d, h0, h1);
            var w = 1 - u;
            double b0 = w * w * w, b1 = 3 * w * w * u, b2 = 3 * w * u * u, b3 = u * u * u;

            // 始点側の制御点 = A + h0 * g0、終点側 = B - h1 * g1（g は区間あたりの変化量）
            _wa = b0 + b1;
            _wb = b2 + b3;
            _wp = _wq = 0;
            switch (start.Type)
            {
                case HandleType.Linear: _wb += b1 * h0; _wa -= b1 * h0; break;
                case HandleType.Smooth:
                    var s0 = b1 * h0 * d / (b.Frame - p.Frame);
                    _wb += s0; _wp -= s0; break;
            }
            switch (end.Type)
            {
                case HandleType.Linear: _wb -= b2 * h1; _wa += b2 * h1; break;
                case HandleType.Smooth:
                    var s1 = b2 * h1 * d / (q.Frame - a.Frame);
                    _wq -= s1; _wa += s1; break;
            }
        }

        public double Apply(Func<CameraKey, double> value) =>
            value(_p) * _wp + value(_a) * _wa + value(_b) * _wb + value(_q) * _wq;

        public Vec3 Apply(Func<CameraKey, Vec3> value) =>
            value(_p) * _wp + value(_a) * _wa + value(_b) * _wb + value(_q) * _wq;

        /// <summary>横軸 x（0～1）になるベジェの媒介変数を二分法で求める。h0, h1 が 0～1 なら単調。</summary>
        private static double SolveParameter(double x, double h0, double h1)
        {
            double lo = 0, hi = 1;
            for (var i = 0; i < 40; i++)
            {
                double u = (lo + hi) / 2, w = 1 - u;
                var at = 3 * w * w * u * h0 + 3 * w * u * u * (1 - h1) + u * u * u;
                if (at < x) lo = u; else hi = u;
            }
            return (lo + hi) / 2;
        }
    }
}
