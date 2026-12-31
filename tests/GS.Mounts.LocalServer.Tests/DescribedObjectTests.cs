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
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using GS.Mounts.Abstractions.Com;
using GS.Mounts.Drivers.Simulator;
using GS.Mounts.Drivers.SkyWatcher;
using GS.Mounts.LocalServer.Com;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>GS.Mounts.Api.tlb, which clients are told the mount API's members by, against the program.</summary>
public sealed class DescribedObjectTests
{
    // Every class of ours that is served through an interface of ours. ASCOM's interfaces have ASCOM's description.
    private static readonly (Type Class, Type Face)[] Served =
    [
        .. new[] { typeof(MountApi1).Assembly, typeof(SimulatorApi).Assembly, typeof(SkyWatcherApi).Assembly }
            .SelectMany(a => a.GetTypes())
            .Select(t => (t, t.GetCustomAttribute<ComDefaultInterfaceAttribute>(inherit: false)?.Value!))
            .Where(t => t.Item2?.Assembly.GetName().Name!.StartsWith("GS.Mounts", StringComparison.Ordinal) == true)
    ];

    [Fact]
    public void Each_object_of_the_API_tells_its_clients_what_its_members_are_called()
    {
        Served.Select(s => s.Face).Distinct().Count().ShouldBe(10);

        foreach (var (type, _) in Served) typeof(DescribedObject).IsAssignableFrom(type).ShouldBeTrue(type.Name);
    }

    [Fact]
    public void The_description_file_holds_the_members_of_each_interface_as_the_program_has_them()
    {
        Marshal.ThrowExceptionForHR(LoadTypeLibEx(DescribedObject.Library, 2, out var library));

        foreach (var face in Served.Select(s => s.Face).Distinct())
        {
            var id = face.GUID;
            library.GetTypeInfoOfGuid(ref id, out var type);

            Described(type).ShouldBe(Declared(face), customMessage:
                $"{face.Name}: change the IDL to match, then run Tools/build-typelib.ps1");
        }
    }

    private static string[] Declared(Type face) =>
    [
        .. face.GetProperties().SelectMany(p => new[]
        {
            p.GetMethod is { } get
                ? Line(Id(p), p.Name, "get", Kind(p.PropertyType), get.GetParameters().Select(a => a.ParameterType))
                : null,
            p.SetMethod is { } set
                ? Line(Id(p), p.Name, "set", VarEnum.VT_VOID, set.GetParameters().Select(a => a.ParameterType))
                : null
        }).OfType<string>()
        .Concat(face.GetMethods().Where(m => !m.IsSpecialName).Select(m => Line(
            Id(m), m.Name, "call", Kind(m.ReturnType), m.GetParameters().Select(a => a.ParameterType))))
        .Order(StringComparer.Ordinal)
    ];

    private static string[] Described(ITypeInfo type)
    {
        type.GetTypeAttr(out var attributes);
        var functions = Marshal.PtrToStructure<TYPEATTR>(attributes).cFuncs;
        type.ReleaseTypeAttr(attributes);
        var lines = new List<string>();
        for (var i = 0; i < functions; i++)
        {
            type.GetFuncDesc(i, out var pointer);
            var function = Marshal.PtrToStructure<FUNCDESC>(pointer);
            // IDispatch's own methods, which every one of these begins with.
            if (function.memid < 0x60000000)
            {
                var names = new string[1];
                type.GetNames(function.memid, names, 1, out _);
                var size = Marshal.SizeOf<ELEMDESC>();
                var parameters = Enumerable.Range(0, function.cParams).Select(n => (VarEnum)Marshal
                    .PtrToStructure<ELEMDESC>(function.lprgelemdescParam + (n * size)).tdesc.vt);
                var kind = function.invkind switch
                {
                    INVOKEKIND.INVOKE_PROPERTYGET => "get",
                    INVOKEKIND.INVOKE_PROPERTYPUT => "set",
                    _ => "call"
                };
                lines.Add($"{function.memid} {names[0]} {kind} {(VarEnum)function.elemdescFunc.tdesc.vt}"
                          + $"({string.Join(",", parameters)})");
            }
            type.ReleaseFuncDesc(pointer);
        }
        return [.. lines.Order(StringComparer.Ordinal)];
    }

    private static string Line(int id, string name, string kind, VarEnum result, IEnumerable<Type> parameters) =>
        $"{id} {name} {kind} {result}({string.Join(",", parameters.Select(Kind))})";

    private static int Id(MemberInfo member) => member.GetCustomAttribute<DispIdAttribute>()!.Value;

    private static VarEnum Kind(Type type) => type switch
    {
        _ when type == typeof(void) => VarEnum.VT_VOID,
        _ when type == typeof(int) => VarEnum.VT_I4,
        _ when type == typeof(double) => VarEnum.VT_R8,
        _ when type == typeof(bool) => VarEnum.VT_BOOL,
        _ when type == typeof(string) => VarEnum.VT_BSTR,
        _ when type == typeof(DateTime) => VarEnum.VT_DATE,
        _ when type == typeof(object) => VarEnum.VT_VARIANT,
        _ when type == typeof(IEnumerator) => VarEnum.VT_UNKNOWN,
        _ => VarEnum.VT_DISPATCH
    };

    [DllImport("oleaut32.dll", CharSet = CharSet.Unicode)]
    private static extern int LoadTypeLibEx(string path, int kind, out ITypeLib library);
}
