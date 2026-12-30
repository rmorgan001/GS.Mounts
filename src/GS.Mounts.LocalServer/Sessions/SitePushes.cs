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
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;

namespace GS.Mounts.LocalServer.Sessions;

/// <summary>What one client's push of a site did. Never changed: a new one takes its place.</summary>
public sealed record SitePush
{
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
}

/// <summary>
/// The sites that ASCOM clients write to one slot. Programs set latitude, longitude and height in three calls, often
/// in different seconds: together they are one push, and the copy of the site it gives the slot has one name.
/// </summary>
/// <remarks>
/// The lock here is taken before the settings', never after. A save ends in <see cref="MountSession.ApplySettings"/>
/// on the saving thread, with the lock held: neither that, nor a page, nor the alert watcher may wait for it.
/// </remarks>
public sealed class SitePushes(SessionServices services, int slot) : IDisposable
{
    // Counted from the push's first change.
    private static readonly TimeSpan OnePush = TimeSpan.FromSeconds(60);

    private readonly TimeProvider _time = services.SiteTime ?? services.Time;
    // Held over a save, so that what is remembered is what was saved last.
    private readonly Lock _gate = new();
    // Written with _gate held, and read without it. The two are changed as one, so that whoever reads them without the
    // lock never has one from before a save and the other from after it.
    private volatile Known _known = new(null, null);

    // The latest push that was saved, and the one being saved, which is known before its site can be read.
    private sealed record Known(SitePush? Latest, SitePush? Saving);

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
        lock (_gate)
        {
            SitePush? made = null;
            var returned = false;
            try
            {
                // Laid over the site as it is when saved, so that another value written meanwhile stays.
                settings.UpdateSlot(slot, s =>
                {
                    var was = present(s);
                    var now = change(was);
                    // Compared before the name is put on: that always differs.
                    if (now == was) return s;
                    var push = GoesOn(client, s.Site) ?? Begun(client, s.Site, was);
                    // The horizon belongs to the spot: it stays unless the client has moved the mount.
                    var values = (now with { Name = push.Name }).WithHorizonOf(was);
                    made = push with
                    {
                        Left = SlotSite.Of(values) with { SiteBefore = push.SiteBefore }, Values = values
                    };
                    // Before the settings have the site, so that nobody reads it and finds no push.
                    _known = _known with { Saving = made };
                    return s with { Site = made.Left };
                });
                returned = true;
            }
            finally
            {
                // A save that throws may have saved all the same, if it was one of those told of it that failed. If
                // not, what was remembered stays.
                if (made is not null)
                    _known = new(
                        returned || Stands(made, settings.GetSlot(slot).Site) ? made : _known.Latest, null);
            }
            return made is not null;
        }
    }

    /// <summary>Forgets the push: its notice ends with the session.</summary>
    public void Dispose()
    {
        // After a save under way, which would otherwise put its push back.
        lock (_gate) _known = new(null, null);
    }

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
