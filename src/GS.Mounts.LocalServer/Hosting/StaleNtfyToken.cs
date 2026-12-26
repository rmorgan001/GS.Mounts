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
using GS.Mounts.Infrastructure.Support;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>
/// The saved ntfy token after a change of version: it is for the server it was saved for, and is not sent to another
/// (docs/specs/settings-backups.md).
/// </summary>
internal static class StaleNtfyToken
{
    /// <summary>
    /// Removes the token if the settings put in place name another server, now or at an earlier start that could not
    /// remove it. For the start, before anything can send with it. Never throws: the note then keeps its mark, and the
    /// next start tries again.
    /// </summary>
    /// <param name="change">What this start did.</param>
    /// <param name="note">What is still to be done of this change or an earlier one.</param>
    /// <param name="secrets">Where the token is.</param>
    /// <param name="warn">Takes what the user should know: that a token was removed, or what could not be done.</param>
    public static void Remove(
        VersionChangeResult change, VersionChangeNote note, ISecretStore secrets, Action<string> warn)
    {
        if (!change.NtfyServerChanged && !note.RemoveNtfyToken) return;
        try
        {
            if (secrets.Names.Contains(SecretNames.NtfyToken))
            {
                secrets.Set(SecretNames.NtfyToken, null);
                warn("The saved ntfy access token was removed, as it may be for another ntfy server than the one now "
                     + "set. If yours needs one, type it again in Server Settings.");
            }
            else if (secrets.Problem is not null)
            {
                // There may be one in a file that cannot be read for now. To write the file would lose the others too.
                warn("The saved ntfy token may be for another server, and could not be looked for: the saved passwords "
                     + "cannot be read. The next start tries again.");
                return;
            }
        }
        catch (Exception e)
        {
            warn($"The saved ntfy token may be for another server, and could not be removed: {e.Message}. "
                 + "The next start tries again.");
            return;
        }
        Unmark(note, warn);
    }

    /// <summary>
    /// The user has saved a token, which is for the server now set, or has removed it: an older mark is not for it.
    /// </summary>
    /// <param name="note">What is still to be done of a change of version.</param>
    /// <param name="warn">Takes what could not be done.</param>
    public static void Saved(VersionChangeNote note, Action<string> warn) => Unmark(note, warn);

    private static void Unmark(VersionChangeNote note, Action<string> warn)
    {
        if (!note.TokenRemoved())
            warn($"{VersionChangeNote.Name} could not be written, so a saved ntfy access token may be removed at the "
                 + "next start.");
    }
}
