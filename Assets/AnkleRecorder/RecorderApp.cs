using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using UnityEngine;
using Mocopi.Sensor.DataReader;

namespace AnkleRecorder
{
    public sealed partial class RecorderApp : MonoBehaviour
    {
        [Serializable] class ConnectionLog { public string[] events; }
        readonly List<string> connectionHistory = new List<string>();
        [Serializable] class SensorAssignment
        {
            public string sensorNumber, sdkSensorId, sdkDeviceName, displayName, mountPosition, mountDetail;
            public bool connectedAtStart;
        }
        [Serializable] class Metadata
        {
            public string mounting, conditions;
            public string horseId, trial, gait, ground, notes, appName, appVersion, device, os, unity;
            public SensorAssignment[] sensorAssignments;
            public string frequencySource = "effective receive rate; sensor timestamp unit unverified";
            public string synchronization = "unverified; sensor clocks must not be compared directly";
            public string sdk = "mocopi sensor data reader 1.0.0";
            public string accelerationUnit = "unverified SDK units";
            public string accelerationSource = "SensorData.Acceleration; unchanged SDK output";
            public string accelerationCoordinates = "SDK Vector3(-native_x, native_y, native_z); physical axis convention unverified";
            public string quaternionUnit = "dimensionless";
            public string quaternionSource = "SensorData.Rotation; unchanged SDK output";
            public string quaternionCoordinates = "SDK corrected Unity quaternion: c=Quaternion.Euler(0,180,270)*native; q=(-c.z,-c.y,c.x,c.w); physical axis convention unverified";
            // Retained so new measurements remain distinguishable from older simulated recordings.
            public bool simulated = false;
        }
        class Foot
        {
            public Device Device;
            public bool Connected, Connecting;
            public long Last;
            public int Stops;
            public Sample Latest;
            public readonly SamplingRateAnalyzer Stats = new SamplingRateAnalyzer();
            public readonly Queue<Sample> History = new Queue<Sample>();
        }
        static readonly string[] Limbs = { "右前", "左前", "右後", "左後", "オレンジ", "ティール" };
        static readonly string[] Numbers = { "2FD21", "2D6D3", "2D44C", "2E769", "3047A", "2F0C9" };
        readonly string[] placements = { "右前脚", "左前脚", "右後脚", "左後脚", "未使用", "未使用" };
        readonly string[] details = new string[6];
        Recording pendingRecording;
        string publishedPath;
        int leftMarkers, rightMarkers;
        readonly float[] markerFlashUntil = new float[2];
        readonly Foot[] feet = { new Foot(), new Foot(), new Foot(), new Foot(), new Foot(), new Foot() };
        readonly Dictionary<string, Device> devices = new Dictionary<string, Device>();
        readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
        readonly object recordingGate = new object();
        MocopiSensorDataReader reader;
        Recording recording;
        string horseId = "Horse01", trial = "Trial01", gait = "速歩", ground = "", notes = "";
        string status = "Bluetooth初期化中", mounting = "各センサーの向き: ", conditions = "騎乗条件: ", lastFolder;
        bool ready, scanning;
        int oldSleep;
        const double SyncFlashSeconds = .2;
        long flashUntilTicks, lastMarkerIndex;
        double lastMarkerSeconds;
        string lastMarkerLabel;
        public bool Active => recording != null;
        bool Busy => Active || pendingRecording != null;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap() { if (FindObjectOfType<RecorderApp>() == null) new GameObject("Ankle Recorder").AddComponent<RecorderApp>(); }
        void Start()
        {
            string recordingsRoot = Path.Combine(Application.persistentDataPath, "Recordings");
            if (Directory.Exists(recordingsRoot)) { var saved = Directory.GetDirectories(recordingsRoot); Array.Sort(saved, StringComparer.Ordinal); if (saved.Length > 0) lastFolder = saved[saved.Length - 1]; }
            oldSleep = Screen.sleepTimeout; Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Screen.orientation = ScreenOrientation.AutoRotation;
            BuildUI();
            reader = MocopiSensorDataReader.Instance;
            reader.OnUpdateState += Bluetooth;
            reader.OnScanResult += Found;
            reader.OnConnectionStateChanged += Connection;
            reader.OnSensorUpdate += Received;
            reader.Initialize();
#if UNITY_EDITOR
            status = "Editor：実センサーは実機で確認";
#endif
        }
        void Bluetooth(MocopiSensorDataReader.UpdateState state) => events.Enqueue(() => {
            ready = state == MocopiSensorDataReader.UpdateState.POWERED_ON;
            status = "Bluetooth: " + state;
            if (ready && selectingSide >= 0 && !scanning) { reader.StartScan(); scanning = true; }
            if (!ready) { scanning = false; StopRecording(false, "bluetooth_" + state); foreach (var foot in feet) { foot.Connected = false; foot.Connecting = false; } }
        });
        void Found(Device d) => events.Enqueue(() => {
            devices[d.Address] = d;
            if (!Busy) for (int i=0;i<feet.Length;i++)
                if (PlayerPrefs.GetString("sensor."+Numbers[i], "") == d.Address) Assign(d, i);
        });
        void Connection(Device d, MocopiSensorDataReader.ConnectionState state) => events.Enqueue(() => {
            if (connectionHistory.Count < 1024) connectionHistory.Add(DateTime.UtcNow.ToString("O") + " " + d.Address + " " + state);
            foreach (var foot in feet) if (foot.Device?.Address == d.Address) {
                foot.Connecting = false;
                foot.Connected = state == MocopiSensorDataReader.ConnectionState.CONNECTED;
                if (!foot.Connected) { if (Active) foot.Stops++; StopRecording(false, "sensor_disconnected"); }
            }
        });
        void Received(SensorData data)
        {
            long now = Recording.Now;
            lock (recordingGate)
            {
                for (int i = 0; i < feet.Length; i++) if (feet[i].Device?.Address == data.Device.Address)
                {
                    var s = new Sample { Side = placements[i], Sensor = data.Device.Address, SensorNumber = Numbers[i], DisplayName = Limbs[i], MountDetail = details[i], ReceivedTicks = now,
                        SensorTimestamp = data.Timestamp, Ax = data.Acceleration.x, Ay = data.Acceleration.y, Az = data.Acceleration.z,
                        Qx = data.Rotation.x, Qy = data.Rotation.y, Qz = data.Rotation.z, Qw = data.Rotation.w };
                    recording?.Add(s);
                    if (recording != null) feet[i].Stats.Add(now);
                    // UI history has a fixed bound; recording has its own worker queue.
                    lock (feet[i]) { feet[i].Last = now; feet[i].Latest = s; feet[i].History.Enqueue(s); while (feet[i].History.Count > 10000 || (feet[i].History.Count > 1 && Recording.Seconds(now - feet[i].History.Peek().ReceivedTicks) > 10)) feet[i].History.Dequeue(); }
                }
            }
        }
        void Update()
        {
            while (events.TryDequeue(out var action)) action();
            if (Active) {
                if (recording.Error != null) StopRecording(false, "writer_error");
                else foreach (var foot in feet) if (foot.Device != null && Recording.Seconds(Recording.Now - foot.Last) > 2) { foot.Stops++; StopRecording(false, "sensor_timeout"); break; }
            }
        }
        void LateUpdate() => RefreshUI();
        bool Fresh(Foot f) => f.Connected && f.Last != 0 && Recording.Seconds(Recording.Now - f.Last) < 2;
        void StartRecording()
        {
            if (Busy || !Array.Exists(feet, Fresh)) return;
            foreach (var foot in feet) if (foot.Device != null && !Fresh(foot)) { status = "割当済みセンサーの受信を確認してください"; return; }
            try {
                if (scanning) { reader.StopScan(); scanning = false; }
                connectionHistory.Clear();
                foreach (var f in feet) if (f.Device != null) connectionHistory.Add(DateTime.UtcNow.ToString("O") + " " + f.Device.Address + " connected_at_start");
                var meta = new Metadata { mounting = mounting, conditions = conditions,
                    horseId = horseId, trial = trial, gait = gait, ground = ground, notes = notes,
                    appName = Application.productName, appVersion = Application.version,
                    device = SystemInfo.deviceModel, os = SystemInfo.operatingSystem, unity = Application.unityVersion,
                    sensorAssignments = Array.ConvertAll(feet, f => {
                        int i = Array.IndexOf(feet, f);
                        return new SensorAssignment { sensorNumber = Numbers[i], sdkSensorId = f.Device?.Address,
                            sdkDeviceName = f.Device?.Name, displayName = Limbs[i], mountPosition = placements[i],
                            mountDetail = details[i], connectedAtStart = f.Connected };
                    }) };
                lock (recordingGate) { foreach (var foot in feet) { foot.Stats.Reset(); foot.Stops = 0; foot.Latest = null; lock (foot) foot.History.Clear(); } recording = new Recording(Path.Combine(Application.persistentDataPath, "Recordings"), JsonUtility.ToJson(meta, false)); }
                leftMarkers = rightMarkers = 0;
                lastMarkerIndex = 0; lastMarkerLabel = null; lastMarkerSeconds = 0;
                syncFlash.enabled = false;
                status = "記録中";
                measurementScreen = true;
            } catch (Exception e) { status = "開始失敗: " + e.Message; }
        }
        void StopRecording(bool complete, string reason)
        {
            Recording current;
            lock (recordingGate) { current = recording; recording = null; }
            if (current == null) return;
            syncFlash.enabled = false;
            pendingRecording = current;
            saveLabel = null; publishedPath = null;
            lastFolder = current.DirectoryPath;
            try { current.Stop(complete, reason);
                lock (recordingGate) {
                    using (var summary = new StreamWriter(Path.Combine(lastFolder, "summary.csv"))) {
                        summary.WriteLine("Limb,Sensor_ID,Sample_Count,Effective_Receive_Hz,Mean_Interval_ms,SD_Interval_ms,Min_Interval_ms,Max_Interval_ms,Reception_Stop_Count");
                        for (int i = 0; i < feet.Length; i++) if (feet[i].Device != null)
                            summary.WriteLine(Limbs[i] + "," + Recording.Csv(feet[i].Device.Address) + "," + feet[i].Stats.CsvSummary() + "," + feet[i].Stops);
                    }
                }
                File.WriteAllText(Path.Combine(lastFolder, "connections.json"), JsonUtility.ToJson(new ConnectionLog { events = connectionHistory.ToArray() }, true));
                File.WriteAllText(Path.Combine(lastFolder, "end.json"), "{\"endedUtc\":\"" + DateTime.UtcNow.ToString("O") + "\"}"); status = (complete && current.Error == null ? "停止・保存ラベルを選択してください" : "不完全な計測・保存待ち") + "：" + StopReason(reason) + (current.Error == null ? "" : " / " + current.Error); }
            catch (Exception e) { status = "保存エラー: " + e.Message; }
            finally { lastElapsedSeconds = Recording.Seconds(Recording.Now - current.StartTicks); current.Dispose(); }
        }
        void RecordMarker(string type, string label, long pressedTicks, DateTime pressedUtc)
        {
            bool accepted;
            lock (recordingGate) {
                var current = recording;
                if (current == null || pressedTicks < current.StartTicks) return;
                var references = new List<EventSensorReference>();
                foreach (var foot in feet) {
                    if (foot.Device == null) continue;
                    Sample latest = foot.Latest;
                    // A callback can run while this button handler waits for the lock.
                    // Do not associate a sample received AFTER the captured input time.
                    if (latest != null && latest.ReceivedTicks > pressedTicks) {
                        latest = null;
                        lock (foot) foreach (var sample in foot.History)
                            if (sample.ReceivedTicks <= pressedTicks && sample.SampleIndex > 0 && sample.ReceivedTicks >= current.StartTicks)
                                latest = sample;
                    }
                    if (latest != null && (latest.SampleIndex <= 0 || latest.ReceivedTicks < current.StartTicks)) latest = null;
                    references.Add(new EventSensorReference(foot.Device.Address, Limbs[Array.IndexOf(feet, foot)], foot.Connected, latest));
                }
                long? flashRequest = null;
                if (type == "video_sync") {
                    flashRequest = Recording.Now;
                    flashUntilTicks = flashRequest.Value + (long)(System.Diagnostics.Stopwatch.Frequency * SyncFlashSeconds);
                    syncFlash.enabled = true;
                }
                var marker = new EventMarker(type, label, pressedTicks, pressedUtc, references.ToArray(), flashRequest, SyncFlashSeconds);
                accepted = current.AddEvent(marker);
                if (accepted) {
                    if (label == "左前") { leftMarkers++; markerFlashUntil[0] = Time.unscaledTime + .18f; }
                    if (label == "右前") { rightMarkers++; markerFlashUntil[1] = Time.unscaledTime + .18f; }
                    lastMarkerIndex = marker.Index; lastMarkerLabel = label;
                    lastMarkerSeconds = Recording.Seconds(pressedTicks - current.StartTicks);
                }
            }
            if (!accepted) {
                syncFlash.enabled = false;
                StopRecording(false, "writer_error");
                status = "マーク保存失敗 / " + status;
            }
            nextViewUpdate = 0;
            RefreshMarkerFeedback();
        }
        static string StopReason(string reason)
        {
            switch (reason) {
                case "user_stop": return "CSV出力";
                case "sensor_disconnected": return "センサー切断";
                case "sensor_timeout": return "2秒以上の受信停止";
                case "writer_error": return "ファイル書込エラー";
                case "backgrounded": return "バックグラウンド移行";
                case "focus_lost": return "アプリのフォーカス喪失";
                default: return reason.StartsWith("bluetooth_") ? "Bluetooth利用不可" : reason;
            }
        }
        void Assign(Device d, int side)
        {
            if (Busy || Array.Exists(feet, f => f != feet[side] && f.Device?.Address == d.Address)) return;
            if (feet[side].Device?.Address == d.Address && feet[side].Connected) return;
            if (feet[side].Device != null) reader.Disconnect(feet[side].Device);
            // The physical serial is explicitly confirmed in this numbered slot; never infer from scan order.
            PlayerPrefs.SetString("sensor." + Numbers[side], d.Address); PlayerPrefs.Save();
            lock (recordingGate) feet[side] = new Foot { Device = d, Connecting = true };
            if (!reader.Connect(d)) { feet[side].Connecting = false; status = "接続要求失敗: " + d.Name; }
        }
        void Share() { measurementScreen = true; }
        void ResolveRecording(bool save) {
            var current = pendingRecording;
            if (current == null || (save && saveLabel == null)) return;
            try {
                string path = save ? (publishedPath ?? (publishedPath = current.Save(Application.persistentDataPath, saveLabel))) : null;
                // Delete only this session's temporary directory, after successful publication.
                Directory.Delete(current.DirectoryPath, true);
                pendingRecording = null;
                status = save ? "保存完了: " + Path.GetFileName(path) + "\n保存先: このiPad内 → " + Application.productName +
                    " / samples " + current.Written + " / 左前 " + leftMarkers + " / 右前 " + rightMarkers : "今回の計測を破棄しました";
            } catch (Exception e) { status = "保存・破棄エラー（仮ファイル保持・再試行可能）: " + e.Message; }
        }
        void OnApplicationPause(bool paused) { if (paused) StopRecording(false, "backgrounded"); }
        void OnApplicationFocus(bool focus) { if (!focus) StopRecording(false, "focus_lost"); }
        void OnApplicationQuit() => StopRecording(false, "application_quit");
        void OnDestroy()
        {
            StopRecording(false, "destroyed"); Screen.sleepTimeout = oldSleep;
            if (reader != null) { reader.OnUpdateState -= Bluetooth; reader.OnScanResult -= Found; reader.OnConnectionStateChanged -= Connection; reader.OnSensorUpdate -= Received; }
            if (uiCanvas != null) Destroy(uiCanvas.gameObject);
            if (ownedEventSystem != null) Destroy(ownedEventSystem);
        }
    }
}
