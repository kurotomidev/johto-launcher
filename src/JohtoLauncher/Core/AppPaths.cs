using System;
using System.Configuration;
using System.IO;

namespace JohtoLauncher.Core
{
    /// <summary>
    /// Rutas del launcher. Todo lo de Johto vive en una carpeta propia (por defecto %APPDATA%\JohtoLauncher):
    ///   minecraft\  versiones, librerías, assets y Java de Mojang (compartibles entre instancias)
    ///   instancia\  carpeta del juego de Johto: mods, resourcepacks, opciones, capturas y mundos del jugador
    /// Las variables JOHTO_LAUNCHER_DATA y JOHTO_MINECRAFT_DIR permiten pruebas con datos temporales.
    /// </summary>
    public sealed class AppPaths
    {
        public AppPaths(string launcherDir, string dataDir, string minecraftDir = null)
        {
            LauncherDir = launcherDir;
            DataDir = dataDir;
            MinecraftDir = minecraftDir ?? Path.Combine(dataDir, "minecraft");
            GameDir = Path.Combine(dataDir, "instancia");
        }

        public string LauncherDir { get; }
        public string DataDir { get; }
        public string MinecraftDir { get; }
        public string GameDir { get; }

        public static AppPaths FromEnvironment()
        {
            var launcherDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\', '/');
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var dataDir = Env("JOHTO_LAUNCHER_DATA") ?? Path.Combine(appData, "JohtoLauncher");
            return new AppPaths(launcherDir, dataDir, Env("JOHTO_MINECRAFT_DIR"));
        }

        private static string Env(string name)
        {
            var v = Environment.GetEnvironmentVariable(name);
            return string.IsNullOrWhiteSpace(v) ? null : v;
        }
    }

    /// <summary>
    /// Valores que fija el administrador al distribuir el launcher, en «Johto Launcher.exe.config» (appSettings).
    /// El jugador puede cambiar la URL del manifiesto y la dirección del servidor; se guardan en config.json.
    /// </summary>
    public sealed class AppDefaults
    {
        public const string LocalManifestUrl = "http://127.0.0.1:8088/manifest.json";

        public string ManifestUrl { get; set; } = LocalManifestUrl;
        public string ServerAddress { get; set; } = Core.ServerAddress.Default;
        public string MicrosoftClientId { get; set; } = "";

        public static AppDefaults FromAppConfig()
        {
            var d = new AppDefaults();
            try
            {
                var s = ConfigurationManager.AppSettings;
                if (!string.IsNullOrWhiteSpace(s["ManifestUrl"])) d.ManifestUrl = s["ManifestUrl"].Trim();
                if (!string.IsNullOrWhiteSpace(s["ServerAddress"])) d.ServerAddress = s["ServerAddress"].Trim();
                if (!string.IsNullOrWhiteSpace(s["MicrosoftClientId"])) d.MicrosoftClientId = s["MicrosoftClientId"].Trim();
            }
            catch (ConfigurationErrorsException) { }
            return d;
        }
    }
}
