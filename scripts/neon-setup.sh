#!/usr/bin/env bash
# Creates the Neon project for one environment. Asks for what it needs. Safe to run again.
#
#   scripts/neon-setup.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

neon_ready
ask_env
ask_project "booking-$env"
neon_find "$name"
if [ -n "$project_id" ]; then
  echo "The Neon project '$name' already exists. Left as it is."
else
  ask region "Neon region (near your Fly app)" aws-us-east-1
  ask version "PostgreSQL version (the app is tested with 17)" 17
  [[ $region =~ ^[a-z0-9-]+$ && $version =~ ^[0-9]+$ ]] || die "that is not a region and a version."
  confirm "Create the Neon project '$name' in $region?" || exit 0
  "$neon" projects create --name "$name" --region-id "$region" --pg-version "$version" --no-secrets \
    ${org_args[@]+"${org_args[@]}"} >/dev/null
  echo "Created '$name'."
fi
echo "Next: scripts/fly-setup.sh"
