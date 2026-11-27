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
namespace GS.Mounts.LocalServer;

/// <summary>Spike-only synchronous file log next to the exe.</summary>
internal static class Log
{
    private static readonly Lock Gate = new();
    private static readonly string FilePath = Path.Combine(AppContext.BaseDirectory, "spike.log");

    public static void Write(string message)
    {
        var line = $"{DateTime.UtcNow:HH:mm:ss.fff} pid={Environment.ProcessId} tid={Environment.CurrentManagedThreadId} " +
                   $"{Thread.CurrentThread.GetApartmentState()} {message}{Environment.NewLine}";
        lock (Gate) File.AppendAllText(FilePath, line);
    }
}
