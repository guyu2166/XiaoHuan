using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace DotWake
{
    // Metadata only. Does not open a recording stream or change the selected input.
    internal static class DevicesTest
    {
        [STAThread]
        static void Main()
        {
            var watch = Stopwatch.StartNew();
            var inputs = Microphones.All();
            Console.WriteLine("waveIn inputs: {0}. Initial list: {1:F2} ms", inputs.Count - 1, watch.Elapsed.TotalMilliseconds);
            if (inputs.Count == 0 || inputs[0].Key != "" || inputs[0].Id != uint.MaxValue ||
                String.IsNullOrEmpty(inputs[0].Name)) throw new Exception("Missing mapper");

            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var ids = new HashSet<uint>();
            int indexed = 0;
            foreach (var input in inputs)
            {
                if (!names.Add(input.Name) || !keys.Add(input.Key) || !ids.Add(input.Id) ||
                    String.IsNullOrEmpty(input.Name) || input.Name != input.ToString())
                    throw new Exception("Invalid or duplicated device");
                if (input.Key.StartsWith("endpoint:", StringComparison.Ordinal)) indexed++;
            }
            watch.Restart();
            string first = Microphones.Fingerprint();
            string[] fields = first.Split('\0');
            Console.WriteLine("Endpoint keys: {0}. Console default: {1}. Multimedia default: {2}. Initial fingerprint: {3:F2} ms",
                indexed, keys.Contains("endpoint:" + fields[fields.Length - 2]),
                keys.Contains("endpoint:" + fields[fields.Length - 1]), watch.Elapsed.TotalMilliseconds);
            const int samples = 30;
            watch.Restart();
            for (int i = 0; i < samples; i++)
                if (Microphones.Fingerprint() != first) throw new Exception("Device list or defaults changed");
            Console.WriteLine("PASS: {0} stable reads, mean {1:F3} ms", samples, watch.Elapsed.TotalMilliseconds / samples);
        }
    }
}
