using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace JohtoLauncher.Core
{
    /// <summary>Servicios oficiales de Mojang y Fabric.</summary>
    public sealed class MinecraftEndpoints
    {
        public Uri VersionManifest { get; set; } = new Uri("https://piston-meta.mojang.com/mc/game/version_manifest_v2.json");
        public string FabricProfile { get; set; } = "https://meta.fabricmc.net/v2/versions/loader/{0}/{1}/profile/json";
        public Uri JavaRuntimes { get; set; } = new Uri("https://launchermeta.mojang.com/v1/products/java-runtime/2ec0cc96c44e5a76b9c8b7c39df7210883d12871/all.json");
        public string AssetsBase { get; set; } = "https://resources.download.minecraft.net/";
    }

    /// <summary>Lo necesario para arrancar una versión ya instalada.</summary>
    public sealed class LaunchPlan
    {
        public string VersionId { get; set; }
        public string VersionType { get; set; }
        public string MainClass { get; set; }
        public string JavaExe { get; set; }
        public List<string> ClassPath { get; } = new List<string>();
        public List<object> JvmArgs { get; } = new List<object>();
        public List<object> GameArgs { get; } = new List<object>();
        public string LoggingArg { get; set; }
        public string NativesDir { get; set; }
        public string LibrariesDir { get; set; }
        public string AssetsRoot { get; set; }
        public string AssetIndex { get; set; }
        public int DataVersion { get; set; }
        public int DownloadedFiles { get; set; }
    }

    /// <summary>
    /// Instala Minecraft Java, Fabric, librerías, assets y el runtime Java de Mojang en una carpeta propia del launcher.
    /// No necesita ni usa ningún otro launcher. La segunda vez sólo comprueba tamaños y no descarga nada.
    /// </summary>
    public sealed class MinecraftInstaller
    {
        private readonly string _root;
        private readonly Downloader _dl;
        private readonly MinecraftEndpoints _ep;

        public MinecraftInstaller(string root, Downloader dl, MinecraftEndpoints ep = null)
        {
            _root = root;
            _dl = dl;
            _ep = ep ?? new MinecraftEndpoints();
        }

        public string VersionsDir => Path.Combine(_root, "versions");
        public string LibrariesDir => Path.Combine(_root, "libraries");
        public string AssetsDir => Path.Combine(_root, "assets");
        public string RuntimeDir => Path.Combine(_root, "runtime");

        public static string RuntimePlatform()
        {
            if (!Environment.Is64BitOperatingSystem) return null;
            return RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "windows-arm64" : "windows-x64";
        }

        public async Task<LaunchPlan> InstallAsync(string mc, string loader, Action<string> stage, Action<long, long> progress, CancellationToken ct)
        {
            var platform = RuntimePlatform() ?? throw new InvalidOperationException("Minecraft Java 1.21 necesita Windows de 64 bits.");

            stage?.Invoke("Comprobando Minecraft " + mc + " y Fabric " + loader + "…");
            var vanilla = await VanillaJsonAsync(mc, ct).ConfigureAwait(false);
            var fabricId = $"fabric-loader-{loader}-{mc}";
            var fabric = await FabricJsonAsync(fabricId, mc, loader, ct).ConfigureAwait(false);

            var plan = new LaunchPlan
            {
                VersionId = fabricId,
                VersionType = vanilla.Str("type") ?? "release",
                MainClass = fabric.Str("mainClass") ?? vanilla.Str("mainClass"),
                LibrariesDir = LibrariesDir,
                AssetsRoot = AssetsDir,
                NativesDir = Path.Combine(VersionsDir, fabricId, "natives"),
            };
            var items = new List<DownloadItem>();

            // Cliente
            var client = vanilla.Obj("downloads").Obj("client") ?? throw new InvalidDataException("La versión no tiene cliente descargable.");
            var clientJar = Path.Combine(VersionsDir, mc, mc + ".jar");
            items.Add(Item(client, clientJar, "minecraft " + mc));

            // Librerías: las de Fabric tienen prioridad sobre las de Minecraft con el mismo grupo y artefacto.
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var nativesToExtract = new List<string>();
            foreach (var lib in fabric.Arr("libraries").OfType<Dictionary<string, object>>())
            {
                if (!Rules.Allowed(lib.Arr("rules"), null)) continue;
                var name = lib.Str("name");
                if (name == null || !seen.Add(Maven.Key(name))) continue;
                var rel = Maven.Path(name);
                var baseUrl = lib.Str("url") ?? "https://maven.fabricmc.net/";
                var target = Path.Combine(LibrariesDir, rel.Replace('/', '\\'));
                var sha1 = lib.Str("sha1");
                items.Add(new DownloadItem
                {
                    Url = new Uri(new Uri(baseUrl.EndsWith("/") ? baseUrl : baseUrl + "/"), rel),
                    Target = target,
                    Size = lib.Long("size"),
                    HashKind = sha1 != null ? HashKind.Sha1 : HashKind.None,
                    Hash = sha1,
                    Label = name,
                });
                plan.ClassPath.Add(target);
            }
            foreach (var lib in vanilla.Arr("libraries").OfType<Dictionary<string, object>>())
            {
                if (!Rules.Allowed(lib.Arr("rules"), null)) continue;
                var name = lib.Str("name");
                var downloads = lib.Obj("downloads");
                var artifact = downloads.Obj("artifact");
                if (artifact != null && name != null && seen.Add(Maven.Key(name)))
                {
                    var target = Path.Combine(LibrariesDir, (artifact.Str("path") ?? Maven.Path(name)).Replace('/', '\\'));
                    items.Add(Item(artifact, target, name));
                    plan.ClassPath.Add(target);
                }
                // Formato antiguo de nativos (no lo usa 1.21, se mantiene por compatibilidad).
                var nativeKey = lib.Obj("natives").Str("windows");
                var classifier = nativeKey != null ? downloads.Obj("classifiers").Obj(nativeKey.Replace("${arch}", "64")) : null;
                if (classifier != null)
                {
                    var target = Path.Combine(LibrariesDir, classifier.Str("path").Replace('/', '\\'));
                    items.Add(Item(classifier, target, name + " (nativos)"));
                    nativesToExtract.Add(target);
                }
            }
            plan.ClassPath.Add(clientJar);

            // Argumentos
            foreach (var a in vanilla.Obj("arguments").Arr("jvm")) plan.JvmArgs.Add(a);
            foreach (var a in fabric.Obj("arguments").Arr("jvm")) plan.JvmArgs.Add(a);
            foreach (var a in vanilla.Obj("arguments").Arr("game")) plan.GameArgs.Add(a);
            foreach (var a in fabric.Obj("arguments").Arr("game")) plan.GameArgs.Add(a);

            // Configuración de registros
            var logging = vanilla.Obj("logging").Obj("client");
            var logFile = logging.Obj("file");
            if (logFile != null && logging.Str("argument") != null)
            {
                var target = Path.Combine(AssetsDir, "log_configs", logFile.Str("id"));
                items.Add(Item(logFile, target, "log4j"));
                plan.LoggingArg = logging.Str("argument").Replace("${path}", target);
            }

            // Assets
            var assetIndex = vanilla.Obj("assetIndex") ?? throw new InvalidDataException("La versión no indica sus assets.");
            plan.AssetIndex = assetIndex.Str("id");
            var indexFile = Path.Combine(AssetsDir, "indexes", plan.AssetIndex + ".json");
            await EnsureAsync(Item(assetIndex, indexFile, "índice de assets"), ct).ConfigureAwait(false);
            var objects = Json.ParseFile(indexFile).Obj("objects") ?? new Dictionary<string, object>();
            var seenHashes = new HashSet<string>();
            foreach (var o in objects.Values.OfType<Dictionary<string, object>>())
            {
                var hash = o.Str("hash");
                if (hash == null || hash.Length != 40 || !seenHashes.Add(hash)) continue;
                var sub = hash.Substring(0, 2) + "/" + hash;
                items.Add(new DownloadItem
                {
                    Url = new Uri(_ep.AssetsBase + sub),
                    Target = Path.Combine(AssetsDir, "objects", hash.Substring(0, 2), hash),
                    Size = o.Long("size"),
                    HashKind = HashKind.Sha1,
                    Hash = hash,
                    Label = "asset " + hash,
                });
            }

            // Java de Mojang
            var component = vanilla.Obj("javaVersion").Str("component") ?? "java-runtime-delta";
            var javaHome = Path.Combine(RuntimeDir, component, platform);
            items.AddRange(await RuntimeItemsAsync(component, platform, javaHome, ct).ConfigureAwait(false));
            plan.JavaExe = Path.Combine(javaHome, "bin", "javaw.exe");

            // Descargar sólo lo que falta
            var missing = items.Where(i => !Present(i)).GroupBy(i => i.Target, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).ToList();
            plan.DownloadedFiles = missing.Count;
            if (missing.Count > 0)
            {
                long total = missing.Sum(i => i.Size ?? 0), done = 0;
                stage?.Invoke($"Descargando Minecraft, Fabric y Java ({missing.Count} archivos)…");
                progress?.Invoke(0, total);
                await _dl.DownloadAllAsync(missing, 8, d => progress?.Invoke(Interlocked.Add(ref done, d), total), ct).ConfigureAwait(false);
            }

            Directory.CreateDirectory(plan.NativesDir);
            foreach (var jar in nativesToExtract) ExtractNatives(jar, plan.NativesDir);
            plan.DataVersion = ReadDataVersion(clientJar);
            if (!File.Exists(plan.JavaExe)) throw new InvalidDataException("El runtime de Java no contiene javaw.exe.");
            return plan;
        }

        private static DownloadItem Item(Dictionary<string, object> d, string target, string label)
        {
            var sha1 = d.Str("sha1");
            return new DownloadItem
            {
                Url = new Uri(d.Str("url") ?? throw new InvalidDataException("Falta la URL de " + label)),
                Target = target,
                Size = d.Long("size"),
                HashKind = sha1 != null ? HashKind.Sha1 : HashKind.None,
                Hash = sha1,
                Label = label,
            };
        }

        private static bool Present(DownloadItem i)
        {
            var fi = new FileInfo(i.Target);
            return fi.Exists && (!i.Size.HasValue || fi.Length == i.Size.Value) && (i.Size.HasValue || fi.Length > 0);
        }

        private async Task EnsureAsync(DownloadItem item, CancellationToken ct)
        {
            if (File.Exists(item.Target))
            {
                try { Downloader.Verify(item, item.Target); return; }
                catch (InvalidDataException) { }
            }
            await _dl.DownloadAsync(item, null, ct).ConfigureAwait(false);
        }

        private async Task<Dictionary<string, object>> VanillaJsonAsync(string mc, CancellationToken ct)
        {
            var file = Path.Combine(VersionsDir, mc, mc + ".json");
            var cached = TryParse(file);
            if (cached != null && cached.Str("id") == mc) return cached;
            var manifest = Json.Parse(await _dl.GetStringAsync(_ep.VersionManifest, ct).ConfigureAwait(false));
            var entry = manifest.Arr("versions").OfType<Dictionary<string, object>>().FirstOrDefault(v => v.Str("id") == mc)
                        ?? throw new InvalidDataException($"Mojang no publica la versión {mc}.");
            await _dl.DownloadAsync(new DownloadItem { Url = new Uri(entry.Str("url")), Target = file, HashKind = entry.Str("sha1") != null ? HashKind.Sha1 : HashKind.None, Hash = entry.Str("sha1"), Label = mc + ".json" }, null, ct).ConfigureAwait(false);
            return Json.ParseFile(file);
        }

        private async Task<Dictionary<string, object>> FabricJsonAsync(string id, string mc, string loader, CancellationToken ct)
        {
            var file = Path.Combine(VersionsDir, id, id + ".json");
            var cached = TryParse(file);
            if (cached != null && cached.Str("id") == id) return cached;
            var url = new Uri(string.Format(_ep.FabricProfile, Uri.EscapeDataString(mc), Uri.EscapeDataString(loader)));
            var text = await _dl.GetStringAsync(url, ct).ConfigureAwait(false);
            var json = Json.Parse(text);
            if (json.Str("id") != id || json.Str("inheritsFrom") != mc || json.Str("mainClass") == null)
                throw new InvalidDataException($"Fabric no ofrece el cargador {loader} para Minecraft {mc}.");
            Json.WriteFileAtomic(file, text);
            return json;
        }

        private async Task<List<DownloadItem>> RuntimeItemsAsync(string component, string platform, string javaHome, CancellationToken ct)
        {
            var manifestFile = Path.Combine(RuntimeDir, component, platform + ".manifest.json");
            var manifest = TryParse(manifestFile);
            if (manifest == null)
            {
                var all = Json.Parse(await _dl.GetStringAsync(_ep.JavaRuntimes, ct).ConfigureAwait(false));
                var entry = all.Obj(platform)?.Arr(component).OfType<Dictionary<string, object>>().FirstOrDefault()
                            ?? throw new InvalidDataException($"Mojang no ofrece Java «{component}» para {platform}.");
                var m = entry.Obj("manifest");
                await _dl.DownloadAsync(Item(m, manifestFile, "runtime Java"), null, ct).ConfigureAwait(false);
                manifest = Json.ParseFile(manifestFile);
            }
            var items = new List<DownloadItem>();
            var full = Path.GetFullPath(javaHome) + "\\";
            foreach (var kv in manifest.Obj("files") ?? new Dictionary<string, object>())
            {
                var f = kv.Value as Dictionary<string, object>;
                var target = Path.GetFullPath(Path.Combine(javaHome, kv.Key.Replace('/', '\\')));
                if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Ruta no válida en el runtime de Java.");
                switch (f.Str("type"))
                {
                    case "directory": Directory.CreateDirectory(target); break;
                    case "file":
                        var raw = f.Obj("downloads").Obj("raw") ?? throw new InvalidDataException("Archivo de Java sin descarga: " + kv.Key);
                        items.Add(Item(raw, target, "java " + kv.Key));
                        break;
                }
            }
            return items;
        }

        private static Dictionary<string, object> TryParse(string file)
        {
            try { return File.Exists(file) ? Json.ParseFile(file) : null; }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException || ex is InvalidDataException) { return null; }
        }

        private static void ExtractNatives(string jar, string dir)
        {
            using (var zip = ZipFile.OpenRead(jar))
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.StartsWith("META-INF", StringComparison.OrdinalIgnoreCase) || e.Name.Length == 0) continue;
                    var target = Path.Combine(dir, e.Name);
                    if (!File.Exists(target)) e.ExtractToFile(target);
                }
        }

        /// <summary>Versión de datos de Minecraft (options.txt la necesita para no aplicar conversiones antiguas).</summary>
        public static int ReadDataVersion(string clientJar)
        {
            try
            {
                using (var zip = ZipFile.OpenRead(clientJar))
                {
                    var e = zip.GetEntry("version.json");
                    if (e == null) return 0;
                    using (var r = new StreamReader(e.Open()))
                        return (int)(Json.Parse(r.ReadToEnd()).Long("world_version") ?? 0);
                }
            }
            catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is ArgumentException) { return 0; }
        }
    }

    public static class Maven
    {
        /// <summary>grupo:artefacto[:clasificador] (sin versión): para quitar duplicados.</summary>
        public static string Key(string name)
        {
            var p = name.Split(':');
            return p.Length >= 4 ? p[0] + ":" + p[1] + ":" + p[3] : p.Length >= 2 ? p[0] + ":" + p[1] : name;
        }

        /// <summary>grupo:artefacto:versión[:clasificador][@ext] → ruta relativa en el repositorio.</summary>
        public static string Path(string name)
        {
            var ext = "jar";
            var at = name.IndexOf('@');
            if (at >= 0) { ext = name.Substring(at + 1); name = name.Substring(0, at); }
            var p = name.Split(':');
            if (p.Length < 3) throw new InvalidDataException("Nombre de librería no válido: " + name);
            var file = p[1] + "-" + p[2] + (p.Length >= 4 ? "-" + p[3] : "") + "." + ext;
            return p[0].Replace('.', '/') + "/" + p[1] + "/" + p[2] + "/" + file;
        }
    }

    /// <summary>Reglas de los JSON de versión (sistema operativo, arquitectura y características).</summary>
    public static class Rules
    {
        public static bool Allowed(IEnumerable<object> rules, IDictionary<string, bool> features)
        {
            var list = rules?.OfType<Dictionary<string, object>>().ToList();
            if (list == null || list.Count == 0) return true;
            var allowed = false;
            foreach (var r in list)
            {
                if (Matches(r, features)) allowed = r.Str("action") == "allow";
            }
            return allowed;
        }

        private static bool Matches(Dictionary<string, object> rule, IDictionary<string, bool> features)
        {
            var os = rule.Obj("os");
            if (os != null)
            {
                var name = os.Str("name");
                if (name != null && name != "windows") return false;
                var arch = os.Str("arch");
                if (arch != null && !(arch == "x86" && !Environment.Is64BitOperatingSystem)) return false;
            }
            var feats = rule.Obj("features");
            if (feats != null)
            {
                foreach (var kv in feats)
                {
                    var have = features != null && features.TryGetValue(kv.Key, out var v) && v;
                    if (!(kv.Value is bool want) || want != have) return false;
                }
            }
            return true;
        }
    }
}
