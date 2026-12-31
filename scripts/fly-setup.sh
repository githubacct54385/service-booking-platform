#!/usr/bin/env bash
# Creates, configures and first deploys the Fly app for one environment, then sets up deploys from
# GitHub: every merge for staging, after your approval for prod. Asks for everything it needs.
# Safe to run again: what exists is left alone.
#
#   scripts/fly-setup.sh
#
# Run scripts/neon-setup.sh for the same environment first.
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

need openssl git
fly_ready
neon_ready
ask_env
ask_app
label=
[ "$env" = prod ] || label=" (staging)"
[ -z "$(git status --porcelain)" ] || die "you have uncommitted changes. This deploys the folder as it is."

ask FLY_ORG "Fly organization" personal
ask alert "Email me when the Fly bill nears how many dollars?" 5
[[ $FLY_ORG =~ ^[a-z0-9-]+$ ]] || die "that is not a Fly organization name."
[[ $alert =~ ^[1-9][0-9]*$ ]] || die "give a whole number of dollars."
github_ready
github_names

step "Set up $app"
echo "If it is new, this deploys $(git rev-parse --abbrev-ref HEAD) at $(git rev-parse --short HEAD)."
if [ "$env" = prod ]; then
  echo "Releases from $repo will deploy here, after your approval."
else
  echo "Every merge in $repo will deploy here once its checks pass."
fi
confirm "Continue?" || exit 0

ask_password() {
  local first second
  while true; do
    read -rsp "  Owner password: " first; echo >&2
    if [[ ${#first} -lt 12 || ! $first =~ [A-Z] || ! $first =~ [a-z] || ! $first =~ [0-9] ||
          ! $first =~ [^A-Za-z0-9] || $first == *"'"* ]]; then
      echo "  Use 12 or more characters with upper case, lower case, a digit and a symbol (not ')." >&2
      continue
    fi
    read -rsp "  Again: " second; echo >&2
    [ "$first" = "$second" ] && break
    echo "  They differ. Try again." >&2
  done
  password=$first
}

# A new certificate, as one line of base64. It encrypts the sign-in keys kept in the database.
new_certificate() {
  (
    dir=$(mktemp -d)
    trap 'rm -rf "$dir"' EXIT
    MSYS_NO_PATHCONV=1 openssl req -x509 -newkey rsa:2048 -nodes -days 3650 -subj "/CN=booking-keys" \
      -keyout "$dir/key" -out "$dir/crt" 2>/dev/null
    openssl pkcs12 -export -inkey "$dir/key" -in "$dir/crt" -passout pass: \
      -certpbe AES-256-CBC -keypbe AES-256-CBC | base64 | tr -d '\n'
  )
}

secret_names() { fly secrets list -a "$app" --json | jq -r '.[] | .name // .Name'; }

if fly_app_exists "$app"; then
  echo "The Fly app exists."
else
  fly apps create "$app" --org "$FLY_ORG" --network "$base-$env"
fi

# Settings are written only once: a new certificate would make the stored keys unreadable.
secrets=$(secret_names)
if grep -qx DataProtection__Certificate <<<"$secrets"; then
  echo "The settings are already on Fly."
else
  ask_project "booking-$env"
  neon_require "$name"
  neon_connection
  [[ $db_password != *"'"* ]] || die "the database password has a ' in it. Run scripts/neon-reset-password.sh."
  ask email "Owner email${label:+ (not the one you use for prod)}"
  [[ $email == ?*@?* && $email != *[[:space:]\'\"#]* ]] || die "that is not an email address."
  ask_password
  ask shop "Shop name" "Your Shop$label"
  [[ $shop != *'"'* && $shop != *\\* ]] || die "the shop name can't contain a double quote or a backslash."
  ask timezone "Shop time zone" America/Los_Angeles
  [[ $timezone =~ ^[A-Za-z0-9_+/-]+$ ]] || die "that is not a time zone name, such as America/Chicago."
  sample=false
  ! confirm "Add sample services and open times, for a demo?" || sample=true
  certificate=$(new_certificate)

  # Piped straight to Fly, so none of it is written to a file, shown, or listed with running programs.
  printf '%s\n' \
    "DataProtection__Certificate=$certificate" \
    "ConnectionStrings__Booking=Host=$db_host;Database=$db_name;Username=$db_user;SSL Mode=VerifyFull;GSS Encryption Mode=Disable" \
    "PGPASSWORD='$db_password'" \
    "Booking__PublicUrl=https://$app.fly.dev/" \
    "AllowedHosts=$app.fly.dev" \
    "Booking__SeedSampleData=$sample" \
    "Booking__ShopName=\"$shop\"" \
    "Booking__TimeZone=$timezone" \
    "Owner__Email=$email" \
    "Owner__Password='$password'" |
    fly secrets import -a "$app" --stage
  unset password db_password certificate
fi

# Only the first time. Later releases go through GitHub or "fly deploy".
machines=$(fly machine list -a "$app" --quiet)
if [ -n "$machines" ]; then
  echo "Already deployed."
else
  fly deploy -a "$app" --ha=false
fi

fly billing alert set "$alert" -o "$FLY_ORG" --yes ||
  echo "Could not set the spending alert. Set it under Billing on Fly."

step "Deploys from GitHub"
api="repos/$repo/environments/$environment"
branch=$(gh api "repos/$repo" --jq .default_branch)
# The branch limit, and for prod the approval, have to be in place before the token is stored.
rules=$(gh api "$api" --jq '[.protection_rules[].type] | join(" ")' 2>/dev/null || true)
custom=$(gh api "$api" --jq '.deployment_branch_policy.custom_branch_policies // false' 2>/dev/null || true)
limit='"deployment_branch_policy":{"protected_branches":false,"custom_branch_policies":true}'
if [[ $env == prod && ( " $rules " != *" required_reviewers "* || $custom != true ) ]]; then
  me=$(gh api user --jq .id)
  printf '{"reviewers":[{"type":"User","id":%d}],%s}' "$me" "$limit" | gh api -X PUT "$api" --input - >/dev/null
  echo "Prod deploys now wait for your approval."
elif [[ $env == staging && $custom != true ]]; then
  printf '{%s}' "$limit" | gh api -X PUT "$api" --input - >/dev/null
fi
branches=$(gh api "$api/deployment-branch-policies" --jq '.branch_policies[].name')
grep -qx -- "$branch" <<<"$branches" ||
  gh api -X POST "$api/deployment-branch-policies" -f name="$branch" -f type=branch >/dev/null
others=$(grep -vx -- "$branch" <<<"$branches" || true)
[ -z "$others" ] || echo "Warning: these can also deploy. Remove them on GitHub if you don't mean that: $others"

existing=$(gh secret list --repo "$repo" --env "$environment" --json name --jq '.[].name')
if grep -qx FLY_API_TOKEN <<<"$existing"; then
  echo "The deploy token is already stored."
else
  # The token can deploy this app only.
  ask days "Days the deploy token should last" 365
  [[ $days =~ ^[1-9][0-9]*$ ]] || die "give a whole number of days."
  token=$(fly tokens create deploy -a "$app" -x "$((days * 24))h")
  [[ $token == FlyV1\ * ]] || die "Fly did not return a deploy token."
  printf '%s' "$token" | gh secret set FLY_API_TOKEN --repo "$repo" --env "$environment"
  unset token
fi
# Last, because this is what switches the deploy job on.
gh variable set "$variable" --repo "$repo" --body "$app"

secrets=$(secret_names)
if grep -qx Owner__Password <<<"$secrets"; then
  step "Owner account"
  echo "Open https://$app.fly.dev/Owner, sign in, add the key to your authenticator app"
  echo "and save the recovery codes."
  if confirm "Done? This removes the owner password from Fly."; then
    fly secrets unset Owner__Email Owner__Password -a "$app"
  else
    echo "Run this script again when you have."
  fi
fi

step "Done: https://$app.fly.dev"
