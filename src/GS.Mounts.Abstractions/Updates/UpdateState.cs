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
namespace GS.Mounts.Abstractions.Updates;

/// <summary>What the check has found, for the pages to show. Changes raise <see cref="Changed"/>.</summary>
public sealed class UpdateState
{
    /// <summary>The newest release that is newer than the running version and not skipped, if there is one.</summary>
    public UpdateRelease? Available { get; set; }

    /// <summary>When GitHub was last asked successfully.</summary>
    public DateTimeOffset? LastChecked { get; set; }

    /// <summary>"Up to date", "1.5.0 available", "Failed: timeout" and so on; empty before the first check.</summary>
    public string LastResult { get; set; } = "";

    /// <summary>How the last check ended.</summary>
    public UpdateOutcome Outcome { get; set; }

    /// <summary>The version or the reason that goes with <see cref="Outcome"/>; empty if there is none.</summary>
    public string Detail { get; set; } = "";

    /// <summary>The version the user chose to skip.</summary>
    public string? Skipped { get; set; }

    /// <summary>The version this program is.</summary>
    public string Running { get; set; } = "";

    /// <summary>This is a developer build (Debug, or under a debugger): it never asks, and the page shows the button off.</summary>
    public bool DeveloperBuild { get; set; }

    /// <summary>The check can ask: it is switched on and this is not a developer build.</summary>
    public bool Enabled { get; set; }

    /// <summary>Something changed. Raised on whichever thread made the change.</summary>
    public event Action? Changed;

    /// <summary>Tells those listening that something changed.</summary>
    public void Raise() => Changed?.Invoke();
}
