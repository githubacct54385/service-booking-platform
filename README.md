# service-booking-platform

A small appointment booking site for a single business, using a barber shop as the example.
ASP.NET Core Razor Pages on .NET 10, PostgreSQL, Docker.

## What it does

**Customers** pick an open time, confirm through an emailed link, and can cancel or reschedule from a
second link until 24 hours before. No account or password is needed.

**The owner** signs in with a password and an authenticator code, manages services and times, and can
move or cancel appointments. The customer is emailed, and every change is recorded with who made it.

## Owner sign-in

Set `Owner__Email` and `Owner__Password` in `.env` before the first start, open `/Owner`, and follow the
two-factor setup. Save the recovery codes, then remove the password from `.env`.
There is no registration page and no password reset.

## Run it

```sh
cp .env.example .env    # then fill it in
docker compose up --build
```

Open <http://localhost:8080>. Emails appear at <http://localhost:8025>.

## Test it

Needs the .NET 10 SDK and Docker.

```sh
dotnet build
pwsh tests/Booking.Tests/bin/Debug/net10.0/playwright.ps1 install chromium   # once
dotnet test
```

## Security choices

| Risk | Defence |
|---|---|
| Double booking | A unique index in the database, so simultaneous requests cannot both win |
| Guessed or leaked links | 256-bit random tokens, only their hash stored, expiring holds, `no-referrer` |
| Mail scanners confirming bookings | Opening the link does nothing until the button is pressed |
| Slot hoarding and email flooding | Rate limit per address, cap on unconfirmed holds per email |
| Using the form to send chosen text to strangers | The customer's name is never emailed |
| Someone taking over the owner account | Two-factor sign-in required, lockout, rate limit, no registration |
| Changing someone else's appointment | Found only through their secret link, never a posted id; owner pages need two-factor |
| Disputes over who changed what | Each change is recorded with customer or owner and the time |
| Forged requests and host names | Anti-forgery tokens, allowed host list, links built from configuration |
| Secrets in the repository | Supplied through the environment, scanned for on every change |

Each row about bookings, links and requests has an automated test in `tests/`.

Known limits, to fix before any real use:

- The rate limit is per server and needs the real client address if the app sits behind a proxy.
- Link tokens appear in URLs that a proxy may log.
- Anyone who knows the owner's email can lock the account for 15 minutes by guessing.
- The authenticator key is stored unencrypted in the database.
- Old customer records are not yet deleted, and there is no privacy notice.
