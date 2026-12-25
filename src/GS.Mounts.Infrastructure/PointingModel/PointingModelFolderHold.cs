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
using System.Collections.Concurrent;

namespace GS.Mounts.Infrastructure.PointingModel;

/// <summary>The folder is another service's now: the one that asked may no longer read or write it.</summary>
internal sealed class PointingModelFolderTakenException()
    : Exception("The pointing model's files have been taken by a later connection");

/// <summary>
/// One service's hold on a mount's folder of pointing model files. One service has the folder at a time, the one that
/// took it last, and only that one reads and writes it. A service whose worker outlasts its dispose, at a long fit,
/// keeps the folder until the mount's next connection takes it: from then on it can do nothing more to the files.
/// Whatever it is writing at that moment is finished first, so that no file, and no run of writes that belong
/// together, is left in part.
/// </summary>
internal sealed class PointingModelFolderHold
{
    // The gate and the holder of one folder, shared by every service made for it. One for each folder ever used, and
    // never taken out: there are as many as there are mounts.
    private sealed class Folder
    {
        public readonly Lock Gate = new();
        public PointingModelFolderHold? Holder;
        public int Waiting;
    }

    private static readonly ConcurrentDictionary<string, Folder> Folders = new(StringComparer.OrdinalIgnoreCase);

    private readonly Folder _folder;
    private volatile bool _had;

    /// <summary>A hold on a folder, which is not taken until <see cref="Take"/> is called.</summary>
    public PointingModelFolderHold(string folder) =>
        _folder = Folders.GetOrAdd(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), _ => new Folder());

    /// <summary>
    /// Takes the folder from whichever service has it, once what that one is writing at this moment has ended.
    /// </summary>
    /// <param name="wait">How long to wait for a write under way to end.</param>
    /// <returns>Whether the folder was taken. When not, it is still the other's.</returns>
    public bool Take(TimeSpan wait)
    {
        if (!_folder.Gate.TryEnter())
        {
            Interlocked.Increment(ref _folder.Waiting);
            try
            {
                if (!_folder.Gate.TryEnter(wait)) return false;
            }
            finally
            {
                Interlocked.Decrement(ref _folder.Waiting);
            }
        }

        try
        {
            _folder.Holder = this;
            _had = true;
            return true;
        }
        finally
        {
            _folder.Gate.Exit();
        }
    }

    /// <summary>Whether this hold had the folder and another has taken it since.</summary>
    public bool Lost => _had && !ReferenceEquals(Volatile.Read(ref _folder.Holder), this);

    /// <summary>Whether a service is waiting to take the folder, for a write under way to end. For tests.</summary>
    public bool Awaited => Volatile.Read(ref _folder.Waiting) > 0;

    /// <summary>
    /// Begins a read or write of the folder, or a run of them that belong together. Until the scope is disposed the
    /// folder cannot be taken. May be entered again inside itself.
    /// </summary>
    /// <exception cref="PointingModelFolderTakenException">The folder is not this hold's.</exception>
    public Scope Enter()
    {
        _folder.Gate.Enter();
        if (ReferenceEquals(_folder.Holder, this)) return new Scope(_folder.Gate);
        _folder.Gate.Exit();
        throw new PointingModelFolderTakenException();
    }

    /// <summary>
    /// As <see cref="Enter()"/>. With no hold, as when the files are used outside a service, there is nothing to wait
    /// for and nothing to refuse.
    /// </summary>
    public static Scope Enter(PointingModelFolderHold? hold) => hold?.Enter() ?? default;

    /// <summary>Gives the folder up, if it is still this hold's: its service's worker has ended.</summary>
    public void Release()
    {
        lock (_folder.Gate)
        {
            if (ReferenceEquals(_folder.Holder, this)) _folder.Holder = null;
        }
    }

    /// <summary>A read or write under way.</summary>
    public readonly struct Scope(Lock? gate) : IDisposable
    {
        /// <summary>The read or write has ended.</summary>
        public void Dispose() => gate?.Exit();
    }
}
