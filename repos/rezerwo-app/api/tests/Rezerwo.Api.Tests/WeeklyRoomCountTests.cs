using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Rezerwo.Api.Infrastructure;
using Rezerwo.Api.Rooms;

namespace Rezerwo.Api.Tests;

// REZ-101: weekly_booking_count on GET /rooms. The office week runs from Monday 06:00 local
// office time (inclusive) to the next Monday 06:00 (exclusive); confirmed bookings are counted
// by starts_at_utc.
[TestFixture]
public sealed class WeeklyRoomCountTests
{
    // Monday. Warsaw (UTC+1) is at 06:30 local, already in the week starting 2026-11-30T05:00Z.
    // Lisbon (UTC+0) is at 05:30 local, still in the week ending 2026-11-30T06:00Z.
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-11-30T05:30:00Z");

    private static readonly (int Room, string StartsAtUtc, string Status)[] Bookings =
    [
        // Wisła (Warsaw): week 2026-11-30T05:00Z .. 2026-12-07T05:00Z.
        (1, "2026-11-30T05:00:00Z", "confirmed"), // exactly at the start: counted
        (1, "2026-12-03T09:00:00Z", "confirmed"), // inside: counted
        (1, "2026-12-02T09:00:00Z", "cancelled"), // cancelled: not counted
        (1, "2026-12-07T05:00:00Z", "confirmed"), // exactly at the end: not counted
        // Odra (Warsaw).
        (2, "2026-11-30T04:30:00Z", "confirmed"), // started before the week, overlaps it
        (2, "2026-12-07T04:30:00Z", "confirmed"), // last half hour of the week: counted
        // Warta (Warsaw): Lisbon week start, but before the Warsaw week.
        (3, "2026-11-23T06:00:00Z", "confirmed"),
        // Bzura (Warsaw, inactive): not listed at all.
        (6, "2026-12-01T09:00:00Z", "confirmed"),
        // Tejo (Lisbon): week 2026-11-23T06:00Z .. 2026-11-30T06:00Z.
        (7, "2026-11-23T06:00:00Z", "confirmed"), // exactly at the start: counted
        (7, "2026-11-30T05:15:00Z", "confirmed"), // Monday before 06:00 local: counted
        (7, "2026-11-30T06:00:00Z", "confirmed"), // exactly at the end: not counted
        // Douro (Lisbon).
        (8, "2026-11-23T05:30:00Z", "confirmed"), // started before the week, overlaps it
        (8, "2026-11-25T09:00:00Z", "cancelled"), // cancelled: not counted
        (8, "2026-12-01T09:00:00Z", "confirmed"), // in the Warsaw week only: not counted
    ];

    [Test]
    public async Task Rooms_list_counts_confirmed_bookings_in_each_office_week()
    {
        using var app = new ApiFactory();
        using var client = await CreateClient(app, Now, Bookings);

        var counts = await Counts(client, "/rooms");

        Assert.That(
            counts,
            Is.EqualTo(new[] { "1:2", "2:1", "3:0", "4:0", "5:0", "7:2", "8:0", "9:0" })
        );
    }

    [Test]
    public async Task Office_filter_keeps_weekly_counts()
    {
        using var app = new ApiFactory();
        using var client = await CreateClient(app, Now, Bookings);

        Assert.That(await Counts(client, "/rooms?officeId=2"), Is.EqualTo(new[] { "7:2", "8:0", "9:0" }));
        Assert.That(
            await Counts(client, "/rooms?officeId=1"),
            Is.EqualTo(new[] { "1:2", "2:1", "3:0", "4:0", "5:0" })
        );
    }

    [Test]
    public async Task Equipment_filter_is_case_insensitive_and_keeps_weekly_counts()
    {
        using var app = new ApiFactory();
        using var client = await CreateClient(app, Now, Bookings);

        Assert.That(
            await Counts(client, "/rooms?equipment=TABLICA"),
            Is.EqualTo(new[] { "1:2", "2:1", "3:0", "8:0" })
        );
        Assert.That(
            await Counts(client, "/rooms?officeId=1&equipment=Wideokonferencja"),
            Is.EqualTo(new[] { "1:2", "2:1", "4:0" })
        );
    }

    [Test]
    public async Task Rooms_without_bookings_are_listed_with_zero()
    {
        using var app = new ApiFactory();
        using var client = await CreateClient(app, Now, []);

        Assert.That(
            await Counts(client, "/rooms"),
            Is.EqualTo(new[] { "1:0", "2:0", "3:0", "4:0", "5:0", "7:0", "8:0", "9:0" })
        );
    }

    [Test]
    public async Task Spring_dst_week_is_167_hours_long_in_each_office()
    {
        // Clocks go forward on Sunday 2027-03-28 in both Warsaw and Lisbon.
        // Warsaw: 2027-03-22T05:00Z .. 2027-03-29T04:00Z. Lisbon: 2027-03-22T06:00Z .. 2027-03-29T05:00Z.
        using var app = new ApiFactory();
        using var client = await CreateClient(
            app,
            DateTimeOffset.Parse("2027-03-24T10:00:00Z"),
            [
                (1, "2027-03-22T05:00:00Z", "confirmed"), // start: counted
                (1, "2027-03-29T03:30:00Z", "confirmed"), // before the end: counted
                (1, "2027-03-29T04:00:00Z", "confirmed"), // end: not counted
                (2, "2027-03-29T04:30:00Z", "confirmed"), // start + 168 h would count it
                (7, "2027-03-22T06:00:00Z", "confirmed"), // start: counted
                (7, "2027-03-29T04:30:00Z", "confirmed"), // before the end: counted
                (8, "2027-03-29T05:00:00Z", "confirmed"), // end: not counted
                (8, "2027-03-22T05:30:00Z", "confirmed"), // before the start: not counted
            ]
        );

        Assert.That(
            await Counts(client, "/rooms"),
            Is.EqualTo(new[] { "1:2", "2:0", "3:0", "4:0", "5:0", "7:2", "8:0", "9:0" })
        );
    }

    [Test]
    public async Task Autumn_dst_week_is_169_hours_long_in_each_office()
    {
        // Clocks go back on Sunday 2026-10-25 in both Warsaw and Lisbon.
        // Warsaw: 2026-10-19T04:00Z .. 2026-10-26T05:00Z. Lisbon: 2026-10-19T05:00Z .. 2026-10-26T06:00Z.
        using var app = new ApiFactory();
        using var client = await CreateClient(
            app,
            DateTimeOffset.Parse("2026-10-21T10:00:00Z"),
            [
                (1, "2026-10-19T04:00:00Z", "confirmed"), // start: counted
                (1, "2026-10-26T04:30:00Z", "confirmed"), // start + 168 h would miss it
                (1, "2026-10-26T05:00:00Z", "confirmed"), // end: not counted
                (2, "2026-10-19T03:30:00Z", "confirmed"), // before the start: not counted
                (7, "2026-10-19T05:00:00Z", "confirmed"), // start: counted
                (7, "2026-10-26T05:30:00Z", "confirmed"), // start + 168 h would miss it
                (8, "2026-10-26T06:00:00Z", "confirmed"), // end: not counted
                (8, "2026-10-19T04:30:00Z", "confirmed"), // before the start: not counted
            ]
        );

        Assert.That(
            await Counts(client, "/rooms"),
            Is.EqualTo(new[] { "1:2", "2:0", "3:0", "4:0", "5:0", "7:2", "8:0", "9:0" })
        );
    }

    [TestCase("Europe/Warsaw", "2027-03-24T10:00:00Z", 167)]
    [TestCase("Europe/Lisbon", "2027-03-24T10:00:00Z", 167)]
    [TestCase("Europe/Warsaw", "2026-10-21T10:00:00Z", 169)]
    [TestCase("Europe/Lisbon", "2026-10-21T10:00:00Z", 169)]
    [TestCase("Europe/Warsaw", "2026-11-30T05:30:00Z", 168)]
    public void Office_week_bounds_are_converted_to_utc_separately(
        string zoneId,
        string now,
        int hours
    )
    {
        var zone = TimeZoneInfo.FindSystemTimeZoneById(zoneId);
        var (start, end) = RoomsController.OfficeWeek(DateTimeOffset.Parse(now), zone);

        Assert.That((end - start).TotalHours, Is.EqualTo(hours));
        Assert.That(TimeZoneInfo.ConvertTime(start, zone).DayOfWeek, Is.EqualTo(DayOfWeek.Monday));
        Assert.That(TimeZoneInfo.ConvertTime(start, zone).TimeOfDay, Is.EqualTo(TimeSpan.FromHours(6)));
        Assert.That(TimeZoneInfo.ConvertTime(end, zone).TimeOfDay, Is.EqualTo(TimeSpan.FromHours(6)));
    }

    [Test]
    public async Task Only_rooms_list_returns_weekly_booking_count()
    {
        using var app = new ApiFactory();
        using var client = await CreateClient(app, Now, Bookings);

        var rooms = await client.GetStringAsync("/rooms");
        Assert.That(rooms, Does.Contain("\"weekly_booking_count\""));

        foreach (
            var path in new[]
            {
                "/offices",
                "/rooms/1/availability?date=2026-12-03",
                "/bookings?mine=true",
                "/bookings",
            }
        )
        {
            using var response = await client.GetAsync(path);
            Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.OK), path);
            Assert.That(
                await response.Content.ReadAsStringAsync(),
                Does.Not.Contain("weekly_booking_count"),
                path
            );
        }
    }

    private static async Task<HttpClient> CreateClient(
        ApiFactory app,
        DateTimeOffset now,
        (int Room, string StartsAtUtc, string Status)[] bookings
    )
    {
        // The seed runs at host start with the clock time, so set the clock first,
        // then replace the seeded bookings with the scenario's own.
        app.Clock.AdjustTime(now);
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-User-Id", "9");
        await using var c = app.Services.GetRequiredService<Db>().Open();
        await c.ExecuteAsync("DELETE FROM bookings");
        foreach (var (room, startsAtUtc, status) in bookings)
        {
            var start = DateTimeOffset.Parse(startsAtUtc).UtcDateTime;
            await c.ExecuteAsync(
                "INSERT INTO bookings(room_id,organizer_id,cost_center_id,title,attendees_count,"
                    + "starts_at_utc,ends_at_utc,status,cost_minor,created_at_utc,cancelled_at_utc) "
                    + "VALUES(@room,1,1,'REZ-101',1,@start,@end,@status,0,@created,@cancelled)",
                new
                {
                    room,
                    start,
                    end = start.AddHours(1),
                    status,
                    created = start.AddDays(-7),
                    cancelled = status == "cancelled" ? start.AddDays(-1) : (DateTime?)null,
                }
            );
        }
        return client;
    }

    private static async Task<string[]> Counts(HttpClient client, string path)
    {
        var rooms = await client.GetFromJsonAsync<JsonElement[]>(path);
        return rooms!
            .Select(room => (
                Id: room.GetProperty("id").GetInt32(),
                Count: room.GetProperty("weekly_booking_count").GetInt32()
            ))
            .OrderBy(room => room.Id)
            .Select(room => $"{room.Id}:{room.Count}")
            .ToArray();
    }
}
