using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace AnkleRecorder
{
    public sealed class Sample
    {
        public string Side, Sensor;
        public long ReceivedTicks, SensorTimestamp;
        public float Ax, Ay, Az, Qx, Qy, Qz, Qw;
    }
    public sealed class Recording : IDisposable
    {
        public static long Now => Stopwatch.GetTimestamp();
        public static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;
        public static string Csv(string text) => "\"" + (text ?? "").Replace("\"", "\"\"") + "\"";
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly string DirectoryPath;
        public readonly long StartTicks;
        public string Error { get; private set; }
        public long Written { get; private set; }
        readonly ConcurrentQueue<Sample> queue = new ConcurrentQueue<Sample>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly object gate = new object();
        readonly Thread worker;
        readonly StreamWriter csv;
        volatile bool ending;
        int pending;
        string reason = "interrupted";
        bool complete;
        public Recording(string root, string metadata)
        {
            StartTicks = Now;
            DirectoryPath = Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "_" + Id);
            System.IO.Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(Path.Combine(DirectoryPath, "metadata.json"), metadata, Encoding.UTF8);
            File.WriteAllText(Path.Combine(DirectoryPath, "status.json"), "{\"complete\":false,\"reason\":\"interrupted\"}");
            csv = new StreamWriter(Path.Combine(DirectoryPath, "samples.csv"), false, new UTF8Encoding(true));
            csv.WriteLine("session_id,side,sensor_id,receive_monotonic_ticks,receive_elapsed_s,sensor_timestamp,ax,ay,az,qx,qy,qz,qw");
            csv.Flush();
            worker = new Thread(WriteLoop) { IsBackground = true, Name = "IMU CSV writer" };
            worker.Start();
        }
        public bool Add(Sample sample)
        {
            lock (gate)
            {
                if (ending) return false;
                if (pending >= 20000) { Error = "writer_queue_overflow"; ending = true; signal.Set(); return false; }
                Interlocked.Increment(ref pending); queue.Enqueue(sample); signal.Set(); return true;
            }
        }
        void WriteLoop()
        {
            try
            {
                long flushed = Now;
                while (!ending || !queue.IsEmpty)
                {
                    if (queue.TryDequeue(out var s))
                    {
                        Interlocked.Decrement(ref pending);
                        csv.WriteLine(string.Join(",", Id, Csv(s.Side), Csv(s.Sensor), s.ReceivedTicks.ToString(CultureInfo.InvariantCulture),
                            Seconds(s.ReceivedTicks - StartTicks).ToString("R", CultureInfo.InvariantCulture), s.SensorTimestamp.ToString(CultureInfo.InvariantCulture),
                            F(s.Ax), F(s.Ay), F(s.Az), F(s.Qx), F(s.Qy), F(s.Qz), F(s.Qw)));
                        Written++;
                    }
                    else signal.WaitOne(50);
                    if (Seconds(Now - flushed) >= 0.5) { csv.Flush(); flushed = Now; }
                }
            }
            catch (Exception e) { Error = e.Message; }
            finally { try { csv.Dispose(); } catch (Exception e) { Error = e.Message; } }
        }
        static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        public void Stop(bool success, string stopReason)
        {
            lock (gate) { ending = true; reason = stopReason; complete = success; signal.Set(); }
            worker.Join();
            // Write status last: a terminated process leaves the initial incomplete marker.
            File.WriteAllText(Path.Combine(DirectoryPath, "status.json"), "{\"complete\":" +
                ((complete && Error == null) ? "true" : "false") + ",\"reason\":" + Json(reason) +
                ",\"error\":" + Json(Error) + ",\"written_samples\":" + Written + "}");
        }
        static string Json(string value) => value == null ? "null" : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        public void Dispose() { if (worker.IsAlive) Stop(false, "disposed"); signal.Dispose(); }
    }
}
