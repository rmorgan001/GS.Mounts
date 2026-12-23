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

    /// <summary>
    /// The devices the dialog offers. GSServer's list also has Focuser, which nothing here writes to, so it is not offered.
    /// </summary>
    public static IReadOnlyList<MonitorDevice> Devices { get; } = [MonitorDevice.Server, MonitorDevice.Telescope, MonitorDevice.Ui];

    /// <summary>The categories the dialog offers: not Notes, which GSServer's list has and nothing here writes.</summary>
    public static IReadOnlyList<MonitorCategory> Categories { get; } =
    [
        MonitorCategory.Other, MonitorCategory.Driver, MonitorCategory.Interface, MonitorCategory.Server,
        MonitorCategory.Mount, MonitorCategory.Alignment
    ];

    public bool StartMonitor { get; set; }
    public bool LogMonitor { get; set; }

    /// <summary>What the live view shows is also written to its own file; set from the page's box, not the dialog.</summary>
    public bool LiveToFile { get; private set; }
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
        (StartMonitor, LogMonitor, LogSession, LiveToFile) =
            (logging.StartMonitor, logging.LogMonitor, logging.LogSession, logging.LiveToFile);
        ErrorMessage = null;
        _loaded = _setup.Get();
        _asShown = Typed(_loaded);
    }

    // The settings as they were read, and what saving the page untouched would have made of them.
    private ServerSettings? _loaded, _asShown;

    // Laid over the settings, of which these are one part.
    private ServerSettings Typed(ServerSettings on) => on with
    {
        Logging = new MonitorSettings
        {
            Devices = [.. _devices.Order()], Categories = [.. _categories.Order()],
            Types = [.. _types.Order()], StartMonitor = StartMonitor, LogMonitor = LogMonitor, LiveToFile = LiveToFile,
            LogSession = LogSession
        }
    };

    /// <summary>
    /// Ticks what the session log takes: information, warnings and errors, from every device and category that anything
    /// writes to; the monitor log is off, and the live view and its file have their own boxes on the page, so they are left as they are.
    /// Nothing is saved until asked.
    /// </summary>
    public void Reset()
    {
        // The session log takes these whatever is ticked, so ticking them shows what it holds.
        Fill(_devices, Devices);
        Fill(_categories, Categories);
        Fill(_types, [MonitorType.Information, MonitorType.Warning, MonitorType.Error]);
        (LogMonitor, LogSession) = (false, true);
        ErrorMessage = null;
    }

    /// <summary>Whether the live monitor is on now, as saved.</summary>
    public bool Running => _setup.Get().Logging.StartMonitor;

    /// <summary>The monitor log is on now, as saved: its files are being written.</summary>
    public bool MonitorLogOn => _setup.Get().Logging.LogMonitor;

    /// <summary>The live view's file is on now, as saved.</summary>
    public bool LiveToFileOn => _setup.Get().Logging.LiveToFile;

    /// <summary>Switches the live monitor on or off at once, leaving every other saved choice as it is.</summary>
    public void SetRunning(bool on) => SaveSwitch(logging => logging with { StartMonitor = on });

    /// <summary>Switches writing the live view to its file on or off at once, leaving every other saved choice as it is.</summary>
    public void SetLiveToFile(bool on) => SaveSwitch(logging => logging with { LiveToFile = on });

    private void SaveSwitch(Func<MonitorSettings, MonitorSettings> change)
    {
        try
        {
            _setup.Save(latest => latest with { Logging = change(latest.Logging) });
            (StartMonitor, LiveToFile) = (_setup.Get().Logging.StartMonitor, _setup.Get().Logging.LiveToFile);
            ErrorMessage = null;
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
        }
    }

    /// <summary>Saves them. False, with a message, if they cannot be saved.</summary>
    public bool Save()
    {
        try
        {
            _setup.Save(latest => ThreeWay.Same(latest, _loaded) || _asShown is null
                ? Typed(latest)
                : ThreeWay.Merge(_asShown, Typed(_loaded!), latest));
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
