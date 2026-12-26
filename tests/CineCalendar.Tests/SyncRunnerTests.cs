using System.Net;

using CineCalendar.Data;
using CineCalendar.Showtimes;

using Microsoft.EntityFrameworkCore;

using static CineCalendar.Tests.SyncHarness;

namespace CineCalendar.Tests;

public class SyncRunnerTests
{
    [Fact]
    public async Task A_new_install_fetches_the_cinemas_and_then_the_default_ones_listings()
    {
        await using var app = await CreateAsync();

        await app.RunAsync();

        Assert.Equal(
            [
                "/v5/chains/cineworld/cinemas?country=GB&per_page=50",
                "/v5/chains/cineworld/cinemas?country=GB&per_page=50&cursor=cinemas2",
                "/v5/showtimes?country=GB&cinema_id=92&from=2026-12-27&per_page=50",
                "/v5/showtimes?country=GB&cinema_id=92&from=2026-12-27&per_page=50&cursor=show2",
                "/v5/films?country=GB&cinema_id=92&per_page=50",
            ],
            app.Api.Requests);
        Assert.All(app.Api.Tokens, t => Assert.Equal("Bearer test-token", t));

        // Showing 4 is on both pages, which the API says can happen.
        var showings = await app.ShowingsAsync();
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], showings.Select(s => s.Id));
        Assert.Equal(new TimeOnly(19, 40), showings[2].LocalTime);
        Assert.Equal([101, 102], showings[4].FilmIds);
        Assert.False(showings[4].SoldOut);
        Assert.True(showings[5].SoldOut);

        var weston = await app.CinemaAsync(Weston);
        Assert.NotNull(weston.ListingsUpdatedAt);
        Assert.Equal(3, weston.SyncCost);
        Assert.Equal(5, (await app.Quota.GetStatusAsync(TestContext.Current.CancellationToken)).Used);
    }

    [Fact]
    public async Task Local_times_are_kept_in_summer_time()
    {
        await using var app = await CreateAsync(new DateTimeOffset(2027, 7, 1, 8, 0, 0, TimeSpan.Zero));
        app.Api.Answer = url => url.Contains("/showtimes")
            ? (HttpStatusCode.OK, """{"meta":{"per_page":50,"total_count":1,"next_cursor":null},"data":[{"id":1,"cinema_id":92,"film_ids":[101],"starts_at":"2027-07-01T19:40:00+01:00","booking_link":"javascript:alert(1)"}]}""")
            : FakeShowtimesApi.FromFixtures(url);

        await app.RunAsync();

        var showing = Assert.Single(await app.ShowingsAsync());
        Assert.Equal(new TimeOnly(19, 40), showing.LocalTime);
        Assert.Equal(new DateTime(2027, 7, 1, 18, 40, 0, DateTimeKind.Utc), showing.StartsAt);
        Assert.Null(showing.BookingLink);
    }

    [Fact]
    public async Task Listings_refresh_once_a_day_after_6am_uk_time()
    {
        // In July 6am in the UK is 5am UTC.
        await using var app = await CreateAsync(new DateTimeOffset(2027, 7, 1, 20, 0, 0, TimeSpan.Zero));
        await app.RunAsync();
        app.Api.Requests.Clear();

        app.Time.SetUtcNow(new DateTimeOffset(2027, 7, 2, 4, 50, 0, TimeSpan.Zero));
        await app.RunAsync();
        Assert.Empty(app.Api.Requests);

        app.Time.SetUtcNow(new DateTimeOffset(2027, 7, 2, 5, 1, 0, TimeSpan.Zero));
        await app.RunAsync();
        await app.RunAsync();

        // No films request: every title is already known.
        Assert.Equal(2, app.Api.Requests.Count);
        Assert.All(app.Api.Requests, r => Assert.Contains("/showtimes", r));
    }

    [Fact]
    public async Task A_failure_part_way_keeps_the_old_listings_and_waits_an_hour()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        var before = (await app.ShowingsAsync()).Select(s => s.Id).ToList();

        app.Time.Advance(TimeSpan.FromDays(1));
        app.Api.Answer = url => url.Contains("cursor=show2") ? (HttpStatusCode.InternalServerError, "secret detail") : FakeShowtimesApi.FromFixtures(url);
        await app.RunAsync();

        Assert.Equal(before, (await app.ShowingsAsync()).Select(s => s.Id));
        var weston = await app.CinemaAsync(Weston);
        Assert.Equal(SyncProblem.Failed, weston.Problem);
        Assert.DoesNotContain("secret", weston.ProblemDetail);

        app.Api.Requests.Clear();
        app.Restart();
        app.Time.Advance(TimeSpan.FromMinutes(55));
        await app.RunAsync();
        Assert.Empty(app.Api.Requests);

        app.Api.Answer = FakeShowtimesApi.FromFixtures;
        app.Time.Advance(TimeSpan.FromMinutes(10));
        await app.RunAsync();
        Assert.Equal(SyncProblem.None, (await app.CinemaAsync(Weston)).Problem);
    }

    [Fact]
    public async Task A_fault_that_lasts_all_day_doesnt_use_up_the_quota()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        app.Time.Advance(TimeSpan.FromDays(1));
        app.Api.Requests.Clear();
        app.Api.Answer = url => url.Contains("cursor=show2") ? (HttpStatusCode.InternalServerError, "") : FakeShowtimesApi.FromFixtures(url);

        for (var minutes = 0; minutes < 24 * 60; minutes += 10)
        {
            await app.RunAsync();
            app.Time.Advance(TimeSpan.FromMinutes(10));
        }

        // Tries at about 0, 1, 3, 7 and 15 hours, at two requests each.
        Assert.Equal(10, app.Api.Requests.Count);
    }

    [Fact]
    public async Task Showings_are_kept_when_only_the_film_titles_fail()
    {
        await using var app = await CreateAsync();
        app.Api.Answer = url => url.Contains("/films") ? (HttpStatusCode.InternalServerError, "") : FakeShowtimesApi.FromFixtures(url);
        await app.RunAsync();
        Assert.Equal(7, (await app.ShowingsAsync()).Count);
        Assert.Equal(SyncProblem.None, (await app.CinemaAsync(Weston)).Problem);
    }

    [Fact]
    public async Task An_afternoon_sync_keeps_todays_earlier_showings_and_drops_cancelled_ones()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();

        // At 3pm the API no longer lists the 10am and 2:30pm showings, and tomorrow's are cancelled.
        app.Time.SetUtcNow(new DateTimeOffset(2026, 12, 27, 15, 0, 0, TimeSpan.Zero));
        await app.UpdateCinemaAsync(Weston, c => c.ListingsUpdatedAt = null);
        app.Api.Answer = url => url.Contains("/showtimes")
            ? (HttpStatusCode.OK, """{"meta":{"per_page":50,"total_count":1,"next_cursor":null},"data":[{"id":3,"cinema_id":92,"film_ids":[101],"starts_at":"2026-12-27T19:40:00+00:00"}]}""")
            : FakeShowtimesApi.FromFixtures(url);
        await app.RunAsync();

        Assert.Equal([1, 2, 3], (await app.ShowingsAsync()).Select(s => s.Id));
    }

    [Fact]
    public async Task An_empty_answer_doesnt_wipe_the_listings()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        app.Time.Advance(TimeSpan.FromDays(1));
        app.Api.Answer = url => url.Contains("/showtimes") ? FakeShowtimesApi.Empty : FakeShowtimesApi.FromFixtures(url);

        await app.RunAsync();

        Assert.Equal(7, (await app.ShowingsAsync()).Count);
        Assert.Equal(SyncProblem.Failed, (await app.CinemaAsync(Weston)).Problem);
    }

    [Fact]
    public async Task An_unexpected_error_while_saving_is_shown_too()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        app.Time.Advance(TimeSpan.FromDays(1));
        await using (var db = app.CreateDbContext())
        {
            await db.Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER Broken BEFORE INSERT ON Showings BEGIN SELECT RAISE(ABORT, 'disk full'); END", TestContext.Current.CancellationToken);
        }

        await Assert.ThrowsAsync<DbUpdateException>(app.RunAsync);

        Assert.Equal(7, (await app.ShowingsAsync()).Count);
        var weston = await app.CinemaAsync(Weston);
        Assert.Equal(SyncProblem.Failed, weston.Problem);
        Assert.DoesNotContain("disk full", weston.ProblemDetail);
        Assert.True(weston.NextAttemptAt > app.Time.GetUtcNow().UtcDateTime);
    }

    [Fact]
    public async Task Only_cinemas_viewed_in_the_last_14_days_are_refreshed()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        app.Api.Requests.Clear();

        app.Time.Advance(TimeSpan.FromDays(15));
        await app.RunAsync();
        Assert.All(app.Api.Requests, r => Assert.Contains("/chains/", r));

        await app.ViewAsync(Weston);
        await app.RunAsync();
        Assert.Contains(app.Api.Requests, r => r.Contains("cinema_id=92"));
    }

    [Fact]
    public async Task The_cinema_list_refreshes_weekly()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        app.Api.Requests.Clear();

        app.Time.Advance(TimeSpan.FromDays(6.9));
        await app.RunAsync();
        Assert.DoesNotContain(app.Api.Requests, r => r.Contains("/chains/"));

        app.Time.Advance(TimeSpan.FromDays(0.2));
        await app.RunAsync();
        Assert.Equal(2, app.Api.Requests.Count(r => r.Contains("/chains/")));
    }

    [Fact]
    public async Task Nothing_is_sent_without_a_token()
    {
        await using var app = await CreateAsync();
        app.Options.CurrentValue.ApiToken = " ";
        await app.RunAsync();
        Assert.Empty(app.Api.Requests);
    }

    [Fact]
    public async Task A_rejected_token_stops_everything_until_it_changes()
    {
        await using var app = await CreateAsync();
        app.Api.Answer = _ => (HttpStatusCode.Forbidden, "{}");
        await app.RunAsync();
        app.Restart();
        await app.RunAsync();
        Assert.Single(app.Api.Requests);

        // A corrected token is tried straight away.
        app.Options.CurrentValue.ApiToken = "better-token";
        app.Api.Answer = FakeShowtimesApi.FromFixtures;
        await app.RunAsync();
        Assert.Equal(7, (await app.ShowingsAsync()).Count);
    }

    [Fact]
    public async Task It_stops_at_190_requests_in_7_days_and_remembers_across_restarts()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        await app.SpendAsync(RequestQuota.OwnLimit - 5, ago: TimeSpan.FromDays(2));
        app.Api.Requests.Clear();
        app.Time.Advance(TimeSpan.FromDays(1));

        app.Restart();
        await app.RunAsync();

        Assert.Empty(app.Api.Requests);
        Assert.Equal(SyncProblem.WaitingForQuota, (await app.CinemaAsync(Weston)).Problem);
        var status = await app.Quota.GetStatusAsync(TestContext.Current.CancellationToken);
        Assert.Equal((190, 0), (status.Used, status.Available));
        Assert.NotNull(status.FreesUpAt);

        // The older requests expire 7 days after they were sent.
        app.Time.Advance(TimeSpan.FromDays(4.1));
        await app.RunAsync();
        Assert.Contains(app.Api.Requests, r => r.Contains("cinema_id=92"));
    }

    [Fact]
    public async Task The_apis_own_count_is_followed_when_its_lower()
    {
        await using var app = await CreateAsync();
        app.Api.Remaining = 9;
        await app.RunAsync();

        // One request was enough to learn that another machine has used the rest.
        Assert.Single(app.Api.Requests);
        Assert.Equal(0, (await app.Quota.GetStatusAsync(TestContext.Current.CancellationToken)).Available);

        app.Api.Remaining = 180;
        app.Time.Advance(TimeSpan.FromHours(3));
        await app.RunAsync();
        Assert.Equal(7, (await app.ShowingsAsync()).Count);
    }

    [Fact]
    public async Task A_spent_quota_answer_waits_for_as_long_as_the_api_says()
    {
        await using var app = await CreateAsync();
        app.Api.Answer = _ => (HttpStatusCode.TooManyRequests, File.ReadAllText(Path.Combine(FakeShowtimesApi.Fixtures, "quota-spent.json")));
        await app.RunAsync();
        app.Time.Advance(TimeSpan.FromDays(2.9));
        await app.RunAsync();
        Assert.Single(app.Api.Requests);

        app.Api.Answer = FakeShowtimesApi.FromFixtures;
        app.Time.Advance(TimeSpan.FromDays(0.2));
        await app.RunAsync();
        Assert.True(app.Api.Requests.Count > 1);
    }

    [Fact]
    public async Task Another_cinema_cant_spend_what_the_default_needs()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        await app.UpdateCinemaAsync(Weston, c => c.SyncCost = 10);
        await app.UpdateCinemaAsync(TheO2, c => c.SyncCost = 18);
        await app.SpendAsync(110);
        await app.ViewAsync(TheO2);
        app.Api.Requests.Clear();

        await app.RunAsync();

        // 75 left, but Weston needs 67 of those for the rest of the week.
        Assert.Empty(app.Api.Requests);
        Assert.Equal(SyncProblem.WaitingForQuota, (await app.CinemaAsync(TheO2)).Problem);

        // Weston itself can still use them, ahead of the cinema that is waiting.
        app.Time.Advance(TimeSpan.FromDays(1));
        await app.RunAsync();
        Assert.Contains("cinema_id=92", app.Api.Requests[0]);
    }

    [Fact]
    public async Task A_low_count_from_last_night_doesnt_delay_the_morning_refresh()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        await app.UpdateCinemaAsync(Weston, c => c.SyncCost = 10);

        // At 8pm the API said 12 were left, 2 above the margin. Weston's requests from a week ago expire at 5am.
        app.Time.SetUtcNow(new DateTimeOffset(2026, 12, 28, 20, 0, 0, TimeSpan.Zero));
        await app.SpendAsync(10, Weston, TimeSpan.FromDays(7) - TimeSpan.FromHours(9));
        await using (var db = app.CreateDbContext())
        {
            db.ApiRequests.Add(new ApiRequest { SentAt = app.Time.GetUtcNow().UtcDateTime, Endpoint = "test", Remaining = 12 });
            await db.SaveChangesAsync(TestContext.Current.CancellationToken);
        }

        app.Api.Requests.Clear();
        await app.RunAsync();
        Assert.Empty(app.Api.Requests);

        app.Time.SetUtcNow(new DateTimeOffset(2026, 12, 29, 6, 1, 0, TimeSpan.Zero));
        await app.RunAsync();
        Assert.Contains(app.Api.Requests, r => r.Contains("cinema_id=92"));
    }

    [Fact]
    public async Task Small_cinemas_dont_jump_ahead_of_a_big_one_that_is_waiting()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        await app.UpdateCinemaAsync(TheO2, c => c.SyncCost = 22);
        await app.UpdateCinemaAsync(98, c => (c.SyncCost, c.ListingsUpdatedAt) = (5, app.Time.GetUtcNow().UtcDateTime.AddDays(-2)));
        await app.ViewAsync(TheO2);
        await app.ViewAsync(98);
        await app.SpendAsync(150);
        app.Api.Requests.Clear();

        // 35 left and 19 held for Weston: enough for the small one, but the big one was first.
        await app.RunAsync();

        Assert.Empty(app.Api.Requests);
        Assert.Equal(SyncProblem.WaitingForQuota, (await app.CinemaAsync(98)).Problem);
    }

    [Fact]
    public async Task A_cinema_bigger_than_expected_stops_after_one_page()
    {
        await using var app = await CreateAsync();
        await app.RunAsync();
        await app.SpendAsync(155);
        await app.ViewAsync(TheO2);
        app.Api.Requests.Clear();
        app.Api.Answer = url => url.Contains("cinema_id=58")
            ? (HttpStatusCode.OK, """{"meta":{"per_page":50,"total_count":1043,"next_cursor":"more"},"data":[]}""")
            : FakeShowtimesApi.FromFixtures(url);

        await app.RunAsync();

        Assert.Single(app.Api.Requests);
        var o2 = await app.CinemaAsync(TheO2);
        Assert.Equal(22, o2.SyncCost);
        Assert.Equal(SyncProblem.WaitingForQuota, o2.Problem);
    }

    /// <summary>Real responses stay out of the public repo, so this only runs where they've been saved.</summary>
    [Fact]
    public async Task Real_saved_responses_sync()
    {
        var folder = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../../.local/fixtures"));
        Assert.SkipUnless(File.Exists(Path.Combine(folder, "showtimes-92-p1.json")), "No saved API responses on this machine.");
        await using var app = await CreateAsync(new DateTimeOffset(2026, 12, 26, 22, 5, 0, TimeSpan.Zero));
        var pages = new Dictionary<string, int>();
        app.Api.Answer = url =>
        {
            var name = url.Contains("/chains/") ? "cinemas" : url.Contains("/films") ? "films-92" : "showtimes-92";
            pages[name] = pages.GetValueOrDefault(name) + 1;
            return (HttpStatusCode.OK, File.ReadAllText(Path.Combine(folder, $"{name}-p{pages[name]}.json")));
        };

        await app.RunAsync();

        Assert.Equal(12, app.Api.Requests.Count);
        Assert.Equal(410, (await app.ShowingsAsync()).Count);
        await using var db = app.CreateDbContext();
        Assert.Equal(100, await db.Cinemas.CountAsync(TestContext.Current.CancellationToken));
        Assert.Equal(13, await db.Cinemas.CountAsync(c => c.Closed, TestContext.Current.CancellationToken));
        Assert.Equal(23, await db.Films.CountAsync(TestContext.Current.CancellationToken));
    }
}
