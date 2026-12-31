#!/usr/bin/env bash
# Removes the Fly app for one environment. The database is left alone. Asks which app.
#
#   scripts/fly-destroy.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

fly_ready
ask_env
ask_app
[ "$env" != prod ] || github_ready
fly_app_exists "$app" || die "there is no Fly app named $app."

step "Delete the Fly app $app"
echo "The site, its settings and its certificate go. The Neon database stays."
[ "$env" != prod ] || echo "Releases from GitHub are switched off."
confirm_name "$app"

if [ "$env" = prod ]; then
  # First, so a merge can't try to deploy to an app that is going away.
  variables=$(gh variable list --repo "$repo" --json name,value --jq '.[] | "\(.name)=\(.value)"')
  if grep -qx "FLY_APP=$app" <<<"$variables"; then
    gh variable delete FLY_APP --repo "$repo"
    existing=$(gh secret list --repo "$repo" --env production --json name --jq '.[].name')
    if grep -qx FLY_API_TOKEN <<<"$existing"; then
      gh secret delete FLY_API_TOKEN --repo "$repo" --env production
    fi
  fi
fi

fly apps destroy "$app" --yes
echo "Deleted."
