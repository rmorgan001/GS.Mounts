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
namespace GS.Mounts.Abstractions.Settings;

/// <summary>Logging choices.</summary>
public sealed record LoggingSettings
{
    /// <summary>Lowest level written.</summary>
    public string MinimumLevel { get; init; } = "Information";

    /// <summary>Include position polls in raw traffic logging.</summary>
    public bool LogPolls { get; init; }
}

/// <summary>Settings of the server itself (spec section 14.1).</summary>
public sealed record ServerSettings
{
    /// <summary>User interface language.</summary>
    public string Language { get; init; } = "en-US";

    /// <summary>Port of the web user interface.</summary>
    public required int KestrelPort { get; init; }

    /// <summary>Allow access from the local network.</summary>
    public bool LanEnabled { get; init; }

    /// <summary>Hash of the access code for network access.</summary>
    public string? AccessCodeHash { get; init; }

    /// <summary>Logging choices.</summary>
    public LoggingSettings Logging { get; init; } = new();
}
