using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using AnkleRecorder;

// Deterministic 9.2-second, 6-sensor input shared by the before/after writers.
class CsvBenchmark
{
    static int Main(string[] args)
    {
        string root = Path.Combine(Path.GetTempPath(), "csv-benchmark-" + Guid.NewGuid());
        string[] numbers = { "2FD21", "2D6D3", "2D44C", "2E769", "3047A", "2F0C9" };
        string[] names = { "右前", "左前", "右後", "左後", "オレンジ", "ティール" };
        string[] mounts = { "右前脚", "左前脚", "右後脚", "左後脚", "未使用", "未使用" };
        try
        {
            string metadata = File.ReadAllText(args[1]).Trim();
            using (var r = new Recording(root, metadata))
            {
                for (int i = 0; i < 5582; i++)
                {
                    int sensor = i % numbers.Length;
                    long received = r.StartTicks + i * 92L * Stopwatch.Frequency / (5581 * 10L);
                    var sample = new Sample {
                        Sensor = "A0000000-0000-4000-8000-00000000000" + sensor,
                        SensorNumber = numbers[sensor], DisplayName = names[sensor], Side = mounts[sensor],
                        MountDetail = sensor < 4 ? "管" : "",
                        SensorTimestamp = 9007199254740993L + i, ReceivedTicks = received,
                        Ax = (float)Math.Sin(i * .013) * 9.81f, Ay = 0, Az = (float)Math.Cos(i * .007) * 9.81f,
                        Qx = (float)Math.Sin(i * .001), Qy = 0, Qz = 0, Qw = (float)Math.Cos(i * .001)
                    };
                    if (!r.Add(sample)) throw new Exception("Sample rejected");
                    if (i % 700 == 100) {
                        string side = (i / 700) % 2 == 0 ? "左前" : "右前";
                        long pressed = received + Stopwatch.Frequency / 4000;
                        if (!r.AddEvent(new EventMarker("hoof_contact_manual_observer", side, pressed, r.StartUtc, null)))
                            throw new Exception("Marker rejected");
                    }
                    if (i % 200 == 0) Thread.Sleep(1);
                }
                r.Stop(true, "user_stop");
                if (r.Written != 5582 || r.WrittenEvents != 8 || r.Error != null) throw new Exception("Counts or writer error");
                string saved = r.Save(root, "速歩");
                File.Copy(saved, args[0], true);
                Console.WriteLine(Path.GetFileName(args[0]) + ": " + new FileInfo(saved).Length.ToString(CultureInfo.InvariantCulture) + " bytes; 5582 SAMPLE + 8 MARKER; 9.2 s");
            }
            return 0;
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
