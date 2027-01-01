using System;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("CameraTimeline")]

namespace CameraTimeline.Contracts
{
    /// <summary>
    /// 本体と他プラグインの接続点。プラグインの読み込み順に依存しない。
    /// 両者が同じ CameraTimeline.Contracts.dll を読み込んでいることが前提。
    /// </summary>
    public static class TimelineHub
    {
        /// <summary>本体プラグインの ID。先に読み込むときは PlugIn.LoadPlugIn に渡す。</summary>
        public static readonly Guid PlugInId = new("6f0f3d0e-6b0c-4b57-9a41-2c1f6f8f7a10");

        private static ITimelineService? _service;
        private static Action<ITimelineService>? _waiting;

        /// <summary>本体が読み込まれていなければ null。</summary>
        public static ITimelineService? Service => _service;

        /// <summary>本体が使えるようになったら1回だけ呼ぶ。すでに使えるなら即座に呼ぶ。</summary>
        public static void WhenAvailable(Action<ITimelineService> callback)
        {
            ArgumentNullException.ThrowIfNull(callback);
            if (_service != null) callback(_service);
            else _waiting += callback;
        }

        internal static void Publish(ITimelineService service)
        {
            _service = service;
            var waiting = _waiting;
            _waiting = null;
            waiting?.Invoke(service);
        }
    }
}
