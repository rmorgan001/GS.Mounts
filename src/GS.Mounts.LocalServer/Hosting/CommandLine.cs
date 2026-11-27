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

    /// <summary>With unregister: remove the ASCOM Profile entries too.</summary>
    public bool Unprofile { get; init; }

    public string? Language { get; init; }

    /// <exception cref="ArgumentException">An argument is unknown, or two actions were asked for.</exception>
    public static CommandLine Parse(IReadOnlyList<string> arguments)
    {
        var line = new CommandLine(ServerAction.Run);
        foreach (var argument in arguments)
        {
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
            line = name switch
            {
                "embedding" => line with { Embedding = true },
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
