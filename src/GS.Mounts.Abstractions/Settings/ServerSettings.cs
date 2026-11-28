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

namespace GS.Mounts.Abstractions.Settings;

/// <summary>The monitor's switches (spec section 14.2).</summary>
public sealed record MonitorSettings
{
    /// <summary>Devices shown by the running monitor.</summary>
    public IReadOnlyList<MonitorDevice> Devices { get; init; } = [MonitorDevice.Server, MonitorDevice.Telescope];

    /// <summary>Categories shown by the running monitor.</summary>
    public IReadOnlyList<MonitorCategory> Categories { get; init; } =
        [MonitorCategory.Server, MonitorCategory.Driver, MonitorCategory.Mount];

    /// <summary>Types shown by the running monitor.</summary>
    public IReadOnlyList<MonitorType> Types { get; init; } =
        [MonitorType.Information, MonitorType.Warning, MonitorType.Error];

    /// <summary>The live monitor is running.</summary>
    public bool StartMonitor { get; init; }

    /// <summary>What the running monitor shows is also written to the monitor log.</summary>
    public bool LogMonitor { get; init; }

    /// <summary>Information, warnings and errors are written to the session log.</summary>
    public bool LogSession { get; init; } = true;

    /// <summary>Include successful position polls in mount traffic.</summary>
    public bool LogPolls { get; init; }
}

/// <summary>Settings of the server itself (spec section 14.1).</summary>
public sealed record ServerSettings
{
    /// <summary>The installed voice for announcements, or empty for the computer's usual one.</summary>
    public string VoiceName { get; init; } = "";

    /// <summary>How loud announcements are, 0 to 100 (GSServer's 50 to start with).</summary>
    public int VoiceVolume { get; init; } = 50;

    /// <summary>User interface language.</summary>
    public string Language { get; init; } = "en-US";

    /// <summary>Port of the web user interface.</summary>
    public int KestrelPort { get; init; } = 5050;

    /// <summary>Allow access from the local network.</summary>
    public bool LanEnabled { get; init; }

    /// <summary>Hash of the access code for network access.</summary>
    public string? AccessCodeHash { get; init; }

    /// <summary>Monitor switches.</summary>
    public MonitorSettings Logging { get; init; } = new();
}
