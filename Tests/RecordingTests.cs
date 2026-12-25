using System;
using System.Globalization;
using System.IO;
using System.Threading;
using AnkleRecorder;
class RecordingTests
{
    static string[] ReadHeader(string path) {
        using (var reader = new StreamReader(path)) return CsvRecords.Read(reader);
    }
    static string[] Row(string path, int record) {
        using (var reader = new StreamReader(path)) {
            string[] result = null;
            for (int i = 0; i <= record; i++) result = CsvRecords.Read(reader);
            return result;
        }
    }
    static void Fixture(string path, string name) {
        if (fixtures != null) File.Copy(path, Path.Combine(fixtures, name), true);
    }
    static string fixtures;
    static void CheckCombined(string root) {
        // Deliberate whitespace/newlines and CSV-sensitive text in JSON exercise streaming records.
        string metadata = "{\n\"sensorAssignments\":[{\"sensorNumber\":\"3047A\",\"sdkSensorId\":\"long-sdk-id\",\"displayName\":\"オレンジ\",\"mountPosition\":\"未使用\",\"mountDetail\":\"\"}]," +
            "\n\"notes\":\"日本語, \\\"引用\\\"\\n改行\",\"simulated\":true,\"validFalse\":false}";
        using (var r = new Recording(root, metadata)) {
            long t = r.StartTicks, frequency = System.Diagnostics.Stopwatch.Frequency;
            var first = new Sample { Sensor = "long-sdk-id", SensorNumber = "3047A", DisplayName = "オレンジ", Side = "未使用",
                Ax = float.Epsilon, Ay = -123.12345f, Az = 0, Qx = 0, Qy = .123456789f, Qz = -.75f, Qw = .987654321f,
                SensorTimestamp = long.MaxValue - 17, ReceivedTicks = t + frequency };
            Assert(r.Add(first), "unused placement accepted");
            Assert(r.Add(new Sample { Sensor = "long-sdk-id", SensorNumber = "3047A", Side = "未使用", Ax = 1.25f, Qw = 1,
                SensorTimestamp = long.MinValue + 39, ReceivedTicks = t + 3 * frequency }), "second sample");
            long pressed = t + frequency * 2 + frequency / 2;
            var m = new EventMarker("hoof_contact_manual_observer", "左前", pressed, DateTime.UtcNow, null);
            Assert(r.AddEvent(m) && !r.AddEvent(m), "one event per object");
            Assert(r.AddEvent(new EventMarker("hoof_contact_manual_observer", "右前", t, DateTime.UtcNow, null)), "zero time marker");
            Assert(!r.Add(new Sample { ReceivedTicks = t - 1 }), "previous session sample rejected");
            Assert(!r.AddEvent(new EventMarker("manual", "左前", t - 1, DateTime.UtcNow, null)), "previous session event rejected");
            r.Stop(true, "user_stop");
            Assert(!r.Add(new Sample { ReceivedTicks = Recording.Now }), "post-stop sample rejected");
            Assert(!r.AddEvent(new EventMarker("manual", "右前", Recording.Now, DateTime.UtcNow, null)), "post-stop marker rejected");
            string source = File.ReadAllText(r.CombinedPath);
            string blocker = Path.Combine(root, "not-a-directory"); File.WriteAllText(blocker, "preserve");
            bool failed = false;
            try { r.Save(blocker, "速歩"); } catch (IOException) { failed = true; }
            Assert(failed && File.ReadAllText(r.CombinedPath) == source && File.ReadAllText(blocker) == "preserve", "save failure retains input and unrelated file");
            string one = r.Save(root, "ボツ"), two = r.Save(root, "ボツ");
            Assert(one != two && File.ReadAllText(one) == File.ReadAllText(two), "collision never overwrites previous file");
            Assert(Path.GetFileName(one).StartsWith(r.StartLocal.ToString("yyyyMMdd_HHmmss") + "_ボツ"), "start time and label naming");
            var header = ReadHeader(one);
            Assert(header.Length == 16 && header[0] == "Record_Type", "maximum lightweight schema");
            var meta = Row(one, 1); Assert(meta[0] == "META" && meta[1] == "0" && meta[15].Contains("日本語"), "META first and settings retained");
            Assert(meta[15].Contains("\"Save_Label\":\"ボツ\"") && meta[15].Contains("\"SDK_Angular_Velocity_Acquired\":false"), "label and direct gyro status in META");
            Assert(Row(one, 2)[15] == "" && Row(one, 3)[15] == "" && Row(one, 4)[15] == "", "settings not repeated");
            Assert(Row(one, 2)[2] == "3047A" && Row(one, 3)[2] == "3047A", "unused sensor data retained");
            Assert(Row(one, 2)[3] == (long.MaxValue - 17).ToString(CultureInfo.InvariantCulture), "Int64 raw timestamp precision");
            Assert(float.Parse(Row(one, 2)[5], CultureInfo.InvariantCulture) == first.Ax &&
                float.Parse(Row(one, 2)[6], CultureInfo.InvariantCulture) == first.Ay &&
                float.Parse(Row(one, 2)[9], CultureInfo.InvariantCulture) == first.Qy, "float roundtrip precision");
            Assert(Row(one, 2)[7] == "0" && Row(one, 2)[8] == "0", "zero values retained");
            var marker = Row(one, 4);
            Assert(marker[0] == "MARKER" && marker[4] == "2.5" && marker[12] == "1" && marker[13] == "左前", "unsnapped input time and side");
            for (int i = 5; i <= 11; i++) Assert(marker[i] == "", "marker numeric cells empty");
            Assert(Row(one, 5)[4] == "0" && Row(one, 5)[13] == "右前", "right marker at origin retained");
            Assert(Row(one, 6) == null && r.Written == 2 && r.WrittenEvents == 2, "all queued records drained");
            Fixture(one, "mixed.csv"); Fixture(r.CombinedPath, "mixed.tmp.csv");
            // A failure during the actual export must leave no partial formal CSV and be retryable.
            string broken = source + "SAMPLE,too,few,columns\n";
            File.WriteAllText(r.CombinedPath, broken);
            failed = false;
            try { r.Save(root, "常歩"); } catch (InvalidDataException) { failed = true; }
            Assert(failed && File.ReadAllText(r.CombinedPath) == broken && File.Exists(one), "export failure retains input and previous saved file");
            Assert(Directory.GetFiles(root, ".measurement_*.tmp").Length == 0, "partial publication cleaned up");
            File.WriteAllText(r.CombinedPath, source);
            Assert(File.Exists(r.Save(root, "常歩")), "retry after export failure succeeds");
            using (var next = new Recording(root, "{}")) {
                Assert(next.Id != r.Id, "new session ID"); next.Stop(true, "user_stop");
                string empty = next.Save(root, "混合");
                Assert(ReadHeader(empty).Length == 3 && Row(empty, 1)[0] == "META" && Row(empty, 2) == null, "empty session has only META and no old queue");
                Fixture(empty, "empty.csv");
            }
        }
        using (var r = new Recording(root, "{}")) {
            r.Add(new Sample { SensorNumber = "2F0C9", Sensor = "teal-sdk-id", Side = "未使用", ReceivedTicks = r.StartTicks, Qw = 1 });
            r.Stop(true, "user_stop");
            string file = r.Save(root, "速歩");
            Assert(Array.IndexOf(ReadHeader(file), "Marker_ID") < 0 && ReadHeader(file).Length == 13, "no markers means no marker columns");
            Fixture(file, "no_markers.csv");
        }
        using (var r = new Recording(root, "{}")) {
            r.AddEvent(new EventMarker("manual", "左前", r.StartTicks, DateTime.UtcNow, null));
            r.Stop(true, "user_stop");
            string file = r.Save(root, "常歩");
            Assert(ReadHeader(file).Length == 7 && Array.IndexOf(ReadHeader(file), "Sensor_Number") < 0, "all-empty sample columns removed");
            Fixture(file, "markers_only.csv");
        }
        using (var r = new Recording(root, "{}")) {
            r.AddEvent(new EventMarker("", "", r.StartTicks, DateTime.UtcNow, null));
            r.Stop(true, "user_stop");
            string file = r.Save(root, "常歩");
            Assert(Array.IndexOf(ReadHeader(file), "Marker_ID") >= 0 && Array.IndexOf(ReadHeader(file), "Marker_Side") < 0 &&
                Array.IndexOf(ReadHeader(file), "Marker_Source") < 0, "optional columns checked individually");
            Fixture(file, "optional_marker.csv");
        }
        using (var reader = new StringReader("\"\",0,0.0,false,\"日本語,\"\"引用\"\"\r\n改行\"\r\n")) {
            var fields = CsvRecords.Read(reader);
            Assert(fields.Length == 5 && fields[0] == "" && fields[1] == "0" && fields[2] == "0.0" && fields[3] == "false" &&
                fields[4] == "日本語,\"引用\"\r\n改行", "CSV empty, zero, false, quotes and embedded CRLF");
        }
    }
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
    static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "ankle-test-" + Guid.NewGuid());
        try {
            if (args.Length > 0) { fixtures = args[0]; Directory.CreateDirectory(fixtures); }
            var stats = new SamplingRateAnalyzer(); stats.Reset();
            for (int i = 0; i <= 1000; i++) stats.Add((long)(i * .01 * System.Diagnostics.Stopwatch.Frequency));
            Assert(Math.Abs(stats.AverageHz - 100) < .0001, "100 Hz average");
            long end = (long)(10.0 * System.Diagnostics.Stopwatch.Frequency);
            Assert(Math.Abs(stats.RecentHz(end) - 100) < .0001, "5 second rate");
            Assert(stats.RecentHz(end + 6 * System.Diagnostics.Stopwatch.Frequency) == 0, "stale window expires");
            Assert(Math.Abs(new Sample { Ax = 3, Ay = 4 }.AccResultant - 5) < .0001, "resultant");
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            CheckEventTiming(root);
            CheckCombined(root);
            var r = new Recording(root, "{\"test\":true}");
            var threads = new Thread[4];
            for (int side = 0; side < 4; side++) {
                int index = side;
                threads[side] = new Thread(() => { for (int i = 0; i < 30000; i++) {
                    while (!r.Add(new Sample { SensorNumber = new[] { "2FD21", "2D6D3", "2D44C", "2E769" }[index], Side = new[] { "左前すね", "右前すね", "左前足首", "左後足首" }[index], Sensor = "sensor,\"" + index,
                        ReceivedTicks = Recording.Now, SensorTimestamp = i, Ax = 1.25f, Qw = 1 })) throw new Exception("Queue rejected sample");
                    // Simulate 100 Hz for 10 minutes without waiting 10 minutes.
                    if (i % 100 == 0) Thread.Sleep(20);
                }});
                threads[side].Start();
            }
            var eventThread = new Thread(() => {
                for (int i = 0; i < 1000; i++) {
                    Assert(r.AddEvent(new EventMarker("gait_change", "歩行変化", Recording.Now, DateTime.UtcNow, null)), "Concurrent event rejected");
                    if (i % 20 == 0) Thread.Sleep(2);
                }
            });
            eventThread.Start();
            foreach (var thread in threads) thread.Join();
            eventThread.Join();
            r.Stop(true, "user_stop");
            Assert(r.Error == null, r.Error); Assert(r.Written == 120000, "row count");
            Assert(r.WrittenEvents == 1000, "All concurrent events drained");
            string concurrent = r.Save(root, "混合");
            long combinedCount = 0; using (var reader = new StreamReader(concurrent)) while (CsvRecords.Read(reader) != null) combinedCount++;
            Assert(combinedCount == 121002, "all concurrent samples, markers and one META in lightweight CSV");
            Assert(File.ReadAllLines(Path.Combine(r.DirectoryPath, "events.csv")).Length == 1001, "Concurrent event CSV lines");
            var lines = File.ReadAllLines(Path.Combine(r.DirectoryPath, "samples.csv"));
            Assert(lines.Length == 120001, "CSV lines");
            Assert(lines[0].Split(',').Length == 21, "CSV column count");
            using (var one = new Recording(root, "{}")) {
                one.Add(new Sample { Side = "左前すね", Sensor = "single", ReceivedTicks = Recording.Now, Ax = 3, Ay = 4 }); one.Stop(true, "test");
                var row = File.ReadAllLines(Path.Combine(one.DirectoryPath, "samples.csv"))[1].Split(',');
                Assert(row.Length == 21 && row[4] == "" && row[5] == "", "unavailable sequence and seconds empty");
                Assert(row[10] == "5" && row[11] == "" && row[14] == "", "resultant and unavailable gyro");
                Assert(double.Parse(row[6], CultureInfo.InvariantCulture) >= 0, "receive timestamp");
            } Assert(lines[1].Contains("1.25"), "invariant decimals");
            Assert(lines[1].Contains("\"sensor,\"\""), "CSV escaping");
            Assert(!r.Add(new Sample()), "No samples after stop");
            Assert(File.ReadAllText(Path.Combine(r.DirectoryPath, "status.json")).Contains("\"complete\":true"), "complete status"); r.Dispose();
            using (var interrupted = new Recording(root, "{}")) {
                Assert(File.ReadAllText(Path.Combine(interrupted.DirectoryPath, "status.json")).Contains("interrupted"), "initial incomplete status");
                interrupted.Stop(false, "backgrounded");
                Assert(File.ReadAllText(Path.Combine(interrupted.DirectoryPath, "status.json")).Contains("\"complete\":false"), "incomplete status");
            }
            using (var overflow = new Recording(root, "{}", 0)) {
                Assert(!overflow.Add(new Sample { ReceivedTicks = Recording.Now }), "overflow rejected"); overflow.Stop(true, "test");
                Assert(overflow.Rejected == 1 && overflow.Error == "writer_queue_overflow", "overflow counted");
                Assert(File.ReadAllText(Path.Combine(overflow.DirectoryPath, "status.json")).Contains("\"complete\":false"), "overflow incomplete");
            }
            using (var overflow = new Recording(root, "{}", 0)) {
                Assert(!overflow.AddEvent(new EventMarker("video_sync", "動画同期", Recording.Now, DateTime.UtcNow, null)), "Event overflow rejected");
                overflow.Stop(true, "test");
                Assert(overflow.RejectedEvents == 1 && overflow.Rejected == 0, "Event overflow counted separately");
                Assert(File.ReadAllText(Path.Combine(overflow.DirectoryPath, "status.json")).Contains("\"complete\":false"), "Event overflow incomplete");
            }
            Console.WriteLine("PASS: lightweight META/SAMPLE/MARKER, empty-column projection, zero/Int64/float precision, independent marker time, unused placement, save failure/retry, session isolation, 120000 samples + 1000 concurrent events, final drain and overflow"); return 0;
        } finally { Directory.Delete(root, true); }
    }
    static void CheckEventTiming(string root)
    {
        using (var r = new Recording(root, "{}")) {
            long frequency = System.Diagnostics.Stopwatch.Frequency;
            var first = new Sample { Sensor = "sensor-A", Side = "左前すね", ReceivedTicks = r.StartTicks + frequency, SensorTimestamp = 9000000000003L, Ax = 1 };
            Assert(r.Add(first), "Reference sample accepted");
            Assert(r.Add(new Sample { Sensor = "sensor-A", Side = "左前すね", ReceivedTicks = r.StartTicks + 3 * frequency }), "Later sample accepted");
            long pressed = r.StartTicks + 2 * frequency + frequency / 2;
            var utc = new DateTime(2026, 12, 11, 1, 2, 3, DateTimeKind.Utc).AddTicks(12345);
            var marker = new EventMarker("video_sync", "動画同期", pressed, utc,
                new[] { new EventSensorReference(first.Sensor, first.Side, true, first) }, pressed + frequency / 100, .2);
            Assert(r.AddEvent(marker), "Sync accepted");
            Assert(!r.AddEvent(marker), "Same event object cannot be saved twice");
            Assert(r.AddEvent(new EventMarker("gait_change", "歩行,変化\"確認", pressed + 1, utc, null)), "Escaped event label accepted");
            Assert(r.AddEvent(new EventMarker("hoof_contact_manual", "接地マーク", pressed + 2, utc,
                new[] { new EventSensorReference("sensor-B", "右前すね", true, null) })), "Event without session sample accepted");
            r.Stop(true, "test");
            Assert(r.Error == null && r.Written == 2 && r.WrittenEvents == 3 && r.WrittenEventReferences == 2, "Event/sample drain counts");
            var events = File.ReadAllLines(Path.Combine(r.DirectoryPath, "events.csv"));
            var row = events[1].Split(',');
            Assert(row.Length == 9 && row[4] == "2.5" && row[5] == pressed.ToString(CultureInfo.InvariantCulture), "Event time uses session Stopwatch origin");
            Assert(row[6] == utc.ToString("O", CultureInfo.InvariantCulture) && row[7] == "2.51" && row[8] == "0.2", "UTC and flash request retained independently");
            Assert(events[2].Contains(Recording.Csv("歩行,変化\"確認")), "Event labels escaped");
            var refs = File.ReadAllLines(Path.Combine(r.DirectoryPath, "event_sensor_refs.csv"));
            var reference = refs[1].Split(',');
            Assert(reference.Length == 12 && reference[4] == "1" && reference[5] == "9000000000003" && reference[6] == "", "Raw sensor clock retained without invented unit");
            Assert(reference[7] == "1" && reference[9] == "1500", "Sensor reference and event share receiver clock");
            Assert(refs[2].Split(',')[4] == "" && refs[2].EndsWith("no_session_sample"), "Unknown sample reference stays empty");
            string clock = File.ReadAllText(Path.Combine(r.DirectoryPath, "clock.json"));
            Assert(clock.Contains("\"Session_Start_Monotonic_Ticks\":" + r.StartTicks.ToString(CultureInfo.InvariantCulture)), "Saved clock anchor");
            Assert(!r.AddEvent(new EventMarker("gait_change", "歩行変化", pressed, utc, null)), "No events after stop");
        }
    }
}
