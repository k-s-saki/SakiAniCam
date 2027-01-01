using System;
using CameraTimeline.Core;
using CameraTimeline.Session;
using Rhino.Display;
using Rhino.Geometry;
using Rhino.UI;

namespace CameraTimeline.Display
{
    /// <summary>
    /// ビュー上でキーのカメラ位置（丸）と、選択中のキーの注視点（×）をドラッグする。
    /// 透視ビューでは水平に、平行ビューでは画面と平行に動く。Shift で上下だけに動く。
    /// </summary>
    internal sealed class CameraDragHandler : MouseCallback
    {
        public const int HandleRadius = 6;
        private const double PickDistance = 12;

        private sealed record Drag(TimelineSession Session, Guid KeyId, bool IsTarget, Guid ViewportId);
        private Drag? _drag;

        protected override void OnMouseDown(MouseCallbackEventArgs e)
        {
            if (e.MouseButton != MouseButton.Left || e.View == null || Rhino.Commands.Command.InCommand()) return;
            var session = SessionManager.Find(e.View.Document);
            var viewport = e.View.ActiveViewport;
            if (session is not { IsActive: true, IsExporting: false, IsPlaying: false } || viewport.Id == session.CameraViewportId) return;
            if (Pick(session, viewport, e.ViewportPoint) is not { } hit) return;
            session.SelectKey(hit.Key.Id);
            _drag = new Drag(session, hit.Key.Id, hit.IsTarget, viewport.Id);
            e.Cancel = true;
        }

        protected override void OnMouseMove(MouseCallbackEventArgs e)
        {
            if (_drag is not { } drag) return;
            e.Cancel = true;
            if (e.View == null || e.View.ActiveViewportID != drag.ViewportId || drag.Session.Track.Find(drag.KeyId) is not { } key) return;
            var viewport = e.View.ActiveViewport;
            var from = ViewportCamera.ToPoint(drag.IsTarget ? key.Pose.Target : key.Pose.Position);
            if (MoveTo(viewport, from, e.ViewportPoint, e.ShiftKeyDown) is not { } to) return;
            var pose = drag.IsTarget ? key.Pose with { Target = ViewportCamera.ToVec3(to) } : key.Pose with { Position = ViewportCamera.ToVec3(to) };
            if ((pose.Target - pose.Position).Length < drag.Session.Doc.ModelAbsoluteTolerance) return;
            drag.Session.DragKey(key with { Pose = pose }, drag.IsTarget ? "注視点を移動" : "カメラの位置を移動");
        }

        protected override void OnMouseUp(MouseCallbackEventArgs e)
        {
            if (_drag is not { } drag) return;
            _drag = null;
            drag.Session.EndInteractive();
            e.Cancel = true;
        }

        private static (CameraKey Key, bool IsTarget)? Pick(TimelineSession session, RhinoViewport viewport, System.Drawing.Point mouse)
        {
            (CameraKey, bool)? best = null;
            var nearest = PickDistance;
            foreach (var key in session.Track.Keys)
            {
                Check(key, key.Pose.Position, false);
                if (key.Id == session.SelectedKeyId) Check(key, key.Pose.Target, true);
            }
            return best;

            void Check(CameraKey key, Vec3 at, bool isTarget)
            {
                var point = ViewportCamera.ToPoint(at);
                if (!viewport.IsVisible(point)) return;
                var client = viewport.WorldToClient(point);
                var distance = Math.Sqrt(Math.Pow(client.X - mouse.X, 2) + Math.Pow(client.Y - mouse.Y, 2));
                if (distance >= nearest) return;
                (nearest, best) = (distance, (key, isTarget));
            }
        }

        private static Point3d? MoveTo(RhinoViewport viewport, Point3d from, System.Drawing.Point mouse, bool vertical)
        {
            var ray = viewport.ClientToWorld(mouse);
            Vector3d normal;
            if (vertical)
            {
                // Z軸を含み、視線に最も正対する面。
                normal = new Vector3d(viewport.CameraDirection.X, viewport.CameraDirection.Y, 0);
                if (!normal.Unitize()) return null;
            }
            else normal = viewport.IsPerspectiveProjection ? Vector3d.ZAxis : viewport.CameraDirection;

            if (!Rhino.Geometry.Intersect.Intersection.LinePlane(ray, new Plane(from, normal), out var t)) return null;
            // 透視ビューで水平線より上を指すと、交点がカメラの後ろになる。
            if (viewport.IsPerspectiveProjection && (ray.PointAt(t) - viewport.CameraLocation) * viewport.CameraDirection <= 0) return null;
            var to = ray.PointAt(t);
            return vertical ? new Point3d(from.X, from.Y, to.Z) : to;
        }
    }
}
