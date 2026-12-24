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
using Microsoft.AspNetCore.Http;

namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// Keeps out requests made by a page of another site. Listening on this computer only is not enough: a browser here
/// will make a request, or open a web socket, to this address for any page it shows, and sends that page's own site
/// as the origin. A request with no origin (an application, a script) is not from a page, and is let in.
/// </summary>
public static class OriginGuard
{
    /// <summary>Answers 403 to a request whose origin is not this server's own address.</summary>
    public static Task Check(HttpContext context, Func<Task> next)
    {
        if (!IsOwn(context.Request))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }
        return next();
    }

    /// <summary>Whether a request is from a page of this server, or from no page at all.</summary>
    internal static bool IsOwn(HttpRequest request) =>
        !request.Headers.TryGetValue("Origin", out var origin) || IsOwn(request, origin.ToString());

    // The origin of a page of this server is the address the request was made to.
    private static bool IsOwn(HttpRequest request, string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri)
        && string.Equals(uri.Scheme, request.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(uri.Authority, request.Host.Value, StringComparison.OrdinalIgnoreCase);
}
