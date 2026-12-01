using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using JohtoLauncher.Core;

namespace JohtoLauncher.Ui
{
    /// <summary>
    /// Ventana del launcher. La lógica está en LauncherService.
    /// Los Name de los controles son estables: los usan las pruebas de interfaz.
    /// </summary>
    public sealed class MainForm : Form
    {
        private static readonly Color Ok = Color.FromArgb(0, 110, 40), Warn = Color.FromArgb(170, 90, 0), Bad = Color.DarkRed;

        private readonly LauncherService _service;
        private readonly Label _title = new Label { Name = "estadoTitulo", AutoSize = true, Font = new Font("Segoe UI", 12f, FontStyle.Bold) };
        private readonly Label _detail = new Label { Name = "estadoDetalle", AutoSize = true, MaximumSize = new Size(560, 0) };
        private readonly ProgressBar _progress = new ProgressBar { Name = "progreso", Width = 560, Height = 14, Maximum = 1000, Visible = false };
        private readonly Label _progressText = new Label { Name = "progresoTexto", AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText };
        private readonly Button _main = new Button { Name = "botonPrincipal", Text = "Jugar", Height = 46, Width = 560, Font = new Font("Segoe UI", 13f, FontStyle.Bold) };
        private readonly Button _prepare = new Button { Name = "preparar", Text = "Solo preparar (sin jugar)", AutoSize = true };
        private readonly Button _cancel = new Button { Name = "cancelar", Text = "Cancelar", AutoSize = true, Enabled = false };
        private readonly Button _openFolder = new Button { Name = "abrirCarpeta", Text = "Abrir carpeta del juego", AutoSize = true };
        private readonly Label _message = new Label { Name = "mensaje", AutoSize = true, MaximumSize = new Size(560, 0) };

        private readonly Label _account = new Label { Name = "cuenta", AutoSize = true, MaximumSize = new Size(530, 0), Margin = new Padding(0, 4, 0, 4) };
        private readonly Button _login = new Button { Name = "iniciarSesion", Text = "Iniciar sesión con Microsoft", AutoSize = true };
        private readonly Button _logout = new Button { Name = "cerrarSesion", Text = "Cerrar sesión", AutoSize = true };

        private readonly TextBox _address = new TextBox { Name = "direccion", Width = 230, Font = new Font("Consolas", 11f) };
        private readonly Label _addressKind = new Label { Name = "tipoDireccion", AutoSize = true, Margin = new Padding(6, 8, 0, 0) };
        private readonly Button _copy = new Button { Name = "copiarDireccion", Text = "Copiar", AutoSize = true };
        private readonly Button _save = new Button { Name = "guardarDireccion", Text = "Guardar", AutoSize = true };
        private readonly Button _reset = new Button { Name = "usarEsteEquipo", Text = "Restablecer", AutoSize = true };
        private readonly CheckBox _join = new CheckBox { Name = "entrarDirecto", Text = "Al pulsar Jugar, entrar directamente en este servidor", AutoSize = true };
        private readonly Label _serverStatus = new Label { Name = "estadoServidor", AutoSize = true, MaximumSize = new Size(440, 0) };
        private readonly Button _checkServer = new Button { Name = "comprobarServidor", Text = "Comprobar", AutoSize = true };

        private readonly TextBox _manifestUrl = new TextBox { Name = "urlManifiesto", Width = 380 };
        private readonly Button _saveUrl = new Button { Name = "guardarUrl", Text = "Guardar", AutoSize = true };
        private readonly Button _resetUrl = new Button { Name = "restablecerUrl", Text = "Restablecer", AutoSize = true };
        private readonly Label _urlStatus = new Label { Name = "estadoUrl", AutoSize = true, MaximumSize = new Size(530, 0) };
        private readonly Label _info = new Label { Name = "info", AutoSize = true, MaximumSize = new Size(560, 0), ForeColor = SystemColors.GrayText };

        private CancellationTokenSource _work;
        private int _statusSeq;

        public MainForm(LauncherService service)
        {
            _service = service;
            Text = "Johto · Launcher";
            Font = new Font("Segoe UI", 9.5f);
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            BackColor = Color.White;
            if (Environment.GetEnvironmentVariable("JOHTO_LAUNCHER_MINIMIZED") == "1") WindowState = FormWindowState.Minimized;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            BuildLayout();
            Wire();
            ShowAddress();
            ShowManifestUrl();
            ShowAccount();
            ShowLocalState();
        }

        private void BuildLayout()
        {
            var root = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Padding = new Padding(18) };
            root.Controls.Add(new Label { Text = "Johto · Cobblemon", AutoSize = true, Font = new Font("Segoe UI", 18f, FontStyle.Bold), ForeColor = Color.FromArgb(150, 30, 30) });
            root.Controls.Add(_title);
            root.Controls.Add(_detail);
            _main.Margin = new Padding(0, 12, 0, 4);
            root.Controls.Add(_main);
            _progress.Margin = new Padding(0, 4, 0, 0);
            root.Controls.Add(_progress);
            root.Controls.Add(_progressText);
            var secondary = new FlowLayoutPanel { AutoSize = true, WrapContents = true, MaximumSize = new Size(560, 0) };
            secondary.Controls.AddRange(new Control[] { _prepare, _cancel, _openFolder });
            root.Controls.Add(secondary);
            root.Controls.Add(_message);

            var account = Group("Cuenta de Minecraft");
            var accRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            accRow.Controls.AddRange(new Control[] { _login, _logout });
            ((FlowLayoutPanel)account.Controls[0]).Controls.AddRange(new Control[] { _account, accRow });
            root.Controls.Add(account);

            var server = Group("Servidor de Minecraft");
            var row1 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row1.Controls.AddRange(new Control[] { new Label { Text = "Dirección:", AutoSize = true, Margin = new Padding(0, 8, 4, 0) }, _address, _addressKind });
            var row2 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row2.Controls.AddRange(new Control[] { _copy, _save, _reset });
            var row3 = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            row3.Controls.AddRange(new Control[] { _checkServer, _serverStatus });
            _serverStatus.Margin = new Padding(6, 7, 0, 0);
            ((FlowLayoutPanel)server.Controls[0]).Controls.AddRange(new Control[] { row1, row2, _join, row3 });
            root.Controls.Add(server);

            var pack = Group("Origen del pack (lo indica el administrador)");
            var prow = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            prow.Controls.AddRange(new Control[] { _manifestUrl, _saveUrl, _resetUrl });
            ((FlowLayoutPanel)pack.Controls[0]).Controls.AddRange(new Control[] { prow, _urlStatus });
            root.Controls.Add(pack);

            _info.Margin = new Padding(0, 10, 0, 0);
            root.Controls.Add(_info);
            Controls.Add(root);
        }

        private static GroupBox Group(string text)
        {
            var g = new GroupBox { Text = text, AutoSize = true, Width = 560, MinimumSize = new Size(560, 0), Padding = new Padding(10), Margin = new Padding(0, 12, 0, 0) };
            g.Controls.Add(new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Dock = DockStyle.Fill });
            return g;
        }

        private void Wire()
        {
            Load += (s, e) => { _ = CheckServerAsync(); };
            FormClosing += (s, e) => _work?.Cancel();
            _main.Click += async (s, e) => await RunAsync(play: true);
            _prepare.Click += async (s, e) => await RunAsync(play: false);
            _cancel.Click += (s, e) => { _work?.Cancel(); _cancel.Enabled = false; _progressText.Text = "Cancelando…"; };
            _openFolder.Click += (s, e) => Try(() =>
            {
                Directory.CreateDirectory(_service.Paths.GameDir);
                Process.Start(new ProcessStartInfo(_service.Paths.GameDir) { UseShellExecute = true });
            });
            _login.Click += async (s, e) => await LoginAsync();
            _logout.Click += (s, e) => { _service.Logout(); ShowAccount(); Info("Sesión cerrada en este equipo."); };

            _copy.Click += (s, e) => Try(() =>
            {
                Clipboard.SetText(_service.ServerAddressText);
                _addressKind.ForeColor = SystemColors.ControlText;
                _addressKind.Text = $"({LauncherService.AddressLabel(_service.ServerAddressText)}) · copiada";
            });
            _save.Click += (s, e) => SaveAddress();
            _address.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveAddress(); } };
            _address.TextChanged += (s, e) =>
            {
                if (ServerAddress.Normalize(_address.Text) != _service.ServerAddressText) { _addressKind.ForeColor = SystemColors.GrayText; _addressKind.Text = "sin guardar"; }
                else ShowAddressKind();
            };
            _reset.Click += (s, e) => { _service.ResetServerAddress(); ShowAddress(); _ = CheckServerAsync(); };
            _join.CheckedChanged += (s, e) => { if (_join.Checked != _service.JoinDirectly) _service.JoinDirectly = _join.Checked; };
            _checkServer.Click += async (s, e) => await CheckServerAsync();

            _saveUrl.Click += (s, e) => SaveManifestUrl();
            _manifestUrl.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveManifestUrl(); } };
            _manifestUrl.TextChanged += (s, e) =>
            {
                if (_manifestUrl.Text.Trim() != _service.ManifestUrlText) { _urlStatus.ForeColor = SystemColors.GrayText; _urlStatus.Text = "sin guardar"; }
            };
            _resetUrl.Click += (s, e) => { _service.ResetManifestUrl(); ShowManifestUrl(); };
        }

        // ---------------- Estado ----------------

        private void ShowLocalState()
        {
            var release = _service.InstalledRelease;
            var complete = _service.Sync.VerifyInstalled(out var problem);
            if (complete)
            {
                _title.Text = "Johto está instalado";
                _detail.Text = "Pulsa «Jugar». El launcher comprobará si hay novedades en el pack, descargará sólo lo que cambie y abrirá Minecraft.";
            }
            else if (release != null || _service.Sync.Interrupted)
            {
                _title.Text = "Falta completar la instalación";
                _detail.Text = problem + " Pulsa «Jugar» o «Solo preparar» para terminarla.";
            }
            else
            {
                _title.Text = "Primera vez en este equipo";
                _detail.Text = "Pulsa «Jugar». El launcher descargará Minecraft Java, Fabric, Java 21 y el pack de Johto (alrededor de 1 GB la primera vez), "
                             + "te pedirá iniciar sesión con tu cuenta de Microsoft y entrará en el servidor. No necesitas otro launcher.";
            }
            _title.ForeColor = SystemColors.ControlText;
            if (!_service.LoginConfigured)
                _detail.Text += "\nAviso: el inicio de sesión aún no está disponible en esta copia del launcher (falta el identificador de aplicación de Johto). Puedes preparar el pack; para entrar en el servidor hará falta.";
            _info.Text = $"Versión {LauncherService.Version} · Pack instalado: {(release == null ? "ninguno" : release.Substring(0, Math.Min(12, release.Length)))}\n"
                       + $"Carpeta del juego: {_service.Paths.GameDir}\nMinecraft y Java: {_service.Paths.MinecraftDir}";
            AccessibleDescription = complete ? "instalado" : release != null ? "incompleto" : "nuevo";
        }

        private void ShowAccount()
        {
            var acc = _service.Account;
            if (!_service.LoginConfigured)
            {
                _account.ForeColor = Warn;
                _account.Text = "Inicio de sesión bloqueado: falta el identificador de aplicación de Azure registrado para Johto "
                              + "(MicrosoftClientId en «Johto Launcher.exe.config»). Pídeselo al administrador.";
                _login.Visible = false;
                _logout.Visible = acc != null;
                return;
            }
            _login.Visible = true;
            _account.ForeColor = acc != null ? Ok : SystemColors.ControlText;
            _account.Text = acc != null
                ? $"Jugador: {acc.Name} (sesión guardada de forma protegida en este equipo)"
                : "Sin iniciar sesión. Al pulsar Jugar se abrirá el navegador para entrar con tu cuenta de Microsoft.";
            _login.Text = acc != null ? "Cambiar de cuenta" : "Iniciar sesión con Microsoft";
            _logout.Visible = acc != null;
        }

        private void SetBusy(bool busy)
        {
            _main.Enabled = _prepare.Enabled = _login.Enabled = _saveUrl.Enabled = _resetUrl.Enabled = !busy;
            _cancel.Enabled = busy;
            _progress.Visible = busy;
            if (busy) { _progress.Style = ProgressBarStyle.Marquee; _progressText.Text = ""; }
        }

        private void OnProgress(LauncherProgress p)
        {
            if (p.Total > 0)
            {
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = (int)Math.Max(0, Math.Min(1000, p.Done * 1000 / p.Total));
                _progressText.Text = $"{p.Stage} {Mb(p.Done)} de {Mb(p.Total)}";
            }
            else
            {
                _progress.Style = ProgressBarStyle.Marquee;
                _progressText.Text = p.Stage;
            }
        }

        private static string Mb(long bytes) => (bytes / 1048576.0).ToString("0.0") + " MB";

        private async Task RunAsync(bool play)
        {
            if (_work != null) return;
            _work = new CancellationTokenSource();
            SetBusy(true);
            _message.Text = "";
            var progress = new Progress<LauncherProgress>(OnProgress);
            try
            {
                if (!play)
                {
                    var prep = await Task.Run(() => _service.PrepareAsync(progress, _work.Token));
                    ShowLocalState();
                    _title.Text = "Johto está preparado";
                    _title.ForeColor = Ok;
                    Info(Summary(prep) + (prep.OfflineWarning != null ? "\n" + prep.OfflineWarning : ""));
                    return;
                }
                var r = await Task.Run(() => _service.PlayAsync(progress, _work.Token));
                ShowAccount();
                ShowLocalState();
                if (r.LoginBlocked != null)
                {
                    _title.Text = "Preparado, pero falta el inicio de sesión";
                    _title.ForeColor = Warn;
                    Warning($"Bloqueado en: {r.LoginBlocked.Stage}. {r.LoginBlocked.Message}");
                    return;
                }
                if (!r.Started) { Info(r.Message); return; }
                _title.Text = "Minecraft en marcha";
                _title.ForeColor = Ok;
                Info(r.Message);
                _ = WatchGameAsync(r.Process);
            }
            catch (OperationCanceledException)
            {
                ShowLocalState();
                Warning("Cancelado. Lo ya instalado no se ha modificado; pulsa de nuevo para continuar.");
            }
            catch (Exception ex)
            {
                ShowLocalState();
                _title.Text = "No se ha podido completar";
                _title.ForeColor = Bad;
                Error(ex.Message + "\nPuedes pulsar «Jugar» de nuevo para reintentar. Registro: " + _service.LogFile);
                _service.Log("Error: " + ex);
            }
            finally
            {
                _work.Dispose();
                _work = null;
                SetBusy(false);
            }
        }

        private static string Summary(PrepareResult p)
        {
            var parts = new System.Collections.Generic.List<string>();
            if (p.Sync != null && p.Sync.Changed)
            {
                parts.Add($"Pack actualizado: {p.Sync.Downloaded} archivos descargados.");
                if (p.Sync.Removed.Count + p.Sync.Retired.Count > 0) parts.Add("Retirados: " + string.Join(", ", p.Sync.Removed.Concat(p.Sync.Retired)) + ".");
            }
            else parts.Add("El pack ya estaba al día.");
            parts.Add(p.Plan.DownloadedFiles > 0 ? $"Minecraft: {p.Plan.DownloadedFiles} archivos descargados." : "Minecraft, Fabric y Java ya estaban instalados.");
            return string.Join(" ", parts);
        }

        private async Task WatchGameAsync(Process p)
        {
            WindowState = FormWindowState.Minimized;
            var early = await LauncherService.WatchStartAsync(p, _service.Paths.GameDir, TimeSpan.FromSeconds(25));
            if (early != null)
            {
                WindowState = FormWindowState.Normal;
                _title.Text = "Minecraft se ha cerrado";
                _title.ForeColor = Bad;
                Error(early);
                return;
            }
            await Task.Run(() => p.WaitForExit());
            ShowLocalState();
            Info("Minecraft se ha cerrado. Pulsa «Jugar» para volver a Johto.");
        }

        private async Task LoginAsync()
        {
            if (_work != null) return;
            _work = new CancellationTokenSource();
            SetBusy(true);
            _progressText.Text = "Inicia sesión en la ventana del navegador que se ha abierto…";
            try
            {
                var acc = await Task.Run(() => _service.LoginAsync(_work.Token));
                Info($"Sesión iniciada como {acc.Name}.");
            }
            catch (AuthException ex) { Warning($"Bloqueado en: {ex.Stage}. {ex.Message}"); }
            catch (Exception ex) { Error(ex.Message); }
            finally
            {
                _work.Dispose();
                _work = null;
                SetBusy(false);
                ShowAccount();
            }
        }

        // ---------------- Servidor y pack ----------------

        private void ShowAddress()
        {
            _address.Text = _service.ServerAddressText;
            _join.Checked = _service.JoinDirectly;
            ShowAddressKind();
        }

        private void ShowAddressKind()
        {
            _addressKind.ForeColor = SystemColors.ControlText;
            _addressKind.Text = "(" + LauncherService.AddressLabel(_service.ServerAddressText) + ")";
        }

        private void SaveAddress()
        {
            if (!_service.TrySetServerAddress(_address.Text, out var error))
            {
                _addressKind.ForeColor = Bad;
                _addressKind.Text = error;
                return;
            }
            ShowAddress();
            Try(() => InstanceSettings.EnsureServerEntry(_service.Paths.GameDir, _service.ServerAddressText));
            _ = CheckServerAsync();
        }

        private void ShowManifestUrl()
        {
            _manifestUrl.Text = _service.ManifestUrlText;
            _urlStatus.ForeColor = SystemColors.GrayText;
            _urlStatus.Text = _service.ManifestUrlText == _service.Defaults.ManifestUrl ? "URL indicada por el administrador." : "URL personalizada (guardada).";
        }

        private void SaveManifestUrl()
        {
            if (!_service.TrySetManifestUrl(_manifestUrl.Text, out var error))
            {
                _urlStatus.ForeColor = Bad;
                _urlStatus.Text = error;
                return;
            }
            ShowManifestUrl();
            _urlStatus.ForeColor = Ok;
            _urlStatus.Text = "Guardada. Se usará al pulsar Jugar.";
        }

        private async Task CheckServerAsync()
        {
            var seq = ++_statusSeq;
            var text = _service.ServerAddressText;
            if (!ServerAddress.TryParse(text, out var addr, out _)) return;
            _serverStatus.ForeColor = SystemColors.GrayText;
            _serverStatus.Text = $"Consultando {text}…";
            _checkServer.Enabled = false;
            var status = await Task.Run(() => ServerStatusProbe.QueryAsync(addr, 3000));
            if (seq != _statusSeq) return;
            _checkServer.Enabled = true;
            _serverStatus.ForeColor = status.Responded ? Ok : Warn;
            _serverStatus.Text = status.Message;
        }

        // ---------------- Utilidades ----------------

        private void Info(string text) { _message.ForeColor = Ok; _message.Text = text; }
        private void Warning(string text) { _message.ForeColor = Warn; _message.Text = text; }
        private void Error(string text) { _message.ForeColor = Bad; _message.Text = text; }

        private bool Try(Action action)
        {
            try { action(); return true; }
            catch (Exception ex) { Error(ex.Message); return false; }
        }
    }
}
