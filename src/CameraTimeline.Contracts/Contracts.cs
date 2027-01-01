using System;
using Rhino;
using Rhino.Geometry;

namespace CameraTimeline.Contracts
{
    /// <summary>フレームを評価する理由。</summary>
    public enum TimelineMode
    {
        /// <summary>時刻の移動。同じ時刻や過去の時刻でも呼ばれる。</summary>
        Scrub,
        /// <summary>再生。処理が遅れるとフレームは飛ぶ。</summary>
        Play,
        /// <summary>動画の書き出し。全フレームが順番に呼ばれる。</summary>
        Export
    }

    /// <summary>1フレーム分の時刻情報。時刻は実時計ではなくフレーム番号から決まる。</summary>
    public readonly record struct FrameContext(
        RhinoDoc Doc, int Frame, double Fps, int LastFrame, TimelineMode Mode)
    {
        /// <summary>秒。</summary>
        public double Time => Frame / Fps;

        /// <summary>1フレームの長さ（秒）。フレーム0では0。</summary>
        public double DeltaTime => Frame == 0 ? 0.0 : 1.0 / Fps;
    }

    /// <summary>部品の姿勢の受け取り口。</summary>
    public interface IPoseSink
    {
        /// <summary>
        /// 部品の姿勢を設定する。変換は前フレームからの差分ではなく、
        /// ドキュメントに保存されている位置（初期位置）からの絶対変換で渡す。
        /// </summary>
        void SetTransform(Guid objectId, Transform fromRestPose);
    }

    /// <summary>時刻に合わせて部品を動かすプラグインが実装する。すべて UI スレッドで呼ばれる。</summary>
    public interface ITimelineParticipant
    {
        /// <summary>タイムラインに表示する名前。</summary>
        string Name { get; }

        /// <summary>
        /// 前フレームの状態に依存するなら true。時刻が連続しないとき、本体が Begin を呼び、
        /// フレーム0から順に評価し直す。リンクやカムのように時刻だけで決まるなら false。
        /// </summary>
        bool IsSequential { get; }

        /// <summary>評価の開始。状態を初期化する。</summary>
        void Begin(FrameContext context);

        /// <summary>指定フレームの姿勢を計算する。ドキュメントは変更しない。</summary>
        void Evaluate(FrameContext context, IPoseSink poses);

        /// <summary>登録解除またはドキュメントを閉じるとき。</summary>
        void End(RhinoDoc doc);
    }

    public sealed class FrameEvaluatedEventArgs : EventArgs
    {
        public FrameEvaluatedEventArgs(FrameContext context) => Context = context;
        public FrameContext Context { get; }
    }

    /// <summary>タイムライン本体が提供するサービス。</summary>
    public interface ITimelineService
    {
        int ApiVersion { get; }

        /// <summary>機構を登録する。戻り値を Dispose すると解除される。</summary>
        IDisposable Register(ITimelineParticipant participant);

        /// <summary>そのドキュメントの現在時刻。タイムラインが未使用なら null。</summary>
        FrameContext? GetCurrent(RhinoDoc doc);

        /// <summary>機構側の設定が変わったとき、現在のフレームを評価し直す。</summary>
        void Refresh(RhinoDoc doc);

        /// <summary>全機構の評価後に発生する。時刻の表示など、読み取り用途向け。</summary>
        event EventHandler<FrameEvaluatedEventArgs>? FrameEvaluated;
    }
}
