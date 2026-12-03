using System;
using System.Globalization;
using System.IO;
using System.Threading;
using AnkleRecorder;
class RecordingTests
{
    static void Assert(bool ok, string message) { if (!ok) throw new Exception(message); }
    static int Main()
    {
        string root = Path.Combine(Path.GetTempPath(), "ankle-test-" + Guid.NewGuid());
        try {
            CultureInfo.CurrentCulture = new CultureInfo("fr-FR");
            var r = new Recording(root, "{\"test\":true}");
            var threads = new Thread[2];
            for (int side = 0; side < 2; side++) {
                int index = side;
                threads[side] = new Thread(() => { for (int i = 0; i < 60000; i++) {
                    while (!r.Add(new Sample { Side = index == 0 ? "left" : "right", Sensor = "sensor,\"" + index,
                        ReceivedTicks = Recording.Now, SensorTimestamp = i, Ax = 1.25f, Qw = 1 })) throw new Exception("Queue rejected sample");
                    // Simulate 100 Hz for 10 minutes without waiting 10 minutes.
                    if (i % 100 == 0) Thread.Sleep(2);
                }});
                threads[side].Start();
            }
            foreach (var thread in threads) thread.Join();
            r.Stop(true, "user_stop");
            Assert(r.Error == null, r.Error); Assert(r.Written == 120000, "row count");
            var lines = File.ReadAllLines(Path.Combine(r.DirectoryPath, "samples.csv"));
            Assert(lines.Length == 120001, "CSV lines"); Assert(lines[1].Contains("1.25"), "invariant decimals");
            Assert(lines[1].Contains("\"sensor,\"\""), "CSV escaping");
            Assert(!r.Add(new Sample()), "No samples after stop");
            Assert(File.ReadAllText(Path.Combine(r.DirectoryPath, "status.json")).Contains("\"complete\":true"), "complete status"); r.Dispose();
            using (var interrupted = new Recording(root, "{}")) {
                Assert(File.ReadAllText(Path.Combine(interrupted.DirectoryPath, "status.json")).Contains("interrupted"), "initial incomplete status");
                interrupted.Stop(false, "backgrounded");
                Assert(File.ReadAllText(Path.Combine(interrupted.DirectoryPath, "status.json")).Contains("\"complete\":false"), "incomplete status");
            }
            Console.WriteLine("PASS: 120000 samples, concurrent producers, invariant CSV, escaping, final drain, incomplete status"); return 0;
        } finally { Directory.Delete(root, true); }
    }
}
