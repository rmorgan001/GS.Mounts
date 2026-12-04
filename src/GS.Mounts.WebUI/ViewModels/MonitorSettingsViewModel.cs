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
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What the monitor records, as a person edits it in its dialog on the logs page.</summary>
public sealed class MonitorSettingsViewModel : ObservableObject
{
    private readonly IServerSetup _setup;
    private readonly HashSet<MonitorDevice> _devices = [];
    private readonly HashSet<MonitorCategory> _categories = [];
    private readonly HashSet<MonitorType> _types = [];
    private string? _error;

    public MonitorSettingsViewModel(IServerSetup setup)
    {
        _setup = setup;
        Load();
    }

    public bool StartMonitor { get; set; }
    public bool LogMonitor { get; set; }
    public bool LogSession { get; set; }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public string? ErrorMessage
    {
        get => _error;
        private set
        {
            SetProperty(ref _error, value);
            if (value is not null) PageFailures.Report(Failed, value);
        }
    }

    /// <summary>Told of each refusal or failure as it happens.</summary>
    public Action<string>? Failed { get; init; }

    public bool Has(MonitorDevice device) => _devices.Contains(device);
    public bool Has(MonitorCategory category) => _categories.Contains(category);
    public bool Has(MonitorType type) => _types.Contains(type);
    public void Set(MonitorDevice device, bool on) => Switch(_devices, device, on);
    public void Set(MonitorCategory category, bool on) => Switch(_categories, category, on);
    public void Set(MonitorType type, bool on) => Switch(_types, type, on);

    /// <summary>Reads the saved choices, discarding edits.</summary>
    public void Load()
    {
        var logging = _setup.Get().Logging;
        Fill(_devices, logging.Devices);
        Fill(_categories, logging.Categories);
        Fill(_types, logging.Types);
        (StartMonitor, LogMonitor, LogSession) =
            (logging.StartMonitor, logging.LogMonitor, logging.LogSession);
        ErrorMessage = null;
    }

    /// <summary>Leaves ticked only what the session log needs; nothing is saved until asked.</summary>
    public void Reset()
    {
        // The session log takes information, warnings and errors whatever is ticked under the rest.
        _devices.Clear();
        _categories.Clear();
        _types.Clear();
        (StartMonitor, LogMonitor, LogSession) = (false, false, true);
        ErrorMessage = null;
    }

    /// <summary>Saves them. False, with a message, if they cannot be saved.</summary>
    public bool Save()
    {
        try
        {
            // Laid over the settings as they are now, of which these are one part.
            _setup.Save(_setup.Get() with
            {
                Logging = new MonitorSettings
                {
                    Devices = [.. _devices.Order()], Categories = [.. _categories.Order()],
                    Types = [.. _types.Order()], StartMonitor = StartMonitor, LogMonitor = LogMonitor,
                    LogSession = LogSession
                }
            });
            Load();
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the settings, the message is for the person who chose them.
            ErrorMessage = e.Message;
            return false;
        }
    }

    private static void Switch<T>(HashSet<T> set, T value, bool on)
    {
        if (on) set.Add(value);
        else set.Remove(value);
    }

    private static void Fill<T>(HashSet<T> set, IEnumerable<T> values)
    {
        set.Clear();
        set.UnionWith(values);
    }
}
