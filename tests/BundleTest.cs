using System;
using System.IO;
using System.Runtime.CompilerServices;
using SherpaOnnx;

namespace DotWake
{
    // Compile with kws/WakeListener.cs, /define:SHERPA and the app's /resource:... arguments.
    // No microphone or network access. Only a second of synthetic silence is decoded.
    internal static class BundleTest
    {
        static void Main()
        {
            var sandbox = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "测试缓存");
            var root = EngineBundle.LoadAt(sandbox);
            if (root != EngineBundle.LoadAt(sandbox)) throw new Exception("Bundle not reused");
            Console.WriteLine("Engine root: " + root);
            ExerciseModel(root);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static void ExerciseModel(string dir)
        {
            if (typeof(KeywordSpotter).Assembly.Location != "")
                throw new Exception("Managed DLL was not loaded from memory");
            WakeListener.AssetsDirectory = dir;
            using (var spotter = WakeListener.CreateSpotter(0.80f))
            using (var stream = WakeListener.CreateStream(spotter))
            {
                stream.AcceptWaveform(16000, new float[16000]);
                stream.InputFinished();
                int steps = 0;
                while (spotter.IsReady(stream))
                {
                    spotter.Decode(stream);
                    if (!String.IsNullOrEmpty(spotter.GetResult(stream).Keyword))
                        throw new Exception("Unexpected activation on silence");
                    steps++;
                }
                if (steps == 0) throw new Exception("Model did not run");
                Console.WriteLine("PASS: model decoded silence, {0} steps", steps);
            }
        }
    }
}
