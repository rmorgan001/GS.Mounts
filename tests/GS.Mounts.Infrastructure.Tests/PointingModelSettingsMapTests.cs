using GS.Mounts.Abstractions.Settings;
using GS.Mounts.Core.Domain;
using GS.Mounts.Core.Pointing;
using GS.Mounts.Infrastructure.PointingModel;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.Infrastructure.Tests;

/// <summary>The card's settings as the service runs on them (spec section 12.3).</summary>
public sealed class PointingModelSettingsMapTests
{
    private static PointingModelOptions Options => new()
    {
        Slot = 1, Folder = "x", Geometry = new AxisGeometry(new GeometryOptions(AlignmentMode.GermanPolar, 51.5)), StepsPerRevolution = [1, 1],
    };

    [Theory]
    [InlineData(PointingRobustMethod.Huber, RobustMethod.Huber)]
    [InlineData(PointingRobustMethod.Tukey, RobustMethod.Tukey)]
    public void The_robust_method_chosen_is_the_one_fitted_with(PointingRobustMethod chosen, RobustMethod used) =>
        PointingModelSettingsMap.Apply(Options, new PointingModelSettings { RobustMethod = chosen }).Fit.Robust.ShouldBe(used);

    [Fact]
    public void Huber_is_the_default() => new PointingModelSettings().RobustMethod.ShouldBe(PointingRobustMethod.Huber);

    [Fact]
    public void Syncs_by_hand_have_their_own_uncertainty()
    {
        new PointingModelSettings().HandUncertaintyArcsec.ShouldBe(60);
        PointingModelSettingsMap.Apply(Options, new PointingModelSettings { HandUncertaintyArcsec = 90 }).HandSigmaArcsec.ShouldBe(90);
    }

    [Fact]
    public void Refraction_is_added_unless_the_card_says_not_to()
    {
        new PointingModelSettings().AddRefraction.ShouldBeTrue();
        PointingModelSettingsMap.Apply(Options, new PointingModelSettings { AddRefraction = false }).AddRefraction.ShouldBeFalse();
    }
}
