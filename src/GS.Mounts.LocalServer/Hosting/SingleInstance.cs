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
namespace GS.Mounts.LocalServer.Hosting;

/// <summary>One server at a time, held by a named mutex.</summary>
public static class SingleInstance
{
    /// <summary>
    /// Takes the mutex, waiting for a server that is closing to let it go. Null if another keeps it. Dispose the
    /// result on the same thread.
    /// </summary>
    public static IDisposable? TryEnter(string name, TimeSpan wait)
    {
        var mutex = new Mutex(false, name);
        try
        {
            if (mutex.WaitOne(wait)) return new Held(mutex);
        }
        catch (AbandonedMutexException)
        {
            // The last holder ended without releasing it, so it is ours.
            return new Held(mutex);
        }
        mutex.Dispose();
        return null;
    }

    private sealed class Held(Mutex mutex) : IDisposable
    {
        public void Dispose()
        {
            mutex.ReleaseMutex();
            mutex.Dispose();
        }
    }
}
