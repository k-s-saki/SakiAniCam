# CameraTimeline

Rhino 8 用プラグイン（C# / RhinoCommon / Eto）。タイムラインにカメラのキーを打ち、機構の動きと同期した確認動画を作る。最後の段階で Blender へ出力し、Blender 側で仕上げる。

- 仕様と決定事項: `docs/PLAN.md`
- 作業の順番と現在の状態: `docs/TODO.md`（作業を終えたら更新する）
- 画面の見本: `docs/mockup/`

利用者との会話、UI の文言、コメントは日本語。

## 現在の状態

ひな形。**本物の RhinoCommon でのビルドと、Rhino 上での動作は一度も確認していない。** 最初に `docs/TODO.md` の段階0を行う。

## コマンド

```
dotnet build CameraTimeline.sln            # 出力: artifacts/Debug/
dotnet run --project tests/CameraTimeline.Tests   # Rhino なしで動く計算のテスト
```

Rhino が `.rhp` を読み込んでいる間は上書きできない。ビルド前に Rhino を閉じる。

Rhino への登録は初回だけ。`artifacts/Debug/CameraTimeline.rhp` と `SampleCrank.rhp` を Rhino のウィンドウへドラッグする。

| Rhino のコマンド | 内容 |
|---|---|
| `CameraTimeline` | パネルを開く（開いている間だけ機構と軌道を表示） |
| `CameraTimelineView` | 動画に写る 16:9 のビューを開く |
| `CameraTimelinePutKey` | 現在のフレームにキーを打つ |
| `SampleCrank` | 見本のクランク機構を原点に作る |

Rhino の画面操作は自動で確認できない。動作確認が必要なときは、手順と期待する結果を利用者に示して頼む。確認していないことを「動いた」と書かない。

## 構成

| 場所 | 役割 | 依存してよいもの |
|---|---|---|
| `src/CameraTimeline.Contracts` | 他プラグイン向けの公開 API | RhinoCommon |
| `src/CameraTimeline.Core` | キー、補間、保存形式、フレームの計算 | なし（Rhino も UI も不可） |
| `src/CameraTimeline` | 本体 `.rhp` | 上の2つ |
| `samples/SampleCrank` | 連携の見本 `.rhp` | Contracts だけ |
| `tests/CameraTimeline.Tests` | Core のテスト。外部パッケージなし | Core |

本体の中心は `Session/TimelineSession.cs`。ドキュメントごとに1つあり、UI・描画・書き出しは必ずこれを通して状態を変える。

1フレームの処理順（`TimelineSession.Evaluate`）: 機構 → カメラ → 通知 → 描画。再生・シーク・書き出しで共用する。

## 守ること

- 時刻は「フレーム番号 ÷ fps」で決める。実時計を使うのは、再生中に表示するフレームを選ぶときだけ。
- 部品の姿勢は初期位置からの絶対変換。`DisplayConduit` で描き、ドキュメントのオブジェクトは動かさない。
- `Contracts` の既存の型とメンバーは変更しない。追加は `ITimelineService2` のような新しい型で行う。`AssemblyVersion` は 1.0.0.0 のまま。
- Undo の処理（`OnUndo`）と `ReadDocument` の中で、ドキュメントやビューを変更しない（Rhino の制約）。データだけ差し替え、表示は次の Idle で更新する。
- ビルドは Rhino 8 向けの `net8.0` 1種類。Rhino 9 専用の API は使わない。`RhinoCommonVersion` を上げると、それより古い Rhino 8 で読み込めなくなる。
- `TimelineData` と `CameraTrack` は不変。変更は `Edit`（1回の操作）か `SetInteractive` → `EndInteractive`（ドラッグなど、Undo は1回分）で行う。
- 保存形式を変えるときは `TimelineData.CurrentVersion` を上げ、旧版を読めるようにする。
- プラグイン ID とパネルの Guid は変更しない。
- メッセージ表示は `Rhino.UI.Dialogs` を使う（パネルは Eto のウィンドウを親に持たない）。
