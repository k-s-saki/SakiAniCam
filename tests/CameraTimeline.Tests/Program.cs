using System;
using System.Linq;
using CameraTimeline.Core;
using SampleCrank;

var failed = 0;

static CameraPose Pose(double x, double roll = 0, double lens = 35) => new(new Vec3(x, -10, 5), new Vec3(x / 2, 0, 0), roll, lens);
static CameraTrack Track(params (int Frame, double X)[] keys) => new(keys.Select(k => CameraKey.Create(k.Frame, Pose(k.X))));
static CameraTrack SetAll(CameraTrack track, int frame, KeySide side, HandleSettings value)
{
    var key = track.At(frame)!;
    var handles = Enum.GetValues<CameraChannel>().Aggregate(key.Handles, (h, c) => h.With(c, h.Get(c).With(side, value)));
    return track.Replace(key with { Handles = handles });
}
static double Velocity(CameraTrack t, double f, Func<CameraPose, double> value) =>
    (value(t.Evaluate(f + 1e-4)!.Value) - value(t.Evaluate(f - 1e-4)!.Value)) / 2e-4;

void Test(string name, Action body)
{
    try { body(); Console.WriteLine($"OK    {name}"); }
    catch (Exception e) { failed++; Console.WriteLine($"FAIL  {name}: {e.Message}"); }
}
static void Near(double expected, double actual, double tolerance = 1e-6)
{
    if (!(Math.Abs(expected - actual) <= tolerance)) throw new Exception($"期待 {expected}、実際 {actual}");
}
static void True(bool condition, string message = "条件を満たさない") { if (!condition) throw new Exception(message); }

Test("キーの時刻ではキーの姿勢になる", () =>
{
    var t = Track((0, 0), (60, 10), (90, 5));
    foreach (var k in t.Keys) True(t.Evaluate(k.Frame)!.Value.IsCloseTo(k.Pose));
});
Test("範囲外は端のキーで止まり、キーがなければ null", () =>
{
    var t = Track((10, 1), (20, 2));
    Near(1, t.Evaluate(0)!.Value.Position.X);
    Near(2, t.Evaluate(99)!.Value.Position.X);
    True(CameraTrack.Empty.Evaluate(0) == null);
});
Test("なめらかに通過: キーの前後で速さが連続", () =>
{
    var t = Track((0, 0), (60, 10), (90, 30), (150, 35));
    Near(Velocity(t, 59.99, p => p.Position.X), Velocity(t, 60.01, p => p.Position.X), 1e-3);
});
Test("減速して止まる: 指定した側だけ速さが0", () =>
{
    var t = SetAll(Track((0, 0), (60, 10), (90, 30)), 60, KeySide.In, new(HandleType.Stop, 0.5));
    Near(0, Velocity(t, 59.999, p => p.Position.X), 1e-3);
    True(Velocity(t, 60.001, p => p.Position.X) > 0.1);
});
Test("一定の速さ: 両端が直線なら等速", () =>
{
    var linear = new HandleSettings(HandleType.Linear, 0.9);
    var t = SetAll(SetAll(Track((0, 0), (60, 12), (90, 5)), 0, KeySide.Out, linear), 60, KeySide.In, linear);
    Near(3, t.Evaluate(15)!.Value.Position.X);
    Near(6, t.Evaluate(30)!.Value.Position.X);
});
Test("項目ごとの指定は他の項目に影響しない", () =>
{
    var t = Track((0, 0), (60, 10), (90, 30));
    var key = t.At(60)!;
    var changed = t.Replace(key with { Handles = key.Handles.With(CameraChannel.Target, key.Handles.Target.With(KeySide.Out, new(HandleType.Stop, 0.33))) });
    Near(t.Evaluate(70)!.Value.Position.X, changed.Evaluate(70)!.Value.Position.X);
    Near(0, Velocity(changed, 60.001, p => p.Target.X), 1e-3);
});
Test("強さ0と1でも途中の値が有限で、時刻が戻らない", () =>
{
    foreach (var type in Enum.GetValues<HandleType>())
    foreach (var s in new[] { 0.0, 1.0 })
    {
        var t = SetAll(SetAll(Track((0, 0), (60, 10)), 0, KeySide.Out, new(type, s)), 60, KeySide.In, new(type, s));
        var last = double.NegativeInfinity;
        for (var f = 0; f <= 60; f++)
        {
            var x = t.Evaluate(f)!.Value.Position.X;
            True(double.IsFinite(x) && x >= last - 1e-9, $"{type} {s} フレーム{f}: {last} → {x}");
            last = x;
        }
    }
});
Test("キーの編集: 更新・移動・複製・削除", () =>
{
    var t = Track((0, 0), (60, 10));
    var id = t.At(60)!.Id;
    var put = t.Put(60, Pose(99));
    True(put.Keys.Count == 2 && put.At(60)!.Id == id, "更新で ID が変わった");
    True(t.Put(30, Pose(1)).Keys.Count == 3);
    True(t.Move(id, 0) == t, "他のキーに重なった");
    True(t.Move(id, 45).At(45)!.Id == id);
    True(t.MakeCopy(id, 60, 180)!.Frame == 61);
    True(t.MakeCopy(id, 60, 60) == null);
    True(t.Remove(id).Keys.Count == 1);
});
Test("傾き: 上方向との変換が往復で一致", () =>
{
    foreach (var roll in new[] { -120.0, -30, 0, 15, 90 })
    {
        var p = Pose(3, roll);
        Near(roll, CameraMath.GetRollDegrees(p.Position, p.Target, CameraMath.GetAxes(p).Up), 1e-9);
    }
    var down = new CameraPose(new Vec3(0, 0, 10), default, 20, 35);
    Near(20, CameraMath.GetRollDegrees(down.Position, down.Target, CameraMath.GetAxes(down).Up), 1e-9);
});
Test("保存と読み込みで内容が一致", () =>
{
    var t = SetAll(Track((0, 0.1), (60, 1.0 / 3)), 60, KeySide.In, new(HandleType.Stop, 0.6));
    var data = TimelineData.FromJson(new TimelineData(23.976, 240, t).ToJson());
    Near(23.976, data.Fps, 0);
    True(data.LastFrame == 240 && data.Track.Keys.SequenceEqual(t.Keys));
});
Test("壊れたデータと新しい版は FormatException", () =>
{
    foreach (var json in new[] { "", "{", "null", "{\"Version\":99,\"Fps\":30,\"LastFrame\":10,\"Keys\":[]}", "{\"Version\":1,\"Fps\":0,\"LastFrame\":10,\"Keys\":[]}", "{\"Version\":1,\"Fps\":30,\"LastFrame\":10,\"Keys\":[null]}" })
    {
        try { TimelineData.FromJson(json); }
        catch (FormatException) { continue; }
        throw new Exception($"例外にならない: {json}");
    }
});
Test("順次評価: 連続なら続きから、戻ると0から", () =>
{
    True(FrameStepper.Plan(null, 2, true) is (true, var a) && a.SequenceEqual(new[] { 0, 1, 2 }));
    True(FrameStepper.Plan(2, 4, true) is (false, var b) && b.SequenceEqual(new[] { 3, 4 }));
    True(FrameStepper.Plan(4, 1, true) is (true, var c) && c.SequenceEqual(new[] { 0, 1 }));
    True(FrameStepper.Plan(4, 1, false) is (false, var d) && d.SequenceEqual(new[] { 1 }));
});
Test("再生: 遅れた分は飛ばし、最後で止まる", () =>
{
    True(FrameStepper.PlaybackFrame(10, TimeSpan.FromSeconds(1), 30, 180) == 40);
    True(FrameStepper.PlaybackFrame(10, TimeSpan.FromSeconds(99), 30, 180) == 180);
});
Test("クランク見本: ロッドの長さが一定", () =>
{
    for (var s = 0.0; s < 4; s += 0.1)
    {
        var c = CrankState.At(s);
        Near(CrankState.RodLength, Math.Sqrt(Math.Pow(c.SliderX - c.PinX, 2) + c.PinZ * c.PinZ), 1e-9);
        Near(c.SliderX, c.PinX + CrankState.RodLength * Math.Cos(c.RodAngle), 1e-9);
        Near(0, c.PinZ + CrankState.RodLength * Math.Sin(c.RodAngle), 1e-9);
    }
});

Console.WriteLine(failed == 0 ? "すべて成功" : $"{failed} 件失敗");
return failed == 0 ? 0 : 1;
