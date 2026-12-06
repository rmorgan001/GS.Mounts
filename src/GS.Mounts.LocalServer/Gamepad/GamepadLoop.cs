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
namespace GS.Mounts.LocalServer.Gamepad;

/// <summary>Looks at the gamepad about thirty times a second until disposed.</summary>
public sealed class GamepadLoop : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _running;

    /// <summary>Starts looking.</summary>
    public GamepadLoop(GamepadController controller)
    {
        _running = Task.Run(async () =>
        {
            using var every = new PeriodicTimer(TimeSpan.FromMilliseconds(30));
            try
            {
                while (await every.WaitForNextTickAsync(_stop.Token))
                {
                    try
                    {
                        await controller.PollAsync();
                    }
                    catch (Exception)
                    {
                        // A look that fails is made again at the next tick; a pad must not end the server.
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Disposed.
            }
        });
    }

    /// <summary>Stops looking.</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _running.Wait(TimeSpan.FromSeconds(5));
        _stop.Dispose();
    }
}
