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
using GS.Mounts.Abstractions;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.LocalServer.Com;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>How many days the logs are kept, set on the Settings page.</summary>
public sealed class LogRetentionTests : IDisposable
{
    private readonly SessionHarness _h = new();

    public void Dispose() => _h.Dispose();

    private sealed class Profile : IAscomProfile
    {
        public string? Description(string progId) => null;

        public void Register(string progId, string description)
        {
        }

        public void Unregister(string progId)
        {
        }
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(365, true)]
    [InlineData(366, false)]
    public void It_is_1_to_365_days(int days, bool allowed) =>
        SettingsValidator.Check(new ServerSettings { LogRetentionDays = days })
            .Any(p => p.Path == "logRetentionDays").ShouldBe(!allowed);

    [Fact]
    public void The_settings_page_keeps_it()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));
        view.LogRetentionDays.ShouldBe("7");

        view.LogRetentionDays = "30";
        view.Save().ShouldBeTrue(view.ErrorMessage);

        _h.Settings.Server.LogRetentionDays.ShouldBe(30);
    }

    [Fact]
    public void A_number_that_is_not_whole_is_refused()
    {
        var view = new ServerSettingsViewModel(new ServerSetup(_h.Settings, _h.Clock, 5050, new Profile(),
            new RegistrationCheck("server.exe", new Profile(), () => []), () => true));

        view.LogRetentionDays = "a week";

        view.Save().ShouldBeFalse();
        view.ErrorMessage.ShouldBe("The days logs are kept must be a whole number");
    }
}
