using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEditor;
using UnityEditor.SceneManagement;
using AnkleRecorder;

public static class RecorderUiChecks
{
    static RecorderApp app;
    static readonly System.Collections.Generic.List<string> createdFolders = new System.Collections.Generic.List<string>();
    static readonly string PreviewRoot = Path.GetFullPath("Builds/UIPreview");
    static Vector2 previewSize = new Vector2(1024, 768);
    static Vector4 previewInsets = new Vector4(0, 20, 0, 24);
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    static void Call(string method, params object[] args) => typeof(RecorderApp).GetMethod(method, Flags).Invoke(app, args);
    static T Get<T>(string name) => (T)typeof(RecorderApp).GetField(name, Flags).GetValue(app);
    static void Refresh()
    {
        Prepare(); typeof(RecorderApp).GetField("nextViewUpdate", Flags).SetValue(app, 0f); Call("RefreshUI");
        Prepare(); Canvas.ForceUpdateCanvases(); Call("LayoutUI");
        if (Get<bool>("measurementScreen")) Call("RefreshMeasurement");
        Canvas.ForceUpdateCanvases();
    }
    static void Prepare()
    {
        var canvas = Get<Canvas>("uiCanvas"); canvas.GetComponent<CanvasScaler>().enabled = false; canvas.renderMode = RenderMode.WorldSpace;
        var root = (RectTransform)canvas.transform; root.sizeDelta = previewSize; root.position = Vector3.zero; root.localScale = Vector3.one;
        var safe = Get<RectTransform>("safeRoot"); safe.anchorMin = new Vector2(previewInsets.x / previewSize.x, previewInsets.y / previewSize.y);
        safe.anchorMax = new Vector2(1 - previewInsets.z / previewSize.x, 1 - previewInsets.w / previewSize.y);
        safe.offsetMin = new Vector2(12,0); safe.offsetMax = new Vector2(-12,0);
    }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static void Run()
    {
        try {
            AnkleRecorder.Editor.BuildApp.ConfigureIPad();
            Check(PlayerSettings.iOS.targetDevice == iOSTargetDevice.iPadOnly && PlayerSettings.defaultInterfaceOrientation == UIOrientation.AutoRotation, "Build must target iPad with rotation enabled");
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var reader = new GameObject("Test Reader").AddComponent<Mocopi.Sensor.DataReader.MocopiSensorDataReader>();
            typeof(Mocopi.Sensor.DataReader.MocopiSensorDataReader).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, reader);
            app = new GameObject("Test Recorder").AddComponent<RecorderApp>(); Call("Start"); Refresh();
            Call("StartRecording"); Check(!app.Active, "No sensor must not start"); Snapshot("horse-setup");
            foreach (int count in new[] {1, 4, 6}) {
                var slots = new int[count]; for (int i = 0; i < count; i++) slots[i] = i;
                SetTestSensors(slots); FeedSamples(); StartTestRecording();
                for (int j = 0; j < 10; j++) FeedSamples();
                SeedGraphHistory(); Refresh(); CheckGraphs(count, 0, 5);
                CheckTabletOverview(count);
                if (count == 6) {
                    CheckLayouts();
                    Get<Button>("detailsButton").onClick.Invoke(); Refresh();
                    Check(Get<Text[]>("sensorValues")[0].text.Contains("最大"), "Detailed interval statistics must remain available");
                    Snapshot("ipad-details");
                    Get<Button>("detailsButton").onClick.Invoke(); Refresh(); CheckTabletOverview(count);
                }
                var session = Get<Recording>("recording");
                var pressRanges = new System.Collections.Generic.List<long[]>();
                var markerButtons = Get<MarkerButton[]>("markerButtons");
                pressRanges.Add(TouchMarker(markerButtons[0], session));
                Check(Get<Image>("syncFlash").enabled && !Get<Image>("syncFlash").raycastTarget, "Sync must flash without blocking further taps");
                Snapshot("horse-sync-flash-" + count);
                typeof(RecorderApp).GetField("flashUntilTicks", Flags).SetValue(app, Recording.Now - 1);
                Refresh(); Check(!Get<Image>("syncFlash").enabled, "Sync flash must end");
                pressRanges.Add(TouchMarker(markerButtons[1], session));
                pressRanges.Add(TouchMarker(markerButtons[2], session));
                Check(!Get<Image>("syncFlash").enabled, "Contact and gait markers must leave the screen readable");
                Snapshot("horse-measurement-" + count);
                for (int step = 1; step <= 4; step++) {
                    Get<Button>("signalButton").onClick.Invoke(); Refresh(); CheckGraphs(count, step % 4, 5);
                }
                Get<Button>("windowButton").onClick.Invoke(); Refresh(); CheckGraphs(count, 0, 10);
                Get<Button>("graphButton").onClick.Invoke(); Refresh(); CheckGraphs(0, 0, 10);
                Check(app.Active, "Disabling every graph must leave recording active");
                for (int j = 0; j < 10; j++) FeedSamples();
                pressRanges.Add(TouchMarker(markerButtons[2], session));
                // Model a callback completing after the captured tap but before the handler gets its lock.
                var feet = Get<Array>("feet"); var expectedReferences = new System.Collections.Generic.Dictionary<string, long>();
                foreach (var foot in feet) {
                    var latest = (Sample)foot.GetType().GetField("Latest").GetValue(foot);
                    if (latest != null && latest.SampleIndex > 0) expectedReferences[latest.Sensor] = latest.SampleIndex;
                }
                long delayedPress = Recording.Now; DateTime delayedUtc = DateTime.UtcNow;
                FeedSamples();
                Call("RecordMarker", "hoof_contact_manual", "接地マーク", delayedPress, delayedUtc);
                pressRanges.Add(new[] { delayedPress, delayedPress });
                Get<Button>("graphButton").onClick.Invoke(); Refresh(); CheckGraphs(count, 0, 10);
                var scroll = Get<ScrollRect>("measurementScroll");
                scroll.verticalNormalizedPosition = 0; Canvas.ForceUpdateCanvases();
                Snapshot("horse-measurement-bottom-" + count);
                Check(Get<Button>("stopButton").interactable, "Stop must remain available while scrolling");
                Call("StopRecording", true, "user_stop");
                string folder = Get<string>("lastFolder");
                Check(File.ReadAllText(Path.Combine(folder,"status.json")).Contains("\"complete\":true"), "Normal complete status");
                Check(File.ReadAllLines(Path.Combine(folder,"summary.csv")).Length == count + 1, "Summary sensor count");
                Check(File.ReadAllLines(Path.Combine(folder,"samples.csv")).Length >= 20 * count + 1, "All sensor samples must be saved with graphs off");
                var eventRows = File.ReadAllLines(Path.Combine(folder, "events.csv"));
                Check(eventRows.Length == 6, "Each pointer-down must create exactly one event");
                for (int i = 0; i < pressRanges.Count; i++) {
                    var columns = eventRows[i + 1].Split(',');
                    long ticks = long.Parse(columns[5], System.Globalization.CultureInfo.InvariantCulture);
                    Check(ticks >= pressRanges[i][0] && ticks <= pressRanges[i][1], "Timestamp must come from pointer-down, before release");
                    double seconds = double.Parse(columns[4], System.Globalization.CultureInfo.InvariantCulture);
                    Check(Math.Abs(seconds - Recording.Seconds(ticks - session.StartTicks)) < 1e-9, "Marker must share IMU session origin");
                }
                var referenceRows = File.ReadAllLines(Path.Combine(folder, "event_sensor_refs.csv"));
                Check(referenceRows.Length == 5 * count + 1, "Every used sensor must have a reference for each event");
                foreach (string line in referenceRows) {
                    var columns = line.Split(',');
                    if (columns[1] != "5") continue;
                    string sensor = columns[2].Trim('"');
                    Check(long.Parse(columns[4]) == expectedReferences[sensor], "A later callback must not replace the sample preceding the tap");
                    Check(double.Parse(columns[9], System.Globalization.CultureInfo.InvariantCulture) >= 0, "Reference must not be in the event's future");
                }
                Refresh(); CheckGraphs(count, 0, 10);
                var disabledPointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                foreach (var button in markerButtons) button.OnPointerDown(disabledPointer);
                Check(session.EventCount == 5 && !Get<Image>("syncFlash").enabled, "Stopped sessions must reject marker taps and flash requests");
                typeof(RecorderApp).GetField("window", Flags).SetValue(app, 5f);
                Get<Button>("backButton").onClick.Invoke(); Refresh();
            }
            SetTestSensors(3); FeedSamples(); StartTestRecording(); Refresh(); CheckGraphs(1, 0, 5);
            Check(Get<Text[]>("sensorTitles")[3].text.StartsWith("左後足首"), "A sensor in a later slot must have its own labelled graph");
            Call("Connection", new Mocopi.Sensor.DataReader.Device("TEST_3", "UI test fixture"), Mocopi.Sensor.DataReader.MocopiSensorDataReader.ConnectionState.DISCONNECTED);
            Call("Update"); Refresh(); Check(!app.Active, "Disconnection must stop recording"); CheckGraphs(1, 0, 5);
            Snapshot("horse-measurement-disconnected");
            Debug.Log("UI_CHECK_PASS: iPad target/rotation, portrait/landscape six-graph overview, compact controls, details toggle, narrow window, pointer-down event timestamps, sync flash, CSV, scrolling, disconnection and Japanese text bounds");
            Cleanup(); EditorApplication.Exit(0);
        } catch (Exception e) { Debug.LogException(e); Cleanup(); EditorApplication.Exit(1); }
    }
    static void CheckTabletOverview(int count)
    {
        var scroll = Get<ScrollRect>("measurementScroll");
        var safe = Get<RectTransform>("safeRoot");
        Check(scroll.viewport.rect.height >= safe.rect.height * .7f, "Graphs must get at least 70% of the iPad safe-area height");
        scroll.verticalNormalizedPosition = 1; Canvas.ForceUpdateCanvases();
        var viewport = new Vector3[4]; scroll.viewport.GetWorldCorners(viewport);
        int visible = 0;
        foreach (var card in Get<RectTransform[]>("sensorCards")) {
            if (!card.gameObject.activeInHierarchy) continue;
            var corners = new Vector3[4]; card.GetWorldCorners(corners);
            Check(corners[0].x >= viewport[0].x - .1f && corners[2].x <= viewport[2].x + .1f &&
                corners[0].y >= viewport[0].y - .1f && corners[2].y <= viewport[2].y + .1f,
                "Every iPad sensor graph must fit in the viewport without scrolling");
            visible++;
        }
        Check(visible == count, "Overview sensor count");
    }
    static void CheckLayouts()
    {
        Snapshot("ipad-landscape-six");
        previewSize = new Vector2(768, 1024); Refresh(); CheckTabletOverview(6); Snapshot("ipad-portrait-six");
        previewSize = new Vector2(600, 1024); Refresh(); CheckGraphs(6, 0, 5); Snapshot("ipad-narrow-window");
        var scroll = Get<ScrollRect>("measurementScroll"); scroll.verticalNormalizedPosition = 0; Canvas.ForceUpdateCanvases();
        Snapshot("ipad-narrow-window-bottom");
        previewSize = new Vector2(390, 844); previewInsets = new Vector4(0, 34, 0, 47);
        Refresh(); Snapshot("narrow-portrait-controls");
        previewSize = new Vector2(1024, 768); previewInsets = new Vector4(0, 20, 0, 24);
        Refresh(); CheckTabletOverview(6);
    }
    static long[] TouchMarker(MarkerButton button, Recording session)
    {
        long count = session.EventCount;
        var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
        long before = Recording.Now;
        button.OnPointerDown(pointer);
        long after = Recording.Now;
        Check(session.EventCount == count + 1, "Event must be accepted as soon as the pointer goes down");
        button.OnPointerUp(pointer); button.OnPointerClick(pointer);
        Check(session.EventCount == count + 1, "Release/click must not duplicate a marker");
        return new[] { before, after };
    }
    // Fixture data exists only in this temporary Editor test, never in the phone app.
    static void SetTestSensors(params int[] slots)
    {
        Check(!app.Active, "Do not replace sensors during a recording");
        var feet = Get<Array>("feet"); Type footType = feet.GetType().GetElementType();
        for (int i = 0; i < feet.Length; i++) {
            object foot = Activator.CreateInstance(footType, true);
            if (Array.IndexOf(slots, i) >= 0) {
                footType.GetField("Device").SetValue(foot, new Mocopi.Sensor.DataReader.Device("TEST_" + i, "UI test fixture"));
                footType.GetField("Connected").SetValue(foot, true);
            }
            feet.SetValue(foot, i);
        }
    }
    static int sampleNumber;
    static void FeedSamples()
    {
        var feet = Get<Array>("feet");
        for (int i = 0; i < feet.Length; i++) {
            var foot = feet.GetValue(i);
            var device = (Mocopi.Sensor.DataReader.Device)foot.GetType().GetField("Device").GetValue(foot);
            if (device == null) continue;
            float phase = sampleNumber * .1f + i * .8f;
            Call("Received", new Mocopi.Sensor.DataReader.SensorData(device, sampleNumber,
                new Vector3(Mathf.Sin(phase), Mathf.Cos(phase), 1), Quaternion.identity));
        }
        sampleNumber++;
    }
    static void StartTestRecording()
    {
        Call("StartRecording"); Check(app.Active, "Configured receiving sensors must start");
        string folder = Get<Recording>("recording").DirectoryPath; createdFolders.Add(folder);
        // Mark test artifacts immediately, even when a later check fails.
        string metadata = Path.Combine(folder, "metadata.json");
        File.WriteAllText(metadata, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(metadata), "\"simulated\"\\s*:\\s*false", "\"simulated\": true"));
        typeof(RecorderApp).GetField("status", Flags).SetValue(app, "自動テスト（実測ではありません）");
    }
    static void Cleanup()
    {
        if (app != null) UnityEngine.Object.DestroyImmediate(app.gameObject);
        foreach (string path in createdFolders) if (Directory.Exists(path)) Directory.Delete(path, true);
    }
    static void CheckGraphs(int count, int signal, float window)
    {
        var graphs = Get<RectTransform>("measurementPanel").GetComponentsInChildren<SensorWaveGraphic>();
        Check(graphs.Length == count, "Each used sensor must have one active graph; unused sensors must be hidden");
        var ids = new System.Collections.Generic.HashSet<string>();
        var sampleField = typeof(SensorWaveGraphic).GetField("samples", Flags);
        foreach (var graph in graphs) {
            Check(graph.signal == signal && graph.windowSeconds == window, "Signal and time-window buttons must apply to all graphs");
            var samples = (Sample[])sampleField.GetValue(graph);
            Check(samples.Length > 0, "Each graph must receive its sensor's history");
            string sensor = samples[0].Sensor;
            Check(ids.Add(sensor), "Different sensor graphs must not share the same sensor history");
            foreach (var sample in samples) Check(sample.Sensor == sensor, "A graph must never mix sensors");
        }
    }
    static void SeedGraphHistory()
    {
        var feet = Get<Array>("feet"); long now = Recording.Now;
        string[] limbs = { "左前すね", "右前すね", "左前足首", "左後足首", "左後すね", "右後すね" };
        for (int i = 0; i < feet.Length; i++) {
            object foot = feet.GetValue(i);
            if (foot.GetType().GetField("Device").GetValue(foot) == null) continue;
            var history = (System.Collections.Generic.Queue<Sample>)foot.GetType().GetField("History").GetValue(foot);
            history.Clear();
            for (int j = 0; j <= 500; j++) {
                float phase = j * .1f + i * .8f;
                history.Enqueue(new Sample { Side = limbs[i], Sensor = "TEST_" + i,
                    ReceivedTicks = now - (long)((500 - j) * .01 * System.Diagnostics.Stopwatch.Frequency),
                    Ax = Mathf.Sin(phase) * (1 + i * .2f), Ay = Mathf.Cos(phase), Az = 1, Qw = 1 });
            }
        }
    }
    static void Snapshot(string name)
    {
        Canvas canvas = Get<Canvas>("uiCanvas");
        canvas.GetComponent<CanvasScaler>().enabled = false; canvas.renderMode = RenderMode.WorldSpace;
        Prepare(); Canvas.ForceUpdateCanvases(); Call("LayoutUI");
        if (Get<bool>("measurementScreen")) Call("RefreshMeasurement");
        var safe = Get<RectTransform>("safeRoot");
        foreach (var graphic in canvas.GetComponentsInChildren<Graphic>()) graphic.SetAllDirty();
        Canvas.ForceUpdateCanvases();
        var font = Get<Font>("uiFont");
        foreach (char c in "左前すね右前すね左前足首左後足首左後すね右後すね計測装着方向走行条件保存日本語漢字かな度°−—") Check(font.HasCharacter(c), "Missing glyph " + c);
        var settings = new TextGenerationSettings();
        foreach (Text text in canvas.GetComponentsInChildren<Text>()) {
            if (string.IsNullOrEmpty(text.text)) continue;
            float width = text.rectTransform.rect.width, height = text.rectTransform.rect.height;
            var generator = new TextGenerator(); settings = text.GetGenerationSettings(new Vector2(width, height));
            generator.Populate(text.text, settings);
            Check(generator.characterCountVisible > 0, name + " text has no visible characters: " + text.text);
            float preferred = generator.GetPreferredHeight(text.text, settings) / text.pixelsPerUnit;
            if (preferred > height + .05f) throw new Exception(name + " text clipped: [" + text.text + "] needs " + preferred + " has " + height + " width " + width);
        }
        var bounds = new Vector3[4]; safe.GetWorldCorners(bounds);
        foreach (var button in canvas.GetComponentsInChildren<Button>()) {
            if (button.GetComponentInParent<ScrollRect>() != null) continue;
            var corners = new Vector3[4]; ((RectTransform)button.transform).GetWorldCorners(corners);
            Check(corners[0].y >= bounds[0].y - .1f && corners[2].y <= bounds[2].y + .1f, "Button outside safe area " + button.name);
            Check(((RectTransform)button.transform).rect.height >= 44, "Tap target too short " + button.name);
        }
        var cameraObject = new GameObject("UI Check Camera"); var camera = cameraObject.AddComponent<Camera>();
        camera.orthographic = true; camera.orthographicSize = previewSize.y * .5f; camera.transform.position = new Vector3(0,0,-10);
        camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.96f,.97f,.99f);
        int pixelWidth = Mathf.RoundToInt(previewSize.x * 2), pixelHeight = Mathf.RoundToInt(previewSize.y * 2);
        var target = new RenderTexture(pixelWidth,pixelHeight,24); camera.targetTexture = target;
        Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = target;
        var image = new Texture2D(pixelWidth,pixelHeight,TextureFormat.RGB24,false); image.ReadPixels(new Rect(0,0,pixelWidth,pixelHeight),0,0); image.Apply();
        Directory.CreateDirectory(PreviewRoot); File.WriteAllBytes(Path.Combine(PreviewRoot,name+".png"),image.EncodeToPNG());
        RenderTexture.active = null; camera.targetTexture = null; UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(cameraObject);
    }
}
