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
using System.Net;
using System.Net.Mime;
using Microsoft.AspNetCore.Http;

namespace GS.Mounts.LocalServer.Web;

/// <summary>
/// What a phone or tablet on the network may reach. This computer is let through as it always was. From the network
/// only the hand control pages and the circuit behind them are served, and only to a device that has entered the PIN:
/// every other page is not there. The pages' own files (scripts, styles, pictures) hold nothing, so they are served
/// without it, and so the PIN keypad can be a page of its own. They are told by where they are kept, never by how a
/// name ends: a route of the application may end in anything.
/// </summary>
public sealed class LanGuard(
    AccessPin pin, Func<bool> lanEnabled, Func<int, bool> phoneAccess, Func<int?>? httpsPort = null,
    Action<string, string>? onPin = null)
{
    /// <summary>The path the PIN is posted to.</summary>
    public const string PinPath = "/hc/pin";

    /// <summary>The path the local authority's certificate is given at, to be trusted by a phone.</summary>
    public const string AuthorityPath = "/ca.crt";

    /// <summary>What a phone reads to put the hand control on its home screen: public, it holds no setting.</summary>
    public const string ManifestPath = "/hc.webmanifest";

    /// <summary>Lets a request through, answers it, or turns it away.</summary>
    public async Task Check(HttpContext context, Func<Task> next)
    {
        // This computer, asking by a name of its own: a page of another site pointed here is treated as the network.
        if (IsThisComputer(context.Connection.RemoteIpAddress) && GS.Mounts.WebUI.PhoneAccess.IsOwnName(context.Request.Host.Host))
        {
            await next().ConfigureAwait(false);
            return;
        }
        if (!lanEnabled())
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        var path = context.Request.Path.Value ?? "/";
        if (path.Contains("..", StringComparison.Ordinal))
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (path == PinPath)
        {
            if (context.Request.Method == HttpMethods.Post) await Enter(context).ConfigureAwait(false);
            else context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (path == AuthorityPath)
        {
            if (context.Request.Method == HttpMethods.Get) await next().ConfigureAwait(false);
            else context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        if (IsStatic(path))
        {
            // Read, never written to.
            if (context.Request.Method == HttpMethods.Get || context.Request.Method == HttpMethods.Head) await next().ConfigureAwait(false);
            else context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        var handControl = path == "/hc" || path.StartsWith("/hc/", StringComparison.Ordinal);
        var circuit = path == "/_blazor" || path.StartsWith("/_blazor/", StringComparison.Ordinal);
        if (!handControl && !circuit)
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }
        // With the secure pages on, the hand control is only served over them. What a phone needs before it can trust the
        // server (the certificate, the manifest, the scripts) was let through above, on the plain address.
        if (handControl && !context.Request.IsHttps && httpsPort?.Invoke() is { } securePort
            && (context.Request.Method == HttpMethods.Get || context.Request.Method == HttpMethods.Head))
        {
            var host = context.Request.Host;
            context.Response.StatusCode = StatusCodes.Status307TemporaryRedirect;
            context.Response.Headers.Location =
                $"https://{new HostString(host.Host, securePort)}{context.Request.PathBase}{context.Request.Path}{context.Request.QueryString}";
            return;
        }
        if (pin.Valid(context.Request.Cookies[AccessPin.CookieName]))
        {
            // A mount that is off for phones is not there, whatever the phone has shown.
            if (handControl && path.Length > "/hc/".Length - 1 && path.StartsWith("/hc/", StringComparison.Ordinal)
                && !MountAllowed(path["/hc/".Length..]))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }
            await next().ConfigureAwait(false);
            return;
        }
        if (circuit)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
        context.Response.ContentType = MediaTypeNames.Text.Html + "; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        await context.Response.WriteAsync(PinPage.Html).ConfigureAwait(false);
    }

    private async Task Enter(HttpContext context)
    {
        // The keypad posts to the address it came from. A page of another site, open in a browser on this network or
        // on this computer, says so in its origin: its guesses are not taken, and are counted against nobody. A page
        // that has given its own name this server's address (DNS rebinding) posts to the name it came from, and its
        // origin says nothing against it. The name does: it is neither an address nor a name of this computer, which
        // are the ways a phone is given this server.
        if (!OriginGuard.IsOwn(context.Request) || !GS.Mounts.WebUI.PhoneAccess.IsOwnName(context.Request.Host.Host))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        string? entered = null;
        if (context.Request.HasFormContentType && context.Request.ContentLength is <= 64)
        {
            var form = await context.Request.ReadFormAsync().ConfigureAwait(false);
            entered = form["pin"].ToString();
        }
        var address = context.Connection.RemoteIpAddress?.MapToIPv4().ToString() ?? "unknown";
        var result = pin.Enter(address, entered);
        // Who tried and how it went; never what was typed.
        onPin?.Invoke(result switch { PinResult.Ok => "PinAccepted", PinResult.LockedOut => "PinLockedOut", _ => "PinRejected" }, address);
        switch (result)
        {
            case PinResult.Ok:
                context.Response.Cookies.Append(AccessPin.CookieName, pin.Cookie(), new CookieOptions
                {
                    HttpOnly = true,
                    SameSite = SameSiteMode.Strict,
                    Secure = context.Request.IsHttps,
                    MaxAge = AccessPin.Remembered,
                    Path = "/"
                });
                context.Response.StatusCode = StatusCodes.Status204NoContent;
                break;
            case PinResult.LockedOut:
                context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                break;
            default:
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                break;
        }
    }

    // The part of the path after /hc/: a mount number, from 1 to 6, whose setup lets phones in.
    // A mount's number, alone or with its Actions, Settings or Gauges page after it, and nothing else.
    private bool MountAllowed(string rest)
    {
        foreach (var page in new[] { "/actions", "/settings", "/gauges" })
        {
            if (!rest.EndsWith(page, StringComparison.Ordinal)) continue;
            rest = rest[..^page.Length];
            break;
        }
        return rest.Length is 1 && char.IsAsciiDigit(rest[0]) && rest[0] is >= '1' and <= '6' && phoneAccess(rest[0] - '0');
    }

    private static bool IsThisComputer(IPAddress? address) =>
        address is null || IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);

    // Where the pages' own files are kept, and the one file beside them. Nothing the application answers itself is here.
    private static bool IsStatic(string path) =>
        path.StartsWith("/_framework/", StringComparison.Ordinal)
        || path.StartsWith("/_content/", StringComparison.Ordinal)
        || path == ManifestPath;
}
