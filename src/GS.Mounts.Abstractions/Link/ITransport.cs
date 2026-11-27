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
namespace GS.Mounts.Abstractions.Link;

/// <summary>A byte stream to a mount. Only a link may call it.</summary>
public interface ITransport : IDisposable
{
    /// <summary>The connection is open.</summary>
    bool IsOpen { get; }

    /// <summary>Name for logs and messages.</summary>
    string Description { get; }

    /// <summary>
    /// Identity of the device or address that only one slot may use, or null if it can be shared, as the
    /// simulator can (spec section 14.1).
    /// </summary>
    string? ExclusiveKey { get; }

    /// <summary>Bytes received and not yet read.</summary>
    int BytesToRead { get; }

    /// <summary>Opens the connection.</summary>
    void Open();

    /// <summary>Closes the connection.</summary>
    void Close();

    /// <summary>Sends bytes.</summary>
    void Write(ReadOnlySpan<byte> data);

    /// <summary>Reads what is available, waiting at most the timeout. Returns 0 if nothing arrived.</summary>
    int Read(Span<byte> buffer, TimeSpan timeout);

    /// <summary>Throws away unread bytes.</summary>
    void DiscardInput();
}
