using System;
using System.Collections.Generic;
using System.Linq;
using Rhino;

namespace CameraTimeline.Session
{
    /// <summary>ドキュメントごとの TimelineSession を管理する。</summary>
    internal static class SessionManager
    {
        private static readonly Dictionary<uint, TimelineSession> Sessions = new();

        public static event EventHandler? ActiveChanged;

        public static bool AnyActive => Sessions.Values.Any(s => s.IsActive);
        public static bool AnyData => Sessions.Values.Any(s => s.HasData);
        public static IReadOnlyList<TimelineSession> All => Sessions.Values.ToList();

        public static TimelineSession Get(RhinoDoc doc)
        {
            if (Sessions.TryGetValue(doc.RuntimeSerialNumber, out var session)) return session;
            return Sessions[doc.RuntimeSerialNumber] = new TimelineSession(doc);
        }

        /// <summary>なければ作らずに null を返す。描画など頻繁に呼ばれる場所用。</summary>
        public static TimelineSession? Find(RhinoDoc? doc) =>
            doc != null && Sessions.TryGetValue(doc.RuntimeSerialNumber, out var session) ? session : null;

        public static void SetActive(TimelineSession session, bool active)
        {
            if (session.IsActive == active) return;
            session.SetActive(active);
            ActiveChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void OnIdle()
        {
            foreach (var session in All)
                if (session.IsActive) session.OnIdle();
        }

        public static void Close(RhinoDoc doc)
        {
            if (!Sessions.Remove(doc.RuntimeSerialNumber, out var session)) return;
            session.Dispose();
            ActiveChanged?.Invoke(null, EventArgs.Empty);
        }

        public static void CloseAll()
        {
            foreach (var session in All) Close(session.Doc);
        }
    }
}
