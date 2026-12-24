/* Copyright(C) 2019-2026 Rob Morgan (robert.morgan.e@gmail.com). Licensed under the GNU GPL v3 or later. */
namespace GS.Mounts.Abstractions.Drivers;

/// <summary>A mount's supply, as its controller reports it.</summary>
/// <param name="Volts">The voltage now, or null on a controller that gives none.</param>
/// <param name="ReportedLow">
/// The controller has said that the supply was low, and it has not been read at <see cref="LowVolts"/> or above since:
/// its report outlasts the dip, but not a supply found good again.
/// </param>
public sealed record SupplyReading(double? Volts, bool ReportedLow)
{
    /// <summary>A 12 volt supply under this is warned of.</summary>
    public const double LowVolts = 11.0;

    // Anything under this is not a 12 volt supply to begin with.
    private const double NotTwelveVolts = 6;

    /// <summary>The supply wants looking at.</summary>
    public bool Low => ReportedLow || Volts is >= NotTwelveVolts and < LowVolts;
}

/// <summary>A driver of mounts that may report their supply.</summary>
public interface ISupplyVoltage
{
    /// <summary>Asks the mount. Reads through the link, so not for frequent use.</summary>
    SupplyReading ReadSupply();
}
