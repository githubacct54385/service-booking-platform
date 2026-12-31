#!/usr/bin/env bash
# Makes the admin account for one environment's site: the person who adds businesses. Asks for
# everything it needs.
#
#   scripts/fly-admin.sh
#
# Run scripts/fly-setup.sh for the same environment first, and deploy it from GitHub Actions.
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

fly_ready
ask_env
ask_app
fly_app_exists "$app" || die "there is no Fly app named $app. Run scripts/fly-setup.sh first."
machines=$(fly machine list -a "$app" --quiet)
[ -n "$machines" ] || die "$app isn't deployed yet. Deploy it from GitHub Actions first."

secret_names() { fly secrets list -a "$app" --json | jq -r '.[] | .name // .Name'; }

secrets=$(secret_names)
if ! grep -qx Admin__Password <<<"$secrets"; then
  ask email "Admin email (not the owner's: it has to be an account of its own)"
  [[ $email == ?*@?* && $email != *[[:space:]\'\"#]* ]] || die "that is not an email address."
  ask_password "Admin password"
  # Piped straight to Fly, so it isn't written to a file, shown, or listed with running programs.
  printf '%s\n' "Admin__Email=$email" "Admin__Password='$password'" |
    fly secrets import -a "$app"
  unset password
fi

step "Admin account"
echo "Open https://$app.fly.dev/Admin, sign in, add the key to your authenticator app"
echo "and save the recovery codes. If sign-in fails, that email may already belong to an owner:"
echo "see fly logs -a $app."
if confirm "Done? This removes the admin password from Fly."; then
  fly secrets unset Admin__Email Admin__Password -a "$app"
else
  echo "Run this script again when you have."
fi
