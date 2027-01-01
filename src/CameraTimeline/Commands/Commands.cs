using CameraTimeline.Session;
using CameraTimeline.UI;
using Rhino;
using Rhino.Commands;
using Rhino.UI;

namespace CameraTimeline.Commands
{
    /// <summary>タイムラインのパネルを開く。</summary>
    public sealed class CameraTimelineCommand : Command
    {
        public override string EnglishName => "CameraTimeline";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            Panels.OpenPanel(typeof(TimelinePanel).GUID);
            return Result.Success;
        }
    }

    /// <summary>動画に写る 16:9 のビューを開く。</summary>
    public sealed class CameraTimelineViewCommand : Command
    {
        public override string EnglishName => "CameraTimelineView";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            var session = SessionManager.Get(doc);
            SessionManager.SetActive(session, true);
            return session.OpenCameraView() != null ? Result.Success : Result.Failure;
        }
    }

    /// <summary>現在のフレームにキーを打つ。ショートカットに割り当てる用。</summary>
    public sealed class CameraTimelinePutKeyCommand : Command
    {
        public override string EnglishName => "CameraTimelinePutKey";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            if (SessionManager.Get(doc).PutKey()) return Result.Success;
            RhinoApp.WriteLine("透視ビューをアクティブにするか、CameraTimelineView でカメラビューを開いてください。");
            return Result.Failure;
        }
    }
}
