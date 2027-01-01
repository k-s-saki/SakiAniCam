using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using CameraTimeline.Core;
using CameraTimeline.Session;
using Rhino.Display;
using Rhino.DocObjects;
using Rhino.Geometry;

namespace CameraTimeline.Display
{
    /// <summary>動いた部品とカメラの軌道を描く。ドキュメントは変更しない。</summary>
    internal sealed class TimelineConduit : DisplayConduit
    {
        private static readonly Color PathColor = Color.FromArgb(29, 78, 216);
        private static readonly Color CurrentColor = Color.FromArgb(185, 58, 8);

        private static TimelineSession? SessionFor(DrawEventArgs e)
        {
            var session = SessionManager.Find(e.RhinoDoc);
            return session is { IsActive: true } ? session : null;
        }

        // ---- 部品 ----

        protected override void ObjectCulling(CullObjectEventArgs e)
        {
            if (e.RhinoObject != null && SessionFor(e) is { } session && session.Poses.ContainsKey(e.RhinoObject.Id)) e.CullObject = true;
        }

        protected override void CalculateBoundingBox(CalculateBoundingBoxEventArgs e)
        {
            if (SessionFor(e) is not { } session) return;
            foreach (var (obj, xform) in MovedObjects(session))
                e.IncludeBoundingBox(obj.Geometry.GetBoundingBox(xform));
            if (!ShowsGizmos(session, e)) return;
            foreach (var key in session.Track.Keys)
            {
                e.IncludeBoundingBox(new BoundingBox(new[] { ViewportCamera.ToPoint(key.Pose.Position), ViewportCamera.ToPoint(key.Pose.Target) }));
            }
        }

        protected override void PostDrawObjects(DrawEventArgs e)
        {
            if (SessionFor(e) is not { } session) return;
            foreach (var (obj, xform) in MovedObjects(session)) e.Display.DrawObject(obj, xform);
        }

        private static IEnumerable<(RhinoObject, Transform)> MovedObjects(TimelineSession session)
        {
            foreach (var (id, xform) in session.Poses)
            {
                var obj = session.Doc.Objects.FindId(id);
                if (obj is { Visible: true, IsDeleted: false }) yield return (obj, xform);
            }
        }

        // ---- カメラの軌道 ----

        private static bool ShowsGizmos(TimelineSession session, DrawEventArgs e) =>
            !session.IsCapturing && !session.IsExporting && e.Viewport.Id != session.CameraViewportId;

        protected override void DrawForeground(DrawEventArgs e)
        {
            if (SessionFor(e) is not { } session || !ShowsGizmos(session, e)) return;
            var keys = session.Track.Keys;
            if (keys.Count > 0)
            {
                int first = keys[0].Frame, last = keys[^1].Frame;
                var path = Enumerable.Range(first, last - first + 1).Select(f => ViewportCamera.ToPoint(session.Track.Evaluate(f)!.Value.Position)).ToList();
                if (path.Count > 1) e.Display.DrawPolyline(path, PathColor, 2);
                // 点の間隔が速さを表す。
                for (var i = 0; i < path.Count; i += 5) e.Display.DrawPoint(path[i], PointStyle.RoundSimple, 2, PathColor);
            }
            for (var i = 0; i < keys.Count; i++)
            {
                var selected = keys[i].Id == session.SelectedKeyId;
                var color = selected ? CurrentColor : PathColor;
                var position = ViewportCamera.ToPoint(keys[i].Pose.Position);
                DrawCamera(e.Display, keys[i].Pose, color, 1, 0.14);
                e.Display.DrawPoint(position, PointStyle.RoundSimple, CameraDragHandler.HandleRadius, color);
                e.Display.DrawDot(position, (i + 1).ToString(), color, Color.White);
                if (selected) e.Display.DrawPoint(ViewportCamera.ToPoint(keys[i].Pose.Target), PointStyle.X, CameraDragHandler.HandleRadius, color);
            }
            if (session.CurrentPose is { } pose)
            {
                DrawCamera(e.Display, pose, CurrentColor, 2, 0.2);
                e.Display.DrawDottedLine(ViewportCamera.ToPoint(pose.Position), ViewportCamera.ToPoint(pose.Target), CurrentColor);
            }
        }

        /// <summary>16:9 の画角を四角錐で描く。大きさは注視点までの距離に比例させる。</summary>
        private static void DrawCamera(DisplayPipeline display, CameraPose pose, Color color, int thickness, double scale)
        {
            var axes = CameraMath.GetAxes(pose);
            var depth = (pose.Target - pose.Position).Length * scale;
            double halfWidth = depth * 18 / pose.LensLength, halfHeight = halfWidth * 9 / 16;
            var center = pose.Position + axes.Forward * depth;
            var corners = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }
                .Select(c => ViewportCamera.ToPoint(center + axes.Right * (halfWidth * c.Item1) + axes.Up * (halfHeight * c.Item2))).ToArray();
            var apex = ViewportCamera.ToPoint(pose.Position);
            for (var i = 0; i < 4; i++)
            {
                display.DrawLine(corners[i], corners[(i + 1) % 4], color, thickness);
                display.DrawLine(apex, corners[i], color, thickness);
            }
        }
    }
}
