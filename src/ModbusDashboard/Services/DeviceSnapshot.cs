using System.Globalization;
using System.Text;

namespace ModbusDashboard.Services;

/// <summary>
/// Turns a device's live values and history into short plain-text facts for the AI.
/// Trends and likely reasons are worked out here, because small language models
/// are unreliable at arithmetic and tend to invent causes.
/// </summary>
public static class DeviceSnapshot
{
    // A register that changed this many times or fewer is described by its changes, e.g. a setpoint.
    const int MaxStepChanges = 3;

    public static string Build(Device device)
    {
        var named = new List<Reading>();
        var unnamed = new List<int>();
        for (int i = 0; i < device.Values.Length; i++)
        {
            if (device.Label(i) is { } label)
                named.Add(new Reading(device.DisplayAddress(i), label, device.GetHistory(i)));
            else
                unnamed.Add(device.DisplayAddress(i));
        }

        var seconds = named.Select(r => r.Seconds).DefaultIfEmpty(0).Max();
        var text = new StringBuilder();
        text.AppendLine($"Device: {device.Config.Name}, {device.Status}, last reading {device.LastUpdated?.ToString("HH:mm:ss") ?? "none yet"}");
        if (device.LastError is not null) text.AppendLine($"Last error: {device.LastError}");
        foreach (var reading in named)
            if (reading.Warning is { } warning)
                text.AppendLine($"WARNING: {reading.Label.Name} is {reading.Show(reading.History[^1])}, {warning}. Check the device and the scale setting.");
        text.AppendLine($"Readings over the last {seconds} s:");
        foreach (var reading in named) text.AppendLine($"- {reading.Label.Name} ({reading.Address}): {Describe(reading, named)}{Limits(reading)}");
        if (unnamed.Count > 0) text.AppendLine($"- Registers without a name: {string.Join(", ", unnamed)}.");
        return text.ToString();
    }

    static string Describe(Reading r, List<Reading> all)
    {
        if (r.History.Count == 0) return "no readings yet.";

        var now = r.Show(r.History[^1]);
        if (r.Seconds == 0) return $"{now} now.";
        if (r.Changes.Count == 0) return $"{now} now, not changed.";
        if (r.IsStep) return $"{now} now, changed {string.Join(", then ", r.Changes.Select(r.Show))}.";

        var lowest = r.History.MinBy(s => s.Value)!;
        var highest = r.History.MaxBy(s => s.Value)!;
        if (r.Trend == 0)
            return $"steady, {now} now, with only its usual ups and downs between {r.Show(lowest)} and {r.Show(highest)}.";

        // Averages, not single readings, so the numbers always agree with the word "rising" or "falling".
        return $"{(r.Trend > 0 ? "rising" : "falling")}, from about {r.Show(r.Start)} to about {r.Show(r.End)}, {now} now. " +
               $"Lowest {r.Show(lowest)} at {lowest.Time:HH:mm:ss}, highest {r.Show(highest)} at {highest.Time:HH:mm:ss}. " +
               (LikelyReason(r, all) ?? "Reason: unknown.");
    }

    // Said for every reading, because a small model calls a value fine when nothing is written about it.
    static string Limits(Reading r) =>
        r.History.Count == 0 ? "" :
        r.Warning is { } warning ? $" It is {warning}." :
        r.Label.Limits is { } limits ? $" It is within its limits of {limits}." :
        " No limits are set, so nobody can say if this is OK.";

    /// <summary>A setpoint-like register in the same unit that was moved the same way, if there is one.</summary>
    static string? LikelyReason(Reading r, List<Reading> all)
    {
        foreach (var other in all)
        {
            if (other == r || !other.IsStep || other.Label.Unit != r.Label.Unit || r.Label.Unit == "") continue;
            var last = other.Changes[^1];
            if (Math.Sign(last.To.Value - last.From.Value) == r.Trend)
                return $"Likely reason: {other.Label.Name} was changed {other.Show(last)}.";
        }
        return null;
    }

    sealed record Change(Sample From, Sample To);

    sealed class Reading(int address, RegisterLabel label, IReadOnlyList<Sample> history)
    {
        public int Address => address;
        public RegisterLabel Label => label;
        public IReadOnlyList<Sample> History => history;
        public string? Warning => history.Count == 0 ? null : label.Warning(history[^1].Value);
        public int Seconds { get; } = history.Count == 0 ? 0 : (int)(history[^1].Time - history[0].Time).TotalSeconds;
        public List<Change> Changes { get; } =
            [.. history.Zip(history.Skip(1), (from, to) => new Change(from, to)).Where(c => c.From.Value != c.To.Value)];

        // The average of the first and the last fifth of the readings.
        public double Start { get; } = Average(history.Take(Part(history)));
        public double End { get; } = Average(history.TakeLast(Part(history)));

        /// <summary>1 rising, -1 falling, 0 steady, ignoring moves no bigger than the normal jitter.</summary>
        public int Trend
        {
            get
            {
                if (history.Count < 2) return 0;
                var jitter = history.Zip(history.Skip(1), (a, b) => Math.Abs(b.Value - a.Value)).Average();
                return Math.Abs(End - Start) <= 3 * jitter ? 0 : Math.Sign(End - Start);
            }
        }

        // Few changes over many readings: someone set it, it isn't a measurement.
        public bool IsStep => Changes.Count is > 0 and <= MaxStepChanges && Changes.Count * 4 <= history.Count;

        public string Show(Sample s) => Show(s.Value);

        public string Show(double raw) =>
            $"{Math.Round(raw * label.Scale, Decimals).ToString(CultureInfo.InvariantCulture)} {label.Unit}".Trim();

        public string Show(Change c) => $"from {Show(c.From)} to {Show(c.To)} at {c.To.Time:HH:mm:ss}";

        // As many decimals as the register has: 0.1 gives 1, 0.01 gives 2, 1 gives 0.
        int Decimals => label.Scale is > 0 and < 1 ? Math.Min(6, (int)Math.Ceiling(-Math.Log10(label.Scale))) : 0;

        static int Part(IReadOnlyList<Sample> h) => Math.Max(1, h.Count / 5);
        static double Average(IEnumerable<Sample> samples) => samples.Select(s => (double)s.Value).DefaultIfEmpty().Average();
    }
}
