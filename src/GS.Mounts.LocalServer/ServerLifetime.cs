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
using System.Diagnostics;

namespace GS.Mounts.LocalServer;

/// <summary>Object and lock counting, conditional GC and ExitIf (spec section 11.5).</summary>
internal static class ServerLifetime
{
    private static int _objects;
    private static int _locks;
    private static long _lastCreated;
    private static Timer? _collector;

    public static bool StartedByCom { get; set; }
    public static ManualResetEventSlim Shutdown { get; } = new();

    public static void Start() => _collector = new Timer(_ => Collect(), null, 5000, 5000);

    public static void ObjectCreated()
    {
        Volatile.Write(ref _lastCreated, Stopwatch.GetTimestamp());
        Log.Write($"object created, count={Interlocked.Increment(ref _objects)}");
    }

    public static void ObjectFinalized()
    {
        Log.Write($"object finalized, count={Interlocked.Decrement(ref _objects)}");
        ExitIf();
    }

    public static void Lock(bool on)
    {
        if (on) Interlocked.Increment(ref _locks);
        else Interlocked.Decrement(ref _locks);
        if (!on) ExitIf();
    }

    private static void Collect()
    {
        if (Volatile.Read(ref _objects) == 0) return;
        if (Stopwatch.GetElapsedTime(Volatile.Read(ref _lastCreated)) < TimeSpan.FromSeconds(5)) return;
        GC.Collect(2, GCCollectionMode.Forced, blocking: false);
    }

    private static void ExitIf()
    {
        if (StartedByCom && Volatile.Read(ref _objects) == 0 && Volatile.Read(ref _locks) == 0) Shutdown.Set();
    }
}
