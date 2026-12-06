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

namespace GS.Mounts.LocalServer.Voice;

/// <summary>The sound card's beep through the console, on a thread of its own as it holds the caller for the tone.</summary>
public sealed class ConsoleBeeper : IBeeper
{
    /// <inheritdoc />
    public void Beep(int frequency, int milliseconds) =>
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                Console.Beep(frequency, milliseconds);
            }
            catch (Exception e) when (e is PlatformNotSupportedException or IOException or InvalidOperationException)
            {
                // No sound device or console: there is nothing to say.
            }
        });
}
