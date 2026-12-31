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
github_ready
github_names
fly_app_exists "$app" || die "there is no Fly app named $app."

step "Delete the Fly app $app"
echo "The site, its settings and its certificate go. The Neon database stays."
echo "Deploys from GitHub to it are switched off."
confirm_name "$app"

# First, so a merge can't try to deploy to an app that is going away.
variables=$(gh variable list --repo "$repo" --json name,value --jq '.[] | "\(.name)=\(.value)"')
if grep -qx "$variable=$app" <<<"$variables"; then
  gh variable delete "$variable" --repo "$repo"
  if grep -q "^$region_variable=" <<<"$variables"; then
    gh variable delete "$region_variable" --repo "$repo"
  fi
  existing=$(gh secret list --repo "$repo" --env "$environment" --json name --jq '.[].name')
  if grep -qx FLY_API_TOKEN <<<"$existing"; then
    gh secret delete FLY_API_TOKEN --repo "$repo" --env "$environment"
  fi
fi

fly apps destroy "$app" --yes
echo "Deleted."
