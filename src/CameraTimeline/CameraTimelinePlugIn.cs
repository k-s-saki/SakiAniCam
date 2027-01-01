using System;
using System.Runtime.InteropServices;
using CameraTimeline.Contracts;
using CameraTimeline.Core;
using CameraTimeline.Display;
using CameraTimeline.Session;
using CameraTimeline.UI;
using Rhino;
using Rhino.FileIO;
using Rhino.PlugIns;
using Rhino.UI;

// TimelineHub.PlugInId と同じ値にする。公開後は変更しない（3dm 内のデータと結び付いている）。
[assembly: Guid("6f0f3d0e-6b0c-4b57-9a41-2c1f6f8f7a10")]
[assembly: PlugInDescription(DescriptionType.Organization, "CameraTimeline")]

namespace CameraTimeline
{
    public sealed class CameraTimelinePlugIn : PlugIn
    {
        private const int ChunkMajor = 1, ChunkMinor = 0;
        private TimelineConduit? _conduit;
        private CameraDragHandler? _dragHandler;

        public CameraTimelinePlugIn() => Instance = this;

        public static CameraTimelinePlugIn Instance { get; private set; } = null!;

        protected override LoadReturnCode OnLoad(ref string errorMessage)
        {
            using (var stream = GetType().Assembly.GetManifestResourceStream("CameraTimeline.panel.ico")!)
                Panels.RegisterPanel(this, typeof(TimelinePanel), "カメラタイムライン", new System.Drawing.Icon(stream), PanelType.PerDoc);

            _conduit = new TimelineConduit();
            _dragHandler = new CameraDragHandler();
            SessionManager.ActiveChanged += OnActiveChanged;
            RhinoApp.Idle += OnIdle;
            RhinoDoc.CloseDocument += OnCloseDocument;
            TimelineHub.Publish(TimelineService.Instance);
            return LoadReturnCode.Success;
        }

        protected override void OnShutdown()
        {
            RhinoApp.Idle -= OnIdle;
            RhinoDoc.CloseDocument -= OnCloseDocument;
            SessionManager.ActiveChanged -= OnActiveChanged;
            SessionManager.CloseAll();
            base.OnShutdown();
        }

        private void OnActiveChanged(object? sender, EventArgs e)
        {
            var active = SessionManager.AnyActive;
            _conduit!.Enabled = active;
            _dragHandler!.Enabled = active;
        }

        private static void OnIdle(object? sender, EventArgs e) => SessionManager.OnIdle();

        private static void OnCloseDocument(object? sender, DocumentEventArgs e) => SessionManager.Close(e.Document);

        protected override bool ShouldCallWriteDocument(FileWriteOptions options) =>
            !options.WriteSelectedObjectsOnly && SessionManager.AnyData;

        protected override void WriteDocument(RhinoDoc doc, BinaryArchiveWriter archive, FileWriteOptions options)
        {
            archive.Write3dmChunkVersion(ChunkMajor, ChunkMinor);
            archive.WriteString(SessionManager.Get(doc).Data.ToJson());
        }

        protected override void ReadDocument(RhinoDoc doc, BinaryArchiveReader archive, FileReadOptions options)
        {
            archive.Read3dmChunkVersion(out var major, out _);
            if (major != ChunkMajor)
            {
                RhinoApp.WriteLine("カメラタイムライン: 新しい版で保存されたデータのため、読み込みませんでした。");
                return;
            }
            var json = archive.ReadString();
            // 他のファイルを取り込んだときは、今のタイムラインを上書きしない。
            if (options.ImportMode || options.ImportReferenceMode) return;
            try { SessionManager.Get(doc).Load(TimelineData.FromJson(json)); }
            catch (FormatException e) { RhinoApp.WriteLine($"カメラタイムライン: {e.Message}"); }
        }
    }
}
