using System;

using Cadence.Kernel.Application.Evidence;

using FluentAssertions;

using Xunit;

namespace Cadence.UnitTests.Kernel;

/// <summary>
/// Unit tests for how a capture path with no zone of its own (eCRF forms) records a time in its study site's IANA zone
/// (<c>CORE-NFR-713</c>): UTC is re-expressed at the site's offset without changing the instant, a time already at the
/// site's offset keeps it, a caller's own zone is kept, and any other offset is refused rather than guessed at.
/// </summary>
public sealed class SiteLocalZoneTests
{
    private const string NewYork = "America/New_York";

    [Fact]
    public void UtcTime_IsReExpressedAtTheSiteOffsetForTheSameInstant()
    {
        var utc = new DateTimeOffset(2026, 7, 1, 14, 0, 0, TimeSpan.Zero);

        SiteLocalZone.Express(utc, null, NewYork, out var expressed, out var zone).Should().BeNull();

        expressed.Should().Be(utc);
        expressed.Offset.Should().Be(TimeSpan.FromHours(-4));
        zone.Should().Be(NewYork);
    }

    [Fact]
    public void UtcTime_UsesTheOffsetInForceAtThatInstantAcrossDaylightSaving()
    {
        var winter = new DateTimeOffset(2026, 1, 15, 14, 0, 0, TimeSpan.Zero);

        SiteLocalZone.Express(winter, null, NewYork, out var expressed, out _).Should().BeNull();

        expressed.Offset.Should().Be(TimeSpan.FromHours(-5));
    }

    [Fact]
    public void TimeAtTheSiteOffset_KeepsItsOffsetAndTakesTheSiteZone()
    {
        var local = new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.FromHours(-4));

        SiteLocalZone.Express(local, null, NewYork, out var expressed, out var zone).Should().BeNull();

        expressed.Should().Be(local);
        expressed.Offset.Should().Be(local.Offset);
        zone.Should().Be(NewYork);
    }

    [Fact]
    public void TimeAtAnotherOffset_IsRefusedWithoutAZoneOfItsOwn()
    {
        var elsewhere = new DateTimeOffset(2026, 7, 1, 16, 0, 0, TimeSpan.FromHours(2));

        var problem = SiteLocalZone.Express(elsewhere, null, NewYork, out _, out _);

        problem.Should().Contain(NewYork).And.Contain("-04:00").And.Contain("+02:00");
    }

    [Fact]
    public void CallersOwnZone_IsKeptAsSentForTheInstantCheckToJudge()
    {
        var paris = new DateTimeOffset(2026, 7, 1, 16, 0, 0, TimeSpan.FromHours(2));

        SiteLocalZone.Express(paris, " Europe/Paris ", NewYork, out var expressed, out var zone).Should().BeNull();

        expressed.Should().Be(paris);
        expressed.Offset.Should().Be(TimeSpan.FromHours(2));
        zone.Should().Be("Europe/Paris");
    }

    [Fact]
    public void SiteWithoutAZone_LeavesTheTimeAsSentAndRecordsNoZone()
    {
        var elsewhere = new DateTimeOffset(2026, 7, 1, 16, 0, 0, TimeSpan.FromHours(2));

        SiteLocalZone.Express(elsewhere, null, null, out var expressed, out var zone).Should().BeNull();

        expressed.Offset.Should().Be(TimeSpan.FromHours(2));
        zone.Should().BeNull();
    }
}
