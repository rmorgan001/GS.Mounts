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
using GS.Mounts.Abstractions.Settings;

namespace GS.Mounts.Abstractions.Ui;

/// <summary>The server's clock.</summary>
/// <param name="Utc">The time the server stamps on its logs and uses for the sky.</param>
/// <param name="Offset">How far that is from the Windows clock.</param>
public sealed record ClockStatus(DateTime Utc, TimeSpan Offset);

/// <summary>What registering has to do.</summary>
public enum RegistrationNeed
{
    /// <summary>All agrees.</summary>
    Nothing,
    /// <summary>Only the ASCOM Chooser's names.</summary>
    Names,
    /// <summary>The server itself, for all users, which needs administrator approval.</summary>
    Server
}

/// <summary>One class the server serves, as Windows and ASCOM have it recorded.</summary>
/// <param name="Name">What it should be called.</param>
/// <param name="ProgId">The name programs create it by.</param>
/// <param name="ClassId">Its identifier.</param>
/// <param name="Problems">How the records differ from what they should be; none if they agree.</param>
/// <param name="WindowsAgrees">None of the differences is in Windows' own records; the Chooser's may differ.</param>
/// <param name="ChooserName">What the ASCOM Chooser calls it; null if not listed, or not a telescope.</param>
/// <param name="Windows">What Windows has recorded, as each kind of program sees it.</param>
public sealed record RegistrationEntry(
    string Name, string ProgId, string ClassId, IReadOnlyList<string> Problems, bool WindowsAgrees,
    string? ChooserName, IReadOnlyList<WindowsRecord> Windows);

/// <summary>Windows' records of one class. Anything not recorded is null.</summary>
/// <param name="View">"64-bit" or "32-bit".</param>
/// <param name="ClassId">The identifier the ProgId leads to.</param>
/// <param name="ClassName">The name the class is recorded under.</param>
/// <param name="Program">The program started for it.</param>
/// <param name="AppId">The application it belongs to.</param>
/// <param name="AscomTelescope">Marked as an ASCOM telescope; null for a class that is not one.</param>
public sealed record WindowsRecord(
    string View, string? ClassId, string? ClassName, string? Program, string? AppId, bool? AscomTelescope);

/// <summary>Whether Windows and ASCOM agree with the running server.</summary>
/// <param name="ServerPath">The program that is running.</param>
/// <param name="Entries">Each class served.</param>
/// <param name="Problems">What is wrong that belongs to no one class.</param>
/// <param name="Note">Something to know that is not a fault, or null.</param>
public sealed record RegistrationReport(
    string ServerPath, IReadOnlyList<RegistrationEntry> Entries, IReadOnlyList<string> Problems, string? Note)
{
    /// <summary>Nothing differs.</summary>
    public bool InSync => Problems.Count == 0 && Entries.All(e => e.Problems.Count == 0);

    /// <summary>The least that would put things right.</summary>
    public RegistrationNeed Needed =>
        // A registration for one user is not seen by every application, which only registering for all mends.
        InSync && Note is null ? RegistrationNeed.Nothing
        : Problems.Count == 0 && Note is null && Entries.All(e => e.WindowsAgrees) ? RegistrationNeed.Names
        : RegistrationNeed.Server;
}

/// <summary>What the server settings page reads and saves.</summary>
public interface IServerSetup
{
    /// <summary>Changes the saved settings in one step, so that a change made at the same moment is not lost.</summary>
    void Save(Func<ServerSettings, ServerSettings> change) => Save(change(Get()));

    /// <summary>False when a save is held in memory only and lost when the server closes.</summary>
    bool SavesAreKept => true;

    /// <summary>The saved settings.</summary>
    ServerSettings Get();

    /// <summary>Saves them. A refusal is thrown, with a message fit to show.</summary>
    void Save(ServerSettings settings);

    /// <summary>The port the server is listening on, which a saved port replaces at the next start.</summary>
    int ListeningPort { get; }

    /// <summary>Whether the server is serving the network now; saving the switch takes effect at the next start.</summary>
    bool ListeningOnNetwork => false;

    /// <summary>The address a phone on the network opens for the hand control, or null when the network is not served.</summary>
    string? PhoneAddress => null;

    /// <summary>The secure address a phone opens once it trusts this computer, or null when the secure pages are not served.</summary>
    string? SecureAddress => null;

    /// <summary>Where a phone fetches the certificate to trust, or null when there is none (the user's own is used).</summary>
    string? AuthorityAddress => null;

    /// <summary>Whether a password for the user's own certificate file has been set.</summary>
    bool CertificatePasswordSet => false;

    /// <summary>Sets the password of the user's own certificate file, or clears it with null.</summary>
    void SetCertificatePassword(string? password) => throw new NotSupportedException("This server keeps no certificate password");

    /// <summary>Whether the PIN for the hand control pages has been set.</summary>
    bool PinSet => false;

    /// <summary>Sets the PIN for the hand control pages, or clears it with null. A refusal is thrown.</summary>
    void SetPin(string? pin) => throw new NotSupportedException("This server has no PIN");

    /// <summary>The addresses that are shut out of the hand control pages now, for entering wrong PINs.</summary>
    IReadOnlyList<string> LockedOut => [];

    /// <summary>
    /// Whether no PIN is taken from any address now, for wrong PINs from all of them together: phones already let in
    /// are not affected. Setting the PIN, to the same one or another, ends it.
    /// </summary>
    bool AllLockedOut => false;

    /// <summary>The clock now.</summary>
    ClockStatus Clock();

    /// <summary>
    /// Gives the ASCOM Chooser the names of the six telescopes again. A failure is thrown, with a message fit to
    /// show.
    /// </summary>
    void RegisterChooserNames();

    /// <summary>
    /// Compares what Windows and the ASCOM Profile have recorded with what the server serves. Changes nothing.
    /// </summary>
    RegistrationReport CheckRegistration();

    /// <summary>The running program, which <see cref="RegisterServer"/> registers.</summary>
    string ServerProgram { get; }

    /// <summary>
    /// Registers the running program for all users, as its /register does, and waits for it. Windows asks on the
    /// server's screen for administrator approval. A failure or refusal is thrown, with a message fit to show.
    /// </summary>
    void RegisterServer();

    /// <summary>
    /// The Chooser names of the mounts connected or connecting. Nothing is registered while there are any.
    /// </summary>
    IReadOnlyList<string> ConnectedMounts { get; }

    /// <summary>The server is running with administrator rights.</summary>
    bool HasAdministratorRights { get; }
}
