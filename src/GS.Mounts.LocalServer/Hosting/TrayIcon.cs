/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com)

    This program is free software: you can redistribute it and/or modify
    it under the terms of the GNU General Public License as published
    by the Free Software Foundation, either version 3 of the License, or
    (at your option) any later version.

    This program is distributed in the hope that it will be useful,
    but WITHOUT ANY WARRANTY; without even the implied warranty of
    MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
    GNU General Public License for more details.

    You should have received a copy of the GNU General Public License
    along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */
using System.Windows.Forms;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// The notification area icon, on an STA thread of its own that runs nothing but its message loop (spec section
/// 5). The web interface's entries arrive with it.
/// </summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly Thread _thread;
    private readonly ManualResetEventSlim _ready = new();
    private SynchronizationContext? _context;
    private Exception? _failure;

    private readonly bool _support;
    private readonly TrayNotices? _notices;
    private readonly Abstractions.Monitoring.IAlertService? _alerts;

    /// <param name="menu">What the menu does.</param>
    /// <param name="supportData">Support data is in use, which the icon shows.</param>
    /// <param name="notices">What Windows is to be told of, or null.</param>
    /// <param name="alerts">Followed for the icon, the tooltip and the menu.</param>
    public TrayIcon(Func<Func<string, bool>, Func<string, bool>, TrayMenu> menu, bool supportData = false,
        TrayNotices? notices = null, Abstractions.Monitoring.IAlertService? alerts = null)
    {
        _support = supportData;
        _notices = notices;
        _alerts = alerts;
        _thread = new Thread(() => Run(menu)) { IsBackground = true, Name = "Tray" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(10));
        if (_failure is not null) throw new InvalidOperationException("The tray icon could not be shown", _failure);
    }

    /// <summary>The Green Swamp icon, GSServer's, nearest to a size.</summary>
    internal static System.Drawing.Icon Picture(System.Drawing.Size size)
    {
        using var file = typeof(TrayIcon).Assembly.GetManifestResourceStream("GreenSwamp.ico")
                         ?? throw new InvalidOperationException("The program holds no icon");
        return new System.Drawing.Icon(file, size);
    }

    /// <summary>The icon with an orange spot, for a server running on support data.</summary>
    internal static System.Drawing.Icon SupportPicture(System.Drawing.Size size)
    {
        using var plain = Picture(size);
        using var drawn = plain.ToBitmap();
        using (var pen = System.Drawing.Graphics.FromImage(drawn))
        {
            pen.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            var spot = drawn.Width * 0.6f;
            pen.FillEllipse(System.Drawing.Brushes.OrangeRed, drawn.Width - spot, drawn.Height - spot, spot - 1, spot - 1);
        }
        // The handle lasts as long as the process, which is as long as the icon is wanted.
        return System.Drawing.Icon.FromHandle(drawn.GetHicon());
    }

    /// <summary>The name at the top of the menu.</summary>
    internal static ToolStripItem Heading() => new MenuHeading(TrayText.AppName);

    // A menu item for its full width, painted here so that no highlight or shading of the menu's changes its colours.
    private sealed class MenuHeading : ToolStripMenuItem
    {
        private readonly System.Drawing.Font _bold = new(System.Drawing.SystemFonts.MenuFont!, System.Drawing.FontStyle.Bold);

        public MenuHeading(string name) : base(name)
        {
            BackColor = System.Drawing.Color.FromArgb(31, 92, 58);
            ForeColor = System.Drawing.Color.White;
            Font = _bold;
        }

        public override bool CanSelect => false;

        protected override void OnPaint(PaintEventArgs e)
        {
            var area = new System.Drawing.Rectangle(System.Drawing.Point.Empty, Size);
            using var back = new System.Drawing.SolidBrush(BackColor);
            e.Graphics.FillRectangle(back, area);
            TextRenderer.DrawText(e.Graphics, Text, Font, area, ForeColor,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) _bold.Dispose();
        }
    }

    // Beneath a separator, shown only with developer options on; what they say is read each time the menu opens.
    private static void Developer(ToolStripMenuItem support, TrayMenu actions)
    {
        static void Report(string? problem)
        {
            if (problem is not null)
                MessageBox.Show(problem, TrayText.AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        var line = new ToolStripSeparator();
        var use = new ToolStripMenuItem(TrayText.UseSupportData);
        use.Click += (_, _) =>
        {
            using var dialog = new FolderBrowserDialog { Description = TrayText.UseSupportData, UseDescriptionForTitle = true };
            if (dialog.ShowDialog() == DialogResult.OK) Report(actions.UseSupportData(dialog.SelectedPath));
        };
        var recent = new ToolStripMenuItem(TrayText.RecentFolders);
        var simulate = new ToolStripMenuItem(TrayText.SimulateAll);
        simulate.Click += (_, _) => Report(actions.ToggleSimulateAll());
        var own = new ToolStripMenuItem(TrayText.UseOwnData);
        own.Click += (_, _) => Report(actions.UseOwnData());
        ToolStripItem[] entries = [line, use, recent, simulate, own];
        support.DropDownItems.AddRange(entries);
        support.DropDownOpening += (_, _) =>
        {
            var shown = actions.ShowDeveloperOptions;
            foreach (var entry in entries) entry.Available = shown;
            if (!shown) return;
            own.Available = actions.OverrideActive;
            simulate.Checked = actions.SimulateAllChosen;
            recent.DropDownItems.Clear();
            foreach (var folder in actions.RecentFolders)
            {
                // An ampersand in a path is not a shortcut key.
                var item = new ToolStripMenuItem(folder.Replace("&", "&&"));
                item.Click += (_, _) => Report(actions.UseSupportData(folder));
                recent.DropDownItems.Add(item);
            }
            recent.Enabled = recent.DropDownItems.Count > 0;
        };
    }

    /// <summary>
    /// A picture with a spot at the top: yellow for open warnings, orange for errors, red for critical.
    /// </summary>
    internal static System.Drawing.Icon AlertPicture(System.Drawing.Size size, TrayLevel level, bool supportData)
    {
        using var plain = supportData ? SupportPicture(size) : Picture(size);
        if (level == TrayLevel.Normal) return (System.Drawing.Icon)plain.Clone();
        using var drawn = plain.ToBitmap();
        using (var pen = System.Drawing.Graphics.FromImage(drawn))
        {
            pen.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            // Small, so that the Green Swamp icon stays recognisable beneath it.
            var spot = drawn.Width * 0.35f;
            var colour = level switch
            {
                TrayLevel.Critical => System.Drawing.Brushes.Red,
                TrayLevel.Error => System.Drawing.Brushes.DarkOrange,
                _ => System.Drawing.Brushes.Gold
            };
            pen.FillEllipse(colour, drawn.Width - spot, 0, spot - 1, spot - 1);
        }
        return System.Drawing.Icon.FromHandle(drawn.GetHicon());
    }

    public void Dispose()
    {
        _context?.Post(_ => Application.ExitThread(), null);
        _thread.Join(TimeSpan.FromSeconds(5));
    }

    private void Run(Func<Func<string, bool>, Func<string, bool>, TrayMenu> menu)
    {
        try
        {
            using var strip = new ContextMenuStrip();
            // Exiting waits for a deliberate yes; stopping takes Enter.
            static bool Ask(string question, MessageBoxDefaultButton ready) => MessageBox.Show(question,
                TrayText.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, ready) == DialogResult.Yes;
            var actions = menu(question => Ask(question, MessageBoxDefaultButton.Button2),
                question => Ask(question, MessageBoxDefaultButton.Button1));
            // Stop first and in red: it is the entry wanted in a hurry.
            var stop = new ToolStripMenuItem(TrayText.StopAll) { ForeColor = System.Drawing.Color.Red };
            stop.Click += (_, _) => actions.StopAll();
            var exit = new ToolStripMenuItem(TrayText.Exit);
            exit.Click += (_, _) => actions.Exit();
            var open = new ToolStripMenuItem(TrayText.Open) { Enabled = actions.HasUi };
            open.Click += (_, _) => actions.OpenUi();
            var inBrowser = new ToolStripMenuItem(TrayText.OpenInBrowser) { Enabled = actions.HasUi };
            // A placeholder, so that the entry has a submenu to open.
            inBrowser.DropDownItems.Add(new ToolStripMenuItem());
            // Listed as the submenu opens, so a browser installed since the server started is there.
            inBrowser.DropDownOpening += (_, _) =>
            {
                inBrowser.DropDownItems.Clear();
                var usual = new ToolStripMenuItem(TrayText.DefaultBrowser);
                usual.Click += (_, _) => actions.OpenUiIn(null);
                inBrowser.DropDownItems.Add(usual);
                foreach (var browser in Browsers.Installed())
                {
                    var entry = new ToolStripMenuItem(browser.Name);
                    entry.Click += (_, _) => actions.OpenUiIn(browser.Path);
                    inBrowser.DropDownItems.Add(entry);
                }
            };
            var alertsEntry = new ToolStripMenuItem(actions.AlertsEntry) { Enabled = actions.HasUi };
            alertsEntry.Click += (_, _) => actions.OpenAlerts();
            strip.Opening += (_, _) => alertsEntry.Text = actions.AlertsEntry;
            strip.Items.AddRange([Heading(), stop, new ToolStripSeparator(), open, inBrowser, alertsEntry]);
            for (var number = 1; number <= Abstractions.Settings.SlotSettings.SlotCount; number++)
            {
                var slot = number;
                var setup = new ToolStripMenuItem(TrayText.Setup(slot)) { Enabled = actions.HasUi };
                setup.Click += (_, _) => actions.OpenSetup(slot);
                strip.Items.Add(setup);
            }
            var support = new ToolStripMenuItem(TrayText.Support);
            var package = new ToolStripMenuItem(TrayText.SupportPackage) { Enabled = actions.CanCopy };
            support.DropDownItems.Add(package);
            Developer(support, actions);
            strip.Items.AddRange([new ToolStripSeparator(), support, new ToolStripSeparator(), exit]);

            // Drawn once each, and kept for as long as the icon shows.
            var pictures = Enum.GetValues<TrayLevel>().ToDictionary(
                level => level, level => AlertPicture(SystemInformation.SmallIconSize, level, _support));
            var usual = _support ? TrayText.AppName + " *" : TrayText.AppName;
            using var icon = new NotifyIcon
            {
                Icon = pictures[TrayLevel.Normal], Text = usual, ContextMenuStrip = strip, Visible = true
            };
            // A click on a notification about an alert opens the alerts; other notices lead nowhere.
            var aboutAlert = false;
            icon.BalloonTipClicked += (_, _) =>
            {
                if (aboutAlert) actions.OpenAlerts();
            };
            void Follow()
            {
                if (_alerts is null) return;
                var state = TrayState.Of(_alerts.All());
                icon.Icon = pictures[state.Level];
                var text = state.Open == 0 ? usual : state.Tooltip;
                // Windows takes no more.
                icon.Text = text.Length > 127 ? text[..127] : text;
                foreach (var alert in _notices?.New() ?? [])
                {
                    aboutAlert = true;
                    icon.ShowBalloonTip(10000, GS.Mounts.WebUI.ViewModels.AlertsViewModel.Label(alert.Slot), alert.Message,
                        alert.Severity == Abstractions.Monitoring.AlertSeverity.Warning
                            ? ToolTipIcon.Warning
                            : ToolTipIcon.Error);
                }
            }
            package.Click += (_, _) =>
            {
                aboutAlert = false;
                icon.ShowBalloonTip(5000, TrayText.AppName, actions.CreateSupportPackage(), ToolTipIcon.Info);
            };
            // Looked at on the tray's own thread: announcements of change arrive on others.
            using var watch = new System.Windows.Forms.Timer { Interval = 500 };
            watch.Tick += (_, _) => Follow();
            watch.Start();
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            _context = SynchronizationContext.Current;
            _ready.Set();
            Application.AddMessageFilter(new CloseRequests(actions.CloseAsked));
            Application.Run();
            icon.Visible = false;
        }
        catch (Exception e)
        {
            _failure = e;
        }
        finally
        {
            _ready.Set();
        }
    }
}
