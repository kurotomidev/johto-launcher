using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace JohtoLauncher.Core
{
    /// <summary>Lectura de JSON sin dependencias externas (JavaScriptSerializer de .NET Framework).</summary>
    public static class Json
    {
        public static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 };

        public static Dictionary<string, object> Parse(string text)
        {
            var o = Serializer().DeserializeObject(text) as Dictionary<string, object>;
            if (o == null) throw new InvalidDataException("Se esperaba un objeto JSON.");
            return o;
        }

        public static Dictionary<string, object> ParseFile(string path) => Parse(File.ReadAllText(path, Encoding.UTF8));

        public static string Serialize(object o) => Serializer().Serialize(o);

        public static Dictionary<string, object> Obj(this Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) ? v as Dictionary<string, object> : null;

        public static IEnumerable<object> Arr(this Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is object[] a ? a : Enumerable.Empty<object>();

        public static string Str(this Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is string s ? s : null;

        public static long? Long(this Dictionary<string, object> d, string key)
        {
            if (d == null || !d.TryGetValue(key, out var v) || v == null) return null;
            switch (v)
            {
                case int i: return i;
                case long l: return l;
                case decimal m when m == Math.Floor(m): return (long)m;
                case double f when f == Math.Floor(f): return (long)f;
                default: return null;
            }
        }

        public static bool Bool(this Dictionary<string, object> d, string key) =>
            d != null && d.TryGetValue(key, out var v) && v is bool b && b;

        public static void WriteFileAtomic(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var tmp = path + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            FileUtil.ReplaceOrMove(tmp, path);
        }

        public static string Inv(long n) => n.ToString(CultureInfo.InvariantCulture);
    }

    public static class FileUtil
    {
        /// <summary>Sustituye <paramref name="target"/> por <paramref name="source"/> de forma atómica en el mismo volumen.</summary>
        public static void ReplaceOrMove(string source, string target)
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(target)) File.Replace(source, target, null, true);
                    else File.Move(source, target);
                    return;
                }
                catch (IOException) when (attempt < 5)
                {
                    // Antivirus o indexador con el archivo abierto un instante.
                    System.Threading.Thread.Sleep(200 * (attempt + 1));
                }
                catch (UnauthorizedAccessException) when (attempt < 5)
                {
                    System.Threading.Thread.Sleep(200 * (attempt + 1));
                }
            }
        }

        public static void TryDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
