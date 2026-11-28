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

    public TrayIcon(Func<Func<string, bool>, Func<string, bool>, TrayMenu> menu)
    {
        _thread = new Thread(() => Run(menu)) { IsBackground = true, Name = "Tray" };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        _ready.Wait(TimeSpan.FromSeconds(10));
        if (_failure is not null) throw new InvalidOperationException("The tray icon could not be shown", _failure);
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
            strip.Items.AddRange([stop, new ToolStripSeparator(), open]);
            for (var number = 1; number <= Abstractions.Settings.SlotSettings.SlotCount; number++)
            {
                var slot = number;
                var setup = new ToolStripMenuItem(TrayText.Setup(slot)) { Enabled = actions.HasUi };
                setup.Click += (_, _) => actions.OpenSetup(slot);
                strip.Items.Add(setup);
            }
            strip.Items.AddRange([new ToolStripSeparator(), exit]);

            using var icon = new NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application, Text = TrayText.AppName, ContextMenuStrip = strip,
                Visible = true
            };
            SynchronizationContext.SetSynchronizationContext(new WindowsFormsSynchronizationContext());
            _context = SynchronizationContext.Current;
            _ready.Set();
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
