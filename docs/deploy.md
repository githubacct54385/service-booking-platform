# Host on Fly.io with a Neon database

You get a demo at `https://YOUR-APP.fly.dev` (**prod**) with sample times and no email service (see
Demo mode in the README). Fly.io runs the app and Neon holds the PostgreSQL database. You don't need a
domain. **Staging** runs on your own machine, so it takes none of Fly's machines.

Wherever you see `YOUR-APP`, use a name of your choice. It must not be taken by anyone else on Fly.

## Staging on your machine

With Docker installed, in the repository folder, copy `.env.example` to `.env`, fill it in and run:

```sh
docker compose up --build
```

Open <http://localhost:8080>. Emails appear at <http://localhost:8025>.

This tries the app's flows. It can't show how Fly's proxy, your Fly secrets, the Neon connection or a
real phone behave. CI covers part of that: it starts the built image with production settings in
256 MB, upgrades a database with data when the database changes, and checks the live site after a
deploy. Installing the app on a phone, opening Venmo and judging the looks are still yours to check.

## Cost

- **Neon:** the [free plan](https://neon.com/pricing) needs no card.
- **Fly.io:** the [free plan](https://fly.io/pricing) includes $5 of usage a month and up to three
  machines, in your personal organization, once a card is on file. This guide uses one machine. A
  256 MB machine that never stops is about $2.19 a month, and this one stops when idle. Going over $5 is
  billed to the card and moves the organization to a paid plan.
  Prices and limits change, so check both pages.

## 1. Tools

You need Git, OpenSSL, Docker (for staging) and the Fly command line tool. On Windows, run the commands in Git Bash.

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
- How many machines you run (`fly machine list -a OTHER-APP` for each app). This app adds one, so your
  other apps can use two of the three.

Don't change plans to do this. Older plans can't be returned to once left.

## 3. Neon database

**If you don't have an account:** sign up at [neon.com](https://neon.com).

Create a **new project** for this app, apart from any you already have.

1. Pick PostgreSQL 17, the version the app is tested with, and a US East region, close to where the
   app runs.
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

## 5. First deploy

```sh
fly apps create YOUR-APP --network booking-prod
fly secrets import -a YOUR-APP < fly.secrets
fly deploy -a YOUR-APP --ha=false
rm fly.secrets
```

`--network` keeps the app on its own private network, so your other apps can't reach it directly.
`--ha=false` creates one machine instead of two. The app sets up its database tables when it starts.

## 6. Owner account

Open `https://YOUR-APP.fly.dev/Owner`, sign in, add the key to an authenticator app on your phone, and
save the recovery codes. Then remove the password from Fly:

```sh
fly secrets unset Owner__Email Owner__Password -a YOUR-APP
```

## 7. Releases from GitHub

After this, CI can deploy for you: once a change is merged and its checks pass, it waits for your
approval. In the repository on GitHub, under **Settings**:

1. **Environments → New environment**, named `production`. Turn on **Required reviewers** and add
   yourself. Under **Deployment branches and tags**, allow only `master`.
2. In that environment, add the secret `FLY_API_TOKEN`. Make it with
   `fly tokens create deploy -a YOUR-APP -x 8760h` and copy the whole line, starting with `FlyV1`. It
   can deploy only this app and lasts a year.
3. **Secrets and variables → Actions → Variables**, add the repository variable `FLY_APP` with your
   app's name. Until it exists, CI skips the deploy.

To release, open the run under **Actions** and choose **Review deployments**. CI deploys and then
loads the live site. Without this setup, run `git pull` and `fly deploy -a YOUR-APP` yourself.

A change to the database is applied when the new version starts. Deploying an older version again
doesn't undo it.

## Backups

Neon's free plan can only rewind a database a few hours. Before releasing a database change, and
regularly once real people book, save a copy of prod (needs the PostgreSQL 17 client tools, and asks
for the password):

```sh
pg_dump -h PROD-NEON-HOST -U PROD-USER -d PROD-DATABASE -W -Fc -f ~/booking-prod.dump
```

The file holds customers' details. Keep it somewhere private, outside the repository.

## Later

- **Slow first visit:** the app and database stop when idle. `min_machines_running = 1` in
  `fly.toml` keeps the app running, which costs more.
- **Problems:** `fly logs -a YOUR-APP`.
- **Remove it:** `fly apps destroy YOUR-APP`, then delete the Neon project.
- **Email:** add the `Smtp__` settings from "Going live" in the README with `fly secrets set`.
- **Real customers:** remove `Booking__SeedSampleData`
  (`fly secrets unset Booking__SeedSampleData -a YOUR-APP`), and read "Known limits" in the README
  first. Sample times already added stay until you delete them.
