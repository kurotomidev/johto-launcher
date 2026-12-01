using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace JohtoLauncher.Core
{
    public enum HashKind { None, Sha1, Sha256 }

    public sealed class DownloadItem
    {
        public Uri Url { get; set; }
        public string Target { get; set; }
        public long? Size { get; set; }
        public HashKind HashKind { get; set; }
        public string Hash { get; set; }
        public string Label { get; set; }
    }

    public sealed class DownloadException : Exception
    {
        public DownloadException(string message, Exception inner = null) : base(message, inner) { }
    }

    /// <summary>
    /// Descargas verificadas. Cada archivo se escribe en «.part», se comprueban tamaño y huella y sólo entonces
    /// se coloca en su sitio: una interrupción nunca deja un archivo a medias con su nombre definitivo.
    /// </summary>
    public sealed class Downloader : IDisposable
    {
        public const int Attempts = 3;
        private readonly HttpClient _http;
        private long _requests;

        public Downloader(HttpMessageHandler handler = null)
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            ServicePointManager.DefaultConnectionLimit = Math.Max(ServicePointManager.DefaultConnectionLimit, 16);
            _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = true }) { Timeout = Timeout.InfiniteTimeSpan };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd("JohtoLauncher/1.0");
        }

        /// <summary>Peticiones HTTP hechas (para las pruebas de «segunda apertura sin descargas»).</summary>
        public long RequestCount => Interlocked.Read(ref _requests);

        /// <summary>Tiempo máximo sin recibir datos antes de dar la descarga por cortada.</summary>
        public TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(30);

        public HttpClient Client => _http;

        public async Task<string> GetStringAsync(Uri url, CancellationToken ct)
        {
            Exception last = null;
            for (var attempt = 1; attempt <= Attempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    Interlocked.Increment(ref _requests);
                    using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                    {
                        cts.CancelAfter(TimeSpan.FromSeconds(30));
                        using (var resp = await _http.GetAsync(url, HttpCompletionOption.ResponseContentRead, cts.Token).ConfigureAwait(false))
                        {
                            if (resp.StatusCode == HttpStatusCode.NotFound) throw new DownloadException($"No existe {url} (404).");
                            if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"{(int)resp.StatusCode} {resp.ReasonPhrase}");
                            return await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        }
                    }
                }
                catch (DownloadException) { throw; }
                catch (Exception ex) when (!ct.IsCancellationRequested && (ex is HttpRequestException || ex is IOException || ex is OperationCanceledException || ex is WebException))
                {
                    last = ex;
                    if (attempt < Attempts) await Task.Delay(500 * attempt, ct).ConfigureAwait(false);
                }
            }
            throw new DownloadException($"No se ha podido leer {url}: {Describe(last)}", last);
        }

        public async Task DownloadAsync(DownloadItem item, Action<long> progress, CancellationToken ct)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(item.Target));
            var part = item.Target + ".part";
            Exception last = null;
            for (var attempt = 1; attempt <= Attempts; attempt++)
            {
                ct.ThrowIfCancellationRequested();
                long received = 0;
                try
                {
                    received = await FetchAsync(item, part, d => { received += d; progress?.Invoke(d); }, ct).ConfigureAwait(false);
                    Verify(item, part);
                    FileUtil.ReplaceOrMove(part, item.Target);
                    return;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested && (ex is HttpRequestException || ex is IOException || ex is OperationCanceledException || ex is WebException || ex is InvalidDataException))
                {
                    last = ex;
                    FileUtil.TryDelete(part);
                    progress?.Invoke(-received); // lo recibido no cuenta: se vuelve a pedir
                    if (attempt < Attempts) await Task.Delay(700 * attempt, ct).ConfigureAwait(false);
                }
                catch
                {
                    FileUtil.TryDelete(part);
                    progress?.Invoke(-received);
                    throw;
                }
            }
            throw new DownloadException($"No se ha podido descargar {item.Label ?? Path.GetFileName(item.Target)} tras {Attempts} intentos: {Describe(last)}", last);
        }

        private async Task<long> FetchAsync(DownloadItem item, string part, Action<long> progress, CancellationToken ct)
        {
            Interlocked.Increment(ref _requests);
            using (var cts = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                cts.CancelAfter(StallTimeout);
                using (var resp = await _http.GetAsync(item.Url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false))
                {
                    if (!resp.IsSuccessStatusCode) throw new HttpRequestException($"{(int)resp.StatusCode} {resp.ReasonPhrase} en {item.Url}");
                    var declared = resp.Content.Headers.ContentLength;
                    if (declared.HasValue && item.Size.HasValue && declared.Value != item.Size.Value)
                        throw new InvalidDataException($"el servidor anuncia {declared} bytes y se esperaban {item.Size}");
                    long total = 0;
                    using (var input = await resp.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var output = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                    {
                        var buffer = new byte[81920];
                        while (true)
                        {
                            cts.CancelAfter(StallTimeout);
                            var n = await input.ReadAsync(buffer, 0, buffer.Length, cts.Token).ConfigureAwait(false);
                            if (n == 0) break;
                            await output.WriteAsync(buffer, 0, n, cts.Token).ConfigureAwait(false);
                            total += n;
                            progress(n);
                            if (item.Size.HasValue && total > item.Size.Value) throw new InvalidDataException("el archivo recibido es más grande de lo esperado");
                        }
                    }
                    if (declared.HasValue && total != declared.Value) throw new IOException($"la conexión se cortó ({total} de {declared} bytes)");
                    return total;
                }
            }
        }

        public static void Verify(DownloadItem item, string file)
        {
            var len = new FileInfo(file).Length;
            if (item.Size.HasValue && len != item.Size.Value)
                throw new InvalidDataException($"tamaño incorrecto ({len} bytes, se esperaban {item.Size})");
            if (item.HashKind != HashKind.None && !string.Equals(HashFile(file, item.HashKind), item.Hash, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("la huella " + (item.HashKind == HashKind.Sha1 ? "SHA-1" : "SHA-256") + " no coincide");
        }

        public static string HashFile(string file, HashKind kind)
        {
            using (HashAlgorithm h = kind == HashKind.Sha1 ? (HashAlgorithm)SHA1.Create() : SHA256.Create())
            using (var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "").ToLowerInvariant();
        }

        /// <summary>Descarga en paralelo. Si alguno falla, espera a los demás y lanza el primer error.</summary>
        public async Task DownloadAllAsync(IReadOnlyList<DownloadItem> items, int parallel, Action<long> progress, CancellationToken ct)
        {
            if (items.Count == 0) return;
            using (var gate = new SemaphoreSlim(parallel))
            using (var failFast = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                Exception first = null;
                var tasks = items.Select(async item =>
                {
                    await gate.WaitAsync(failFast.Token).ConfigureAwait(false);
                    try { await DownloadAsync(item, progress, failFast.Token).ConfigureAwait(false); }
                    catch (Exception ex) when (!(ex is OperationCanceledException && failFast.IsCancellationRequested))
                    {
                        Interlocked.CompareExchange(ref first, ex, null);
                        failFast.Cancel();
                    }
                    finally { gate.Release(); }
                }).ToList();
                try { await Task.WhenAll(tasks).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                ct.ThrowIfCancellationRequested();
                if (first != null) throw first is DownloadException ? first : new DownloadException(first.Message, first);
            }
        }

        public static string Describe(Exception ex)
        {
            if (ex == null) return "error desconocido";
            if (ex is OperationCanceledException) return "tiempo de espera agotado";
            var inner = ex;
            while (inner.InnerException != null && (inner is HttpRequestException || inner is AggregateException)) inner = inner.InnerException;
            return inner.Message;
        }

        public void Dispose() => _http.Dispose();
    }
}
