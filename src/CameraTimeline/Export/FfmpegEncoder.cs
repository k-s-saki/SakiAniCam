using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CameraTimeline.Export
{
    /// <summary>利用者が用意した FFmpeg を別プロセスで呼ぶ。FFmpeg 自体は同梱しない。</summary>
    internal static class FfmpegEncoder
    {
        private const string SettingKey = "FfmpegPath";

        public static string? FindPath()
        {
            var saved = CameraTimelinePlugIn.Instance.Settings.GetString(SettingKey, "");
            if (File.Exists(saved)) return saved;
            var name = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
            return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
                .Where(Path.IsPathRooted).Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
        }

        public static void SavePath(string path) => CameraTimelinePlugIn.Instance.Settings.SetString(SettingKey, path);

        /// <param name="completed">成功なら null、失敗なら理由。別スレッドから呼ばれる。</param>
        public static void Run(string ffmpeg, string frameFolder, double fps, int frameCount, string output, Action<string?> completed)
        {
            var info = new ProcessStartInfo(ffmpeg) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true };
            foreach (var argument in new[]
            {
                "-y", "-hide_banner", "-loglevel", "error", "-nostdin",
                "-framerate", fps.ToString("R", CultureInfo.InvariantCulture), "-start_number", "0",
                "-i", Path.Combine(frameFolder, "frame_%06d.png"),
                // 以前の長い書き出しの残りが混ざらないよう、枚数を指定する。
                "-frames:v", frameCount.ToString(CultureInfo.InvariantCulture),
                "-c:v", "libx264", "-crf", "18", "-pix_fmt", "yuv420p", "-movflags", "+faststart", output
            }) info.ArgumentList.Add(argument);

            System.Threading.Tasks.Task.Run(() =>
            {
                try
                {
                    using var process = Process.Start(info)!;
                    var error = process.StandardError.ReadToEnd();
                    process.WaitForExit();
                    completed(process.ExitCode == 0 ? null : error.Trim());
                }
                catch (Exception e) { completed(e.Message); }
            });
        }
    }
}
