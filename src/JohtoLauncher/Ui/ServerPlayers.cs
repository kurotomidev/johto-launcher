using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace JohtoLauncher.Ui
{
    /// <summary>Lo que la ventana muestra del servidor además del estado básico: quién juega y su lema (MOTD).</summary>
    internal sealed class ServerPlayersInfo
    {
        public List<string> Names { get; } = new List<string>();
        public string Motd { get; set; }
        public int Online { get; set; }
        public int Max { get; set; }
    }

    /// <summary>
    /// Consulta de estado de Minecraft Java (Server List Ping) para leer la muestra de jugadores conectados
    /// («players.sample») y el lema. Sólo lectura y sin efectos: Core ya hace la comprobación principal.
    /// El servidor envía como mucho 12 nombres; si hay más, se indica cuántos faltan.
    /// </summary>
    internal static class ServerPlayers
    {
        public static async Task<ServerPlayersInfo> QueryAsync(string host, int port, int timeoutMs = 3000)
        {
            using (var client = new TcpClient())
            {
                var work = QueryCore(client, host, port);
                var done = await Task.WhenAny(work, Task.Delay(timeoutMs)).ConfigureAwait(false);
                if (done != work)
                {
                    _ = work.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                    return null;
                }
                try { return await work.ConfigureAwait(false); }
                catch (Exception) { return null; }
            }
        }

        private static async Task<ServerPlayersInfo> QueryCore(TcpClient client, string host, int port)
        {
            await client.ConnectAsync(host, port).ConfigureAwait(false);
            var stream = client.GetStream();
            var hs = new MemoryStream();
            VarInt(hs, 0x00);
            VarInt(hs, 767);
            var hb = Encoding.UTF8.GetBytes(host);
            VarInt(hs, hb.Length);
            hs.Write(hb, 0, hb.Length);
            hs.WriteByte((byte)(port >> 8));
            hs.WriteByte((byte)(port & 0xFF));
            VarInt(hs, 1);
            await Packet(stream, hs.ToArray()).ConfigureAwait(false);
            await Packet(stream, new byte[] { 0x00 }).ConfigureAwait(false);

            var length = await ReadVarInt(stream).ConfigureAwait(false);
            if (length <= 0 || length > 1 << 21) return null;
            var payload = new byte[length];
            for (int read = 0; read < length;)
            {
                var n = await stream.ReadAsync(payload, read, length - read).ConfigureAwait(false);
                if (n == 0) return null;
                read += n;
            }
            var ms = new MemoryStream(payload);
            if (ReadVarInt(ms) != 0x00) return null;
            var jsonLen = ReadVarInt(ms);
            var json = Encoding.UTF8.GetString(payload, (int)ms.Position, Math.Min(jsonLen, payload.Length - (int)ms.Position));
            return Parse(json);
        }

        internal static ServerPlayersInfo Parse(string json)
        {
            var root = new JavaScriptSerializer { MaxJsonLength = 1 << 22 }.DeserializeObject(json) as Dictionary<string, object>;
            if (root == null) return null;
            var info = new ServerPlayersInfo();
            if (root.TryGetValue("players", out var p) && p is Dictionary<string, object> players)
            {
                if (players.TryGetValue("online", out var on)) info.Online = Convert.ToInt32(on);
                if (players.TryGetValue("max", out var mx)) info.Max = Convert.ToInt32(mx);
                if (players.TryGetValue("sample", out var sample) && sample is IEnumerable list)
                    foreach (var item in list)
                        if (item is Dictionary<string, object> pl && pl.TryGetValue("name", out var name))
                        {
                            var n = Convert.ToString(name);
                            if (!string.IsNullOrWhiteSpace(n) && n.IndexOf('§') < 0) info.Names.Add(n);
                        }
            }
            if (root.TryGetValue("description", out var d)) info.Motd = Clean(Flatten(d));
            return info;
        }

        private static string Flatten(object node)
        {
            if (node is string s) return s;
            var sb = new StringBuilder();
            if (node is Dictionary<string, object> obj)
            {
                if (obj.TryGetValue("text", out var t)) sb.Append(Convert.ToString(t));
                if (obj.TryGetValue("extra", out var extra) && extra is IEnumerable list)
                    foreach (var x in list) sb.Append(Flatten(x));
            }
            else if (node is IEnumerable arr)
                foreach (var x in arr) sb.Append(Flatten(x));
            return sb.ToString();
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            var sb = new StringBuilder();
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '§') { i++; continue; }
                sb.Append(s[i] == '\n' ? ' ' : s[i]);
            }
            var r = sb.ToString().Trim();
            while (r.Contains("  ")) r = r.Replace("  ", " ");
            return r.Length == 0 ? null : r;
        }

        private static void VarInt(Stream s, int value)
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

        private static async Task Packet(Stream s, byte[] body)
        {
            var ms = new MemoryStream();
            VarInt(ms, body.Length);
            ms.Write(body, 0, body.Length);
            var bytes = ms.ToArray();
            await s.WriteAsync(bytes, 0, bytes.Length).ConfigureAwait(false);
        }

        private static async Task<int> ReadVarInt(Stream s)
        {
            int result = 0, shift = 0;
            var one = new byte[1];
            while (true)
            {
                if (await s.ReadAsync(one, 0, 1).ConfigureAwait(false) == 0) throw new EndOfStreamException();
                result |= (one[0] & 0x7F) << shift;
                if ((one[0] & 0x80) == 0) return result;
                shift += 7;
                if (shift > 35) throw new InvalidDataException();
            }
        }

        private static int ReadVarInt(MemoryStream s)
        {
            int result = 0, shift = 0;
            while (true)
            {
                var b = s.ReadByte();
                if (b < 0) throw new EndOfStreamException();
                result |= (b & 0x7F) << shift;
                if ((b & 0x80) == 0) return result;
                shift += 7;
                if (shift > 35) throw new InvalidDataException();
            }
        }
    }
}
