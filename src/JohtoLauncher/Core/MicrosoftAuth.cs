using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JohtoLauncher.Core
{
    public sealed class AuthEndpoints
    {
        public string Authorize { get; set; } = "https://login.microsoftonline.com/consumers/oauth2/v2.0/authorize";
        public string Token { get; set; } = "https://login.microsoftonline.com/consumers/oauth2/v2.0/token";
        public string XboxUser { get; set; } = "https://user.auth.xboxlive.com/user/authenticate";
        public string Xsts { get; set; } = "https://xsts.auth.xboxlive.com/xsts/authorize";
        public string McLogin { get; set; } = "https://api.minecraftservices.com/authentication/login_with_xbox";
        public string McProfile { get; set; } = "https://api.minecraftservices.com/minecraft/profile";
    }

    /// <summary>Qué parte del inicio de sesión ha impedido continuar.</summary>
    public enum AuthBlock
    {
        None,
        /// <summary>No hay identificador de aplicación de Johto configurado.</summary>
        MissingClientId,
        /// <summary>Microsoft no reconoce el identificador o no admite cuentas personales.</summary>
        InvalidClientId,
        /// <summary>Mojang no ha autorizado el identificador para los servicios de Minecraft.</summary>
        AppNotApproved,
        NoXboxAccount,
        ChildAccount,
        XboxRegion,
        /// <summary>La cuenta no tiene perfil de Minecraft Java Edition.</summary>
        NoJavaProfile,
        SessionExpired,
        Cancelled,
        Network,
        Other,
    }

    public sealed class AuthException : Exception
    {
        public AuthException(AuthBlock kind, string stage, string message, Exception inner = null) : base(message, inner)
        {
            Kind = kind;
            Stage = stage;
        }

        public AuthBlock Kind { get; }
        /// <summary>Microsoft, Xbox Live, Minecraft…</summary>
        public string Stage { get; }
    }

    public sealed class StoredAccount
    {
        public string RefreshToken { get; set; }
        public string McToken { get; set; }
        public DateTime McTokenExpiresUtc { get; set; }
        public string Name { get; set; }
        public string Uuid { get; set; }
        public string ClientId { get; set; }

        public bool McTokenValid => !string.IsNullOrEmpty(McToken) && McTokenExpiresUtc > DateTime.UtcNow.AddMinutes(10);

        public PlayerSession ToSession() => new PlayerSession { Name = Name, Uuid = Uuid, AccessToken = McToken, ClientId = ClientId };
    }

    /// <summary>Sesión guardada con el almacén protegido de Windows (DPAPI, sólo este usuario de este equipo).</summary>
    public sealed class SessionStore
    {
        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("JohtoLauncher/sesion/v1");
        private readonly string _file;

        public SessionStore(string dataDir) { _file = Path.Combine(dataDir, "sesion.dat"); }

        public string FilePath => _file;

        public StoredAccount Load()
        {
            try
            {
                if (!File.Exists(_file)) return null;
                var plain = ProtectedData.Unprotect(File.ReadAllBytes(_file), Entropy, DataProtectionScope.CurrentUser);
                return Json.Serializer().Deserialize<StoredAccount>(Encoding.UTF8.GetString(plain));
            }
            catch (Exception ex) when (ex is CryptographicException || ex is IOException || ex is ArgumentException || ex is InvalidOperationException)
            {
                return null; // de otro usuario/equipo o dañada: se vuelve a iniciar sesión
            }
        }

        public void Save(StoredAccount acc)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            var data = ProtectedData.Protect(Encoding.UTF8.GetBytes(Json.Serialize(acc)), Entropy, DataProtectionScope.CurrentUser);
            var tmp = _file + ".tmp";
            File.WriteAllBytes(tmp, data);
            FileUtil.ReplaceOrMove(tmp, _file);
        }

        public void Clear() => FileUtil.TryDelete(_file);
    }

    /// <summary>
    /// Microsoft (OAuth 2.0 con PKCE en el navegador) → Xbox Live → XSTS → Minecraft. Cliente público: sin secreto.
    /// </summary>
    public sealed class MicrosoftAuth
    {
        public const string Scope = "XboxLive.signin offline_access";
        public const string AppRegistrationHelp = "https://aka.ms/mce-reviewappid";

        private readonly string _clientId;
        private readonly HttpClient _http;
        private readonly AuthEndpoints _ep;
        private readonly Action<Uri> _openBrowser;

        public MicrosoftAuth(string clientId, HttpClient http, AuthEndpoints ep = null, Action<Uri> openBrowser = null)
        {
            _clientId = (clientId ?? "").Trim();
            _http = http;
            _ep = ep ?? new AuthEndpoints();
            _openBrowser = openBrowser ?? (u => System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }));
        }

        public static bool IsValidClientId(string id) => Guid.TryParse((id ?? "").Trim(), out _);

        private void RequireClientId()
        {
            if (string.IsNullOrEmpty(_clientId))
                throw new AuthException(AuthBlock.MissingClientId, "Microsoft",
                    "Falta el identificador de aplicación (ID de cliente de Azure) registrado para Johto. El administrador debe escribirlo en MicrosoftClientId, en «Johto Launcher.exe.config».");
            if (!IsValidClientId(_clientId))
                throw new AuthException(AuthBlock.InvalidClientId, "Microsoft", "El valor de MicrosoftClientId no es un identificador de aplicación válido (formato 00000000-0000-0000-0000-000000000000).");
        }

        /// <summary>Abre el navegador, espera la respuesta en 127.0.0.1 y completa la cadena hasta Minecraft.</summary>
        public async Task<StoredAccount> LoginInteractiveAsync(CancellationToken ct, TimeSpan? timeout = null)
        {
            RequireClientId();
            var verifier = RandomUrlSafe(48);
            string challenge;
            using (var sha = SHA256.Create()) challenge = Base64Url(sha.ComputeHash(Encoding.ASCII.GetBytes(verifier)));
            var state = RandomUrlSafe(24);

            using (var loop = new LoopbackReceiver())
            {
                var redirect = "http://localhost:" + loop.Port;
                var url = _ep.Authorize + "?" + Form(new Dictionary<string, string>
                {
                    ["client_id"] = _clientId,
                    ["response_type"] = "code",
                    ["redirect_uri"] = redirect,
                    ["response_mode"] = "query",
                    ["scope"] = Scope,
                    ["state"] = state,
                    ["code_challenge"] = challenge,
                    ["code_challenge_method"] = "S256",
                    ["prompt"] = "select_account",
                });
                _openBrowser(new Uri(url));
                var query = await loop.WaitAsync(state, timeout ?? TimeSpan.FromMinutes(5), ct).ConfigureAwait(false);
                if (query.TryGetValue("error", out var err))
                {
                    query.TryGetValue("error_description", out var desc);
                    if (err == "access_denied")
                        throw new AuthException(AuthBlock.Cancelled, "Microsoft", "Has cancelado el inicio de sesión en Microsoft.");
                    throw TokenError(err, desc);
                }
                if (!query.TryGetValue("code", out var code)) throw new AuthException(AuthBlock.Other, "Microsoft", "Microsoft no ha devuelto el código de autorización.");
                var tokens = await PostFormAsync(_ep.Token, new Dictionary<string, string>
                {
                    ["client_id"] = _clientId,
                    ["grant_type"] = "authorization_code",
                    ["code"] = code,
                    ["redirect_uri"] = redirect,
                    ["code_verifier"] = verifier,
                    ["scope"] = Scope,
                }, ct).ConfigureAwait(false);
                return await CompleteAsync(tokens.Str("access_token"), tokens.Str("refresh_token"), ct).ConfigureAwait(false);
            }
        }

        /// <summary>Renueva la sesión sin abrir el navegador.</summary>
        public async Task<StoredAccount> RefreshAsync(StoredAccount acc, CancellationToken ct)
        {
            RequireClientId();
            if (string.IsNullOrEmpty(acc?.RefreshToken)) throw new AuthException(AuthBlock.SessionExpired, "Microsoft", "Hay que iniciar sesión de nuevo.");
            Dictionary<string, object> tokens;
            try
            {
                tokens = await PostFormAsync(_ep.Token, new Dictionary<string, string>
                {
                    ["client_id"] = _clientId,
                    ["grant_type"] = "refresh_token",
                    ["refresh_token"] = acc.RefreshToken,
                    ["scope"] = Scope,
                }, ct).ConfigureAwait(false);
            }
            catch (AuthException ex) when (ex.Kind == AuthBlock.Other)
            {
                throw new AuthException(AuthBlock.SessionExpired, "Microsoft", "La sesión guardada ha caducado. Vuelve a iniciar sesión.", ex);
            }
            return await CompleteAsync(tokens.Str("access_token"), tokens.Str("refresh_token") ?? acc.RefreshToken, ct).ConfigureAwait(false);
        }

        public async Task<StoredAccount> CompleteAsync(string msAccessToken, string refreshToken, CancellationToken ct)
        {
            if (string.IsNullOrEmpty(msAccessToken)) throw new AuthException(AuthBlock.Other, "Microsoft", "Microsoft no ha devuelto un token de acceso.");

            // Xbox Live
            var xbl = await PostJsonAsync(_ep.XboxUser, new
            {
                Properties = new { AuthMethod = "RPS", SiteName = "user.auth.xboxlive.com", RpsTicket = "d=" + msAccessToken },
                RelyingParty = "http://auth.xboxlive.com",
                TokenType = "JWT",
            }, null, "Xbox Live", ct).ConfigureAwait(false);
            var xblToken = xbl.Body.Str("Token") ?? throw new AuthException(AuthBlock.Other, "Xbox Live", "Xbox Live no ha devuelto un token.");

            // XSTS para los servicios de Minecraft
            var xsts = await PostJsonAsync(_ep.Xsts, new
            {
                Properties = new { SandboxId = "RETAIL", UserTokens = new[] { xblToken } },
                RelyingParty = "rp://api.minecraftservices.com/",
                TokenType = "JWT",
            }, null, "Xbox Live", ct).ConfigureAwait(false);
            if (xsts.Status == HttpStatusCode.Unauthorized) throw XstsError(xsts.Body.Long("XErr"));
            var xstsToken = xsts.Body.Str("Token") ?? throw new AuthException(AuthBlock.Other, "Xbox Live", "XSTS no ha devuelto un token.");
            var uhs = xsts.Body.Obj("DisplayClaims")?.Arr("xui").OfType<Dictionary<string, object>>().FirstOrDefault()?.Str("uhs")
                      ?? throw new AuthException(AuthBlock.Other, "Xbox Live", "XSTS no ha devuelto el identificador de usuario.");

            // Minecraft
            var mc = await PostJsonAsync(_ep.McLogin, new { identityToken = $"XBL3.0 x={uhs};{xstsToken}" }, null, "Minecraft", ct).ConfigureAwait(false);
            if (mc.Status == HttpStatusCode.Forbidden || mc.Status == HttpStatusCode.Unauthorized)
            {
                throw new AuthException(AuthBlock.AppNotApproved, "Minecraft",
                    "Microsoft y Xbox han aceptado la cuenta, pero Minecraft rechaza el identificador de aplicación de Johto: Mojang aún no lo ha autorizado para Java Edition. "
                    + "El administrador debe solicitarlo en " + AppRegistrationHelp + ". Mientras tanto puedes preparar el pack.");
            }
            if ((int)mc.Status == 429) throw new AuthException(AuthBlock.Network, "Minecraft", "Demasiados intentos de inicio de sesión. Espera unos minutos.");
            if (mc.Status != HttpStatusCode.OK) throw new AuthException(AuthBlock.Other, "Minecraft", $"Minecraft ha respondido {(int)mc.Status} al iniciar sesión.");
            var mcToken = mc.Body.Str("access_token") ?? throw new AuthException(AuthBlock.Other, "Minecraft", "Minecraft no ha devuelto un token.");
            var expires = mc.Body.Long("expires_in") ?? 3600;

            var profile = await GetProfileAsync(mcToken, ct).ConfigureAwait(false);
            return new StoredAccount
            {
                RefreshToken = refreshToken,
                McToken = mcToken,
                McTokenExpiresUtc = DateTime.UtcNow.AddSeconds(expires),
                Name = profile.Item1,
                Uuid = profile.Item2,
                ClientId = _clientId,
            };
        }

        /// <summary>Comprueba el perfil de Java Edition del jugador (nombre y UUID).</summary>
        public async Task<Tuple<string, string>> GetProfileAsync(string mcToken, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Get, _ep.McProfile))
            {
                req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", mcToken);
                var resp = await SendAsync(req, "Minecraft", ct).ConfigureAwait(false);
                if (resp.Status == HttpStatusCode.NotFound)
                    throw new AuthException(AuthBlock.NoJavaProfile, "Minecraft",
                        "Esta cuenta no tiene Minecraft: Java Edition (o aún no ha elegido nombre de jugador en minecraft.net). Johto necesita Java Edition.");
                if (resp.Status == HttpStatusCode.Unauthorized) throw new AuthException(AuthBlock.SessionExpired, "Minecraft", "La sesión de Minecraft ha caducado.");
                if (resp.Status != HttpStatusCode.OK) throw new AuthException(AuthBlock.Other, "Minecraft", $"No se pudo leer el perfil de Minecraft ({(int)resp.Status}).");
                var id = resp.Body.Str("id");
                var name = resp.Body.Str("name");
                if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(name)) throw new AuthException(AuthBlock.NoJavaProfile, "Minecraft", "El perfil de Minecraft está incompleto.");
                return Tuple.Create(name, id.Replace("-", ""));
            }
        }

        private static AuthException XstsError(long? xerr)
        {
            switch (xerr)
            {
                case 2148916233: return new AuthException(AuthBlock.NoXboxAccount, "Xbox Live", "La cuenta de Microsoft no tiene perfil de Xbox. Crea uno gratis en https://www.xbox.com/live e inténtalo de nuevo.");
                case 2148916235: return new AuthException(AuthBlock.XboxRegion, "Xbox Live", "Xbox Live no está disponible en el país de esta cuenta.");
                case 2148916236:
                case 2148916237: return new AuthException(AuthBlock.Other, "Xbox Live", "La cuenta necesita verificación de edad en https://account.xbox.com.");
                case 2148916238: return new AuthException(AuthBlock.ChildAccount, "Xbox Live", "Es una cuenta infantil: un adulto debe añadirla a una familia de Microsoft para que pueda jugar.");
                default: return new AuthException(AuthBlock.Other, "Xbox Live", "Xbox Live ha rechazado la cuenta" + (xerr.HasValue ? $" (código {xerr})." : "."));
            }
        }

        private static AuthException TokenError(string error, string description)
        {
            var d = description ?? "";
            if (error == "unauthorized_client" || error == "invalid_client" || d.Contains("AADSTS700016") || d.Contains("AADSTS70002") || d.Contains("AADSTS50011"))
                return new AuthException(AuthBlock.InvalidClientId, "Microsoft",
                    "Microsoft no acepta el identificador de aplicación de Johto (" + error + "). Comprueba en Azure que admite cuentas personales, tiene el redireccionamiento http://localhost como aplicación de escritorio y permite flujos de cliente público.");
            return new AuthException(AuthBlock.Other, "Microsoft", "Microsoft ha rechazado el inicio de sesión: " + error + (d.Length > 0 ? " — " + d.Split('\n')[0].Trim() : ""));
        }

        // ---------------- HTTP ----------------

        private sealed class Reply
        {
            public HttpStatusCode Status;
            public Dictionary<string, object> Body;
        }

        private async Task<Dictionary<string, object>> PostFormAsync(string url, Dictionary<string, string> form, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new FormUrlEncodedContent(form) })
            {
                var r = await SendAsync(req, "Microsoft", ct).ConfigureAwait(false);
                if (r.Status != HttpStatusCode.OK) throw TokenError(r.Body.Str("error") ?? ((int)r.Status).ToString(), r.Body.Str("error_description"));
                return r.Body;
            }
        }

        private async Task<Reply> PostJsonAsync(string url, object body, string bearer, string stage, CancellationToken ct)
        {
            using (var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(Json.Serialize(body), Encoding.UTF8, "application/json") })
            {
                req.Headers.Accept.ParseAdd("application/json");
                var r = await SendAsync(req, stage, ct).ConfigureAwait(false);
                if (stage == "Xbox Live" && r.Status != HttpStatusCode.OK && r.Status != HttpStatusCode.Unauthorized)
                    throw new AuthException(AuthBlock.Other, stage, $"Xbox Live ha respondido {(int)r.Status}.");
                return r;
            }
        }

        private async Task<Reply> SendAsync(HttpRequestMessage req, string stage, CancellationToken ct)
        {
            try
            {
                using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    cts.CancelAfter(TimeSpan.FromSeconds(30));
                    using (var resp = await _http.SendAsync(req, cts.Token).ConfigureAwait(false))
                    {
                        var text = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        Dictionary<string, object> body;
                        try { body = string.IsNullOrWhiteSpace(text) ? new Dictionary<string, object>() : Json.Parse(text); }
                        catch (Exception ex) when (ex is ArgumentException || ex is InvalidDataException || ex is InvalidOperationException) { body = new Dictionary<string, object>(); }
                        return new Reply { Status = resp.StatusCode, Body = body };
                    }
                }
            }
            catch (Exception ex) when (!ct.IsCancellationRequested && (ex is HttpRequestException || ex is OperationCanceledException || ex is IOException))
            {
                throw new AuthException(AuthBlock.Network, stage, $"No hay conexión con {stage}: {Downloader.Describe(ex)}", ex);
            }
        }

        private static string Form(Dictionary<string, string> d) =>
            string.Join("&", d.Select(kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));

        private static string RandomUrlSafe(int bytes)
        {
            var b = new byte[bytes];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(b);
            return Base64Url(b);
        }

        private static string Base64Url(byte[] b) => Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Recibe la redirección del navegador en el bucle local (IPv4 e IPv6, el mismo puerto).</summary>
    public sealed class LoopbackReceiver : IDisposable
    {
        private readonly TcpListener _v4;
        private readonly TcpListener _v6;

        public LoopbackReceiver()
        {
            _v4 = new TcpListener(IPAddress.Loopback, 0);
            _v4.Start();
            Port = ((IPEndPoint)_v4.LocalEndpoint).Port;
            try { _v6 = new TcpListener(IPAddress.IPv6Loopback, Port); _v6.Start(); }
            catch (SocketException) { _v6 = null; }
        }

        public int Port { get; }

        public async Task<Dictionary<string, string>> WaitAsync(string expectedState, TimeSpan timeout, CancellationToken ct)
        {
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            using (cts.Token.Register(Dispose))
            {
                cts.CancelAfter(timeout);
                var listeners = new[] { _v4, _v6 }.Where(l => l != null).ToList();
                var pending = listeners.ToDictionary(l => l, l => l.AcceptTcpClientAsync());
                while (true)
                {
                    Task<TcpClient> done;
                    try { done = await Task.WhenAny(pending.Values).ConfigureAwait(false); }
                    catch (ObjectDisposedException) { done = null; }
                    if (cts.IsCancellationRequested)
                    {
                        if (ct.IsCancellationRequested) throw new AuthException(AuthBlock.Cancelled, "Microsoft", "Inicio de sesión cancelado.");
                        throw new AuthException(AuthBlock.Cancelled, "Microsoft", "No se ha completado el inicio de sesión en el navegador a tiempo. Vuelve a intentarlo.");
                    }
                    var listener = pending.First(p => p.Value == done).Key;
                    TcpClient client;
                    try { client = await done.ConfigureAwait(false); }
                    catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException)
                    {
                        throw new AuthException(AuthBlock.Cancelled, "Microsoft", "Inicio de sesión cancelado.");
                    }
                    pending[listener] = listener.AcceptTcpClientAsync();
                    using (client)
                    {
                        var query = await HandleAsync(client, expectedState).ConfigureAwait(false);
                        if (query != null) return query;
                    }
                }
            }
        }

        private static async Task<Dictionary<string, string>> HandleAsync(TcpClient client, string expectedState)
        {
            client.ReceiveTimeout = 5000;
            var stream = client.GetStream();
            var buf = new byte[8192];
            var sb = new StringBuilder();
            while (sb.Length < 16384 && !sb.ToString().Contains("\r\n\r\n"))
            {
                var readTask = stream.ReadAsync(buf, 0, buf.Length);
                if (await Task.WhenAny(readTask, Task.Delay(5000)).ConfigureAwait(false) != readTask) return null;
                var n = await readTask.ConfigureAwait(false);
                if (n == 0) break;
                sb.Append(Encoding.ASCII.GetString(buf, 0, n));
            }
            var first = sb.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None)[0].Split(' ');
            if (first.Length < 2 || first[0] != "GET") { await RespondAsync(stream, 405, "").ConfigureAwait(false); return null; }
            var target = first[1];
            var q = target.IndexOf('?');
            var query = new Dictionary<string, string>();
            if (q >= 0)
            {
                foreach (var pair in target.Substring(q + 1).Split('&'))
                {
                    var eq = pair.IndexOf('=');
                    if (eq <= 0) continue;
                    query[Uri.UnescapeDataString(pair.Substring(0, eq).Replace('+', ' '))] = Uri.UnescapeDataString(pair.Substring(eq + 1).Replace('+', ' '));
                }
            }
            if (!query.TryGetValue("state", out var state) || state != expectedState)
            {
                await RespondAsync(stream, 404, "").ConfigureAwait(false); // favicon u otras peticiones
                return null;
            }
            var ok = !query.ContainsKey("error");
            await RespondAsync(stream, 200, ok
                ? "<h2>Johto: inicio de sesión recibido</h2><p>Ya puedes cerrar esta pestaña y volver al launcher.</p>"
                : "<h2>Johto: inicio de sesión no completado</h2><p>Vuelve al launcher para ver qué ha pasado.</p>").ConfigureAwait(false);
            return query;
        }

        private static async Task RespondAsync(NetworkStream s, int code, string html)
        {
            var body = Encoding.UTF8.GetBytes("<!DOCTYPE html><html lang=\"es\"><meta charset=\"utf-8\"><title>Johto</title><body style=\"font-family:Segoe UI,sans-serif;margin:3em\">" + html + "</body></html>");
            var head = Encoding.ASCII.GetBytes($"HTTP/1.1 {code} {(code == 200 ? "OK" : "Error")}\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\nCache-Control: no-store\r\n\r\n");
            await s.WriteAsync(head, 0, head.Length).ConfigureAwait(false);
            await s.WriteAsync(body, 0, body.Length).ConfigureAwait(false);
        }

        public void Dispose()
        {
            try { _v4.Stop(); } catch (SocketException) { }
            try { _v6?.Stop(); } catch (SocketException) { }
        }
    }
}
