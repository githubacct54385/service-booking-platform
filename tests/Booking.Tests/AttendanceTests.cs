using Microsoft.EntityFrameworkCore;

namespace Booking.Tests;

public class AttendanceTests(Postgres postgres)
{
    private static async Task<string> PostAsync(
        HttpClient client, string url, string handler, params (string, string)[] fields)
    {
        var form = await client.FillAsync(url, fields);
        return await client.PostAsync($"{url}?handler={handler}", form).PageAsync();
    }

    /// <summary>Moves a booked time into the past. The clock stays put, so the owner stays signed in.</summary>
    private static Task<int> HappenedAsync(BookingApp app, int slotId, int daysAgo = 1)
    {
        var start = app.Clock.GetUtcNow().AddDays(-daysAgo);
        return app.QueryAsync(db => db.Slots.Where(s => s.Id == slotId).ExecuteUpdateAsync(u => u
            .SetProperty(s => s.StartsAt, start)
            .SetProperty(s => s.EndsAt, start.AddMinutes(30))));
    }

    [Fact]
    public async Task A_past_appointment_is_listed_and_can_be_marked_and_unmarked()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (slot, _, id) = await app.BookedAsync();
        await HappenedAsync(app, slot);

        var listed = await owner.Client.GetStringAsync("Owner/Past?filter=unmarked");
        await PostAsync(owner.Client, $"Owner/Appointment/{id}", "Attendance", ("attended", "false"));
        var noShows = await owner.Client.GetStringAsync("Owner/Past?filter=noshows");

        Assert.Contains("sam@example.com", await owner.Client.GetStringAsync($"Owner/Appointment/{id}"));
        Assert.Contains($"Owner/Appointment/{id}", listed);
        Assert.Contains($"Owner/Appointment/{id}", noShows);
        Assert.False((await app.AppointmentAsync(id)).Attended);

        await PostAsync(owner.Client, $"Owner/Appointment/{id}", "Attendance");

        Assert.Null((await app.AppointmentAsync(id)).Attended);
        Assert.Equal(["Owner: Marked no-show", "Owner: Cleared attendance"], (await app.HistoryAsync(id)).TakeLast(2));
    }

    [Fact]
    public async Task Marking_twice_from_the_list_is_recorded_once()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (slot, _, id) = await app.BookedAsync();
        await HappenedAsync(app, slot);
        var form = await owner.Client.FillAsync("Owner/Past", ("attended", "true"));
        var body = await form.ReadAsStringAsync();

        for (var i = 0; i < 2; i++)
        {
            await owner.Client.PostAsync($"Owner/Past?handler=Mark&id={id}",
                new StringContent(body, null, "application/x-www-form-urlencoded"));
        }

        Assert.True((await app.AppointmentAsync(id)).Attended);
        Assert.Single(await app.HistoryAsync(id), h => h == "Owner: Marked came");
    }

    [Fact]
    public async Task Earlier_no_shows_are_pointed_out_on_the_next_booking()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (missed, _, missedId) = await app.BookedAsync();
        await HappenedAsync(app, missed);
        await PostAsync(owner.Client, $"Owner/Appointment/{missedId}", "Attendance", ("attended", "false"));

        var (_, _, nextId) = await app.BookedAsync(daysAway: 5);

        Assert.Contains("1 no-show before", await owner.Client.GetStringAsync("Owner"));
        Assert.Contains("1 earlier no-show", await owner.Client.GetStringAsync($"Owner/Appointment/{nextId}"));
    }

    [Fact]
    public async Task An_appointment_that_has_not_started_cannot_be_marked()
    {
        using var app = new BookingApp(postgres);
        var owner = await app.SignedInOwnerAsync();
        var (_, _, id) = await app.BookedAsync();

        await PostAsync(owner.Client, $"Owner/Appointment/{id}", "Attendance", ("attended", "false"));

        Assert.Null((await app.AppointmentAsync(id)).Attended);
        Assert.DoesNotContain($"Owner/Appointment/{id}", await owner.Client.GetStringAsync("Owner/Past"));
    }

    [Fact]
    public async Task A_visitor_cannot_see_or_mark_past_appointments()
    {
        using var app = new BookingApp(postgres);
        var (slot, _, id) = await app.BookedAsync();
        await HappenedAsync(app, slot);
        var visitor = app.Browser();
        var form = await visitor.FillAsync("Account/SignIn", ("attended", "false"));

        var list = await visitor.GetAsync("Owner/Past");
        await visitor.PostAsync($"Owner/Appointment/{id}?handler=Attendance", form);

        Assert.Equal("/Account/SignIn", list.RequestMessage!.RequestUri!.AbsolutePath);
        Assert.Null((await app.AppointmentAsync(id)).Attended);
    }
}
