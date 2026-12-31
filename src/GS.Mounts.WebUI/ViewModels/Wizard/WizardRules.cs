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
using System.Text.Json;
using System.Text.Json.Nodes;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Sites;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;

namespace GS.Mounts.WebUI.ViewModels.Wizard;

/// <summary>What the setup wizard starts a slot with, and what it saves.</summary>
public static class WizardRules
{
    /// <summary>The park position Finish makes for a mount that has none.</summary>
    public const string Home = "Home";

    /// <summary>Half the sidereal rate, in degrees a second.</summary>
    public const double GuideRate = 15.0410671787 / 3600 / 2;

    /// <summary>
    /// The mounts to choose from: the drawing each has in 3D, and whether it is used either way up, equatorial or
    /// alt-azimuth, so that the alignment cannot be told from it.
    /// </summary>
    public static readonly IReadOnlyList<(string Name, Model3DMount Mount, bool EitherWay)> Models =
    [
        ("EQ6-R", Model3DMount.Eq6rPro, false), ("HEQ5", Model3DMount.Heq5Pro, false),
        ("EQ8-R", Model3DMount.Eq8rPro, false), ("EQM-35", Model3DMount.Eqm35Pro, false),
        ("AZ-EQ6", Model3DMount.Eq6rPro, true), ("AZ-GTi", Model3DMount.Eq6rPro, true),
        ("Star Adventurer GTi", Model3DMount.Eq6rPro, false)
    ];

    /// <summary>
    /// The guide rates Finish saves: those the draft has, which are the mount's own or imported ones, as no step asks
    /// for them; half the sidereal rate where there are none.
    /// </summary>
    public static GuideRateSettings GuideRatesFor(WizardDraft draft) =>
        draft.Settings.GuideRates ?? new GuideRateSettings(GuideRate, GuideRate);

    /// <summary>What the wizard may write, as the slot has it: a draft from other values is out of date.</summary>
    public static string Fingerprint(SlotSettings slot) => JsonSerializer.Serialize(new
    {
        slot.DriverId, slot.DisplayName, slot.DriverSettings, slot.Transport, slot.Site,
        // Parking and unparking are not changes of settings.
        Park = slot.Park with { AtPark = false }, slot.HomePosition, slot.Limits, slot.LimitActions, slot.AxisTravel,
        slot.SyncLimitDegrees, slot.GuideRates, slot.Model3D.Mount
        // Added at the end, and nothing where there is none, so that a draft from before it was saved can go on.
    }) + slot.MountModel;

    /// <summary>
    /// Park settings whose chosen name stands for something: none is Default, and with nothing saved a name is the Home
    /// that <see cref="ApplyTo"/> makes. A name that is no longer saved gives way to one that is.
    /// </summary>
    public static ParkSettings Chosen(ParkSettings park) =>
        park.Name is null || park.Positions.Count == 0 || park.Positions.Any(p => p.Name == park.Name)
            ? park
            : park with { Name = park.Positions.Any(p => p.Name == Home) ? Home : park.Positions[0].Name };

    /// <summary>See <see cref="HemisphereTurn.Move"/>.</summary>
    public static SlotSettings Move(SlotSettings draft, double from, double to, bool mirrored) =>
        HemisphereTurn.Move(draft, from, to, mirrored);

    /// <summary>See <see cref="HemisphereTurn.MadeFor"/>.</summary>
    public static double MadeFor(SlotSettings slot, double latitude) => HemisphereTurn.MadeFor(slot, latitude);

    // What a slot leaves unsaid, said as the steps show it, so that Finish saves what was on the screen.
    private static SlotSettings Shown(SlotSettings slot)
    {
        return slot with
        {
            // A name that names nothing is Default, where the mount parks now.
            Park = slot.Park with { Name = DefaultPark.Stored(DefaultPark.NameOf(slot.Park)) },
            Limits = slot.Limits ?? new LimitSettings(0, 15, 15),
            SyncLimitDegrees = slot.SyncLimitDegrees ?? 30
        };
    }

    /// <summary>A draft for a slot: a new slot with the wizard's defaults, a configured one as it is.</summary>
    public static WizardDraft Start(int slot, SlotSettings saved, DateTime nowUtc) => new WizardDraft(slot, 1, nowUtc,
        saved.IsConfigured
            ? Shown(saved)
            : saved with
            {
                DisplayName = $"GS Mount {slot}",
                // A new mount parks at home unless Default is chosen for it, which leaves the name null.
                Park = Chosen(saved.Park with { Name = saved.Park.Name ?? Home }),
                // The question on meridian flips changes the GoTo side only when it is answered, and no step changes
                // the small move or the margin: a slot that has them keeps them.
                Limits = (saved.Limits ?? new LimitSettings()) with
                {
                    MinimumAltitudeDegrees = 0, HourAngleLimitEastDegrees = 15, HourAngleLimitWestDegrees = 15
                },
                LimitActions = new LimitActionSettings
                {
                    TrackingLimitMarginMinutes = saved.LimitActions.TrackingLimitMarginMinutes
                },
                SyncLimitDegrees = 30
            })
    {
        Basis = Fingerprint(saved),
        ModelName = saved.IsConfigured ? ModelOf(saved) : null,
        // A configured slot with a site of its own keeps it to itself.
        ThisMountOnly = saved.Site?.Mode == SiteMode.Custom
    };

    // The model chosen for a slot, if it can have the slot's alignment. Where none was ever saved, the German mount used
    // no other way that is drawn as the slot's is.
    private static string? ModelOf(SlotSettings saved)
    {
        var mode = ModeOf(saved);
        var german = mode == AlignmentMode.GermanPolar;
        return saved.MountModel is { } chosen
            ? Models.FirstOrDefault(m =>
                m.Name == chosen && (german || m.EitherWay && mode == AlignmentMode.AltAz)).Name
            : german ? Models.FirstOrDefault(m => !m.EitherWay && m.Mount == saved.Model3D.Mount).Name : null;
    }

    /// <summary>The slot as Finish saves it.</summary>
    /// <param name="draft">The wizard's work.</param>
    /// <param name="latest">The slot as saved now, whose other settings are kept.</param>
    /// <param name="latitude">The chosen site's, which a fork's home depends on.</param>
    public static SlotSettings ApplyTo(WizardDraft draft, SlotSettings latest, double latitude)
    {
        var own = draft.Settings;
        // The slot as saved now, with the wizard's own answers and what was imported, and nothing else of the draft's:
        // anything changed elsewhere since the draft was begun stays changed.
        var next = Imported(draft, latest) with
        {
            DriverId = own.DriverId,
            DisplayName = own.DisplayName,
            DriverSettings = (JsonObject)own.DriverSettings.DeepClone(),
            Transport = own.Transport,
            Site = own.Site,
            Park = own.Park,
            HomePosition = own.HomePosition,
            Limits = own.Limits,
            LimitActions = own.LimitActions,
            AxisTravel = own.AxisTravel,
            SyncLimitDegrees = own.SyncLimitDegrees,
            Model3D = latest.Model3D with { Mount = own.Model3D.Mount },
            MountModel = draft.ModelName ?? "",
            GuideRates = GuideRatesFor(draft)
        };
        var mode = ModeOf(own);
        var park = next.Park;
        if (park.Positions.Count == 0)
        {
            var home = next.HomePosition
                       ?? DefaultPositions.Home(new AxisGeometry(new GeometryOptions(mode, latitude)));
            // Default, if that was chosen, stays chosen.
            park = park with { Positions = [new ParkPosition(Home, home)], Name = park.Name is null ? null : Home };
        }
        // What belongs to the mount that was there does not go with another.
        if (latest.IsConfigured && latest.DriverId != own.DriverId)
            next = next with
            {
                AutoHomeSensor = own.AutoHomeSensor,
                DecBacklashSteps = draft.Imported.Contains(ImportGroup.Guiding) ? next.DecBacklashSteps : 0,
                RaTrackingOffset = 0, Pec = next.Pec with { PlayOnConnect = false }
            };
        else if (latest.IsConfigured && mode != ModeOf(latest))
            next = next with { AutoHomeSensor = own.AutoHomeSensor };
        // A watchdog told to park at a position that has gone parks at the chosen one. Default has not gone.
        if (next.Watchdog.ParkName is { } watched
            && DefaultPark.Find(park, watched, DefaultPark.Position(mode, latitude)) is null)
            next = next with { Watchdog = next.Watchdog with { ParkName = null } };
        // The mount is taken to stand at home, not where it was last parked.
        return next with
        {
            Park = park with
            {
                AtPark = false, Turned = false, South = latitude < 0,
                Latitude = mode == AlignmentMode.Polar ? latitude : null
            }
        };
    }

    // What an import put in the draft beyond the settings the wizard asks for.
    private static SlotSettings Imported(WizardDraft draft, SlotSettings latest)
    {
        var (own, next) = (draft.Settings, latest);
        if (draft.Imported.Contains(ImportGroup.Park)) next = next with { AutoHomeSensor = own.AutoHomeSensor };
        if (draft.Imported.Contains(ImportGroup.Guiding))
            next = next with
            {
                GuidePulses = own.GuidePulses, MoveRates = own.MoveRates, MinPulseRaMs = own.MinPulseRaMs,
                MinPulseDecMs = own.MinPulseDecMs, DecBacklashSteps = own.DecBacklashSteps
            };
        if (draft.Imported.Contains(ImportGroup.Limits))
            next = next with
            {
                NoSyncPastMeridian = own.NoSyncPastMeridian,
                PositionJumpAllowanceDegrees = own.PositionJumpAllowanceDegrees
            };
        return next;
    }

    /// <summary>
    /// The draft for another driver or alignment. Angles saved for one kind of mount point elsewhere on another, so
    /// park positions, home, axis travel and the limits' park choices are dropped, and come back with the saved kind.
    /// Default is worked out for the new kind, so a choice of it stays.
    /// </summary>
    public static SlotSettings Retype(SlotSettings draft, SlotSettings saved, string? driver, AlignmentMode mode)
    {
        if (driver == draft.DriverId && mode == ModeOf(draft)) return draft;
        var settings = driver == draft.DriverId ? (JsonObject)draft.DriverSettings.DeepClone() : [];
        settings["mountType"] = mode.ToString();
        var next = draft with { DriverId = driver, DriverSettings = settings };
        if (saved.IsConfigured && driver == saved.DriverId && mode == ModeOf(saved))
            return next with
            {
                DriverSettings = (JsonObject)saved.DriverSettings.DeepClone(), Park = Shown(saved).Park,
                HomePosition = saved.HomePosition, AxisTravel = saved.AxisTravel, LimitActions = saved.LimitActions,
                AutoHomeSensor = saved.AutoHomeSensor
            };
        var actions = draft.LimitActions;
        static (LimitAction Action, string? Park) Left(LimitAction action, string? park) =>
            DefaultPark.Is(park) ? (action, park)
            : (action == LimitAction.Park ? LimitAction.StopTracking : action, null);
        var (meridian, meridianPark) = Left(actions.Meridian, actions.MeridianPark);
        var (horizon, horizonPark) = Left(actions.Horizon, actions.HorizonPark);
        return next with
        {
            Park = draft.Park with
            {
                Positions = [], Name = draft.Park.Name is null ? null : Home,
                TrackAfterUnpark = mode != AlignmentMode.AltAz
            },
            HomePosition = null,
            AutoHomeSensor = null,
            AxisTravel = null,
            LimitActions = actions with
            {
                Meridian = meridian, MeridianPark = meridianPark, Horizon = horizon, HorizonPark = horizonPark
            }
        };
    }

    /// <summary>See <see cref="HemisphereTurn.ModeOf"/>.</summary>
    public static AlignmentMode ModeOf(SlotSettings slot) => HemisphereTurn.ModeOf(slot);

    /// <summary>
    /// The longitude meant when its sign disagrees with the computer's time zone by more than three hours, or null.
    /// </summary>
    public static double? SuggestedLongitude(double longitude, TimeSpan utcOffset) =>
        SiteCheck.SuggestedLongitude(longitude, utcOffset);

    /// <summary>The step, 1 to 4, that shows a problem with a setting.</summary>
    public static int StepOf(string problemField) => problemField.Split('.', '[')[0] switch
    {
        "displayName" or "driverId" or "driverSettings" or "transport" => 1,
        "site" => 2,
        "park" or "homePosition" => 3,
        _ => 4
    };
}
