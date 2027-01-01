using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using CameraTimeline.Session;
using Rhino;
using Rhino.Display;
using UITimer = Eto.Forms.UITimer;

namespace CameraTimeline.Export
{
    internal sealed record ExportSettings(string VideoPath, int Width, int Height, bool DrawInfo, string? FfmpegPath)
    {
        /// <summary>連番 PNG の保存先。動画と同じ場所に作る。</summary>
        public string FrameFolder => Path.Combine(
            Path.GetDirectoryName(VideoPath)!, Path.GetFileNameWithoutExtension(VideoPath) + "_frames");
    }

    /// <summary>1フレームずつ撮影して連番 PNG を作り、最後に MP4 へ変換する。</summary>
    internal sealed class VideoExporter
    {
        private readonly TimelineSession _session;
        private readonly ExportSettings _settings;
        private readonly RhinoView _view;
        private readonly int _returnFrame, _lastFrame;
        // Rhino の操作（中止ボタンなど）を受け付けるため、フレームごとに制御を返す。
        private readonly UITimer _timer = new() { Interval = 0.001 };
        private int _next;
        private bool _busy, _finished;

        public VideoExporter(TimelineSession session, RhinoView view, ExportSettings settings)
        {
            (_session, _view, _settings) = (session, view, settings);
            (_returnFrame, _lastFrame) = (session.Frame, session.Data.LastFrame);
            _timer.Elapsed += (_, _) => Step();
            session.Closed += (_, _) => Finish(null, restore: false);
        }

        public int Next => _next;
        public int Total => _lastFrame + 1;

        /// <summary>終了時。引数は利用者に見せる文。</summary>
        public event Action<string>? Finished;
        public event Action? Progress;

        public void Start()
        {
            Directory.CreateDirectory(_settings.FrameFolder);
            _session.BeginExport();
            _timer.Start();
        }

        public void Cancel() => Finish($"中止しました（{_next} / {Total} フレーム）。");

        private void Step()
        {
            if (_busy || _finished) return;
            _busy = true;
            try
            {
                if (_session.CameraView == null) throw new InvalidOperationException("カメラビューが閉じられました。");
                _session.SeekForExport(_next);
                Capture(_next);
                _next++;
                Progress?.Invoke();
                if (_next > _lastFrame) Complete();
            }
            catch (Exception e)
            {
                Finish($"フレーム{_next}で書き出しに失敗しました。{e.Message}");
            }
            finally { _busy = false; }
        }

        private void Capture(int frame)
        {
            var capture = new ViewCapture
            {
                Width = _settings.Width, Height = _settings.Height,
                DrawAxes = false, DrawGrid = false, DrawGridAxes = false,
                TransparentBackground = false, ScaleScreenItems = false
            };
            _session.IsCapturing = true;
            try
            {
                using var bitmap = capture.CaptureToBitmap(_view) ?? throw new InvalidOperationException("ビューを撮影できません。");
                if (_settings.DrawInfo) DrawInfo(bitmap, frame);
                bitmap.Save(Path.Combine(_settings.FrameFolder, $"frame_{frame:000000}.png"), ImageFormat.Png);
            }
            finally { _session.IsCapturing = false; }
        }

        /// <summary>フレーム番号・秒・キー番号。Blender でも同じ番号で指示できるようにする。</summary>
        private void DrawInfo(Bitmap bitmap, int frame)
        {
            var text = $"{frame:0000}   {frame / _session.Data.Fps:0.00}秒";
            if (_session.Track.At(frame) is { } key) text += $"   キー{_session.Track.IndexOf(key.Id) + 1}";
            using var graphics = Graphics.FromImage(bitmap);
            using var font = new Font(FontFamily.GenericSansSerif, bitmap.Height / 36f, GraphicsUnit.Pixel);
            using var background = new SolidBrush(Color.FromArgb(220, 31, 36, 40));
            var size = graphics.MeasureString(text, font);
            float margin = bitmap.Height / 36f, pad = margin / 3, top = bitmap.Height - margin - size.Height - pad * 2;
            graphics.FillRectangle(background, margin, top, size.Width + pad * 2, size.Height + pad * 2);
            graphics.DrawString(text, font, Brushes.White, margin + pad, top + pad);
        }

        private void Complete()
        {
            if (_settings.FfmpegPath == null)
            {
                Finish($"連番 PNG を保存しました（FFmpeg が未設定のため MP4 は作っていません）: {_settings.FrameFolder}");
                return;
            }
            Finish("MP4 に変換しています…");
            FfmpegEncoder.Run(_settings.FfmpegPath, _settings.FrameFolder, _session.Data.Fps, Total, _settings.VideoPath,
                error => RhinoApp.InvokeOnUiThread(new Action(() => Finished?.Invoke(error == null
                    ? $"動画を保存しました: {_settings.VideoPath}"
                    : $"MP4 への変換に失敗しました。連番 PNG は残っています: {_settings.FrameFolder}　{error}"))));
        }

        private void Finish(string? message, bool restore = true)
        {
            if (_finished) return;
            _finished = true;
            _timer.Stop();
            if (restore) _session.EndExport(_returnFrame);
            if (message != null) Finished?.Invoke(message);
        }
    }
}
