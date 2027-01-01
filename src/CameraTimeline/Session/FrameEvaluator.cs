using System;
using System.Collections.Generic;
using CameraTimeline.Contracts;
using CameraTimeline.Core;
using Rhino;
using Rhino.Geometry;

namespace CameraTimeline.Session
{
    /// <summary>登録された機構を評価し、部品の姿勢を集める。再生・シーク・書き出しで共用する。</summary>
    internal sealed class FrameEvaluator : IPoseSink
    {
        private readonly Dictionary<ITimelineParticipant, int> _lastFrames = new();
        private readonly HashSet<ITimelineParticipant> _failed = new();
        private readonly Dictionary<Guid, Transform> _poses = new();

        public IReadOnlyDictionary<Guid, Transform> Poses => _poses;

        public void Evaluate(FrameContext context)
        {
            _poses.Clear();
            foreach (var participant in TimelineService.Instance.Participants)
            {
                if (_failed.Contains(participant)) continue;
                try
                {
                    int? last = _lastFrames.TryGetValue(participant, out var f) ? f : null;
                    var (restart, frames) = FrameStepper.Plan(last, context.Frame, participant.IsSequential);
                    if (restart) participant.Begin(context with { Frame = 0 });
                    foreach (var frame in frames) participant.Evaluate(context with { Frame = frame }, this);
                    _lastFrames[participant] = context.Frame;
                }
                catch (Exception e)
                {
                    // 他プラグインの例外で本体を止めない。再登録するまで呼ばない。
                    _failed.Add(participant);
                    RhinoApp.WriteLine($"カメラタイムライン: 「{participant.Name}」でエラーが起きたため停止しました。{e.Message}");
                }
            }
        }

        void IPoseSink.SetTransform(Guid objectId, Transform fromRestPose) => _poses[objectId] = fromRestPose;

        /// <summary>次の評価を最初からやり直す。</summary>
        public void Reset()
        {
            _lastFrames.Clear();
            _failed.Clear();
        }

        public void Remove(ITimelineParticipant participant, RhinoDoc doc)
        {
            _failed.Remove(participant);
            if (!_lastFrames.Remove(participant)) return;
            try { participant.End(doc); }
            catch (Exception e) { RhinoApp.WriteLine($"カメラタイムライン: 「{participant.Name}」の終了処理でエラー。{e.Message}"); }
        }

        public void RemoveAll(RhinoDoc doc)
        {
            foreach (var participant in new List<ITimelineParticipant>(_lastFrames.Keys)) Remove(participant, doc);
            _failed.Clear();
            _poses.Clear();
        }
    }
}
