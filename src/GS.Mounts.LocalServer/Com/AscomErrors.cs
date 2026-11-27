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
using ASCOM;
using GS.Mounts.Abstractions.State;
using GS.Mounts.Core.Pointing;
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Com;

public enum MemberKind { Method, Get, Set }

/// <summary>Turns the server's exceptions into the ASCOM ones, whose HRESULTs clients understand.</summary>
public static class AscomErrors
{
    public static Exception Translate(Exception error, string member, MemberKind kind) => error switch
    {
        _ when error.GetType().Namespace == "ASCOM" => error,
        AggregateException { InnerException: { } inner } => Translate(inner, member, kind),
        CapabilityException when kind == MemberKind.Method => new MethodNotImplementedException(member),
        CapabilityException => new PropertyNotImplementedException(member, kind == MemberKind.Set),
        MountParkedException => new ParkedException(error.Message),
        TargetNotSetException => new ValueNotSetException(error.Message),
        ArgumentException => new InvalidValueException(error.Message),
        MountNotConnectedException or ObjectDisposedException => new NotConnectedException(error.Message, error),
        PositionStaleException => new DriverException(error.Message, error),
        SlewException { Reason: SlewFailure.Unreachable } => new InvalidValueException(error.Message),
        SlewException => new DriverException(error.Message, error),
        System.InvalidOperationException => new ASCOM.InvalidOperationException(error.Message, error),
        _ => new DriverException(error.Message, error)
    };
}
