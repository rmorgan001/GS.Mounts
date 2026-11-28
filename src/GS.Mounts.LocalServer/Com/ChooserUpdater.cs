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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// Keeps the Chooser's description of a slot in step with its settings (spec section 13.3). A slot that is not
/// registered is left so: saving settings registers nothing.
/// </summary>
public sealed class ChooserUpdater : IDisposable
{
    private readonly IAscomProfile _profile;
    private readonly ISettingsService _settings;
    private readonly IMonitor _monitor;

    public ChooserUpdater(IAscomProfile profile, ISettingsService settings, IMonitor monitor)
    {
        _profile = profile;
        _settings = settings;
        _monitor = monitor;
        settings.SlotChanged += OnSlotChanged;
    }

    public void Dispose() => _settings.SlotChanged -= OnSlotChanged;

    private void OnSlotChanged(object? sender, int slot)
    {
        var served = ComClasses.All.First(c => c.IsTelescope && c.Slot == slot);
        try
        {
            if (_profile.IsRegistered(served.ProgId))
                _profile.Register(served.ProgId, ComRegistration.Description(_settings.GetSlot(slot)));
        }
        catch (Exception e)
        {
            // A save must not fail because the Chooser could not be told.
            _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Warning, slot,
                $"The Chooser description was not updated: {e.Message}");
        }
    }
}
