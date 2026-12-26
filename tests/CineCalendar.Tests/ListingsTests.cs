using CineCalendar.Data;
using CineCalendar.Listings;
using CineCalendar.Services;
using CineCalendar.Sync;

using static CineCalendar.Tests.SyncHarness;

namespace CineCalendar.Tests;

public class ListingsTests
{
    private static readonly DateOnly Sunday = new(2026, 12, 27);

    [Fact]
    public async Task A_day_lists_films_by_first_showing()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        var listings = new ListingsQuery(app);

        var films = await listings.GetDayAsync(Weston, Sunday, eveningOnly: false, TestContext.Current.CancellationToken);
        Assert.Equal(["The Lighthouse Heist", "Penguins in Space", "Monsoon Letters"], films.Select(f => f.Title));
        Assert.Equal(["10:00am", "7:40pm"], films[0].Showings.Select(s => Display.Time(s.LocalTime)));
        Assert.Equal(150, films[0].RuntimeMinutes);

        // 6pm itself counts, and the morning film moves after it.
        var evening = await listings.GetDayAsync(Weston, Sunday, eveningOnly: true, TestContext.Current.CancellationToken);
        Assert.Equal(["Monsoon Letters", "The Lighthouse Heist"], evening.Select(f => f.Title));
    }

    [Fact]
    public async Task The_calendar_count_matches_the_days_list()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        var listings = new ListingsQuery(app);

        foreach (var evening in new[] { false, true })
        {
            var counts = await listings.CountFilmsAsync(Weston, Sunday, evening, TestContext.Current.CancellationToken);
            foreach (var day in new[] { Sunday, Sunday.AddDays(1), Sunday.AddDays(2) })
            {
                var films = await listings.GetDayAsync(Weston, day, evening, TestContext.Current.CancellationToken);
                Assert.Equal(films.Count, counts.GetValueOrDefault(day));
            }
        }

        var monday = await listings.GetDayAsync(Weston, Sunday.AddDays(1), eveningOnly: true, TestContext.Current.CancellationToken);
        Assert.Equal(("The Lighthouse Heist + Penguins in Space", (int?)248), (monday.Single().Title, monday.Single().RuntimeMinutes));
        Assert.Equal(new DateOnly(2027, 2, 23), await listings.GetLastDayAsync(Weston, TestContext.Current.CancellationToken));
    }

    [Theory]
    [InlineData("weston-super-mare", "Weston Supermare")]
    [InlineData("Weston super Mare", "Weston Supermare")]
    [InlineData("weston supermare", "Weston Supermare")]
    [InlineData("ab4 5cd", "Yeovil")]
    [InlineData("st examples", "St Example's")]
    [InlineData("oldtown", null)]
    public async Task Search_ignores_punctuation_and_hides_closed_cinemas(string search, string? expected)
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        using var signal = new SyncSignal();
        var found = await new CinemaDirectory(app, app.Options, signal, app.Time).SearchAsync(search, TestContext.Current.CancellationToken);
        Assert.Equal(expected is null ? [] : [expected], found.Select(c => c.Name));
    }

    [Fact]
    public async Task Notices_explain_what_is_wrong()
    {
        await using var app = await CreateAsync();
        var notices = new SyncNotices(app, app.Quota, app.Options, new UkClock(app.Time));
        var token = TestContext.Current.CancellationToken;
        Assert.True((await notices.GetAsync(null, token))!.Reload);

        await app.RunAsync();
        Assert.Null(await notices.GetAsync(await app.CinemaAsync(Weston), token));

        await app.ViewAsync(TheO2);
        Assert.True((await notices.GetAsync(await app.CinemaAsync(TheO2), token))!.Reload);
        app.Time.Advance(TimeSpan.FromMinutes(5));
        Assert.False((await notices.GetAsync(await app.CinemaAsync(TheO2), token))!.Reload);

        await app.UpdateCinemaAsync(Weston, c => (c.Problem, c.ProblemDetail, c.NextAttemptAt) = (SyncProblem.Failed, "Broken.", new DateTime(2026, 12, 27, 15, 5, 0, DateTimeKind.Utc)));
        Assert.Equal("The last update failed. Broken. Trying again today at 3:05pm. You're seeing the last listings that arrived.",
            (await notices.GetAsync(await app.CinemaAsync(Weston), token))!.Text);

        app.Options.CurrentValue.ApiToken = null;
        Assert.Contains("No API token", (await notices.GetAsync(null, token))!.Text);
    }

    [Theory]
    [InlineData(null, null, "2026-12", "2026-12-27")]
    [InlineData("rubbish", "2026-99-99", "2026-12", "2026-12-27")]
    [InlineData(null, "2026-12-01", "2026-12", "2026-12-27")]
    [InlineData(null, "2027-01-05", "2027-01", "2027-01-05")]
    [InlineData("2027-01", null, "2027-01", null)]
    [InlineData("2020-01", null, "2026-12", "2026-12-27")]
    [InlineData("9999-12", "9999-12-31", "2026-12", "2026-12-27")]
    public void The_address_decides_what_is_shown(string? month, string? day, string expectedMonth, string? expectedDay)
    {
        var view = CalendarView.Parse(month, day, null, Sunday);
        Assert.Equal((expectedMonth, expectedDay), (view.Month.ToString("yyyy-MM"), view.Day?.ToString("yyyy-MM-dd")));
    }

    [Fact]
    public void Weeks_start_on_monday_and_finished_weeks_are_hidden()
    {
        // December 2026 starts on a Tuesday, February 2027 on a Monday.
        var first = new DateOnly(2026, 12, 1);
        var december = CalendarView.Parse(null, null, null, first).Cells(first).ToList();
        Assert.Equal([null, first], december.Take(2));
        Assert.Equal(35, december.Count);
        Assert.Equal(28, CalendarView.Parse("2027-02", null, null, Sunday).Cells(Sunday).Count());

        // Sunday 27 December is the last day of its week, so that week and the next are left.
        var late = CalendarView.Parse(null, null, null, Sunday).Cells(Sunday).ToList();
        Assert.Equal((14, new DateOnly(2026, 12, 21)), (late.Count, late[0]));
    }

    [Fact]
    public void Text_is_british_and_12_hour()
    {
        Assert.Equal(["12:05am", "12:00pm", "7:40pm"], new[] { new TimeOnly(0, 5), new TimeOnly(12, 0), new TimeOnly(19, 40) }.Select(Display.Time));
        Assert.Equal("Sunday 27 December", Display.LongDay(Sunday));
        Assert.Equal(["45m", "2h", "2h 30m"], new[] { 45, 120, 150 }.Select(Display.Runtime));
        Assert.Equal("Hindi, Malayalam, zzz", Display.LanguageNames(["hin", "mal", "zzz"]));
        Assert.Equal(["Screen 6", "IMAX"], new[] { "6", "IMAX" }.Select(Display.Screen));
    }

    [Theory]
    [InlineData("/?day=2026-12-28", "/?day=2026-12-28")]
    [InlineData("//evil.example", "/")]
    [InlineData("/\\evil.example", "/")]
    [InlineData("https://evil.example", "/")]
    [InlineData(null, "/")]
    public void Sign_in_only_returns_to_this_site(string? url, string expected) => Assert.Equal(expected, ReturnUrls.LocalOrHome(url));
}
