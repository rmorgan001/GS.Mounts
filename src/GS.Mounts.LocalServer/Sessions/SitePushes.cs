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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Localization;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What one client's push of a site did. Never changed: a new one takes its place.</summary>
public sealed record SitePush
{
    private static readonly ResourceManager Words = new(typeof(Strings));

    /// <summary>The number of the client's COM object.</summary>
    public required long Client { get; init; }

    /// <summary>The client as notices name it: "ASCOM client 3".</summary>
    public required string ClientName { get; init; }

    /// <summary>The name of the site: "Site (12-29 16-42-05)".</summary>
    public required string Name { get; init; }

    /// <summary>When its first change was made, as a timestamp of the pushes' clock.</summary>
    public required long Started { get; init; }

    /// <summary>The slot's site before the push.</summary>
    public required SlotSite? From { get; init; }

    /// <summary>The values that site had.</summary>
    public required CustomSite FromValues { get; init; }

    /// <summary>The saved site the slot last used, or null if none is known.</summary>
    public required int? SiteBefore { get; init; }

    /// <summary>What the push last saved.</summary>
    public required SlotSite Left { get; init; }

    /// <summary>The values as the client last left them, with the name.</summary>
    public required CustomSite Values { get; init; }

    /// <summary>It has been looked at. False again after a later change of the same push.</summary>
    public bool Judged { get; init; }

    /// <summary>What looks wrong about it: nothing until it is judged.</summary>
    public SiteWarnings Warnings { get; init; } = SiteWarnings.None;

    /// <summary>The name of the saved site it matched, once the slot is linked to that.</summary>
    public string? LinkedTo { get; init; }

    /// <summary>
    /// What the alert of it says, in English as every alert: who changed the site and what became of it, each warning,
    /// and how to stop it. Made here alone, so that the notice on the mount's page is about just this alert.
    /// </summary>
    /// <param name="slot">The slot, which the push does not know.</param>
    public string Message(int slot)
    {
        var came = LinkedTo is { } site
            ? $"it matches the saved site {site}, which the mount now uses"
            : $"now {Name}";
        List<string> said = [$"{SlotLabel.ChooserName(slot)}'s site was changed by {ClientName}; {came}."];
        if (Warnings.MovedKm is { } km) said.Add(English("SitePushFar", km));
        if (Warnings.Zero) said.Add(English("SitePushZero"));
        if (Warnings.SuggestedLongitude is { } meant)
            said.Add(English("SitePushSign", meant.ToString("0.0", CultureInfo.InvariantCulture)));
        said.Add(English("SitePushStop", English("AllowClientSite")));
        return string.Join(" ", said);
    }

    // The words of the page's notice, from the strings that belong to no language of their own.
    private static string English(string key, params object[] arguments) => string.Format(
        CultureInfo.InvariantCulture, Words.GetString(key, CultureInfo.InvariantCulture) ?? key, arguments);
}

/// <summary>
/// The sites that ASCOM clients write to one slot. Programs set latitude, longitude and height in three calls, often
/// in different seconds: together they are one push, and the copy of the site it gives the slot has one name. Five
/// seconds after the last of them the push is judged: the slot is linked to the saved site it matches, or what looks
/// wrong about it is found. Until the site is changed again, the user may go back to the saved site used before.
/// </summary>
/// <param name="services">What the sessions share.</param>
/// <param name="slot">The slot.</param>
/// <param name="slewing">
/// Whether the mount slews. Called with the lock here held: it may not take that lock, nor wait for one that a thread
/// waiting for it can hold.
/// </param>
/// <param name="drifting">Whether a drift alignment runs. The same holds for it, and for the settings' lock.</param>
/// <param name="parked">
/// Whether the mount is parked, or was left so, with the slot's settings as given. The same holds for it.
/// </param>
/// <remarks>
/// The lock here is taken before the settings', never after. A save ends in <see cref="MountSession.ApplySettings"/>
/// on the saving thread, with the lock held: neither that, nor a page, nor the alert watcher may wait for it.
/// </remarks>
public sealed class SitePushes(
    SessionServices services, int slot, Func<bool> slewing, Func<bool> drifting, Func<SlotSettings, bool> parked)
    : IDisposable
{
    // Counted from the push's first change.
    private static readonly TimeSpan OnePush = TimeSpan.FromSeconds(60);
    // From the push's last change until it is judged.
    private static readonly TimeSpan Settling = TimeSpan.FromSeconds(5);
    // Between looks at whether a slew or a drift alignment that linking waits for is over.
    private static readonly TimeSpan LookAgain = TimeSpan.FromSeconds(1);

    private readonly TimeProvider _time = services.SiteTime ?? services.Time;
    // Held over a save, so that what is remembered is what was saved last.
    private readonly Lock _gate = new();
    // Read without _gate, and written with it held, but for ForgetIfEnded. The two are changed as one, so that whoever
    // reads them without the lock never has one from before a save and the other from after it.
    private volatile Known _known = Known.Nothing;

    // The rest is guarded by _gate.
    private bool _disposed;
    private ITimer? _timer;
    // The push that is still to be judged. Kept apart from what is known, which is forgotten when a page changes the
    // site: the log is told of the push all the same.
    private SitePush? _unjudged;
    // The log has been told what the unjudged push changed.
    private bool _told;
    // When the timer was last set, and for how long.
    private (long From, TimeSpan For) _wait;

    // The latest push that was saved, and the one being saved, which is known before its site can be read.
    private sealed record Known(SitePush? Latest, SitePush? Saving)
    {
        public static readonly Known Nothing = new(null, null);
    }

    /// <summary>
    /// The push whose site the settings hold, also while those told of its save are still at work; null if they hold
    /// another. Takes no lock of this class, so that anything may read it at any time.
    /// </summary>
    public SitePush? Standing
    {
        get
        {
            while (true)
            {
                var known = _known;
                if (known is { Latest: null, Saving: null }) return null;
                var site = services.Settings.GetSlot(slot).Site;
                if (known.Saving is { } saving && Stands(saving, site)) return saving;
                if (known.Latest is { } latest && Stands(latest, site)) return latest;
                // Looked at again only if a client wrote between the two reads: the site is then a later push's.
                if (ReferenceEquals(known, _known)) return null;
            }
        }
    }

    /// <summary>
    /// Saves what a client writes, as the slot's own copy of its site with the name of the push.
    /// </summary>
    /// <param name="client">The number of the client's COM object.</param>
    /// <param name="settings">Where it is saved.</param>
    /// <param name="present">The values a slot's site has now.</param>
    /// <param name="change">What the client changes of them.</param>
    /// <returns>False, with the slot left as it was, if it changes nothing after all.</returns>
    public bool Change(
        long client, ISettingsService settings, Func<SlotSettings, CustomSite> present,
        Func<CustomSite, CustomSite> change)
    {
        var lines = new List<Line>();
        try
        {
            lock (_gate)
            {
                return Save(settings, s =>
                {
                    // Laid over the site as it is when saved, so that another value written meanwhile stays.
                    var was = present(s);
                    var now = change(was);
                    // Compared before the name is put on: that always differs.
                    if (now == was) return null;
                    var push = GoesOn(client, s.Site) ?? Begun(client, s.Site, was);
                    // The horizon belongs to the spot: it stays unless the client has moved the mount.
                    var values = (now with { Name = push.Name }).WithHorizonOf(was);
                    return push with
                    {
                        Left = SlotSite.Of(values) with { SiteBefore = push.SiteBefore }, Values = values,
                        Judged = false, Warnings = SiteWarnings.None, LinkedTo = null
                    };
                }, made => Settle(made, lines)) is not null;
            }
        }
        finally
        {
            Log(lines);
        }
    }

    /// <summary>
    /// Forgets a push whose site the settings no longer hold, so that it does not stand again when the user happens to
    /// choose the same site later. Called at every save of the slot. Takes no lock of this class: the save may be one
    /// that is made with it held.
    /// </summary>
    public void ForgetIfEnded()
    {
        var known = _known;
        // While a push is saved the settings may hold either: whoever saves it looks again afterwards.
        if (known is not { Latest: { } latest, Saving: null }) return;
        // Read after the push, so that the site cannot be an older one than it left.
        if (Stands(latest, services.Settings.GetSlot(slot).Site)) return;
        // Not if another has taken its place meanwhile: whoever put it there looks again.
        Interlocked.CompareExchange(ref _known, Known.Nothing, known);
    }

    /// <summary>
    /// The push that stands as the pages show it, or null. Takes no lock of this class, so that anything may read it
    /// at any time.
    /// </summary>
    public SitePushView? View()
    {
        if (Standing is not { } push) return null;
        var back = SiteBefore(push);
        return new SitePushView(
            push.ClientName, push.Name, push.LinkedTo, push.Warnings, back?.Name,
            // Nothing bars a button that is not there.
            back is null ? SiteGoBackBar.None : Bar(services.Settings.GetSlot(slot)),
            push.Message(slot));
    }

    /// <summary>
    /// Links the slot again to the saved site it used before the push, as that site is now, and ends the push.
    /// </summary>
    /// <exception cref="SettingsException">Refused, with nothing changed; the message says why.</exception>
    public void GoBack()
    {
        var lines = new List<Line>();
        try
        {
            lock (_gate) GoBack(lines);
        }
        finally
        {
            Log(lines);
        }
    }

    /// <summary>Forgets the push: its notice ends with the session. Nothing is judged from here on.</summary>
    public void Dispose()
    {
        var lines = new List<Line>();
        // After a save under way, which would otherwise put its push back. Disposing of the timer does not wait for a
        // callback: one that waits for the lock finds this disposed.
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
            if (_unjudged is { } push) Tell(push, lines);
            _unjudged = null;
            _known = Known.Nothing;
        }
        Log(lines);
    }

    // Saves the site that a push leaves, and publishes the push. Every save of this class but GoBack's is made here,
    // with _gate held. What next makes of the slot is the push, with the site in Left; null leaves the slot as it is,
    // and is returned. A push that was saved is given to saved, also when one of those told of the save failed.
    private SitePush? Save(
        ISettingsService settings, Func<SlotSettings, SitePush?> next, Action<SitePush>? saved = null)
    {
        SitePush? made = null;
        var returned = false;
        try
        {
            settings.UpdateSlot(slot, s =>
            {
                made = next(s);
                if (made is null) return s;
                // Before the settings have the site, so that nobody reads it and finds no push.
                if (!_disposed) _known = _known with { Saving = made };
                return s with { Site = made.Left };
            });
            returned = true;
        }
        finally
        {
            // A client's write after the session has ended is saved, but is no push.
            if (made is not null && !_disposed)
            {
                // A save that throws may have saved all the same, if it was one of those told of it that failed. If
                // not, what was remembered stays.
                var held = returned || Stands(made, settings.GetSlot(slot).Site);
                _known = new(held ? made : _known.Latest, null);
                // A page may have changed the site while the push was being saved, when nothing is forgotten.
                ForgetIfEnded();
                if (held) saved?.Invoke(made);
            }
        }
        return made;
    }

    // ---- Going back -------------------------------------------------------------------------------------

    // Called with _gate held. Not made through Save: the site it leaves is no push's.
    private void GoBack(List<Line> lines)
    {
        (SitePush Push, Site To)? back = null;
        var returned = false;
        try
        {
            // Looked at as it is saved: what a page showed may be a moment old.
            services.Settings.UpdateSlot(slot, s =>
            {
                if (_known.Latest is not { } push || !Stands(push, s.Site) || SiteBefore(push) is not { } to)
                    throw new SettingsException("There is no saved site to go back to");
                if (Refusal(Bar(s)) is { } refusal) throw new SettingsException(refusal);
                back = (push, to);
                return s with { Site = SlotSite.LinkedTo(to.Id) };
            });
            returned = true;
        }
        finally
        {
            // A save that throws may have saved all the same, if it was one of those told of it that failed.
            if (back is var (push, to)
                && (returned || services.Settings.GetSlot(slot).Site == SlotSite.LinkedTo(to.Id)))
            {
                // One that was still to be judged is not: the log is only told what was undone.
                if (_unjudged is { } waiting) Tell(waiting, lines);
                _unjudged = null;
                _timer?.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _known = Known.Nothing;
                lines.Add(new(MonitorType.Information,
                    $"Site: go back | {push.Name} to {to.Name} (saved site {to.Id})"));
            }
        }
    }

    // The saved site the slot used before the push, as it is now; null if there is none, or it is the one the push was
    // linked to.
    private Site? SiteBefore(SitePush push) =>
        push.SiteBefore is { } id && push.Left.SiteId != id ? services.Sites.Get(id) : null;

    // Slewing is looked at first: a mount that parks is marked parked before its slew ends.
    private SiteGoBackBar Bar(SlotSettings settings) =>
        slewing() ? SiteGoBackBar.Slewing
        : parked(settings) ? SiteGoBackBar.Parked
        : drifting() ? SiteGoBackBar.DriftAlignment
        : SiteGoBackBar.None;

    private static string? Refusal(SiteGoBackBar bar) => bar switch
    {
        SiteGoBackBar.Slewing => "The mount is slewing",
        SiteGoBackBar.Parked => "The mount is parked: unpark it first",
        SiteGoBackBar.DriftAlignment => "A drift alignment is running",
        _ => null
    };

    // ---- Judging ----------------------------------------------------------------------------------------
    // Each but the timer's callback is called with _gate held.

    // A push was saved: it is judged when nothing more has come of it for a while.
    private void Settle(SitePush push, List<Line> lines)
    {
        // Another in the place of one that is not judged yet: that one is only told of. The values a push came from are
        // its own, and stay with it through all its changes.
        if (_unjudged is { } before && !ReferenceEquals(before.FromValues, push.FromValues)) Tell(before, lines);
        _told = false;
        Wait(push, Settling);
    }

    private void Wait(SitePush push, TimeSpan time)
    {
        _unjudged = push;
        _wait = (_time.GetTimestamp(), time);
        _timer ??= _time.CreateTimer(_ => Due(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        _timer.Change(time, Timeout.InfiniteTimeSpan);
    }

    // The timer's callback. Nothing is thrown from here: it would end the server, with a telescope connected.
    private void Due()
    {
        try
        {
            var lines = new List<Line>();
            try
            {
                lock (_gate) Judge(lines);
            }
            finally
            {
                Log(lines);
            }
        }
        catch (Exception e)
        {
            try
            {
                Log([new(MonitorType.Warning, $"Site: judging failed | {e.Message}")]);
            }
            catch (Exception)
            {
                // It may be the log that failed, and then there is nowhere left to say so.
            }
        }
    }

    private void Judge(List<Line> lines)
    {
        if (_disposed || _unjudged is not { } push) return;
        // Held up at the lock while the client wrote again, or a hair early: the time counts from the last change.
        var left = _wait.For - _time.GetElapsedTime(_wait.From);
        if (left > TimeSpan.Zero)
        {
            _timer!.Change(TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds)), Timeout.InfiniteTimeSpan);
            return;
        }
        Tell(push, lines);
        // Over, unless it is to wait: a push whose judging fails is not tried for ever.
        _unjudged = null;
        if (!ReferenceEquals(_known.Latest, push) || !Stands(push, services.Settings.GetSlot(slot).Site))
        {
            lines.Add(new(MonitorType.Information,
                $"Site: not judged | {push.Name}: the mount's site was changed since"));
            return;
        }
        if (Match(push) is { } match)
        {
            // Nothing is linked under a telescope that slews or is being aligned. Judged afresh each time: the site may
            // be edited or deleted meanwhile.
            if (Busy() || Link(push, match.Id, lines) is null) Wait(push, LookAgain);
            return;
        }
        // .NET keeps the time zone it first read, as for the name.
        TimeZoneInfo.ClearCachedData();
        // From the saved site that Go back returns to, if there is one. The site just before may be another push's copy:
        // measured from that, a second push to the same far place would seem not to have moved the mount.
        var saved = SiteBefore(push);
        var from = saved is not null ? ValuesOf(saved) : push.From is null ? null : push.FromValues;
        var warnings = SiteCheck.Of(from, push.Values, _time.LocalTimeZone.BaseUtcOffset);
        var known = _known;
        // Not if it was forgotten just now.
        if (ReferenceEquals(known.Latest, push))
            Interlocked.CompareExchange(
                ref _known, known with { Latest = push with { Judged = true, Warnings = warnings } }, known);
        // A page's change meanwhile may have found the push replaced, and left it.
        ForgetIfEnded();
        lines.Add(warnings.Any
            ? new(MonitorType.Warning, $"Site: judged | {push.Name} warned: {Said(warnings, saved)}")
            : new(MonitorType.Information,
                $"Site: judged | {push.Name}: no saved site matches, nothing to warn of"));
    }

    // Links the slot to a saved site, or returns null if, as it is saved, that is no longer to be done. The log is told
    // of a link that was saved also when one of those told of the save failed.
    private SitePush? Link(SitePush push, int id, List<Line> lines) => Save(services.Settings, s =>
        Stands(push, s.Site) && services.Sites.Get(id) is { } site && ValuesOf(site).IsSamePlaceAs(push.Values)
        && !Busy()
            ? push with { Left = SlotSite.LinkedTo(id), Judged = true, LinkedTo = site.Name }
            : null,
        linked => lines.Add(new(MonitorType.Information,
            $"Site: judged | {push.Name} matches {linked.LinkedTo} (saved site {id}): linked")));

    private bool Busy() => slewing() || drifting();

    // The saved site at the place: the one used before if it is there, else the nearest.
    private Site? Match(SitePush push) => services.Sites.GetAll()
        .Where(site => ValuesOf(site).IsSamePlaceAs(push.Values))
        .OrderBy(site => site.Id == push.SiteBefore ? 0 : 1)
        .ThenBy(site => SiteCheck.DistanceKm(ValuesOf(site), push.Values))
        .ThenBy(site => site.Id)
        .FirstOrDefault();

    private static CustomSite ValuesOf(Site site) => CustomSite.From(site.ToObservingSite(), site.Name);

    // ---- The log ----------------------------------------------------------------------------------------

    private readonly record struct Line(MonitorType Type, string Message);

    // Without _gate: the lines are gathered while it is held.
    private void Log(List<Line> lines)
    {
        foreach (var line in lines)
            services.Monitor.Log(
                MonitorDevice.Telescope, MonitorCategory.Server, line.Type, slot, line.Message, "Site");
    }

    // What the unjudged push changed, once each time it settles. Called with _gate held.
    private void Tell(SitePush push, List<Line> lines)
    {
        if (_told) return;
        _told = true;
        var from = push.From switch
        {
            null => "no site",
            { Mode: SiteMode.Linked, SiteId: { } id } =>
                $"{push.FromValues.Name ?? "a deleted site"} (saved site {id})",
            _ => push.FromValues.Name ?? "unnamed"
        };
        lines.Add(new(MonitorType.Information,
            $"Site: changed by {push.ClientName} | Was: {from}, {Place(push.FromValues)} | "
            + $"Now: {push.Name}, {Place(push.Values)}"));
    }

    private static string Place(CustomSite site) => string.Create(CultureInfo.InvariantCulture,
        $"{site.LatitudeDeg:0.#####}, {site.LongitudeDeg:0.#####}, {site.ElevationM:0.#####} m");

    // For the log alone. The distance is from the saved site, if there is one; else from the place the line on what was
    // changed gives.
    private static string Said(SiteWarnings warnings, Site? saved)
    {
        var said = new List<string>();
        var from = saved is null ? "" : $" from {saved.Name} (saved site {saved.Id})";
        if (warnings.MovedKm is { } km) said.Add(string.Create(CultureInfo.InvariantCulture, $"moved {km} km{from}"));
        if (warnings.Zero) said.Add("latitude and longitude are both 0");
        if (warnings.SuggestedLongitude is { } meant)
            said.Add(string.Create(
                CultureInfo.InvariantCulture, $"longitude looks reversed, {meant:0.#####} expected"));
        return string.Join("; ", said);
    }

    // ---- Which push -------------------------------------------------------------------------------------

    // The latest push, if this is more of it: the same client's, begun no more than 60 seconds ago, and the site as it
    // left it. Called with _gate held.
    private SitePush? GoesOn(long client, SlotSite? site) =>
        _known.Latest is { } push && push.Client == client && Stands(push, site)
        && _time.GetElapsedTime(push.Started) <= OnePush
            ? push
            : null;

    private SitePush Begun(long client, SlotSite? site, CustomSite was)
    {
        // .NET keeps the time zone it first read: a user who travels may have changed the computer's since.
        TimeZoneInfo.ClearCachedData();
        return new SitePush
        {
            Client = client, ClientName = $"ASCOM client {client}", Name = PushedSiteName.Of(_time.GetLocalNow()),
            Started = _time.GetTimestamp(), From = site, FromValues = was,
            SiteBefore = site is { Mode: SiteMode.Linked } ? site.SiteId : site?.SiteBefore,
            // Until the client's change is laid over them.
            Left = SlotSite.Of(was), Values = was
        };
    }

    // The slot's site is what the push left. Horizons are compared point by point: a record compares the lists
    // themselves, and the settings give out a new one each time they are read.
    private static bool Stands(SitePush push, SlotSite? site)
    {
        if (site?.Custom is not { } now || push.Left.Custom is not { } left) return site == push.Left;
        return site with { Custom = now with { Horizon = left.Horizon } } == push.Left
               && (now.Horizon ?? []).SequenceEqual(left.Horizon ?? []);
    }
}
