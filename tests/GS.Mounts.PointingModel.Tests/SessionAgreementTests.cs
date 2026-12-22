using GS.Mounts.PointingModel.Mathematics;
using GS.Mounts.PointingModel.Models;
using Shouldly;

namespace GS.Mounts.PointingModel.Tests;

/// <summary>Whether a permanent pier's sessions agree (spec section 6.5).</summary>
public sealed class SessionAgreementTests
{
    // Independent terms, each with the same standard error.
    private static DataTerms Session(double sigma, params (int Term, double Value)[] terms)
    {
        var covariance = new double[terms.Length, terms.Length];
        for (var i = 0; i < terms.Length; i++) covariance[i, i] = sigma * sigma;
        return new DataTerms([.. terms.Select(t => t.Term)], [.. terms.Select(t => t.Value)], covariance, 20);
    }

    [Fact]
    public void One_session_is_not_enough()
    {
        SessionAgreement.Agree([]).ShouldBeFalse();
        SessionAgreement.Agree([Session(10, (4, 100))]).ShouldBeFalse();
    }

    [Fact]
    public void Two_sessions_within_their_errors_agree() =>
        SessionAgreement.Agree([Session(10, (4, 100), (5, -50)), Session(10, (4, 112), (5, -58))]).ShouldBeTrue();

    [Fact]
    public void A_term_that_moved_far_beyond_its_error_is_a_disagreement() =>
        SessionAgreement.Agree([Session(10, (4, 100), (5, -50)), Session(10, (4, 200), (5, -50))]).ShouldBeFalse();

    [Fact]
    public void Only_the_terms_both_sessions_determined_are_compared()
    {
        SessionAgreement.Agree([Session(10, (2, 900), (4, 100)), Session(10, (4, 100), (5, 700))]).ShouldBeTrue();
        SessionAgreement.Agree([Session(10, (2, 900)), Session(10, (5, 700))]).ShouldBeFalse();
    }

    [Fact]
    public void Each_session_is_compared_with_the_one_before() =>
        SessionAgreement.Agree([Session(10, (4, 100)), Session(10, (4, 101)), Session(10, (4, 300))]).ShouldBeFalse();
}
