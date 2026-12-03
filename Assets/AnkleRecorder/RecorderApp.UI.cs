using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Mocopi.Sensor.DataReader;

namespace AnkleRecorder
{
    // Presentation only: sensor callbacks and CSV writing remain in RecorderApp.cs.
    public sealed partial class RecorderApp
    {
        Canvas uiCanvas;
        RectTransform safeRoot, connectionPanel, measurementPanel, selectorPanel;
        Font uiFont;
        Text statusText, elapsedText, selectorTitle;
        Button startButton, exportButton, backButton, shareButton, latestShareButton;
        readonly Button[] pairButtons = new Button[2];
        readonly Text[] pairTexts = new Text[2], previews = new Text[2];
        readonly SensorCheckGraphic[] checks = new SensorCheckGraphic[2];
        readonly Text[] cardStates = new Text[2];
        readonly Text[][] accelerationTexts = new Text[2][], angleTexts = new Text[2][];
        readonly SensorWaveGraphic[] accelerationWaves = new SensorWaveGraphic[2], rotationWaves = new SensorWaveGraphic[2];
        RectTransform sensorList;
        ScrollRect connectionScroll;
        InputField mountingInput, conditionsInput;
        bool measurementScreen;
        int selectingSide = -1;
        string sensorListSignature;
        float nextViewUpdate;
        double lastElapsedSeconds;
        GameObject ownedEventSystem;
        InputField lastFocusedInput;
        readonly Color ink = new Color(.10f, .14f, .19f);
        readonly Color muted = new Color(.33f, .38f, .44f);
        readonly Color accent = new Color(.04f, .36f, .63f);

        RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }
        void Stretch(RectTransform r, float left = 0, float bottom = 0, float right = 0, float top = 0)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = Vector2.one;
            r.offsetMin = new Vector2(left, bottom); r.offsetMax = new Vector2(-right, -top);
        }
        void Top(RectTransform r, float y, float height, float left = 0, float right = 0)
        {
            r.anchorMin = new Vector2(0, 1); r.anchorMax = Vector2.one; r.pivot = new Vector2(.5f, 1);
            r.offsetMin = new Vector2(left, -y - height); r.offsetMax = new Vector2(-right, -y);
        }
        Image Background(RectTransform r, Color color)
        {
            var image = r.gameObject.AddComponent<Image>(); image.color = color; return image;
        }
        Text Label(Transform parent, string value, int size = 18, Color? color = null)
        {
            var r = Rect("Text", parent); var t = r.gameObject.AddComponent<Text>();
            t.font = uiFont; t.fontSize = size; t.color = color ?? ink; t.text = value;
            t.supportRichText = false; t.resizeTextForBestFit = false; t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Wrap; t.verticalOverflow = VerticalWrapMode.Truncate;
            Stretch(r); return t;
        }
        Button ButtonAt(Transform parent, string title, Action action, bool primary = true)
        {
            var r = Rect(title, parent); Background(r, primary ? accent : new Color(.89f, .93f, .97f));
            var button = r.gameObject.AddComponent<Button>();
            button.targetGraphic = r.GetComponent<Image>();
            var colors = button.colors; colors.disabledColor = new Color(.73f, .76f, .80f); button.colors = colors;
            var label = Label(r, title, 20, primary ? Color.white : ink); label.alignment = TextAnchor.MiddleCenter;
            Stretch(label.rectTransform, 10, 0, 10, 0);
            button.onClick.AddListener(() => action()); return button;
        }
        ScrollRect Scroll(Transform parent, out RectTransform content)
        {
            var root = Rect("Scroll", parent); var scrollRect = root.gameObject.AddComponent<ScrollRect>();
            var viewport = Rect("Viewport", root); Stretch(viewport);
            Background(viewport, Color.white); viewport.gameObject.AddComponent<RectMask2D>();
            content = Rect("Content", viewport); content.anchorMin = new Vector2(0, 1); content.anchorMax = Vector2.one;
            content.pivot = new Vector2(.5f, 1); content.sizeDelta = Vector2.zero;
            scrollRect.viewport = viewport; scrollRect.content = content; scrollRect.horizontal = false;
            scrollRect.movementType = ScrollRect.MovementType.Clamped; return scrollRect;
        }
        InputField Input(Transform parent, string title, string initial, float y)
        {
            var caption = Label(parent, title); Top(caption.rectTransform, y, 26);
            var r = Rect(title, parent); Top(r, y + 30, 56); Background(r, new Color(.94f, .96f, .98f));
            var field = r.gameObject.AddComponent<InputField>();
            var text = Label(r, initial); text.alignment = TextAnchor.MiddleLeft; Stretch(text.rectTransform, 10, 6, 10, 6);
            var placeholder = Label(r, title, 18, muted); placeholder.alignment = TextAnchor.MiddleLeft; Stretch(placeholder.rectTransform, 10, 6, 10, 6);
            field.textComponent = text; field.placeholder = placeholder; field.text = initial;
            field.lineType = InputField.LineType.SingleLine;
            
            return field;
        }
        void BuildUI()
        {
            uiFont = Resources.Load<Font>("NotoSansCJKjp-Regular");
            if (uiFont == null) { Debug.LogError("同梱の日本語フォントが見つかりません。"); enabled = false; return; }
            var root = new GameObject("Recorder UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            uiCanvas = root.GetComponent<Canvas>(); uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(390, 844); scaler.matchWidthOrHeight = 0;
            Background((RectTransform)root.transform, new Color(.96f, .97f, .99f));
            if (EventSystem.current == null) ownedEventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            safeRoot = Rect("Safe Area", root.transform); Stretch(safeRoot);
            var header = Label(safeRoot, "両足首レコーダー", 22); Top(header.rectTransform, 4, 32);
            statusText = Label(safeRoot, "", 18, muted); Top(statusText.rectTransform, 40, 54);
            connectionPanel = Rect("Connection", safeRoot); Stretch(connectionPanel, 0, 0, 0, 106);
            measurementPanel = Rect("Measurement", safeRoot); Stretch(measurementPanel, 0, 0, 0, 106);
            BuildConnection(); BuildMeasurement(); BuildSelector();
        }
        void BuildConnection()
        {
            RectTransform content; connectionScroll = Scroll(connectionPanel, out content);
            Stretch((RectTransform)connectionScroll.transform, 0, 80);
            content.sizeDelta = new Vector2(0, 548);
            for (int row = 0; row < 2; row++)
            {
                int side = row == 0 ? 1 : 0; float y = row * 112;
                pairButtons[side] = ButtonAt(content, "", () => OpenSelector(side), false);
                Top((RectTransform)pairButtons[side].transform, y, 56);
                pairTexts[side] = pairButtons[side].GetComponentInChildren<Text>();
                Stretch(pairTexts[side].rectTransform, 8, 0, 40, 0);
                var check = Rect("Received check", pairButtons[side].transform);
                check.anchorMin = new Vector2(1, .5f); check.anchorMax = check.anchorMin;
                check.sizeDelta = new Vector2(24, 24); check.anchoredPosition = new Vector2(-22, 0);
                checks[side] = check.gameObject.AddComponent<SensorCheckGraphic>(); checks[side].raycastTarget = false;
                previews[side] = Label(content, "", 16, muted); Top(previews[side].rectTransform, y + 60, 48);
            }
            mountingInput = Input(content, "装着方向", mounting, 232);
            conditionsInput = Input(content, "走行条件", conditions, 330);
            mountingInput.onValueChanged.AddListener(value => mounting = value);
            conditionsInput.onValueChanged.AddListener(value => conditions = value);
#if UNITY_EDITOR
            var sim = ButtonAt(content, "模擬モード切替（実測ではない）", ToggleSimulation, false);
            Top((RectTransform)sim.transform, 430, 48);
#endif
            latestShareButton = ButtonAt(content, "前回の計測を共有", Share, false);
            Top((RectTransform)latestShareButton.transform, 490, 48);
            startButton = ButtonAt(connectionPanel, "スタート", () => {
                mountingInput.DeactivateInputField(); conditionsInput.DeactivateInputField();
                EventSystem.current.SetSelectedGameObject(null); StartRecording();
            });
            var r = (RectTransform)startButton.transform; Stretch(r, 0, 8); r.anchorMax = new Vector2(1, 0); r.offsetMax = new Vector2(0, 64);
        }
        void BuildMeasurement()
        {
            var cards = Rect("Cards", measurementPanel); Stretch(cards, 0, 150);
            for (int row = 0; row < 2; row++)
            {
                int side = row == 0 ? 1 : 0;
                var card = Rect(side == 1 ? "Right foot" : "Left foot", cards);
                card.anchorMin = new Vector2(0, row == 0 ? .5f : 0); card.anchorMax = new Vector2(1, row == 0 ? 1 : .5f);
                card.offsetMin = new Vector2(0, row == 0 ? 6 : 0); card.offsetMax = new Vector2(0, row == 0 ? 0 : -6);
                Background(card, Color.white);
                cardStates[side] = Label(card, "", 16); Top(cardStates[side].rectTransform, 4, 48, 8, 8);
                var accLabel = Label(card, "加速度 XYZ（SDK値・単位未確認）", 14, muted); Top(accLabel.rectTransform, 54, 22, 8, 8);
                accelerationTexts[side] = ValueRow(card, 78);
                var angleLabel = Label(card, "姿勢角 XYZ（度・関節角度ではない）", 14, muted); Top(angleLabel.rectTransform, 110, 22, 8, 8);
                angleTexts[side] = ValueRow(card, 134);
                // Remaining card height is divided equally between the two waveforms.
                var plots = Rect("Waves", card); Stretch(plots, 8, 6, 8, 166);
                for (int w = 0; w < 2; w++) {
                    var plot = Rect(w == 0 ? "Acceleration" : "Quaternion", plots);
                    plot.anchorMin = new Vector2(0, w == 0 ? .5f : 0); plot.anchorMax = new Vector2(1, w == 0 ? 1 : .5f);
                    plot.offsetMin = new Vector2(0, 1); plot.offsetMax = new Vector2(0, -1);
                    var wave = plot.gameObject.AddComponent<SensorWaveGraphic>(); wave.rotation = w == 1; wave.raycastTarget = false;
                    if (w == 0) accelerationWaves[side] = wave; else rotationWaves[side] = wave;
                    var legend = Label(plot, w == 0 ? "加速度 X赤 Y緑 Z青・自動スケール" : "姿勢 qx赤 qy緑 qz青 qw黄", 12, muted);
                    Top(legend.rectTransform, 0, 18, 4, 4);
                }
            }
            elapsedText = Label(measurementPanel, "", 18); var er = elapsedText.rectTransform;
            Stretch(er, 0, 112); er.anchorMax = new Vector2(1, 0); er.offsetMax = new Vector2(0, 144);
            exportButton = ButtonAt(measurementPanel, "CSV出力", () => { StopRecording(true, "user_stop"); if (!string.IsNullOrEmpty(lastFolder)) Share(); });
            var r = (RectTransform)exportButton.transform; Stretch(r, 0, 48); r.anchorMax = new Vector2(1, 0); r.offsetMax = new Vector2(0, 104);
            shareButton = ButtonAt(measurementPanel, "再共有", Share);
            r = (RectTransform)shareButton.transform; Stretch(r, 0, 48); r.anchorMax = new Vector2(1, 0); r.offsetMax = new Vector2(0, 104);
            backButton = ButtonAt(measurementPanel, "接続画面へ", () => measurementScreen = false, false);
            r = (RectTransform)backButton.transform; Stretch(r); r.anchorMax = new Vector2(1, 0); r.offsetMax = new Vector2(0, 44);
        }
        void BuildSelector()
        {
            selectorPanel = Rect("Sensor selection", safeRoot); Stretch(selectorPanel, 0, 0, 0, 106); Background(selectorPanel, Color.white);
            selectorTitle = Label(selectorPanel, "", 20); Top(selectorTitle.rectTransform, 0, 62);
            RectTransform content; var scroll = Scroll(selectorPanel, out content); sensorList = content;
            Stretch((RectTransform)scroll.transform, 0, 72, 0, 74);
            var close = ButtonAt(selectorPanel, "戻る", CloseSelector, false);
            var r = (RectTransform)close.transform; Stretch(r, 0, 8); r.anchorMax = new Vector2(1, 0); r.offsetMax = new Vector2(0, 64);
            selectorPanel.gameObject.SetActive(false);
        }
        void OpenSelector(int side)
        {
            if (Active || simulation) return;
            selectingSide = side; sensorListSignature = null;
            selectorTitle.text = (side == 1 ? "右足" : "左足") + "のセンサーを選択\n名前・識別子を確認してください";
            if (ready && !scanning) { reader.StartScan(); scanning = true; }
        }
        void CloseSelector()
        {
            selectingSide = -1;
            if (scanning) { reader.StopScan(); scanning = false; }
        }
        void RefreshSensorList()
        {
            var found = new List<Device>(devices.Values); found.Sort((a, b) => string.CompareOrdinal(a.Address, b.Address));
            string signature = selectingSide + ":" + ready;
            foreach (var d in found) signature += "|" + d.Address + ":" + d.Name + ":" + (feet[1 - selectingSide].Device?.Address == d.Address);
            if (signature == sensorListSignature) return;
            sensorListSignature = signature;
            foreach (Transform child in sensorList) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            float y = 0;
            if (found.Count == 0) { var empty = Label(sensorList, ready ? "センサー探索中…\nセンサーの電源を入れてください。" : "Bluetoothを利用できません。\niPhoneの設定と使用許可を確認してください。"); Top(empty.rectTransform, 0, 100); y = 100; }
            foreach (var d in found) {
                bool occupied = feet[1 - selectingSide].Device?.Address == d.Address;
                var button = ButtonAt(sensorList, d.Name + "\n" + d.Address + (occupied ? "\n反対の足に割当済み" : ""), () => { Assign(d, selectingSide); CloseSelector(); }, false);
                button.GetComponentInChildren<Text>().fontSize = 16;
                var label = button.GetComponentInChildren<Text>();
                float width = Mathf.Max(200, safeRoot.rect.width - 20);
                var generator = new TextGenerator();
                float height = Mathf.Max(104, generator.GetPreferredHeight(label.text, label.GetGenerationSettings(new Vector2(width, 0))) / label.pixelsPerUnit + 16);
                Top((RectTransform)button.transform, y, height); button.interactable = !occupied && ready; y += height + 12;
            }
            sensorList.sizeDelta = new Vector2(0, y);
        }
        Text[] ValueRow(Transform parent, float y)
        {
            var row = Rect("XYZ values", parent); Top(row, y, 32, 8, 8);
            var result = new Text[3];
            for (int i = 0; i < 3; i++) {
                result[i] = Label(row, "", 20);
                var r = result[i].rectTransform; r.anchorMin = new Vector2(i / 3f, 0); r.anchorMax = new Vector2((i + 1) / 3f, 1); r.offsetMin = r.offsetMax = Vector2.zero;
            }
            return result;
        }
        void SetValues(Text[] labels, Vector3? value, int digits, bool fresh)
        {
            for (int i = 0; i < 3; i++) {
                labels[i].text = "XYZ"[i] + " " + (value.HasValue ? value.Value[i].ToString("F" + digits, CultureInfo.InvariantCulture) : "—");
                labels[i].color = fresh ? ink : muted;
            }
        }
        static string CompactName(string name)
        {
            int[] elements = StringInfo.ParseCombiningCharacters(name);
            return elements.Length <= 10 ? name : name.Substring(0, elements[10]) + "…";
        }
        static string Numbers(float x, float y, float z, int digits)
        {
            string format = "F" + digits;
            return "X " + x.ToString(format, CultureInfo.InvariantCulture) + "    Y " + y.ToString(format, CultureInfo.InvariantCulture) + "    Z " + z.ToString(format, CultureInfo.InvariantCulture);
        }
        static float SignedAngle(float value) => Mathf.Repeat(value + 180, 360) - 180;
        void RefreshUI()
        {
            if (uiCanvas == null) return;
            Rect safe = Screen.safeArea;
            safeRoot.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height);
            safeRoot.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height);
            safeRoot.offsetMin = new Vector2(16, 0); safeRoot.offsetMax = new Vector2(-16, 0);
            InputField focused = mountingInput.isFocused ? mountingInput : conditionsInput.isFocused ? conditionsInput : null;
            if (focused != null && focused != lastFocusedInput) connectionScroll.verticalNormalizedPosition = 0;
            lastFocusedInput = focused;
            // Avoid the on-screen keyboard covering the condition fields.
            float keyboardHeight = TouchScreenKeyboard.visible ? (TouchScreenKeyboard.area.height > 0 ? TouchScreenKeyboard.area.height : Screen.height * .42f) / uiCanvas.scaleFactor : 0;
            Stretch((RectTransform)connectionScroll.transform, 0, Mathf.Max(80, keyboardHeight));
            connectionPanel.gameObject.SetActive(!measurementScreen && selectingSide < 0);
            measurementPanel.gameObject.SetActive(measurementScreen);
            selectorPanel.gameObject.SetActive(selectingSide >= 0);
            statusText.text = status;
            latestShareButton.gameObject.SetActive(!string.IsNullOrEmpty(lastFolder));
            startButton.interactable = Fresh(feet[0]) && Fresh(feet[1]) && !Active;
            exportButton.gameObject.SetActive(Active); shareButton.gameObject.SetActive(!Active);
            shareButton.interactable = !string.IsNullOrEmpty(lastFolder); backButton.gameObject.SetActive(!Active);
            if (selectingSide >= 0) RefreshSensorList();
            if (Time.unscaledTime < nextViewUpdate) return; nextViewUpdate = Time.unscaledTime + .1f;
            elapsedText.text = Active ? "計測中  " + Recording.Seconds(Recording.Now - recording.StartTicks).ToString("F1") + " 秒" : "計測終了  " + lastElapsedSeconds.ToString("F1") + " 秒";
            for (int side = 0; side < 2; side++) {
                var foot = feet[side]; bool fresh = Fresh(foot);
                string state = fresh ? "受信中" : foot.Connected ? (foot.Last == 0 ? "受信待ち" : "更新停止") : foot.Connecting ? "接続中" : "未接続";
                pairTexts[side].text = (side == 1 ? "右足" : "左足") + "ペアリング・" + state;
                pairButtons[side].interactable = !Active && !simulation;
                checks[side].gameObject.SetActive(fresh);
                Sample[] samples; lock (foot) samples = foot.History.ToArray();
                Sample latest = samples.Length == 0 ? null : samples[samples.Length - 1];
                string age = latest == null ? "未受信" : "最終受信 " + Recording.Seconds(Recording.Now - latest.ReceivedTicks).ToString("F1") + "秒前";
                cardStates[side].text = (side == 1 ? "右足" : "左足") + "・" + state + "\n" + age;
                var acc = latest == null ? "X —    Y —    Z —" : Numbers(latest.Ax, latest.Ay, latest.Az, 3);
                SetValues(accelerationTexts[side], latest == null ? (Vector3?)null : new Vector3(latest.Ax, latest.Ay, latest.Az), 3, fresh);
                Vector3? angleValues = null;
                if (latest != null) { var a = new Quaternion(latest.Qx, latest.Qy, latest.Qz, latest.Qw).eulerAngles; angleValues = new Vector3(SignedAngle(a.x), SignedAngle(a.y), SignedAngle(a.z)); }
                SetValues(angleTexts[side], angleValues, 1, fresh);
                previews[side].text = CompactName(foot.Device?.Name ?? "センサー未選択") + " / " + age + "\n" + acc;
                accelerationWaves[side].SetSamples(samples); rotationWaves[side].SetSamples(samples);
            }
        }
#if UNITY_EDITOR
        void ToggleSimulation()
        {
            if (Active) return;
            if (scanning) { reader.StopScan(); scanning = false; }
            if (!simulation) foreach (var foot in feet) if (foot.Device != null) reader.Disconnect(foot.Device);
            simulation = !simulation;
            lock (recordingGate) for (int i = 0; i < 2; i++) feet[i] = new Foot { Device = simulation ? new Device("SIM_" + i, "Simulation") : null, Connected = simulation };
            status = simulation ? "模擬モード（実測ではありません）" : "模擬モード終了";
        }
#endif
    }
}
