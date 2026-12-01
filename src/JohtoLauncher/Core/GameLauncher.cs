using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace JohtoLauncher.Core
{
    /// <summary>Sesión de Minecraft con la que se arranca el juego.</summary>
    public sealed class PlayerSession
    {
        public string Name { get; set; }
        /// <summary>UUID del perfil, sin guiones.</summary>
        public string Uuid { get; set; }
        public string AccessToken { get; set; }
        public string Xuid { get; set; }
        public string ClientId { get; set; }
    }

    public sealed class LaunchCommand
    {
        public string JavaExe { get; set; }
        public List<string> Args { get; } = new List<string>();
        public string ArgFile { get; set; }
        public string WorkingDir { get; set; }

        /// <summary>Línea de órdenes para mostrar o registrar, con el token oculto.</summary>
        public string Redacted(string token) =>
            string.Join(" ", Args.Select(a => token != null && a == token ? "<token>" : GameLauncher.Quote(a)));
    }

    public static class GameLauncher
    {
        public const string LauncherName = "JohtoLauncher";

        public static LaunchCommand Build(LaunchPlan plan, PlayerSession session, string gameDir, string joinAddress, int memoryMb, string launcherVersion)
        {
            var features = new Dictionary<string, bool>
            {
                ["is_quick_play_multiplayer"] = !string.IsNullOrEmpty(joinAddress),
            };
            var cp = string.Join(";", plan.ClassPath);
            var vars = new Dictionary<string, string>
            {
                ["auth_player_name"] = session.Name,
                ["version_name"] = plan.VersionId,
                ["game_directory"] = gameDir,
                ["assets_root"] = plan.AssetsRoot,
                ["assets_index_name"] = plan.AssetIndex,
                ["auth_uuid"] = session.Uuid,
                ["auth_access_token"] = session.AccessToken,
                ["clientid"] = string.IsNullOrEmpty(session.ClientId) ? "0" : session.ClientId,
                ["auth_xuid"] = string.IsNullOrEmpty(session.Xuid) ? "0" : session.Xuid,
                ["user_type"] = "msa",
                ["version_type"] = plan.VersionType,
                ["natives_directory"] = plan.NativesDir,
                ["launcher_name"] = LauncherName,
                ["launcher_version"] = launcherVersion,
                ["classpath"] = cp,
                ["classpath_separator"] = ";",
                ["library_directory"] = plan.LibrariesDir,
                ["quickPlayMultiplayer"] = joinAddress ?? "",
            };

            var cmd = new LaunchCommand { JavaExe = plan.JavaExe, WorkingDir = gameDir };
            cmd.Args.Add("-Xms512M");
            cmd.Args.Add("-Xmx" + memoryMb + "M");
            var jvm = Expand(plan.JvmArgs, features, vars);
            // Fabric repite estas dos opciones de Mojang; basta una vez.
            jvm = jvm.Where((a, i) => !(a.StartsWith("-XX:") && jvm.IndexOf(a) != i)).ToList();
            cmd.Args.AddRange(jvm);
            if (plan.LoggingArg != null) cmd.Args.Add(plan.LoggingArg);
            cmd.Args.Add(plan.MainClass);
            cmd.Args.AddRange(Expand(plan.GameArgs, features, vars));

            // La línea de órdenes de Windows admite 32 767 caracteres: si no cabe, el classpath va en un archivo de argumentos.
            if (CommandLine(cmd.JavaExe, cmd.Args).Length > 30000)
            {
                var i = cmd.Args.IndexOf("-cp");
                if (i >= 0 && i + 1 < cmd.Args.Count)
                {
                    var file = Path.Combine(plan.NativesDir, "..", "classpath.txt");
                    File.WriteAllText(file, "-cp\r\n\"" + cp.Replace('\\', '/') + "\"\r\n", Encoding.Default);
                    cmd.Args.RemoveRange(i, 2);
                    cmd.Args.Insert(i, "@" + Path.GetFullPath(file));
                    cmd.ArgFile = file;
                }
            }
            return cmd;
        }

        private static List<string> Expand(IEnumerable<object> args, IDictionary<string, bool> features, Dictionary<string, string> vars)
        {
            var result = new List<string>();
            foreach (var a in args)
            {
                if (a is string s) { result.Add(Substitute(s, vars)); continue; }
                if (!(a is Dictionary<string, object> d) || !Rules.Allowed(d.Arr("rules"), features)) continue;
                if (d.TryGetValue("value", out var v))
                {
                    if (v is string one) result.Add(Substitute(one, vars));
                    else if (v is object[] many) result.AddRange(many.OfType<string>().Select(x => Substitute(x, vars)));
                }
            }
            return result;
        }

        private static string Substitute(string s, Dictionary<string, string> vars)
        {
            foreach (var kv in vars) s = s.Replace("${" + kv.Key + "}", kv.Value ?? "");
            return s;
        }

        public static Process Start(LaunchCommand cmd)
        {
            var psi = new ProcessStartInfo(cmd.JavaExe, string.Join(" ", cmd.Args.Select(Quote)))
            {
                UseShellExecute = false,
                WorkingDirectory = cmd.WorkingDir,
                CreateNoWindow = true,
            };
            // Que una instalación de Java del sistema no cambie las opciones del juego.
            psi.EnvironmentVariables.Remove("_JAVA_OPTIONS");
            psi.EnvironmentVariables.Remove("JAVA_TOOL_OPTIONS");
            psi.EnvironmentVariables.Remove("JDK_JAVA_OPTIONS");
            return Process.Start(psi);
        }

        public static string CommandLine(string exe, IEnumerable<string> args) => Quote(exe) + " " + string.Join(" ", args.Select(Quote));

        /// <summary>Entrecomillado de argumentos según las reglas de CommandLineToArgvW.</summary>
        public static string Quote(string arg)
        {
            if (arg.Length > 0 && arg.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return arg;
            var sb = new StringBuilder("\"");
            var slashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\') { slashes++; continue; }
                if (c == '"') { sb.Append('\\', slashes * 2 + 1); sb.Append('"'); slashes = 0; continue; }
                sb.Append('\\', slashes);
                slashes = 0;
                sb.Append(c);
            }
            sb.Append('\\', slashes * 2);
            sb.Append('"');
            return sb.ToString();
        }

        // ---------------- Memoria ----------------

        [StructLayout(LayoutKind.Sequential)]
        private struct MemoryStatusEx
        {
            public uint Length, MemoryLoad;
            public ulong TotalPhys, AvailPhys, TotalPageFile, AvailPageFile, TotalVirtual, AvailVirtual, AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

        /// <summary>Memoria para el juego según la del equipo: Cobblemon con el paquete de Johto necesita al menos 3 GB.</summary>
        public static int RecommendedMemoryMb()
        {
            var st = new MemoryStatusEx { Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx)) };
            var totalMb = GlobalMemoryStatusEx(ref st) ? (long)(st.TotalPhys / (1024 * 1024)) : 8192;
            if (totalMb >= 15000) return 6144;
            if (totalMb >= 7500) return 4096;
            return 3072;
        }
    }

    /// <summary>Ajustes de la instancia que el launcher mantiene: paquete de recursos activo y servidor en la lista.</summary>
    public static class InstanceSettings
    {
        /// <summary>Activa los paquetes de recursos de Johto en options.txt sin tocar el resto de opciones.</summary>
        public static bool EnsureResourcePacks(string gameDir, IEnumerable<string> packNames, int dataVersion)
        {
            var file = Path.Combine(gameDir, "options.txt");
            var wanted = packNames.Select(n => "file/" + n).ToList();
            if (wanted.Count == 0) return false;
            if (!File.Exists(file))
            {
                var lines = new List<string>();
                if (dataVersion > 0) lines.Add("version:" + dataVersion);
                lines.Add("resourcePacks:" + Json.Serialize(new[] { "vanilla", "fabric" }.Concat(wanted).ToArray()));
                Directory.CreateDirectory(gameDir);
                Json.WriteFileAtomic(file, string.Join("\n", lines) + "\n");
                return true;
            }
            var all = File.ReadAllLines(file, Encoding.UTF8).ToList();
            var idx = all.FindIndex(l => l.StartsWith("resourcePacks:", StringComparison.Ordinal));
            var current = idx >= 0 ? ParseList(all[idx].Substring("resourcePacks:".Length)) : new List<string> { "vanilla", "fabric" };
            var changed = false;
            foreach (var w in wanted)
            {
                if (current.Any(c => string.Equals(c, w, StringComparison.OrdinalIgnoreCase))) continue;
                current.Add(w); // al final = máxima prioridad
                changed = true;
            }
            var incIdx = all.FindIndex(l => l.StartsWith("incompatibleResourcePacks:", StringComparison.Ordinal));
            if (incIdx >= 0)
            {
                var inc = ParseList(all[incIdx].Substring("incompatibleResourcePacks:".Length));
                if (inc.RemoveAll(i => wanted.Contains(i, StringComparer.OrdinalIgnoreCase)) > 0)
                {
                    all[incIdx] = "incompatibleResourcePacks:" + Json.Serialize(inc.ToArray());
                    changed = true;
                }
            }
            if (!changed) return false;
            var line = "resourcePacks:" + Json.Serialize(current.ToArray());
            if (idx >= 0) all[idx] = line; else all.Add(line);
            Json.WriteFileAtomic(file, string.Join("\n", all) + "\n");
            return true;
        }

        public static List<string> ParseList(string json)
        {
            try { return ((Json.Serializer().DeserializeObject(json) as object[]) ?? new object[0]).Select(Convert.ToString).ToList(); }
            catch (ArgumentException) { return new List<string>(); }
        }

        public static List<string> ReadResourcePacks(string gameDir)
        {
            var file = Path.Combine(gameDir, "options.txt");
            if (!File.Exists(file)) return new List<string>();
            var line = File.ReadAllLines(file, Encoding.UTF8).FirstOrDefault(l => l.StartsWith("resourcePacks:", StringComparison.Ordinal));
            return line == null ? new List<string>() : ParseList(line.Substring("resourcePacks:".Length));
        }

        public const string ServerEntryName = "Johto";

        /// <summary>Deja «Johto» con la dirección elegida en la lista de servidores, conservando los demás.</summary>
        public static void EnsureServerEntry(string gameDir, string address)
        {
            var file = Path.Combine(gameDir, "servers.dat");
            NbtCompound root = null;
            if (File.Exists(file))
            {
                try { root = Nbt.Read(File.ReadAllBytes(file)); }
                catch (Exception ex) when (ex is IOException || ex is InvalidDataException || ex is EndOfStreamException || ex is InvalidCastException)
                {
                    File.Copy(file, file + ".dañado", true);
                }
            }
            root = root ?? new NbtCompound();
            var list = root["servers"]?.Value as NbtList;
            if (list == null) { list = new NbtList { ElementType = 10 }; root["servers"] = new NbtTag(9, list); }
            if (list.ElementType == 0) list.ElementType = 10;
            var entry = list.Items.Select(t => t.Value as NbtCompound).FirstOrDefault(c => c?.GetString("name") == ServerEntryName);
            if (entry != null && entry.GetString("ip") == address) return;
            if (entry == null)
            {
                entry = new NbtCompound();
                entry["name"] = NbtTag.String(ServerEntryName);
                list.Items.Insert(0, NbtTag.Compound(entry));
            }
            entry["ip"] = NbtTag.String(address);
            Directory.CreateDirectory(gameDir);
            var tmp = file + ".tmp";
            File.WriteAllBytes(tmp, Nbt.Write(root));
            FileUtil.ReplaceOrMove(tmp, file);
        }

        public static string ReadServerEntry(string gameDir)
        {
            var file = Path.Combine(gameDir, "servers.dat");
            if (!File.Exists(file)) return null;
            var list = Nbt.Read(File.ReadAllBytes(file))["servers"]?.Value as NbtList;
            return list?.Items.Select(t => t.Value as NbtCompound).FirstOrDefault(c => c?.GetString("name") == ServerEntryName)?.GetString("ip");
        }
    }
}
