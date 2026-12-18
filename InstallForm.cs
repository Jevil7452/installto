using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace InstallTo;

internal sealed class InstallForm : Form
{
    private const int RefreshMs = 2000;

    private readonly string _apk;
    private readonly Adb? _adb = Adb.Find();
    private readonly CancellationTokenSource _closing = new();
    private CancellationTokenSource? _install;
    private List<Device>? _devices;
    private string? _adbProblem;
    private bool _serverStarted;
    private bool _showingResult;

    private readonly ListView _list = new()
    {
        Dock = DockStyle.Fill,
        View = View.Details,
        FullRowSelect = true,
        MultiSelect = false,
        HideSelection = false,
        HeaderStyle = ColumnHeaderStyle.Nonclickable,
        AccessibleName = "Devices",
    };
    private readonly ProgressBar _progress = new()
    {
        Dock = DockStyle.Fill,
        Style = ProgressBarStyle.Marquee,
        MarqueeAnimationSpeed = 30,
        Height = 6,
        Visible = false,
    };
    private readonly Label _status = new() { AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(3, 8, 3, 8) };
    private readonly TextBox _details = new()
    {
        Dock = DockStyle.Fill,
        Multiline = true,
        ReadOnly = true,
        ScrollBars = ScrollBars.Vertical,
        Height = 90,
        Visible = false,
        AccessibleName = "adb output",
    };
    private readonly Button _installButton = new() { Text = "&Install", AutoSize = true, Enabled = false, MinimumSize = new Size(88, 28) };
    private readonly Button _closeButton = new() { Text = "Close", AutoSize = true, MinimumSize = new Size(88, 28) };

    public bool LastInstallSucceeded { get; private set; }

    public InstallForm(string apk)
    {
        _apk = apk;

        SuspendLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SystemFonts.MessageBoxFont;
        Text = "Install APK";
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(560, 420);
        MinimumSize = new Size(440, 320);
        MaximizeBox = false;

        _list.Columns.Add("Device");
        _list.Columns.Add("Serial");
        _list.Columns.Add("Status");

        var fileName = new Label
        {
            Text = Path.GetFileName(apk),
            Font = new Font(Font, FontStyle.Bold),
            AutoEllipsis = true,
            UseMnemonic = false,
            Dock = DockStyle.Fill,
            Height = 20,
        };
        var prompt = new Label
        {
            Text = $"{new FileInfo(apk).Length / 1048576.0:0.0} MB. Choose a device to install to:",
            AutoSize = true,
            Margin = new Padding(3, 2, 3, 8),
        };
        var tip = new ToolTip();
        tip.SetToolTip(fileName, apk);

        var buttons = new FlowLayoutPanel
        {
            FlowDirection = FlowDirection.RightToLeft,
            AutoSize = true,
            Dock = DockStyle.Fill,
            Margin = new Padding(0, 6, 0, 0),
        };
        _installButton.TabIndex = 0;
        _closeButton.TabIndex = 1;
        buttons.Controls.Add(_closeButton);
        buttons.Controls.Add(_installButton);

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var control in new Control[] { fileName, prompt, _list, _progress, _status, _details, buttons })
        {
            layout.RowStyles.Add(control == _list ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            layout.Controls.Add(control);
        }
        Controls.Add(layout);

        AcceptButton = _installButton;
        CancelButton = _closeButton;
        ResumeLayout(true);

        _list.Resize += (_, _) => SizeColumns();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.DoubleClick += (_, _) => _installButton.PerformClick();
        _installButton.Click += async (_, _) => await InstallAsync();
        _closeButton.Click += (_, _) =>
        {
            if (_install != null)
                _install.Cancel();
            else
                Close();
        };
        Shown += async (_, _) =>
        {
            SizeColumns();
            await WatchDevicesAsync();
        };
        FormClosing += (_, _) =>
        {
            _install?.Cancel();
            _closing.Cancel();
        };
    }

    private Device? Selected => _list.SelectedItems.Count == 1 ? (Device)_list.SelectedItems[0].Tag : null;

    private async Task WatchDevicesAsync()
    {
        ShowStatus("Looking for devices...");
        try
        {
            while (!_closing.IsCancellationRequested)
            {
                if (_install == null)
                    await RefreshDevicesAsync();
                await Task.Delay(RefreshMs, _closing.Token);
            }
        }
        catch (OperationCanceledException) { } // window closed
    }

    private async Task RefreshDevicesAsync()
    {
        var devices = new List<Device>();
        string? problem = null;
        if (_adb == null)
        {
            problem = "adb.exe was not found. Install Android platform-tools and add the folder to PATH.";
        }
        else
        {
            try
            {
                if (!_serverStarted)
                    await _adb.StartServerAsync();
                _serverStarted = true;
                devices = await _adb.GetDevicesAsync(_closing.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                problem = $"Could not list devices: {ex.Message}";
            }
        }
        _closing.Token.ThrowIfCancellationRequested();

        // Megler does not need adb, so offer it even when adb is missing or failing.
        if (Megler.FindAppId() != null)
            devices.Add(Megler.Target);

        // Nothing changed, or an install began while adb was answering.
        if (_install != null || (_devices != null && devices.SequenceEqual(_devices) && problem == _adbProblem))
            return;
        _adbProblem = problem;

        string? selected = Selected?.Serial;
        _devices = devices;

        _list.BeginUpdate();
        _list.Items.Clear();
        foreach (var d in devices)
        {
            var item = new ListViewItem(new[] { d.Name, d.Serial, d.StateText }) { Tag = d };
            if (!d.IsReady)
                item.ForeColor = SystemColors.GrayText;
            _list.Items.Add(item);
        }
        _list.EndUpdate();

        // Keep the user's choice. Preselect only when there is no doubt about which device is meant.
        // Megler is always there, so it neither counts as a candidate nor gets in the way of one.
        var ready = devices.Where(d => d.IsReady && !d.IsMegler).ToList();
        string? pick = devices.Any(d => d.Serial == selected) ? selected
            : selected == null && ready.Count == 1 ? ready[0].Serial
            : null;
        foreach (ListViewItem item in _list.Items)
        {
            if (((Device)item.Tag).Serial == pick)
                item.Selected = item.Focused = true;
        }

        // Leave the result of a finished install on screen.
        if (!_showingResult && problem != null)
        {
            ShowStatus(problem, Color.Firebrick);
        }
        else if (!_showingResult)
        {
            ShowStatus(devices.All(d => d.IsMegler)
                ? "No devices found. Connect one with USB debugging turned on; it will appear here." + (devices.Count > 0 ? " Or choose Megler." : "")
                : devices.Any(d => d.State == "unauthorized") ? "To use a device that is not authorized, accept the USB debugging prompt on its screen."
                : ready.Count == 0 ? "No device is ready yet." : "");
        }
        UpdateButtons();
    }

    private async Task InstallAsync()
    {
        if (_install != null || Selected is not { IsReady: true } device)
            return;
        if (device.IsMegler)
        {
            OpenInMegler();
            return;
        }
        if (_adb == null)
            return;

        using var cancel = new CancellationTokenSource();
        _install = cancel;
        LastInstallSucceeded = false;
        _showingResult = true;
        _details.Visible = false;
        _progress.Visible = true;
        _list.Enabled = false;
        _closeButton.Text = "Cancel";
        ShowStatus($"Installing on {device.Name}...");
        UpdateButtons();

        InstallOutcome outcome;
        string output = "";
        try
        {
            var result = await _adb.InstallAsync(device.Serial, _apk, cancel.Token);
            output = result.Output;
            outcome = InstallOutcome.From(result);
        }
        catch (OperationCanceledException)
        {
            outcome = new InstallOutcome(false, "Cancelled. If the copy had already finished, the device may still install it.");
        }
        catch (Exception ex)
        {
            outcome = new InstallOutcome(false, ex.Message);
        }

        _install = null;
        if (IsDisposed || _closing.IsCancellationRequested)
            return;

        LastInstallSucceeded = outcome.Success;
        _progress.Visible = false;
        _list.Enabled = true;
        _closeButton.Text = "Close";
        _details.Text = output.Replace("\r\n", "\n").Replace("\n", "\r\n");
        _details.Visible = true;
        ShowStatus(
            outcome.Success ? $"\u2714 Installed on {device.Name}." : $"\u2716 Not installed on {device.Name}. {outcome.Message}",
            outcome.Success ? Color.ForestGreen : Color.Firebrick);
        UpdateButtons();
        (outcome.Success ? _closeButton : _installButton).Focus();
    }

    /// <summary>
    /// Hands the APK over and closes. Megler asks and installs in its own window and reports nothing
    /// back, so only a failure to start it can be shown here.
    /// </summary>
    private void OpenInMegler()
    {
        _showingResult = true;
        _details.Visible = false;
        try
        {
            Megler.Open(_apk);
        }
        catch (Exception ex)
        {
            LastInstallSucceeded = false;
            ShowStatus($"\u2716 Could not open the APK in Megler. {ex.Message}", Color.Firebrick);
            return;
        }
        LastInstallSucceeded = true;
        Close();
    }

    private void UpdateButtons()
    {
        _installButton.Enabled = _install == null && Selected is { IsReady: true };
        _installButton.Text = Selected is { IsMegler: true } ? "&Open in Megler" : "&Install";
    }

    private void ShowStatus(string text, Color? color = null)
    {
        _status.Text = text;
        _status.ForeColor = color ?? SystemColors.ControlText;
    }

    private void SizeColumns()
    {
        // Leave room for the vertical scroll bar, so that it never brings in a horizontal one.
        int width = _list.Width - SystemInformation.VerticalScrollBarWidth - 4;
        _list.Columns[0].Width = width * 28 / 100;
        _list.Columns[1].Width = width * 52 / 100;
        _list.Columns[2].Width = width - _list.Columns[0].Width - _list.Columns[1].Width;
    }
}
