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
| `scripts/fly-setup.sh` | Creates and configures a Fly app and sets up GitHub Actions to deploy to it |
| `scripts/fly-owner.sh` | After you sign in, removes the owner password from Fly |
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
scripts/neon-setup.sh    # answer prod
scripts/fly-setup.sh     # answer prod
```

`fly-setup.sh` asks for the app's name, its region, and an owner email and password for the site. Use a
different password for each site, of 12 or more characters with upper case, lower case, a digit and a
symbol, and a different email for staging, such as `you+staging@example.com`, so you can tell the two
apart in your authenticator app. If it stops partway, run it again: it skips what is already there.

It deploys nothing. GitHub Actions does that, from `master` only: open **Actions**, **CI**,
**Run workflow**, or merge a change. Staging deploys first. For prod, choose **Review deployments**.

When a site is up, run these two for it:

```sh
scripts/fly-owner.sh     # sign in at /Owner, then it removes the owner password from Fly
scripts/fly-admin.sh     # makes the admin account, then removes its password the same way
```

### Remove

`scripts/fly-destroy.sh` asks which app, then for its full name, and switches off GitHub's deploys to
it. `scripts/neon-destroy.sh` deletes the database. Neon can bring a deleted project back for a while
with `neonctl projects recover`.

A new database is empty, so after replacing one, run `fly-destroy.sh` and then set the site up again.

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

The deploy tokens expire: to replace one, delete the `FLY_API_TOKEN` secret in that GitHub environment
and run `scripts/fly-setup.sh` again.

### Who can deploy

The code is public, but a copy of it reaches nothing of yours. It holds no passwords or tokens, and:

- A pull request, from a fork or not, only runs the checks. GitHub gives a fork's run no secrets.
- A fork's own Actions use the fork's secrets and variables, not yours.
- Deploy tokens are kept in the `staging` and `production` environments, which only `master` can use.
  Prod also waits for your approval.
- Only people with write access to this repository can merge or use **Run workflow**.
- The database password is on Fly only. GitHub never has it.

Check these yourself on GitHub, under **Settings**:

- **Collaborators:** only you. Anyone with write access can get code onto staging.
- **Actions, General:** require approval for all outside collaborators' pull request runs.
- **Rules:** `master` needs a pull request. Add `image` and `secrets` to the required checks.
- Turn on two-factor sign-in for your GitHub, Fly and Neon accounts.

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
