using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace JohtoLauncher.Core
{
    public sealed class ServerStatus
    {
        /// <summary>true sólo si el servidor ha respondido con un estado válido de Minecraft.</summary>
        public bool Responded { get; set; }
        public string Version { get; set; }
        public int Online { get; set; }
        public int Max { get; set; }
        public long LatencyMs { get; set; }
        public string Error { get; set; }

        public string Message => Responded
            ? $"Servidor respondiendo · {Version} · {Online}/{Max} jugadores · {LatencyMs} ms"
            : $"Consulta fallida: {Error} No confirma que el servidor esté apagado; si acabas de iniciarlo, espera a «Done» y vuelve a comprobar.";
    }

    /// <summary>Consulta breve de estado (Server List Ping de Minecraft Java).</summary>
    public static class ServerStatusProbe
    {
        public const int ProtocolVersion = 767; // 1.21.1

        public static async Task<ServerStatus> QueryAsync(ServerAddress address, int timeoutMs = 3000)
        {
            var sw = Stopwatch.StartNew();
            using (var client = new TcpClient())
            {
                try
                {
                    var work = QueryCore(client, address, sw);
                    var done = await Task.WhenAny(work, Task.Delay(timeoutMs)).ConfigureAwait(false);
                    if (done != work)
                    {
                        Observe(work);
                        return new ServerStatus { Error = $"sin respuesta en {timeoutMs / 1000.0:0.#} s." };
                    }
                    return await work.ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    return new ServerStatus { Error = Describe(ex) };
                }
            }
        }

        private static void Observe(Task t) => t.ContinueWith(x => { _ = x.Exception; }, TaskContinuationOptions.OnlyOnFaulted);

        private static async Task<ServerStatus> QueryCore(TcpClient client, ServerAddress address, Stopwatch sw)
        {
            try
            {
                await client.ConnectAsync(address.Host, address.Port).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                return new ServerStatus { Error = Describe(ex) };
            }
            var stream = client.GetStream();

            var handshake = new MemoryStream();
            WriteVarInt(handshake, 0x00);
            WriteVarInt(handshake, ProtocolVersion);
            WriteString(handshake, address.Host);
            handshake.WriteByte((byte)(address.Port >> 8));
            handshake.WriteByte((byte)(address.Port & 0xFF));
            WriteVarInt(handshake, 1);
            await WritePacket(stream, handshake.ToArray()).ConfigureAwait(false);
            await WritePacket(stream, new byte[] { 0x00 }).ConfigureAwait(false);

            var length = await ReadVarInt(stream).ConfigureAwait(false);
            if (length <= 0 || length > 1 << 21) return new ServerStatus { Error = "respuesta con tamaño no válido." };
            var payload = await ReadExactly(stream, length).ConfigureAwait(false);
            var ms = new MemoryStream(payload);
            var id = ReadVarIntSync(ms);
            if (id != 0x00) return new ServerStatus { Error = "la respuesta no es de un servidor de Minecraft." };
            var jsonLen = ReadVarIntSync(ms);
            var json = Encoding.UTF8.GetString(payload, (int)ms.Position, Math.Min(jsonLen, payload.Length - (int)ms.Position));
            sw.Stop();

            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return new ServerStatus { Error = "estado del servidor ilegible." };
            var status = new ServerStatus { Responded = true, LatencyMs = sw.ElapsedMilliseconds, Version = "versión desconocida" };
            if (root.TryGetValue("version", out var v) && v is Dictionary<string, object> ver && ver.TryGetValue("name", out var vn))
                status.Version = Convert.ToString(vn);
            if (root.TryGetValue("players", out var p) && p is Dictionary<string, object> players)
            {
                if (players.TryGetValue("online", out var on)) status.Online = Convert.ToInt32(on);
                if (players.TryGetValue("max", out var mx)) status.Max = Convert.ToInt32(mx);
            }
            return status;
        }

        private static string Describe(Exception ex)
        {
            var se = ex as SocketException ?? ex.InnerException as SocketException;
            if (se != null)
            {
                switch (se.SocketErrorCode)
                {
                    case SocketError.ConnectionRefused: return "conexión rechazada (no hay servidor escuchando en ese puerto).";
                    case SocketError.HostNotFound:
                    case SocketError.NoData: return "no se encuentra ese nombre de equipo.";
                    case SocketError.TimedOut: return "tiempo de espera agotado.";
                    case SocketError.NetworkUnreachable:
                    case SocketError.HostUnreachable: return "la red o el equipo no son accesibles.";
                }
                return se.Message.TrimEnd('.') + ".";
            }
            if (ex is EndOfStreamException || ex is IOException) return "la conexión se cerró sin respuesta válida.";
            return ex.Message;
        }

        private static async Task WritePacket(Stream s, byte[] body)
        {
            var ms = new MemoryStream();
            WriteVarInt(ms, body.Length);
            ms.Write(body, 0, body.Length);
            var bytes = ms.ToArray();
            await s.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }

        private static void WriteVarInt(Stream s, int value)
        {
            var v = (uint)value;
            do
            {
                var b = (byte)(v & 0x7F);
                v >>= 7;
                if (v != 0) b |= 0x80;
                s.WriteByte(b);
            } while (v != 0);
        }

        private static void WriteString(Stream s, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value);
            WriteVarInt(s, bytes.Length);
            s.Write(bytes, 0, bytes.Length);
        }

        private static async Task<int> ReadVarInt(Stream s)
        {
            int result = 0, shift = 0;
            var one = new byte[1];
            while (true)
            {
                var n = await s.ReadAsync(one, 0, 1).ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException();
                result |= (one[0] & 0x7F) << shift;
                if ((one[0] & 0x80) == 0) return result;
                shift += 7;
                if (shift > 35) throw new InvalidDataException("VarInt demasiado largo.");
            }
        }

        private static int ReadVarIntSync(Stream s)
        {
            int result = 0, shift = 0;
            while (true)
            {
                var b = s.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                result |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) return result;
                shift += 7;
                if (shift > 35) throw new InvalidDataException("VarInt demasiado largo.");
            }
        }

        private static async Task<byte[]> ReadExactly(Stream s, int count)
        {
            var buf = new byte[count];
            var read = 0;
            while (read < count)
            {
                var n = await s.ReadAsync(buf, read, count - read).ConfigureAwait(false);
                if (n == 0) throw new EndOfStreamException();
                read += n;
            }
            return buf;
        }
    }
}
