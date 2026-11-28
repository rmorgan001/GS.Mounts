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

/// <summary>A question put before an action: it runs only on yes, and once for each time asked.</summary>
public sealed class ConfirmViewModel(Func<Task> action)
{
    /// <summary>The question is showing.</summary>
    public bool Asking { get; private set; }

    public void Ask() => Asking = true;

    public void Cancel() => Asking = false;

    public Task ConfirmAsync()
    {
        if (!Asking) return Task.CompletedTask;
        // Closed first, so that a second click finds nothing to answer.
        Asking = false;
        return action();
    }
}
