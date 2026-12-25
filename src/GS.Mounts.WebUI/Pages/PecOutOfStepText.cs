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
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Localization;
using Microsoft.Extensions.Localization;

namespace GS.Mounts.WebUI.Pages;

/// <summary>
/// What is said of a PEC curve that is out of step with the worm, the same on every page that says it: first why, as
/// far as the server knows, then what to do about it.
/// </summary>
public static class PecOutOfStepText
{
    /// <summary>
    /// The sentence that says why. With no reason given, only what is known is said: that the step count has started
    /// afresh since the curve was made.
    /// </summary>
    public static string Why(IStringLocalizer<Strings> text, PecOutOfStep why) =>
        text["PecWhy" + (why == PecOutOfStep.None ? PecOutOfStep.NotKnown : why)];

    /// <summary>The note under the curve on the PEC tab.</summary>
    public static string Note(IStringLocalizer<Strings> text, PecOutOfStep why) =>
        text["PecOutOfSync", Why(text, why)];

    /// <summary>What the PEC tab asks before it plays the curve all the same.</summary>
    public static string Question(IStringLocalizer<Strings> text, PecOutOfStep why, string curve) =>
        // An imported curve was never in step here: it is resynced first, not captured again.
        why == PecOutOfStep.Imported
            ? text["PecImportedQuestion", curve]
            : text["PecOutOfSyncQuestion", curve, Why(text, why)];

    /// <summary>What the Actions card and the phone's page ask before they play it, with no room for its name.</summary>
    public static string ShortQuestion(IStringLocalizer<Strings> text, PecOutOfStep why) =>
        text["PecOutOfSyncShort", Why(text, why)];
}
