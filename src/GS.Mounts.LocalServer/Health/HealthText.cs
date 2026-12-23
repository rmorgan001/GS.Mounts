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
using System.Resources;
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Localization;

namespace GS.Mounts.LocalServer.Health;

/// <summary>The words of health, in the server's language.</summary>
/// <param name="language">The language now.</param>
public sealed class HealthText(Func<string> language) : IHealthText
{
    private static readonly ResourceManager Resources = new(typeof(Strings));

    /// <summary>Every key health asks for.</summary>
    public static IReadOnlyList<string> Keys { get; } =
    [
        "HealthOk",
        "HealthOkOne",
        "HealthReasonAmber",
        "HealthReasonRed",
        "HealthRecovering",
        "HealthNotConnected",
        "HealthNotRead",
        "HealthNotConfigured",
        "HealthLinkLost",
        "HealthLinkDisconnected",
        "HealthLinkConnected",
        "HealthLinkDegraded",
        "HealthLinkSerialFault",
        "HealthFreshness",
        "HealthFreshnessNone",
        "HealthPollRate",
        "HealthPollRateNone",
        "HealthRoundTrip",
        "HealthRoundTripNone",
        "HealthLinkErrors",
        "HealthLinkErrorsNone",
        "HealthPulseLatency",
        "HealthPulseLatencyNone",
        "HealthPulseAccuracy",
        "HealthPulseAccuracyNone",
        "HealthAlertsNone",
        "HealthLimits",
        "HealthLimitsReached",
        "HealthLimitsReachedNoStop",
        "HealthLimitsNone",
        "HealthConfigurationNone",
        "HealthConfigurationResetToDefault",
        "HealthConfigurationMissingSite",
        "HealthConfigurationMissingAdapter",
        "HealthConfigurationInvalid",
        "HealthClockOk",
        "HealthClockNoSource",
        "HealthClockNotRead",
        "HealthDriverFailed"
    ];

    /// <inheritdoc />
    public string Format(string key, params object[] arguments)
    {
        var culture = CultureInfo.GetCultureInfo(language());
        // One client is not "clients".
        var wanted = key == "HealthOk" && arguments is [1] ? "HealthOkOne" : key;
        var words = Resources.GetString(wanted, culture) ?? wanted;
        return string.Format(culture, words, arguments);
    }
}
