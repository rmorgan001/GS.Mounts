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
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Class factories and the base of every served object, within this process.</summary>
public sealed class ComHostingTests : IDisposable
{
    private static readonly Guid Unknown = new("00000000-0000-0000-C000-000000000046");

    private readonly SessionHarness _h = new();
    private readonly ServerLifetime _lifetime;
    private readonly ComContext _context;

    public ComHostingTests()
    {
        _lifetime = new ServerLifetime(_h.Clock, true, () => false, () => null, () => { });
        _context = new ComContext(_lifetime, _h.Slots, _h.Monitor, _h.Settings, _h.Clock);
    }

    public void Dispose()
    {
        _lifetime.Dispose();
        _h.Dispose();
    }

    [Fact]
    public void A_factory_creates_the_object_and_hands_out_the_interface()
    {
        var factory = new ClassFactory(ComClasses.All[0], _context);
        var requested = Unknown;

        var result = factory.CreateInstance(IntPtr.Zero, ref requested, out var pointer);

        result.ShouldBe(0);
        pointer.ShouldNotBe(IntPtr.Zero);
        _lifetime.Objects.ShouldBe(1);
        Marshal.Release(pointer);
    }

    [Fact]
    public void Aggregation_is_refused()
    {
        var factory = new ClassFactory(ComClasses.All[0], _context);
        var requested = Unknown;

        var result = factory.CreateInstance(new IntPtr(1), ref requested, out var pointer);

        result.ShouldBe(unchecked((int)0x80040110));
        pointer.ShouldBe(IntPtr.Zero);
        _lifetime.Objects.ShouldBe(0);
    }

    [Fact]
    public void An_interface_the_object_lacks_is_refused()
    {
        var factory = new ClassFactory(ComClasses.All[0], _context);
        var requested = Guid.NewGuid();

        var result = factory.CreateInstance(IntPtr.Zero, ref requested, out var pointer);

        result.ShouldBe(unchecked((int)0x80004002));
        pointer.ShouldBe(IntPtr.Zero);
    }

    [Fact]
    public void LockServer_counts()
    {
        var factory = new ClassFactory(ComClasses.All[0], _context);
        factory.LockServer(true);
        _lifetime.ObjectCreated();
        _lifetime.ObjectReleased();
        _lifetime.ShutdownRequested.IsSet.ShouldBeFalse();

        factory.LockServer(false);

        _lifetime.ShutdownRequested.IsSet.ShouldBeTrue();
    }

    [Fact]
    public void Each_telescope_class_serves_its_own_slot()
    {
        foreach (var served in ComClasses.All.Where(c => c.IsTelescope))
            ((TelescopeComBase)served.Create(_context)).Slot.ShouldBe(served.Slot);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private long ConnectAndForget()
    {
        var telescope = new Telescope1(_context);
        _h.Slots[1].Connect(telescope.InstanceId);
        return telescope.InstanceId;
    }

    [Fact]
    public void An_object_collected_without_disconnecting_is_released()
    {
        var client = ConnectAndForget();

        SessionHarness.Until(() =>
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            return _lifetime.Objects == 0 && !_h.Slots[1].IsOpen;
        }, "the object to be released");

        _h.Slots[1].IsConnected(client).ShouldBeFalse();
    }
}
