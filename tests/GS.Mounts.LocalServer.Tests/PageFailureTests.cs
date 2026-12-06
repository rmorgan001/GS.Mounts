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
using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Ui;
using GS.Mounts.Infrastructure.Alerts;
using GS.Mounts.LocalServer.Hosting;
using GS.Mounts.LocalServer.Web;
using GS.Mounts.WebUI.ViewModels;
using Shouldly;

namespace GS.Mounts.LocalServer.Tests;

/// <summary>What a page refuses or fails to do is reported (docs/specs/notices.md).</summary>
public sealed class PageFailureTests : IDisposable
{
    private sealed class Logs : ILogSource
    {
        public string? Wrong { get; set; } = "the log is locked";
        public bool MonitorRunning => false;
        public IReadOnlyList<MonitorEntry> Live() => Wrong is null ? [] : throw new IOException(Wrong);
        public IReadOnlyList<string> Files() => [];
        public IReadOnlyList<MonitorEntry> Read(string file) => Live();
    }

    private readonly SessionHarness _h = new();
    private readonly List<string> _reported = [];

    public void Dispose() => _h.Dispose();

    private MountDashboardViewModel Dashboard(Action<string> failed) =>
        new(new MountPanel(_h.Slots[1], _h.Settings, new PulseHistory())) { Failed = failed };

    private SlotSetupViewModel Setup() =>
        new(new SlotSetup(_h.Slots, _h.Settings, _h.Services.Drivers), 1, _h.Sites) { Failed = _reported.Add };

    private static void Refused(MountDashboardViewModel view)
    {
        view.OpenGoTo();
        view.TargetRightAscension = "x";
        view.ConfirmSlew();
    }

    [Fact]
    public void A_refused_command_is_reported_once_per_refusal()
    {
        using var view = Dashboard(_reported.Add);

        Refused(view);
        view.Refresh();
        Refused(view);

        _reported.Count.ShouldBe(2);
        _reported.ShouldAllBe(m => m == view.ErrorMessage);
    }

    [Fact]
    public void Clearing_a_message_reports_nothing()
    {
        using var view = Dashboard(_reported.Add);
        Refused(view);

        view.ClearError();

        _reported.Count.ShouldBe(1);
    }

    [Fact]
    public void A_report_that_throws_changes_nothing_for_the_page()
    {
        using var view = Dashboard(_ => throw new InvalidOperationException("no list"));

        Should.NotThrow(() => Refused(view));

        view.ErrorMessage.ShouldNotBeNull().ShouldContain("Right ascension");
        view.GoToOpen.ShouldBeTrue();
    }

    [Fact]
    public void Rejected_input_is_reported()
    {
        var setup = new ServerSetup(_h.Settings, _h.Clock, 5050, slots: _h.Slots);
        var view = new ServerSettingsViewModel(setup) { Failed = _reported.Add, Port = "x" };

        view.Save().ShouldBeFalse();

        _reported.ShouldBe(["The web port must be a whole number"]);
    }

    // Saving a new site that the slot will not take puts the slot's refusal back after tidying up.
    [Fact]
    public void A_message_put_back_after_a_reload_is_not_reported_again()
    {
        var view = Setup();
        view.SiteName = "Hill";
        view.Latitude = "10";
        view.ActiveIntervalMs = "x";

        view.SaveAsNewSite().ShouldBeFalse();

        _reported.ShouldBe([view.ErrorMessage.ShouldNotBeNull()]);
    }

    [Fact]
    public void A_log_view_that_keeps_failing_reports_the_message_once()
    {
        var source = new Logs();
        var view = new LogsViewModel(source) { Failed = _reported.Add };

        view.Refresh();
        view.Refresh();
        _reported.ShouldBe(["the log is locked"]);

        source.Wrong = null;
        view.Refresh();
        source.Wrong = "the log is locked";
        view.Refresh();

        _reported.Count.ShouldBe(2);
    }

    [Fact]
    public void A_page_s_failures_reach_the_notices_under_its_mount()
    {
        using var alerts = new AlertService(_h.Monitor);
        var services = new Provider(alerts);

        services.FailuresOf(2)("refused");
        services.FailuresOf(null)("server refused");

        alerts.All().Select(a => (a.Slot, a.Message)).Order().ShouldBe([(null, "server refused"), (2, "refused")]);
    }

    [Fact]
    public void Without_notices_a_failure_is_only_shown() =>
        Should.NotThrow(() => new Provider(null).FailuresOf(1)("refused"));

    private sealed class Provider(IAlertService? alerts) : IServiceProvider
    {
        public object? GetService(Type type) => type == typeof(IAlertService) ? alerts : null;
    }

    // Every message a page's component keeps for its banner goes through the one place that reports it.
    [Fact]
    public void No_card_sets_its_error_without_reporting_it()
    {
        var pages = Path.Combine(Root(), "src", "GS.Mounts.WebUI", "Pages");
        foreach (var card in new[] { "SnapCard", "ChartsCard", "Model3DCard", "ServerSettings" })
        {
            var text = File.ReadAllText(Path.Combine(pages, card + ".razor"));
            text.ShouldNotContain("_error = e.Message", customMessage: card);
            text.ShouldContain("FailuresOf(", customMessage: card);
        }
    }

    private static string Root()
    {
        var at = new DirectoryInfo(AppContext.BaseDirectory);
        while (!File.Exists(Path.Combine(at.FullName, "GS.Mounts.sln"))) at = at.Parent!;
        return at.FullName;
    }
}
