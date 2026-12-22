using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace DotWake
{
    internal static class PackageCheck
    {
        [DllImport("winmm.dll")]
        static extern uint waveInOpen(IntPtr handle, uint id, byte[] format, IntPtr callback, IntPtr data, uint flags);

        static void Main(string[] args)
        {
            Assembly app=Assembly.ReflectionOnlyLoadFrom(Path.GetFullPath(args[0]));
            PortableExecutableKinds kind;
            ImageFileMachine arch;
            app.ManifestModule.GetPEKind(out kind,out arch);
            if (arch!=ImageFileMachine.AMD64) throw new InvalidDataException("Wrong architecture");
            int count=0;
            foreach(string file in Directory.GetFiles(@"kws\assets","*",SearchOption.AllDirectories))
            {
                string resource=file.Substring(4).Replace('\\','/');
                using (var source=File.OpenRead(file))
                using (var embedded=app.GetManifestResourceStream(resource))
                using (var sha=SHA256.Create())
                    if (embedded==null || !sha.ComputeHash(source).SequenceEqual(sha.ComputeHash(embedded)))
                        throw new InvalidDataException("Resource mismatch " + resource);
                count++;
            }
            Console.WriteLine("PASS: {0} embedded files, {1}, {2}",count,arch,app.GetName().Version);
            Console.WriteLine("Referenced assemblies: "+String.Join(", ",app.GetReferencedAssemblies().Select(n=>n.Name)));
            if (count != 15) throw new InvalidDataException("Missing bundled resources");
            if (args.Length == 2 && args[1] == "--resources-only") return;
            // WAVE_FORMAT_QUERY is capability-only. It never opens an audio stream.
            byte[] format={1,0,1,0,128,62,0,0,0,125,0,0,2,0,16,0,0,0};
            var devices=Microphones.All();
            foreach(var device in devices)
            {
                uint result=waveInOpen(IntPtr.Zero,device.Id,format,IntPtr.Zero,IntPtr.Zero,1);
                if (result!=0) throw new Exception("Device format check error: "+result);
            }
            Console.WriteLine("PASS: mono PCM 16kHz query, mapper and {0} devices",devices.Count-1);
        }
    }
}
