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
namespace GS.Mounts.LocalServer.Com;

/// <summary>
/// The base of every served object (ported from GSServer ObjectBase): counted while alive, identified by an
/// instance id, and released from its slot when COM and the collector have finished with it.
/// </summary>
public abstract class ComObjectBase
{
    private readonly ComContext _context;

    private protected ComObjectBase(ComContext context, int slot)
    {
        _context = context;
        Slot = slot;
        InstanceId = context.Lifetime.ObjectCreated();
    }

    // Not visible to COM clients: the classes expose only their interfaces.
    public int Slot { get; }

    public long InstanceId { get; }

    private protected ComContext Context => _context;

    ~ComObjectBase()
    {
        // An exception here would end the process.
        try
        {
            _context.Slots[Slot].Release(InstanceId);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceError("Releasing instance {0}: {1}", InstanceId, e.Message);
        }
        finally
        {
            _context.Lifetime.ObjectReleased();
        }
    }
}
