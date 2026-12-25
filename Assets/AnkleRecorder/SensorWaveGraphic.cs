using UnityEngine;
using UnityEngine.UI;

namespace AnkleRecorder
{
    // Bounded UI history only; never reads or changes the CSV writer queue.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SensorWaveGraphic : MaskableGraphic
    {
        public bool rotation;
        public int signal;
        public float windowSeconds = 5;
        Sample[] samples = new Sample[0];
        static readonly Color[] AxisColors = { new Color(.80f,.14f,.12f), new Color(.12f,.48f,.23f), new Color(.05f,.36f,.85f), new Color(.62f,.42f,.02f) };
        public void SetSamples(Sample[] values) { samples = values; SetVerticesDirty(); }
        static float Value(Sample s, int axis, bool q) => q ? (axis == 0 ? s.Qx : axis == 1 ? s.Qy : axis == 2 ? s.Qz : s.Qw) : (axis == 0 ? s.Ax : axis == 1 ? s.Ay : s.Az);
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear(); Rect r = rectTransform.rect;
            if (r.width <= 0 || r.height <= 18) return;
            r.yMax -= 18;
            Quad(vh, new Vector2(r.xMin,r.yMin), new Vector2(r.xMax,r.yMin), new Vector2(r.xMax,r.yMax), new Vector2(r.xMin,r.yMax), new Color(.94f,.96f,.98f));
            Line(vh, new Vector2(r.xMin, r.center.y), new Vector2(r.xMax, r.center.y), new Color(.78f,.81f,.85f), .6f);
            // Axis-colored strokes at the left edge provide a compact legend.
            for (int axis = 0; axis < (rotation ? 4 : 3); axis++) {
                float x = r.xMin + 4 + axis * 12;
                Line(vh, new Vector2(x, r.yMax - 3), new Vector2(x + 8, r.yMax - 3), AxisColors[axis], 2);
            }
            if (samples.Length < 2) return;
            long end = samples[samples.Length - 1].ReceivedTicks;
            int start = 0;
            while (start < samples.Length - 1 && Recording.Seconds(end - samples[start].ReceivedTicks) > windowSeconds) start++;
            float scale = 1;
            if (!rotation) foreach (var s in samples) scale = Mathf.Max(scale, Mathf.Abs(s.Ax), Mathf.Abs(s.Ay), Mathf.Abs(s.Az), (float)s.AccResultant);
            float amplitude = Mathf.Max(0, r.height * .5f - 5);
            for (int axis = signal; axis <= signal; axis++) for (int j = start + 1; j < samples.Length; j++) {
                float va = (axis == 3 ? (float)samples[j-1].AccResultant : Value(samples[j-1],axis,false)), vb = (axis == 3 ? (float)samples[j].AccResultant : Value(samples[j],axis,false));
                if (float.IsNaN(va) || float.IsInfinity(va) || float.IsNaN(vb) || float.IsInfinity(vb)) continue;
                var a = new Vector2(r.xMin + (1f - (float)(Recording.Seconds(end - samples[j-1].ReceivedTicks) / windowSeconds)) * r.width, r.center.y + Mathf.Clamp(va / scale,-1,1) * amplitude);
                var b = new Vector2(r.xMin + (1f - (float)(Recording.Seconds(end - samples[j].ReceivedTicks) / windowSeconds)) * r.width, r.center.y + Mathf.Clamp(vb / scale,-1,1) * amplitude);
                Line(vh,a,b,AxisColors[axis],1);
            }
        }
        internal static void Line(VertexHelper vh, Vector2 a, Vector2 b, Color color, float width)
        {
            Vector2 delta = b-a; if (delta.sqrMagnitude < .000001f) return;
            Vector2 n = new Vector2(-delta.y,delta.x).normalized * (width * .5f);
            Quad(vh,a-n,b-n,b+n,a+n,color);
        }
        static void Quad(VertexHelper vh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            int i = vh.currentVertCount;
            vh.AddVert(a,color,Vector2.zero); vh.AddVert(b,color,Vector2.zero); vh.AddVert(c,color,Vector2.zero); vh.AddVert(d,color,Vector2.zero);
            vh.AddTriangle(i,i+1,i+2); vh.AddTriangle(i,i+2,i+3);
        }
    }
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class SensorCheckGraphic : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear(); var r = rectTransform.rect;
            var green = new Color(.08f,.52f,.24f);
            SensorWaveGraphic.Line(vh,new Vector2(r.xMin+2,r.center.y),new Vector2(r.xMin+9,r.yMin+4),green,3);
            SensorWaveGraphic.Line(vh,new Vector2(r.xMin+9,r.yMin+4),new Vector2(r.xMax-2,r.yMax-3),green,3);
        }
    }
}
