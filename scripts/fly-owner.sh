#!/usr/bin/env bash
# After the first deploy: once you have signed in as the owner, removes the owner password from Fly.
#
#   scripts/fly-owner.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

fly_ready
ask_env
ask_app
fly_app_exists "$app" || die "there is no Fly app named $app. Run scripts/fly-setup.sh first."
machines=$(fly machine list -a "$app" --quiet)
[ -n "$machines" ] || die "$app isn't deployed yet. Deploy it from GitHub Actions first."

secrets=$(fly secrets list -a "$app" --json | jq -r '.[] | .name // .Name')
if ! grep -qx Owner__Password <<<"$secrets"; then
  echo "The owner password is already gone from Fly."
  exit 0
fi

step "Owner account"
echo "Open https://$app.fly.dev/Owner, sign in, add the key to your authenticator app"
echo "and save the recovery codes."
if confirm "Done? This removes the owner password from Fly."; then
  fly secrets unset Owner__Email Owner__Password -a "$app"
else
  echo "Run this script again when you have."
fi
