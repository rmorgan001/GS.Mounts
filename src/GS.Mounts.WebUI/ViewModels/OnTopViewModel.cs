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

namespace GS.Mounts.WebUI.ViewModels;

/// <summary>
/// "On top" in the header, as in GS Point3D Web: this browser window stays above all others while this tab is the
/// one showing. The window is found by giving the page a title no other window has, for a moment.
/// </summary>
/// <param name="pin">Keeps windows on top.</param>
/// <param name="swapTitle">Sets the page's title and returns the one it replaced.</param>
public sealed class OnTopViewModel(IWindowPin pin, Func<string, Task<string>> swapTitle)
{
    // One change at a time: showing, hiding and clicking can come close together.
    private readonly SemaphoreSlim _changing = new(1, 1);
    private bool _visible = true;
    private bool _pinned;
    private nint _window;

    /// <summary>The user wants the window on top.</summary>
    public bool OnTop { get; private set; }

    /// <summary>The window could not be found, which is so for a browser on another computer.</summary>
    public bool Failed { get; private set; }

    public Task SetAsync(bool on) => ChangeAsync(async () =>
    {
        OnTop = on;
        Failed = false;
        if (await ApplyAsync()) return;
        // The box shows what is so, not what was asked.
        OnTop = false;
        Failed = true;
    });

    /// <summary>The tab has come into view or left it.</summary>
    public Task VisibleAsync(bool visible) => ChangeAsync(async () =>
    {
        _visible = visible;
        await ApplyAsync();
    });

    /// <summary>The page is closing: the window goes back to normal.</summary>
    public Task ReleaseAsync() => ChangeAsync(async () =>
    {
        OnTop = false;
        await ApplyAsync();
    });

    private async Task ChangeAsync(Func<Task> change)
    {
        await _changing.WaitAsync();
        try
        {
            await change();
        }
        finally
        {
            _changing.Release();
        }
    }

    // False if the window should be on top and is not.
    private async Task<bool> ApplyAsync()
    {
        if (!OnTop || !_visible)
        {
            if (_pinned) pin.Pin(_window, false);
            _pinned = false;
            return true;
        }
        if (_pinned) return true;
        if (_window != 0 && pin.Pin(_window, true)) return _pinned = true;

        var title = $"GS Mounts {Guid.NewGuid():N}";
        var previous = await swapTitle(title);
        try
        {
            _window = await pin.FindAndPinAsync(title);
        }
        finally
        {
            await swapTitle(previous);
        }
        return _pinned = _window != 0;
    }
}
