using System;
using System.Threading;
using System.Windows.Forms;
using JohtoLauncher.Core;
using JohtoLauncher.Ui;

namespace JohtoLauncher
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            // Una sola ventana por usuario: reabrir el launcher no duplica descargas.
            using (var mutex = new Mutex(true, @"Local\JohtoLauncher-" + Environment.UserName.GetHashCode().ToString("x"), out var first))
            {
                if (!first && Environment.GetEnvironmentVariable("JOHTO_LAUNCHER_DATA") == null)
                {
                    MessageBox.Show("El launcher de Johto ya está abierto.", "Johto", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var service = new LauncherService(AppPaths.FromEnvironment(), AppDefaults.FromAppConfig()))
                    Application.Run(new MainForm(service));
            }
        }
    }
}
