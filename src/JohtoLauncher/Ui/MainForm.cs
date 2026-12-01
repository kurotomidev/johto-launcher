using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using JohtoLauncher.Core;

namespace JohtoLauncher.Ui
{
    /// <summary>
    /// Ventana del launcher. La lógica está en LauncherService.
    /// Los Name de los controles son estables: los usan las pruebas de interfaz.
    /// Las páginas (Inicio, Mods, Ajustes) se apilan y se cambian de orden; nunca se ocultan con Visible=false,
    /// así las pruebas encuentran siempre los controles de «Ajustes».
    /// </summary>
    public sealed class MainForm : Form
    {
        private static readonly Color Ok = Theme.Ok, Warn = Theme.Warn, Bad = Theme.Bad;

        static MainForm() { Theme.InitDpi(); }

        private static int D(float v) => Theme.D(v);

        private readonly LauncherService _service;

        // --- Controles con nombre (los usan las pruebas) ---
        private readonly Label _title = UiKit.Label("", Theme.Title, Theme.Washi);
        private readonly Label _detail = UiKit.Label("", Theme.Body, Theme.Muted);
        private readonly InkProgressBar _progress = new InkProgressBar { Name = "progreso", Maximum = 1000, Visible = false };
        private readonly Label _progressText = UiKit.Label("", Theme.Small, Theme.Muted);
        private readonly BrushButton _main = new BrushButton { Name = "botonPrincipal", Text = "Jugar", Subtitle = "Fabric · Minecraft 1.21.1" };
        private readonly PillButton _prepare = new PillButton { Name = "preparar", Text = "Solo preparar (sin jugar)", Style = PillStyle.Link, AutoSize = true };
        private readonly PillButton _cancel = new PillButton { Name = "cancelar", Text = "Cancelar", Style = PillStyle.Link, AutoSize = true, Enabled = false };
        private readonly PillButton _openFolder = new PillButton { Name = "abrirCarpeta", Text = "Abrir carpeta del juego", AutoSize = true };
        private readonly Label _message = UiKit.Label("", Theme.PathBody, Ok);

        private readonly Label _account = UiKit.Label("", Theme.Small, Theme.Washi);
        private readonly PillButton _login = new PillButton { Name = "iniciarSesion", Text = "Iniciar sesión con Microsoft", Style = PillStyle.Link, AutoSize = true };
        private readonly PillButton _logout = new PillButton { Name = "cerrarSesion", Text = "Cerrar sesión", Style = PillStyle.Link, AutoSize = true };

        private readonly TextBox _address = new TextBox { Name = "direccion", Font = new Font("Consolas", 11f), BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, ForeColor = Theme.Washi };
        private readonly Label _addressKind = UiKit.Label("", Theme.Small, Theme.Muted);
        private readonly IconButton _copy = new IconButton { Name = "copiarDireccion", Text = "Copiar", IconKind = "copy" };
        private readonly PillButton _save = new PillButton { Name = "guardarDireccion", Text = "Guardar", Style = PillStyle.Solid, AutoSize = true };
        private readonly PillButton _reset = new PillButton { Name = "usarEsteEquipo", Text = "Restablecer", AutoSize = true };
        private readonly ToggleCheckBox _join = new ToggleCheckBox { Name = "entrarDirecto", Text = "Al pulsar Jugar, entrar directamente en este servidor", Font = Theme.Body };
        private readonly Label _serverStatus = UiKit.Label("", Theme.Small, Theme.Muted);
        private readonly IconButton _checkServer = new IconButton { Name = "comprobarServidor", Text = "Comprobar", IconKind = "refresh" };

        private readonly TextBox _manifestUrl = new TextBox { Name = "urlManifiesto", Font = Theme.Body, BorderStyle = BorderStyle.FixedSingle, BackColor = Theme.Field, ForeColor = Theme.Washi };
        private readonly PillButton _saveUrl = new PillButton { Name = "guardarUrl", Text = "Guardar", Style = PillStyle.Solid, AutoSize = true };
        private readonly PillButton _resetUrl = new PillButton { Name = "restablecerUrl", Text = "Restablecer", AutoSize = true };
        private readonly Label _urlStatus = UiKit.Label("", Theme.Small, Theme.Muted);
        private readonly Label _info = UiKit.Label("", Theme.PathSmall, Theme.Faint);

        // --- Resto de la ventana ---
        private readonly ArtPanel _sidebar = new ArtPanel(Scene.Sidebar);
        private readonly ArtPanel _column = new ArtPanel(Scene.Column);
        private readonly Panel _pages = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Sumi };
        private readonly ArtPanel _home = new ArtPanel(Scene.Home) { Dock = DockStyle.Fill };
        private readonly ArtPanel _modsPage = new ArtPanel(Scene.Plain, 4) { Dock = DockStyle.Fill };
        private readonly ArtPanel _settingsPage = new ArtPanel(Scene.Plain, 9) { Dock = DockStyle.Fill };
        private readonly TopBar _topBar = new TopBar { Dock = DockStyle.Top };
        private readonly List<NavButton> _nav = new List<NavButton>();

        private readonly FlowLayoutPanel _hero = Flow(FlowDirection.TopDown);
        private readonly Label _welcome = UiKit.Label("Bienvenido a Johto", Theme.Welcome, Theme.Washi);
        private readonly Label _subtitle = UiKit.Label("", Theme.Body, Theme.Muted);
        private readonly Card _activity = new Card { Title = "Actividad" };
        private readonly RowList _log = new RowList { EmptyText = "Aquí aparecerá lo que va haciendo el launcher." };
        private readonly PillButton _logAll = new PillButton { Text = "Todo", Style = PillStyle.Solid, AutoSize = true };
        private readonly PillButton _logErrors = new PillButton { Text = "Errores", AutoSize = true };
        private readonly PillButton _logOpen = new PillButton { Text = "Abrir registro", Style = PillStyle.Link, AutoSize = true };

        private readonly ServerHeader _serverHeader = new ServerHeader();
        private readonly ServerCard _serverCard = new ServerCard();
        private readonly Label _playingTitle = UiKit.Label("Jugando ahora", Theme.SmallSemi, Theme.Muted);
        private readonly RowList _playerList = new RowList();
        private readonly AccountFooter _footer = new AccountFooter { Dock = DockStyle.Bottom };

        private readonly Label _modsTitle = UiKit.Label("Mods", Theme.PageTitle, Theme.Washi);
        private readonly Label _modsSummary = UiKit.Label("", Theme.Body, Theme.Muted);
        private readonly IconButton _modsFolder = new IconButton { Text = "Abrir la carpeta de mods", IconKind = "folder" };
        private readonly Card _modsCard = new Card();
        private readonly RowList _modList = new RowList { EmptyText = "Todavía no hay mods instalados. Pulsa «Jugar» o «Solo preparar» para descargar el pack de Johto." };

        private readonly Label _settingsTitle = UiKit.Label("Ajustes", Theme.PageTitle, Theme.Washi);
        private readonly Card _serverSettings = new Card { Title = "Servidor de Minecraft", Fill = Theme.Lacquer };
        private readonly Card _gameSettings = new Card { Title = "Juego", Fill = Theme.Lacquer };
        private readonly Card _packSettings = new Card { Title = "Origen del pack (lo indica el administrador)", Fill = Theme.Lacquer };
        private readonly Label _memory = UiKit.Label("", Theme.BodySemi, Theme.Washi);
        private readonly Label _gameDir = UiKit.Label("", Theme.PathSmall, Theme.Muted);

        private readonly System.Windows.Forms.Timer _logTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        private readonly System.Windows.Forms.Timer _serverTimer = new System.Windows.Forms.Timer { Interval = 60000 };
        private List<string[]> _logLines = new List<string[]>();
        private List<string[]> _logShown = new List<string[]>();
        private bool _logOnlyErrors;
        private long _logStamp = -1;
        private List<FileInfo> _mods = new List<FileInfo>();
        private List<string> _playerRows = new List<string>();
        private int _playersExtra;

        private CancellationTokenSource _work;
        private int _statusSeq;

        public MainForm(LauncherService service)
        {
            _service = service;
            _title.Name = "estadoTitulo";
            _detail.Name = "estadoDetalle";
            _progressText.Name = "progresoTexto";
            _message.Name = "mensaje";
            _account.Name = "cuenta";
            _addressKind.Name = "tipoDireccion";
            _serverStatus.Name = "estadoServidor";
            _urlStatus.Name = "estadoUrl";
            _info.Name = "info";

            Text = "Johto · Launcher";
            Font = Theme.Body;
            ForeColor = Theme.Washi;
            BackColor = Theme.Sumi;
            FormBorderStyle = FormBorderStyle.Sizable;
            AutoScaleMode = AutoScaleMode.None;
            StartPosition = FormStartPosition.CenterScreen;
            DoubleBuffered = true;
            var area = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(D(1100), area.Width - D(16)), Math.Min(D(650), area.Height - D(48)));
            MinimumSize = new Size(Math.Min(D(940), area.Width), Math.Min(D(600), area.Height));
            if (Environment.GetEnvironmentVariable("JOHTO_LAUNCHER_MINIMIZED") == "1") WindowState = FormWindowState.Minimized;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            BuildLayout();
            Wire();
            ShowAddress();
            ShowManifestUrl();
            ShowAccount();
            ShowLocalState();
            ShowPage(0);
        }

        private static FlowLayoutPanel Flow(FlowDirection dir) => new FlowLayoutPanel
        {
            FlowDirection = dir, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false,
            BackColor = Color.Transparent, Margin = Padding.Empty, Padding = Padding.Empty
        };

        // ---------------- Disposición ----------------

        private void BuildLayout()
        {
            var body = new Panel { Dock = DockStyle.Fill, BackColor = Theme.Sumi };
            Controls.Add(body);
            _sidebar.Dock = DockStyle.Left;
            _sidebar.Width = D(60);
            Controls.Add(_sidebar);

            body.Controls.Add(_pages);
            _column.Dock = DockStyle.Right;
            _column.Width = D(280);
            body.Controls.Add(_column);
            _topBar.Height = D(34);
            _topBar.Version = "v" + LauncherService.Version;
            body.Controls.Add(_topBar);

            _pages.Controls.Add(_settingsPage);
            _pages.Controls.Add(_modsPage);
            _pages.Controls.Add(_home);

            BuildSidebar();
            BuildHome();
            BuildMods();
            BuildSettings();
            BuildColumn();
        }

        private void BuildSidebar()
        {
            var logo = new LogoMark { Bounds = new Rectangle(D(9), D(10), D(42), D(42)) };
            _sidebar.Controls.Add(logo);
            string[,] items = { { "home", "Inicio" }, { "mods", "Mods" }, { "gear", "Ajustes" } };
            for (int i = 0; i < items.GetLength(0); i++)
            {
                var b = new NavButton { Name = "pagina" + items[i, 1], IconKind = items[i, 0], Text = items[i, 1], Bounds = new Rectangle(0, D(76 + i * 50), D(60), D(46)) };
                int page = i;
                b.Click += (s, e) => ShowPage(page);
                _nav.Add(b);
                _sidebar.Controls.Add(b);
            }
            var folder = new NavButton { IconKind = "folder", Text = "Abrir carpeta del juego", Anchor = AnchorStyles.Left | AnchorStyles.Bottom };
            folder.Bounds = new Rectangle(0, _sidebar.Height - D(58), D(60), D(46));
            folder.Click += (s, e) => OpenGameFolder();
            _sidebar.Controls.Add(folder);
            _sidebar.Layout += (s, e) => folder.Top = _sidebar.ClientSize.Height - D(58);
        }

        private void BuildHome()
        {
            var welcomeRow = Flow(FlowDirection.LeftToRight);
            welcomeRow.Controls.Add(_welcome);
            _hero.Controls.Add(welcomeRow);
            _subtitle.Margin = new Padding(D(2), D(2), 0, D(14));
            _hero.Controls.Add(_subtitle);
            _title.Margin = new Padding(0, 0, 0, D(4));
            _hero.Controls.Add(_title);
            _hero.Controls.Add(_detail);
            _main.Size = new Size(D(420), D(108));
            _main.Margin = new Padding(D(-8), D(10), 0, 0);
            _hero.Controls.Add(_main);
            var links = Flow(FlowDirection.LeftToRight);
            _prepare.Margin = new Padding(0, 0, D(6), 0);
            links.Controls.Add(_prepare);
            links.Controls.Add(_cancel);
            _hero.Controls.Add(links);
            _hero.Location = new Point(D(40), D(26));
            _home.Controls.Add(_hero);

            _activity.Controls.Add(_progress);
            _activity.Controls.Add(_progressText);
            _activity.Controls.Add(_message);
            _activity.Controls.Add(_log);
            _activity.Controls.Add(_logAll);
            _activity.Controls.Add(_logErrors);
            _activity.Controls.Add(_logOpen);
            _log.RowHeight = D(20);
            _log.DrawRow = DrawLogRow;
            _home.Controls.Add(_activity);
            _home.Layout += (s, e) => LayoutHome();
            _activity.Layout += (s, e) => LayoutActivity();
        }

        private void LayoutHome()
        {
            int w = _home.ClientSize.Width, h = _home.ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            int textWidth = Math.Min(D(520), w - D(80));
            _detail.MaximumSize = new Size(textWidth, 0);
            _subtitle.MaximumSize = new Size(textWidth, 0);
            _title.MaximumSize = new Size(textWidth, 0);
            _main.Width = Math.Min(D(420), w - D(64));
            int top = _hero.Bottom + D(16);
            int height = Math.Max(D(150), h - top - D(22));
            _activity.Bounds = new Rectangle(D(40), Math.Min(top, h - height - D(22)), w - D(80), height);
        }

        private void LayoutActivity()
        {
            int w = _activity.ClientSize.Width, pad = D(18);
            int x = w - pad;
            foreach (var b in new Control[] { _logOpen, _logErrors, _logAll })
            {
                b.Size = b.GetPreferredSize(Size.Empty);
                x -= b.Width;
                b.Location = new Point(x, D(10));
                x -= D(6);
            }
            int y = D(46);
            if (_progress.Visible)
            {
                _progress.Bounds = new Rectangle(pad, y, w - pad * 2, D(10));
                y += D(18);
            }
            foreach (var l in new[] { _progressText, _message })
            {
                l.MaximumSize = new Size(w - pad * 2, 0);
                l.Location = new Point(pad, y);
                if (!string.IsNullOrEmpty(l.Text)) y += l.Height + D(6);
            }
            y += D(2);
            _log.Bounds = new Rectangle(pad, y, w - pad * 2 + D(8), Math.Max(D(20), _activity.ClientSize.Height - y - D(10)));
            _log.BringToFront();
        }

        private void BuildMods()
        {
            _modsTitle.Location = new Point(D(40), D(24));
            _modsSummary.Location = new Point(D(42), D(64));
            _modsFolder.Size = new Size(D(34), D(34));
            _modsCard.Controls.Add(_modList);
            _modList.RowHeight = D(52);
            _modList.DrawRow = DrawModRow;
            _modsPage.Controls.AddRange(new Control[] { _modsTitle, _modsSummary, _modsFolder, _modsCard });
            _modsFolder.Click += (s, e) => Try(() =>
            {
                var dir = Path.Combine(_service.Paths.GameDir, "mods");
                Directory.CreateDirectory(dir);
                Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
            });
            _modsPage.Layout += (s, e) =>
            {
                int w = _modsPage.ClientSize.Width, h = _modsPage.ClientSize.Height;
                _modsFolder.Location = new Point(w - D(40) - _modsFolder.Width, D(30));
                _modsCard.Bounds = new Rectangle(D(40), D(96), w - D(80), Math.Max(D(100), h - D(96) - D(24)));
                _modList.Bounds = new Rectangle(D(10), D(8), _modsCard.Width - D(14), _modsCard.Height - D(16));
            };
        }

        private void BuildSettings()
        {
            _settingsTitle.Location = new Point(D(40), D(24));
            _settingsPage.Controls.Add(_settingsTitle);

            // Servidor de Minecraft
            var s = CardFlow(_serverSettings);
            s.Controls.Add(UiKit.Label("Dirección (equipo:puerto)", Theme.Small, Theme.Muted));
            _address.Width = D(230);
            _address.Margin = new Padding(0, D(4), 0, D(4));
            s.Controls.Add(_address);
            _addressKind.Margin = new Padding(0, 0, 0, D(8));
            s.Controls.Add(_addressKind);
            var row = Flow(FlowDirection.LeftToRight);
            _save.Margin = new Padding(0, 0, D(8), 0);
            row.Controls.Add(_save);
            row.Controls.Add(_reset);
            row.Margin = new Padding(0, 0, 0, D(12));
            s.Controls.Add(row);
            _join.Size = new Size(D(300), D(44));
            s.Controls.Add(_join);

            // Juego
            var g = CardFlow(_gameSettings);
            g.Controls.Add(UiKit.Label("Memoria para Minecraft", Theme.Small, Theme.Muted));
            _memory.Margin = new Padding(0, D(2), 0, D(12));
            g.Controls.Add(_memory);
            g.Controls.Add(UiKit.Label("Carpeta del juego", Theme.Small, Theme.Muted));
            _gameDir.Margin = new Padding(0, D(2), 0, D(8));
            g.Controls.Add(_gameDir);
            g.Controls.Add(_openFolder);

            // Origen del pack
            var p = CardFlow(_packSettings);
            var prow = Flow(FlowDirection.LeftToRight);
            _manifestUrl.Width = D(380);
            _manifestUrl.Margin = new Padding(0, D(3), D(8), 0);
            _saveUrl.Margin = new Padding(0, 0, D(8), 0);
            prow.Controls.AddRange(new Control[] { _manifestUrl, _saveUrl, _resetUrl });
            p.Controls.Add(prow);
            _urlStatus.Margin = new Padding(0, D(8), 0, 0);
            p.Controls.Add(_urlStatus);

            _settingsPage.Controls.AddRange(new Control[] { _serverSettings, _gameSettings, _packSettings, _info });
            _settingsPage.Layout += (o, e) => LayoutSettings();
        }

        private static FlowLayoutPanel CardFlow(Card card)
        {
            var f = Flow(FlowDirection.TopDown);
            f.Location = new Point(D(18), D(46));
            card.Controls.Add(f);
            return f;
        }

        private void LayoutSettings()
        {
            int w = _settingsPage.ClientSize.Width;
            if (w <= 0) return;
            int x = D(40), gap = D(16), colW = (w - D(80) - gap) / 2;
            var sFlow = (FlowLayoutPanel)_serverSettings.Controls[0];
            var gFlow = (FlowLayoutPanel)_gameSettings.Controls[0];
            var pFlow = (FlowLayoutPanel)_packSettings.Controls[0];
            int inner = colW - D(36);
            _addressKind.MaximumSize = new Size(inner, 0);
            _join.Width = inner;
            _gameDir.MaximumSize = new Size(inner, 0);
            _memory.MaximumSize = new Size(inner, 0);
            _urlStatus.MaximumSize = new Size(w - D(80) - D(36), 0);
            _manifestUrl.Width = Math.Max(D(200), Math.Min(D(420), w - D(80) - D(36) - _saveUrl.Width - _resetUrl.Width - D(24)));
            int top = D(76);
            int h1 = Math.Max(sFlow.Bottom, gFlow.Bottom) + D(16);
            _serverSettings.Bounds = new Rectangle(x, top, colW, h1);
            _gameSettings.Bounds = new Rectangle(x + colW + gap, top, colW, h1);
            _packSettings.Bounds = new Rectangle(x, top + h1 + gap, w - D(80), pFlow.Bottom + D(16));
            _info.MaximumSize = new Size(w - D(80), 0);
            _info.Location = new Point(x + D(2), _packSettings.Bottom + D(14));
        }

        private void BuildColumn()
        {
            _column.Controls.Add(_playerList);
            _column.Controls.Add(_playingTitle);
            _column.Controls.Add(_serverCard);
            _column.Controls.Add(_serverHeader);
            _column.Controls.Add(_footer);

            _copy.Size = new Size(D(30), D(30));
            _checkServer.Size = new Size(D(28), D(28));
            _serverCard.Controls.Add(_copy);
            _serverCard.Controls.Add(_checkServer);
            _serverCard.Controls.Add(_serverStatus);

            _playerList.RowHeight = D(46);
            _playerList.DrawRow = DrawPlayerRow;

            _footer.Controls.Add(_account);
            _footer.Controls.Add(_login);
            _footer.Controls.Add(_logout);
            _footer.Layout += (s, e) => LayoutFooter();
            _column.Layout += (s, e) => LayoutColumn();
        }

        private void LayoutColumn()
        {
            int w = _column.ClientSize.Width, pad = D(16);
            _serverHeader.Bounds = new Rectangle(pad + D(4), D(12), w - pad * 2 - D(4), D(32));
            int cw = w - pad * 2, p = D(14);
            _copy.Location = new Point(cw - p - _copy.Width, D(20));
            int y = _serverCard.HasMotd ? D(118) : D(72);
            _serverCard.PlayersY = y;
            _checkServer.Location = new Point(cw - p - _checkServer.Width, y - D(2));
            _serverStatus.MaximumSize = new Size(cw - p * 2, 0);
            _serverStatus.Location = new Point(p, y + D(46));
            _serverCard.Bounds = new Rectangle(pad, D(52), cw, _serverStatus.Bottom + D(12));
            _playingTitle.Location = new Point(pad + D(4), _serverCard.Bottom + D(18));
            int listTop = _playingTitle.Bottom + D(8);
            _playerList.Bounds = new Rectangle(pad, listTop, w - pad - D(8), Math.Max(D(40), _footer.Top - listTop - D(8)));
            _serverCard.Invalidate();
        }

        private void LayoutFooter()
        {
            int x = D(66), w = _footer.ClientSize.Width - x - D(14);
            _account.MaximumSize = new Size(w, 0);
            _account.Location = new Point(x, D(14));
            int bx = x - D(4), by = _account.Bottom + D(4);
            foreach (var b in new Control[] { _login, _logout })
            {
                if (!b.Visible) continue;
                b.Size = b.GetPreferredSize(Size.Empty);
                if (bx + b.Width > _footer.ClientSize.Width - D(8) && bx > x) { bx = x - D(4); by += b.Height; }
                b.Location = new Point(bx, by);
                bx += b.Width + D(4);
            }
            int bottom = Math.Max(D(66), (_login.Visible || _logout.Visible ? by + _login.Height : _account.Bottom) + D(12));
            if (_footer.Height != bottom) _footer.Height = bottom;
        }

        private void ShowPage(int index)
        {
            var pages = new Control[] { _home, _modsPage, _settingsPage };
            pages[index].BringToFront();
            for (int i = 0; i < _nav.Count; i++) _nav[i].Active = i == index;
            if (index == 1) LoadMods();
        }

        // ---------------- Eventos ----------------

        private void Wire()
        {
            Load += (s, e) => { ActiveControl = _main; _ = CheckServerAsync(); ReadLog(); };
            FormClosing += (s, e) => _work?.Cancel();
            _main.Click += async (s, e) => await RunAsync(play: true);
            _prepare.Click += async (s, e) => await RunAsync(play: false);
            _cancel.Click += (s, e) => { _work?.Cancel(); _cancel.Enabled = false; _progressText.Text = "Cancelando…"; };
            _openFolder.Click += (s, e) => OpenGameFolder();
            _login.Click += async (s, e) => await LoginAsync();
            _logout.Click += (s, e) => { _service.Logout(); ShowAccount(); Info("Sesión cerrada en este equipo."); };

            _copy.Click += (s, e) => Try(() =>
            {
                Clipboard.SetText(_service.ServerAddressText);
                _addressKind.ForeColor = Theme.Washi;
                _addressKind.Text = $"({LauncherService.AddressLabel(_service.ServerAddressText)}) · copiada";
            });
            _save.Click += (s, e) => SaveAddress();
            _address.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveAddress(); } };
            _address.TextChanged += (s, e) =>
            {
                if (ServerAddress.Normalize(_address.Text) != _service.ServerAddressText) { _addressKind.ForeColor = Theme.Faint; _addressKind.Text = "sin guardar"; }
                else ShowAddressKind();
            };
            _reset.Click += (s, e) => { _service.ResetServerAddress(); ShowAddress(); _ = CheckServerAsync(); };
            _join.CheckedChanged += (s, e) => { if (_join.Checked != _service.JoinDirectly) _service.JoinDirectly = _join.Checked; };
            _checkServer.Click += async (s, e) => await CheckServerAsync();

            _saveUrl.Click += (s, e) => SaveManifestUrl();
            _manifestUrl.KeyDown += (s, e) => { if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; SaveManifestUrl(); } };
            _manifestUrl.TextChanged += (s, e) =>
            {
                if (_manifestUrl.Text.Trim() != _service.ManifestUrlText) { _urlStatus.ForeColor = Theme.Faint; _urlStatus.Text = "sin guardar"; }
            };
            _resetUrl.Click += (s, e) => { _service.ResetManifestUrl(); ShowManifestUrl(); };

            // Cambios de texto que alteran la altura: recolocar.
            foreach (var l in new Control[] { _progressText, _message }) l.TextChanged += (s, e) => _activity.PerformLayout();
            foreach (var l in new Control[] { _title, _detail }) l.TextChanged += (s, e) => _home.PerformLayout();
            _serverStatus.TextChanged += (s, e) => _column.PerformLayout();
            _account.TextChanged += (s, e) => _footer.PerformLayout();
            foreach (var l in new Control[] { _addressKind, _urlStatus }) l.TextChanged += (s, e) => _settingsPage.PerformLayout();

            _logAll.Click += (s, e) => SetLogFilter(false);
            _logErrors.Click += (s, e) => SetLogFilter(true);
            _logOpen.Click += (s, e) => Try(() => { if (File.Exists(_service.LogFile)) Process.Start(new ProcessStartInfo(_service.LogFile) { UseShellExecute = true }); });
            _logTimer.Tick += (s, e) => ReadLog();
            _logTimer.Start();
            _serverTimer.Tick += (s, e) => { if (WindowState != FormWindowState.Minimized && _checkServer.Enabled) _ = CheckServerAsync(); };
            _serverTimer.Start();
        }

        private void OpenGameFolder() => Try(() =>
        {
            Directory.CreateDirectory(_service.Paths.GameDir);
            Process.Start(new ProcessStartInfo(_service.Paths.GameDir) { UseShellExecute = true });
        });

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
            _title.ForeColor = Theme.Washi;
            if (!_service.LoginConfigured)
                _detail.Text += "\nAviso: el inicio de sesión aún no está disponible en esta copia del launcher (falta el identificador de aplicación de Johto). Puedes preparar el pack; para entrar en el servidor hará falta.";
            var shortRelease = release == null ? "ninguno" : release.Substring(0, Math.Min(12, release.Length));
            _info.Text = $"Versión {LauncherService.Version} · Pack instalado: {shortRelease}\n"
                       + $"Carpeta del juego: {_service.Paths.GameDir}\nMinecraft y Java: {_service.Paths.MinecraftDir}";
            _subtitle.Text = $"Servidor {_service.ServerAddressText} · Pack {(release == null ? "sin instalar" : shortRelease.Substring(0, Math.Min(8, shortRelease.Length)))} · Fabric 1.21.1";
            _memory.Text = $"{_service.MemoryMb / 1024.0:0.#} GB · ajustada automáticamente a tu PC";
            _gameDir.Text = _service.Paths.GameDir;
            AccessibleDescription = complete ? "instalado" : release != null ? "incompleto" : "nuevo";
        }

        private void ShowAccount()
        {
            var acc = _service.Account;
            _welcome.Text = acc != null ? $"Bienvenido, {acc.Name}" : "Bienvenido a Johto";
            _footer.PlayerName = acc?.Name;
            _footer.Invalidate();
            if (!_service.LoginConfigured)
            {
                _account.ForeColor = Warn;
                _account.Text = "Inicio de sesión bloqueado: falta el identificador de aplicación de Azure registrado para Johto "
                              + "(MicrosoftClientId en «Johto Launcher.exe.config»). Pídeselo al administrador.";
                _login.Visible = false;
                _logout.Visible = acc != null;
                _footer.PerformLayout();
                return;
            }
            _login.Visible = true;
            _account.ForeColor = acc != null ? Theme.Washi : Theme.Muted;
            _account.Text = acc != null
                ? $"Jugador: {acc.Name} (sesión guardada de forma protegida en este equipo)"
                : "Sin iniciar sesión. Al pulsar Jugar se abrirá el navegador para entrar con tu cuenta de Microsoft.";
            _login.Text = acc != null ? "Cambiar de cuenta" : "Iniciar sesión con Microsoft";
            _logout.Visible = acc != null;
            _footer.PerformLayout();
        }

        private void SetBusy(bool busy)
        {
            _main.Enabled = _prepare.Enabled = _login.Enabled = _saveUrl.Enabled = _resetUrl.Enabled = !busy;
            _cancel.Enabled = busy;
            _progress.Visible = busy;
            if (busy) { _progress.Style = ProgressBarStyle.Marquee; _progressText.Text = ""; }
            _activity.PerformLayout();
        }

        private void OnProgress(LauncherProgress p)
        {
            if (p.Total > 0)
            {
                _progress.Style = ProgressBarStyle.Continuous;
                _progress.Value = (int)Math.Max(0, Math.Min(1000, p.Done * 1000 / p.Total));
                _progressText.Text = p.Total >= 1048576 ? $"{p.Stage} {Mb(p.Done)} de {Mb(p.Total)} · {p.Done * 100 / p.Total} %" : p.Stage;
            }
            else
            {
                _progress.Style = ProgressBarStyle.Marquee;
                _progressText.Text = p.Stage;
            }
            _progress.Invalidate();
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
                ReadLog();
                LoadMods();
            }
        }

        private static string Summary(PrepareResult p)
        {
            var parts = new List<string>();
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
            _serverCard.Address = _service.ServerAddressText;
            _serverCard.Invalidate();
            ShowAddressKind();
        }

        private void ShowAddressKind()
        {
            _addressKind.ForeColor = Theme.Muted;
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
            _urlStatus.ForeColor = Theme.Muted;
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
            _serverStatus.ForeColor = Theme.Faint;
            _serverStatus.Text = $"Consultando {text}…";
            _checkServer.Enabled = false;
            _serverHeader.Checking = true;
            _serverHeader.Invalidate();
            var playersTask = ServerPlayers.QueryAsync(addr.Host, addr.Port);
            var status = await Task.Run(() => ServerStatusProbe.QueryAsync(addr, 3000));
            var players = status.Responded ? await playersTask : null;
            if (seq != _statusSeq) return;
            _checkServer.Enabled = true;
            _serverStatus.ForeColor = status.Responded ? Theme.Muted : Warn;
            _serverStatus.Text = status.Message;
            _serverHeader.Checking = false;
            _serverHeader.Status = status;
            _serverHeader.Invalidate();
            _serverCard.Status = status;
            _serverCard.Players = players;
            _topBar.Online = status.Responded ? status.Online : (int?)null;
            _topBar.Invalidate();
            _playerRows = players?.Names ?? new List<string>();
            _playersExtra = status.Responded ? Math.Max(0, status.Online - _playerRows.Count) : 0;
            _playerList.EmptyText = !status.Responded ? "Sin conexión con el servidor."
                : status.Online == 0 ? "No hay nadie conectado ahora mismo."
                : "El servidor no comparte los nombres de los jugadores.";
            _playerList.SetCount(_playerRows.Count + (_playersExtra > 0 && _playerRows.Count > 0 ? 1 : 0));
            _column.PerformLayout();
        }

        // ---------------- Listas pintadas ----------------

        private void DrawPlayerRow(Graphics g, int i, Rectangle r)
        {
            if (i >= _playerRows.Count)
            {
                TextRenderer.DrawText(g, $"y {_playersExtra} más", Theme.Small, new Rectangle(r.X + D(4), r.Y, r.Width, r.Height), Theme.Muted, TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
                return;
            }
            var name = _playerRows[i];
            float sz = Theme.F(32);
            using (var f = Theme.Font(11f, true)) JohtoArt.Seal(g, new RectangleF(r.X + D(4), r.Y + (r.Height - sz) / 2, sz, sz), name, f);
            int x = r.X + D(46);
            TextRenderer.DrawText(g, name, Theme.BodySemi, new Rectangle(x, r.Y + D(5), r.Width - D(50), D(20)), Theme.Washi, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, "En el servidor", Theme.Small, new Point(x, r.Y + D(24)), Theme.Ok, TextFormatFlags.NoPadding);
        }

        private void LoadMods()
        {
            try
            {
                var dir = new DirectoryInfo(Path.Combine(_service.Paths.GameDir, "mods"));
                _mods = dir.Exists ? dir.GetFiles("*.jar").OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase).ToList() : new List<FileInfo>();
            }
            catch (Exception) { _mods = new List<FileInfo>(); }
            long total = _mods.Sum(f => f.Length);
            _modsSummary.Text = _mods.Count == 0 ? "Los mods del pack de Johto, tal y como están en este equipo."
                : $"{_mods.Count} mods instalados · {Mb(total)} · los gestiona el pack de Johto";
            _modList.SetCount(_mods.Count);
        }

        private void DrawModRow(Graphics g, int i, Rectangle r)
        {
            var f = _mods[i];
            var name = Path.GetFileNameWithoutExtension(f.Name);
            string version = "";
            int cut = name.IndexOfAny("0123456789".ToCharArray());
            while (cut > 0 && cut < name.Length && name[cut - 1] != '-' && name[cut - 1] != '_' && name[cut - 1] != '+') cut = name.IndexOfAny("0123456789".ToCharArray(), cut + 1);
            if (cut > 1) { version = name.Substring(cut); name = name.Substring(0, cut - 1); }
            name = name.Replace('-', ' ').Replace('_', ' ');
            if (i > 0) using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, r.X + D(8), r.Y, r.Right - D(8), r.Y);
            float sz = Theme.F(34);
            using (var font = Theme.Font(11f, true)) JohtoArt.Seal(g, new RectangleF(r.X + D(10), r.Y + (r.Height - sz) / 2, sz, sz), name, font);
            int x = r.X + D(58);
            var right = $"{(version.Length > 0 ? version + " · " : "")}{f.Length / 1048576.0:0.00} MB";
            var rightSize = TextRenderer.MeasureText(right, Theme.Small, Size.Empty, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, right, Theme.Small, new Point(r.Right - D(14) - rightSize.Width, r.Y + (r.Height - rightSize.Height) / 2), Theme.Muted, TextFormatFlags.NoPadding);
            TextRenderer.DrawText(g, name, Theme.BodySemi, new Rectangle(x, r.Y + D(8), r.Width - x - rightSize.Width - D(30), D(20)), Theme.Washi, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, f.Name, Theme.Small, new Rectangle(x, r.Y + D(28), r.Width - x - rightSize.Width - D(30), D(18)), Theme.Faint, TextFormatFlags.NoPadding | TextFormatFlags.EndEllipsis);
        }

        private void SetLogFilter(bool onlyErrors)
        {
            _logOnlyErrors = onlyErrors;
            _logAll.Style = onlyErrors ? PillStyle.Outline : PillStyle.Solid;
            _logErrors.Style = onlyErrors ? PillStyle.Solid : PillStyle.Outline;
            _logAll.Invalidate();
            _logErrors.Invalidate();
            ApplyLogFilter();
            _log.ScrollToEnd();
        }

        private static bool IsError(string text) =>
            text.IndexOf("error", StringComparison.OrdinalIgnoreCase) >= 0 || text.IndexOf("fall", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("No se ", StringComparison.Ordinal) >= 0 || text.IndexOf("Bloqueado", StringComparison.Ordinal) >= 0;

        private void ApplyLogFilter()
        {
            _logShown = _logOnlyErrors ? _logLines.Where(l => IsError(l[1])).ToList() : _logLines;
            _log.EmptyText = _logOnlyErrors ? "Sin errores. ¡Todo en orden!" : "Aquí aparecerá lo que va haciendo el launcher.";
            _log.SetCount(_logShown.Count, scrollToEnd: true);
        }

        private void ReadLog()
        {
            try
            {
                var fi = new FileInfo(_service.LogFile);
                long stamp = fi.Exists ? fi.Length ^ fi.LastWriteTimeUtc.Ticks : 0;
                if (stamp == _logStamp) return;
                _logStamp = stamp;
                var lines = new List<string[]>();
                if (fi.Exists)
                    using (var fs = new FileStream(fi.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        const int tail = 96 * 1024;
                        if (fs.Length > tail) fs.Seek(-tail, SeekOrigin.End);
                        using (var reader = new StreamReader(fs, Encoding.UTF8))
                        {
                            if (fs.Position > 0) reader.ReadLine();
                            string line;
                            while ((line = reader.ReadLine()) != null)
                            {
                                if (line.Length == 0) continue;
                                bool stamped = line.Length > 21 && line[4] == '-' && line[13] == ':';
                                if (stamped) lines.Add(new[] { line.Substring(11, 8), line.Substring(21).Trim() });
                            }
                        }
                    }
                _logLines = lines.Count > 400 ? lines.GetRange(lines.Count - 400, 400) : lines;
                bool first = _logShown.Count == 0;
                ApplyLogFilter();
                if (first) _log.ScrollToEnd();
            }
            catch (Exception) { }
        }

        private void DrawLogRow(Graphics g, int i, Rectangle r)
        {
            var l = _logShown[i];
            var flags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter;
            int tw = TextRenderer.MeasureText("00:00:00", Theme.Mono, Size.Empty, TextFormatFlags.NoPadding).Width + D(12);
            TextRenderer.DrawText(g, l[0], Theme.Mono, new Rectangle(r.X, r.Y, tw, r.Height), Theme.Faint, flags);
            TextRenderer.DrawText(g, l[1], Theme.Mono, new Rectangle(r.X + tw, r.Y, r.Width - tw, r.Height), IsError(l[1]) ? Theme.Bad : Color.FromArgb(230, 211, 184), flags);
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

        protected override void Dispose(bool disposing)
        {
            if (disposing) { _logTimer.Dispose(); _serverTimer.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
