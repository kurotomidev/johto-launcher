using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace JohtoLauncher.Core
{
    /// <summary>Etiqueta NBT. Value: sbyte/short/int/long/float/double/byte[]/string/NbtList/NbtCompound/int[]/long[].</summary>
    public sealed class NbtTag
    {
        public NbtTag(byte type, object value) { Type = type; Value = value; }
        public byte Type { get; }
        public object Value { get; set; }
        public static NbtTag String(string s) => new NbtTag(8, s);
        public static NbtTag Byte(sbyte b) => new NbtTag(1, b);
        public static NbtTag Compound(NbtCompound c) => new NbtTag(10, c);
    }

    public sealed class NbtList
    {
        public byte ElementType { get; set; }
        public List<NbtTag> Items { get; } = new List<NbtTag>();
    }

    /// <summary>Compuesto NBT que conserva el orden y las etiquetas que no entiende.</summary>
    public sealed class NbtCompound
    {
        public List<KeyValuePair<string, NbtTag>> Entries { get; } = new List<KeyValuePair<string, NbtTag>>();

        public NbtTag this[string key]
        {
            get => Entries.FirstOrDefault(e => e.Key == key).Value;
            set
            {
                var i = Entries.FindIndex(e => e.Key == key);
                if (i >= 0) Entries[i] = new KeyValuePair<string, NbtTag>(key, value);
                else Entries.Add(new KeyValuePair<string, NbtTag>(key, value));
            }
        }

        public string GetString(string key) => this[key]?.Value as string;
    }

    public static class Nbt
    {
        public static NbtCompound Read(byte[] data)
        {
            if (data.Length >= 2 && data[0] == 0x1f && data[1] == 0x8b)
            {
                using (var gz = new GZipStream(new MemoryStream(data), CompressionMode.Decompress))
                using (var ms = new MemoryStream()) { gz.CopyTo(ms); data = ms.ToArray(); }
            }
            using (var r = new BinaryReader(new MemoryStream(data)))
            {
                if (r.ReadByte() != 10) throw new InvalidDataException("NBT sin compuesto raíz.");
                ReadString(r);
                return (NbtCompound)ReadPayload(r, 10, 0);
            }
        }

        public static byte[] Write(NbtCompound root)
        {
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write((byte)10);
                WriteString(w, "");
                WritePayload(w, new NbtTag(10, root));
                w.Flush();
                return ms.ToArray();
            }
        }

        private static object ReadPayload(BinaryReader r, byte type, int depth)
        {
            if (depth > 512) throw new InvalidDataException("NBT demasiado anidado.");
            switch (type)
            {
                case 1: return r.ReadSByte();
                case 2: return (short)BE(r, 2);
                case 3: return (int)BE(r, 4);
                case 4: return BE(r, 8);
                case 5: return BitConverter.ToSingle(BitConverter.GetBytes((int)BE(r, 4)), 0);
                case 6: return BitConverter.Int64BitsToDouble(BE(r, 8));
                case 7: return r.ReadBytes(Count(r));
                case 8: return ReadString(r);
                case 9:
                    {
                        var list = new NbtList { ElementType = r.ReadByte() };
                        var n = Count(r);
                        for (var i = 0; i < n; i++) list.Items.Add(new NbtTag(list.ElementType, ReadPayload(r, list.ElementType, depth + 1)));
                        return list;
                    }
                case 10:
                    {
                        var c = new NbtCompound();
                        while (true)
                        {
                            var t = r.ReadByte();
                            if (t == 0) return c;
                            var name = ReadString(r);
                            c.Entries.Add(new KeyValuePair<string, NbtTag>(name, new NbtTag(t, ReadPayload(r, t, depth + 1))));
                        }
                    }
                case 11: { var n = Count(r); var a = new int[n]; for (var i = 0; i < n; i++) a[i] = (int)BE(r, 4); return a; }
                case 12: { var n = Count(r); var a = new long[n]; for (var i = 0; i < n; i++) a[i] = BE(r, 8); return a; }
                default: throw new InvalidDataException("Tipo NBT desconocido: " + type);
            }
        }

        private static void WritePayload(BinaryWriter w, NbtTag tag)
        {
            switch (tag.Type)
            {
                case 1: w.Write((sbyte)tag.Value); break;
                case 2: WBE(w, (short)tag.Value, 2); break;
                case 3: WBE(w, (int)tag.Value, 4); break;
                case 4: WBE(w, (long)tag.Value, 8); break;
                case 5: WBE(w, BitConverter.ToInt32(BitConverter.GetBytes((float)tag.Value), 0), 4); break;
                case 6: WBE(w, BitConverter.DoubleToInt64Bits((double)tag.Value), 8); break;
                case 7: { var a = (byte[])tag.Value; WBE(w, a.Length, 4); w.Write(a); break; }
                case 8: WriteString(w, (string)tag.Value); break;
                case 9:
                    {
                        var l = (NbtList)tag.Value;
                        w.Write(l.Items.Count == 0 && l.ElementType == 0 ? (byte)0 : l.ElementType);
                        WBE(w, l.Items.Count, 4);
                        foreach (var i in l.Items) WritePayload(w, i);
                        break;
                    }
                case 10:
                    foreach (var e in ((NbtCompound)tag.Value).Entries)
                    {
                        w.Write(e.Value.Type);
                        WriteString(w, e.Key);
                        WritePayload(w, e.Value);
                    }
                    w.Write((byte)0);
                    break;
                case 11: { var a = (int[])tag.Value; WBE(w, a.Length, 4); foreach (var x in a) WBE(w, x, 4); break; }
                case 12: { var a = (long[])tag.Value; WBE(w, a.Length, 4); foreach (var x in a) WBE(w, x, 8); break; }
                default: throw new InvalidDataException("Tipo NBT desconocido: " + tag.Type);
            }
        }

        private static int Count(BinaryReader r)
        {
            var n = (int)BE(r, 4);
            if (n < 0 || n > 16 * 1024 * 1024) throw new InvalidDataException("Longitud NBT no válida.");
            return n;
        }

        private static long BE(BinaryReader r, int bytes)
        {
            var b = r.ReadBytes(bytes);
            if (b.Length != bytes) throw new EndOfStreamException();
            long v = 0;
            foreach (var x in b) v = (v << 8) | x;
            if (bytes < 8 && (b[0] & 0x80) != 0) v -= 1L << (bytes * 8);
            return v;
        }

        private static void WBE(BinaryWriter w, long v, int bytes)
        {
            for (var i = bytes - 1; i >= 0; i--) w.Write((byte)(v >> (i * 8)));
        }

        // UTF-8 modificado de Java
        private static string ReadString(BinaryReader r)
        {
            var len = (int)(BE(r, 2) & 0xFFFF);
            var b = r.ReadBytes(len);
            var sb = new StringBuilder(len);
            for (var i = 0; i < b.Length;)
            {
                int c = b[i];
                if (c < 0x80) { sb.Append((char)c); i++; }
                else if ((c & 0xE0) == 0xC0 && i + 1 < b.Length) { sb.Append((char)(((c & 0x1F) << 6) | (b[i + 1] & 0x3F))); i += 2; }
                else if (i + 2 < b.Length) { sb.Append((char)(((c & 0x0F) << 12) | ((b[i + 1] & 0x3F) << 6) | (b[i + 2] & 0x3F))); i += 3; }
                else break;
            }
            return sb.ToString();
        }

        private static void WriteString(BinaryWriter w, string s)
        {
            var bytes = new List<byte>();
            foreach (var ch in s)
            {
                if (ch >= 1 && ch < 0x80) bytes.Add((byte)ch);
                else if (ch < 0x800) { bytes.Add((byte)(0xC0 | (ch >> 6))); bytes.Add((byte)(0x80 | (ch & 0x3F))); }
                else { bytes.Add((byte)(0xE0 | (ch >> 12))); bytes.Add((byte)(0x80 | ((ch >> 6) & 0x3F))); bytes.Add((byte)(0x80 | (ch & 0x3F))); }
            }
            if (bytes.Count > 65535) throw new InvalidDataException("Texto NBT demasiado largo.");
            WBE(w, bytes.Count, 2);
            w.Write(bytes.ToArray());
        }
    }
}
