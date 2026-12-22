using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DotWake
{
    internal static class ChinesePhones
    {
        static readonly Lazy<Dictionary<char, string>> Lexicon =
            new Lazy<Dictionary<char, string>>(Load);
        static Dictionary<char, string> Load()
        {
            var map = new Dictionary<char, string>();
            string path = Path.Combine(WakeListener.AssetsDirectory, "model", "zh.txt");
            foreach (var line in File.ReadLines(path, Encoding.UTF8))
                if (line.Length > 2 && line[1] == ' ') map[line[0]] = line.Substring(2);
            return map;
        }
        internal static string Get(char ch)
        {
            string phones;
            return Lexicon.Value.TryGetValue(ch, out phones) ? phones : null;
        }
    }
}
