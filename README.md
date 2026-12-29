# service-booking-platform

A small appointment booking site for a single business, using a barber shop as the example.
ASP.NET Core Razor Pages on .NET 10, PostgreSQL, Docker.

## What works so far

A customer picks an open time, enters a name and email, and confirms through an emailed link.
No account or password is needed. Services and times are sample data for now.

Still to come: cancel and reschedule, owner sign-in, and owner management of services, times and appointments.

## Run it

```sh
cp .env.example .env    # then set POSTGRES_PASSWORD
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
| Forged requests and host names | Anti-forgery tokens, allowed host list, links built from configuration |
| Secrets in the repository | Supplied through the environment, scanned for on every change |

Each row about bookings, links and requests has an automated test in `tests/`.

Known limits, to fix before any real use: the rate limit is per server and needs the real client address
if the app sits behind a proxy, confirmation tokens appear in URLs that a proxy may log, old customer
records are not yet deleted, and there is no privacy notice.
