#!/usr/bin/env bash
# Deletes one Neon project that you name. A database with data is backed up first.
# No other project is touched.
#
#   scripts/neon-destroy.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

need psql pg_dump
neon_ready
ask_env
# No suggestion here: what gets deleted is always named by you.
ask_project
neon_require "$name"
neon_connection
database_contents
[ "$tables" != other ] ||
  die "'$name' holds tables that are not this app's, so it was not deleted. If you mean to, delete it on neon.com."

step "Delete the $env Neon project '$name' ($project_id)"
if [ "$tables" = empty ]; then
  echo "Its database is empty, so there is nothing to back up."
else
  echo "Its database holds the booking app's data. It is backed up first, then deleted."
fi
confirm_name "$name"

# A failed backup stops the script here.
[ "$tables" = empty ] || backup_database "$name"

"$neon" projects delete "$project_id" >/dev/null
echo "Deleted. Neon can bring it back for a while: neonctl projects recover $project_id"
echo "A Fly app that used it has to be rebuilt: scripts/fly-destroy.sh, then scripts/fly-setup.sh."
