using GS.Mounts.Abstractions.Drivers;
using Shouldly;

namespace GS.Mounts.Drivers.Tests;

/// <summary>Sending the tracking again, as after PEC or pPEC is switched.</summary>
public sealed class ReissueRatesTests
{
    [Fact]
    public void The_tracking_rate_is_sent_again()
    {
        using var h = new LayerHarness();
        h.Layer.Tracking = true;
        var tracking = h.Link.Sent.Where(s => s.StartsWith("tracking|1|", StringComparison.Ordinal)).Last();
        h.Link.Sent.Clear();

        h.Layer.ReissueRates();

        h.Link.Sent.ShouldContain(tracking);
        h.Layer.Tracking.ShouldBeTrue();
    }

    [Fact]
    public void A_mount_not_tracking_is_not_set_moving()
    {
        using var h = new LayerHarness();
        h.Link.Sent.Clear();

        h.Layer.ReissueRates();

        h.Layer.Tracking.ShouldBeFalse();
        h.Link.Sent.ShouldContain("tracking|1|0");
    }
}
