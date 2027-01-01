using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using CameraTimeline.Core;
using CameraTimeline.Export;
using CameraTimeline.Session;
using Eto.Drawing;
using Eto.Forms;
using Rhino;
using Rhino.UI;

namespace CameraTimeline.UI
{
    /// <summary>ドッキングできる操作パネル。表示と入力だけを行い、状態は TimelineSession が持つ。</summary>
    [Guid("d2b0a6c5-5f0e-4a86-8f0b-3c8f1f0c7e21")]
    public sealed class TimelinePanel : Panel, IPanel
    {
        private static readonly (string Text, CameraChannel[] Channels)[] Targets =
        {
            ("すべての項目", Enum.GetValues<CameraChannel>()),
            ("位置", new[] { CameraChannel.Position }),
            ("向き（注視点）", new[] { CameraChannel.Target }),
            ("傾き", new[] { CameraChannel.Roll }),
            ("レンズ長", new[] { CameraChannel.Lens })
        };
        private static readonly (string Text, int Width, int Height)[] Qualities =
        {
            ("下書き 960×540", 960, 540), ("確認用 1920×1080", 1920, 1080)
        };

        private readonly TimelineSession _session;
        private readonly TimelineStrip _strip;
        private readonly Button _play = new() { Text = "再生" }, _put = new() { Text = "キーを打つ" };
        private readonly Button _duplicate = new() { Text = "複製" }, _delete = new() { Text = "削除" };
        private readonly Button _export = new() { Text = "確認動画を書き出す" };
        private readonly CheckBox _auto = new() { Text = "自動キー", ToolTip = "オンにすると、カメラを動かすだけでキーを登録・更新します" };
        private readonly CheckBox _info = new() { Text = "動画に情報を重ねる", Checked = true };
        private readonly NumericStepper _frame = Stepper(0, 0), _fps = Stepper(3, 1), _last = Stepper(0, 1);
        private readonly Label _seconds = new(), _status = new(), _message = new() { Wrap = WrapMode.Word };
        private readonly DropDown _quality = new(), _target = new();
        private readonly Label _handleTitle = new();
        private readonly HandleEditor _in, _out;
        private readonly NumericStepper[] _position = Steppers(), _targetPoint = Steppers();
        private readonly NumericStepper _lens = Stepper(1, 1), _roll = Stepper(1), _distance = Stepper(3, 0.001);
        private VideoExporter? _exporter;
        private bool _updating;

        /// <summary>Rhino がドキュメントごとに呼ぶ。</summary>
        public TimelinePanel(uint documentSerialNumber)
        {
            _session = SessionManager.Get(RhinoDoc.FromRuntimeSerialNumber(documentSerialNumber));
            _strip = new TimelineStrip(_session);
            _in = new HandleEditor("キーの前", (type, strength) => EditHandles(KeySide.In, type, strength));
            _out = new HandleEditor("キーの後", (type, strength) => EditHandles(KeySide.Out, type, strength));
            foreach (var t in Targets) _target.Items.Add(t.Text);
            foreach (var q in Qualities) _quality.Items.Add(q.Text);
            _target.SelectedIndex = _quality.SelectedIndex = 0;
            _last.MaxValue = 100000;
            BuildLayout();
            ConnectEvents();
            _session.Changed += OnSessionChanged;
            UpdateControls();
        }

        private static NumericStepper Stepper(int decimals, double min = double.MinValue) =>
            new() { DecimalPlaces = decimals, MaximumDecimalPlaces = Math.Max(decimals, 3), MinValue = min, Width = 74 };
        private static NumericStepper[] Steppers() => new[] { Stepper(2), Stepper(2), Stepper(2) };

        private void BuildLayout()
        {
            var view = new Button { Text = "カメラビュー" };
            view.Click += (_, _) => _session.OpenCameraView();
            var previous = new Button { Text = "◀ 前のキー" };
            previous.Click += (_, _) => { if (_session.Track.Previous(_session.Frame) is { } k) _session.Seek(k.Frame); };
            var next = new Button { Text = "次のキー ▶" };
            next.Click += (_, _) => { if (_session.Track.Next(_session.Frame) is { } k) _session.Seek(k.Frame); };

            var layout = new DynamicLayout { Padding = 8, DefaultSpacing = new Size(6, 6) };
            layout.Add(Row(view, previous, _play, next, Text("フレーム"), _frame, _seconds, _put, _duplicate, _delete, _auto));
            layout.Add(Row(_handleTitle, _target, _in.Control, _out.Control));
            layout.Add(_strip, xscale: true);
            layout.Add(Row(Text("位置"), _position[0], _position[1], _position[2], Text("注視点"), _targetPoint[0], _targetPoint[1], _targetPoint[2]));
            layout.Add(Row(Text("レンズ長"), _lens, Text("傾き"), _roll, Text("注視点までの距離"), _distance, _status));
            layout.Add(Row(Text("fps"), _fps, Text("最終フレーム"), _last, Text("画質"), _quality, _info, _export));
            layout.Add(_message);
            layout.Add(null);
            Content = new Scrollable { Content = layout, Border = BorderType.None, ExpandContentWidth = true };

            static Label Text(string text) => new() { Text = text, VerticalAlignment = VerticalAlignment.Center };
            static Control Row(params Control[] controls)
            {
                var row = new StackLayout { Orientation = Orientation.Horizontal, Spacing = 6, VerticalContentAlignment = VerticalAlignment.Center };
                foreach (var control in controls) row.Items.Add(control);
                return row;
            }
        }

        private void ConnectEvents()
        {
            _play.Click += (_, _) => _session.TogglePlay();
            _put.Click += (_, _) =>
            {
                if (!_session.PutKey()) _message.Text = "透視ビューをアクティブにするか、「カメラビュー」を開いてください。";
            };
            _duplicate.Click += (_, _) => _session.DuplicateSelectedKey();
            _delete.Click += (_, _) => _session.DeleteSelectedKey();
            _export.Click += (_, _) => StartOrCancelExport();
            _auto.CheckedChanged += (_, _) => _session.AutoKey = _auto.Checked == true;
            _target.SelectedIndexChanged += (_, _) =>
            {
                _strip.SpeedChannel = Targets[_target.SelectedIndex].Channels[0];
                UpdateControls();
            };
            OnEdit(_frame, () => _session.Seek((int)_frame.Value));
            OnEdit(_fps, () => _session.SetRange(_fps.Value, _session.Data.LastFrame));
            OnEdit(_last, () => _session.SetRange(_session.Data.Fps, (int)_last.Value));
            for (var i = 0; i < 3; i++)
            {
                OnEdit(_position[i], () => EditPose(p => p with { Position = Read(_position) }));
                OnEdit(_targetPoint[i], () => EditPose(p => p with { Target = Read(_targetPoint) }));
            }
            OnEdit(_lens, () => EditPose(p => p with { LensLength = _lens.Value }));
            OnEdit(_roll, () => EditPose(p => p with { RollDegrees = _roll.Value }));
            OnEdit(_distance, () => EditPose(p => p with { Position = p.Target + (p.Position - p.Target).Unit() * _distance.Value }));

            void OnEdit(NumericStepper stepper, Action action) => stepper.ValueChanged += (_, _) => { if (!_updating) action(); };
            static Vec3 Read(NumericStepper[] s) => new(s[0].Value, s[1].Value, s[2].Value);
        }

        private void EditPose(Func<CameraPose, CameraPose> change)
        {
            if (_session.CurrentPose is not { } pose) return;
            var next = change(pose);
            if ((next.Target - next.Position).Length > 1e-9) _session.EditPose(next);
        }

        private void EditHandles(KeySide side, HandleType? type, double? strength)
        {
            if (_updating || _session.SelectedKey is not { } key) return;
            var handles = key.Handles;
            foreach (var channel in Targets[_target.SelectedIndex].Channels)
            {
                var pair = handles.Get(channel);
                var old = pair.Get(side);
                handles = handles.With(channel, pair.With(side, new HandleSettings(type ?? old.Type, strength ?? old.Strength)));
            }
            _session.DragKey(key with { Handles = handles }, "キーの滑らかさを変更");
            _session.EndInteractiveLater();
        }

        private void OnSessionChanged(object? sender, EventArgs e) => UpdateControls();

        private void UpdateControls()
        {
            _updating = true;
            try
            {
                var (track, frame) = (_session.Track, _session.Frame);
                var here = track.At(frame);
                var selected = _session.SelectedKey;
                var idle = !_session.IsExporting;
                _frame.MaxValue = _session.Data.LastFrame;
                _frame.Value = frame;
                _fps.Value = _session.Data.Fps;
                _last.Value = _session.Data.LastFrame;
                _seconds.Text = $"{frame / _session.Data.Fps:0.00}秒";
                _play.Text = _session.IsPlaying ? "停止" : "再生";
                _put.Text = here == null ? "キーを打つ" : "キーを更新";
                _play.Enabled = _put.Enabled = idle;
                _duplicate.Enabled = _delete.Enabled = idle && selected != null;
                _status.Text = _session.LivePose != null ? "構図が変わりました（キー未登録）"
                    : here != null ? $"キー{track.IndexOf(here.Id) + 1}の構図"
                    : track.IsEmpty ? "キーがありません" : "キーの間を補間中";

                _handleTitle.Text = selected == null ? "キーの滑らかさ" : $"キー{track.IndexOf(selected.Id) + 1}の滑らかさ";
                UpdateHandle(_in, KeySide.In, track.Keys.Count > 0 ? track.Keys[0] : null);
                UpdateHandle(_out, KeySide.Out, track.Keys.Count > 0 ? track.Keys[^1] : null);

                if (_session.CurrentPose is { } pose)
                {
                    Write(_position, pose.Position);
                    Write(_targetPoint, pose.Target);
                    _lens.Value = pose.LensLength;
                    _roll.Value = pose.RollDegrees;
                    _distance.Value = (pose.Position - pose.Target).Length;
                }
                foreach (var s in _position.Concat(_targetPoint).Append(_lens).Append(_roll).Append(_distance))
                    s.Enabled = idle && _session.CurrentPose != null;
                _strip.UpdateHeight();
                _strip.Invalidate();
            }
            finally { _updating = false; }

            static void Write(NumericStepper[] s, Vec3 v) => (s[0].Value, s[1].Value, s[2].Value) = (v.X, v.Y, v.Z);

            void UpdateHandle(HandleEditor editor, KeySide side, CameraKey? end)
            {
                var key = _session.SelectedKey;
                // 最初のキーの前と、最後のキーの後には区間がない。
                if (key == null || key.Id == end?.Id) { editor.Clear(); return; }
                editor.Show(Targets[_target.SelectedIndex].Channels.Select(c => key.Handles.Get(c).Get(side)).Distinct().ToList());
            }
        }

        // ---- 書き出し ----

        private void StartOrCancelExport()
        {
            if (_exporter != null) { _exporter.Cancel(); return; }
            if (_session.Track.IsEmpty) { _message.Text = "先にキーを打ってください。"; return; }

            var save = new SaveFileDialog { Title = "確認動画の保存先", Filters = { new FileFilter("MP4 動画", ".mp4") } };
            if (save.ShowDialog(this) != DialogResult.Ok) return;
            var path = Path.ChangeExtension(save.FileName, ".mp4");

            var ffmpeg = FfmpegEncoder.FindPath();
            // パネルは Eto のウィンドウを親に持たないため、Eto の MessageBox ではなく Rhino のものを使う。
            if (ffmpeg == null && Dialogs.ShowMessage("MP4 の作成には FFmpeg が必要です。場所を指定しますか？\n「いいえ」を選ぶと連番 PNG だけを保存します。",
                    "カメラタイムライン", ShowMessageButton.YesNo, ShowMessageIcon.Question) == ShowMessageResult.Yes)
            {
                var open = new OpenFileDialog { Title = "ffmpeg の実行ファイル" };
                if (open.ShowDialog(this) != DialogResult.Ok) return;
                FfmpegEncoder.SavePath(ffmpeg = open.FileName);
            }

            if (_session.OpenCameraView() is not { } view) { _message.Text = "カメラビューを開けません。"; return; }
            var quality = Qualities[_quality.SelectedIndex];
            var exporter = new VideoExporter(_session, view,
                new ExportSettings(path, quality.Width, quality.Height, _info.Checked == true, ffmpeg));
            exporter.Progress += () => _message.Text = $"書き出し中 {exporter.Next} / {exporter.Total}";
            exporter.Finished += message =>
            {
                _exporter = null;
                _export.Text = "確認動画を書き出す";
                _message.Text = message;
            };
            try
            {
                exporter.Start();
                _exporter = exporter;
                _export.Text = "書き出しを中止";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _message.Text = e.Message; }
        }

        // ---- Rhino からの通知 ----

        public void PanelShown(uint documentSerialNumber, ShowPanelReason reason) => SessionManager.SetActive(_session, true);

        /// <summary>タブの切り替えでも呼ばれるので、部品の表示は続ける。</summary>
        public void PanelHidden(uint documentSerialNumber, ShowPanelReason reason) { }

        /// <summary>閉じたら部品を初期位置の表示に戻す。</summary>
        public void PanelClosing(uint documentSerialNumber, bool onCloseDocument)
        {
            _exporter?.Cancel();
            _session.Changed -= OnSessionChanged;
            if (!onCloseDocument) SessionManager.SetActive(_session, false);
        }

        /// <summary>キーの片側の滑らかさを編集する部品。</summary>
        private sealed class HandleEditor
        {
            private static readonly HandleType[] Types = { HandleType.Smooth, HandleType.Stop, HandleType.Linear };
            private readonly DropDown _type = new() { Items = { "なめらかに通過", "減速して止まる", "一定の速さ" } };
            private readonly Slider _strength = new() { MinValue = 0, MaxValue = 100, Width = 90 };
            private readonly Label _text = new() { Width = 44, VerticalAlignment = VerticalAlignment.Center };
            private bool _showing;

            public HandleEditor(string title, Action<HandleType?, double?> edited)
            {
                _type.SelectedIndexChanged += (_, _) => { if (!_showing && _type.SelectedIndex >= 0) edited(Types[_type.SelectedIndex], null); };
                _strength.ValueChanged += (_, _) => { if (!_showing) edited(null, _strength.Value / 100.0); };
                Control = new StackLayout
                {
                    Orientation = Orientation.Horizontal, Spacing = 5, VerticalContentAlignment = VerticalAlignment.Center,
                    Items = { new Label { Text = title }, _type, new Label { Text = "強さ" }, _strength, _text }
                };
            }

            public Control Control { get; }

            public void Clear() => Set(-1, 0, "なし", false, false);

            public void Show(IReadOnlyList<HandleSettings> values)
            {
                var type = values.All(v => v.Type == values[0].Type) ? Array.IndexOf(Types, values[0].Type) : -1;
                var linear = values.All(v => v.Type == HandleType.Linear);
                var strength = (int)Math.Round(values[0].Strength * 100);
                var text = linear ? "–" : values.All(v => v.Strength == values[0].Strength) ? $"{strength}%" : "混在";
                Set(type, strength, text, true, !linear);
            }

            private void Set(int type, int strength, string text, bool enabled, bool strengthEnabled)
            {
                _showing = true;
                try
                {
                    _type.SelectedIndex = type;
                    _strength.Value = strength;
                    _text.Text = text;
                    _type.Enabled = enabled;
                    _strength.Enabled = strengthEnabled;
                }
                finally { _showing = false; }
            }
        }
    }
}
