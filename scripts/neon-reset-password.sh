#!/usr/bin/env bash
# Gives one database a new password and passes it to the Fly app, which restarts.
#
#   scripts/neon-reset-password.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

fly_ready
neon_ready
ask_env
ask_app
fly_app_exists "$app" || die "there is no Fly app named $app."
ask_project "booking-$env"
neon_require "$name"
neon_connection

confirm "Reset the password of '$name' and restart $app?" || exit 0
"$neon" roles reset-password "$db_user" --project-id "$project_id" >/dev/null
neon_connection
printf '%s\n' "PGPASSWORD='$db_password'" | fly secrets import -a "$app" ||
  die "the password changed but Fly did not take it, so the site can't reach its database. Run this again."
echo "Done."
