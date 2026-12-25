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
        RectTransform safeRoot, connectionPanel, measurementPanel, selectorPanel, sensorList, measurementContent;
        Font uiFont;
        Text statusText, selectorTitle, graphNote;
        readonly Text[] pairTexts = new Text[6];
        readonly RectTransform[] sensorCards = new RectTransform[6];
        readonly Text[] sensorTitles = new Text[6], sensorValues = new Text[6];
        readonly SensorWaveGraphic[] sensorWaves = new SensorWaveGraphic[6];
        ScrollRect measurementScroll;
        Button signalButton, windowButton, graphButton, detailsButton, stopButton, shareButton, backButton;
        readonly MarkerButton[] markerButtons = new MarkerButton[2];
        Text markerFeedback;
        Button startButton, markerTabButton;
        RectTransform markerPanel, savePanel;
        Button saveConfirm;
        string saveLabel;
        bool markerTab;
        Image syncFlash;
        bool measurementScreen, graphEnabled = true, showSensorDetails;
        Vector2 lastLayoutSize;
        bool lastLayoutMeasurement;
        float lastHeaderHeight;
        int selectingSide = -1, signal;
        float window = 5, nextViewUpdate;
        double lastElapsedSeconds;
        GameObject ownedEventSystem;
        readonly Color ink = new Color(.10f, .14f, .19f), muted = new Color(.33f, .38f, .44f), accent = new Color(.04f, .36f, .63f);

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
        void Bottom(RectTransform r, float y, float height)
        {
            r.anchorMin = Vector2.zero; r.anchorMax = new Vector2(1, 0); r.pivot = new Vector2(.5f, 0);
            r.offsetMin = new Vector2(0, y); r.offsetMax = new Vector2(0, y + height);
        }
        void Column(RectTransform r, int index, int count, float gap = 6)
        {
            r.anchorMin = new Vector2(index / (float)count, r.anchorMin.y);
            r.anchorMax = new Vector2((index + 1) / (float)count, r.anchorMax.y);
            r.offsetMin = new Vector2(index == 0 ? 0 : gap * .5f, r.offsetMin.y);
            r.offsetMax = new Vector2(index == count - 1 ? 0 : -gap * .5f, r.offsetMax.y);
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
            var button = CreateButton<Button>(parent, title, primary);
            button.onClick.AddListener(() => action()); return button;
        }
        T CreateButton<T>(Transform parent, string title, bool primary) where T : Button
        {
            var r = Rect(title, parent); Background(r, primary ? accent : new Color(.89f, .93f, .97f));
            var button = r.gameObject.AddComponent<T>();
            button.targetGraphic = r.GetComponent<Image>();
            var colors = button.colors; colors.disabledColor = new Color(.73f, .76f, .80f); button.colors = colors;
            var label = Label(r, title, 20, primary ? Color.white : ink); label.alignment = TextAnchor.MiddleCenter;
            Stretch(label.rectTransform, 10, 0, 10, 0);
            return button;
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
            var root = new GameObject("Horse IMU UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            uiCanvas = root.GetComponent<Canvas>(); uiCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = root.GetComponent<CanvasScaler>(); scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            // Keep the short side in tablet UI units in both portrait and landscape.
            scaler.referenceResolution = new Vector2(768, 768); scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            Background((RectTransform)root.transform, Color.white);
            if (EventSystem.current == null) ownedEventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            safeRoot = Rect("Safe Area", root.transform); Stretch(safeRoot);
            statusText = Label(safeRoot, "", 16); Top(statusText.rectTransform, 0, 90);
            connectionPanel = Rect("Setup", safeRoot); Stretch(connectionPanel, 0, 0, 0, 94);
            RectTransform content; var scroll = Scroll(connectionPanel, out content); Stretch((RectTransform)scroll.transform);
            for (int i = 0; i < feet.Length; i++) {
                int index = i;
                var button = ButtonAt(content, Limbs[i], () => OpenSelector(index), false);
                Top((RectTransform)button.transform, i * 64, 56); pairTexts[i] = button.GetComponentInChildren<Text>();
            }
            float y = 390;
            for (int i=0;i<feet.Length;i++) {
                int slot=i;
                if (i>=4) {
                    var location = ButtonAt(content, Limbs[i]+" 装着位置: "+placements[i], () => {}, false);
                    location.onClick.AddListener(() => {
                        if (Busy) return;
                        string[] options = { "右前脚", "左前脚", "右後脚", "左後脚", "手持ち", "未使用", "その他" };
                        placements[slot] = options[(Array.IndexOf(options,placements[slot])+1)%options.Length];
                        location.GetComponentInChildren<Text>().text = Limbs[slot]+" 装着位置: "+placements[slot];
                    });
                    Top((RectTransform)location.transform,y,56); y+=64;
                }
                AddField(content, Limbs[i]+" 詳細位置（管／繋など）", "", v => { if (!Busy) details[slot]=v; }, ref y);
            }
            PutButton(content, "目標FPS 30 / 60 / 120 切替", () => { QualitySettings.vSyncCount = 0; Application.targetFrameRate = Application.targetFrameRate == 30 ? 60 : Application.targetFrameRate == 60 ? 120 : 30; status = "目標FPS：" + Application.targetFrameRate; }, y); y += 64;
            AddField(content, "馬ID", horseId, v => horseId = v, ref y);
            AddField(content, "試行番号", trial, v => trial = v, ref y);
            AddField(content, "歩様（停止・常歩・速歩・駈歩）", gait, v => gait = v, ref y);
            AddField(content, "騎乗条件", conditions, v => conditions = v, ref y);
            AddField(content, "地面", ground, v => ground = v, ref y);
            AddField(content, "装着方向", mounting, v => mounting = v, ref y);
            AddField(content, "備考", notes, v => notes = v, ref y);
            PutButton(content, "計測開始（1台以上）", StartRecording, y); y += 64;
            PutButton(content, "計測画面へ", Share, y);
            content.sizeDelta = new Vector2(0, y + 64);
            BuildMeasurement();
            selectorPanel = Rect("Select sensor", safeRoot); Stretch(selectorPanel, 0, 0, 0, 94); Background(selectorPanel, Color.white);
            selectorTitle = Label(selectorPanel, "", 18); Top(selectorTitle.rectTransform, 0, 44);
            RectTransform list; var ls = Scroll(selectorPanel, out list); sensorList = list;
            Stretch((RectTransform)ls.transform, 0, 130, 0, 50);
            var disconnect = ButtonAt(selectorPanel, "割当解除・切断", () => { DisconnectSlot(selectingSide); CloseSelector(); }, false);
            var dr = (RectTransform)disconnect.transform; Top(dr, 0, 56); dr.anchorMin = new Vector2(0, 0); dr.anchorMax = new Vector2(1, 0); dr.anchoredPosition = new Vector2(0, 126);
            var close = ButtonAt(selectorPanel, "戻る", CloseSelector, false); var cr = (RectTransform)close.transform;
            Top(cr, 0, 56); cr.anchorMin = new Vector2(0, 0); cr.anchorMax = new Vector2(1, 0); cr.anchoredPosition = new Vector2(0, 62);
            // Full-screen, above every panel, while letting repeated marker taps through.
            var flash = Rect("Video sync flash", uiCanvas.transform); Stretch(flash);
            syncFlash = Background(flash, new Color(0, .85f, 1)); syncFlash.raycastTarget = false; syncFlash.enabled = false;
        }
        void BuildMeasurement()
        {
            measurementPanel = Rect("Measurement", safeRoot); Stretch(measurementPanel, 0, 0, 0, 94);
            signalButton = ButtonAt(measurementPanel, "", () => { signal = (signal + 1) % 4; nextViewUpdate = 0; }, false);
            windowButton = ButtonAt(measurementPanel, "", () => { window = window == 1 ? 3 : window == 3 ? 5 : window == 5 ? 10 : 1; nextViewUpdate = 0; }, false);
            graphButton = ButtonAt(measurementPanel, "", () => { graphEnabled = !graphEnabled; nextViewUpdate = 0; }, false);
            detailsButton = ButtonAt(measurementPanel, "", () => { showSensorDetails = !showSensorDetails; nextViewUpdate = 0; }, false);
            graphNote = Label(measurementPanel, "加速度：SDK単位未確認 / 各図自動スケール", 12, muted);
            // Only the sensor cards scroll; graph controls and recording controls stay visible.
            measurementScroll = Scroll(measurementPanel, out measurementContent);
            for (int i = 0; i < feet.Length; i++) {
                var card = sensorCards[i] = Rect(Limbs[i] + " sensor", measurementContent);
                Background(card, new Color(.97f, .98f, 1));
                sensorTitles[i] = Label(card, "", 14); Top(sensorTitles[i].rectTransform, 6, 44, 8, 8);
                var plot = Rect(Limbs[i] + " graph", card);
                sensorWaves[i] = plot.gameObject.AddComponent<SensorWaveGraphic>(); sensorWaves[i].raycastTarget = false;
                sensorValues[i] = Label(card, "", 13);
                card.gameObject.SetActive(false);
            }
            markerFeedback = Label(measurementPanel, "", 12, muted);
            markerPanel = Rect("Marker tab", measurementPanel); Stretch(markerPanel,0,156,0,70);
            for (int i=0;i<2;i++) {
                int side=i; string label=i==0 ? "左前" : "右前";
                var button=markerButtons[i]=CreateButton<MarkerButton>(markerPanel,label,false);
                Stretch((RectTransform)button.transform); Column((RectTransform)button.transform,i,2,0);
                button.GetComponentInChildren<Text>().fontSize=72;
                button.Pressed += (ticks,utc) => RecordMarker("hoof_contact_manual_observer",label,ticks,utc);
            }
            markerTabButton=ButtonAt(measurementPanel,"波形 / マーカー",()=>{markerTab=!markerTab;},false);
            startButton=ButtonAt(measurementPanel,"スタート",StartRecording);
            stopButton = ButtonAt(measurementPanel, "ストップ", () => StopRecording(true, "user_stop"));

            backButton = ButtonAt(measurementPanel, "設定へ", () => { if (!Active) measurementScreen = false; }, false);
            savePanel=Rect("Save or discard",safeRoot); Stretch(savePanel); Background(savePanel,Color.white);
            var title=Label(savePanel,"保存ラベルを選択してください",26); Top(title.rectTransform,20,50);
            string[] labels={ "常歩", "速歩", "駈歩", "混合", "ボツ" };
            for(int i=0;i<labels.Length;i++) {
                string label=labels[i]; var b=ButtonAt(savePanel,label,()=>{saveLabel=label; saveConfirm.GetComponentInChildren<Text>().text=label+"：本体に保存";},false);
                Top((RectTransform)b.transform,85+i*62,54);
            }
            saveConfirm=ButtonAt(savePanel,"本体に保存",()=>ResolveRecording(true)); Top((RectTransform)saveConfirm.transform,410,56);
            var discard=ButtonAt(savePanel,"保存しない",()=>ResolveRecording(false),false); Top((RectTransform)discard.transform,480,56);
            var error=Label(savePanel,"",16); Top(error.rectTransform,550,100); error.gameObject.name="SaveStatus";

        }
        void LayoutUI()
        {
            Vector2 size = safeRoot.rect.size;
            bool wide = size.x >= 700;
            statusText.fontSize = 13;
            float header = Mathf.Clamp(statusText.preferredHeight, measurementScreen && wide ? 28 : 44, 80);
            if (size == lastLayoutSize && measurementScreen == lastLayoutMeasurement && Mathf.Approximately(header, lastHeaderHeight)) return;
            lastLayoutSize = size; lastLayoutMeasurement = measurementScreen; lastHeaderHeight = header;
            Top(statusText.rectTransform, 0, header);
            Stretch(connectionPanel, 0, 0, 0, header + 4);
            Stretch(measurementPanel, 0, 0, 0, header + 4);
            Stretch(selectorPanel, 0, 0, 0, header + 4);
            var controls = new[] { signalButton, windowButton, graphButton, detailsButton };
            for (int i = 0; i < controls.Length; i++) {
                var rect = (RectTransform)controls[i].transform;
                Top(rect, 0, 44); Column(rect, i, controls.Length);
                var label = controls[i].GetComponentInChildren<Text>(); label.fontSize = 14;
                Stretch(label.rectTransform, 6, 0, 6, 0);
            }
            Top(graphNote.rectTransform, 48, 18);
            Stretch((RectTransform)measurementScroll.transform, 0, wide ? 80 : 132, 0, 70);
            Bottom((RectTransform)markerTabButton.transform,68,44);
            var actions = new[] { startButton, stopButton, backButton };
            for(int i=0;i<actions.Length;i++) { Bottom((RectTransform)actions[i].transform,8,44); Column((RectTransform)actions[i].transform,i,3); }
            Bottom(markerFeedback.rectTransform,116,30);
        }
        void LayoutSensorCards(int count)
        {
            float width = measurementScroll.viewport.rect.width;
            int columns = count >= 5 && width >= 960 ? 3 : count > 1 && width >= 700 ? 2 : 1;
            int rows = Mathf.CeilToInt(count / (float)columns);
            float availableHeight = measurementScroll.viewport.rect.height;
            float cardHeight = rows == 0 ? 0 : Mathf.Clamp((availableHeight - (rows - 1) * 8) / rows,
                showSensorDetails ? 340 : 174, count <= 2 ? 480 : 360);
            int visible = 0;
            for (int i = 0; i < sensorCards.Length; i++) {
                if (!sensorCards[i].gameObject.activeSelf) continue;
                Top(sensorCards[i], (visible / columns) * (cardHeight + 8), cardHeight);
                Column(sensorCards[i], visible % columns, columns, 8);
                float valuesHeight = showSensorDetails ? 160 : 36;
                float plotHeight = cardHeight - 48 - valuesHeight - 14;
                Top(sensorWaves[i].rectTransform, 48, plotHeight, 8, 8);
                Top(sensorValues[i].rectTransform, 48 + plotHeight + 6, valuesHeight, 8, 8);
                sensorValues[i].fontSize = showSensorDetails ? 13 : 12;
                visible++;
            }
            measurementContent.sizeDelta = new Vector2(0, rows == 0 ? 0 : rows * cardHeight + (rows - 1) * 8);
        }
        void AddField(Transform parent, string title, string initial, Action<string> setter, ref float y) { var field = Input(parent, title, initial, y); field.onValueChanged.AddListener(v => setter(v)); y += 98; }
        void PutButton(Transform parent, string title, Action action, float y) { var b = ButtonAt(parent, title, action, false); b.GetComponentInChildren<Text>().fontSize = 17; Top((RectTransform)b.transform, y, 56); }
        void OpenSelector(int index) { if (Busy) return; selectingSide = index; selectorTitle.text = Numbers[index]+" / "+Limbs[index] + "：本体番号を確認しSDK IDを登録"; if (ready && !scanning) { reader.StartScan(); scanning = true; } RefreshSensorList(); }
        void CloseSelector() { selectingSide = -1; if (scanning) { reader.StopScan(); scanning = false; } }
        string listSignature;
        void RefreshSensorList()
        {
            string signature = selectingSide + ":" + ready + ":" + devices.Count;
            if (signature == listSignature) return; listSignature = signature;
            foreach (Transform child in sensorList) { child.gameObject.SetActive(false); Destroy(child.gameObject); }
            float y = 0;
            foreach (var device in devices.Values) {
                var d = device;
                bool used = Array.Exists(feet, f => f != feet[selectingSide] && f.Device?.Address == d.Address);
                var b = ButtonAt(sensorList, d.Name + "\n" + d.Address + (used ? "（割当済み）" : ""), () => { Assign(d, selectingSide); CloseSelector(); }, false);
                b.GetComponentInChildren<Text>().fontSize = 14; Top((RectTransform)b.transform, y, 100); b.interactable = !used && ready && !Busy; y += 110;
            }
            if (y == 0) { var t = Label(sensorList, ready ? "検索中…電源を確認してください" : "Bluetoothの許可・設定を確認してください"); Top(t.rectTransform, 0, 100); y = 100; }
            sensorList.sizeDelta = new Vector2(0, y);
        }
        void RefreshUI()
        {
            if (uiCanvas == null) return;
            if (syncFlash.enabled && Recording.Now >= flashUntilTicks) syncFlash.enabled = false;
            var safe = Screen.safeArea; safeRoot.anchorMin = new Vector2(safe.xMin / Screen.width, safe.yMin / Screen.height); safeRoot.anchorMax = new Vector2(safe.xMax / Screen.width, safe.yMax / Screen.height); safeRoot.offsetMin = new Vector2(12, 0); safeRoot.offsetMax = new Vector2(-12, 0);
            LayoutUI();
            connectionPanel.gameObject.SetActive(!measurementScreen && selectingSide < 0);
            if (measurementScreen && !measurementPanel.gameObject.activeSelf) measurementScroll.verticalNormalizedPosition = 1;
            measurementPanel.gameObject.SetActive(measurementScreen); selectorPanel.gameObject.SetActive(selectingSide >= 0);
            stopButton.interactable = Active;
            startButton.interactable = !Busy;
            savePanel.gameObject.SetActive(pendingRecording != null);
            saveConfirm.interactable = saveLabel != null;
            savePanel.Find("SaveStatus").GetComponent<Text>().text=status;
            markerPanel.gameObject.SetActive(markerTab);
            measurementScroll.gameObject.SetActive(!markerTab);
            for(int i=0;i<2;i++) markerButtons[i].GetComponent<Image>().color = Time.unscaledTime < markerFlashUntil[i] ? new Color(.2f,.85f,.4f) : new Color(.89f,.93f,.97f);
            backButton.interactable = !Busy;
            foreach (var button in markerButtons) button.interactable = Active;
            if (selectingSide >= 0) RefreshSensorList();
            if (Time.unscaledTime < nextViewUpdate) return; nextViewUpdate = Time.unscaledTime + .1f;
            long total = 0; int connected = 0;
            lock (recordingGate) for (int i = 0; i < feet.Length; i++) { total += feet[i].Stats.Count; if (feet[i].Connected) connected++; pairTexts[i].text = Numbers[i]+" / "+Limbs[i]+" / "+placements[i] + "：" + (Fresh(feet[i]) ? "受信中" : feet[i].Connecting ? "接続中" : feet[i].Connected ? "受信停止" : "未接続") + "・設定"; }
            double elapsed = Active ? Recording.Seconds(Recording.Now - recording.StartTicks) : lastElapsedSeconds;
            statusText.text = status + (measurementScreen && safeRoot.rect.width >= 700 ? "  |  接続 " : "\n接続 ") + connected + " / samples " + total + " / " + elapsed.ToString("F1") + " s / FPS " + (1 / Mathf.Max(Time.unscaledDeltaTime, .00001f)).ToString("F0");
            if (measurementScreen) RefreshMeasurement();
        }
        void RefreshMarkerFeedback()
        {
            markerFeedback.text = lastMarkerIndex == 0 ? "計測中にタップして時刻を記録" :
                string.Format(CultureInfo.InvariantCulture, "左前 {0}件 / 右前 {1}件 / 最終：{2} {3:F3}秒", leftMarkers, rightMarkers, lastMarkerLabel, lastMarkerSeconds);
        }
        void RefreshMeasurement()
        {
            RefreshMarkerFeedback();
            string signalName = new[] { "加速度 X", "加速度 Y", "加速度 Z", "合成加速度" }[signal];
            signalButton.GetComponentInChildren<Text>().text = signalName;
            windowButton.GetComponentInChildren<Text>().text = "表示 " + window + "秒";
            graphButton.GetComponentInChildren<Text>().text = "波形 " + (graphEnabled ? "ON" : "OFF");
            detailsButton.GetComponentInChildren<Text>().text = "詳細 " + (showSensorDetails ? "ON" : "OFF");
            int usedCount = 0;
            for (int i = 0; i < feet.Length; i++) {
                var foot = feet[i]; bool used = foot.Device != null;
                sensorCards[i].gameObject.SetActive(used);
                if (!used) continue;
                // Keep disconnected sensors' cards, values and history available after an interrupted recording.
                usedCount++;
                Sample[] samples; string stats;
                double average, recent; long count;
                lock (recordingGate) { stats = foot.Stats.Display(Recording.Now); average = foot.Stats.AverageHz; recent = foot.Stats.RecentHz(Recording.Now); count = foot.Stats.Count; lock (foot) samples = foot.History.ToArray(); }
                var s = samples.Length == 0 ? null : samples[samples.Length - 1];
                sensorTitles[i].text = Limbs[i] + "・" + (Fresh(foot) ? "受信中" : "未受信・受信停止") + "\n" + foot.Device.Address;
                if (showSensorDetails)
                    sensorValues[i].text = (s == null ? "X —  Y —  Z —\n合成 —" : string.Format(CultureInfo.InvariantCulture, "X {0:F3}  Y {1:F3}  Z {2:F3}\n合成 {3:F3}", s.Ax, s.Ay, s.Az, s.AccResultant)) + "\n" + stats + "\n停止回数 " + foot.Stops + " / 欠損数：判定不可\n角速度：SDK非公開";
                else {
                    double value = s == null ? 0 : signal == 0 ? s.Ax : signal == 1 ? s.Ay : signal == 2 ? s.Az : s.AccResultant;
                    sensorValues[i].text = signalName + " " + (s == null ? "—" : value.ToString("F3", CultureInfo.InvariantCulture)) + " / " + count + "件\n" +
                        string.Format(CultureInfo.InvariantCulture, "平均 {0:F1} Hz / 5秒 {1:F1} Hz", average, recent);
                }
                var wave = sensorWaves[i];
                wave.gameObject.SetActive(graphEnabled);
                if (graphEnabled) { wave.signal = signal; wave.windowSeconds = window; wave.SetSamples(samples); }
            }
            LayoutSensorCards(usedCount);
        }
        void DisconnectSlot(int slot)
        {
            if (Busy || slot < 0) return;
            var device = feet[slot].Device;
            lock (recordingGate) feet[slot] = new Foot();
            if (device != null) reader.Disconnect(device);
        }
    }
}
