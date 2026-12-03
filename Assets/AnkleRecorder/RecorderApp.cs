using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using Mocopi.Sensor.DataReader;

namespace AnkleRecorder
{
    public sealed partial class RecorderApp : MonoBehaviour
    {
        [Serializable] class Metadata
        {
            public string startedUtc, leftSensor, rightSensor, mounting, conditions;
            public string sdk = "mocopi sensor data reader 1.0.0";
            public string accelerationUnit = "unverified SDK units", rotation = "SDK corrected Unity quaternion; dimensionless";
            public string sensorTimestampUnit = "unverified; retained unchanged", gyro = "not exposed by SDK 1.0.0";
            public string receiveClock = "System.Diagnostics.Stopwatch at managed callback entry";
            public long receiveClockFrequency = System.Diagnostics.Stopwatch.Frequency;
            public bool simulated;
        }
        class Foot
        {
            public Device Device;
            public bool Connected, Connecting;
            public long Last;
            public readonly Queue<Sample> History = new Queue<Sample>();
        }
        readonly Foot[] feet = { new Foot(), new Foot() };
        readonly Dictionary<string, Device> devices = new Dictionary<string, Device>();
        readonly ConcurrentQueue<Action> events = new ConcurrentQueue<Action>();
        readonly object recordingGate = new object();
        MocopiSensorDataReader reader;
        Recording recording;
        string status = "Bluetooth初期化中", mounting = "両足首 / 向き: ", conditions = "走行条件: ", lastFolder;
        bool ready, scanning, simulation;
        double nextSimulation;
        int oldSleep;
        public bool Active => recording != null;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap() { if (FindObjectOfType<RecorderApp>() == null) new GameObject("Ankle Recorder").AddComponent<RecorderApp>(); }
        void Start()
        {
            string recordingsRoot = Path.Combine(Application.persistentDataPath, "Recordings");
            if (Directory.Exists(recordingsRoot)) { var saved = Directory.GetDirectories(recordingsRoot); Array.Sort(saved, StringComparer.Ordinal); if (saved.Length > 0) lastFolder = saved[saved.Length - 1]; }
            oldSleep = Screen.sleepTimeout; Screen.sleepTimeout = SleepTimeout.NeverSleep;
            Screen.orientation = ScreenOrientation.Portrait;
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
            if (ready && selectingSide >= 0 && !scanning && !simulation) { reader.StartScan(); scanning = true; }
            if (!ready) { scanning = false; StopRecording(false, "bluetooth_" + state); foreach (var foot in feet) { foot.Connected = false; foot.Connecting = false; } }
        });
        void Found(Device d) => events.Enqueue(() => devices[d.Address] = d);
        void Connection(Device d, MocopiSensorDataReader.ConnectionState state) => events.Enqueue(() => {
            foreach (var foot in feet) if (foot.Device?.Address == d.Address) {
                foot.Connecting = false;
                foot.Connected = state == MocopiSensorDataReader.ConnectionState.CONNECTED;
                if (!foot.Connected) StopRecording(false, "sensor_disconnected");
            }
        });
        void Received(SensorData data)
        {
            long now = Recording.Now;
            lock (recordingGate)
            {
                for (int i = 0; i < 2; i++) if (feet[i].Device?.Address == data.Device.Address)
                {
                    var s = new Sample { Side = i == 0 ? "left" : "right", Sensor = data.Device.Address, ReceivedTicks = now,
                        SensorTimestamp = data.Timestamp, Ax = data.Acceleration.x, Ay = data.Acceleration.y, Az = data.Acceleration.z,
                        Qx = data.Rotation.x, Qy = data.Rotation.y, Qz = data.Rotation.z, Qw = data.Rotation.w };
                    recording?.Add(s);
                    // UI history has a fixed bound; recording has its own worker queue.
                    lock (feet[i]) { feet[i].Last = now; feet[i].History.Enqueue(s); while (feet[i].History.Count > 300) feet[i].History.Dequeue(); }
                }
            }
        }
        void Update()
        {
            while (events.TryDequeue(out var action)) action();
            if (simulation && Time.realtimeSinceStartupAsDouble >= nextSimulation)
            {
                nextSimulation = Time.realtimeSinceStartupAsDouble + 0.01;
                for (int i = 0; i < 2; i++) {
                    float phase = (float)Time.realtimeSinceStartupAsDouble * 10 + i * Mathf.PI;
                    Received(new SensorData(feet[i].Device, Recording.Now, new Vector3(Mathf.Sin(phase), Mathf.Cos(phase), 1), Quaternion.Euler(0, 0, phase * 10)));
                }
            }
            if (Active) {
                if (recording.Error != null) StopRecording(false, "writer_error");
                else foreach (var foot in feet) if (Recording.Seconds(Recording.Now - foot.Last) > 2) { StopRecording(false, "sensor_timeout"); break; }
            }
        }
        void LateUpdate() => RefreshUI();
        bool Fresh(Foot f) => f.Connected && f.Last != 0 && Recording.Seconds(Recording.Now - f.Last) < 2;
        void StartRecording()
        {
            if (Active || !Fresh(feet[0]) || !Fresh(feet[1])) return;
            try {
                if (scanning) { reader.StopScan(); scanning = false; }
                var meta = new Metadata { startedUtc = DateTime.UtcNow.ToString("O"), leftSensor = feet[0].Device.Address,
                    rightSensor = feet[1].Device.Address, mounting = mounting, conditions = conditions, simulated = simulation };
                lock (recordingGate) recording = new Recording(Path.Combine(Application.persistentDataPath, "Recordings"), JsonUtility.ToJson(meta, true));
                status = simulation ? "模擬データを記録中" : "記録中";
                measurementScreen = true;
            } catch (Exception e) { status = "開始失敗: " + e.Message; }
        }
        void StopRecording(bool complete, string reason)
        {
            Recording current;
            lock (recordingGate) { current = recording; recording = null; }
            if (current == null) return;
            lastFolder = current.DirectoryPath;
            try { current.Stop(complete, reason); status = (complete && current.Error == null ? "保存完了" : "不完全な計測") + "：" + StopReason(reason) + (current.Error == null ? "" : " / " + current.Error); }
            catch (Exception e) { status = "保存エラー: " + e.Message; }
            finally { lastElapsedSeconds = Recording.Seconds(Recording.Now - current.StartTicks); current.Dispose(); }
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
            if (Active || feet[1 - side].Device?.Address == d.Address) return;
            if (feet[side].Device?.Address == d.Address && feet[side].Connected) return;
            if (feet[side].Device != null && !simulation) reader.Disconnect(feet[side].Device);
            lock (recordingGate) feet[side] = new Foot { Device = d, Connecting = true };
            if (!reader.Connect(d)) { feet[side].Connecting = false; status = "接続要求失敗: " + d.Name; }
        }
#if UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")] static extern void ARShare(string path);
#endif
        void Share()
        {
#if UNITY_IOS && !UNITY_EDITOR
            ARShare(lastFolder);
#else
            Application.OpenURL("file://" + lastFolder);
#endif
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
