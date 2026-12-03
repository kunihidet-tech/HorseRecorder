using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UI;
using UnityEditor;
using UnityEditor.SceneManagement;
using AnkleRecorder;

public static class RecorderUiChecks
{
    static RecorderApp app;
    static readonly System.Collections.Generic.List<string> createdFolders = new System.Collections.Generic.List<string>();
    static readonly string PreviewRoot = Path.GetFullPath("Builds/UIPreview");
    const BindingFlags Flags = BindingFlags.NonPublic | BindingFlags.Instance;
    static void Call(string method, params object[] args) => typeof(RecorderApp).GetMethod(method, Flags).Invoke(app, args);
    static T Get<T>(string name) => (T)typeof(RecorderApp).GetField(name, Flags).GetValue(app);
    static void Refresh() { Prepare(); typeof(RecorderApp).GetField("nextViewUpdate", Flags).SetValue(app, 0f); Call("RefreshUI"); Prepare(); Canvas.ForceUpdateCanvases(); }
    static void Prepare()
    {
        var canvas = Get<Canvas>("uiCanvas"); canvas.GetComponent<CanvasScaler>().enabled = false; canvas.renderMode = RenderMode.WorldSpace;
        var root = (RectTransform)canvas.transform; root.sizeDelta = new Vector2(390,844); root.position = Vector3.zero; root.localScale = Vector3.one;
        var safe = Get<RectTransform>("safeRoot"); safe.anchorMin = new Vector2(0,34f/844); safe.anchorMax = new Vector2(1,797f/844);
        safe.offsetMin = new Vector2(16,0); safe.offsetMax = new Vector2(-16,0);
    }
    static void Check(bool condition, string message) { if (!condition) throw new Exception(message); }
    public static void Run()
    {
        try {
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var reader = new GameObject("Test Reader").AddComponent<Mocopi.Sensor.DataReader.MocopiSensorDataReader>();
            typeof(Mocopi.Sensor.DataReader.MocopiSensorDataReader).GetField("_instance", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, reader);
            app = new GameObject("Test Recorder").AddComponent<RecorderApp>(); Call("Start"); Refresh();
            Check(!Get<Button>("startButton").interactable, "Start must be disabled without two sensors");
            Snapshot("connection-empty");
            Call("ToggleSimulation"); Call("Update"); Refresh();
            Check(Get<Button>("startButton").interactable, "Start must be enabled after receiving both simulated sensors");
            Snapshot("connection-ready");
            Call("StartRecording");
            for (int j = 0; j < 240; j++) for (int i = 0; i < 2; i++) {
                float phase = j * .06f + i;
                Call("Received", new Mocopi.Sensor.DataReader.SensorData(new Mocopi.Sensor.DataReader.Device("SIM_" + i,"Simulation"), Recording.Now,
                    new Vector3(Mathf.Sin(phase),Mathf.Cos(phase),.5f * Mathf.Sin(phase * 2)), Quaternion.Euler(10 * Mathf.Sin(phase),20*Mathf.Cos(phase),30*Mathf.Sin(phase))));
            }
            Refresh(); Check(app.Active, "Recording must start");
            Snapshot("measurement");
            Call("Connection", new Mocopi.Sensor.DataReader.Device("SIM_1","Simulation"), Mocopi.Sensor.DataReader.MocopiSensorDataReader.ConnectionState.DISCONNECTED);
            typeof(RecorderApp).GetField("nextSimulation", Flags).SetValue(app, double.MaxValue);
            Call("Update"); Refresh();
            Check(!app.Active && Get<bool>("measurementScreen"), "Unexpected stop must stay on measurement screen");
            Check(Get<Button>("shareButton").interactable, "Incomplete recording must be shareable");
            createdFolders.Add(Get<string>("lastFolder"));
            Snapshot("incomplete");
            Call("ToggleSimulation"); Call("ToggleSimulation");
            typeof(RecorderApp).GetField("nextSimulation", Flags).SetValue(app, 0d);
            Call("Update"); Call("StartRecording"); Call("StopRecording", true, "user_stop"); Refresh();
            string folder = Get<string>("lastFolder"); createdFolders.Add(folder);
            Check(File.Exists(Path.Combine(folder,"samples.csv")), "Missing CSV");
            Check(File.ReadAllText(Path.Combine(folder,"status.json")).Contains("\"complete\":true"), "Normal stop must be complete");
            Snapshot("saved");
            Call("ToggleSimulation");
            typeof(RecorderApp).GetField("measurementScreen", Flags).SetValue(app, false);
            typeof(RecorderApp).GetField("ready", Flags).SetValue(app, true);
            var first = new Mocopi.Sensor.DataReader.Device("TEST-A", "右足用センサー");
            var second = new Mocopi.Sensor.DataReader.Device("TEST-B", "左足用センサー");
            Call("Found", first); Call("Found", second); Call("Update");
            Call("Assign", first, 1); Call("Assign", first, 0);
            var feet = Get<Array>("feet");
            Check(feet.GetValue(0).GetType().GetField("Device").GetValue(feet.GetValue(0)) == null, "Duplicate assignment must be rejected");
            Call("OpenSelector", 0); Refresh();
            var choices = Get<RectTransform>("sensorList").GetComponentsInChildren<Button>();
            Check(choices.Length == 2 && !choices[0].interactable && choices[1].interactable, "Occupied sensor must be disabled");
            Snapshot("sensor-selection"); Call("CloseSelector");
            Call("ToggleSimulation"); typeof(RecorderApp).GetField("nextSimulation", Flags).SetValue(app, 0d);
            Call("Update"); Call("StartRecording");
            typeof(RecorderApp).GetField("nextSimulation", Flags).SetValue(app, double.MaxValue);
            feet = Get<Array>("feet");
            foreach (var foot in feet) foot.GetType().GetField("Last").SetValue(foot, Recording.Now - 3 * System.Diagnostics.Stopwatch.Frequency);
            Call("Update"); Refresh(); Check(!app.Active, "Three seconds of silence must stop recording");
            Check(Get<string>("status").Contains("受信停止"), "Timeout reason must be visible");
            createdFolders.Add(Get<string>("lastFolder"));
            Snapshot("timeout");
            foreach (string path in createdFolders) Directory.Delete(path, true);
            Debug.Log("UI_CHECK_PASS: Japanese glyphs, text bounds, safe area, empty/ready/recording/incomplete/saved states, CSV save");
            UnityEngine.Object.DestroyImmediate(app.gameObject);
            EditorApplication.Exit(0);
        } catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }
    static void Snapshot(string name)
    {
        Canvas canvas = Get<Canvas>("uiCanvas");
        canvas.GetComponent<CanvasScaler>().enabled = false; canvas.renderMode = RenderMode.WorldSpace;
        var root = (RectTransform)canvas.transform; root.sizeDelta = new Vector2(390,844); root.position = Vector3.zero; root.localScale = Vector3.one;
        var safe = Get<RectTransform>("safeRoot"); safe.anchorMin = new Vector2(0,34f/844); safe.anchorMax = new Vector2(1,797f/844);
        safe.offsetMin = new Vector2(16,0); safe.offsetMax = new Vector2(-16,0);
        foreach (var graphic in canvas.GetComponentsInChildren<Graphic>()) graphic.SetAllDirty();
        Canvas.ForceUpdateCanvases();
        var font = Get<Font>("uiFont");
        foreach (char c in "右足左足計測装着方向走行条件保存日本語漢字かな度°−—") Check(font.HasCharacter(c), "Missing glyph " + c);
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
        camera.orthographic = true; camera.orthographicSize = 422; camera.transform.position = new Vector3(0,0,-10);
        camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.96f,.97f,.99f);
        var target = new RenderTexture(1170,2532,24); camera.targetTexture = target;
        Canvas.ForceUpdateCanvases(); camera.Render(); RenderTexture.active = target;
        var image = new Texture2D(1170,2532,TextureFormat.RGB24,false); image.ReadPixels(new Rect(0,0,1170,2532),0,0); image.Apply();
        Directory.CreateDirectory(PreviewRoot); File.WriteAllBytes(Path.Combine(PreviewRoot,name+".png"),image.EncodeToPNG());
        RenderTexture.active = null; camera.targetTexture = null; UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(image); UnityEngine.Object.DestroyImmediate(cameraObject);
    }
}
