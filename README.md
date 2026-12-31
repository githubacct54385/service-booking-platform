# service-booking-platform

A small appointment booking site for one or more businesses, using a barber shop as the example.
ASP.NET Core Razor Pages on .NET 10, PostgreSQL, Docker.

## What it does

**Several businesses.** Each has its own address, `/b/shop-name`, with its own services, staff, times,
customers and Venmo name. The site's front page lists none of them.

**The admin** adds a business and sends its owner a one-time invite link, can look at (not change) a
business's setup, can pause it, and can remove its owner. The admin never sees appointments or customers.

**Customers** pick an open time, confirm through an emailed link, and can cancel or reschedule from a
second link until 24 hours before. No account or password is needed.

**The owner** of a business signs in with a password and an authenticator code, manages services and times, and can
move or cancel appointments. The customer is emailed, and every change is recorded with who made it.

**Booking for someone.** The owner can book a customer who calls or walks in: pick the service, person and
time, and give an email. It is confirmed at once and the customer gets the usual link to cancel or move it. A time
that isn't listed can be typed in; it replaces any open time it overlaps, after a warning, and never a booked one.

**Staff.** The owner adds the people who take appointments, each with their own times. With two or more,
customers pick who they want or choose Anyone. Staff don't sign in; only the owner does.

**Past appointments and no-shows.** The owner sees what has already happened and marks who came. Repeat
no-shows are pointed out to the owner. Nobody is blocked from booking.

**Installable.** It works on phones, tablets and computers, and can be added to a home screen as an app.
Offline it shows a notice. No page with anyone's details is stored on the device.

## Venmo payments

Optional. The owner saves a Venmo username at first sign-in or later under Payments, and gives services a price.
Booked customers then get a **Pay with Venmo** button. The app never handles money and cannot see Venmo, so the
owner checks there and taps **Mark paid**. A paid booking that is cancelled is listed as a refund due.

Use a Venmo business profile. The link fills in the amount and a payment note; Venmo does not document that
format, so try it on a phone with the real profile. The page also shows both, to type in by hand.

## Demo mode

With no `Smtp__Host` set, nothing is emailed. The booking page says an email would be sent and shows the
confirmation link on screen, so the whole flow can be tried without a domain or an email service.

Anyone can then confirm a booking under any address, so set up email before real customers use it.
The app logs a warning at startup while it is in demo mode. `compose.yaml` sets up a local test mailbox,
so to see demo mode locally, remove the `Smtp__` lines there.

## Going live

[Deploy to Fly.io with a Neon database](docs/deploy.md) walks through it.

Each of these is a setting on the host. Keep secrets there and out of the repository.

| Setting | What to put |
|---|---|
| `Booking__ShopName` | The first business's name, used once when the database is set up |
| `Booking__TimeZone` | The first business's time zone, for example `America/Los_Angeles` |
| `Booking__PublicUrl` | The site's `https://` address, used in emailed links |
| `AllowedHosts` | The same address without `https://` |
| `ConnectionStrings__Booking` and `PGPASSWORD` | Your PostgreSQL server, addressed directly (not through a pooler), with an account that owns the database and may create roles |
| `Smtp__Host`, `Smtp__From`, `Smtp__Username`, `Smtp__Password` | Your email service |

For email with [Resend](https://resend.com): verify your domain there (add the SPF and DKIM records it
gives you, plus a DMARC record), then use `smtp.resend.com`, port 587, username `resend`, and an API key
as the password. `Smtp__From` must be an address on that domain.

Also leave `Booking__SeedSampleData` unset, so no made-up times appear, and replace the placeholder
"YS" icons in `wwwroot/icons`.

## Accounts

There is no registration page and no password reset. Everyone signs in at `/Account/SignIn` with a
password and an authenticator code.

- **First business's owner:** set `Owner__Email` and `Owner__Password` in `.env` before the first start.
- **Admin:** set `Admin__Email` and `Admin__Password` (on Fly, run `scripts/fly-admin.sh`).
- **Other owners:** the admin opens `/Admin`, chooses **Add business** and sends the invite link shown.
  It works once, for 7 days. An owner who is locked out gets a new one the same way.

After signing in for the first time, save the recovery codes and remove the password from the settings.

## Run it

```sh
cp .env.example .env    # then fill it in
docker compose up --build
```

Open <http://localhost:8080/b/your-shop> (or <http://localhost:8080/Admin>). Emails appear at <http://localhost:8025>.

## Test it

Needs the .NET 10 SDK and Docker.

```sh
dotnet build
pwsh tests/Booking.Tests/bin/Debug/net10.0/playwright.ps1 install chromium   # once
dotnet test
```

To check that the built image starts with production settings in 256 MB, as CI does:

```sh
docker build -t booking:new . && scripts/smoke-test.sh booking:new
```

## Security choices

| Risk | Defence |
|---|---|
| Double booking | A unique index in the database, so simultaneous requests cannot both win |
| Guessed or leaked links | 256-bit random tokens, only their hash stored, expiring holds, `no-referrer` |
| Mail scanners confirming bookings | Opening the link does nothing until the button is pressed |
| Slot hoarding and email flooding | Rate limit per address, cap on unconfirmed holds per email |
| Using the form to send chosen text to strangers | The customer's name is never emailed |
| One business seeing another's data | PostgreSQL row-level security: requests use a restricted database role that sees only the business being served |
| The admin reading customers' details | The database gives an admin request no appointments at all, and no way to change a business's setup |
| Someone misusing the admin account | Two-factor required; removing, restoring or re-inviting an owner needs a fresh code and is recorded in a list the app can't rewrite |
| A removed owner still signed in | Every signed-in request checks the account, so it ends at once |
| Someone taking over an owner or admin account | Two-factor sign-in required, lockout, rate limit, no registration |
| Changing someone else's appointment | Found only through their secret link, never a posted id; owner pages need two-factor |
| Disputes over who changed what | Each change is recorded with customer or owner and the time |
| Forged requests and host names | Anti-forgery tokens, allowed host list, links built from configuration |
| Payments redirected by someone using the owner's session | Changing the Venmo username needs a fresh authenticator code, wrong codes lock the account, and the owner is emailed |
| Faked payment | Only a signed-in owner can mark a booking paid |
| Personal details in Venmo | The payment note holds only a random code |
| Secrets in the repository | Supplied through the environment, scanned for on every change |

Each row about bookings, links and requests has an automated test in `tests/`.

Known limits, to fix before any real use:

- Row-level security covers services, staff, times, appointments, their history and payment settings. The
  lists of businesses, accounts, invites and admin actions, and the sign-in keys, rely on the app's code.
- It protects against a query that forgets to filter. It would not stop someone who could run their own
  SQL through the app, because they could tell the database which business they are.
- An admin can re-invite an owner and open the link themselves, and so get in as that owner. The owner is
  emailed and it is recorded, but with no email service they would not see it.
- The rate limit is per server. Behind a proxy, set `Proxy__ClientIpHeader` so it counts real visitors.
- On Fly, other apps in the same organization can reach the app directly and could fake that header,
  unless it was created on its own private network, as the deploy guide does.
- Link tokens appear in URLs that a proxy may log.
- Anyone who knows an owner's or admin's email can lock the account for 15 minutes by guessing.
- The authenticator key is stored unencrypted in the database.
- Old customer records are not yet deleted, and there is no privacy notice.
