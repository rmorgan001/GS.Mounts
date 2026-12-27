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
using System.Text.RegularExpressions;
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>The installer script (spec section 16 and docs/specs/settings.md). It is read, not run.</summary>
public sealed class InstallerTests
{
    private static string Root
    {
        get
        {
            var folder = new DirectoryInfo(AppContext.BaseDirectory);
            while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "GS.Mounts.sln")))
                folder = folder.Parent;
            return folder.ShouldNotBeNull().FullName;
        }
    }

    private static string ScriptPath => Path.Combine(Root, "installer", "GreenSwampMountsSetup.iss");

    private static string Script => File.ReadAllText(ScriptPath);

    private static string Section(string name) => Regex.Match(
        Script, $@"^\[{name}\]\s*$(.*?)(?=^\[\w+\]\s*$|\z)", RegexOptions.Multiline | RegexOptions.Singleline)
        .Groups[1].Value;

    private static string Setting(string name) =>
        Regex.Match(Section("Setup"), $@"^{name}=(.*?)\s*$", RegexOptions.Multiline).Groups[1].Value;

    [Fact]
    public void It_is_UTF8_with_a_byte_order_mark() =>
        File.ReadAllBytes(ScriptPath).Take(3).ShouldBe(new byte[] { 0xEF, 0xBB, 0xBF });

    [Fact]
    public void It_installs_as_specified()
    {
        Setting("AppId").ShouldMatch(@"^\{\{[0-9a-fA-F-]{36}\}$");
        Setting("AppId").ShouldNotContain("0ff78bd6", Case.Insensitive); // GSServer's
        Setting("ArchitecturesAllowed").ShouldBe("x64compatible");
        Setting("ArchitecturesInstallIn64BitMode").ShouldBe("x64compatible");
        Setting("DefaultDirName").ShouldBe(@"{commoncf}\ASCOM\Telescope\GreenSwampMounts");
        Setting("UninstallFilesDir").ShouldBe(@"{commoncf}\ASCOM\Uninstall\Telescope\GreenSwampMounts");
        Setting("OutputBaseFilename").ShouldBe("GSMounts-{#MyAppVersion}Setup");
    }

    [Fact]
    public void It_waits_for_a_running_server_by_the_name_the_server_holds()
    {
        var held = Regex.Match(
            File.ReadAllText(Path.Combine(Root, "src", "GS.Mounts.LocalServer", "Program.cs")),
            "const string Mutex = @\"([^\"]+)\"").Groups[1].Value;

        held.ShouldNotBeEmpty();
        Setting("AppMutex").Split(',').ShouldContain(held);
    }

    [Fact]
    public void It_waits_for_a_running_window_by_the_name_the_window_holds()
    {
        var held = Regex.Match(
            File.ReadAllText(Path.Combine(Root, "src", "GS.Mounts.Desktop", "SingleInstance.cs")),
            "const string Name = \"([^\"]+)\"").Groups[1].Value;

        held.ShouldNotBeEmpty();
        Setting("AppMutex").Split(',').ShouldContain(held);
    }

    // Setup passes its language's name to the server, which must know every one of them.
    [Fact]
    public void Every_setup_language_is_one_the_server_understands()
    {
        var names = Regex.Matches(Section("Languages"), "Name: \"(\\w+)\"").Select(m => m.Groups[1].Value).ToList();

        names.ShouldBe(["en", "fr", "de", "it", "zh"]);
        foreach (var name in names)
            CommandLine.Parse(["/register", "/" + name]).Language.ShouldNotBeNull(name);
    }

    [Fact]
    public void It_registers_and_unregisters_with_arguments_the_server_accepts()
    {
        Section("Run").ShouldContain("Parameters: \"/register /{language}\"");
        Section("UninstallRun").ShouldContain("Parameters: \"/unregister /unprofile\"");
        CommandLine.Parse(["/unregister", "/unprofile"]).Unprofile.ShouldBeTrue();
    }

    // The user's settings belong to the server: setup never writes them, and always keeps them.
    [Fact]
    public void It_leaves_the_users_settings_alone()
    {
        foreach (var section in new[] { "Files", "InstallDelete", "UninstallDelete" })
        {
            Section(section).ShouldNotContain(".json\"", Case.Insensitive, section);
            Section(section).ShouldNotContain("{commonappdata}", Case.Insensitive, section);
        }
        var folders = Regex.Matches(Section("Dirs"), "^.*\\{commonappdata\\}.*$", RegexOptions.Multiline);
        folders.Count.ShouldBe(1); // logs are in each user's Documents, which setup leaves alone
        foreach (Match folder in folders)
        {
            folder.Value.ShouldContain("Permissions: users-modify");
            folder.Value.ShouldContain("uninsneveruninstall");
        }
    }

    // The copies of the settings are in the data folder, so there is no box to remove it any more.
    [Fact]
    public void Uninstalling_never_removes_the_settings()
    {
        Section("Tasks").ShouldNotContain("removesettings");
        Section("Registry").ShouldNotContain("RemoveSettings");
        Section("Code").ShouldNotContain("DelTree");
        Section("Code").ShouldNotContain("InitializeUninstall");
        File.ReadAllText(ScriptPath).ShouldNotContain("RemoveSettings=");
    }

    // An upgrade removes the old version first. The uninstaller of 0.1.13 or earlier, installed with its box to
    // remove the settings ticked, would delete them unless it is told to keep them.
    [Fact]
    public void An_upgrade_tells_the_old_uninstaller_to_keep_the_settings()
    {
        Section("Code").ShouldContain("'/VERYSILENT /SUPPRESSMSGBOXES /KEEPSETTINGS'");
    }

    // The owner's choice, 2026-12-25.
    [Fact]
    public void A_desktop_shortcut_is_offered_ticked_and_made_only_if_it_stays_ticked()
    {
        var tasks = Section("Tasks").Split('\n').Select(l => l.Trim()).Where(l => l.StartsWith("Name:")).ToList();

        tasks.Single(t => t.Contains("\"desktopicon\"")).ShouldNotContain("unchecked");
        Section("Icons").ShouldContain("Name: \"{autodesktop}\\{#MyAppName}\"; Filename: \"{app}\\{#MyAppExe}\"; "
                                       + "Tasks: desktopicon");
    }

    // A shortcut shows the picture held in the program it starts. The server had none, so the shortcuts in the Start
    // menu and on the desktop showed the blank picture Windows gives a program without one.
    [Fact]
    public void The_program_the_shortcuts_start_holds_the_picture_they_show()
    {
        Section("Icons").ShouldNotContain("IconFilename");
        var folder = Path.Combine(Root, "src", "GS.Mounts.LocalServer");
        var project = System.Xml.Linq.XDocument.Load(Path.Combine(folder, "GS.Mounts.LocalServer.csproj"));

        var picture = project.Descendants("ApplicationIcon").ShouldHaveSingleItem().Value;

        var held = File.ReadAllBytes(Path.Combine(folder, picture));
        // The same picture as the window's and the tray's.
        held.ShouldBe(File.ReadAllBytes(Path.Combine(Root, "src", "GS.Mounts.Desktop", "greenswamp.ico")));
    }

    [Fact]
    public void It_requires_ASCOM_Platform_7()
    {
        Section("Code").ShouldContain("REQUIRED_PLATFORM = 7;");
        Section("Code").ShouldContain("HKEY_LOCAL_MACHINE_32");
    }
}
