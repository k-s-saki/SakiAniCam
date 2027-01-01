using System;
using System.Collections.Generic;
using CameraTimeline.Contracts;
using Rhino;

namespace CameraTimeline.Session
{
    /// <summary>他プラグインに公開するサービスの実装。</summary>
    internal sealed class TimelineService : ITimelineService
    {
        public static TimelineService Instance { get; } = new();

        private readonly List<ITimelineParticipant> _participants = new();

        private TimelineService() { }

        public int ApiVersion => 1;
        public IReadOnlyList<ITimelineParticipant> Participants => _participants.ToArray();
        public event EventHandler<FrameEvaluatedEventArgs>? FrameEvaluated;

        public IDisposable Register(ITimelineParticipant participant)
        {
            ArgumentNullException.ThrowIfNull(participant);
            if (_participants.Contains(participant)) throw new InvalidOperationException("すでに登録されています。");
            _participants.Add(participant);
            foreach (var session in SessionManager.All) session.Refresh();
            return new Registration(this, participant);
        }

        public FrameContext? GetCurrent(RhinoDoc doc) => SessionManager.Find(doc)?.CreateContext(TimelineMode.Scrub);

        public void Refresh(RhinoDoc doc) => SessionManager.Find(doc)?.Refresh(restart: true);

        internal void RaiseFrameEvaluated(FrameContext context) =>
            FrameEvaluated?.Invoke(this, new FrameEvaluatedEventArgs(context));

        private void Unregister(ITimelineParticipant participant)
        {
            if (!_participants.Remove(participant)) return;
            foreach (var session in SessionManager.All) session.RemoveParticipant(participant);
        }

        private sealed class Registration : IDisposable
        {
            private readonly TimelineService _owner;
            private readonly ITimelineParticipant _participant;
            public Registration(TimelineService owner, ITimelineParticipant participant) => (_owner, _participant) = (owner, participant);
            public void Dispose() => _owner.Unregister(_participant);
        }
    }
}
