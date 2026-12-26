using System.Drawing;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Forms;

namespace BiggerLauncher;

public sealed class MainForm : Form
{
    private static readonly HttpClient Http = CreateHttpClient();

    // Dark theme palette (no white/light backgrounds).
    private static readonly Color Bg = Color.FromArgb(30, 36, 48);
    private static readonly Color HeaderBg = Color.FromArgb(17, 24, 39);
    private static readonly Color CardBg = Color.FromArgb(36, 44, 58);
    private static readonly Color Border = Color.FromArgb(55, 65, 81);
    private static readonly Color TextPrimary = Color.FromArgb(229, 231, 235);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
    private static readonly Color AccentGreen = Color.FromArgb(22, 163, 74);
    private static readonly Color LogInfo = Color.FromArgb(191, 219, 254);
    private static readonly Color LogSuccess = Color.FromArgb(74, 222, 128);
    private static readonly Color LogWarning = Color.FromArgb(251, 191, 36);
    private static readonly Color LogError = Color.FromArgb(248, 113, 113);

    private readonly string _rootDir;
    private readonly string _settingsPath;
    private readonly ScriptUpdater _updater;
    private readonly SelfUpdater _selfUpdater;
    private CancellationTokenSource? _cts;
    private LauncherUpdate? _pendingLauncherUpdate;
    private bool _busy;

    private readonly CheckBox chkLua = new() { Text = "Lua Scripts", Checked = true, AutoSize = true };
    private readonly CheckBox chkMeshes = new() { Text = "Nav Meshes", Checked = true, AutoSize = true };
    private readonly Label lblLuaTarget = new() { AutoSize = true };
    private readonly Label lblMeshTarget = new() { AutoSize = true };
    private readonly Button btnUpdate = new() { Text = "Update Now", FlatStyle = FlatStyle.Flat };
    private readonly Button btnCancel = new() { Text = "Cancel", Enabled = false, FlatStyle = FlatStyle.Flat };
    private readonly Button btnCheckLauncher = new() { Text = "Check for Launcher Update", FlatStyle = FlatStyle.Flat };
    private readonly LinkLabel lnkUpdate = new() { AutoSize = true, Visible = false };
    private readonly Label lblStatus = new() { AutoSize = false, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    private readonly ProgressBar pb = new() { Dock = DockStyle.Top, Height = 16, Style = ProgressBarStyle.Continuous };
    private readonly RichTextBox rtbLog = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        BorderStyle = BorderStyle.FixedSingle,
        Font = new Font("Consolas", 9f),
        ScrollBars = RichTextBoxScrollBars.Vertical,
        WordWrap = true,
    };

    public MainForm()
    {
        _rootDir = Path.GetDirectoryName(Environment.ProcessPath ?? "") ?? Application.StartupPath;
        _settingsPath = Path.Combine(_rootDir, "launcher_settings.json");
        _updater = new ScriptUpdater(Http);
        _selfUpdater = new SelfUpdater(Http);

        AutoScaleMode = AutoScaleMode.Dpi;
        Text = $"Bigger Launcher v{SelfUpdater.CurrentVersion.ToString(3)}";
        ClientSize = new Size(760, 540);
        MinimumSize = new Size(620, 460);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Bg;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        BuildUI();
        LoadSettings();
        UpdateStatus();

        lblLuaTarget.Text = "-> .\\lua";
        lblMeshTarget.Text = "-> .\\resources\\MQ2Nav";

        Log($"Bigger Launcher v{SelfUpdater.CurrentVersion.ToString(3)} ready.", LogLevel.Info);
        Log($"Install folder: {_rootDir}", LogLevel.Info);
        if (!Directory.Exists(ScriptUpdater.LuaDir(_rootDir)))
            Log($"Missing folder: {ScriptUpdater.LuaDir(_rootDir)}", LogLevel.Warning);
        if (!Directory.Exists(ScriptUpdater.MeshesDir(_rootDir)))
            Log($"Missing folder: {ScriptUpdater.MeshesDir(_rootDir)}", LogLevel.Warning);

        Shown += async (_, _) => await CheckLauncherUpdateAsync(auto: true, prompt: true);
        FormClosing += (_, _) => _cts?.Cancel();
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        try
        {
            int dark = 1;
            DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); // DWMWA_USE_IMMERSIVE_DARK_MODE
        }
        catch { /* older Windows: ignore */ }
    }

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("BiggerLauncher/1.0 (PrestigeCodeWorldwide)");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    private void BuildUI()
    {
        // Header: auto-sized rows/columns so nothing can be clipped or overlap at 150%/200% DPI.
        var header = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = HeaderBg,
            Padding = new Padding(20, 12, 16, 12),
            Margin = Padding.Empty,
        };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        header.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        var title = new Label
        {
            Text = "Bigger Launcher",
            Font = new Font("Segoe UI", 16f, FontStyle.Bold),
            ForeColor = TextPrimary,
            BackColor = HeaderBg,
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 4),
        };
        header.Controls.Add(title, 0, 0);

        var subtitle = new Label
        {
            Text = "Update Lua scripts and MQ2Nav meshes from PrestigeCodeWorldwide",
            ForeColor = TextMuted,
            BackColor = HeaderBg,
            AutoSize = false,
            AutoEllipsis = true,
            Dock = DockStyle.Fill,
        };
        header.SetColumnSpan(subtitle, 2);
        header.Controls.Add(subtitle, 0, 1);

        var headerButtons = new TableLayoutPanel
        {
            AutoSize = true,
            ColumnCount = 1,
            RowCount = 2,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
            BackColor = HeaderBg,
            Margin = new Padding(12, 0, 0, 0),
        };
        headerButtons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        headerButtons.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        headerButtons.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        btnCheckLauncher.AutoSize = true;
        btnCheckLauncher.MinimumSize = new Size(1, 26);
        btnCheckLauncher.Padding = new Padding(8, 3, 8, 3);
        btnCheckLauncher.BackColor = Color.FromArgb(45, 58, 78);
        btnCheckLauncher.ForeColor = TextPrimary;
        btnCheckLauncher.FlatAppearance.BorderColor = Border;
        btnCheckLauncher.Margin = new Padding(0);
        btnCheckLauncher.Click += async (_, _) => await CheckLauncherUpdateAsync(auto: false, prompt: true);

        lnkUpdate.BackColor = HeaderBg;
        lnkUpdate.LinkColor = LogSuccess;
        lnkUpdate.ActiveLinkColor = Color.FromArgb(134, 239, 172);
        lnkUpdate.Margin = new Padding(0, 4, 0, 0);
        lnkUpdate.LinkClicked += async (_, _) => await ApplyLauncherUpdateAsync(ask: true);

        headerButtons.Controls.Add(btnCheckLauncher, 0, 0);
        headerButtons.Controls.Add(lnkUpdate, 0, 1);
        header.Controls.Add(headerButtons, 1, 0);

        // Options: AutoSize rows keep checkbox and target text fully visible.
        var optionsOuter = new Panel { Dock = DockStyle.Top, AutoSize = true, BackColor = Bg, Padding = new Padding(16, 12, 16, 4) };
        var options = new GroupBox
        {
            Text = "What to update",
            Dock = DockStyle.Fill,
            AutoSize = true,
            BackColor = CardBg,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold),
            Padding = new Padding(14, 10, 14, 10),
        };
        var rows = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            ColumnCount = 2,
            RowCount = 2,
            BackColor = CardBg,
            Margin = Padding.Empty,
        };
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rows.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        rows.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        chkLua.Font = new Font("Segoe UI", 11f);
        chkMeshes.Font = new Font("Segoe UI", 11f);
        chkLua.ForeColor = TextPrimary;
        chkMeshes.ForeColor = TextPrimary;
        lblLuaTarget.Font = new Font("Consolas", 9f);
        lblMeshTarget.Font = new Font("Consolas", 9f);
        lblLuaTarget.ForeColor = TextMuted;
        lblMeshTarget.ForeColor = TextMuted;
        chkLua.Margin = new Padding(0, 4, 14, 4);
        chkMeshes.Margin = new Padding(0, 4, 14, 4);
        lblLuaTarget.Margin = new Padding(0, 5, 0, 4);
        lblMeshTarget.Margin = new Padding(0, 5, 0, 4);
        chkLua.CheckedChanged += (_, _) => { OnOptionChanged(); SaveSettings(); };
        chkMeshes.CheckedChanged += (_, _) => { OnOptionChanged(); SaveSettings(); };

        rows.Controls.Add(chkLua, 0, 0);
        rows.Controls.Add(lblLuaTarget, 1, 0);
        rows.Controls.Add(chkMeshes, 0, 1);
        rows.Controls.Add(lblMeshTarget, 1, 1);
        options.Controls.Add(rows);
        optionsOuter.Controls.Add(options);

        // Actions row: auto-sized buttons + stretched status label.
        var actions = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            AutoSize = true,
            ColumnCount = 3,
            RowCount = 1,
            BackColor = Bg,
            Padding = new Padding(16, 8, 16, 8),
            Margin = Padding.Empty,
        };
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
        actions.RowStyles.Add(new RowStyle(SizeType.AutoSize));

        btnUpdate.AutoSize = true;
        btnUpdate.MinimumSize = new Size(140, 38);
        btnUpdate.Padding = new Padding(12, 6, 12, 6);
        btnUpdate.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
        btnUpdate.BackColor = AccentGreen;
        btnUpdate.ForeColor = Color.White;
        btnUpdate.FlatAppearance.BorderSize = 0;
        btnUpdate.Margin = new Padding(0, 0, 10, 0);
        btnUpdate.Click += async (_, _) => await RunUpdateAsync();

        btnCancel.AutoSize = true;
        btnCancel.MinimumSize = new Size(80, 38);
        btnCancel.Padding = new Padding(10, 6, 10, 6);
        btnCancel.BackColor = Color.FromArgb(51, 65, 85);
        btnCancel.ForeColor = TextPrimary;
        btnCancel.FlatAppearance.BorderColor = Border;
        btnCancel.Margin = new Padding(0, 0, 14, 0);
        btnCancel.Click += (_, _) => _cts?.Cancel();

        lblStatus.ForeColor = TextMuted;
        actions.Controls.Add(btnUpdate, 0, 0);
        actions.Controls.Add(btnCancel, 1, 0);
        actions.Controls.Add(lblStatus, 2, 0);

        var progressHost = new Panel { Dock = DockStyle.Top, Height = 22, BackColor = Bg, Padding = new Padding(16, 2, 16, 4) };
        pb.BackColor = CardBg;
        pb.Dock = DockStyle.Fill;
        progressHost.Controls.Add(pb);

        var logHost = new Panel { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(16, 0, 16, 14) };
        rtbLog.BackColor = HeaderBg;
        rtbLog.ForeColor = TextPrimary;
        rtbLog.BorderStyle = BorderStyle.FixedSingle;
        logHost.Controls.Add(rtbLog);

        Controls.AddRange(new Control[] { logHost, progressHost, actions, optionsOuter, header });
    }

    private void OnOptionChanged() => UpdateStatus();

    private void UpdateStatus()
    {
        bool luaOk = !chkLua.Checked || Directory.Exists(ScriptUpdater.LuaDir(_rootDir));
        bool meshOk = !chkMeshes.Checked || Directory.Exists(ScriptUpdater.MeshesDir(_rootDir));
        bool anySelected = chkLua.Checked || chkMeshes.Checked;

        btnUpdate.Enabled = !_busy && anySelected;
        btnCancel.Enabled = _busy;
        chkLua.Enabled = !_busy;
        chkMeshes.Enabled = !_busy;
        btnCheckLauncher.Enabled = !_busy;

        if (_busy) { lblStatus.Text = "Working..."; lblStatus.ForeColor = LogInfo; }
        else if (!anySelected) { lblStatus.Text = "Select at least one option."; lblStatus.ForeColor = LogWarning; }
        else if (!luaOk || !meshOk)
        {
            lblStatus.Text = "Missing target folder - see log for details.";
            lblStatus.ForeColor = LogError;
            btnUpdate.Enabled = false;
        }
        else { lblStatus.Text = "Ready to update."; lblStatus.ForeColor = TextMuted; }
    }

    private async Task RunUpdateAsync()
    {
        if (_busy) return;
        _busy = true;
        _cts = new CancellationTokenSource();
        UpdateStatus();
        rtbLog.Clear();
        pb.Value = 0;

        var options = new UpdateOptions(chkLua.Checked, chkMeshes.Checked);
        var progress = new Progress<UpdateProgress>(p =>
        {
            pb.Maximum = Math.Max(1, p.Total);
            pb.Value = Math.Min(p.Total, p.Done);
            lblStatus.Text = $"Checking {p.Done}/{p.Total}: {p.Message}";
            lblStatus.ForeColor = TextMuted;
        });

        try
        {
            if (options.LuaScripts) Log($"Lua scripts -> {ScriptUpdater.LuaDir(_rootDir)}");
            if (options.NavMeshes) Log($"Nav meshes -> {ScriptUpdater.MeshesDir(_rootDir)}");

            var result = await _updater.UpdateAsync(_rootDir, options, progress, Log, _cts.Token);
            if (result.Downloaded == 0 && result.Failed == 0)
                Log("Everything is already up to date.", LogLevel.Success);
        }
        catch (OperationCanceledException)
        {
            Log("Update cancelled.", LogLevel.Warning);
            lblStatus.Text = "Update cancelled.";
        }
        catch (Exception ex)
        {
            Log($"Update failed: {ex.Message}", LogLevel.Error);
            lblStatus.Text = "Update failed - see log.";
            lblStatus.ForeColor = LogError;
        }
        finally
        {
            _busy = false;
            _cts?.Dispose();
            _cts = null;
            UpdateStatus();
        }
    }

    private async Task CheckLauncherUpdateAsync(bool auto, bool prompt)
    {
        try
        {
            LauncherUpdate? update = await _selfUpdater.CheckAsync(CancellationToken.None);
            if (update is not null)
            {
                _pendingLauncherUpdate = update;
                lnkUpdate.Text = $"Install v{update.Version}";
                lnkUpdate.Visible = true;
                Log($"Launcher update v{update.Version} is available.", LogLevel.Info);
                if (prompt) await PromptLauncherUpdateAsync();
            }
            else
            {
                _pendingLauncherUpdate = null;
                lnkUpdate.Visible = false;
                Log($"Launcher is up to date (v{SelfUpdater.CurrentVersion.ToString(3)}).", LogLevel.Success);
            }
        }
        catch (Exception ex)
        {
            Log($"Could not check for launcher updates: {ex.Message}", auto ? LogLevel.Info : LogLevel.Error);
            if (!auto)
                MessageBox.Show(this, $"Could not check for launcher updates:\n{ex.Message}", "Launcher Update", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task PromptLauncherUpdateAsync()
    {
        if (_pendingLauncherUpdate is null || _busy) return;
        var answer = MessageBox.Show(
            this,
            $"Bigger Launcher v{_pendingLauncherUpdate.Version} is available.\nDownload and install it now? The launcher will restart automatically.",
            "Launcher Update Available",
            MessageBoxButtons.YesNo,
            MessageBoxIcon.Information);
        if (answer == DialogResult.Yes)
            await ApplyLauncherUpdateAsync(ask: false);
    }

    private async Task ApplyLauncherUpdateAsync(bool ask)
    {
        if (_pendingLauncherUpdate is null || _busy) return;
        if (ask)
        {
            var answer = MessageBox.Show(
                this,
                $"Download and install Bigger Launcher v{_pendingLauncherUpdate.Version}?\nThe launcher will restart automatically.",
                "Update Launcher",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);
            if (answer != DialogResult.Yes) return;
        }

        try
        {
            Log($"Downloading launcher v{_pendingLauncherUpdate.Version}...", LogLevel.Info);
            lblStatus.Text = "Updating launcher...";
            await _selfUpdater.ApplyAsync(_pendingLauncherUpdate, Application.ExecutablePath, CancellationToken.None);
        }
        catch (Exception ex)
        {
            Log($"Launcher update failed: {ex.Message}", LogLevel.Error);
            lblStatus.Text = "Launcher update failed.";
            MessageBox.Show(this, $"Launcher update failed:\n{ex.Message}", "Update Launcher", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void LoadSettings()
    {
        try
        {
            if (!File.Exists(_settingsPath)) return;
            var s = JsonSerializer.Deserialize<LauncherSettings>(File.ReadAllText(_settingsPath));
            if (s is null) return;
            chkLua.Checked = s.UpdateLua;
            chkMeshes.Checked = s.UpdateNavMeshes;
        }
        catch (Exception ex)
        {
            Log($"Could not load settings: {ex.Message}", LogLevel.Warning);
        }
    }

    private void SaveSettings()
    {
        try
        {
            var s = new LauncherSettings { UpdateLua = chkLua.Checked, UpdateNavMeshes = chkMeshes.Checked };
            File.WriteAllText(_settingsPath, JsonSerializer.Serialize(s));
        }
        catch { /* settings are optional */ }
    }

    private void Log(string message, LogLevel level = LogLevel.Info)
    {
        try
        {
            if (InvokeRequired) { BeginInvoke(new Action(() => Log(message, level))); return; }
            Color color = level switch
            {
                LogLevel.Success => LogSuccess,
                LogLevel.Warning => LogWarning,
                LogLevel.Error => LogError,
                _ => LogInfo,
            };
            rtbLog.SelectionStart = rtbLog.TextLength;
            rtbLog.SelectionColor = color;
            rtbLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
            rtbLog.ScrollToCaret();
        }
        catch (ObjectDisposedException) { }
    }
}
