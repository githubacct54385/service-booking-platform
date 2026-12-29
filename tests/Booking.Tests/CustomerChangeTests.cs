using Booking.Web.Data;

namespace Booking.Tests;

public class CustomerChangeTests(Postgres postgres)
{
    private static string Manage(string token, string? handler = null) =>
        $"Bookings/Manage/{token}" + (handler is null ? "" : $"?handler={handler}");

    /// <summary>Submits a form on the manage page, which lives at the page's own address.</summary>
    private static async Task<string> PostAsync(HttpClient client, string token, string handler, params (string, string)[] fields)
    {
        var form = await client.FillAsync(Manage(token), fields);
        return await client.PostAsync(Manage(token, handler), form).PageAsync();
    }

    [Fact]
    public async Task Confirming_emails_a_link_to_manage_the_appointment()
    {
        using var app = new BookingApp(postgres);
        var (_, token, _) = await app.BookedAsync();

        var mail = app.Email.Sent.Last();

        Assert.Equal("You're booked", mail.Subject);
        Assert.EndsWith($"/Bookings/Manage/{token}", mail.Link);
    }

    [Fact]
    public async Task Customer_cancels_and_the_time_opens_up_again()
    {
        using var app = new BookingApp(postgres);
        var (slot, token, id) = await app.BookedAsync();

        var page = await PostAsync(app.Browser(), token, "Cancel");

        Assert.Contains("Appointment cancelled", page);
        Assert.Equal(AppointmentStatus.Cancelled, (await app.AppointmentAsync(id)).Status);
        Assert.Contains($"href=\"/Bookings/New/{slot}\"", await app.Browser().GetStringAsync("/"));
        Assert.Equal(["Customer: Confirmed", "Customer: Cancelled"], await app.HistoryAsync(id));
        Assert.Equal("Your appointment is cancelled", app.Email.Sent.Last().Subject);
    }

    [Fact]
    public async Task Customer_reschedules_and_the_old_time_is_freed()
    {
        using var app = new BookingApp(postgres);
        var (oldSlot, token, id) = await app.BookedAsync();
        var newSlot = await app.OtherSlotAsync(oldSlot);

        var page = await PostAsync(app.Browser(), token, "Move", ("slotId", $"{newSlot}"));

        Assert.Contains("Your appointment has moved.", page);
        Assert.Equal(newSlot, (await app.AppointmentAsync(id)).SlotId);
        var home = await app.Browser().GetStringAsync("/");
        Assert.Contains($"href=\"/Bookings/New/{oldSlot}\"", home);
        Assert.DoesNotContain($"href=\"/Bookings/New/{newSlot}\"", home);
    }

    [Fact]
    public async Task Customer_cannot_move_into_a_taken_time()
    {
        using var app = new BookingApp(postgres);
        var (slot, token, id) = await app.BookedAsync();
        var wanted = await app.OtherSlotAsync(slot);
        var client = app.Browser();
        var form = await client.FillAsync(Manage(token), ("slotId", $"{wanted}"));
        await app.Browser().BookAsync(wanted, "quicker@example.com");

        var page = await client.PostAsync(Manage(token, "Move"), form).PageAsync();

        Assert.Contains("just taken", page);
        Assert.Equal(slot, (await app.AppointmentAsync(id)).SlotId);
    }

    [Theory]
    [InlineData("Cancel")]
    [InlineData("Move")]
    public async Task Nothing_changes_inside_the_notice_period(string handler)
    {
        using var app = new BookingApp(postgres);
        var (slot, token, id) = await app.BookedAsync();
        var client = app.Browser();
        var form = await client.FillAsync(Manage(token), ("slotId", $"{await app.OtherSlotAsync(slot)}"));
        var startsAt = await app.QueryAsync(db => Task.FromResult(db.Slots.Single(s => s.Id == slot).StartsAt));
        app.Clock.SetUtcNow(startsAt.AddHours(-23));

        var page = await client.PostAsync(Manage(token, handler), form).PageAsync();

        Assert.Contains("can no longer be changed", page);
        var appointment = await app.AppointmentAsync(id);
        Assert.Equal((AppointmentStatus.Confirmed, slot), (appointment.Status, appointment.SlotId));
    }

    [Fact]
    public async Task An_altered_link_cannot_cancel()
    {
        using var app = new BookingApp(postgres);
        var (_, token, id) = await app.BookedAsync();
        var client = app.Browser();
        var form = await client.FillAsync(Manage(token));
        var altered = (token[0] == 'A' ? "B" : "A") + token[1..];

        var page = await client.PostAsync(Manage(altered, "Cancel"), form).PageAsync();

        Assert.Contains("no longer works", page);
        Assert.Equal(AppointmentStatus.Confirmed, (await app.AppointmentAsync(id)).Status);
    }

    [Fact]
    public async Task The_link_stops_working_once_the_appointment_has_started()
    {
        using var app = new BookingApp(postgres);
        var (_, token, _) = await app.BookedAsync();
        app.Clock.Advance(TimeSpan.FromDays(30));

        var page = await app.Browser().GetStringAsync(Manage(token));

        Assert.DoesNotContain("<form", page);
    }

    [Fact]
    public async Task Cancelling_twice_is_harmless()
    {
        using var app = new BookingApp(postgres);
        var (_, token, id) = await app.BookedAsync();
        var client = app.Browser();
        var form = await client.FillAsync(Manage(token));

        await client.PostAsync(Manage(token, "Cancel"), form);
        var page = await client.PostAsync(Manage(token, "Cancel"), form).PageAsync();

        Assert.Contains("Appointment cancelled", page);
        Assert.Equal(2, (await app.HistoryAsync(id)).Count);
    }
}
