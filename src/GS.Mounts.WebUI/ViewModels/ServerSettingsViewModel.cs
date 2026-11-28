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
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>The server's settings as a person edits them.</summary>
public sealed class ServerSettingsViewModel : ObservableObject
{
    private readonly IServerSetup _setup;
    private readonly HashSet<MonitorDevice> _devices = [];
    private readonly HashSet<MonitorCategory> _categories = [];
    private readonly HashSet<MonitorType> _types = [];
    private string? _error;

    public ServerSettingsViewModel(IServerSetup setup)
    {
        _setup = setup;
        Load();
    }

    public IReadOnlyList<string> Languages => SettingsValidator.Languages;

    public string Language { get; set; } = "";
    public string Port { get; set; } = "";
    public bool StartMonitor { get; set; }
    public bool LogMonitor { get; set; }
    public bool LogSession { get; set; }
    public bool LogPolls { get; set; }

    /// <summary>The refusal has been read.</summary>
    public void ClearError() => ErrorMessage = null;

    public string? ErrorMessage
    {
        get => _error;
        private set => SetProperty(ref _error, value);
    }

    /// <summary>The saved port is not the one in use.</summary>
    public bool RestartNeeded => _setup.Get().KestrelPort != _setup.ListeningPort;

    public ClockStatus Clock => _setup.Clock();

    public bool Has(MonitorDevice device) => _devices.Contains(device);
    public bool Has(MonitorCategory category) => _categories.Contains(category);
    public bool Has(MonitorType type) => _types.Contains(type);
    public void Set(MonitorDevice device, bool on) => Switch(_devices, device, on);
    public void Set(MonitorCategory category, bool on) => Switch(_categories, category, on);
    public void Set(MonitorType type, bool on) => Switch(_types, type, on);

    /// <summary>Reads the saved settings, discarding edits.</summary>
    public void Load()
    {
        var saved = _setup.Get();
        Language = saved.Language;
        Port = saved.KestrelPort.ToString(CultureInfo.CurrentCulture);
        var logging = saved.Logging;
        Fill(_devices, logging.Devices);
        Fill(_categories, logging.Categories);
        Fill(_types, logging.Types);
        (StartMonitor, LogMonitor, LogSession, LogPolls) =
            (logging.StartMonitor, logging.LogMonitor, logging.LogSession, logging.LogPolls);
        ErrorMessage = null;
    }

    /// <summary>Saves them. False, with a message, if a value cannot be used.</summary>
    public bool Save()
    {
        if (!int.TryParse(Port, NumberStyles.Integer, CultureInfo.CurrentCulture, out var port))
        {
            ErrorMessage = "The web port must be a whole number";
            return false;
        }
        try
        {
            // Laid over the saved settings, which hold more than this page edits.
            _setup.Save(_setup.Get() with
            {
                Language = Language,
                KestrelPort = port,
                Logging = new MonitorSettings
                {
                    Devices = [.. _devices.Order()], Categories = [.. _categories.Order()],
                    Types = [.. _types.Order()], StartMonitor = StartMonitor, LogMonitor = LogMonitor,
                    LogSession = LogSession, LogPolls = LogPolls
                }
            });
            Load();
            return true;
        }
        catch (Exception e)
        {
            // Whatever refused the settings, the message is for the person who typed them.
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
