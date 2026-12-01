using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

/// <summary>Servidor HTTP mínimo para las pruebas, con fallos a voluntad (corte de conexión, contenido erróneo).</summary>
internal sealed class TestServer : IDisposable
{
    public sealed class Request
    {
        public string Method, Path, Query, Body;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Form()
        {
            var d = new Dictionary<string, string>();
            foreach (var p in (Body ?? "").Split('&'))
            {
                var i = p.IndexOf('=');
                if (i > 0) d[Uri.UnescapeDataString(p.Substring(0, i).Replace('+', ' '))] = Uri.UnescapeDataString(p.Substring(i + 1).Replace('+', ' '));
            }
            return d;
        }
    }

    public sealed class Response
    {
        public int Status = 200;
        public byte[] Body = new byte[0];
        public string ContentType = "application/octet-stream";
        /// <summary>Corta la conexión tras enviar estos bytes del cuerpo (anunciando el tamaño completo).</summary>
        public int? CutAfter;
        public static Response Json(int status, string json) => new Response { Status = status, Body = Encoding.UTF8.GetBytes(json), ContentType = "application/json" };
        public static Response NotFound() => new Response { Status = 404 };
    }

    private readonly TcpListener _listener;
    public Func<Request, Response> Handler;
    public readonly ConcurrentDictionary<string, int> Hits = new ConcurrentDictionary<string, int>();
    private int _total;

    public TestServer()
    {
        _listener = new TcpListener(IPAddress.Loopback, 0);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        new Thread(Loop) { IsBackground = true }.Start();
    }

    public int Port { get; }
    public string Base => "http://127.0.0.1:" + Port + "/";
    public int Total => _total;
    public int HitsFor(string path) => Hits.TryGetValue(path, out var n) ? n : 0;
    public void ResetCounts() { Hits.Clear(); _total = 0; }

    private void Loop()
    {
        while (true)
        {
            TcpClient c;
            try { c = _listener.AcceptTcpClient(); }
            catch (Exception) { return; }
            ThreadPool.QueueUserWorkItem(_ => { try { using (c) Serve(c); } catch (Exception) { } });
        }
    }

    private void Serve(TcpClient client)
    {
        var s = client.GetStream();
        var head = new StringBuilder();
        while (!head.ToString().EndsWith("\r\n\r\n"))
        {
            var b = s.ReadByte();
            if (b < 0) return;
            head.Append((char)b);
        }
        var lines = head.ToString().Split(new[] { "\r\n" }, StringSplitOptions.None);
        var first = lines[0].Split(' ');
        var req = new Request { Method = first[0] };
        var target = first[1];
        var q = target.IndexOf('?');
        req.Path = q >= 0 ? target.Substring(0, q) : target;
        req.Query = q >= 0 ? target.Substring(q + 1) : "";
        foreach (var l in lines)
        {
            var i = l.IndexOf(':');
            if (i > 0) req.Headers[l.Substring(0, i).Trim()] = l.Substring(i + 1).Trim();
        }
        if (req.Headers.TryGetValue("Content-Length", out var lenText) && int.TryParse(lenText, out var len) && len > 0)
        {
            var body = new byte[len];
            var got = 0;
            while (got < len) { var n = s.Read(body, got, len - got); if (n <= 0) break; got += n; }
            req.Body = Encoding.UTF8.GetString(body, 0, got);
        }
        Hits.AddOrUpdate(req.Path, 1, (k, v) => v + 1);
        Interlocked.Increment(ref _total);
        var resp = Handler?.Invoke(req) ?? Response.NotFound();
        var h = Encoding.ASCII.GetBytes($"HTTP/1.1 {resp.Status} X\r\nContent-Type: {resp.ContentType}\r\nContent-Length: {resp.Body.Length}\r\nConnection: close\r\n\r\n");
        s.Write(h, 0, h.Length);
        if (resp.CutAfter.HasValue)
        {
            s.Write(resp.Body, 0, Math.Min(resp.CutAfter.Value, resp.Body.Length));
            s.Flush();
            client.Client.LingerState = new LingerOption(true, 0); // RST: corte brusco
            return;
        }
        s.Write(resp.Body, 0, resp.Body.Length);
    }

    public void Dispose() { try { _listener.Stop(); } catch (Exception) { } }
}
