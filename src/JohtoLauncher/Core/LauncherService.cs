using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JohtoLauncher.Core
{
    public sealed class LauncherProgress
    {
        public string Stage { get; set; }
        public long Done { get; set; }
        public long Total { get; set; }
    }

    public sealed class PrepareResult
    {
        public LaunchPlan Plan { get; set; }
        public PackManifest Manifest { get; set; }
        public SyncResult Sync { get; set; }
        public string Release { get; set; }
        /// <summary>No se pudo leer el manifiesto y se usa la versión ya instalada.</summary>
        public string OfflineWarning { get; set; }
    }

    public sealed class PlayResult
    {
        public bool Started { get; set; }
        public string Message { get; set; }
        public AuthException LoginBlocked { get; set; }
        public LaunchCommand Command { get; set; }
        public Process Process { get; set; }
    }

    /// <summary>Orquesta el launcher: pack del servidor, Minecraft, cuenta y arranque. Sin interfaz.</summary>
    public sealed class LauncherService : IDisposable
    {
        private readonly object _gate = new object();
        private readonly ConfigStore _store;
        private readonly SessionStore _sessions;
        private readonly MinecraftEndpoints _mcEndpoints;
        private readonly AuthEndpoints _authEndpoints;
        private readonly Action<Uri> _browser;
        private LauncherConfig _config;
        private Process _game;

        public LauncherService(AppPaths paths, AppDefaults defaults, Downloader downloader = null,
            MinecraftEndpoints mcEndpoints = null, AuthEndpoints authEndpoints = null, Action<Uri> browser = null)
        {
            Paths = paths;
            Defaults = defaults ?? new AppDefaults();
            Downloader = downloader ?? new Downloader();
            _mcEndpoints = mcEndpoints;
            _authEndpoints = authEndpoints;
            _browser = browser;
            _store = new ConfigStore(paths.DataDir);
            _sessions = new SessionStore(paths.DataDir);
            _config = _store.Load();
            Sync = new PackSync(paths.GameDir);
        }

        public AppPaths Paths { get; }
        public AppDefaults Defaults { get; }
        public Downloader Downloader { get; }
        public PackSync Sync { get; }
        public string ConfigFile => _store.FilePath;
        public string LogFile => Path.Combine(Paths.DataDir, "launcher.log");
        public static string Version => Assembly.GetExecutingAssembly().GetName().Version.ToString(3);

        // ---------------- Ajustes ----------------

        public string ManifestUrlText { get { lock (_gate) return string.IsNullOrWhiteSpace(_config.ManifestUrl) ? Defaults.ManifestUrl : _config.ManifestUrl; } }

        public bool TrySetManifestUrl(string text, out string error)
        {
            text = (text ?? "").Trim();
            if (!Uri.TryCreate(text, UriKind.Absolute, out var u)) { error = "Escribe la URL completa del manifiesto, por ejemplo https://johto.example.net/manifest.json."; return false; }
            if (!PackManifest.IsAllowedUrl(u, out error)) return false;
            lock (_gate)
            {
                _config.ManifestUrl = text == Defaults.ManifestUrl ? null : text;
                _store.Save(_config);
            }
            return true;
        }

        public void ResetManifestUrl() { lock (_gate) { _config.ManifestUrl = null; _store.Save(_config); } }

        public string DefaultServerAddress => ServerAddress.Normalize(Defaults.ServerAddress) ?? ServerAddress.Default;

        public string ServerAddressText { get { lock (_gate) return string.IsNullOrWhiteSpace(_config.ServerAddress) ? DefaultServerAddress : _config.ServerAddress; } }

        public static string AddressLabel(string address) =>
            ServerAddress.TryParse(address, out var a, out _) && PackManifest.IsLoopback(a.Host) ? "Este equipo" : "Otro equipo";

        public bool TrySetServerAddress(string text, out string error)
        {
            if (!ServerAddress.TryParse(text, out var addr, out error)) return false;
            lock (_gate)
            {
                var s = addr.ToString();
                _config.ServerAddress = s == DefaultServerAddress ? null : s;
                _store.Save(_config);
            }
            return true;
        }

        public void ResetServerAddress() { lock (_gate) { _config.ServerAddress = null; _store.Save(_config); } }

        public bool JoinDirectly
        {
            get { lock (_gate) return _config.JoinDirectly; }
            set { lock (_gate) { _config.JoinDirectly = value; _store.Save(_config); } }
        }

        public int MemoryMb { get { lock (_gate) return _config.MemoryMb > 0 ? _config.MemoryMb : GameLauncher.RecommendedMemoryMb(); } }

        // ---------------- Cuenta ----------------

        public bool LoginConfigured => MicrosoftAuth.IsValidClientId(Defaults.MicrosoftClientId);

        public StoredAccount Account => _sessions.Load();

        private MicrosoftAuth Auth() => new MicrosoftAuth(Defaults.MicrosoftClientId, Downloader.Client, _authEndpoints, _browser);

        public async Task<StoredAccount> LoginAsync(CancellationToken ct)
        {
            var acc = await Auth().LoginInteractiveAsync(ct).ConfigureAwait(false);
            _sessions.Save(acc);
            Log($"Sesión iniciada: {acc.Name}");
            return acc;
        }

        public void Logout()
        {
            _sessions.Clear();
            Log("Sesión cerrada");
        }

        /// <summary>Sesión válida de Minecraft: la guardada, renovada en silencio o, si hace falta, en el navegador.</summary>
        public async Task<PlayerSession> EnsureSessionAsync(bool allowInteractive, CancellationToken ct)
        {
            var auth = Auth();
            var acc = _sessions.Load();
            if (acc != null && acc.ClientId == Defaults.MicrosoftClientId)
            {
                if (acc.McTokenValid)
                {
                    try
                    {
                        var p = await auth.GetProfileAsync(acc.McToken, ct).ConfigureAwait(false);
                        acc.Name = p.Item1;
                        acc.Uuid = p.Item2;
                        _sessions.Save(acc);
                        return acc.ToSession();
                    }
                    catch (AuthException ex) when (ex.Kind == AuthBlock.SessionExpired) { }
                }
                try
                {
                    acc = await auth.RefreshAsync(acc, ct).ConfigureAwait(false);
                    _sessions.Save(acc);
                    return acc.ToSession();
                }
                catch (AuthException ex) when (ex.Kind == AuthBlock.SessionExpired && allowInteractive) { _sessions.Clear(); }
            }
            if (!allowInteractive) throw new AuthException(AuthBlock.SessionExpired, "Microsoft", "Inicia sesión con tu cuenta de Microsoft.");
            return (await LoginAsync(ct).ConfigureAwait(false)).ToSession();
        }

        // ---------------- Preparar ----------------

        public string InstalledRelease => Sync.LoadState()?.Release;

        /// <summary>Descarga y verifica el pack y Minecraft. No necesita cuenta.</summary>
        public async Task<PrepareResult> PrepareAsync(IProgress<LauncherProgress> progress, CancellationToken ct)
        {
            void Report(string stage, long done = 0, long total = 0) => progress?.Report(new LauncherProgress { Stage = stage, Done = done, Total = total });
            if (GameRunning) throw new InvalidOperationException("Minecraft está abierto. Ciérralo antes de actualizar.");
            var result = new PrepareResult();
            var url = new Uri(ManifestUrlText);
            if (!PackManifest.IsAllowedUrl(url, out var urlError)) throw new InvalidOperationException(urlError);

            Report("Consultando el pack de Johto…");
            string minecraft, loader;
            try
            {
                var text = await Downloader.GetStringAsync(url, ct).ConfigureAwait(false);
                result.Manifest = PackManifest.Parse(text, url);
            }
            catch (DownloadException ex)
            {
                // Sin conexión con el servicio del pack: se puede jugar con la versión instalada si está completa.
                if (!Sync.VerifyInstalled(out var problem))
                    throw new DownloadException($"No se puede leer el pack de Johto en {url}: {ex.Message.TrimEnd('.')}. {problem} Comprueba que el servicio del pack está en marcha y pulsa Reintentar.", ex);
                result.OfflineWarning = $"No se ha podido comprobar si hay actualizaciones ({ex.Message.TrimEnd('.')}). Se usa la versión instalada.";
                Log("Manifiesto no disponible, se usa la versión instalada: " + ex.Message);
            }

            if (result.Manifest != null)
            {
                var m = result.Manifest;
                var missing = Sync.Missing(m);
                if (missing.Count > 0 || Sync.Interrupted || InstalledRelease != m.Release)
                {
                    Report($"Descargando el pack de Johto ({missing.Count} archivos)…", 0, missing.Sum(f => f.Size));
                    result.Sync = await Sync.SyncAsync(m, Downloader,
                        (d, t) => Report($"Descargando el pack de Johto ({missing.Count} archivos)…", d, t), ct).ConfigureAwait(false);
                    Log($"Pack {m.Release}: {result.Sync.Downloaded} descargados, retirados: {string.Join(", ", result.Sync.Removed.Concat(result.Sync.Retired))}");
                }
                minecraft = m.Minecraft;
                loader = m.FabricLoader;
            }
            else
            {
                var st = Sync.LoadState();
                minecraft = st.Minecraft;
                loader = st.FabricLoader;
            }
            result.Release = InstalledRelease;

            var installer = new MinecraftInstaller(Paths.MinecraftDir, Downloader, _mcEndpoints);
            result.Plan = await installer.InstallAsync(minecraft, loader, s => Report(s), (d, t) => Report($"Descargando Minecraft {minecraft}, Fabric y Java…", d, t), ct).ConfigureAwait(false);
            if (result.Plan.DownloadedFiles > 0) Log($"Minecraft {minecraft} + Fabric {loader}: {result.Plan.DownloadedFiles} archivos descargados");

            var packs = (result.Manifest?.ResourcePacks ?? Sync.LoadState().Files.Where(f => f.Path.StartsWith("resourcepacks/")).Select(f => f.Path.Split('/')[1]).Distinct()).ToList();
            InstanceSettings.EnsureResourcePacks(Paths.GameDir, packs, result.Plan.DataVersion);
            InstanceSettings.EnsureServerEntry(Paths.GameDir, ServerAddressText);
            Report("Johto está listo.", 1, 1);
            return result;
        }

        // ---------------- Jugar ----------------

        public bool GameRunning { get { lock (_gate) return _game != null && !_game.HasExited; } }

        public async Task<PlayResult> PlayAsync(IProgress<LauncherProgress> progress, CancellationToken ct)
        {
            if (GameRunning) return new PlayResult { Message = "Minecraft ya está abierto." };
            var prep = await PrepareAsync(progress, ct).ConfigureAwait(false);

            progress?.Report(new LauncherProgress { Stage = "Comprobando tu cuenta de Minecraft…" });
            PlayerSession session;
            try { session = await EnsureSessionAsync(true, ct).ConfigureAwait(false); }
            catch (AuthException ex)
            {
                Log($"Inicio de sesión bloqueado ({ex.Kind}, {ex.Stage}): {ex.Message}");
                return new PlayResult { LoginBlocked = ex, Message = "El pack y Minecraft están preparados. " + ex.Message };
            }

            progress?.Report(new LauncherProgress { Stage = "Abriendo Minecraft…" });
            var join = JoinDirectly ? ServerAddressText : null;
            var r = StartGame(prep.Plan, session, join);
            if (prep.OfflineWarning != null) r.Message = prep.OfflineWarning + "\n" + r.Message;
            return r;
        }

        /// <summary>Arranca el juego ya preparado con una sesión dada.</summary>
        public PlayResult StartGame(LaunchPlan plan, PlayerSession session, string joinAddress)
        {
            var cmd = GameLauncher.Build(plan, session, Paths.GameDir, joinAddress, MemoryMb, Version);
            Log("Arranque: " + GameLauncher.Quote(cmd.JavaExe) + " " + cmd.Redacted(session.AccessToken));
            var p = GameLauncher.Start(cmd);
            lock (_gate) _game = p;
            return new PlayResult
            {
                Started = true,
                Command = cmd,
                Process = p,
                Message = joinAddress != null
                    ? $"Minecraft se está abriendo como {session.Name} y entrará directamente en {joinAddress}."
                    : $"Minecraft se está abriendo como {session.Name}. En Multijugador tienes «Johto» ({ServerAddressText}).",
            };
        }

        /// <summary>Espera unos segundos para detectar un cierre inmediato y explicar dónde mirar.</summary>
        public static async Task<string> WatchStartAsync(Process p, string gameDir, TimeSpan window)
        {
            var exited = await Task.Run(() => p.WaitForExit((int)window.TotalMilliseconds)).ConfigureAwait(false);
            if (!exited) return null;
            if (p.ExitCode == 0) return "Minecraft se ha cerrado.";
            var crash = Directory.Exists(Path.Combine(gameDir, "crash-reports"))
                ? Directory.GetFiles(Path.Combine(gameDir, "crash-reports")).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                : null;
            return $"Minecraft se ha cerrado al arrancar (código {p.ExitCode}). Revisa {crash ?? Path.Combine(gameDir, "logs", "latest.log")}.";
        }

        public void Log(string line)
        {
            try
            {
                Directory.CreateDirectory(Paths.DataDir);
                File.AppendAllText(LogFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + line + Environment.NewLine, Encoding.UTF8);
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        public void Dispose() => Downloader.Dispose();
    }
}
