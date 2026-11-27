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
using GS.Mounts.Abstractions.Link;
using GS.Mounts.Core.Domain;
using GS.Mounts.Infrastructure.Link;

namespace GS.Mounts.Drivers.Tests;

public sealed class NoLinkLog : ILinkLog
{
    public void Add(in LinkLogEntry entry) { }
}

/// <summary>For tests that need a driver attached but send nothing.</summary>
public sealed class NoLink : IMountLink
{
    public LinkState State => LinkState.Disconnected;
    public LinkStatistics Statistics => throw new NotSupportedException();
    public void Submit(MountRequest request) => throw new NotSupportedException();
    public void SubmitGroup(IReadOnlyList<MountRequest> requests) => throw new NotSupportedException();
    public IDisposable ReserveExpress(long dueTimestamp) => throw new NotSupportedException();
    public void EmergencyShutdown(Action submitStops, TimeSpan deadline) => throw new NotSupportedException();
}
