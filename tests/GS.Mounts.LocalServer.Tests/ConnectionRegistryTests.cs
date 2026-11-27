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
using GS.Mounts.LocalServer.Sessions;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Per-client connect state (spec section 11.6).</summary>
public sealed class ConnectionRegistryTests
{
    private readonly ConnectionRegistry _registry = new();

    [Fact]
    public void Starts_empty()
    {
        _registry.Count.ShouldBe(0);
        _registry.Contains(1).ShouldBeFalse();
    }

    [Fact]
    public void Counts_each_client_once()
    {
        _registry.Add(1);
        _registry.Add(1);
        _registry.Add(2);

        _registry.Count.ShouldBe(2);
        _registry.Contains(1).ShouldBeTrue();
    }

    [Fact]
    public void Removing_one_client_leaves_the_others()
    {
        _registry.Add(1);
        _registry.Add(2);

        _registry.Remove(1);
        _registry.Remove(99);

        _registry.Count.ShouldBe(1);
        _registry.Contains(2).ShouldBeTrue();
    }

    [Fact]
    public void Can_be_cleared()
    {
        _registry.Add(1);

        _registry.Clear();

        _registry.Count.ShouldBe(0);
    }
}
