using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Infrastructure.Logging;

/// <summary>
/// Writes each setting that a save changed to the session log of the mount it belongs to (the server's own log for
/// server settings), as the set_ entries the log begins with: Server|Server|Information, method set_Name, the new value.
/// </summary>
public sealed class SettingsChangeLog : IDisposable
{
    private readonly ISettingsService _settings;
    private readonly IMonitor _monitor;
    private readonly Dictionary<int, Dictionary<string, string>> _last = new();
    private readonly object _gate = new();

    public SettingsChangeLog(ISettingsService settings, IMonitor monitor)
    {
        _settings = settings;
        _monitor = monitor;
        Snapshot(0);
        for (var slot = 1; slot <= SlotSettings.SlotCount; slot++) Snapshot(slot);
        settings.SlotChanged += OnSlotChanged;
        settings.ServerChanged += OnServerChanged;
    }

    public void Dispose()
    {
        _settings.SlotChanged -= OnSlotChanged;
        _settings.ServerChanged -= OnServerChanged;
    }

    private void OnSlotChanged(object? sender, int slot) => Write(slot);

    private void OnServerChanged(object? sender, EventArgs e) => Write(0);

    private Dictionary<string, string> Current(int slot) => SettingsLines
        .Of(slot == 0 ? _settings.Server : _settings.GetSlot(slot))
        .GroupBy(l => l.Method).ToDictionary(g => g.Key, g => g.Last().Message);

    private void Snapshot(int slot)
    {
        try { _last[slot] = Current(slot); }
        catch (Exception) { _last[slot] = new Dictionary<string, string>(); }
    }

    private void Write(int slot)
    {
        Dictionary<string, string> now;
        List<KeyValuePair<string, string>> changed;
        lock (_gate)
        {
            try { now = Current(slot); }
            catch (Exception) { return; }
            var before = _last.GetValueOrDefault(slot) ?? new Dictionary<string, string>();
            changed = [.. now.Where(p => !before.TryGetValue(p.Key, out var old) || old != p.Value)];
            _last[slot] = now;
        }
        foreach (var (method, value) in changed)
            _monitor.Log(MonitorDevice.Server, MonitorCategory.Server, MonitorType.Information, slot, value, method);
    }
}
