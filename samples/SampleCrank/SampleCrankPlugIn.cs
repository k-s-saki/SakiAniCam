using System;
using System.Linq;
using System.Runtime.InteropServices;
using CameraTimeline.Contracts;
using Rhino;
using Rhino.Commands;
using Rhino.DocObjects;
using Rhino.Geometry;
using Rhino.PlugIns;

[assembly: Guid("b8e6a1f4-0a5e-4f5d-8c1b-7d2a9e4c5b36")]
[assembly: PlugInDescription(DescriptionType.Organization, "CameraTimeline sample")]

namespace SampleCrank
{
    /// <summary>
    /// 他プラグインが時刻を受け取って機構を動かす見本。
    /// 参照するのは CameraTimeline.Contracts だけで、本体には依存しない。
    /// </summary>
    public sealed class SampleCrankPlugIn : PlugIn
    {
        private IDisposable? _registration;

        // 保存済みのモデルを開いたときにも動くよう、起動時に読み込む。
        public override PlugInLoadTime LoadTime => PlugInLoadTime.AtStartup;

        protected override LoadReturnCode OnLoad(ref string errorMessage)
        {
            // 本体がまだ読み込まれていなければ、読み込まれたときに登録される。
            TimelineHub.WhenAvailable(service => _registration = service.Register(new CrankParticipant()));
            return LoadReturnCode.Success;
        }

        protected override void OnShutdown()
        {
            _registration?.Dispose();
            base.OnShutdown();
        }
    }

    internal sealed class CrankParticipant : ITimelineParticipant
    {
        public const string RoleKey = "SampleCrank.Role";

        public string Name => "クランク見本";
        public bool IsSequential => false;
        public void Begin(FrameContext context) { }
        public void End(RhinoDoc doc) { }

        /// <summary>見つからないとき、FindByUserString は null を返す。</summary>
        public static RhinoObject[] FindParts(RhinoDoc doc) =>
            doc.Objects.FindByUserString(RoleKey, "*", true) ?? Array.Empty<RhinoObject>();

        public void Evaluate(FrameContext context, IPoseSink poses)
        {
            CrankState rest = CrankState.At(0), now = CrankState.At(context.Time);
            var yAxis = Vector3d.YAxis;
            // XZ 平面の正の回転は、Y軸まわりでは逆向きになる。
            var crank = Transform.Rotation(-now.CrankAngle, yAxis, Point3d.Origin);
            var rod = Transform.Translation(now.PinX - rest.PinX, 0, now.PinZ - rest.PinZ)
                * Transform.Rotation(-now.RodAngle, yAxis, new Point3d(rest.PinX, 0, rest.PinZ));
            var slider = Transform.Translation(now.SliderX - rest.SliderX, 0, 0);

            foreach (var obj in FindParts(context.Doc))
            {
                switch (obj.Attributes.GetUserString(RoleKey))
                {
                    case "crank": poses.SetTransform(obj.Id, crank); break;
                    case "rod": poses.SetTransform(obj.Id, rod); break;
                    case "slider": poses.SetTransform(obj.Id, slider); break;
                }
            }
        }
    }

    /// <summary>原点にクランク機構のモデルを作る。</summary>
    public sealed class SampleCrankCommand : Command
    {
        public override string EnglishName => "SampleCrank";

        protected override Result RunCommand(RhinoDoc doc, RunMode mode)
        {
            if (CrankParticipant.FindParts(doc).Any())
            {
                RhinoApp.WriteLine("クランク見本はすでにあります。");
                return Result.Nothing;
            }
            PlugIn.LoadPlugIn(TimelineHub.PlugInId);

            var rest = CrankState.At(0);
            Brep Cylinder(double x, double radius, double y, double height) => new Cylinder(
                new Circle(new Plane(new Point3d(x, y, 0), Vector3d.YAxis), radius), height).ToBrep(true, true);
            Brep Box(double x0, double x1, double y0, double y1, double z0, double z1) =>
                new Box(Plane.WorldXY, new Interval(x0, x1), new Interval(y0, y1), new Interval(z0, z1)).ToBrep();

            Add(Cylinder(0, CrankState.Radius + 4, 1, 4), "crank");
            Add(Cylinder(rest.PinX, 2, -4, 5), "crank");
            Add(Box(rest.PinX, rest.SliderX, -3, 0, -1.5, 1.5), "rod");
            Add(Box(rest.SliderX - 5, rest.SliderX + 5, -5, 5, -4, 4), "slider");
            doc.Objects.AddBrep(Box(CrankState.RodLength - 18, CrankState.RodLength + 18, -5, 5, -8, -4));

            TimelineHub.Service?.Refresh(doc);
            doc.Views.Redraw();
            return Result.Success;

            void Add(Brep brep, string role)
            {
                var attributes = doc.CreateDefaultAttributes();
                attributes.Name = role;
                attributes.SetUserString(CrankParticipant.RoleKey, role);
                doc.Objects.AddBrep(brep, attributes);
            }
        }
    }
}
