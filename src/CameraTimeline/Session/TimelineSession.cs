using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using CameraTimeline.Contracts;
using CameraTimeline.Core;
using Rhino;
using Rhino.Commands;
using Rhino.Display;
using Rhino.Geometry;
using UITimer = Eto.Forms.UITimer;

namespace CameraTimeline.Session
{
    /// <summary>
    /// 1つのドキュメントのタイムラインの状態と操作。UI・描画・書き出しはこのクラスだけを通して操作する。
    /// すべて UI スレッドで呼ぶ。
    /// </summary>
    internal sealed class TimelineSession : IDisposable
    {
        private const double MergeSeconds = 0.6;

        private readonly FrameEvaluator _evaluator = new();
        private readonly UITimer _playTimer = new() { Interval = 1.0 / 60 };
        private readonly UITimer _mergeTimer = new() { Interval = MergeSeconds };
        private readonly Stopwatch _playClock = new();
        private int _playStart;
        private CameraPose? _lastApplied;
        private bool _refreshPending;
        private (TimelineData Before, string Description)? _interactive;

        public TimelineSession(RhinoDoc doc)
        {
            Doc = doc;
            _playTimer.Elapsed += (_, _) => OnPlayTick();
            _mergeTimer.Elapsed += (_, _) => EndInteractive();
        }

        public RhinoDoc Doc { get; }
        public TimelineData Data { get; private set; } = TimelineData.Default;
        public CameraTrack Track => Data.Track;
        public int Frame { get; private set; }
        public Guid? SelectedKeyId { get; private set; }
        public CameraKey? SelectedKey => SelectedKeyId is { } id ? Track.Find(id) : null;

        /// <summary>キーに登録していない構図。時刻を移動すると捨てる。</summary>
        public CameraPose? LivePose { get; private set; }

        /// <summary>現在のカメラ。キーも未登録の構図もなければ null。</summary>
        public CameraPose? CurrentPose => LivePose ?? Track.Evaluate(Frame);

        public bool AutoKey { get; set; }
        public bool IsActive { get; private set; }
        public bool IsPlaying { get; private set; }
        public bool IsExporting { get; private set; }

        /// <summary>画像の取得中。軌道などの補助表示を描かない。</summary>
        public bool IsCapturing { get; set; }

        /// <summary>保存すべき内容があるか。読み込んだだけ、開いただけなら保存しない。</summary>
        public bool HasData => !ReferenceEquals(Data, TimelineData.Default);

        public Guid CameraViewportId { get; private set; }
        public IReadOnlyDictionary<Guid, Transform> Poses => _evaluator.Poses;

        /// <summary>表示を更新すべきとき。</summary>
        public event EventHandler? Changed;

        // ---- 有効化と時刻 ----

        internal void SetActive(bool active)
        {
            if (!active) StopPlay();
            IsActive = active;
            if (active) Evaluate(TimelineMode.Scrub);
            else
            {
                EndInteractive();
                _evaluator.RemoveAll(Doc);
                Doc.Views.Redraw();
            }
        }

        public FrameContext CreateContext(TimelineMode mode) => new(Doc, Frame, Data.Fps, Data.LastFrame, mode);

        public void Seek(int frame)
        {
            if (IsExporting) return;
            StopPlay();
            EndInteractive();
            MoveTo(frame, TimelineMode.Scrub);
        }

        /// <summary>書き出し中の時刻移動。画面の再描画はしない。</summary>
        internal void SeekForExport(int frame) => MoveTo(frame, TimelineMode.Export);

        private void MoveTo(int frame, TimelineMode mode)
        {
            Frame = Math.Clamp(frame, 0, Data.LastFrame);
            LivePose = null;
            if (mode == TimelineMode.Scrub && Track.At(Frame) is { } key) SelectedKeyId = key.Id;
            Evaluate(mode);
        }

        /// <summary>1フレームの処理順: 機構 → カメラ → 通知 → 描画。</summary>
        private void Evaluate(TimelineMode mode)
        {
            if (!IsActive) return;
            _refreshPending = false;
            var context = CreateContext(mode);
            _evaluator.Evaluate(context);
            ApplyCamera();
            TimelineService.Instance.RaiseFrameEvaluated(context);
            Changed?.Invoke(this, EventArgs.Empty);
            if (mode != TimelineMode.Export) Doc.Views.Redraw();
        }

        public void Refresh(bool restart = false)
        {
            if (restart) _evaluator.Reset();
            if (!IsExporting) Evaluate(TimelineMode.Scrub);
        }

        internal void RemoveParticipant(ITimelineParticipant participant)
        {
            _evaluator.Remove(participant, Doc);
            Refresh();
        }

        // ---- 再生 ----

        public void TogglePlay()
        {
            if (IsExporting) return;
            if (IsPlaying) { StopPlay(); Evaluate(TimelineMode.Scrub); return; }
            EndInteractive();
            _playStart = Frame >= Data.LastFrame ? 0 : Frame;
            IsPlaying = true;
            MoveTo(_playStart, TimelineMode.Play);
            _playClock.Restart();
            _playTimer.Start();
        }

        private void StopPlay()
        {
            if (!IsPlaying) return;
            _playTimer.Stop();
            IsPlaying = false;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        private void OnPlayTick()
        {
            if (!IsPlaying) return;
            var frame = FrameStepper.PlaybackFrame(_playStart, _playClock.Elapsed, Data.Fps, Data.LastFrame);
            if (frame != Frame) MoveTo(frame, TimelineMode.Play);
            if (frame >= Data.LastFrame) StopPlay();
        }

        internal void BeginExport()
        {
            StopPlay();
            EndInteractive();
            IsExporting = true;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        internal void EndExport(int returnToFrame)
        {
            IsExporting = IsCapturing = false;
            MoveTo(returnToFrame, TimelineMode.Scrub);
        }

        // ---- カメラビュー ----

        public RhinoView? CameraView => CameraViewportId == Guid.Empty ? null : Doc.Views.Find(CameraViewportId);

        /// <summary>動画に写るビュー。なければ 16:9 のフローティングビューを作る。</summary>
        public RhinoView? OpenCameraView()
        {
            var view = CameraView;
            if (view == null)
            {
                var source = Doc.Views.ActiveView?.ActiveViewport;
                var initial = source is { IsPerspectiveProjection: true } ? ViewportCamera.Read(source) : (CameraPose?)null;
                view = Doc.Views.Add("カメラビュー", DefinedViewportProjection.Perspective, new Rectangle(80, 80, 960, 540), true);
                if (view == null) return null;
                CameraViewportId = view.ActiveViewportID;
                if (initial is { } pose) ViewportCamera.Apply(view.ActiveViewport, pose);
                _lastApplied = ViewportCamera.Read(view.ActiveViewport);
            }
            Doc.Views.ActiveView = view;
            Evaluate(TimelineMode.Scrub);
            return view;
        }

        private void ApplyCamera()
        {
            if (CurrentPose is not { } pose || CameraView is not { } view) return;
            ViewportCamera.Apply(view.ActiveViewport, pose);
            // 丸め誤差を利用者の操作と取り違えないよう、設定後の値を読み直して控える。
            _lastApplied = ViewportCamera.Read(view.ActiveViewport);
        }

        /// <summary>保留した更新を行い、利用者がカメラビューを動かしたかを調べる。</summary>
        internal void OnIdle()
        {
            if (_refreshPending) Evaluate(TimelineMode.Scrub);
            if (IsPlaying || IsExporting || CameraView is not { } view) return;
            var pose = ViewportCamera.Read(view.ActiveViewport);
            if (_lastApplied is { } last && pose.IsCloseTo(last, Doc.ModelAbsoluteTolerance * 0.01)) return;
            _lastApplied = pose;
            SetLivePose(pose);
        }

        /// <summary>数値入力などで構図を変える。</summary>
        public void EditPose(CameraPose pose)
        {
            if (IsExporting) return;
            StopPlay();
            LivePose = pose;
            ApplyCamera();
            SetLivePose(pose);
        }

        private void SetLivePose(CameraPose pose)
        {
            LivePose = pose;
            if (AutoKey)
            {
                SetInteractive(Data.With(Track.Put(Frame, pose)), "自動キー");
                SelectedKeyId = Track.At(Frame)!.Id;
                EndInteractiveLater();
            }
            else
            {
                Changed?.Invoke(this, EventArgs.Empty);
                Doc.Views.Redraw();
            }
        }

        // ---- キーの編集 ----

        public void SelectKey(Guid id)
        {
            if (Track.Find(id) is not { } key) return;
            SelectedKeyId = id;
            Seek(key.Frame);
        }

        public bool PutKey()
        {
            if (IsExporting) return false;
            StopPlay();
            var source = CameraView?.ActiveViewport ?? Doc.Views.ActiveView?.ActiveViewport;
            CameraPose? pose = CurrentPose;
            if (pose == null && source is { IsPerspectiveProjection: true }) pose = ViewportCamera.Read(source);
            if (pose is not { } value) return false;
            Edit(Data.With(Track.Put(Frame, value)), "カメラのキーを打つ");
            SelectedKeyId = Track.At(Frame)!.Id;
            Changed?.Invoke(this, EventArgs.Empty);
            return true;
        }

        public void DeleteSelectedKey()
        {
            if (SelectedKey is not { } key) return;
            Edit(Data.With(Track.Remove(key.Id)), "カメラのキーを削除");
        }

        public void DuplicateSelectedKey()
        {
            if (SelectedKey is not { } key) return;
            var at = Frame == key.Frame ? key.Frame + (int)Math.Round(Data.Fps / 2) : Frame;
            if (Track.MakeCopy(key.Id, at, Data.LastFrame) is not { } copy) return;
            Edit(Data.With(Track.Add(copy)), "カメラのキーを複製");
            SelectKey(copy.Id);
        }

        /// <summary>ドラッグ中にキーの時刻を変える。終わったら EndInteractive を呼ぶ。</summary>
        public void DragKeyTo(Guid id, int frame)
        {
            if (IsExporting) return;
            frame = Math.Clamp(frame, 0, Data.LastFrame);
            var moved = Track.Move(id, frame);
            if (ReferenceEquals(moved, Track)) return;
            Frame = frame;
            SetInteractive(Data.With(moved), "キーの時刻を変更");
        }

        /// <summary>ドラッグやスライダーでキーの内容を変える。</summary>
        public void DragKey(CameraKey key, string description) =>
            SetInteractive(Data.With(Track.Replace(key)), description);

        public void SetRange(double fps, int lastFrame)
        {
            if (IsExporting || (fps == Data.Fps && lastFrame == Data.LastFrame)) return;
            // 範囲外のキーは消さずに残す。
            Edit(Data.With(fps, lastFrame), "タイムラインの範囲を変更");
        }

        // ---- 変更の適用と Undo ----

        /// <summary>ファイルの読み込み中と Undo の処理中に使う。ビューの更新は次の Idle まで遅らせる。</summary>
        internal void Load(TimelineData data)
        {
            _mergeTimer.Stop();
            _interactive = null;
            StoreData(data);
            _refreshPending = true;
        }

        public void Edit(TimelineData next, string description)
        {
            if (IsExporting) return;
            EndInteractive();
            var before = Data;
            SetData(next);
            RecordUndo(before, description);
        }

        /// <summary>連続した操作の途中。Undo には最後に1回だけ記録する。</summary>
        private void SetInteractive(TimelineData next, string description)
        {
            if (IsExporting) return;
            if (_interactive is { } current && current.Description != description) EndInteractive();
            _interactive ??= (Data, description);
            SetData(next);
        }

        public void EndInteractiveLater()
        {
            _mergeTimer.Stop();
            _mergeTimer.Start();
        }

        public void EndInteractive()
        {
            _mergeTimer.Stop();
            if (_interactive is not { } done) return;
            _interactive = null;
            RecordUndo(done.Before, done.Description);
        }

        private void SetData(TimelineData next)
        {
            StoreData(next);
            Evaluate(TimelineMode.Scrub);
        }

        private void StoreData(TimelineData next)
        {
            Data = next;
            LivePose = null;
            Frame = Math.Clamp(Frame, 0, next.LastFrame);
            if (SelectedKey == null) SelectedKeyId = Track.At(Frame)?.Id;
        }

        private void RecordUndo(TimelineData before, string description)
        {
            var record = Doc.BeginUndoRecord(description);
            Doc.AddCustomUndoEvent(description, OnUndo, before);
            if (record > 0) Doc.EndUndoRecord(record);
            Doc.Modified = true;
        }

        /// <summary>Rhino の制約: この中でドキュメントやビューを変更してはいけない。自分のデータだけを差し替える。</summary>
        private static void OnUndo(object? sender, CustomUndoEventArgs e)
        {
            var session = SessionManager.Get(e.Document);
            // 現在の状態を登録しておくと Redo になる。
            e.Document.AddCustomUndoEvent(e.ActionDescription, OnUndo, session.Data);
            session.Load((TimelineData)e.Tag);
        }

        public void Dispose()
        {
            StopPlay();
            _mergeTimer.Stop();
            _interactive = null;
            IsExporting = false;
            IsActive = false;
            _evaluator.RemoveAll(Doc);
            _playTimer.Dispose();
            _mergeTimer.Dispose();
            Closed?.Invoke(this, EventArgs.Empty);
        }

        public event EventHandler? Closed;
    }
}
