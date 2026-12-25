using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace AnkleRecorder
{
    public sealed class Sample
    {
        public string Side, Sensor, SensorNumber, DisplayName, MountDetail;
        public long ReceivedTicks, SensorTimestamp;
        public long SampleIndex;
        public double AccResultant => Math.Sqrt((double)Ax * Ax + (double)Ay * Ay + (double)Az * Az);
        public float Ax, Ay, Az, Qx, Qy, Qz, Qw;
    }
    public sealed class EventSensorReference
    {
        public readonly string Sensor, Limb;
        public readonly bool Connected;
        public readonly long? SampleIndex, SensorTimestamp, ReceivedTicks;
        public EventSensorReference(string sensor, string limb, bool connected, Sample sample)
        {
            Sensor = sensor; Limb = limb; Connected = connected;
            if (sample != null) { SampleIndex = sample.SampleIndex; SensorTimestamp = sample.SensorTimestamp; ReceivedTicks = sample.ReceivedTicks; }
        }
    }
    public sealed class EventMarker
    {
        public readonly string Type, Label;
        public readonly long PressedTicks;
        public readonly DateTime PressedUtc;
        public readonly long? FlashRequestTicks;
        public readonly double FlashDurationSeconds;
        public readonly EventSensorReference[] Sensors;
        public long Index { get; internal set; }
        public EventMarker(string type, string label, long pressedTicks, DateTime pressedUtc,
            EventSensorReference[] sensors, long? flashRequestTicks = null, double flashDurationSeconds = 0)
        {
            Type = type; Label = label; PressedTicks = pressedTicks; PressedUtc = pressedUtc;
            Sensors = (EventSensorReference[])(sensors ?? new EventSensorReference[0]).Clone();
            FlashRequestTicks = flashRequestTicks; FlashDurationSeconds = flashDurationSeconds;
        }
    }
    public sealed class Recording : IDisposable
    {
        public static long Now => Stopwatch.GetTimestamp();
        public static double Seconds(long ticks) => (double)ticks / Stopwatch.Frequency;
        public static string Csv(string text) => "\"" + (text ?? "").Replace("\"", "\"\"") + "\"";
        public readonly string Id = Guid.NewGuid().ToString("N");
        public readonly string DirectoryPath;
        public readonly long StartTicks;
        public readonly DateTime StartUtc;
        public readonly DateTimeOffset StartLocal;
        public const string CsvFormatVersion = "2.0";
        static readonly string[] Columns = {
            "Record_Type", "Row_Index", "Sensor_Number", "Sensor_Timestamp_Raw", "Receive_Timestamp_s",
            "Acc_X", "Acc_Y", "Acc_Z", "Qx", "Qy", "Qz", "Qw",
            "Marker_ID", "Marker_Side", "Marker_Source", "Session_Config_JSON"
        };
        public string CombinedPath => Path.Combine(DirectoryPath, "measurement.tmp");
        readonly StreamWriter combined;
        // Only the writer thread updates this array; Save reads it after the worker has joined.
        readonly bool[] columnsWithValues = new bool[Columns.Length];
        long rowIndex;
        readonly string sessionMetadata;
        public string Error { get; private set; }
        public long Written { get; private set; }
        public long WrittenEvents { get; private set; }
        public long WrittenEventReferences { get; private set; }
        public long EventCount => Interlocked.Read(ref eventIndex);
        // One bounded queue preserves enqueue order across IMU samples and button events.
        readonly ConcurrentQueue<object> queue = new ConcurrentQueue<object>();
        readonly AutoResetEvent signal = new AutoResetEvent(false);
        readonly object gate = new object();
        readonly Thread worker;
        readonly StreamWriter csv, eventsCsv, referencesCsv;
        volatile bool ending;
        readonly int capacity;
        int pending;
        long sampleIndex, eventIndex;
        public long Rejected { get; private set; }
        public long RejectedEvents { get; private set; }
        string reason = "interrupted";
        bool complete;
        public Recording(string root, string metadata, int capacity = 20000)
        {
            this.capacity = capacity;
            sessionMetadata = string.IsNullOrWhiteSpace(metadata) ? "{}" : metadata;
            StartTicks = Now;
            StartUtc = DateTime.UtcNow;
            StartLocal = new DateTimeOffset(StartUtc).ToLocalTime();
            DirectoryPath = Path.Combine(root, DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + "_" + Id);
            try {
                System.IO.Directory.CreateDirectory(DirectoryPath);
                File.WriteAllText(Path.Combine(DirectoryPath, "metadata.json"), metadata, Encoding.UTF8);
                File.WriteAllText(Path.Combine(DirectoryPath, "status.json"), "{\"complete\":false,\"reason\":\"interrupted\"}");
                File.WriteAllText(Path.Combine(DirectoryPath, "clock.json"), "{\"Session_ID\":" + Json(Id) +
                    ",\"Session_Start_UTC\":" + Json(StartUtc.ToString("O", CultureInfo.InvariantCulture)) +
                    ",\"Session_Start_Monotonic_Ticks\":" + StartTicks.ToString(CultureInfo.InvariantCulture) +
                    ",\"Stopwatch_Frequency\":" + Stopwatch.Frequency.ToString(CultureInfo.InvariantCulture) +
                    ",\"Sensor_Timestamp_Unit\":\"unverified; raw SDK value\"}", Encoding.UTF8);
                combined = new StreamWriter(CombinedPath, false, new UTF8Encoding(true));
                CsvRecords.Write(combined, Columns);
                WriteCombinedRow(MetaRow(null));
                combined.Flush();
                // Legacy diagnostics are temporary only. Save exports CombinedPath using the compact schema.
                csv = new StreamWriter(Path.Combine(DirectoryPath, "samples.csv"), false, new UTF8Encoding(true));
                csv.WriteLine("Session_ID,Sensor_ID,Limb,Sample_Index,Sensor_Sequence,Sensor_Timestamp_s,Receive_Timestamp_s,Acc_X,Acc_Y,Acc_Z,Acc_Resultant,Gyro_X,Gyro_Y,Gyro_Z,Gyro_Resultant,Sensor_Timestamp_Raw,Receive_Monotonic_Ticks,Qx,Qy,Qz,Qw");
                csv.Flush();
                eventsCsv = new StreamWriter(Path.Combine(DirectoryPath, "events.csv"), false, new UTF8Encoding(true));
                eventsCsv.WriteLine("Session_ID,Event_Index,Event_Type,Event_Label,Event_Timestamp_s,Event_Monotonic_Ticks,Event_UTC,Flash_Request_Timestamp_s,Flash_Duration_s");
                eventsCsv.Flush();
                referencesCsv = new StreamWriter(Path.Combine(DirectoryPath, "event_sensor_refs.csv"), false, new UTF8Encoding(true));
                referencesCsv.WriteLine("Session_ID,Event_Index,Sensor_ID,Limb,Reference_Sample_Index,Sensor_Timestamp_Raw,Sensor_Timestamp_s,Receive_Timestamp_s,Receive_Monotonic_Ticks,Event_Minus_Receive_ms,Connected,Reference_Status");
                referencesCsv.Flush();
                worker = new Thread(WriteLoop) { IsBackground = true, Name = "IMU CSV writer" };
                worker.Start();
            } catch {
                foreach (var writer in new[] { csv, eventsCsv, referencesCsv, combined })
                    try { writer?.Dispose(); } catch { }
                signal.Dispose();
                throw;
            }
        }
        public bool Add(Sample sample)
        {
            lock (gate)
            {
                if (ending || Error != null || sample.ReceivedTicks < StartTicks) return false;
                if (pending >= capacity) { Rejected++; Error = "writer_queue_overflow"; ending = true; signal.Set(); return false; }
                sample.SampleIndex = ++sampleIndex;
                Interlocked.Increment(ref pending); queue.Enqueue(sample); signal.Set(); return true;
            }
        }
        public bool AddEvent(EventMarker marker)
        {
            lock (gate)
            {
                if (ending || Error != null || marker.Index != 0 || marker.PressedTicks < StartTicks) return false;
                if (pending >= capacity) { RejectedEvents++; Error = "writer_queue_overflow"; ending = true; signal.Set(); return false; }
                marker.Index = ++eventIndex;
                Interlocked.Increment(ref pending); queue.Enqueue(marker); signal.Set(); return true;
            }
        }
        void WriteLoop()
        {
            try
            {
                long flushed = Now;
                var ranges = new Dictionary<string, double[]>();
                while (!ending || !queue.IsEmpty)
                {
                    if (queue.TryDequeue(out var item))
                    {
                        Interlocked.Decrement(ref pending);
                        if (item is EventMarker marker) { WriteEvent(marker); }
                        else if (item is Sample s) {
                            WriteCombined(s);
                            csv.WriteLine(string.Join(",", Id, Csv(s.Sensor), Csv(s.Side), s.SampleIndex.ToString(CultureInfo.InvariantCulture), "", "",
                                Seconds(s.ReceivedTicks - StartTicks).ToString("R", CultureInfo.InvariantCulture),
                                F(s.Ax), F(s.Ay), F(s.Az), s.AccResultant.ToString("R", CultureInfo.InvariantCulture), "", "", "", "",
                                s.SensorTimestamp.ToString(CultureInfo.InvariantCulture), s.ReceivedTicks.ToString(CultureInfo.InvariantCulture),
                                F(s.Qx), F(s.Qy), F(s.Qz), F(s.Qw)));
                            if (!ranges.TryGetValue(s.Sensor, out var range)) { range = new double[] { double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, double.NegativeInfinity, double.PositiveInfinity, double.NegativeInfinity }; ranges[s.Sensor] = range; }
                            float[] axes = { s.Ax, s.Ay, s.Az };
                            for (int i = 0; i < 3; i++) { range[2*i] = Math.Min(range[2*i], axes[i]); range[2*i+1] = Math.Max(range[2*i+1], axes[i]); }
                            Written++;
                        }
                    }
                    else signal.WaitOne(50);
                    if (Seconds(Now - flushed) >= 0.5) { csv.Flush(); eventsCsv.Flush(); referencesCsv.Flush(); combined.Flush(); flushed = Now; }
                }
                using (var extrema = new StreamWriter(Path.Combine(DirectoryPath, "extrema.csv"))) {
                    extrema.WriteLine("Sensor_ID,Acc_X_Min,Acc_X_Max,Acc_Y_Min,Acc_Y_Max,Acc_Z_Min,Acc_Z_Max");
                    foreach (var pair in ranges) extrema.WriteLine(Csv(pair.Key) + "," + string.Join(",", Array.ConvertAll(pair.Value, v => v.ToString("R", CultureInfo.InvariantCulture))));
                }
            }
            catch (Exception e) { lock (gate) { Error = e.Message; ending = true; } }
            finally {
                foreach (var writer in new[] { csv, eventsCsv, referencesCsv, combined })
                    try { writer.Dispose(); } catch (Exception e) { Error = e.Message; }
            }
        }
        void WriteEvent(EventMarker marker)
        {
            WriteCombinedMarker(marker);
            string index = marker.Index.ToString(CultureInfo.InvariantCulture);
            eventsCsv.WriteLine(string.Join(",", Id, index, Csv(marker.Type), Csv(marker.Label),
                D(Seconds(marker.PressedTicks - StartTicks)), marker.PressedTicks.ToString(CultureInfo.InvariantCulture),
                marker.PressedUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
                marker.FlashRequestTicks.HasValue ? D(Seconds(marker.FlashRequestTicks.Value - StartTicks)) : "",
                marker.FlashRequestTicks.HasValue ? D(marker.FlashDurationSeconds) : ""));
            WrittenEvents++;
            foreach (var reference in marker.Sensors) {
                referencesCsv.WriteLine(string.Join(",", Id, index, Csv(reference.Sensor), Csv(reference.Limb),
                    reference.SampleIndex?.ToString(CultureInfo.InvariantCulture) ?? "",
                    reference.SensorTimestamp?.ToString(CultureInfo.InvariantCulture) ?? "", "",
                    reference.ReceivedTicks.HasValue ? D(Seconds(reference.ReceivedTicks.Value - StartTicks)) : "",
                    reference.ReceivedTicks?.ToString(CultureInfo.InvariantCulture) ?? "",
                    reference.ReceivedTicks.HasValue ? D(Seconds(marker.PressedTicks - reference.ReceivedTicks.Value) * 1000) : "",
                    reference.Connected ? "true" : "false", reference.ReceivedTicks.HasValue ? "available" : "no_session_sample"));
                WrittenEventReferences++;
            }
        }
        string[] NewRow(string type) {
            var row = new string[Columns.Length];
            row[0] = type; row[1] = (++rowIndex).ToString(CultureInfo.InvariantCulture);
            return row;
        }
        void WriteCombined(Sample s) {
            var r = NewRow("SAMPLE");
            r[2] = s.SensorNumber;
            r[3] = s.SensorTimestamp.ToString(CultureInfo.InvariantCulture);
            r[4] = D(Seconds(s.ReceivedTicks - StartTicks));
            r[5] = F(s.Ax); r[6] = F(s.Ay); r[7] = F(s.Az);
            r[8] = F(s.Qx); r[9] = F(s.Qy); r[10] = F(s.Qz); r[11] = F(s.Qw);
            WriteCombinedRow(r);
        }
        void WriteCombinedMarker(EventMarker m) {
            var r = NewRow("MARKER"); r[4] = D(Seconds(m.PressedTicks-StartTicks));
            r[12] = m.Index.ToString(CultureInfo.InvariantCulture); r[13] = m.Label; r[14] = m.Type;
            WriteCombinedRow(r);
        }
        void WriteCombinedRow(string[] row) {
            CsvRecords.Write(combined, row);
            for (int i = 0; i < row.Length; i++)
                if (!string.IsNullOrEmpty(row[i])) columnsWithValues[i] = true;
        }
        string[] MetaRow(string label) {
            var row = new string[Columns.Length];
            row[0] = "META"; row[1] = "0";
            row[15] = "{\"CSV_Format_Version\":" + Json(CsvFormatVersion) +
                ",\"Session_ID\":" + Json(Id) +
                ",\"Session_Start_ISO8601\":" + Json(StartLocal.ToString("O", CultureInfo.InvariantCulture)) +
                ",\"Session_Start_UTC\":" + Json(StartUtc.ToString("O", CultureInfo.InvariantCulture)) +
                ",\"Save_Label\":" + Json(label) +
                ",\"Clock\":{\"Source\":\"System.Diagnostics.Stopwatch\",\"Frequency_Hz\":" + Stopwatch.Frequency.ToString(CultureInfo.InvariantCulture) +
                ",\"Origin_Ticks\":" + StartTicks.ToString(CultureInfo.InvariantCulture) +
                ",\"Receive_Timestamp_s\":\"(callback entry ticks - Origin_Ticks) / Frequency_Hz\"" +
                ",\"Marker_Timestamp_s\":\"(pointer-down ticks - Origin_Ticks) / Frequency_Hz; stored in Receive_Timestamp_s; no snapping\"}" +
                ",\"Sensor_Timestamp_Unit\":\"unverified; raw SDK Int64 retained unchanged\"" +
                ",\"SDK_Angular_Velocity_Acquired\":false,\"SDK_Angular_Velocity_Status\":\"not exposed by SDK 1.0.0\"" +
                ",\"Recording_Complete\":" + ((complete && Error == null) ? "true" : "false") +
                ",\"Stop_Reason\":" + Json(reason) + ",\"Measurement\":" + sessionMetadata + "}";
            return row;
        }
        void Export(Stream output, string label) {
            var kept = new List<int>();
            for (int i = 0; i < Columns.Length; i++) if (columnsWithValues[i]) kept.Add(i);
            int[] selected = kept.ToArray();
            using (var input = new StreamReader(CombinedPath, Encoding.UTF8, true))
            using (var writer = new StreamWriter(output, new UTF8Encoding(true), 65536, true)) {
                var header = CsvRecords.Read(input);
                if (header == null || header.Length != Columns.Length) throw new InvalidDataException("Invalid temporary CSV header");
                for (int i = 0; i < Columns.Length; i++)
                    if (header[i] != Columns[i]) throw new InvalidDataException("Unexpected temporary CSV schema");
                CsvRecords.Write(writer, header, selected);
                var meta = CsvRecords.Read(input);
                if (meta == null || meta.Length != Columns.Length || meta[0] != "META") throw new InvalidDataException("Missing META record");
                CsvRecords.Write(writer, MetaRow(label), selected);
                string[] row;
                while ((row = CsvRecords.Read(input)) != null) {
                    if (row.Length != Columns.Length || (row[0] != "SAMPLE" && row[0] != "MARKER"))
                        throw new InvalidDataException("Invalid temporary CSV record");
                    CsvRecords.Write(writer, row, selected);
                }
            }
        }
        public string Save(string root, string label) {
            if (!ending || worker.IsAlive) throw new InvalidOperationException("Stop recording before saving");
            if (Array.IndexOf(new[] { "常歩", "速歩", "駈歩", "混合", "ボツ" }, label) < 0) throw new ArgumentException("Select a label");
            if (Error != null) throw new IOException(Error);
            System.IO.Directory.CreateDirectory(root);
            string stem = StartLocal.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture) + "_" + label;
            string staging = Path.Combine(root, ".measurement_" + Guid.NewGuid().ToString("N") + ".tmp");
            try {
                // Publish only a completely exported file; any failure leaves the measurement.tmp source intact.
                using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write)) {
                    Export(output, label);
                    output.Flush(true);
                }
                for (int i = 0;; i++) {
                    string path = Path.Combine(root, stem + (i == 0 ? "" : "_" + i.ToString(CultureInfo.InvariantCulture)) + ".csv");
                    try { File.Move(staging, path); return path; }
                    catch (IOException) { if (!File.Exists(path)) throw; }
                }
            } finally {
                // Cleanup errors must not mask the original save error or affect another measurement.
                try { if (File.Exists(staging)) File.Delete(staging); } catch { }
            }
        }
        static string D(double value) => value.ToString("R", CultureInfo.InvariantCulture);
        static string F(float value) => value.ToString("R", CultureInfo.InvariantCulture);
        public void Stop(bool success, string stopReason)
        {
            lock (gate) { ending = true; reason = stopReason; complete = success; signal.Set(); }
            worker.Join();
            // Write status last: a terminated process leaves the initial incomplete marker.
            File.WriteAllText(Path.Combine(DirectoryPath, "status.json"), "{\"complete\":" +
                ((complete && Error == null) ? "true" : "false") + ",\"reason\":" + Json(reason) +
                ",\"error\":" + Json(Error) + ",\"written_samples\":" + Written + ",\"queue_rejected_samples\":" + Rejected +
                ",\"written_events\":" + WrittenEvents + ",\"written_event_sensor_refs\":" + WrittenEventReferences +
                ",\"queue_rejected_events\":" + RejectedEvents + "}");
        }
        static string Json(string value) => value == null ? "null" : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t") + "\"";
        public void Dispose() { if (worker.IsAlive) Stop(false, "disposed"); signal.Dispose(); }
    }
}
