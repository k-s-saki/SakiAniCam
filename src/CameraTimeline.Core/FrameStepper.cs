using System;
using System.Collections.Generic;
using System.Linq;

namespace CameraTimeline.Core
{
    public static class FrameStepper
    {
        /// <summary>
        /// 目的のフレームを得るために評価すべきフレームを返す。
        /// Restart が true なら、評価の前に状態を初期化する。
        /// </summary>
        public static (bool Restart, IEnumerable<int> Frames) Plan(int? lastEvaluated, int target, bool sequential)
        {
            if (!sequential) return (lastEvaluated == null, new[] { target });
            if (lastEvaluated is { } last && target > last)
                return (false, Enumerable.Range(last + 1, target - last));
            return (true, Enumerable.Range(0, target + 1));
        }

        /// <summary>再生中に表示するフレーム。遅れた分は飛ばす。</summary>
        public static int PlaybackFrame(int startFrame, TimeSpan elapsed, double fps, int lastFrame) =>
            (int)Math.Min(lastFrame, startFrame + Math.Floor(elapsed.TotalSeconds * fps));
    }
}
