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
namespace GS.Mounts.Infrastructure.Phd;

/// <summary>What the drift alignment asks of PHD2: <see cref="Phd2Client"/>, or a stand-in for it.</summary>
public interface IPhdGuide : IDisposable
{
    /// <summary>A guide frame's errors with the time PHD2 took it.</summary>
    event Action<PhdSample>? Sample;

    /// <summary>Something PHD2 reported by itself.</summary>
    event Action<PhdEvent>? Notice;

    /// <summary>An event as PHD2 sent it, for the log.</summary>
    event Action<PhdReport>? Report;

    /// <summary>A picture PHD2 took while it looped.</summary>
    event Action<PhdPicture>? Picture;

    /// <summary>PHD2's version, or null until it has said: it does as the connection is made.</summary>
    string? Version { get; }

    /// <summary>Ends when the connection does.</summary>
    Task Closed { get; }

    /// <summary>Arc seconds of sky in one guide camera pixel.</summary>
    Task<double> GetPixelScaleAsync(CancellationToken cancellationToken = default);

    /// <summary>How long PHD2 exposes each frame, in milliseconds.</summary>
    Task<double> GetExposureAsync(CancellationToken cancellationToken = default);

    /// <summary>PHD2's state.</summary>
    Task<string> GetAppStateAsync(CancellationToken cancellationToken = default);

    /// <summary>PHD2 is connected to its camera and mount.</summary>
    Task<bool> GetConnectedAsync(CancellationToken cancellationToken = default);

    /// <summary>PHD2 has a calibration.</summary>
    Task<bool> GetCalibratedAsync(CancellationToken cancellationToken = default);

    /// <summary>How PHD2 guides in declination.</summary>
    Task<string> GetDecGuideModeAsync(CancellationToken cancellationToken = default);

    /// <summary>Sets how PHD2 guides in declination.</summary>
    Task SetDecGuideModeAsync(string mode, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts exposures. Gives the number of this loop, which the pictures PHD2 reports after its answer carry
    /// (<see cref="PhdPicture.Loop"/>).
    /// </summary>
    Task<int> LoopAsync(CancellationToken cancellationToken = default);

    /// <summary>Picks a guide star.</summary>
    Task<(double X, double Y)> FindStarAsync(CancellationToken cancellationToken = default);

    /// <summary>Starts guiding, without calibrating, and waits until PHD2 has settled.</summary>
    Task GuideAsync(double settlePixels, double settleSeconds, double timeoutSeconds,
        CancellationToken cancellationToken = default);

    /// <summary>Stops guiding and exposures.</summary>
    Task StopCaptureAsync(CancellationToken cancellationToken = default);
}
