# 現行のiPad計測・保存仕様（2026-12-19）

以下が現行仕様です。後半の「従来の実装資料」は改修前の説明・検証履歴で、共有方式や旧マーカー操作の説明は現行動作を表しません。

## 操作

設定で本体番号を確認してセンサーを登録し、受信を確認してスタートします。計測画面は「波形 / マーカー」で切り替えます。マーカー領域の左半分は左前、右半分は右前です。pointer-down時に1件だけ `hoof_contact_manual_observer` を記録します。離す・ドラッグ・長押し・キーボードSubmitでは追加しません。左右件数・最終側・緑色の短い点灯で受付を表示します。マーカーは観察者の反応時間を含み、実測接地・自動検出ではありません。

スタートとストップは別ボタンです。停止で保存待ちとなり、常歩／速歩／駈歩／混合／ボツを選び「本体に保存」、または「保存しない」で今回だけ破棄します。ラベル未選択では保存不可、保存待ち中は次の開始不可です。受信停止などによる中断も保存待ちになります。書込エラー時の仮ファイルは保持しますが、破損した記録の正常保存扱いはしません。

保存先は `Application.persistentDataPath` 直下。iOSではアプリのDocumentsで、「ファイル → このiPad内 → Horse IMU Recorder」に公開する設定が既存の `BuildApp.Configure` にあります（`UIFileSharingEnabled` と `LSSupportsOpeningDocumentsInPlace`）。共有シートは呼びません。名称は開始時の端末ローカル日時から `20261223_080530_速歩.csv`、重複は `_1` などで回避します。端末が日本時間なら日本時間の名称です。タイムゾーン変更とは独立に、開始時のオフセット付き日時をCSVに残します。

仮データは `Recordings/<開始UTC_ID>/measurement.tmp` と診断用ファイルへ逐次保存し、約0.5秒ごとにFlushします。保存成功後または破棄時に、その計測の仮ディレクトリのみ削除します。OS強制終了からの自動復旧画面は未実装です。残った仮ファイルは削除せず保持します。

## 本体番号とSDK識別子

| 本体番号 | 固定表示名 | 装着位置 |
|---|---|---|
|2FD21|右前|右前脚固定|
|2D6D3|左前|左前脚固定|
|2D44C|右後|右後脚固定|
|2E769|左後|左後脚固定|
|3047A|オレンジ|計測ごとに選択|
|2F0C9|ティール|計測ごとに選択|

装着位置の選択肢は右前脚・左前脚・右後脚・左後脚・手持ち・未使用・その他。各センサーに管／繋などの自由記入欄があります。未使用は装着設定で、接続解除とは別です。

**識別上の確認事項**：同梱SDKの `Device` にあるのは `Address` と `Name` です。ネイティブコールバックはAddressとNameを別フィールドで返しますが、本体5桁番号がどちらにどう含まれるかの保証は同梱資料にありません。Address末尾やスキャン順から推測するコードはありません。初回は番号ごとの登録画面で、対象本体のみを起動するなどしてName・Addressを確認して登録してください。登録した番号→AddressはPlayerPrefsに保存し、再スキャン・再接続で復元します。初回の物理本体とSDK IDの照合は実機で必要です。誤登録時は待機中に正しい機器を再登録してください。

## 軽量CSV v2.0

正式保存は、ヘッダー、1件のMETA行、受信・入力順のSAMPLE／MARKER行です。計測中の仮ファイルは固定16列で逐次保存し、各列に非空の値が現れたかを記録します。保存時は仮ファイルを1レコードずつ読み、全レコードで空欄の列を省いた正式CSVを作ります。数値の0・0.0・falseは空欄扱いしません。SAMPLE／MARKERの数値文字列・順序・時刻は変更しません。

最大の列構成（サンプルと左右マーカーがある場合）：

```csv
Record_Type,Row_Index,Sensor_Number,Sensor_Timestamp_Raw,Receive_Timestamp_s,Acc_X,Acc_Y,Acc_Z,Qx,Qy,Qz,Qw,Marker_ID,Marker_Side,Marker_Source,Session_Config_JSON
```

| 列 | 意味 |
|---|---|
|Record_Type|META / SAMPLE / MARKER|
|Row_Index|METAは0、SAMPLEとMARKER共通のアプリ内書込連番。SDKパケット番号ではない|
|Sensor_Number|短い本体番号。META内の対応表に結合するキー|
|Sensor_Timestamp_Raw|SDKのlong（Int64）生時刻。単位は未確認で、秒換算しない|
|Receive_Timestamp_s|SAMPLEはコールバック入口、MARKERはpointer-downの、同じStopwatch原点からの経過秒|
|Acc_X / Acc_Y / Acc_Z|SDKから受け取ったfloat値。単位・物理軸は未確認|
|Qx / Qy / Qz / Qw|SDK補正済みUnityクォータニオン。無次元|
|Marker_ID / Marker_Side / Marker_Source|計測内マーカーID、左前／右前、hoof_contact_manual_observer|
|Session_Config_JSON|META行にのみ設定JSONを格納。他の行は空欄|

マーカー0件ならMarker_ID／Side／Sourceを省略します。サンプル0件ならセンサー値の列も省略します。データ0件の計測もMETAは残ります。各ファイル内で列数は統一されますが、ファイルごとに列構成が異なるため、列名で読んでください。META／MARKERをセンサーサンプルとして集計しないでください。

### METAの例（JSONセルの抜粋）

以下は説明用の抜粋です。実際のCSV例は容量試験を実行すると `Builds/CsvValidation/after.csv` に生成されます。

```json
{
  "CSV_Format_Version": "2.0",
  "Session_ID": "計測ごとのGUID",
  "Session_Start_ISO8601": "2026-12-23T08:05:30.0000000+09:00",
  "Session_Start_UTC": "2026-12-22T23:05:30.0000000Z",
  "Save_Label": "速歩",
  "Clock": {
    "Source": "System.Diagnostics.Stopwatch",
    "Frequency_Hz": 10000000,
    "Origin_Ticks": 1234567890
  },
  "Sensor_Timestamp_Unit": "unverified; raw SDK Int64 retained unchanged",
  "SDK_Angular_Velocity_Acquired": false,
  "SDK_Angular_Velocity_Status": "not exposed by SDK 1.0.0",
  "Measurement": {
    "horseId": "Horse01",
    "ground": "砂馬場",
    "appName": "Horse IMU Recorder",
    "sensorAssignments": [
      {
        "sensorNumber": "3047A",
        "sdkSensorId": "端末で確認・登録したSDK Address",
        "sdkDeviceName": "SDK Device.Name",
        "displayName": "オレンジ",
        "mountPosition": "未使用",
        "mountDetail": "",
        "connectedAtStart": true
      }
    ]
  }
}
```

時計周波数・原点は実行環境で取得します。METAには上記に加え、全6台の対応表、実験条件（試行番号・歩様・備考・装着方向・騎乗条件など）、アプリ版・Unity・SDK・端末・OS、加速度とクォータニオンの単位・座標変換・取得元、時刻の計算式、終了理由・完了状態を保存します。設定は開始時のスナップショットで、保存ラベルだけを保存確定時に反映します。設定中の歩様 `gait` と、保存時の `Save_Label` は別項目です。

### 削除・移動した情報と精度

- Session_ID、開始日時、長いSDK ID、脚名、表示名、詳細装着位置、端末・計測条件はMETAへ移動しました。
- 未取得のSensor_Sequence、Sensor_Timestamp_s、Gyro_X/Y/Z/Resultant、再計算可能なAcc_Resultant、重複するSample_IndexとReceive_Monotonic_Ticksは正式CSVから削除しました。診断用のSample_Indexは内部の直前サンプル参照に使用しますが、正式CSVへは出しません。
- `Recording.cs` の推定角速度計算・前回姿勢辞書・推定XYZ・専用取得元／座標列を削除しました。アプリは角速度を計算しません。SDK 1.0.0のSensorData／NativePluginReceiverには実測角速度の公開値がなく、その事実をMETAに記録します。角速度保存のON／OFF設定は既存UIにありません。
- SDK公開のAccelerationとRotationには追加の平滑化・丸め・間引き・周波数変更を行いません。floatと経過秒は従来と同じInvariantCultureのR書式、long生時刻は整数文字列です。保存確定では再度数値変換せず、その文字列を転記します。
- 「未使用」は装着位置の文字列です。オレンジ／ティールを含め、受信した割当済みセンサーのデータを保存します。不要なセンサーは接続解除してください。途中切断時も取得済み行は保持します。
- UTF-8 BOM、CSVの引用符エスケープを維持し、日本語・カンマ・引用符・改行を含むJSONを標準CSVパーサーで読めます。`Tools/analyze.py` はMETAを読み、Sensor_Numberで集計します。列順変更と旧CSVにも対応します。

正式保存は同一フォルダーの一意な作業ファイルへストリーム出力し、完了後に上書きしない移動で公開します。失敗時に元のmeasurement.tmpは削除しません。次の保存操作で再試行できます。既存の診断用samples.csv／events.csv／event_sensor_refs.csvなどは計測用の仮ディレクトリ内だけに保持し、正式CSVへの保存・破棄が完了すると従来どおり削除します。

## 今回の検証

- `sh Tests/run.sh`：C#保存テストとPython標準csv／jsonによる検証が成功。META1件、全空欄列の省略、0の保持、日本語・改行・引用符、float往復精度、Int64両端付近の生時刻、マーカー左右・時刻、未使用表記のサンプル保持、別計測ID・キュー分離、ボツの保存、同名回避、保存失敗・途中出力失敗と再試行、12万サンプル＋1000マーカーの並行保存を検証しています。
- `sh Tests/run-csv-benchmark.sh <改修前のRecording.cs>`：同じ合成入力（9.2秒・5,582サンプル・8マーカー）を新旧の実書込処理に渡しました。**15,011,216 → 551,411バイト（96.33%削減）、36 → 16列**。主要15列の文字列と行順が完全一致し、6台すべてのサンプルを保持（オレンジ／ティール各930件）。結果は `Builds/CsvValidation/report.json`。参考実測CSVは作業フォルダーになかったため、ご提示の11.45 MBそのものとの比較ではありません。引数なしでは新形式のみ生成します。
- Unity 6の実アセンブリを参照してアプリ／SDK／Editor補助／更新したUIテストをC#コンパイルし、エラー0件、既存の非推奨API警告3件でした。
- `sh Tests/run-measurement-ui.sh`：実際の受信コールバックを使った未使用センサーの保存、左右pointer-down・移動・pointer-up、停止・破棄・保存待ち・回転配置のテストを用意しました。ただし今回もUnity起動がライセンスクライアント接続で止まり、中断したため実行未完了です。旧 `run-ui.sh` は旧3マーカーUI向けの履歴テストです。
- 実機がないため、iPadでの新CSVのFiles表示、保存失敗と再試行、連続スタート→ストップ→保存、実際のタッチ・長押し・タブ切替・回転、Bluetooth切断前の行の保持、長時間取得時の性能は実機確認が必要です。

---

# 従来の実装資料（改修前の履歴）

# 馬の運動計測用 mocopi レコーダー

既存の両足首用Unityアプリを、馬の四肢の運動リズム調査用に変更しました。接地検出・フィルタ・音楽生成は含みません。コードの互換性のためフォルダとnamespaceは `AnkleRecorder` を維持しています。

## VS CodeでC#ファイルを読み込めない場合

2026年12月3日のログでは、C#拡張機能が `dotnet` を起動できず、`RecorderApp.UI.cs` などの解析に失敗していました。.NET SDK本体はインストール済みでしたが、VS Code側のPATHに反映されておらず、Unity用の `.sln` / `.csproj` も未生成でした。アプリのソースファイル自体は読み取れ、Gitの競合・空ファイル・GUID重複はありませんでした。

このMacの既存Unityキャッシュから編集環境を復旧するには、プロジェクト直下で次を実行します。

```sh
python3 Tools/setup-vscode.py
```

Unityが前回コンパイルに使用した実際の参照・定義を読み取り、`Run.sln`、ランタイム/Editorの2つの `.csproj`、ローカルの `.vscode/settings.json` を生成します。新しく追加したC#ファイルも含めます。これらは端末依存の生成物なのでGit管理しません。設定後、VS Codeのコマンドパレットから **「C#: 言語サーバーを再起動する」** を実行してください。見つからなければ **「Developer: Reload Window」** でウィンドウを再読み込みします。

この補助スクリプトはコード編集用です。UnityキャッシュやSDKの参照がない別のPCでは、先にUnityでプロジェクトを開き、Unity側のプロジェクト生成機能を使用してください。実機アプリのビルドは引き続きUnityから行います。

復旧後の `Run.sln` は、このMacの.NET SDKとUnityの実参照でランタイム・SDKサンプル・Editorコードをコンパイルし、エラー0件・既存APIの非推奨警告3件でした。保存・統計テストも通過しています。VS Code画面上での再読み込み確認は未実施です。

## 導入と操作

Unity 6000.0.23f1で開きます。アプリのビルド対象はiPadOS 17以降のiPadです。同梱SDKの指定環境はUnity 2022.3.13f1以降、iOS 17以降、Android 11以降です。iPad実機でのSDK接続は未検証です。SDKの手順・ライセンスは `SDK_README.md` と同梱EULAを確認してください。SDK本体の再配布可否はその条件に従ってください。

1. 設定画面の「左前すね」「右前すね」「左前足首」「左後足首」「左後すね」「右後すね」から装着位置を選び、検索結果から接続します。1台から計測でき、最大6台です。同じIDの二重割当はできません。不要な割当は設定から解除・切断してください。
2. すべての割当済みセンサーが受信中になったら、馬ID、試行番号、歩様、騎乗条件、地面、装着方向、備考を入力して計測開始を押します。
3. 計測画面では、使用中のセンサーすべてを独立したグラフで並べます。6台使用時は、iPadの横向きで3列×2段、縦向きで2列×3段を基本とし、狭いウィンドウでは1列に切り替わります。左前すね・右前すね・左前足首・左後足首・左後すね・右後すねの順に、割当済みのセンサーだけを表示します。各グラフの見出しに装着位置・センサーID・受信状態を表示し、通常は選択信号の現在値・取得数・受信周波数をコンパクトに表示します。
4. 上部のボタンで加速度X/Y/Z/合成値、1/3/5/10秒の表示窓、波形ON/OFFを切り替えます。操作は全センサー共通です。「詳細 ON」でXYZ・合成値や取得間隔の平均・標準偏差・最大値、受信停止回数などを表示します。詳細表示や狭い画面では上下にスクロールしてください。波形をOFFにしてもCSVは記録します。グラフは10 Hzで更新し、横軸は選択時間窓、縦軸は各図で自動スケールしたSDK値です。
5. 画面下部に固定された「計測停止」で保存を完了します。停止後も各センサーのグラフ・統計を確認できます。切断で終了した場合も、そのセンサーの図を残します。「CSV共有」で共有画面を開きます。保存後の設定画面から前回の記録も共有できます。
6. 計測中は画面下部の「動画同期」「接地マーク」「歩行変化」を押して、その時刻を記録できます。指を触れたときの入力イベントで時刻を取得するため、離すまで待ちません。「動画同期」は画面全体が約0.2秒シアン色に変わります。接地と歩行変化は観察者の手動マークです。自動判定や脚の特定は行わず、各マークを使用中の全センサーに対応付けます。停止後の「CSV共有」にイベント用ファイルも含まれます。

iPadの縦横回転・Safe Areaに対応します。計測画面の上部操作は1行、iPad幅では下部のマーク・停止・共有・設定操作も1行にまとめています。ボタンは高さ44のタップ領域を確保しています。狭い画面では下部を2行にし、グラフ領域はスクロールできます。目標FPSを30/60/120で変更できますが、実際のFPSは端末の対応状況に依存します。表示FPSは直近フレームの値で、IMU取得周波数とは別です。

## SDK確認結果と制約

調査対象は同梱README、`Runtime/SensorData.cs`、`Runtime/Core/mocopiSensorDataReader.cs`、接続サンプルです。

- API：`Initialize`、`StartScan`、`StopScan`、`Connect`、`Disconnect`。`OnUpdateState`、`OnScanResult`、`OnConnectionStateChanged`、`OnSensorUpdate` を使用します。SDK記載の最大接続数は6台です。
- `SensorData` の公開値は `Device`、`Timestamp`（long）、`Acceleration`、`Rotation`（Quaternion）のみです。**ジャイロ角速度とセンサ連番は取得できません。Quaternionから角速度を捏造せず、CSVは空欄にします。**
- 加速度単位、Timestampの単位・起点、センサー間同期は同梱資料から確認できません。Timestampはそのまま保存し、秒換算列は空欄です。周波数・間隔の統計は共通Stopwatch時計による**実効受信周波数**です。センサー内部のサンプリング周波数ではありません。
- SDKが加速度Xの符号反転とQuaternionの座標変換を行います。保存対象はSDK公開値であり、センサー内部の未変換6軸値ではありません。追加の重力除去・平滑化・ダウンサンプリングはありません。
- SDKの `NativePluginReceiver` は1通知につき1サンプルをイベント発行します。アプリは各イベントを一度保存待ち行列へ渡し、Updateで最新値をポーリングしません。SDKより前の内部バッファやドロップは検証できません。連番がないので重複や欠損の正確な判定もできません。同値を理由にサンプルを削除しません。
- 受信時刻はC#コールバック入口のStopwatchであり、センサーの物理的な計測時刻や無線パケット到着時刻ではありません。

## 保存形式

`Application.persistentDataPath/Recordings/<UTC日時>_<Session ID>/` に保存します。ファイル名は固定の `samples.csv` で、馬ID・歩様・試行番号はmetadataに記録します。

CSVはUTF-8 BOM付き・小数点ピリオド、1行1センサー1サンプルです。先頭15列は次の通りです。

```text
Session_ID,Sensor_ID,Limb,Sample_Index,Sensor_Sequence,Sensor_Timestamp_s,Receive_Timestamp_s,Acc_X,Acc_Y,Acc_Z,Acc_Resultant,Gyro_X,Gyro_Y,Gyro_Z,Gyro_Resultant
```

続けて `Sensor_Timestamp_Raw,Receive_Monotonic_Ticks,Qx,Qy,Qz,Qw` を保持します。`Sample_Index` はセッション全体で1から増えるアプリ連番です。`Sensor_Sequence`、`Sensor_Timestamp_s`、角速度4列は空欄です。受信秒はセッション開始からの経過時間です。

新しい計測の `Limb` 列とmetadataの装着位置には、画面と同じ日本語名（左前すね・右前すね・左前足首・左後足首・左後すね・右後すね）を保存します。名称変更前に保存したデータの装着位置名はそのまま残ります。

- `metadata.json`：実験条件、開始UTC、装着位置とID、端末・OS・Unity・SDK、単位・時計の確認状況。アプリは実センサー受信のみで動作します。過去の記録との互換のため、実測識別用の `simulated=false` を保持します。
- `end.json`：終了UTC。
- `events.csv`：ボタン入力1回につき1行。セッションID、イベント連番、種別・名称、計測開始からの経過秒、Stopwatch ticks、入力時の端末UTC時刻、同期フラッシュの描画要求時刻・要求表示秒数。
- `event_sensor_refs.csv`：イベント1回につき使用中の各センサーを1行ずつ保存。イベント以前に受信・保存キューへ追加された最新サンプルの番号、センサー生タイムスタンプ、受信経過秒・ticks、イベントまでの経過ms、接続状態を保存します。対応するセッション内サンプルがない場合は参照値を空欄にし、`Reference_Status=no_session_sample` とします。
- `clock.json`：セッションID、時間軸の原点となるStopwatch ticks・端末UTCの組、Stopwatch周波数、センサー時計単位の確認状況。UTC原点はStopwatch取得直後に読み取った壁時計との対応であり、ハードウェア同期の結果ではありません。
- `summary.csv`：位置・IDごとの取得数、平均/間隔統計（平均・母標準偏差・最小・最大）、受信停止回数。平均Hzは `(N-1)/(最終受信秒-最初受信秒)`。画面の直近5秒Hzも同じ式を窓内サンプルに使用します。
- `extrema.csv`：センサーごとの加速度各軸の最小・最大。角速度はSDK非公開のため対象外です。
- `connections.json`：開始時接続と以降の接続状態通知（上限1024件）。切断時は不完全終了し、自動再接続・自動再開しません。
- `status.json`：完了/不完全、終了理由、サンプル・イベント・センサー参照の書込件数、書込エラー、待ち行列で拒否したサンプル数・イベント数。拒否数はセンサー側欠損数ではありません。

保存待ち行列は最大20000件、別スレッドでCSVを書き、約0.5秒ごとにFlushします。表示履歴は各10秒・最大10000件で保存処理と分離しています。溢れ・切断・2秒無受信・Bluetooth無効・フォーカス喪失・バックグラウンド移行は不完全終了です。停止時は保存待ちを排出します。OS強制終了では未Flushデータが失われる可能性があり、初期の不完全マーカーが残ります。

### マークとIMUデータの対応付け

イベントの列は以下の通りです。

```text
Session_ID,Event_Index,Event_Type,Event_Label,Event_Timestamp_s,Event_Monotonic_Ticks,Event_UTC,Flash_Request_Timestamp_s,Flash_Duration_s
```

イベント種別は `video_sync`（動画同期）、`hoof_contact_manual`（接地マーク）、`gait_change`（歩行変化）です。`Event_Timestamp_s` はIMUの `Receive_Timestamp_s` と同じセッション原点・Stopwatch時計に基づきます。この2列を共通の時間軸として重ね合わせてください。端末の壁時計が途中で補正されても、単調増加時計による対応付けを使用できます。端末の絶対時刻は `Event_UTC` と `clock.json` に独立して保持します。

センサー参照の列は以下の通りです。

```text
Session_ID,Event_Index,Sensor_ID,Limb,Reference_Sample_Index,Sensor_Timestamp_Raw,Sensor_Timestamp_s,Receive_Timestamp_s,Receive_Monotonic_Ticks,Event_Minus_Receive_ms,Connected,Reference_Status
```

`events.csv` と `event_sensor_refs.csv` を `Session_ID + Event_Index` で結合し、`Session_ID + Sensor_ID + Reference_Sample_Index` を `samples.csv` の `Session_ID + Sensor_ID + Sample_Index` に対応付ければ、各マーク直前のIMU値を取得できます。`Event_Minus_Receive_ms` はそのサンプルが入力より何ms前に受信されたかを示します。これはセンサー内の物理的な計測時刻との差を意味しません。

SDKのセンサー時計の単位・同期は未検証のため、`Sensor_Timestamp_Raw` をそのまま保存し、`Sensor_Timestamp_s` は空欄です。ボタンを押した瞬間のセンサー時計を生成・補間することはありません。入力処理がロック待ちになる間に後続サンプルが届いても、入力時刻より後のサンプルを「直前」として参照しません。

フラッシュの描画要求は入力ハンドラ内で行い、要求時刻を `Flash_Request_Timestamp_s` に保存します。画面への実際の反映は次の描画タイミングになるため、映像の色変化とボタン入力時刻には端末の入力・描画遅延が含まれます。動画にこの端末の画面を映し、フラッシュの開始フレームと対応する `video_sync` イベントを合わせてください。実機での入力・表示遅延やカメラのフレーム精度は未検証です。

ボタン入力とIMUサンプルは同じ上限付きの保存待ち行列で別スレッドへ渡します。押すたびにUIスレッドでファイル書込を行うことはありません。イベントを保存待ちに追加できなかった場合は成功表示をせず、不完全として計測を停止します。

`python3 Tools/analyze.py <samples.csv>` で装着位置ごとの受信周波数・間隔を解析できます。旧形式も読み込めます。疑わしい受信間隔は欠損数と同一ではありません。

## ビルドと検証

iOS Build SupportをUnity Hubで追加し、iOSへ切り替え、従来と同じ `Ankle Recorder > Export iOS` を実行します。ビルド補助処理が対象デバイスを **iPad Only**、最低OSを17.0、画面方向を縦横自動回転に設定します。設定だけ適用する場合は `Ankle Recorder > Configure iPad` を使用します。出力は `Builds/iOS` です。XcodeでTeam・署名を設定し、接続したiPadOS 17以降のiPadを実行先として選びます。Xcodeのプロジェクト/ターゲット名はiPad向けでも `Unity-iPhone` のままです。Bluetooth用途説明、CoreBluetoothリンク、ファイル共有設定はEditor補助コードが追加します。共有処理にはiPadのポップオーバー用の表示元指定も含まれていますが、iPad実機での共有確認は未実施です。シーン再生成は開いているシーンを置き換えるため先に保存してください。

AndroidはSDK自体は対応しますが、このアプリの権限要求・Android共有・ビルド導線の整備は未完了です。現段階の実機導入対象はiPadです。

`sh Tests/run.sh`：1台と4台、12万サンプル・1000イベントの並行投入と全件保存、既知のIMU/入力時刻の対応、UTC・センサー生タイムスタンプの保持、参照欠如・二重追加拒否、CSVの列・引用符・小数点・取得不可列、既知100 Hz・5秒窓・停止後の窓失効、合成加速度、サンプル/イベントのバッファ溢れ・不完全状態を確認します。負荷試験は時間を圧縮しており、実機60秒/10分間の試験ではありません。

`sh Tests/run-ui.sh`：Unity Editorを閉じて実行します。iPad向け設定・自動回転、縦横での6グラフ一覧、グラフ領域の高さがSafe Areaの70%以上であること、詳細の表示切替、狭いウィンドウ、入力イベント開始時の記録・指を離した際の二重記録防止、共通時計・入力後サンプルの参照除外、フラッシュ、グラフOFF中のマーク、1台/4台/6台の記録、スクロール、切断後の図の保持、文字の収まりと描画を確認するテストです。結果画像は `Builds/UIPreview` に出力します。

UI自動テストのデータは `Tests/RecorderUiChecks.cs` のテスト専用処理で受信処理へ渡します。アプリ本体に模擬モード・台数切替・疑似データ生成タイマーはありません。テスト生成の記録は `simulated=true` を付け、終了時に削除します。

今回のiPad向け改修で確認済み：Unity 6の実アセンブリを参照したアプリ/SDK/Editor補助コード/描画テストコードのC#コンパイルはエラー0件（既存の非推奨API警告3件）。6グラフを並べる配置の計算上、1024×768ではグラフ領域がSafe Area高さの約75%、768×1024では約81%になります。ただし今回のUnity Editor起動は `No valid Unity Editor license found` で止まったため、新しいiPad配置の描画・文字の収まりテストは未実行です。Unity Hubでライセンスを有効にした後、`sh Tests/run-ui.sh` を再実行してください。

iPad改修前に確認済み：保存・統計・イベント時刻の自動テスト、Unity Editorでのボタン入力・二重記録防止・同期フラッシュ・センサー参照・1台/4台/6台・CSV・スクロール・日本語表示、iOS共有プラグインのiOS 17向けObjective-C++構文検証。既存の `horse-measurement-*.png` / `horse-sync-flash-*.png` はiPad改修前の画面です。

未確認：iOS実機のBluetooth・複数台・共有・キーボード、実時間60秒/10分連続取得、グラフON/OFFやFPS変更による実機性能、Unity 6とSDKの実機互換性、加速度単位、センサー時計単位と同期。

将来の信号処理は `Sample` と保存CSVを入力に追加できます。`SamplingRateAnalyzer` はUnityやSDKに依存しません。SDK依存の接続・受信は現時点では `RecorderApp.cs` に残っています。
