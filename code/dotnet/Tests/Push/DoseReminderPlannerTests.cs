using Api.Controllers.Levels;
using Api.Push;
using AwesomeAssertions;

namespace Tests.Push;

public class DoseReminderPlannerTests
{
    private static readonly TimeZoneInfo London = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    private static DateTime Utc(int year, int month, int day, int hour, int minute = 0) =>
        new(year, month, day, hour, minute, 0, DateTimeKind.Utc);

    private static NextDose Dose(string medication, DateTime nextDueAtUtc, DateTime? pausedAt = null) =>
        new(medication, 7, nextDueAtUtc.AddDays(-7), 1.0, nextDueAtUtc, pausedAt);

    private static ReminderSubject Own(params NextDose[] doses) => new(null, doses);

    // --- IsDue -----------------------------------------------------------------

    [Fact]
    public void IsDue_BeforeTheReminderTime_IsFalse()
    {
        // 07:59 GMT in January.
        DoseReminderPlanner.IsDue(Utc(2026, 1, 14, 7, 59), London, new TimeOnly(8, 0), null).Should().BeFalse();
    }

    [Fact]
    public void IsDue_AtOrAfterTheReminderTime_IsTrue()
    {
        DoseReminderPlanner.IsDue(Utc(2026, 1, 14, 8, 0), London, new TimeOnly(8, 0), null).Should().BeTrue();
        DoseReminderPlanner.IsDue(Utc(2026, 1, 14, 22, 0), London, new TimeOnly(8, 0), null).Should().BeTrue();
    }

    [Fact]
    public void IsDue_WhenTodaysHasBeenDealtWith_IsFalse()
    {
        DoseReminderPlanner.IsDue(Utc(2026, 1, 14, 9, 0), London, new TimeOnly(8, 0), new DateOnly(2026, 1, 14))
            .Should().BeFalse();
    }

    [Fact]
    public void IsDue_WhenOnlyYesterdaysHasBeenDealtWith_IsTrue()
    {
        DoseReminderPlanner.IsDue(Utc(2026, 1, 14, 9, 0), London, new TimeOnly(8, 0), new DateOnly(2026, 1, 13))
            .Should().BeTrue();
    }

    [Fact]
    public void IsDue_InSummer_UsesBritishSummerTime()
    {
        // 07:30 UTC is 08:30 BST.
        DoseReminderPlanner.IsDue(Utc(2026, 7, 14, 6, 59), London, new TimeOnly(8, 0), null).Should().BeFalse();
        DoseReminderPlanner.IsDue(Utc(2026, 7, 14, 7, 0), London, new TimeOnly(8, 0), null).Should().BeTrue();
    }

    [Fact]
    public void IsDue_ForATimeTheClocksSkip_IsTrueOnceTheyHaveMovedPastIt()
    {
        // 29 March 2026: 01:00 GMT becomes 02:00 BST, so 01:30 never happens.
        DoseReminderPlanner.IsDue(Utc(2026, 3, 29, 0, 59), London, new TimeOnly(1, 30), null).Should().BeFalse();
        DoseReminderPlanner.IsDue(Utc(2026, 3, 29, 1, 0), London, new TimeOnly(1, 30), null).Should().BeTrue();
    }

    [Fact]
    public void LocalDate_JustAfterMidnightInSummer_IsTheNextDay()
    {
        // 23:30 UTC on 14 July is 00:30 BST on the 15th.
        DoseReminderPlanner.LocalDate(Utc(2026, 7, 14, 23, 30), London).Should().Be(new DateOnly(2026, 7, 15));
    }

    // --- Plan ------------------------------------------------------------------

    [Fact]
    public void Plan_WithNothingDueTodayOrYesterday_IsNull()
    {
        var today = new DateOnly(2026, 1, 14);

        DoseReminderPlanner.Plan(today, London, [
            Own(Dose("Semaglutide", Utc(2026, 1, 15, 9)), Dose("Tirzepatide", Utc(2026, 1, 12, 9))),
        ]).Should().BeNull();
    }

    [Fact]
    public void Plan_WithOneDoseDueToday_SaysDoseDue()
    {
        var notification = DoseReminderPlanner.Plan(new DateOnly(2026, 1, 14), London, [
            Own(Dose("Semaglutide", Utc(2026, 1, 14, 18))),
        ]);

        notification.Should().Be(new PushNotification("Dose due", "Semaglutide: due today"));
    }

    [Fact]
    public void Plan_IncludesDosesDueYesterday_ButNotTheDayBefore()
    {
        var notification = DoseReminderPlanner.Plan(new DateOnly(2026, 1, 14), London, [
            Own(
                Dose("Semaglutide", Utc(2026, 1, 13, 9)),
                Dose("Tirzepatide", Utc(2026, 1, 12, 23)),
                Dose("Retatrutide", Utc(2026, 1, 14, 9))),
        ]);

        notification.Should().Be(new PushNotification(
            "Doses due", "Semaglutide: due yesterday\nRetatrutide: due today"));
    }

    [Fact]
    public void Plan_LeavesOutPausedMedications()
    {
        DoseReminderPlanner.Plan(new DateOnly(2026, 1, 14), London, [
            Own(Dose("Semaglutide", Utc(2026, 1, 14, 9), pausedAt: Utc(2026, 1, 10, 9))),
        ]).Should().BeNull();
    }

    [Fact]
    public void Plan_NamesManagedUsers_AfterTheRecipientsOwnDoses()
    {
        var notification = DoseReminderPlanner.Plan(new DateOnly(2026, 1, 14), London, [
            Own(Dose("Tirzepatide", Utc(2026, 1, 14, 20))),
            new ReminderSubject("sarah", [Dose("Semaglutide", Utc(2026, 1, 14, 7))]),
        ]);

        notification!.Body.Should().Be("Tirzepatide: due today\nsarah, Semaglutide: due today");
    }

    [Fact]
    public void Plan_UsesLocalDates_NotUtcOnes()
    {
        // 23:30 UTC on 13 July is 00:30 BST on the 14th: due today, not yesterday.
        var notification = DoseReminderPlanner.Plan(new DateOnly(2026, 7, 14), London, [
            Own(Dose("Semaglutide", Utc(2026, 7, 13, 23, 30))),
        ]);

        notification!.Body.Should().Be("Semaglutide: due today");
    }
}
