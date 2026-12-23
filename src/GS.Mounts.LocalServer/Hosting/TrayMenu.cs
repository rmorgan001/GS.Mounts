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
using GS.Mounts.LocalServer.Sessions;

namespace GS.Mounts.LocalServer.Hosting;

/// <summary>What the tray menu does, apart from how it looks.</summary>
/// <param name="slots">The slots.</param>
/// <param name="lifetime">Asked to shut the server down.</param>
/// <param name="confirm">Asks the user a yes-or-no question.</param>
/// <param name="open">Opens a web address in the user's browser.</param>
/// <param name="ui">Address of the user interface, or null if it could not start.</param>
/// <param name="openWith">Opens a web address in the given browser program, or in the system's browser if none is given.</param>
/// <param name="confirmStop">Asks about a stop, with yes ready to hand; the same as confirm if not given.</param>
public sealed class TrayMenu(
    SlotManager slots, ServerLifetime lifetime, Func<string, bool> confirm, Action<string> open, Uri? ui,
    Func<string, bool>? confirmStop = null, Abstractions.Ui.ISupport? support = null,
    DeveloperMenu? developer = null, Abstractions.Monitoring.IAlertService? alerts = null,
    Action<string?, string>? openWith = null)
{
    /// <summary>There is a user interface to open.</summary>
    public bool HasUi => ui is not null;

    public void OpenUi()
    {
        if (ui is not null) open(ui.ToString());
    }

    /// <summary>Opens the user interface in a chosen browser, as a way round a window that does not come up.</summary>
    public void OpenUiIn(string? browser)
    {
        if (ui is not null && openWith is not null) openWith(browser, ui.ToString());
    }

    public void OpenSetup(int slot)
    {
        if (ui is not null) open(new Uri(ui, $"mount/{slot}/setup").ToString());
    }

    /// <summary>Exits, first asking if any client is connected (spec section 11.5).</summary>
    public void Exit()
    {
        var connected = slots.Sessions.Where(s => s.ClientCount > 0)
            .Select(s => TrayText.Clients(s.Slot, s.ClientCount))
            .ToArray();
        if (connected.Length > 0)
        {
            if (!confirm(TrayText.Question(string.Join('\n', connected)))) return;
            slots.EmergencyStopAll();
        }
        lifetime.RequestShutdown();
    }

    /// <summary>Exits because another program asked: nobody may be there to answer, so the mounts are stopped and nothing is asked.</summary>
    public void CloseAsked()
    {
        slots.EmergencyStopAll();
        lifetime.RequestShutdown();
    }

    /// <summary>The menu's words for the alerts, with how many are open.</summary>
    public string AlertsEntry => TrayText.AlertsEntry(alerts?.All().Count(a => a.Unread) ?? 0);

    /// <summary>Opens the alerts page.</summary>
    public void OpenAlerts()
    {
        if (ui is not null) open(new Uri(ui, "notices").ToString());
    }

    /// <summary>A support package can be made.</summary>
    public bool CanCopy => support?.CanCopy == true;

    /// <summary>Support data is in use.</summary>
    public bool UsingSupportData => support?.SupportDataPath is not null;

    /// <summary>Writes a support package and shows its folder. Returns what to tell the user.</summary>
    public string CreateSupportPackage() => Tell(() => TrayText.PackageMade(support!.CreatePackage()));

    private string Tell(Func<string> work)
    {
        if (!CanCopy) return TrayText.CopyUnavailable;
        try
        {
            return work();
        }
        catch (Exception e)
        {
            // Whatever refused it, the message is for the person who asked.
            return e.Message;
        }
    }

    /// <summary>The developer entries show. Read each time, as it is changed on the settings page.</summary>
    public bool ShowDeveloperOptions => developer?.Choices.ShowDeveloperOptions == true;

    /// <summary>Support folders last used.</summary>
    public IReadOnlyList<string> RecentFolders => developer?.Choices.Recent ?? [];

    /// <summary>The next start is to simulate every mount.</summary>
    public bool SimulateAllChosen => developer?.Choices.Requested?.SimulateAll == true;

    /// <summary>An override is in force now, or waiting for the next start.</summary>
    public bool OverrideActive =>
        developer is { } menu && (menu.Overridden || menu.Choices.Requested is { Path.Length: > 0 });

    /// <summary>Takes up a support folder. Returns what to tell the user if it cannot be used, else null.</summary>
    public string? UseSupportData(string folder) => Choose(choices => choices.Use(folder) switch
    {
        FolderProblem.NoSettings => TrayText.NoSettings,
        FolderProblem.OwnFolder => TrayText.OwnFolder,
        _ => null
    });

    /// <summary>Turns simulating every mount on or off from the next start.</summary>
    public string? ToggleSimulateAll()
    {
        var on = !SimulateAllChosen;
        return Choose(choices =>
        {
            choices.SetSimulateAll(on);
            return null;
        });
    }

    /// <summary>Goes back to the usual data from the next start.</summary>
    public string? UseOwnData() => Choose(choices =>
    {
        choices.UseOwnData();
        return null;
    });

    // A change, then the question whether to restart for it. A problem is returned and nothing is asked.
    private string? Choose(Func<SupportChoices, string?> change)
    {
        if (developer is null) return null;
        try
        {
            if (change(developer.Choices) is { } problem) return problem;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return e.Message;
        }
        AskToRestart();
        return null;
    }

    private void AskToRestart()
    {
        var connected = slots.Sessions.Where(s => s.ComClientCount > 0)
            .Select(s => TrayText.Clients(s.Slot, s.ComClientCount))
            .ToArray();
        // No answers later: the change is in the file and applies on the next start.
        if (!confirm(TrayText.Restart(string.Join('\n', connected)))) return;
        // The axes are stopped first; closing the mounts follows.
        slots.EmergencyStopAll();
        lifetime.RequestRestart();
    }

    /// <summary>STOP ALL: an emergency stop on every slot, once confirmed.</summary>
    public void StopAll()
    {
        if ((confirmStop ?? confirm)(TrayText.ConfirmStopAll)) slots.EmergencyStopAll();
    }
}
