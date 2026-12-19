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
namespace GS.Mounts.Core.Astronomy;

/// <summary>Which star the pole-star clock shows.</summary>
public enum PoleStarChoice
{
    /// <summary>Polaris in the north, Sigma Octantis in the south.</summary>
    Auto,
    /// <summary>Polaris.</summary>
    Polaris,
    /// <summary>Sigma Octantis.</summary>
    SigmaOctantis
}

/// <summary>Where the dial's zero is and which way it runs.</summary>
public enum ReticleConvention
{
    /// <summary>As Sky-Watcher polar scopes and SynScan hand controllers. Provisional until it is checked against one.</summary>
    SkyWatcher,
    /// <summary>The sky as seen looking at the pole, whatever the polar scope does to the image.</summary>
    DirectSkyView,
    /// <summary>The Sky-Watcher dial turned by the custom rotation.</summary>
    Custom
}

/// <summary>How the polar scope shows the sky.</summary>
public enum ImageOrientation
{
    /// <summary>Turned through 180 degrees.</summary>
    Inverted,
    /// <summary>The right way up.</summary>
    Erect,
    /// <summary>Mirrored.</summary>
    Mirrored
}
