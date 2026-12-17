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
namespace GS.Mounts.WebUI.ViewModels;

/// <summary>What the Overview page shows to set up a phone: a link for each mount, the one to trust this computer, and who is shut out.</summary>
public sealed record PhoneLinks(
    IReadOnlyList<(int Slot, string Url)> Pages, bool Secure, string? TrustUrl, IReadOnlyList<string> LockedOut)
{
    /// <summary>Whether there is anything to show.</summary>
    public bool Any => Pages.Count > 0 || TrustUrl is not null || LockedOut.Count > 0;

    /// <summary>
    /// The links. The secure address is used when there is one; the plain one otherwise. None of them carries the PIN.
    /// </summary>
    /// <param name="secure">The secure address of the hand control list (https://.../hc), or null.</param>
    /// <param name="plain">The plain address of it, or null when the network is not served.</param>
    /// <param name="trust">Where a phone fetches the certificate to trust, or null.</param>
    /// <param name="slots">The mounts that let phones in.</param>
    /// <param name="lockedOut">The addresses shut out for entering wrong PINs.</param>
    public static PhoneLinks For(string? secure, string? plain, string? trust, IEnumerable<int> slots, IReadOnlyList<string> lockedOut)
    {
        var basis = secure ?? plain;
        IReadOnlyList<(int, string)> pages = basis is null ? [] : [.. slots.Select(slot => (slot, $"{basis}/{slot}"))];
        return new PhoneLinks(pages, secure is not null, secure is null ? null : trust, lockedOut);
    }
}
