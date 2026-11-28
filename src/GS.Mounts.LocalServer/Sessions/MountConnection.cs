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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Drivers;
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Actuators;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.Link;
using GS.Mounts.Infrastructure.Pointing;
using GS.Mounts.Infrastructure.Pulse;
using GS.Mounts.Infrastructure.State;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>A connected mount.</summary>
public sealed record ActiveMount(
    IMountDriver Driver, IMountLink Link, MountStateService State, PointingLayer Layer)
{
    /// <summary>The site, limits and other choices in use.</summary>
    public PointingOptions Options => Layer.Options;
}

/// <summary>
/// Everything that exists only while a slot's mount is connected, built in order and taken down in reverse.
/// </summary>
internal sealed class MountConnection : IDisposable
{
    private static readonly TimeSpan InitializeTimeout = TimeSpan.FromSeconds(20);

    private readonly int _slot;
    private readonly SessionServices _services;
    // Disposed last first.
    private readonly Stack<Action> _teardown = new();
    private ActiveMount? _mount;
    private readonly Lock _applying = new();
    // The options last handed to the layer, which may still be waiting for the mount to be at rest.
    private PointingOptions? _requested;
    private volatile bool _closing;

    private MountConnection(int slot, SessionServices services)
    {
        _slot = slot;
        _services = services;
    }

    public ActiveMount Mount => _mount!;

    /// <summary>Connects to the mount a slot's settings describe.</summary>
    /// <param name="slot">Slot number.</param>
    /// <param name="services">Shared services.</param>
    /// <param name="lost">Called on a pool thread if the link gives the mount up.</param>
    public static MountConnection Open(int slot, SessionServices services, Action<MountConnection> lost)
    {
        var connection = new MountConnection(slot, services);
        try
        {
            connection.Build(lost);
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private void Build(Action<MountConnection> lost)
    {
        var settings = _services.Settings.GetSlot(_slot);
        if (!settings.IsConfigured)
            throw new SlotNotConfiguredException($"{SlotLabel.ChooserName(_slot)} is not configured \u2014 open Setup");
        if (settings.Site is not null) settings = Resolved(settings)
            ?? throw new SlotNotConfiguredException(
                $"{SlotLabel.ChooserName(_slot)}'s site no longer exists \u2014 choose a site in Setup");
        var factory = _services.Drivers.FirstOrDefault(d => d.DriverId == settings.DriverId)
                      ?? throw new SlotNotConfiguredException(
                          $"{SlotLabel.ChooserName(_slot)} uses driver {settings.DriverId}, which is not installed \u2014 open Setup");

        var device = factory.Create(settings, _services.Clock, _services.Waiter);
        var driver = device.Driver as IAxisMountDriver
                     ?? throw new NotSupportedException("Mounts that take coordinates are not supported yet");
        _teardown.Push(() => driver.DisposeAsync().AsTask().Wait());

        var link = new MountLink(_slot, device.Transport, _services.Clock, _services.LinkLog, _services.Claims,
            new MountLinkOptions { EmergencyStop = driver.EmergencyStopAll });
        _teardown.Push(link.Dispose);
        link.Start();
        driver.Attach(link, settings, _services.Clock);
        using (var timeout = new CancellationTokenSource(InitializeTimeout)) driver.Initialize(timeout.Token);
        // Stops are only queued: a request answered after them shows that they have gone.
        _teardown.Push(() => Attempt("sending the last stops", () => driver.GetAxisStatus(Axis.Axis1)));

        var state = new MountStateService(driver, link, _services.Clock, _services.Waiter, _services.Celestial,
            new MountStateOptions
            {
                ActiveInterval = TimeSpan.FromMilliseconds(settings.PollIntervalActiveMs),
                IdleInterval = TimeSpan.FromMilliseconds(settings.PollIntervalIdleMs),
                WireTime = device.WireTime,
                ControllerDelay = device.ControllerDelay
            });
        var options = PointingOptionsFactory.From(
            settings, driver.Alignment, driver.Capabilities.Mount, driver.Capabilities.Speed);

        PointingLayer? layer = null;
        PulseWorker Worker(Axis axis)
        {
            var worker = new PulseWorker(axis, driver, link, _services.Clock, _services.Waiter, device.WireTime,
                () => layer!.DesiredRate(axis));
            // Raised on the pulse thread; the monitor only queues.
            worker.Completed += (_, pulse) =>
            {
                var entry = new PulseEntry(
                    _slot, pulse.Axis,
                    _services.Time.GetUtcNow().UtcDateTime.AddMilliseconds(-pulse.ActualMilliseconds),
                    pulse.RequestedMilliseconds, pulse.ActualMilliseconds, pulse.GuideRateDegreesPerSecond,
                    pulse.Rejected);
                _services.Pulses?.Add(entry);
                _services.Monitor.Pulse(entry);
            };
            return worker;
        }
        var pulses = new PulseControl(Worker(Axis.Axis1), Worker(Axis.Axis2));
        _teardown.Push(pulses.Dispose);

        layer = new PointingLayer(options, driver, state.ReadFreshPosition, _services.Time,
            (delay, token) => !token.WaitHandle.WaitOne(delay), pulses, _services.Celestial, driver as IHomeSensor);
        _teardown.Push(layer.Dispose);
        _teardown.Push(state.Dispose);
        state.Attach(layer);
        _requested = options;

        layer.Faulted += (_, message) => Log(MonitorType.Error, message);
        layer.ParkedChanged += (_, parked) => Save(slot => slot with { Park = slot.Park with { AtPark = parked } });
        layer.ParkPositionChanged += (_, position) =>
        {
            // Only what was saved is announced.
            if (Save(slot => WithPark(slot, position))) _services.Voice?.Say(_slot, MountAnnouncement.ParkSet);
        };
        layer.Commanded += (_, what) => _services.Voice?.Say(_slot, what);
        layer.Faulted += (_, _) => _services.Voice?.Say(_slot, MountAnnouncement.Error);
        layer.SlewFailed += (_, message) =>
        {
            Log(MonitorType.Warning, message);
            _services.Voice?.Say(_slot, MountAnnouncement.Error);
        };
        pulses.Faulted += (_, message) => Attempt("reporting a pulse fault", () => layer.ReportFault(message));
        link.StateChanged += (_, now) =>
        {
            // On the link thread, which must not be made to wait for itself.
            // Closing disconnects the link, which is not news.
            if (_closing) return;
            ThreadPool.QueueUserWorkItem(_ => Attempt("following the link", () =>
            {
                Log(now is LinkState.Connected ? MonitorType.Information : MonitorType.Warning, $"Link {now}");
                if (now == LinkState.SerialFault)
                    layer.ReportFault("Serial fault: the mount was stopped and the connection reopened");
                else if (now == LinkState.Disconnected)
                    lost(this);
            }));
        };

        layer.Start();
        if (!state.PollOnce())
            throw new MountException("The mount did not report its position", ReplyStatus.NoReply);
        state.Start();
        _mount = new ActiveMount(driver, link, state, layer);
        // An idle computer going to sleep would end a night's tracking.
        Attempt("keeping the computer awake", () =>
        {
            if (_services.KeepAwake?.Hold($"GreenSwamp Mounts: {SlotLabel.ChooserName(_slot)} is connected") is { } held)
                _teardown.Push(held.Dispose);
        });
    }

    /// <summary>
    /// Takes up what can change under a connected mount: site, limits and axis travel, park position, guide rates
    /// and poll intervals. The control mode and the raw-commands switch are read from the settings each time they
    /// matter. The coordinate system and mount type wait for the next connection.
    /// </summary>
    public void Apply() => Attempt("applying the settings", () =>
    {
        lock (_applying)
        {
            var settings = _services.Settings.GetSlot(_slot);
            Mount.State.SetIntervals(TimeSpan.FromMilliseconds(settings.PollIntervalActiveMs),
                TimeSpan.FromMilliseconds(settings.PollIntervalIdleMs));
            var now = _requested!;
            var kept = settings with
            {
                Site = new ObservingSite(now.Site.LatitudeDegrees, now.Site.LongitudeDegrees,
                    now.Site.ElevationMetres, now.Site.TemperatureC)
            };
            var resolved = Resolved(settings);
            if (resolved is null)
                Log(MonitorType.Warning, "There is no site; the mount keeps the one it has, with the other settings");
            var saved = PointingOptionsFactory.From(resolved ?? kept, now.Geometry.Mode, now.Capabilities);
            var site = resolved is null ? now.Site : saved.Site;
            // The mount's angles run the other way across the equator.
            if (site.LatitudeDegrees < 0 != now.Site.LatitudeDegrees < 0)
            {
                Log(MonitorType.Warning,
                    "The new site is in the other hemisphere and applies when the mount next connects");
                site = now.Site;
                // The default park position too is worked out for the geometry in use.
                saved = PointingOptionsFactory.From(kept, now.Geometry.Mode, now.Capabilities);
            }
            var next = now with
            {
                Site = site,
                Geometry = now.Geometry with
                {
                    LatitudeDegrees = site.LatitudeDegrees,
                    HourAngleLimitEastDegrees = saved.Geometry.HourAngleLimitEastDegrees,
                    HourAngleLimitWestDegrees = saved.Geometry.HourAngleLimitWestDegrees,
                    AxisLimitXDegrees = saved.Geometry.AxisLimitXDegrees,
                    LowerLimitYDegrees = saved.Geometry.LowerLimitYDegrees,
                    UpperLimitYDegrees = saved.Geometry.UpperLimitYDegrees
                },
                ParkPosition = saved.ParkPosition,
                TrackAfterUnpark = saved.TrackAfterUnpark,
                MinimumAltitudeDegrees = saved.MinimumAltitudeDegrees,
                SyncLimitDegrees = saved.SyncLimitDegrees,
                Refraction = saved.Refraction,
                BaseRates = saved.BaseRates,
                GuideRateRightAscensionDegreesPerSecond = saved.GuideRateRightAscensionDegreesPerSecond,
                GuideRateDeclinationDegreesPerSecond = saved.GuideRateDeclinationDegreesPerSecond
            };
            if (next == now) return;
            _requested = next;
            Mount.Layer.Reconfigure(next);
        }
    });

    // The settings with the site's present values in place of a link, or null if there is no site to be had.
    private SlotSettings? Resolved(SlotSettings settings) =>
        _services.Sites.Resolve(settings.Site) is { } site ? settings with { Site = site } : null;

    /// <summary>Stops the mount and closes everything.</summary>
    public void Dispose()
    {
        _closing = true;
        while (_teardown.TryPop(out var step)) Attempt("disconnecting", step);
    }

    private static SlotSettings WithPark(SlotSettings slot, AxisPosition position)
    {
        // An unchosen mount writes over a "Default" however it was typed.
        var name = slot.Park.Name
                   ?? slot.Park.Positions.FirstOrDefault(
                       p => p.Name.Equals("Default", StringComparison.OrdinalIgnoreCase))?.Name
                   ?? "Default";
        var park = new ParkPosition(name, position);
        var others = slot.Park.Positions.Where(p => p.Name != name);
        return slot with { Park = slot.Park with { Name = name, Positions = [.. others, park] } };
    }

    // A failure to save must not fail the motion that raised it.
    private bool Save(Func<SlotSettings, SlotSettings> change)
    {
        var saved = false;
        Attempt("saving the slot", () =>
        {
            _services.Settings.UpdateSlot(_slot, change);
            saved = true;
        });
        return saved;
    }

    private void Attempt(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Log(MonitorType.Error, $"Error {what}: {e.Message}");
        }
    }

    private void Log(MonitorType type, string message) =>
        _services.Monitor.Log(MonitorDevice.Telescope, MonitorCategory.Mount, type, _slot, message);
}
