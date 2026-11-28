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
using GS.Mounts.LocalServer.Hosting;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>Where the server's logs go.</summary>
public sealed class LogFolderTests
{
    [Fact]
    public void Logs_go_to_GS_Mounts_in_the_user_s_Documents() =>
        Server.LogFolder.ShouldBe(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "GS.Mounts"));

    [Fact]
    public void An_account_with_no_Documents_keeps_them_beside_the_settings() =>
        Server.LogsIn("").ShouldBe(Path.Combine(Server.DataFolder, "Logs"));
}
