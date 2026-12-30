# Host on Fly.io with a Neon database

You get a demo at `https://YOUR-APP.fly.dev` with sample times and no email service (see Demo mode in
the README). Fly.io runs the app and Neon holds the PostgreSQL database. You don't need a domain.

Wherever you see `YOUR-APP`, use a name of your choice. It must not be taken by anyone else on Fly.

## Cost

- **Neon:** the [free plan](https://neon.com/pricing) needs no card.
- **Fly.io:** the [free plan](https://fly.io/pricing) includes $5 of usage a month once a card is on file.
  Without a card you only get $1. Usage above $5 is billed to the card.
  Prices change, so check both pages.

## 1. Tools

You need Git, OpenSSL and the Fly command line tool. On Windows, run the commands in Git Bash.

```sh
# macOS
brew install flyctl

# Linux
curl -L https://fly.io/install.sh | sh
```

```powershell
# Windows, in PowerShell
powershell -Command "iwr https://fly.io/install.ps1 -useb | iex"
```

If the `fly` command isn't found afterwards, follow the note the installer prints and open a new terminal.

Then get the code:

```sh
git clone https://github.com/githubacct54385/service-booking-platform.git
cd service-booking-platform
```

## 2. Fly.io account

**If you don't have one:** run `fly auth signup`, then add a card under **Billing** in the dashboard.

**If you already have one:** run `fly auth login`, then check two things, because your apps share them:

- Under **Billing**, how much of the monthly allowance is already used.
- How many machines you run (`fly machine list -a OTHER-APP` for each app). This app adds one.
  The current free plan allows three in total.

Don't change plans to do this. Older plans can't be returned to once left.

## 3. Neon database

**If you don't have an account:** sign up at [neon.com](https://neon.com). Then create a project.

**If you already have one:** create a **new project** for this app, so it stays apart from your other data.

Either way:

1. Name the project and pick a US East region, close to where the app runs.
2. Open **Connect** and turn connection pooling **off**.
3. Note the host, database, user and password.

## 4. Settings

In the repository folder, make a certificate. It encrypts the sign-in keys kept in the database.

```sh
MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj "/CN=booking-keys" -keyout dp.key -out dp.crt
openssl pkcs12 -export -inkey dp.key -in dp.crt -passout pass: -certpbe AES-256-CBC -keypbe AES-256-CBC -out dp.pfx
echo "DataProtection__Certificate=$(base64 < dp.pfx | tr -d '\n')" > fly.secrets
rm dp.key dp.crt dp.pfx
```

Open `fly.secrets` in an editor and add these lines, with your own values:

```
ConnectionStrings__Booking=Host=YOUR-NEON-HOST;Database=YOUR-DATABASE;Username=YOUR-USER;SSL Mode=VerifyFull;GSS Encryption Mode=Disable
PGPASSWORD=YOUR-NEON-PASSWORD
Booking__PublicUrl=https://YOUR-APP.fly.dev/
AllowedHosts=YOUR-APP.fly.dev
Booking__SeedSampleData=true
Booking__ShopName=Your Shop
Booking__TimeZone=America/Los_Angeles
Owner__Email=YOUR-EMAIL
Owner__Password=A-LONG-PASSWORD
```

The password needs 12 or more characters with upper case, lower case, a digit and a symbol.
Git ignores `fly.secrets`. Never commit it or paste it anywhere.

## 5. Deploy

```sh
fly apps create YOUR-APP
fly secrets import -a YOUR-APP < fly.secrets
fly deploy -a YOUR-APP --ha=false
rm fly.secrets
```

`--ha=false` creates one machine instead of two. The app sets up its database tables when it starts.

## 6. Owner account

Open `https://YOUR-APP.fly.dev/Owner`, sign in, add the key to an authenticator app on your phone, and
save the recovery codes. Then remove the password from Fly:

```sh
fly secrets unset Owner__Email Owner__Password -a YOUR-APP
```

## Later

- **Updates:** `git pull`, then `fly deploy -a YOUR-APP`.
- **Slow first visit:** the app and database stop when idle. `min_machines_running = 1` in `fly.toml`
  keeps the app running, which costs more.
- **Problems:** `fly logs -a YOUR-APP`.
- **Remove it:** `fly apps destroy YOUR-APP`, then delete the Neon project.
- **Email:** add the `Smtp__` settings from "Going live" in the README with `fly secrets set`.
- **Real customers:** remove `Booking__SeedSampleData`, and read "Known limits" in the README first.
