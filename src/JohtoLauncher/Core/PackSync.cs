using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace JohtoLauncher.Core
{
    public sealed class InstalledFile
    {
        public string Path { get; set; }
        public string Sha256 { get; set; }
        public long Size { get; set; }
        public long Ticks { get; set; }
    }

    public sealed class InstanceState
    {
        public string Release { get; set; }
        public string Minecraft { get; set; }
        public string FabricLoader { get; set; }
        public List<InstalledFile> Files { get; set; } = new List<InstalledFile>();
    }

    public sealed class SyncResult
    {
        public int Downloaded { get; set; }
        public long DownloadedBytes { get; set; }
        public List<string> Removed { get; } = new List<string>();
        public List<string> Retired { get; } = new List<string>();
        public bool Changed => Downloaded > 0 || Removed.Count > 0 || Retired.Count > 0;
    }

    /// <summary>
    /// Mantiene los mods y recursos de la instancia de Johto iguales al manifiesto.
    /// Orden: descargar y verificar todo aparte → anotar «aplicando» → colocar → retirar obsoletos → guardar estado.
    /// Si algo falla antes de colocar, la instancia sigue entera en la versión anterior; si se corta mientras se
    /// coloca, la anotación impide jugar hasta completar la actualización.
    /// </summary>
    public sealed class PackSync
    {
        private readonly string _gameDir;

        public PackSync(string gameDir)
        {
            _gameDir = gameDir;
        }

        public string MetaDir => Path.Combine(_gameDir, ".johto");
        public string StateFile => Path.Combine(MetaDir, "estado.json");
        public string JournalFile => Path.Combine(MetaDir, "aplicando.json");
        public string CacheDir => Path.Combine(MetaDir, "descargas");
        public string RetiredDir => Path.Combine(MetaDir, "retirados");

        public InstanceState LoadState()
        {
            try
            {
                if (!File.Exists(StateFile)) return null;
                return Json.Serializer().Deserialize<InstanceState>(File.ReadAllText(StateFile));
            }
            catch (Exception ex) when (ex is IOException || ex is ArgumentException || ex is InvalidOperationException) { return null; }
        }

        public bool Interrupted => File.Exists(JournalFile);

        /// <summary>Comprueba sin red que la versión instalada está completa (para jugar si no hay conexión con el servicio).</summary>
        public bool VerifyInstalled(out string problem)
        {
            problem = null;
            if (Interrupted) { problem = "La última actualización del pack no terminó."; return false; }
            var st = LoadState();
            if (st == null) { problem = "El pack de Johto aún no está instalado."; return false; }
            foreach (var f in st.Files)
            {
                if (!IsInstalled(f.Path, f.Sha256, f.Size, st)) { problem = $"Falta o ha cambiado {f.Path}."; return false; }
            }
            return true;
        }

        /// <summary>¿Hace falta descargar algo? (sin tocar la red)</summary>
        public List<PackFile> Missing(PackManifest m)
        {
            var st = LoadState();
            return m.Files.Where(f => !IsInstalled(f.Path, f.Sha256, f.Size, st)).ToList();
        }

        public async Task<SyncResult> SyncAsync(PackManifest m, Downloader dl, Action<long, long> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(MetaDir);
            var result = new SyncResult();
            var previous = LoadState();
            var needed = m.Files.Where(f => !IsInstalled(f.Path, f.Sha256, f.Size, previous)).ToList();

            // 1. Descargar aparte, a la caché por huella. Reutiliza lo que ya se bajó en un intento anterior.
            Directory.CreateDirectory(CacheDir);
            var toFetch = new List<DownloadItem>();
            long already = 0;
            foreach (var f in needed)
            {
                var cached = CachePath(f.Sha256);
                var item = new DownloadItem { Url = f.Url, Target = cached, Size = f.Size, HashKind = HashKind.Sha256, Hash = f.Sha256, Label = f.Path };
                if (File.Exists(cached))
                {
                    try { Downloader.Verify(item, cached); already += f.Size; continue; }
                    catch (InvalidDataException) { FileUtil.TryDelete(cached); }
                }
                if (toFetch.All(x => x.Target != cached)) toFetch.Add(item);
            }
            long total = toFetch.Sum(i => i.Size ?? 0), done = 0;
            progress?.Invoke(0, total);
            await dl.DownloadAllAsync(toFetch, 4, d => progress?.Invoke(Interlocked.Add(ref done, d), total), ct).ConfigureAwait(false);
            result.Downloaded = toFetch.Count;
            result.DownloadedBytes = total;

            // 2. Colocar. A partir de aquí no se cancela: es rápido (mover en el mismo disco).
            Json.WriteFileAtomic(JournalFile, Json.Serialize(new { release = m.Release, started = DateTime.UtcNow.ToString("o") }));
            foreach (var f in needed)
            {
                var target = Full(f.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                // Copia (no mover): la caché se conserva hasta cerrar la anotación por si hay que repetir este paso.
                File.Copy(CachePath(f.Sha256), target + ".johto-tmp", true);
                FileUtil.ReplaceOrMove(target + ".johto-tmp", target);
            }

            // 3. Retirar lo que ya no está en el manifiesto.
            var wanted = new HashSet<string>(m.Files.Select(f => f.Path), StringComparer.OrdinalIgnoreCase);
            if (previous != null)
            {
                foreach (var old in previous.Files.Where(o => !wanted.Contains(o.Path)))
                {
                    var p = Full(old.Path);
                    if (File.Exists(p)) { File.Delete(p); result.Removed.Add(old.Path); }
                    RemoveEmptyParents(p);
                }
            }
            // La carpeta mods pertenece a Johto: un .jar ajeno al pack se aparta (no se borra) para no mezclar versiones.
            var modsDir = Path.Combine(_gameDir, "mods");
            if (Directory.Exists(modsDir))
            {
                string stamp = null;
                foreach (var jar in Directory.GetFiles(modsDir, "*.jar"))
                {
                    var rel = "mods/" + Path.GetFileName(jar);
                    if (wanted.Contains(rel)) continue;
                    stamp = stamp ?? DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    var dest = Path.Combine(RetiredDir, stamp, Path.GetFileName(jar));
                    Directory.CreateDirectory(Path.GetDirectoryName(dest));
                    File.Move(jar, dest);
                    result.Retired.Add(rel);
                }
            }

            // 4. Guardar el estado y cerrar la anotación.
            var state = new InstanceState { Release = m.Release, Minecraft = m.Minecraft, FabricLoader = m.FabricLoader };
            foreach (var f in m.Files)
            {
                var fi = new FileInfo(Full(f.Path));
                state.Files.Add(new InstalledFile { Path = f.Path, Sha256 = f.Sha256, Size = f.Size, Ticks = fi.LastWriteTimeUtc.Ticks });
            }
            Json.WriteFileAtomic(StateFile, Json.Serialize(state));
            File.Delete(JournalFile);
            foreach (var leftover in Directory.GetFiles(CacheDir)) FileUtil.TryDelete(leftover);
            return result;
        }

        private bool IsInstalled(string relPath, string sha, long size, InstanceState state)
        {
            var full = Full(relPath);
            var fi = new FileInfo(full);
            if (!fi.Exists || fi.Length != size) return false;
            var known = state?.Files.FirstOrDefault(x => string.Equals(x.Path, relPath, StringComparison.OrdinalIgnoreCase));
            // Huella ya comprobada y el archivo no se ha tocado desde entonces: no se vuelve a leer entero.
            if (known != null && known.Sha256 == sha && known.Size == size && known.Ticks == fi.LastWriteTimeUtc.Ticks) return true;
            return Downloader.HashFile(full, HashKind.Sha256) == sha;
        }

        private string CachePath(string sha) => Path.Combine(CacheDir, sha);

        private string Full(string rel) => Path.Combine(_gameDir, rel.Replace('/', Path.DirectorySeparatorChar));

        private void RemoveEmptyParents(string file)
        {
            var dir = Path.GetDirectoryName(file);
            var stop = new[] { Path.Combine(_gameDir, "mods"), Path.Combine(_gameDir, "resourcepacks"), _gameDir };
            while (dir != null && !stop.Any(s => string.Equals(s.TrimEnd('\\'), dir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
            {
                if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any()) return;
                Directory.Delete(dir);
                dir = Path.GetDirectoryName(dir);
            }
        }
    }
}
