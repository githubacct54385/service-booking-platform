# Host on Fly.io with a Neon database

You get two demo sites with sample times and no email service (see Demo mode in the README):
**staging**, to try changes, and **prod**, the one you show people. Fly.io runs the app and Neon holds
the PostgreSQL databases. You don't need a domain.

The two share nothing but the code:

| | Staging | Prod |
|---|---|---|
| Fly app | `YOUR-APP-staging` | `YOUR-APP` |
| Address | `https://YOUR-APP-staging.fly.dev` | `https://YOUR-APP.fly.dev` |
| Fly private network | `booking-staging` | `booking-prod` |
| Neon project | `booking-staging` | `booking-prod` |
| Settings file | `staging.secrets` | `prod.secrets` |

Wherever you see `YOUR-APP`, use a name of your choice. It must not be taken by anyone else on Fly.
Set up staging all the way through first, then repeat for prod.

## Cost

- **Neon:** the [free plan](https://neon.com/pricing) needs no card.
- **Fly.io:** this guide uses two machines. The [free plan](https://fly.io/pricing) includes $5 of usage
  a month but allows only three machines in your personal organization, counting your other apps. If
  that isn't enough, the **Developer** plan has no monthly fee or minimum: you pay for what you use,
  with nothing included, so your other apps are billed too. A 256 MB machine that never stops is about
  $2.19 a month, plus small disk and traffic charges, and these stop when idle.
- **Spending:** Developer has no cap. `fly billing alert set 5` emails you as the bill nears $5
  ([about alerts](https://fly.io/changelog/check-credit-usage-and-spend-alerts-from-the-terminal/)).
  A personal organization can [switch back to Free](https://docs.fly.io/about/free-plan) on its
  **Billing** page once it fits the free limits.

Prices and limits change, so check both pages.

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

**If you already have one:** run `fly auth login`, then count the machines you run
(`fly machine list -a OTHER-APP` for each app). This app adds two. If that makes more than three,
upgrade to the Developer plan under **Billing** and set the spending alert above. An account on an
older plan can't go back to it after changing.

## 3. Neon databases

**If you don't have an account:** sign up at [neon.com](https://neon.com).

Create **two new projects**, `booking-staging` and `booking-prod`, apart from any you already have.
Use projects, not two branches of one: a new branch starts as a copy of its parent's data.

For each project:

1. Pick PostgreSQL 17, the version the app is tested with, and a US East region, close to where
   the app runs.
2. Open **Connect** and turn connection pooling **off**.
3. Note the host, database, user and password.

## 4. Settings

In the repository folder, make a certificate for each site. It encrypts the sign-in keys kept in that
site's database.

```sh
for env in staging prod; do
  MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj "/CN=booking-keys-$env" -keyout dp.key -out dp.crt
  openssl pkcs12 -export -inkey dp.key -in dp.crt -passout pass: -certpbe AES-256-CBC -keypbe AES-256-CBC -out dp.pfx
  echo "DataProtection__Certificate=$(base64 < dp.pfx | tr -d '\n')" > $env.secrets
  rm dp.key dp.crt dp.pfx
done
```

Open `staging.secrets` in an editor and add these lines, with your own values:

```
ConnectionStrings__Booking=Host=STAGING-NEON-HOST;Database=STAGING-DATABASE;Username=STAGING-USER;SSL Mode=VerifyFull;GSS Encryption Mode=Disable
PGPASSWORD=STAGING-NEON-PASSWORD
Booking__PublicUrl=https://YOUR-APP-staging.fly.dev/
AllowedHosts=YOUR-APP-staging.fly.dev
Booking__SeedSampleData=true
Booking__ShopName=Your Shop (staging)
Booking__TimeZone=America/Los_Angeles
Owner__Email=YOUR-EMAIL-FOR-STAGING
Owner__Password=A-LONG-PASSWORD
```

Then do the same in `prod.secrets`, with the prod project's database values, `YOUR-APP.fly.dev` in both
addresses, and no "(staging)" in the shop name.

- Use a different owner password for each, of 12 or more characters with upper case, lower case, a
  digit and a symbol.
- Use a different owner email too, such as `you+staging@example.com`, so you can tell the two apart in
  your authenticator app.

Git ignores both files. Never commit them or paste them anywhere.

## 5. Deploy

Staging:

```sh
fly apps create YOUR-APP-staging --network booking-staging
fly secrets import -a YOUR-APP-staging < staging.secrets
fly deploy -a YOUR-APP-staging --ha=false
rm staging.secrets
```

Sign in as the owner (step 6) and try a booking. Then prod:

```sh
fly apps create YOUR-APP --network booking-prod
fly secrets import -a YOUR-APP < prod.secrets
fly deploy -a YOUR-APP --ha=false
rm prod.secrets
```

`--network` keeps each app on its own private network, so staging and your other apps can't reach prod
directly. `--ha=false` creates one machine instead of two. The app sets up its database tables when it
starts.

## 6. Owner accounts

On each site, open `/Owner`, sign in, add the key to an authenticator app on your phone, and save the
recovery codes. Then remove the password from Fly, naming that site's app:

```sh
fly secrets unset Owner__Email Owner__Password -a YOUR-APP-staging
fly secrets unset Owner__Email Owner__Password -a YOUR-APP
```

## 7. Releasing a change

After a change is merged and its checks pass, put it on staging:

```sh
git switch master
git pull
fly deploy -a YOUR-APP-staging
```

Try it there. A change to the database is applied when the new version starts, and deploying an older
version again doesn't undo it.

CI also starts the built image with production settings in 256 MB, upgrades a database with data when
the database changes, and checks the live site after a deploy. Installing the app on a phone, opening
Venmo and judging the looks are yours to check.

### Prod from GitHub

CI can deploy prod for you: once a change is merged and its checks pass, it waits for your
approval. In the repository on GitHub, under **Settings**:

1. **Environments → New environment**, named `production`. Turn on **Required reviewers** and add
   yourself. Under **Deployment branches and tags**, allow only `master`.
2. In that environment, add the secret `FLY_API_TOKEN`. Make it with
   `fly tokens create deploy -a YOUR-APP -x 8760h` and copy the whole line, starting with `FlyV1`. It
   can deploy only this app and lasts a year.
3. **Secrets and variables → Actions → Variables**, add the repository variable `FLY_APP` with your
   prod app's name. Until it exists, CI skips the deploy.

To release to prod, open the run under **Actions** and choose **Review deployments**, after trying the
change on staging. CI deploys and then loads the live site. Without this setup, run
`fly deploy -a YOUR-APP` yourself, without pulling in between.

## Backups

Neon's free plan can only rewind a database a few hours. Before releasing a database change, and
regularly once real people book, save a copy of prod (needs the PostgreSQL 17 client tools, and asks
for the password):

```sh
pg_dump -h PROD-NEON-HOST -U PROD-USER -d PROD-DATABASE -W -Fc -f ~/booking-prod.dump
```

The file holds customers' details. Keep it somewhere private, outside the repository.

## Later

- **Slow first visit:** each app and database stops when idle. `min_machines_running = 1` in
  `fly.toml` keeps the app running, which costs more, and applies to whichever site you deploy.
- **Problems:** `fly logs -a YOUR-APP`.
- **Remove a site:** `fly apps destroy` with its name, then delete its Neon project.
- **Email:** add the `Smtp__` settings from "Going live" in the README with `fly secrets set`, on each
  site that should send mail. Staging can stay a demo.
- **Real customers:** remove `Booking__SeedSampleData` from prod
  (`fly secrets unset Booking__SeedSampleData -a YOUR-APP`), and read "Known limits" in the README
  first. Sample times already added stay until you delete them.
