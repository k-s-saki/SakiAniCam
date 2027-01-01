using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CameraTimeline.Core
{
    /// <summary>3dm に保存する内容。不変。Undo では丸ごと差し替える。</summary>
    public sealed class TimelineData
    {
        public const int CurrentVersion = 1;
        public static TimelineData Default { get; } = new(30, 180, CameraTrack.Empty);

        public TimelineData(double fps, int lastFrame, CameraTrack track)
        {
            if (!(fps > 0) || double.IsInfinity(fps)) throw new ArgumentOutOfRangeException(nameof(fps));
            if (lastFrame < 1) throw new ArgumentOutOfRangeException(nameof(lastFrame));
            (Fps, LastFrame, Track) = (fps, lastFrame, track);
        }

        public double Fps { get; }
        public int LastFrame { get; }
        public CameraTrack Track { get; }

        public TimelineData With(CameraTrack track) => new(Fps, LastFrame, track);
        public TimelineData With(double fps, int lastFrame) => new(fps, lastFrame, Track);

        private sealed record FileFormat(int Version, double Fps, int LastFrame, IReadOnlyList<CameraKey> Keys);

        private static readonly JsonSerializerOptions Options = new() { Converters = { new JsonStringEnumConverter() } };

        public string ToJson() =>
            JsonSerializer.Serialize(new FileFormat(CurrentVersion, Fps, LastFrame, Track.Keys), Options);

        /// <exception cref="FormatException">壊れている、または新しい版で保存された内容。</exception>
        public static TimelineData FromJson(string json)
        {
            try
            {
                var file = JsonSerializer.Deserialize<FileFormat>(json, Options)
                    ?? throw new FormatException("タイムラインのデータが空です。");
                if (file.Version > CurrentVersion)
                    throw new FormatException($"新しい版（{file.Version}）で保存されたタイムラインです。");
                return new TimelineData(file.Fps, file.LastFrame, new CameraTrack(file.Keys ?? Array.Empty<CameraKey>()));
            }
            catch (Exception e) when (e is JsonException or ArgumentException or NullReferenceException)
            {
                throw new FormatException("タイムラインのデータを読み取れません。", e);
            }
        }
    }
}
