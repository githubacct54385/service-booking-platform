using Microsoft.EntityFrameworkCore;

namespace Booking.Web.Data;

public static class SlotLocks
{
    /// <summary>
    /// True if the slot can still be booked. Holds a shared lock until the transaction ends,
    /// so the owner cannot remove the slot between this check and the booking being saved.
    /// </summary>
    public static async Task<bool> LockOpenSlotAsync(this BookingDbContext db, int slotId, DateTimeOffset now) =>
        (await db.Slots
            .FromSql($"""SELECT * FROM "Slots" WHERE "Id" = {slotId} AND "StartsAt" > {now} AND "RemovedAt" IS NULL AND NOT EXISTS (SELECT 1 FROM "Services" s WHERE s."Id" = "Slots"."ServiceId" AND s."Retired") AND NOT EXISTS (SELECT 1 FROM "Staff" t WHERE t."Id" = "Slots"."StaffId" AND t."Removed") FOR SHARE""")
            .AsNoTracking()
            .ToListAsync()).Count == 1;
}
