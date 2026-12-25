using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UnityEditor;
using AnkleRecorder;

public static class MeasurementUiChecks {
    const BindingFlags F=BindingFlags.NonPublic|BindingFlags.Instance;
    static RecorderApp app;
    static object Get(string name) => typeof(RecorderApp).GetField(name,F).GetValue(app);
    static void Set(string name,object value) => typeof(RecorderApp).GetField(name,F).SetValue(app,value);
    static void Call(string name,params object[] values) => typeof(RecorderApp).GetMethod(name,F).Invoke(app,values);
    static void Check(bool ok,string message) { if(!ok) throw new Exception(message); }
    public static void Run() {
        string root=Path.Combine(Path.GetTempPath(),"measurement-ui-"+Guid.NewGuid());
        try {
            app=new GameObject("Test recorder").AddComponent<RecorderApp>(); Call("BuildUI");
            var buttons=(MarkerButton[])Get("markerButtons");
            var pointer=new PointerEventData(EventSystem.current){button=PointerEventData.InputButton.Left};
            buttons[0].OnPointerDown(pointer); Check((long)Get("lastMarkerIndex")==0,"idle input");
            var r=new Recording(root,"{\"simulated\":true}"); Set("recording",r);
            // Feed the actual callback for both optional sensors while their mounting label is 未使用.
            var feet=(Array)Get("feet");
            var placements=(string[])Get("placements");
            for(int i=4;i<6;i++) {
                var foot=feet.GetValue(i);
                var device=new Mocopi.Sensor.DataReader.Device("unused-fixture-"+i,"fixture");
                foot.GetType().GetField("Device").SetValue(foot,device);
                foot.GetType().GetField("Connected").SetValue(foot,true);
                Check(placements[i]=="未使用","fixture mounting label");
                Call("Received",new Mocopi.Sensor.DataReader.SensorData(device,9007199254740993L+i,Vector3.zero,Quaternion.identity));
            }
            buttons[0].OnPointerDown(pointer); buttons[0].OnPointerUp(pointer); buttons[0].OnPointerClick(pointer);
            Check(r.EventCount==1,"pointer-up and click must not add events");
            buttons[1].OnPointerEnter(pointer); buttons[0].OnPointerExit(pointer);
            Check(r.EventCount==1,"moving across halves must not add events");
            buttons[0].OnSubmit(new BaseEventData(EventSystem.current)); Check(r.EventCount==1,"submit ignored");
            buttons[1].OnPointerDown(pointer); Check(r.EventCount==2,"right down");
            Check((int)Get("leftMarkers")==1 && (int)Get("rightMarkers")==1,"side counts");
            Call("StopRecording",true,"user_stop");
            Check(r.Written==2,"unused orange and teal received data retained");
            string temporary=File.ReadAllText(r.CombinedPath);
            Check(temporary.Contains(",3047A,") && temporary.Contains(",2F0C9,"),"short sensor identities retained");
            Check(Get("pendingRecording")!=null,"pending popup");
            buttons[0].OnPointerDown(pointer); Check(r.EventCount==2,"stopped input");
            Call("StartRecording"); Check(!app.Active,"pending blocks start");
            Call("ResolveRecording",true); Check(Get("pendingRecording")!=null,"label required");
            Call("ResolveRecording",false); Check(Get("pendingRecording")==null && !Directory.Exists(r.DirectoryPath),"discard current only");
            // Anchored halves continue to fill their parent after any resolution change.
            foreach(var size in new[]{new Vector2(1024,768),new Vector2(768,1024),new Vector2(600,500)}) {
                var panel=(RectTransform)Get("markerPanel"); panel.anchorMin=panel.anchorMax=Vector2.zero; panel.sizeDelta=size;
                Canvas.ForceUpdateCanvases();
                var left=(RectTransform)buttons[0].transform; var right=(RectTransform)buttons[1].transform;
                Check(left.anchorMax.x==.5f && right.anchorMin.x==.5f,"halves follow area");
            }
            Debug.Log("PASS: measurement marker pointer-down, sides, stop, pending, label, discard, anchored halves");
            EditorApplication.Exit(0);
        } catch(Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        finally { if(Directory.Exists(root)) Directory.Delete(root,true); }
    }
}
