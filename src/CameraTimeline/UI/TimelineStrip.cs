using System;
using System.Linq;
using CameraTimeline.Core;
using CameraTimeline.Session;
using Eto.Drawing;
using Eto.Forms;

namespace CameraTimeline.UI
{
    /// <summary>目盛り・キー・速さのグラフ・機構の行。クリックとドラッグで操作する。</summary>
    internal sealed class TimelineStrip : Drawable
    {
        private const int LabelWidth = 92, Pad = 18, RulerHeight = 26, KeyRow = 40, SpeedRow = 42, PartRow = 24;
        private static readonly Color KeyColor = Color.FromArgb(29, 78, 216), SelectedColor = Color.FromArgb(185, 58, 8);

        private readonly TimelineSession _session;
        private readonly Font _font = SystemFonts.Default(8);
        private Guid? _dragKey;
        private bool _scrubbing;
        private CameraChannel _speedChannel;
        private (CameraTrack Track, int Last, CameraChannel Channel, double[] Values)? _speedCache;

        public TimelineStrip(TimelineSession session)
        {
            _session = session;
            CanFocus = true;
            UpdateHeight();
        }

        public CameraChannel SpeedChannel
        {
            get => _speedChannel;
            set { _speedChannel = value; Invalidate(); }
        }

        public void UpdateHeight()
        {
            var height = RulerHeight + KeyRow + SpeedRow + PartRow * Math.Max(1, TimelineService.Instance.Participants.Count);
            if (Height != height) Height = height;
        }

        private float TrackWidth => Math.Max(1, Width - LabelWidth - Pad * 2);
        private float X(double frame) => LabelWidth + Pad + (float)(frame / _session.Data.LastFrame * TrackWidth);
        private int FrameAt(float x) =>
            (int)Math.Clamp(Math.Round((x - LabelWidth - Pad) / TrackWidth * _session.Data.LastFrame), 0, _session.Data.LastFrame);

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            Color text = SystemColors.ControlText, line = new Color(text, 0.18f), faint = new Color(text, 0.65f);
            var data = _session.Data;
            float keyTop = RulerHeight, speedTop = keyTop + KeyRow, partTop = speedTop + SpeedRow;
            g.FillRectangle(SystemColors.ControlBackground, 0, 0, Width, Height);

            // 目盛り（60px 以上あくように、秒の倍数で間引く）
            var step = Math.Max(1, (int)Math.Round(data.Fps));
            while (step * TrackWidth / data.LastFrame < 60) step *= 2;
            for (var f = 0; f <= data.LastFrame; f += step)
            {
                g.DrawLine(line, X(f), 0, X(f), Height);
                g.DrawText(_font, faint, X(f) + 3, 5, f.ToString());
            }
            foreach (var y in new[] { keyTop, speedTop, partTop }) g.DrawLine(line, 0, y, Width, y);
            g.DrawLine(line, LabelWidth, 0, LabelWidth, Height);
            g.DrawText(_font, faint, 8, 5, $"{data.Fps:0.###} fps");
            g.DrawText(_font, text, 8, keyTop + 12, "カメラ");
            g.DrawText(_font, text, 8, speedTop + 13, SpeedLabel);

            DrawSpeed(g, speedTop);

            var participants = TimelineService.Instance.Participants;
            if (participants.Count == 0) g.DrawText(_font, faint, LabelWidth + Pad, partTop + 5, "連携中のプラグインはありません");
            for (var i = 0; i < participants.Count; i++)
            {
                var y = partTop + i * PartRow;
                g.DrawText(_font, text, 8, y + 5, participants[i].Name);
                g.FillRectangle(new Color(KeyColor, 0.18f), X(0), y + 5, TrackWidth, PartRow - 10);
            }

            var keys = _session.Track.Keys;
            var middle = keyTop + KeyRow / 2f - 3;
            if (keys.Count > 1) g.DrawLine(new Pen(KeyColor, 2), X(keys[0].Frame), middle, X(keys[^1].Frame), middle);
            for (var i = 0; i < keys.Count; i++)
            {
                if (keys[i].Frame > data.LastFrame) continue;
                var selected = keys[i].Id == _session.SelectedKeyId;
                var color = selected ? SelectedColor : KeyColor;
                var x = X(keys[i].Frame);
                var diamond = new[] { new PointF(x, middle - 8), new PointF(x + 8, middle), new PointF(x, middle + 8), new PointF(x - 8, middle) };
                g.FillPolygon(selected ? color : SystemColors.ControlBackground, diamond);
                g.DrawPolygon(new Pen(color, 2), diamond);
                g.DrawText(_font, color, x + 7, middle + 5, (i + 1).ToString());
            }

            var now = X(_session.Frame);
            g.DrawLine(new Pen(text, 2), now, 0, now, Height);
            g.FillPolygon(text, new PointF(now - 6, 0), new PointF(now + 6, 0), new PointF(now, 8));
        }

        private string SpeedLabel => SpeedChannel switch
        {
            CameraChannel.Position => "位置の速さ",
            CameraChannel.Target => "向きの速さ",
            CameraChannel.Roll => "傾きの速さ",
            _ => "レンズの速さ"
        };

        private void DrawSpeed(Graphics g, float top)
        {
            var (track, last) = (_session.Track, _session.Data.LastFrame);
            if (_speedCache is not { } cache || cache.Track != track || cache.Last != last || cache.Channel != SpeedChannel)
            {
                cache = (track, last, SpeedChannel, Enumerable.Range(0, last + 1).Select(f => track.Speed(SpeedChannel, f)).ToArray());
                _speedCache = cache;
            }
            var max = cache.Values.Max();
            if (max < 1e-9) return;
            var bottom = top + SpeedRow - 3;
            var points = cache.Values.Select((v, f) => new PointF(X(f), bottom - (float)(v / max * (SpeedRow - 8)))).ToArray();
            g.FillPolygon(new Color(KeyColor, 0.18f), points.Prepend(new PointF(X(0), bottom)).Append(new PointF(X(last), bottom)).ToArray());
            g.DrawLines(KeyColor, points);
        }

        // ---- 操作 ----

        private CameraKey? KeyAt(PointF p) =>
            p.Y < RulerHeight || p.Y > RulerHeight + KeyRow ? null
            : _session.Track.Keys.Where(k => Math.Abs(X(k.Frame) - p.X) <= 10).OrderBy(k => Math.Abs(X(k.Frame) - p.X)).FirstOrDefault();

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Buttons != MouseButtons.Primary || _session.IsExporting) return;
            Focus();
            if (KeyAt(e.Location) is { } key)
            {
                _dragKey = key.Id;
                _session.SelectKey(key.Id);
            }
            else if (e.Location.X >= LabelWidth)
            {
                _scrubbing = true;
                _session.Seek(FrameAt(e.Location.X));
            }
            e.Handled = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (_dragKey is { } id) _session.DragKeyTo(id, FrameAt(e.Location.X));
            else if (_scrubbing && FrameAt(e.Location.X) != _session.Frame) _session.Seek(FrameAt(e.Location.X));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (_dragKey != null) _session.EndInteractive();
            _dragKey = null;
            _scrubbing = false;
        }

        /// <summary>左右キー: キーを選んでいればキーを、いなければ時刻を1フレーム動かす。</summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            var step = e.Key == Keys.Left ? -1 : e.Key == Keys.Right ? 1 : 0;
            if (e.Key == Keys.Delete) _session.DeleteSelectedKey();
            else if (step == 0) return;
            else if (_session.SelectedKey is { } key && key.Frame == _session.Frame)
            {
                _session.DragKeyTo(key.Id, key.Frame + step);
                _session.EndInteractiveLater();
            }
            else _session.Seek(_session.Frame + step);
            e.Handled = true;
        }
    }
}
