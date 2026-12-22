using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DotWake
{
    // Read only the executable's own manifest. No download, PATH edits or working-directory changes.
    internal static class EngineBundle
    {
        const string Prefix = "assets/";
        const string Managed = "sherpa-onnx.dll";
        const string Runtime = "onnxruntime.dll";
        const string Native = "sherpa-onnx-c-api.dll";
        static readonly Assembly Host = typeof(EngineBundle).Assembly;
        static readonly object Gate = new object();
        static string loaded;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibraryEx(string path, IntPtr file, uint flags);

        internal static string Load()
        {
            return LoadAt(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
        }

        // The offline smoke test substitutes an empty, private directory for LocalApplicationData.
        internal static string LoadAt(string localData)
        {
            lock (Gate)
            {
                if (loaded != null) return loaded;
                if (IntPtr.Size != 8 || String.IsNullOrEmpty(localData) || !Path.IsPathRooted(localData))
                    throw new InvalidOperationException("需要 64 位 Windows 和可用的本地应用数据目录。");

                var files = ReadManifest();
                var signature = new StringBuilder();
                foreach (var file in files)
                    signature.Append(file.Key).Append('\t').Append(file.Value).Append('\n');
                string suffix;
                using (var input = new MemoryStream(Encoding.UTF8.GetBytes(signature.ToString())))
                    suffix = Hash(input).Substring(0, 24);
                string root = Path.Combine(localData, "HeyGPT");
                EnsureDirectory(root);
                string folder = Path.Combine(root, "engine-" + suffix);
                EnsureDirectory(folder);
                EnsureDirectory(Path.Combine(folder, "model"));
                EnsureDirectory(Path.Combine(folder, "licenses"));

                // Install to a temporary file in the same directory, then replace atomically.
                foreach (var file in files)
                    Install(Path.Combine(folder, file.Key), file.Key, file.Value);

                // AssemblyResolve runs after ordinary probing. Reject adjacent copies before
                // binding to the resource, even when a copy has a matching assembly name.
                foreach (string name in new[] { Managed, Native, Runtime, "sherpa-onnx.exe" })
                    if (File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name)))
                        throw new IOException("请将 Hey GPT 单独放到空文件夹中运行，避免加载同名文件。");
                byte[] managedBytes;
                using (var source = Resource(Managed))
                using (var buffer = new MemoryStream())
                {
                    source.CopyTo(buffer);
                    managedBytes = buffer.ToArray();
                }
                var managed = Assembly.Load(managedBytes);
                if (managed.GetName().Name != "sherpa-onnx")
                    throw new InvalidDataException("内嵌语音组件的名称不正确。");
                ResolveEventHandler resolve = delegate(object sender, ResolveEventArgs args)
                {
                    return String.Equals(args.Name, managed.FullName, StringComparison.OrdinalIgnoreCase)
                        ? managed : null;
                };
                AppDomain.CurrentDomain.AssemblyResolve += resolve;
                try
                {
                    if (!Object.ReferenceEquals(Assembly.Load(managed.GetName()), managed))
                        throw new FileLoadException("检测到其他同名语音组件，请将程序移到空目录运行。");
                    Preload(folder, Runtime, files[Runtime]);
                    Preload(folder, Native, files[Native]);
                }
                catch
                {
                    AppDomain.CurrentDomain.AssemblyResolve -= resolve;
                    throw;
                }
                loaded = folder;
                return folder;
            }
        }

        static SortedDictionary<string, string> ReadManifest()
        {
            var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string item in Host.GetManifestResourceNames())
            {
                if (!item.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                string name = item.Substring(Prefix.Length);
                if (name != Managed && name != Runtime && name != Native)
                {
                    string[] parts = name.Split('/');
                    if (parts.Length != 2 || (parts[0] != "model" && parts[0] != "licenses") ||
                        parts[1].Length == 0 || parts[1][0] == '.' || parts[1].EndsWith(".") ||
                        parts[1].Trim() != parts[1] || parts[1].IndexOfAny(Path.GetInvalidFileNameChars()) != -1)
                        throw new InvalidDataException("内嵌语音资源路径无效。");
                }
                if (!names.Add(name)) throw new InvalidDataException("内嵌语音资源重名。");
                using (Stream input = Resource(name)) result.Add(name, Hash(input));
            }
            foreach (string file in new[] { Managed, Native, Runtime, "model/tokens.txt", "model/keywords.txt" })
                if (!result.ContainsKey(file)) throw new InvalidDataException("缺少内嵌资源 " + file);
            foreach (string role in new[] { "encoder", "decoder", "joiner" })
            {
                int count = 0;
                foreach (string file in result.Keys)
                    if (file.StartsWith("model/" + role + "-", StringComparison.Ordinal) &&
                        file.EndsWith(".onnx", StringComparison.Ordinal)) count++;
                if (count != 1) throw new InvalidDataException("内嵌语音模型不完整。");
            }
            return result;
        }

        static Stream Resource(string name)
        {
            Stream stream = Host.GetManifestResourceStream(Prefix + name);
            if (stream == null) throw new InvalidDataException("无法读取语音资源 " + name);
            return stream;
        }

        static string Hash(Stream input)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(input)).Replace("-", "").ToLowerInvariant();
        }

        static void NoLinks(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("语音组件缓存中包含重定向路径，请检查本地 HeyGPT 文件夹。");
        }

        static void EnsureDirectory(string path)
        {
            Directory.CreateDirectory(path);
            NoLinks(path);
        }

        static void Install(string path, string name, string expected)
        {
            bool exists = File.Exists(path);
            if (exists)
            {
                NoLinks(path);
                using (var stream = File.OpenRead(path))
                    if (Hash(stream) == expected) return;
            }
            string temp = Path.Combine(Path.GetDirectoryName(path), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                using (var source = Resource(name))
                {
                    source.CopyTo(file);
                    file.Position = 0;
                    if (Hash(file) != expected) throw new IOException("语音资源写入校验失败。");
                }
                if (exists) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        static void Preload(string root, string name, string expected)
        {
            string path = Path.Combine(root, name);
            NoLinks(path);
            using (var input = File.OpenRead(path))
            {
                if (Hash(input) != expected) throw new IOException("本地语音组件校验失败。");
                // Explicit absolute path. Search only System32 for system dependencies.
                if (LoadLibraryEx(path, IntPtr.Zero, 0x800) == IntPtr.Zero)
                {
                    var error = new Win32Exception(Marshal.GetLastWin32Error());
                    throw new IOException("无法载入 " + name + "，" + error.Message, error);
                }
            }
        }
    }
}
