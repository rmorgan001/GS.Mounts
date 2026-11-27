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
using System.Collections;
using System.Runtime.InteropServices;

namespace GS.Mounts.LocalServer.Com;

/// <summary>IDispatch view of SupportedActions that COM clients can count, index and enumerate.</summary>
[ComVisible(true), Guid("5C2A418C-A4CC-44CF-AC8E-3ADC509F96EF"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
public interface IActionList
{
    [DispId(1)] int Count { get; }
    [DispId(0)] string this[int index] { get; }
    [DispId(-4)] IEnumerator GetEnumerator();
}

[ComVisible(true), Guid("B8E5BD75-853F-49C7-B599-477A3AF20FC1")]
[ClassInterface(ClassInterfaceType.None), ComDefaultInterface(typeof(IActionList))]
public sealed class ActionList(params string[] actions) : IActionList
{
    public int Count => actions.Length;
    public string this[int index] => actions[index];
    public IEnumerator GetEnumerator() => actions.GetEnumerator();
}

/// <summary>
/// An ArrayList whose IDispatch is answered by an <see cref="ActionList"/>. .NET does not expose
/// ArrayList to COM, and ITelescopeV4.SupportedActions must return one (spec section 11.7).
/// </summary>
[ComVisible(true)]
public sealed class DispatchArrayList : ArrayList, ICustomQueryInterface
{
    private static readonly Guid DispatchId = new("00020400-0000-0000-C000-000000000046");
    private readonly ActionList _dispatch;

    public DispatchArrayList(params string[] actions) : base(actions) => _dispatch = new ActionList(actions);

    public CustomQueryInterfaceResult GetInterface(ref Guid iid, out IntPtr ppv)
    {
        ppv = IntPtr.Zero;
        if (iid != DispatchId) return CustomQueryInterfaceResult.NotHandled;
        ppv = Marshal.GetComInterfaceForObject<ActionList, IActionList>(_dispatch);
        return CustomQueryInterfaceResult.Handled;
    }
}
