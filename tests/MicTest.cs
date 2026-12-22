using System;
using System.Diagnostics;
using System.Reflection;
using DotWake;

// Read-only test. Neither captures audio nor invokes a shortcut.
internal static class MicTest
{
    private static void Check(object start, object stop, bool? expected)
    {
        if (ChatMic.UsageTimes(start, stop) != expected)
            throw new InvalidOperationException("Unexpected microphone time result.");
    }

    [MTAThread]
    private static int Main()
    {
        Check(300L, 0L, true);
        Check(300L, 200L, true);
        Check(300L, 300L, false);
        Check(300L, 400L, false);
        Check(0L, 0L, null);
        Check(null, 30L, null);
        Check("1", 10L, null);
        Check(10L, -9L, null);
        Console.WriteLine("Passed 8 microphone usage time tests.");
        foreach (var name in new [] { "CaptureSessions", "ConsentActivity" })
        {
            var method = typeof(ChatMic).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
            Console.WriteLine("{0} = {1}", name, method.Invoke(null, null) ?? "unknown");
        }
        const int count = 30;
        var timer = Stopwatch.StartNew();
        bool? state = null;
        for (int i = 0; i < count; ++i) state = ChatMic.IsActive();
        Console.WriteLine("Activity = {0}. Mean query time over {1} samples = {2:F2} ms.",
            (object)state ?? "unknown", count, timer.Elapsed.TotalMilliseconds / count);
        return state.HasValue ? 0 : 1;
    }
}
