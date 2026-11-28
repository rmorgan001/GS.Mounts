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

/// <summary>Where PHD2 listens.</summary>
public sealed record PhdSettings
{
    /// <summary>The computer PHD2 runs on.</summary>
    public string Host { get; init; } = "localhost";

    /// <summary>PHD2's usual port; each further instance of PHD2 uses the next.</summary>
    public int Port { get; init; } = 4400;
}

/// <summary>The sequence of one snap port.</summary>
public sealed record SnapPortSettings
{
    /// <summary>The longest exposure or delay, in seconds.</summary>
    public const double LongestSeconds = 86400;
    /// <summary>The most exposures in a sequence.</summary>
    public const int MostLoops = 100000;

    /// <summary>How long the port is on, in seconds.</summary>
    public double TimerSeconds { get; init; } = 1;
    /// <summary>How many exposures.</summary>
    public int Loops { get; init; } = 1;
    /// <summary>The wait after each exposure, in seconds.</summary>
    public double DelaySeconds { get; init; } = 1;
    /// <summary>Ask PHD2 to dither between exposures.</summary>
    public bool Dither { get; init; }
    /// <summary>Dither after every this many exposures.</summary>
    public int DitherEvery { get; init; } = 1;
}

/// <summary>A mount's Snap card.</summary>
public sealed record SnapSettings
{
    /// <summary>The first port.</summary>
    public SnapPortSettings Port1 { get; init; } = new();
    /// <summary>The second port.</summary>
    public SnapPortSettings Port2 { get; init; } = new();
    /// <summary>How far to dither, in guide camera pixels.</summary>
    public double DitherPixels { get; init; } = 1;
    /// <summary>The guiding error that counts as settled, in pixels.</summary>
    public double SettlePixels { get; init; } = 1;
    /// <summary>How long the error must stay that small, in seconds.</summary>
    public double SettleSeconds { get; init; } = 20;
    /// <summary>When to give up waiting, in seconds.</summary>
    public double TimeoutSeconds { get; init; } = 60;

    /// <summary>The settings of port 1 or 2.</summary>
    public SnapPortSettings Port(int port) => port == 1 ? Port1 : Port2;
}
