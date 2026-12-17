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

namespace GS.Mounts.Abstractions.Ui;

/// <summary>The phone alerts as the settings page sets them up. A saved secret is never given out.</summary>
public interface IPhoneSetup
{
    /// <summary>The settings as saved.</summary>
    PhoneAlertSettings Get();

    /// <summary>The names of the secrets that are saved.</summary>
    IReadOnlyCollection<string> SecretsSet { get; }

    /// <summary>Why the saved secrets cannot be read, or null.</summary>
    string? SecretsProblem { get; }

    /// <summary>
    /// Saves. A secret not named in <paramref name="secrets"/> is kept; one given as null or empty is removed.
    /// </summary>
    /// <exception cref="SettingsException">A value is wrong, or a channel that is on lacks a secret.</exception>
    void Save(PhoneAlertSettings settings, IReadOnlyDictionary<string, string?> secrets);

    /// <summary>Sends a test message by one channel, as saved. Null if it went, else why not.</summary>
    Task<string?> TestAsync(ChannelSet channel, CancellationToken token);

    /// <summary>The last of a channel's sends.</summary>
    PhoneStatus Status(ChannelSet channel);
}
