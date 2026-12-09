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
namespace GS.Mounts.LocalServer.Hosting;

public enum ServerAction { Run, Register, Unregister, RegisterUser, UnregisterUser }

/// <summary>The server's arguments (spec section 11.2). The per-user forms need no elevation and are for testing.</summary>
public sealed record CommandLine(ServerAction Action)
{
    /// <summary>Started by COM: exit when no longer used.</summary>
    public bool Embedding { get; init; }

    /// <summary>
    /// Open no window and no browser at start: started at sign-in to Windows (/atlogin), or restarted by the server
    /// itself (/noopen), when the person is already looking at its pages.
    /// </summary>
    public bool OpenNothing { get; init; }

    /// <summary>With unregister: remove the ASCOM Profile entries too.</summary>
    public bool Unprofile { get; init; }

    public string? Language { get; init; }

    /// <summary>The folder given by /datadir, empty if none followed it, or null without it.</summary>
    public string? DataDirectory { get; init; }

    /// <summary>Run every configured slot on the simulator, changing no file.</summary>
    public bool SimulateAll { get; init; }

    /// <summary>
    /// The arguments to start again with: started by hand, not by COM, and with the data choices left to
    /// datadir.override, which has just been changed. The language is carried over, and nothing is opened, as the
    /// pages are already on the screen.
    /// </summary>
    public IReadOnlyList<string> ForRestart() => Language is { } language ? ["/" + language[..2], "/noopen"] : ["/noopen"];

    /// <exception cref="ArgumentException">An argument is unknown, or two actions were asked for.</exception>
    public static CommandLine Parse(IReadOnlyList<string> arguments)
    {
        var line = new CommandLine(ServerAction.Run);
        for (var i = 0; i < arguments.Count; i++)
        {
            var argument = arguments[i];
            var name = argument.Length > 1 && argument[0] is '-' or '/' ? argument[1..].ToLowerInvariant() : "";
            ServerAction? action = name switch
            {
                "register" or "regserver" => ServerAction.Register,
                "unregister" or "unregserver" => ServerAction.Unregister,
                "registeruser" => ServerAction.RegisterUser,
                "unregisteruser" => ServerAction.UnregisterUser,
                _ => null
            };
            if (action is { } asked)
            {
                if (line.Action != ServerAction.Run) throw new ArgumentException($"A second action: {argument}");
                line = line with { Action = asked };
                continue;
            }
            if (name == "datadir")
            {
                // A missing folder is not refused here: the server starts, says so, and writes nothing.
                var follows = i + 1 < arguments.Count && !arguments[i + 1].StartsWith('-')
                                                      && !arguments[i + 1].StartsWith('/');
                line = line with { DataDirectory = follows ? arguments[++i] : "" };
                continue;
            }
            line = name switch
            {
                "simulate-all" => line with { SimulateAll = true },
                "embedding" => line with { Embedding = true },
                "atlogin" or "noopen" => line with { OpenNothing = true },
                "unprofile" => line with { Unprofile = true },
                "en" => line with { Language = "en-US" },
                "de" => line with { Language = "de-DE" },
                "fr" => line with { Language = "fr-FR" },
                "it" => line with { Language = "it-IT" },
                "zh" => line with { Language = "zh-CN" },
                _ => throw new ArgumentException($"Unknown argument: {argument}")
            };
        }
        return line;
    }
}
