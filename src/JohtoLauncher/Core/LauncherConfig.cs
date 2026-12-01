using System;
using System.IO;
using System.Text;

namespace JohtoLauncher.Core
{
    /// <summary>Preferencias del jugador. Se guardan en %APPDATA%\JohtoLauncher\config.json.</summary>
    public sealed class LauncherConfig
    {
        /// <summary>URL del manifiesto del pack; vacío = la del administrador.</summary>
        public string ManifestUrl { get; set; }

        /// <summary>Dirección del servidor de Minecraft; vacío = la del administrador.</summary>
        public string ServerAddress { get; set; }

        /// <summary>Al pulsar Jugar, entrar directamente al servidor.</summary>
        public bool JoinDirectly { get; set; } = true;

        /// <summary>Memoria para Minecraft en MB; 0 = automática.</summary>
        public int MemoryMb { get; set; }
    }

    public sealed class ConfigStore
    {
        private readonly string _file;

        public ConfigStore(string directory)
        {
            Directory = directory;
            _file = Path.Combine(directory, "config.json");
        }

        public string Directory { get; }
        public string FilePath => _file;

        public LauncherConfig Load()
        {
            try
            {
                if (!File.Exists(_file)) return new LauncherConfig();
                return Json.Serializer().Deserialize<LauncherConfig>(File.ReadAllText(_file, Encoding.UTF8)) ?? new LauncherConfig();
            }
            catch (Exception)
            {
                // Un archivo dañado no debe impedir abrir el launcher.
                return new LauncherConfig();
            }
        }

        public void Save(LauncherConfig config) => Json.WriteFileAtomic(_file, Json.Serialize(config));
    }
}
