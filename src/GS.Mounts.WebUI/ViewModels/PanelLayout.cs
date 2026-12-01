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
namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What a browser has kept of one mount's panels.</summary>
/// <param name="Shown">Whether each panel it knows of is on the page.</param>
/// <param name="Narrow">The window is narrower than 900 pixels.</param>
public sealed record StoredPanels(IReadOnlyDictionary<string, bool> Shown, bool Narrow);

/// <summary>Where a browser keeps which panels are on. Either call may fail.</summary>
public interface IPanelStorage
{
    Task<StoredPanels> Read(int slot, IReadOnlyList<string> panels);

    Task Write(int slot, string panel, bool shown);
}

/// <summary>
/// Which panels of one mount's page are on (docs/specs/panel-switches.md). Kept by the browser, for each mount and
/// panel; where it cannot be, the usual layout holds and the switches still work.
/// </summary>
public sealed class PanelLayout(IPanelStorage storage)
{
    /// <summary>The 3D model's panel, off to begin with on a narrow window.</summary>
    public const string Model3D = "model3d";

    /// <summary>The panels of a mount's Main tab that can be switched off; everything else always shows.</summary>
    public static IReadOnlyList<string> Panels { get; } = ["actions", "hand", "gauges", Model3D];

    private Dictionary<string, bool> _shown = [];
    private bool _narrow;

    /// <summary>The mount whose layout this is.</summary>
    public int Slot { get; private set; } = 1;

    /// <summary>A panel was switched, or what the browser kept has arrived.</summary>
    public event EventHandler? Changed;

    /// <summary>Takes up what the browser has kept of a mount's panels.</summary>
    public async Task Load(int slot)
    {
        Slot = slot;
        _shown = [];
        _narrow = false;
        try
        {
            var stored = await storage.Read(slot, Panels);
            // Another mount may have been asked for meanwhile.
            if (Slot != slot) return;
            // Anything chosen while the browser was being asked stands.
            foreach (var (panel, shown) in stored.Shown) _shown.TryAdd(panel, shown);
            _narrow = stored.Narrow;
        }
        catch (Exception e)
        {
            // Whatever the browser makes of its storage, the page goes on with the usual layout.
            System.Diagnostics.Trace.TraceWarning("The panels could not be read: {0}", e.Message);
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool IsShown(string panel) =>
        !Panels.Contains(panel)
        || (_shown.TryGetValue(panel, out var kept) ? kept : !(_narrow && panel == Model3D));

    /// <summary>Switches a panel off, or on again. One that cannot be switched off is left alone.</summary>
    public async Task Toggle(string panel)
    {
        if (!Panels.Contains(panel)) return;
        var shown = !IsShown(panel);
        // Changed at once, so the page does not wait for the browser to remember it.
        _shown[panel] = shown;
        Changed?.Invoke(this, EventArgs.Empty);
        await Write(Slot, panel, shown);
    }

    private async Task Write(int slot, string panel, bool shown)
    {
        try
        {
            await storage.Write(slot, panel, shown);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning("A panel could not be remembered: {0}", e.Message);
        }
    }
}
