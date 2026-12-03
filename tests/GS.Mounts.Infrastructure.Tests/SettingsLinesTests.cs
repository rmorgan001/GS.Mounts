using GS.Mounts.Abstractions.Monitoring;
using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Infrastructure.Logging;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

public sealed class SettingsLinesTests
{
    [Fact]
    public void Every_setting_is_a_server_information_entry_named_set_and_its_name()
    {
        var lines = SettingsLines.Of(new SlotSettings { Slot = 2, PollIntervalActiveMs = 75, DisplayName = "Roof" });

        lines.ShouldAllBe(l => l.Device == MonitorDevice.Server && l.Category == MonitorCategory.Server
                               && l.Method.StartsWith("set_", StringComparison.Ordinal));
        lines.ShouldContain(l => l.Method == "set_Slot" && l.Message == "2");
        lines.ShouldContain(l => l.Method == "set_PollIntervalActiveMs" && l.Message == "75");
        lines.ShouldContain(l => l.Method == "set_DisplayName" && l.Message == "Roof");
    }

    [Fact]
    public void Nested_settings_are_named_with_their_parent_and_lists_are_joined()
    {
        var lines = SettingsLines.Of(new SlotSettings { Slot = 1 });

        lines.ShouldContain(l => l.Method.StartsWith("set_Health.", StringComparison.Ordinal));
        lines.ShouldContain(l => l.Method == "set_MoveRates" && l.Message.Contains(", ", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("DarkSkyKey", true)]
    [InlineData("ApiToken", true)]
    [InlineData("WifiPassword", true)]
    [InlineData("ClientSecret", true)]
    [InlineData("AccessCodeHash", true)]
    [InlineData("KeyboardLayout", false)]
    [InlineData("PollIntervalIdleMs", false)]
    public void Settings_that_hold_secrets_are_recognised(string name, bool secret) =>
        SettingsLines.IsSecret(name).ShouldBe(secret);

    [Fact]
    public void Defaults_and_computed_values_are_not_settings()
    {
        var lines = SettingsLines.Of(new SlotSettings { Slot = 1 });

        lines.ShouldNotContain(l => l.Method == "set_DefaultMoveRates" || l.Method == "set_DefaultGuidePulses");
        lines.ShouldNotContain(l => l.Method == "set_IsConfigured");
    }
}
