# Host on Fly.io with a Neon database

You get two demo sites with sample times and no email service (see Demo mode in the README):
**staging**, to try changes, and **prod**, the one you show people. Fly.io runs the app and Neon holds
the PostgreSQL databases. You don't need a domain.

The two share nothing but the code:

| | Staging | Prod |
|---|---|---|
| Fly app | `YOUR-APP-staging` | `YOUR-APP` |
| Address | `https://YOUR-APP-staging.fly.dev` | `https://YOUR-APP.fly.dev` |
| Fly private network | `YOUR-APP-staging` | `YOUR-APP-prod` |
| Neon project | `booking-staging` | `booking-prod` |

Wherever you see `YOUR-APP`, use a name of your choice. It must not be taken by anyone else on Fly.
Scripts in `scripts/` do the setup. Set up staging all the way through first, then prod.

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

You need Git, OpenSSL, `jq`, the Fly, Neon and GitHub command line tools, and the PostgreSQL client
tools (`psql` and `pg_dump`, version 17 or newer). On a Mac:

```sh
brew install flyctl neonctl gh jq postgresql@17
export PATH="$(brew --prefix postgresql@17)/bin:$PATH"
```

Add the `export` line to `~/.zshrc` to keep it. On Linux, install the same tools with your package
manager (`neonctl` also installs with `npm i -g neonctl`, and `flyctl` with
`curl -L https://fly.io/install.sh | sh`). On Windows, use WSL.

Then get the code:

```sh
git clone https://github.com/githubacct54385/service-booking-platform.git
cd service-booking-platform
```

## 2. Accounts and sign-in

These are done by you, once:

- Sign up at [fly.io](https://fly.io) and add a card under **Billing**. This app adds two machines. If
  that makes more than three with your other apps, upgrade to the Developer plan there. An account on
  an older plan can't go back to it after changing.
- Sign up at [neon.com](https://neon.com).
- Sign in to the three tools:

```sh
fly auth login
neonctl auth
gh auth login
```

## 3. The scripts

Run them from the repository folder. None takes arguments: each asks for what it needs, and shows a
suggested answer in `[brackets]` that Enter accepts.

| Script | What it does |
|---|---|
| `scripts/neon-setup.sh` | Creates a Neon project, unless one with that name exists |
| `scripts/fly-setup.sh` | Creates, configures and first deploys a Fly app, and sets up deploys to it from GitHub |
| `scripts/fly-admin.sh` | Makes the admin account, which adds businesses |
| `scripts/fly-destroy.sh` | Removes a Fly app. The database stays |
| `scripts/neon-destroy.sh` | Deletes a Neon project you name, backing up its data first |
| `scripts/neon-backup.sh` | Saves a copy of a database |
| `scripts/neon-reset-password.sh` | Changes a database password and gives it to the Fly app |

Each asks whether you mean `staging` or `prod`.

### Starting over with Neon projects you already made

Run this once for each project you want gone:

```sh
scripts/neon-destroy.sh
```

It lists your projects and asks which one to delete. There is no suggested answer: type the name, then
type it again to confirm. It refuses a database that holds tables other than this app's, so a project
belonging to another site is safe. An empty database needs no backup.

### Set up

```sh
scripts/neon-setup.sh    # answer staging
scripts/fly-setup.sh     # answer staging
scripts/fly-admin.sh     # answer staging
scripts/neon-setup.sh    # answer prod
scripts/fly-setup.sh     # answer prod
scripts/fly-admin.sh     # answer prod
```

`fly-setup.sh` asks for an owner email and password for the site. Use a different password for each,
of 12 or more characters with upper case, lower case, a digit and a symbol, and a different email for
staging, such as `you+staging@example.com`, so you can tell the two apart in your authenticator app.
Near the end it asks you to open `/Owner`, sign in, add the key to the authenticator app on your phone
and save the recovery codes. Once you say you have, it removes the password from Fly.

It deploys the folder as it is, so run it from an up-to-date `master` with nothing uncommitted. If
it stops partway, run it again: it skips what is already there.

### Remove

`scripts/fly-destroy.sh` asks which app, then for its full name. Removing prod also switches off
`scripts/fly-destroy.sh` asks which app, then for its full name, and switches off GitHub's deploys to
it. deletes the database. Neon can bring a deleted project
back for a while with `neonctl projects recover`.

A new database is empty, so after replacing one, run `fly-destroy.sh` and then `fly-setup.sh` for that
site too.

### What the scripts do with secrets

- Nothing secret is in the scripts or written to the repository.
- Settings are piped straight to Fly, so they aren't in a file, on screen or in your shell history.
- The certificate that protects sign-in keys is made in a temporary folder that is removed at once.
- Each GitHub deploy token can deploy only its own app, expires, and is usable only from `master`.
  The prod one also needs your approval.
- Backups can hold customers' details. They are readable only by you and can't be saved inside the
  repository.

## 4. Businesses

Open `/Admin` and sign in. **Add business** takes a name, the end of its address, its time zone and the
owner's email, then shows a one-time link to send to the owner. The first business, made when the site was
set up, is already listed. Its page is `/b/` followed by the shop name in lower case with dashes.

The app serves requests as a second database role, `booking_app`, which it creates itself. There is no
password to keep for it: it follows the database owner's, so `neon-reset-password.sh` covers both. Always
connect to Neon's direct address, which the scripts do; the app refuses a `-pooler` one. A restored backup
needs `pg_restore --no-owner --no-privileges`; the app sets the role's permissions again when it starts.

## 5. Releasing a change

When a change is merged into `master` and its checks pass, CI deploys it to staging and loads the
live site. Try it there. To release it to prod, open the run under **Actions** on GitHub and choose
**Review deployments**.

Database changes (migrations) are applied to that site's Neon database when the new version starts. If
one fails, the app doesn't answer and the run fails: see `fly logs`. Deploying an older version again
doesn't undo a database change, so before approving one for prod, run `scripts/neon-backup.sh`.

Run `scripts/fly-setup.sh` once for each site to switch this on, again if you set a site up before
staging deployed automatically. The deploy tokens expire: to replace one, delete the `FLY_API_TOKEN`
secret in that GitHub environment and run the script again.

CI also starts the built image with production settings in 256 MB and upgrades a database with data
when the database changes. Installing the app on a phone, opening Venmo and judging the looks are yours to
check.

## Later

- **Slow first visit:** each app and database stops when idle. `min_machines_running = 1` in
  `fly.toml` keeps the app running, which costs more, and applies to whichever site you deploy.
- **Problems:** `fly logs -a YOUR-APP`.
- **Email:** add the `Smtp__` settings from "Going live" in the README with `fly secrets set`, on each
  site that should send mail. Staging can stay a demo.
- **Real customers:** remove `Booking__SeedSampleData` from prod
  (`fly secrets unset Booking__SeedSampleData -a YOUR-APP`), and read "Known limits" in the README
  first. Sample times already added stay until you delete them.
