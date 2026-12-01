using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;

namespace JohtoLauncher.Core
{
    public sealed class PackFile
    {
        public string Path { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
        public Uri Url { get; set; }
    }

    /// <summary>Manifiesto que publica el servidor de Johto (schema 1).</summary>
    public sealed class PackManifest
    {
        public string Minecraft { get; set; }
        public string FabricLoader { get; set; }
        public string Release { get; set; }
        public List<PackFile> Files { get; set; } = new List<PackFile>();

        public long TotalSize => Files.Sum(f => f.Size);

        /// <summary>Nombres de los paquetes de recursos (primer nivel de resourcepacks/).</summary>
        public IEnumerable<string> ResourcePacks =>
            Files.Where(f => f.Path.StartsWith("resourcepacks/", StringComparison.Ordinal))
                 .Select(f => f.Path.Split('/')[1]).Distinct(StringComparer.OrdinalIgnoreCase);

        private static readonly Regex PathRule = new Regex(@"\A(?:mods/[^/]+\.jar|resourcepacks/[^/]+(?:/[^/]+)*)\z");
        private static readonly Regex BadSegment = new Regex(@"(?:\A|/)(?:\.{1,2}|[^/]*[. ])(?:/|\z)");
        private static readonly Regex Version = new Regex(@"\A[0-9A-Za-z][0-9A-Za-z.+\-_]{0,63}\z");
        private static readonly Regex Hex64 = new Regex(@"\A[0-9a-f]{64}\z");
        private static readonly HashSet<string> Reserved = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };

        public static bool IsValidPath(string p)
        {
            if (string.IsNullOrEmpty(p) || p.Length > 200 || !PathRule.IsMatch(p) || BadSegment.IsMatch(p)) return false;
            if (p.IndexOfAny(new[] { '\\', ':', '*', '?', '"', '<', '>', '|' }) >= 0 || p.Any(c => c < 32)) return false;
            return p.Split('/').All(s => !Reserved.Contains(s.Split('.')[0]));
        }

        /// <summary>
        /// HTTPS siempre; HTTP sólo en el propio equipo (prueba en el anfitrión).
        /// </summary>
        public static bool IsAllowedUrl(Uri u, out string error)
        {
            error = null;
            if (u == null || !u.IsAbsoluteUri) { error = "La URL del manifiesto debe ser absoluta (https://…/manifest.json)."; return false; }
            if (u.Scheme == Uri.UriSchemeHttps) return true;
            if (u.Scheme == Uri.UriSchemeHttp && IsLoopback(u.Host)) return true;
            error = u.Scheme == Uri.UriSchemeHttp
                ? "Sólo se admite HTTP en este equipo (127.0.0.1 o localhost). Para otros equipos usa HTTPS."
                : "La URL debe empezar por https://.";
            return false;
        }

        public static bool IsLoopback(string host)
        {
            host = host.Trim('[', ']');
            if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)) return true;
            return IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip);
        }

        public static PackManifest Parse(string json, Uri manifestUrl)
        {
            Dictionary<string, object> root;
            try { root = Json.Parse(json); }
            catch (Exception ex) when (ex is ArgumentException || ex is InvalidOperationException || ex is InvalidDataException)
            { throw new InvalidDataException("El manifiesto no es JSON válido."); }

            if (root.Long("schema") != 1) throw new InvalidDataException("Versión de manifiesto no admitida (se esperaba schema 1). Actualiza el launcher.");
            var m = new PackManifest
            {
                Minecraft = root.Str("minecraft"),
                FabricLoader = root.Str("fabricLoader"),
                Release = root.Str("release"),
            };
            if (m.Minecraft == null || !Version.IsMatch(m.Minecraft)) throw new InvalidDataException("El manifiesto no indica una versión de Minecraft válida.");
            if (m.FabricLoader == null || !Version.IsMatch(m.FabricLoader)) throw new InvalidDataException("El manifiesto no indica una versión de Fabric válida.");
            if (string.IsNullOrWhiteSpace(m.Release) || m.Release.Length > 128) throw new InvalidDataException("El manifiesto no indica la versión del pack (release).");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var o in root.Arr("files"))
            {
                var f = o as Dictionary<string, object> ?? throw new InvalidDataException("Entrada de archivo no válida en el manifiesto.");
                var path = f.Str("path");
                var sha = f.Str("sha256");
                var size = f.Long("size");
                var url = f.Str("url");
                if (!IsValidPath(path)) throw new InvalidDataException($"Ruta no permitida en el manifiesto: {path}");
                if (!seen.Add(path)) throw new InvalidDataException($"Ruta repetida en el manifiesto: {path}");
                if (sha == null || !Hex64.IsMatch(sha)) throw new InvalidDataException($"SHA-256 no válido para {path}");
                if (size == null || size < 0 || size > 4L * 1024 * 1024 * 1024) throw new InvalidDataException($"Tamaño no válido para {path}");
                if (string.IsNullOrEmpty(url)) throw new InvalidDataException($"Falta la URL de {path}");
                Uri abs;
                try { abs = new Uri(manifestUrl, url); }
                catch (UriFormatException) { throw new InvalidDataException($"URL no válida para {path}"); }
                if (!IsAllowedUrl(abs, out _)) throw new InvalidDataException($"URL no permitida para {path}: {abs}");
                m.Files.Add(new PackFile { Path = path, Sha256 = sha, Size = size.Value, Url = abs });
            }
            if (m.Files.Count == 0) throw new InvalidDataException("El manifiesto no contiene archivos.");
            return m;
        }
    }
}
