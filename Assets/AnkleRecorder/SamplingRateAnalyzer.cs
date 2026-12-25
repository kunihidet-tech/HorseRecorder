using System;
using System.Collections.Generic;
using System.Globalization;
namespace AnkleRecorder
{
    // Caller owns synchronization. All intervals use the common monotonic receive clock.
    public sealed class SamplingRateAnalyzer
    {
        readonly Queue<long> recent = new Queue<long>();
        long first, last;
        double mean, m2, min, max;
        public long Count { get; private set; }
        public void Reset() { recent.Clear(); Count = 0; first = last = 0; mean = m2 = max = 0; min = double.PositiveInfinity; }
        public void Add(long ticks)
        {
            if (Count == 0) first = ticks;
            else {
                double interval = Recording.Seconds(ticks - last) * 1000;
                double delta = interval - mean; mean += delta / Count; m2 += delta * (interval - mean);
                min = Math.Min(min, interval); max = Math.Max(max, interval);
            }
            last = ticks; Count++; recent.Enqueue(ticks);
            while (recent.Count > 100000 || (recent.Count > 0 && Recording.Seconds(ticks - recent.Peek()) > 5)) recent.Dequeue();
        }
        public double AverageHz => Count > 1 && last > first ? (Count - 1) / Recording.Seconds(last - first) : 0;
        public double RecentHz(long now) {
            while (recent.Count > 0 && Recording.Seconds(now - recent.Peek()) > 5) recent.Dequeue();
            return recent.Count > 1 && last > recent.Peek() ? (recent.Count - 1) / Recording.Seconds(last - recent.Peek()) : 0;
        }
        public string CsvSummary() => string.Join(",", Count.ToString(CultureInfo.InvariantCulture), F(AverageHz), F(mean), F(Count > 1 ? Math.Sqrt(m2 / (Count - 1)) : 0), F(Count > 1 ? min : 0), F(max));
        public string Display(long now) => string.Format(CultureInfo.InvariantCulture, "{0} samples / 平均 {1:F1} Hz / 5秒 {2:F1} Hz\n間隔 平均 {3:F2} / SD {4:F2} / 最大 {5:F2} ms", Count, AverageHz, RecentHz(now), mean, Count > 1 ? Math.Sqrt(m2 / (Count - 1)) : 0, max);
        static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
    }
}
