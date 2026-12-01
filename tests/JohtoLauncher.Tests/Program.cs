using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JohtoLauncher.Core;

// Pruebas del launcher con datos temporales.
//   JohtoLauncher.Tests.exe                      pruebas simuladas (servidor HTTP local de pruebas y cuenta simulada)
//   JohtoLauncher.Tests.exe --integracion <url>  además: servicio real del pack, Minecraft/Fabric/Java reales y arranque del juego
internal static partial class Program
{
    private static int _failed, _passed;
    private static string _tmp;

    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        _tmp = Path.Combine(Path.GetTempPath(), "johto-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Directory.CreateDirectory(_tmp);
        try
        {
            Section("Manifiesto", ManifestTests);
            Section("Sincronización del pack (simulada)", () => PackSyncTests().GetAwaiter().GetResult());
            Section("Ajustes de la instancia", InstanceSettingsTests);
            Section("Argumentos de arranque", LaunchArgsTests);
            Section("Cuenta Microsoft (simulada)", () => AuthTests().GetAwaiter().GetResult());
            Section("Dirección del servidor", AddressTests);
            var i = Array.IndexOf(args, "--integracion");
            if (i >= 0)
            {
                var url = i + 1 < args.Length ? args[i + 1] : AppDefaults.LocalManifestUrl;
                var mcDir = Array.IndexOf(args, "--minecraft") is int k && k >= 0 ? args[k + 1] : Path.Combine(Path.GetTempPath(), "johto-launcher-pruebas", "minecraft");
                var server = Array.IndexOf(args, "--servidor") is int s && s >= 0 ? args[s + 1] : ServerAddress.Default;
                Section("Integración real: servicio del pack, Mojang, Fabric y arranque", () => Integration(url, mcDir, server).GetAwaiter().GetResult());
            }
        }
        catch (Exception ex) { Fail("excepción no controlada: " + ex); }
        finally { try { Directory.Delete(_tmp, true); } catch (Exception) { } }
        Console.WriteLine($"\n{_passed} correctas, {_failed} fallidas");
        return _failed == 0 ? 0 : 1;
    }

    private static void Section(string name, Action body)
    {
        Console.WriteLine("\n== " + name);
        try { body(); }
        catch (Exception ex) { Fail("excepción: " + ex); }
    }

    private static void Check(bool ok, string name)
    {
        if (ok) { _passed++; Console.WriteLine("  OK    " + name); }
        else Fail(name);
    }

    private static void Fail(string name) { _failed++; Console.WriteLine("  FALLO " + name); }

    private static T Throws<T>(Action a) where T : Exception
    {
        try { a(); } catch (T ex) { return ex; } catch (AggregateException ag) when (ag.InnerException is T t) { return t; }
        return null;
    }

    private static async Task<T> ThrowsAsync<T>(Func<Task> a) where T : Exception
    {
        try { await a(); } catch (T ex) { return ex; }
        return null;
    }

    private static string Sha256(byte[] b) { using (var h = SHA256.Create()) return BitConverter.ToString(h.ComputeHash(b)).Replace("-", "").ToLowerInvariant(); }

    private static string Dir(string name) { var d = Path.Combine(_tmp, name); Directory.CreateDirectory(d); return d; }

    // ------------------------------------------------------------------ Manifiesto

    private static void ManifestTests()
    {
        var u = new Uri("http://127.0.0.1:8088/manifest.json");
        string M(string files) => "{\"schema\":1,\"minecraft\":\"1.21.1\",\"fabricLoader\":\"0.20.1\",\"release\":\"r1\",\"files\":[" + files + "]}";
        string F(string path, string url = null) => "{\"path\":\"" + path + "\",\"sha256\":\"" + new string('a', 64) + "\",\"size\":3,\"url\":\"" + (url ?? "objects/" + new string('a', 64)) + "\"}";

        var m = PackManifest.Parse(M(F("mods/a.jar") + "," + F("resourcepacks/Cobblemon-Johto.zip")), u);
        Check(m.Files.Count == 2 && m.Files[0].Url.AbsoluteUri == "http://127.0.0.1:8088/objects/" + new string('a', 64), "URL relativa resuelta junto al manifiesto");
        Check(m.ResourcePacks.SequenceEqual(new[] { "Cobblemon-Johto.zip" }), "paquetes de recursos detectados");
        foreach (var bad in new[] { "mods/../x.jar", "../mods/a.jar", "mods/a.txt", "config/a.jar", "mods\\\\a.jar", "C:/mods/a.jar", "mods/sub/a.jar", "resourcepacks/../../x", "resourcepacks/a.", "mods/CON.jar", "/mods/a.jar" })
            Check(Throws<InvalidDataException>(() => PackManifest.Parse(M(F(bad)), u)) != null, "ruta rechazada: " + bad);
        Check(Throws<InvalidDataException>(() => PackManifest.Parse(M(F("mods/a.jar") + "," + F("MODS/A.jar")), u)) != null, "ruta duplicada rechazada");
        Check(Throws<InvalidDataException>(() => PackManifest.Parse(M(F("mods/a.jar", "http://192.168.1.5/x")), u)) != null, "objeto por HTTP fuera del equipo rechazado");
        Check(Throws<InvalidDataException>(() => PackManifest.Parse(M("").Replace("\"schema\":1", "\"schema\":2"), u)) != null, "schema desconocido rechazado");
        Check(Throws<InvalidDataException>(() => PackManifest.Parse(M(F("mods/a.jar").Replace(new string('a', 64) + "\",\"size", "ABC\",\"size")), u)) != null, "sha256 no válido rechazado");
        Check(PackManifest.IsAllowedUrl(new Uri("https://johto.example.net/manifest.json"), out _), "HTTPS admitido");
        Check(PackManifest.IsAllowedUrl(new Uri("http://localhost:8088/manifest.json"), out _), "HTTP local admitido");
        Check(!PackManifest.IsAllowedUrl(new Uri("http://192.168.1.20:8088/manifest.json"), out var e) && e.Contains("HTTPS"), "HTTP de red local rechazado con explicación");
        Check(!PackManifest.IsAllowedUrl(new Uri("ftp://x/manifest.json"), out _), "otros esquemas rechazados");
    }

    // ------------------------------------------------------------------ Sincronización

    private sealed class FakePack
    {
        public readonly Dictionary<string, byte[]> Objects = new Dictionary<string, byte[]>();
        public readonly HashSet<string> Cut = new HashSet<string>();
        public readonly Dictionary<string, byte[]> Corrupt = new Dictionary<string, byte[]>();
        public string ManifestJson;

        public string Build(string release, params (string path, byte[] data)[] files)
        {
            var items = new List<string>();
            foreach (var f in files)
            {
                var sha = Sha256(f.data);
                Objects[sha] = f.data;
                items.Add($"{{\"path\":\"{f.path}\",\"sha256\":\"{sha}\",\"size\":{f.data.Length},\"url\":\"objects/{sha}\"}}");
            }
            ManifestJson = "{\"schema\":1,\"minecraft\":\"1.21.1\",\"fabricLoader\":\"0.20.1\",\"release\":\"" + release + "\",\"files\":[" + string.Join(",", items) + "]}";
            return ManifestJson;
        }

        public TestServer.Response Handle(TestServer.Request r)
        {
            if (r.Path == "/manifest.json") return TestServer.Response.Json(200, ManifestJson);
            if (!r.Path.StartsWith("/objects/")) return TestServer.Response.NotFound();
            var sha = r.Path.Substring(9);
            if (!Objects.TryGetValue(sha, out var data)) return TestServer.Response.NotFound();
            if (Corrupt.TryGetValue(sha, out var wrong)) return new TestServer.Response { Body = wrong };
            if (Cut.Contains(sha)) return new TestServer.Response { Body = data, CutAfter = data.Length / 2 };
            return new TestServer.Response { Body = data };
        }
    }

    private static byte[] Bytes(string seed, int size)
    {
        var b = new byte[size];
        new Random(seed.GetHashCode()).NextBytes(b);
        return b;
    }

    private static async Task PackSyncTests()
    {
        var pack = new FakePack();
        using (var server = new TestServer { Handler = null })
        using (var dl = new Downloader { StallTimeout = TimeSpan.FromSeconds(5) })
        {
            server.Handler = pack.Handle;
            var manifestUrl = new Uri(server.Base + "manifest.json");
            var game = Dir("instancia-pack");
            var sync = new PackSync(game);
            async Task<PackManifest> Fetch() => PackManifest.Parse(await dl.GetStringAsync(manifestUrl, CancellationToken.None), manifestUrl);

            var a1 = Bytes("a1", 300_000); var b1 = Bytes("b1", 120_000); var rp = Bytes("rp", 500_000);
            pack.Build("r1", ("mods/a-1.0.jar", a1), ("mods/b-1.0.jar", b1), ("resourcepacks/Cobblemon-Johto.zip", rp));

            // 1. Instalación limpia
            var m1 = await Fetch();
            Check(!sync.VerifyInstalled(out _), "instancia vacía: no se puede jugar todavía");
            var r = await sync.SyncAsync(m1, dl, null, CancellationToken.None);
            Check(r.Downloaded == 3, "instalación limpia: 3 archivos descargados");
            Check(File.ReadAllBytes(Path.Combine(game, "mods", "a-1.0.jar")).SequenceEqual(a1), "mod colocado con su contenido");
            Check(File.Exists(Path.Combine(game, "resourcepacks", "Cobblemon-Johto.zip")), "paquete de recursos colocado");
            Check(sync.VerifyInstalled(out _) && sync.LoadState().Release == "r1", "estado guardado: release r1 completa");
            Check(!Directory.EnumerateFiles(game, "*.part", SearchOption.AllDirectories).Any() && !File.Exists(sync.JournalFile), "sin restos .part ni anotación pendiente");

            // Datos del jugador que no deben tocarse
            File.WriteAllText(Path.Combine(game, "options.txt"), "key_key.jump:key.keyboard.space\nfov:0.5\n");
            Directory.CreateDirectory(Path.Combine(game, "saves", "MiMundo"));
            File.WriteAllText(Path.Combine(game, "saves", "MiMundo", "level.dat"), "mundo");
            Directory.CreateDirectory(Path.Combine(game, "screenshots"));
            File.WriteAllText(Path.Combine(game, "screenshots", "foto.png"), "png");
            Directory.CreateDirectory(Path.Combine(game, "resourcepacks"));
            File.WriteAllText(Path.Combine(game, "resourcepacks", "MiPack.zip"), "propio");

            // 2. Segunda apertura: nada que descargar
            server.ResetCounts();
            var m1b = await Fetch();
            Check(sync.Missing(m1b).Count == 0, "segunda apertura: nada pendiente");
            r = await sync.SyncAsync(m1b, dl, null, CancellationToken.None);
            Check(r.Downloaded == 0 && server.Total == 1, $"segunda apertura: sólo se pide el manifiesto ({server.Total} petición)");

            // 3. Actualización: cambia a, se retira b, se añade c; un .jar ajeno se aparta
            var a2 = Bytes("a2", 310_000); var c1 = Bytes("c1", 90_000);
            pack.Build("r2", ("mods/a-2.0.jar", a2), ("mods/c-1.0.jar", c1), ("resourcepacks/Cobblemon-Johto.zip", rp));
            File.WriteAllText(Path.Combine(game, "mods", "ajeno.jar"), "mod del jugador");
            server.ResetCounts();
            var m2 = await Fetch();
            r = await sync.SyncAsync(m2, dl, null, CancellationToken.None);
            var mods = Directory.GetFiles(Path.Combine(game, "mods")).Select(Path.GetFileName).OrderBy(x => x).ToArray();
            Check(mods.SequenceEqual(new[] { "a-2.0.jar", "c-1.0.jar" }), "actualización: mods = " + string.Join(", ", mods));
            Check(r.Removed.Contains("mods/a-1.0.jar") && r.Removed.Contains("mods/b-1.0.jar"), "actualización: mods obsoletos retirados");
            Check(r.Retired.Contains("mods/ajeno.jar") && Directory.EnumerateFiles(sync.RetiredDir, "ajeno.jar", SearchOption.AllDirectories).Any(), "mod ajeno apartado en .johto\\retirados (no borrado)");
            Check(r.Downloaded == 2 && server.HitsFor("/objects/" + Sha256(rp)) == 0, "actualización: sólo se descargan los archivos nuevos");
            Check(File.ReadAllText(Path.Combine(game, "options.txt")).Contains("fov:0.5") && File.Exists(Path.Combine(game, "saves", "MiMundo", "level.dat"))
                  && File.Exists(Path.Combine(game, "screenshots", "foto.png")) && File.Exists(Path.Combine(game, "resourcepacks", "MiPack.zip")),
                  "opciones, mundos, capturas y paquetes propios conservados");

            // 4. Interrupción: un archivo se corta a mitad. No se mezcla nada.
            var d1 = Bytes("d1", 400_000); var e1 = Bytes("e1", 200_000);
            pack.Build("r3", ("mods/a-2.0.jar", a2), ("mods/c-1.0.jar", c1), ("mods/d-1.0.jar", d1), ("mods/e-1.0.jar", e1), ("resourcepacks/Cobblemon-Johto.zip", rp));
            pack.Cut.Add(Sha256(d1));
            server.ResetCounts();
            var m3 = await Fetch();
            var err = await ThrowsAsync<DownloadException>(() => sync.SyncAsync(m3, dl, null, CancellationToken.None));
            Check(err != null && err.Message.Contains("d-1.0.jar"), "corte de conexión: error que nombra el archivo — " + err?.Message);
            Check(server.HitsFor("/objects/" + Sha256(d1)) == Downloader.Attempts, $"corte de conexión: {Downloader.Attempts} intentos");
            mods = Directory.GetFiles(Path.Combine(game, "mods")).Select(Path.GetFileName).OrderBy(x => x).ToArray();
            Check(mods.SequenceEqual(new[] { "a-2.0.jar", "c-1.0.jar" }) && sync.LoadState().Release == "r2" && sync.VerifyInstalled(out _),
                  "tras el fallo la instancia sigue entera en r2 (sin mezclar)");
            Check(!Directory.EnumerateFiles(game, "*.part", SearchOption.AllDirectories).Any(), "tras el fallo no quedan archivos .part");

            // Reintento con el servidor ya bien: e no se vuelve a pedir si se completó antes
            pack.Cut.Clear();
            var eHitsBefore = server.HitsFor("/objects/" + Sha256(e1));
            r = await sync.SyncAsync(await Fetch(), dl, null, CancellationToken.None);
            Check(sync.LoadState().Release == "r3" && File.ReadAllBytes(Path.Combine(game, "mods", "d-1.0.jar")).SequenceEqual(d1), "reintento: actualización completa a r3");
            Check(eHitsBefore == 1 && server.HitsFor("/objects/" + Sha256(e1)) == 1, "reintento: lo ya descargado y verificado no se repite");

            // 5. Archivo incorrecto (mismo tamaño, contenido distinto)
            var f1 = Bytes("f1", 150_000);
            pack.Build("r4", ("mods/a-2.0.jar", a2), ("mods/c-1.0.jar", c1), ("mods/d-1.0.jar", d1), ("mods/e-1.0.jar", e1), ("mods/f-1.0.jar", f1), ("resourcepacks/Cobblemon-Johto.zip", rp));
            pack.Corrupt[Sha256(f1)] = Bytes("otro", 150_000);
            err = await ThrowsAsync<DownloadException>(async () => await sync.SyncAsync(await Fetch(), dl, null, CancellationToken.None));
            Check(err != null && err.Message.Contains("SHA-256"), "archivo incorrecto: rechazado por huella — " + err?.Message);
            Check(!File.Exists(Path.Combine(game, "mods", "f-1.0.jar")) && sync.LoadState().Release == "r3", "archivo incorrecto: no se coloca y se mantiene r3");
            pack.Corrupt[Sha256(f1)] = Bytes("corto", 1000);
            err = await ThrowsAsync<DownloadException>(async () => await sync.SyncAsync(await Fetch(), dl, null, CancellationToken.None));
            Check(err != null && err.Message.Contains("bytes"), "tamaño distinto: rechazado — " + err?.Message);
            pack.Corrupt.Clear();
            await sync.SyncAsync(await Fetch(), dl, null, CancellationToken.None);
            Check(sync.LoadState().Release == "r4" && sync.VerifyInstalled(out _), "reintento tras archivo incorrecto: r4 completa");

            // 6. Archivo modificado a mano en la instancia → se repara
            File.WriteAllBytes(Path.Combine(game, "mods", "c-1.0.jar"), Bytes("roto", 90_000));
            Check(!sync.VerifyInstalled(out var why) && why.Contains("c-1.0.jar"), "mod alterado detectado sin red");
            r = await sync.SyncAsync(await Fetch(), dl, null, CancellationToken.None);
            Check(r.Downloaded == 1 && File.ReadAllBytes(Path.Combine(game, "mods", "c-1.0.jar")).SequenceEqual(c1), "mod alterado reparado");

            // 7. Corte mientras se colocaban archivos (anotación pendiente) → no se juega hasta completar
            File.WriteAllText(sync.JournalFile, "{}");
            Check(!sync.VerifyInstalled(out why) && why.Contains("no terminó"), "actualización a medias detectada: " + why);
            await sync.SyncAsync(await Fetch(), dl, null, CancellationToken.None);
            Check(!sync.Interrupted && sync.VerifyInstalled(out _), "actualización a medias completada al reintentar");

            // 8. Cancelación durante la descarga
            var g1 = Bytes("g1", 2_000_000);
            pack.Build("r5", ("mods/g-1.0.jar", g1), ("resourcepacks/Cobblemon-Johto.zip", rp));
            using (var cts = new CancellationTokenSource())
            {
                var m5 = await Fetch();
                cts.Cancel();
                var oce = await ThrowsAsync<OperationCanceledException>(() => sync.SyncAsync(m5, dl, null, cts.Token));
                Check(oce != null && sync.LoadState().Release == "r4" && File.Exists(Path.Combine(game, "mods", "f-1.0.jar")), "cancelar no cambia la instancia");
            }

            // 9. Servicio del pack caído: se informa y no se toca nada
            server.Handler = _ => TestServer.Response.NotFound();
            var down = await ThrowsAsync<DownloadException>(() => Fetch());
            Check(down != null && down.Message.Contains("404"), "manifiesto no disponible: error claro");
        }
    }

    // ------------------------------------------------------------------ options.txt y servers.dat

    private static void InstanceSettingsTests()
    {
        var game = Dir("instancia-ajustes");
        InstanceSettings.EnsureResourcePacks(game, new[] { "Cobblemon-Johto.zip" }, 3955);
        var opts = File.ReadAllText(Path.Combine(game, "options.txt"));
        Check(opts.Contains("version:3955") && InstanceSettings.ReadResourcePacks(game).Last() == "file/Cobblemon-Johto.zip", "options.txt nuevo con el paquete de Johto activo");

        File.WriteAllText(Path.Combine(game, "options.txt"), "version:3955\nfov:0.25\nresourcePacks:[\"vanilla\",\"fabric\",\"file/MiPack.zip\"]\nincompatibleResourcePacks:[\"file/Cobblemon-Johto.zip\"]\nkey_key.jump:key.keyboard.space\n");
        Check(InstanceSettings.EnsureResourcePacks(game, new[] { "Cobblemon-Johto.zip" }, 3955), "paquete desactivado: se activa");
        var lines = File.ReadAllLines(Path.Combine(game, "options.txt"));
        Check(lines.Contains("fov:0.25") && lines.Contains("key_key.jump:key.keyboard.space"), "resto de opciones intacto");
        Check(InstanceSettings.ReadResourcePacks(game).SequenceEqual(new[] { "vanilla", "fabric", "file/MiPack.zip", "file/Cobblemon-Johto.zip" }), "paquetes del jugador conservados, Johto añadido arriba");
        Check(lines.Contains("incompatibleResourcePacks:[]"), "Johto ya no figura como incompatible");
        Check(!InstanceSettings.EnsureResourcePacks(game, new[] { "Cobblemon-Johto.zip" }, 3955), "segunda vez: sin cambios");

        // servers.dat
        InstanceSettings.EnsureServerEntry(game, "127.0.0.1:25565");
        Check(InstanceSettings.ReadServerEntry(game) == "127.0.0.1:25565", "servers.dat creado con «Johto»");
        // Añadir un servidor del jugador con etiquetas variadas y comprobar que se conserva
        var root = Nbt.Read(File.ReadAllBytes(Path.Combine(game, "servers.dat")));
        var list = (NbtList)root["servers"].Value;
        var mine = new NbtCompound();
        mine["name"] = NbtTag.String("Servidor de Ñandú ☃");
        mine["ip"] = NbtTag.String("mc.example.org");
        mine["acceptTextures"] = NbtTag.Byte(1);
        mine["icon"] = NbtTag.String(new string('x', 3000));
        mine["n"] = new NbtTag(4, 1234567890123L);
        mine["f"] = new NbtTag(5, 1.5f);
        mine["ia"] = new NbtTag(11, new[] { 1, -2, 3 });
        list.Items.Add(NbtTag.Compound(mine));
        File.WriteAllBytes(Path.Combine(game, "servers.dat"), Nbt.Write(root));
        InstanceSettings.EnsureServerEntry(game, "192.168.1.20:25570");
        root = Nbt.Read(File.ReadAllBytes(Path.Combine(game, "servers.dat")));
        list = (NbtList)root["servers"].Value;
        var other = list.Items.Select(t => (NbtCompound)t.Value).FirstOrDefault(c => c.GetString("ip") == "mc.example.org");
        Check(InstanceSettings.ReadServerEntry(game) == "192.168.1.20:25570" && list.Items.Count == 2, "servers.dat: dirección de Johto actualizada sin duplicar");
        Check(other != null && other.GetString("name") == "Servidor de Ñandú ☃" && (long)other["n"].Value == 1234567890123L && (float)other["f"].Value == 1.5f
              && ((int[])other["ia"].Value).SequenceEqual(new[] { 1, -2, 3 }), "servers.dat: servidores del jugador conservados (UTF-8 modificado y tipos)");
    }

    // ------------------------------------------------------------------ Argumentos

    private static void LaunchArgsTests()
    {
        var vanilla = Json.Parse(@"{""arguments"":{""game"":[""--username"",""${auth_player_name}"",""--uuid"",""${auth_uuid}"",""--accessToken"",""${auth_access_token}"",""--gameDir"",""${game_directory}"",
            {""rules"":[{""action"":""allow"",""features"":{""is_demo_user"":true}}],""value"":""--demo""},
            {""rules"":[{""action"":""allow"",""features"":{""has_quick_plays_support"":true}}],""value"":[""--quickPlayPath"",""${quickPlayPath}""]},
            {""rules"":[{""action"":""allow"",""features"":{""is_quick_play_multiplayer"":true}}],""value"":[""--quickPlayMultiplayer"",""${quickPlayMultiplayer}""]}],
          ""jvm"":[{""rules"":[{""action"":""allow"",""os"":{""name"":""osx""}}],""value"":[""-XstartOnFirstThread""]},
            {""rules"":[{""action"":""allow"",""os"":{""name"":""windows""}}],""value"":""-XX:HeapDumpPath=x.heapdump""},
            ""-Djava.library.path=${natives_directory}"",""-cp"",""${classpath}""]}}");
        var plan = new LaunchPlan { VersionId = "fabric-loader-0.20.1-1.21.1", VersionType = "release", MainClass = "net.fabricmc.loader.impl.launch.knot.KnotClient", JavaExe = @"C:\j\bin\javaw.exe", NativesDir = Dir("natives"), AssetsRoot = @"C:\a", AssetIndex = "17", LibrariesDir = @"C:\l" };
        plan.ClassPath.AddRange(new[] { @"C:\l\a.jar", @"C:\Program Files\b.jar" });
        foreach (var a in vanilla.Obj("arguments").Arr("jvm")) plan.JvmArgs.Add(a);
        foreach (var a in vanilla.Obj("arguments").Arr("game")) plan.GameArgs.Add(a);
        var session = new PlayerSession { Name = "Jugador", Uuid = "0123456789abcdef0123456789abcdef", AccessToken = "TOKEN" };

        var cmd = GameLauncher.Build(plan, session, @"C:\juego\Johto", "127.0.0.1:25565", 4096, "0.2.0");
        var a2 = cmd.Args;
        int I(string s) => a2.IndexOf(s);
        Check(I("--quickPlayMultiplayer") >= 0 && a2[I("--quickPlayMultiplayer") + 1] == "127.0.0.1:25565", "conexión directa: --quickPlayMultiplayer 127.0.0.1:25565");
        Check(I("--demo") < 0 && I("--quickPlayPath") < 0 && I("-XstartOnFirstThread") < 0, "sin modo demo, sin opciones de macOS");
        Check(I("-XX:HeapDumpPath=x.heapdump") >= 0 && I("-Xmx4096M") >= 0, "opciones de Windows y memoria");
        Check(a2[I("-cp") + 1] == @"C:\l\a.jar;C:\Program Files\b.jar", "classpath");
        Check(I(plan.MainClass) > I("-cp") && I("--username") > I(plan.MainClass), "orden: JVM, clase principal, juego");
        Check(a2[I("--accessToken") + 1] == "TOKEN" && !cmd.Redacted("TOKEN").Contains("TOKEN"), "token pasado al juego y oculto en el registro");
        var noJoin = GameLauncher.Build(plan, session, @"C:\juego", null, 4096, "0.2.0");
        Check(noJoin.Args.IndexOf("--quickPlayMultiplayer") < 0, "sin conexión directa si se desactiva");
        Check(GameLauncher.Quote(@"C:\Program Files\x") == "\"C:\\Program Files\\x\"" && GameLauncher.Quote("-DFabricMcEmu= net.minecraft.client.main.Main ") == "\"-DFabricMcEmu= net.minecraft.client.main.Main \""
              && GameLauncher.Quote(@"a\""b") == "\"a\\\\\\\"b\"" && GameLauncher.Quote(@"C:\dir\ x\") == "\"C:\\dir\\ x\\\\\"", "entrecomillado de argumentos de Windows");
        Check(Maven.Path("net.fabricmc:fabric-loader:0.20.1") == "net/fabricmc/fabric-loader/0.20.1/fabric-loader-0.20.1.jar"
              && Maven.Path("org.lwjgl:lwjgl:3.3.3:natives-windows") == "org/lwjgl/lwjgl/3.3.3/lwjgl-3.3.3-natives-windows.jar", "rutas Maven");
        Check(Maven.Key("org.ow2.asm:asm:9.6") == Maven.Key("org.ow2.asm:asm:9.10.1") && Maven.Key("org.lwjgl:lwjgl:3.3.3") != Maven.Key("org.lwjgl:lwjgl:3.3.3:natives-windows"), "duplicados de librerías por grupo:artefacto[:clasificador]");
    }

    private static void AddressTests()
    {
        Check(ServerAddress.Normalize("127.0.0.1:25565") == "127.0.0.1:25565", "dirección inicial");
        Check(ServerAddress.Normalize(" 192.168.1.20 ") == "192.168.1.20:25565", "puerto por defecto");
        Check(ServerAddress.Normalize("johto.example.net:25570") == "johto.example.net:25570", "nombre con puerto");
        Check(ServerAddress.Normalize("host:99999") == null && ServerAddress.Normalize("a b") == null, "direcciones no válidas");
        var data = Dir("datos-direccion");
        var svc = new LauncherService(new AppPaths(_tmp, data), new AppDefaults { ServerAddress = "johto.example.net:25565", ManifestUrl = "https://johto.example.net/manifest.json" });
        Check(svc.ServerAddressText == "johto.example.net:25565" && svc.ManifestUrlText == "https://johto.example.net/manifest.json", "valores del administrador como iniciales");
        Check(svc.TrySetServerAddress("192.168.1.20:25570", out _) && svc.TrySetManifestUrl("http://127.0.0.1:8088/manifest.json", out _), "guardar dirección y URL");
        Check(!svc.TrySetManifestUrl("http://192.168.1.20:8088/manifest.json", out var err) && err.Contains("HTTPS"), "URL HTTP remota rechazada");
        var again = new LauncherService(new AppPaths(_tmp, data), new AppDefaults { ServerAddress = "johto.example.net:25565", ManifestUrl = "https://johto.example.net/manifest.json" });
        Check(again.ServerAddressText == "192.168.1.20:25570" && again.ManifestUrlText == "http://127.0.0.1:8088/manifest.json", "se conservan al reabrir (por separado)");
        Check(LauncherService.AddressLabel("127.0.0.1:25565") == "Este equipo" && LauncherService.AddressLabel("192.168.1.20:25565") == "Otro equipo", "etiqueta de la dirección");
    }
}
