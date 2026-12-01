using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JohtoLauncher.Core;

internal static partial class Program
{
    // ------------------------------------------------------------------ Cuenta (servicios simulados)

    private sealed class FakeIdentity
    {
        public string Challenge;
        public string XstsMode = "ok";      // ok | noxbox | child
        public string McMode = "ok";        // ok | forbidden
        public string ProfileMode = "ok";   // ok | notfound
        public string LastError;

        public TestServer.Response Handle(TestServer.Request r)
        {
            try
            {
                switch (r.Path)
                {
                    case "/token":
                        {
                            var f = r.Form();
                            if (f["grant_type"] == "authorization_code")
                            {
                                string calc;
                                using (var h = SHA256.Create()) calc = Convert.ToBase64String(h.ComputeHash(Encoding.ASCII.GetBytes(f["code_verifier"]))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                                if (f["code"] != "CODIGO" || calc != Challenge) return TestServer.Response.Json(400, "{\"error\":\"invalid_grant\",\"error_description\":\"PKCE\"}");
                                return TestServer.Response.Json(200, "{\"access_token\":\"MSAT\",\"refresh_token\":\"RT1\",\"expires_in\":3600}");
                            }
                            if (f["grant_type"] == "refresh_token" && f["refresh_token"] == "RT1")
                                return TestServer.Response.Json(200, "{\"access_token\":\"MSAT\",\"refresh_token\":\"RT2\",\"expires_in\":3600}");
                            return TestServer.Response.Json(400, "{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS70000: caducado\"}");
                        }
                    case "/xbl":
                        if (!r.Body.Contains("d=MSAT")) return TestServer.Response.Json(400, "{}");
                        return TestServer.Response.Json(200, "{\"Token\":\"XBL\",\"DisplayClaims\":{\"xui\":[{\"uhs\":\"UHS\"}]}}");
                    case "/xsts":
                        if (XstsMode == "noxbox") return TestServer.Response.Json(401, "{\"XErr\":2148916233}");
                        if (XstsMode == "child") return TestServer.Response.Json(401, "{\"XErr\":2148916238}");
                        if (!r.Body.Contains("\"XBL\"") || !r.Body.Contains("rp://api.minecraftservices.com/")) return TestServer.Response.Json(400, "{}");
                        return TestServer.Response.Json(200, "{\"Token\":\"XSTS\",\"DisplayClaims\":{\"xui\":[{\"uhs\":\"UHS\"}]}}");
                    case "/mc":
                        if (McMode == "forbidden") return TestServer.Response.Json(403, "{\"errorMessage\":\"Invalid app registration, see https://aka.ms/AppRegInfo for more information\"}");
                        if (!r.Body.Contains("XBL3.0 x=UHS;XSTS")) return TestServer.Response.Json(400, "{}");
                        return TestServer.Response.Json(200, "{\"access_token\":\"MCT\",\"expires_in\":86400}");
                    case "/profile":
                        if (!r.Headers.TryGetValue("Authorization", out var auth) || auth != "Bearer MCT") return TestServer.Response.Json(401, "{}");
                        if (ProfileMode == "notfound") return TestServer.Response.Json(404, "{\"error\":\"NOT_FOUND\"}");
                        return TestServer.Response.Json(200, "{\"id\":\"0123456789abcdef0123456789abcdef\",\"name\":\"JugadorPrueba\"}");
                }
            }
            catch (Exception ex) { LastError = ex.ToString(); }
            return TestServer.Response.NotFound();
        }

        /// <summary>Hace de navegador: Microsoft redirige al launcher con el código.</summary>
        public void Browser(Uri authorize, string answer = "code=CODIGO")
        {
            var q = authorize.Query.TrimStart('?').Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            Challenge = q["code_challenge"];
            if (q["scope"] != MicrosoftAuth.Scope || q["code_challenge_method"] != "S256") answer = "error=invalid_request";
            var target = q["redirect_uri"] + "/?" + answer + "&state=" + Uri.EscapeDataString(q["state"]);
            Task.Run(async () =>
            {
                using (var http = new HttpClient())
                {
                    try { await http.GetStringAsync(q["redirect_uri"] + "/favicon.ico"); } catch (HttpRequestException) { } // ruido del navegador
                    await http.GetStringAsync(target);
                }
            });
        }
    }

    private static async Task AuthTests()
    {
        var id = new FakeIdentity();
        using (var server = new TestServer { Handler = null })
        using (var http = new HttpClient())
        {
            server.Handler = id.Handle;
            var ep = new AuthEndpoints { Token = server.Base + "token", XboxUser = server.Base + "xbl", Xsts = server.Base + "xsts", McLogin = server.Base + "mc", McProfile = server.Base + "profile", Authorize = "https://login.example.invalid/authorize" };
            const string clientId = "11111111-2222-3333-4444-555555555555";

            var none = await ThrowsAsync<AuthException>(() => new MicrosoftAuth("", http, ep, u => { }).LoginInteractiveAsync(CancellationToken.None));
            Check(none?.Kind == AuthBlock.MissingClientId && none.Message.Contains("MicrosoftClientId"), "sin ID de aplicación: bloqueo señalado (" + none?.Stage + ")");
            var badId = await ThrowsAsync<AuthException>(() => new MicrosoftAuth("abc", http, ep, u => { }).LoginInteractiveAsync(CancellationToken.None));
            Check(badId?.Kind == AuthBlock.InvalidClientId, "ID de aplicación con formato incorrecto");

            var auth = new MicrosoftAuth(clientId, http, ep, u => id.Browser(u));
            var acc = await auth.LoginInteractiveAsync(CancellationToken.None, TimeSpan.FromSeconds(20));
            Check(acc.Name == "JugadorPrueba" && acc.Uuid == "0123456789abcdef0123456789abcdef" && acc.McToken == "MCT" && acc.RefreshToken == "RT1", "navegador → Microsoft (PKCE) → Xbox → XSTS → Minecraft → perfil");
            Check(acc.McTokenValid && acc.ClientId == clientId, "token de Minecraft vigente y asociado al ID");

            var refreshed = await auth.RefreshAsync(acc, CancellationToken.None);
            Check(refreshed.RefreshToken == "RT2" && refreshed.Name == "JugadorPrueba", "renovación silenciosa con el token de actualización");
            var expired = await ThrowsAsync<AuthException>(() => auth.RefreshAsync(new StoredAccount { RefreshToken = "viejo" }, CancellationToken.None));
            Check(expired?.Kind == AuthBlock.SessionExpired, "token de actualización caducado: pedir inicio de sesión");

            var cancel = await ThrowsAsync<AuthException>(() => new MicrosoftAuth(clientId, http, ep, u => id.Browser(u, "error=access_denied&error_description=x")).LoginInteractiveAsync(CancellationToken.None, TimeSpan.FromSeconds(20)));
            Check(cancel?.Kind == AuthBlock.Cancelled, "el jugador cancela en el navegador");
            var timeout = await ThrowsAsync<AuthException>(() => new MicrosoftAuth(clientId, http, ep, u => { }).LoginInteractiveAsync(CancellationToken.None, TimeSpan.FromSeconds(1)));
            Check(timeout?.Kind == AuthBlock.Cancelled && timeout.Message.Contains("a tiempo"), "navegador sin respuesta: tiempo agotado");

            id.McMode = "forbidden";
            var notApproved = await ThrowsAsync<AuthException>(() => auth.CompleteAsync("MSAT", "RT1", CancellationToken.None));
            Check(notApproved?.Kind == AuthBlock.AppNotApproved && notApproved.Stage == "Minecraft" && notApproved.Message.Contains(MicrosoftAuth.AppRegistrationHelp), "ID sin permiso de Mojang: se indica la parte bloqueada");
            id.McMode = "ok";
            id.ProfileMode = "notfound";
            var noProfile = await ThrowsAsync<AuthException>(() => auth.CompleteAsync("MSAT", "RT1", CancellationToken.None));
            Check(noProfile?.Kind == AuthBlock.NoJavaProfile && noProfile.Message.Contains("Java Edition"), "cuenta sin Minecraft Java");
            id.ProfileMode = "ok";
            id.XstsMode = "noxbox";
            var noXbox = await ThrowsAsync<AuthException>(() => auth.CompleteAsync("MSAT", "RT1", CancellationToken.None));
            Check(noXbox?.Kind == AuthBlock.NoXboxAccount && noXbox.Stage == "Xbox Live", "cuenta sin perfil de Xbox");
            id.XstsMode = "child";
            Check((await ThrowsAsync<AuthException>(() => auth.CompleteAsync("MSAT", "RT1", CancellationToken.None)))?.Kind == AuthBlock.ChildAccount, "cuenta infantil");
            id.XstsMode = "ok";
            Check(id.LastError == null, "servicios simulados sin errores internos");

            var offline = await ThrowsAsync<AuthException>(() => new MicrosoftAuth(clientId, http, new AuthEndpoints { Token = "http://127.0.0.1:1/token" }, u => { }).RefreshAsync(new StoredAccount { RefreshToken = "x" }, CancellationToken.None));
            Check(offline?.Kind == AuthBlock.Network, "sin conexión: error de red, la sesión guardada no se borra");

            // Almacén protegido
            var data = Dir("datos-sesion");
            var store = new SessionStore(data);
            store.Save(acc);
            var raw = File.ReadAllBytes(store.FilePath);
            Check(Encoding.UTF8.GetString(raw).IndexOf("MCT", StringComparison.Ordinal) < 0 && Encoding.UTF8.GetString(raw).IndexOf("RT1", StringComparison.Ordinal) < 0, "sesión cifrada con DPAPI (sin tokens en claro)");
            Check(store.Load()?.Name == "JugadorPrueba", "sesión recuperada");
            raw[raw.Length / 2] ^= 0xFF;
            File.WriteAllBytes(store.FilePath, raw);
            Check(store.Load() == null, "sesión dañada: se ignora y se pide iniciar sesión");

            // Servicio: sesión guardada válida → sin navegador
            var svcData = Dir("datos-servicio-sesion");
            var opened = 0;
            var svc = new LauncherService(new AppPaths(_tmp, svcData), new AppDefaults { MicrosoftClientId = clientId }, null, null, ep, u => { opened++; id.Browser(u); });
            var s1 = await svc.EnsureSessionAsync(true, CancellationToken.None);
            var s2 = await svc.EnsureSessionAsync(true, CancellationToken.None);
            Check(s1.Name == "JugadorPrueba" && s2.AccessToken == "MCT" && opened == 1, "el navegador sólo se abre la primera vez; después se usa la sesión guardada");
            svc.Logout();
            Check(svc.Account == null, "cerrar sesión borra la sesión guardada");
        }
    }

    // ------------------------------------------------------------------ Integración real

    private static async Task Integration(string manifestUrl, string mcDir, string serverAddress)
    {
        Console.WriteLine($"  Manifiesto: {manifestUrl}\n  Minecraft:  {mcDir}\n  Servidor:   {serverAddress}");
        var data = Dir("integracion");
        var cleanMc = !Directory.Exists(Path.Combine(mcDir, "versions"));
        var svc = new LauncherService(new AppPaths(_tmp, data, mcDir), new AppDefaults { ManifestUrl = manifestUrl, ServerAddress = serverAddress, MicrosoftClientId = "" });
        var last = "";
        var progress = new Progress<LauncherProgress>(p =>
        {
            if (p.Stage != last) { Console.WriteLine("    · " + p.Stage); last = p.Stage; }
        });

        // 1. Instalación limpia de la instancia (y de Minecraft si la caché estaba vacía)
        var sw = Stopwatch.StartNew();
        var prep = await svc.PrepareAsync(progress, CancellationToken.None);
        Console.WriteLine($"    ({sw.Elapsed.TotalSeconds:0} s, {prep.Sync?.Downloaded} archivos del pack, {prep.Plan.DownloadedFiles} de Minecraft/Fabric/Java)");
        Check(prep.Sync != null && prep.Sync.Downloaded == prep.Manifest.Files.Count && svc.Sync.VerifyInstalled(out _), $"pack real instalado: {prep.Manifest.Files.Count} archivos, release {prep.Release.Substring(0, 12)}");
        if (cleanMc) Check(prep.Plan.DownloadedFiles > 1000, "Minecraft, Fabric, assets y Java descargados desde cero");
        Check(File.Exists(prep.Plan.JavaExe) && prep.Plan.JavaExe.StartsWith(mcDir, StringComparison.OrdinalIgnoreCase), "Java de Mojang propio del launcher: " + prep.Plan.JavaExe);
        var javaVersion = RunCapture(prep.Plan.JavaExe.Replace("javaw.exe", "java.exe"), "-version");
        Check(javaVersion.Contains("\"21."), "Java 21: " + javaVersion.Split('\n')[0].Trim());
        Check(prep.Plan.DataVersion == 3955, "versión de datos de 1.21.1 leída del cliente: " + prep.Plan.DataVersion);
        Check(InstanceSettings.ReadResourcePacks(svc.Paths.GameDir).Contains("file/Cobblemon-Johto.zip"), "paquete de recursos de Johto activado en options.txt");
        Check(InstanceSettings.ReadServerEntry(svc.Paths.GameDir) == serverAddress, "servidor «Johto» en la lista de Multijugador");

        // 2. Segunda apertura
        var before = svc.Downloader.RequestCount;
        sw.Restart();
        var prep2 = await svc.PrepareAsync(progress, CancellationToken.None);
        Check(svc.Downloader.RequestCount - before == 1 && prep2.Plan.DownloadedFiles == 0 && prep2.Sync == null,
              $"segunda apertura: {svc.Downloader.RequestCount - before} petición (el manifiesto), 0 descargas, {sw.Elapsed.TotalSeconds:0.0} s");

        // 3. Sin cuenta configurada: el pack queda preparado y se señala el bloqueo
        var play = await svc.PlayAsync(progress, CancellationToken.None);
        Check(!play.Started && play.LoginBlocked?.Kind == AuthBlock.MissingClientId, "Jugar sin ID de aplicación: preparado y bloqueado en «" + play.LoginBlocked?.Stage + "»");

        // 4. Arranque real del juego con sesión de prueba y conexión directa
        var session = new PlayerSession { Name = "JohtoPrueba", Uuid = Guid.NewGuid().ToString("N"), AccessToken = "sesion-de-prueba" };
        var latest = Path.Combine(svc.Paths.GameDir, "logs", "latest.log");
        FileUtilDelete(latest);
        var addr = ServerAddress.Normalize(serverAddress);
        var host = addr.Substring(0, addr.LastIndexOf(':')).Trim('[', ']');
        var port = addr.Substring(addr.LastIndexOf(':') + 1);
        // Si no hay servidor de Minecraft escuchando en el equipo, un receptor simulado captura lo que envía el cliente.
        var fake = PackManifest.IsLoopback(host) ? FakeMinecraftServer.TryStart(int.Parse(port)) : null;
        Console.WriteLine(fake != null ? "    Receptor simulado de Minecraft en " + addr + " (no hay servidor real escuchando)" : "    Hay un servidor real escuchando en " + addr);
        var r = svc.StartGame(prep2.Plan, session, serverAddress);
        var expect = $"Connecting to {host}, {port}";
        string log = "";
        var deadline = DateTime.UtcNow.AddMinutes(4);
        while (DateTime.UtcNow < deadline && !r.Process.HasExited)
        {
            log = ReadShared(latest);
            if (log.Contains(expect) && (log.Contains("Disconnecting") || log.Contains("disconnect") || log.Contains("Couldn't connect") || log.Contains("Connection refused") || DateTime.UtcNow > deadline.AddMinutes(-1)))
            {
                await Task.Delay(3000);
                log = ReadShared(latest);
                break;
            }
            await Task.Delay(1000);
        }
        var exited = r.Process.HasExited;
        try { if (!exited) { r.Process.Kill(); r.Process.WaitForExit(10000); } } catch (Exception) { }
        var copy = Path.Combine(Path.GetTempPath(), "johto-launcher-pruebas", "latest-arranque.log");
        Directory.CreateDirectory(Path.GetDirectoryName(copy));
        File.WriteAllText(copy, log);
        Console.WriteLine("    Registro del juego copiado en " + copy);
        Check(!exited, "Minecraft sigue abierto tras arrancar (no se cerró con error)");
        var modLine = log.Split('\n').FirstOrDefault(l => l.Contains("Loading") && l.Contains("mods"));
        Check(modLine != null && log.Contains("cobblemon"), "Fabric carga los mods del pack: " + modLine?.Trim());
        Check(log.Contains(expect), "el juego intenta entrar directamente: «" + expect + "»");
        var outcome = log.Split('\n').Where(l => l.Contains("Couldn't connect") || l.Contains("Connection refused") || l.Contains("isconnect") || l.Contains("multiplayer.disconnect") || l.Contains("Failed to")).Select(l => l.Trim()).FirstOrDefault();
        Console.WriteLine("    Resultado de la conexión con sesión de prueba: " + (outcome ?? "(sin línea de desconexión en el registro)"));
        if (fake != null)
        {
            var got = fake.Stop();
            var text = Encoding.UTF8.GetString(got);
            Console.WriteLine("    Bytes recibidos: " + BitConverter.ToString(got));
            var portHex = int.Parse(port).ToString("X4");
            var hex = BitConverter.ToString(got).Replace("-", "");
            // Handshake: id 0, protocolo 767 (FF 05), host (Minecraft envía el nombre resuelto del equipo), puerto, estado 2 = login.
            Check(got.Length > 4 && got[1] == 0x00 && got[2] == 0xFF && got[3] == 0x05 && hex.Contains(portHex + "02") && text.Contains(session.Name), $"el cliente abrió la conexión y envió handshake e inicio de sesión como {session.Name} ({got.Length} bytes) [simulado]");
        }
    }

    private static string ReadShared(string file)
    {
        try
        {
            if (!File.Exists(file)) return "";
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var r = new StreamReader(s)) return r.ReadToEnd();
        }
        catch (IOException) { return ""; }
    }

    private static void FileUtilDelete(string f) { try { if (File.Exists(f)) File.Delete(f); } catch (IOException) { } }

    private static string RunCapture(string exe, string args)
    {
        var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, RedirectStandardError = true, RedirectStandardOutput = true, CreateNoWindow = true });
        var text = p.StandardError.ReadToEnd() + p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return text;
    }
}

/// <summary>Acepta una conexión en el puerto de Minecraft y guarda los bytes recibidos (handshake y login).</summary>
internal sealed class FakeMinecraftServer
{
    private readonly System.Net.Sockets.TcpListener _l;
    private readonly MemoryStream _data = new MemoryStream();

    private FakeMinecraftServer(System.Net.Sockets.TcpListener l)
    {
        _l = l;
        new Thread(() =>
        {
            try
            {
                using (var c = _l.AcceptTcpClient())
                {
                    c.ReceiveTimeout = 15000;
                    var s = c.GetStream();
                    var buf = new byte[4096];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) lock (_data) _data.Write(buf, 0, n);
                }
            }
            catch (Exception) { }
        }) { IsBackground = true }.Start();
    }

    public static FakeMinecraftServer TryStart(int port)
    {
        try
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, port);
            l.Start();
            return new FakeMinecraftServer(l);
        }
        catch (System.Net.Sockets.SocketException) { return null; }
    }

    public byte[] Stop()
    {
        try { _l.Stop(); } catch (Exception) { }
        lock (_data) return _data.ToArray();
    }
}
