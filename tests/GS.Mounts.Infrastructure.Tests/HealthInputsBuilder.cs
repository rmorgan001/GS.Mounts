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
using GS.Mounts.Abstractions.Health;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Health;
using GS.Mounts.Infrastructure.State;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>A connected mount with every check Ok, and words that say which were asked for.</summary>
internal static class HealthInputsBuilder
{
    public static readonly DateTime Now = new(2026, 11, 30, 22, 0, 0, DateTimeKind.Utc);

    public sealed class Words : IHealthText
    {
        public string Format(string key, params object[] arguments) =>
            arguments.Length == 0 ? key : $"{key}|{string.Join("|", arguments)}";
    }

    public static TimeSpan Ms(double milliseconds) => TimeSpan.FromMilliseconds(milliseconds);

    public static LinkWindow Window(
        double p95 = 10, double average = 10, double? expressWait = 1, long requests = 1000, long timeouts = 0,
        long resyncs = 0, long late = 0, double? poll = 10) =>
        new(Ms(p95), Ms(average), expressWait is { } wait ? Ms(wait) : null, requests, timeouts, resyncs, late,
            Ms(50)) { LongestPoll = poll is { } longest ? Ms(longest) : null };

    public static HealthInputs Healthy() => new(
        Slot: 1, Settings: new SlotSettings { Slot = 1, DriverId = "Test" }, Configured: true, Connected: true,
        LostToFault: false, Held: false, Clients: 1, ConnectedSinceUtc: Now.AddHours(-1),
        Link: LinkState.Connected, SampleAge: Ms(20), PollInterval: Ms(50), StaleLimit: TimeSpan.FromSeconds(2),
        Polls: new PollTiming(50, 50), Window: Window(), Pulses: [], Alerts: [], LimitMargin: 40,
        Configuration: ConfigurationFault.None, ClockKnown: true,
        Context: new SlotContext(1, new SlotSettings { Slot = 1 }, null, null), Providers: []);
}
