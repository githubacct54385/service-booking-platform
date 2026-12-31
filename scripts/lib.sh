# Shared by the neon-*.sh and fly-*.sh scripts. Not run on its own.
# shellcheck shell=bash
# Written for bash 3.2 and later, which is what macOS has.

die() { echo "error: $*" >&2; exit 1; }
step() { printf '\n== %s\n' "$*"; }
confirm() { local answer; read -rp "$1 [y/N] " answer || return 1; [[ $answer == [yY]* ]]; }

# Sets $password, typed twice and not shown. It has to meet the app's rules.
ask_password() {
  local first second
  while true; do
    read -rsp "  $1: " first; echo >&2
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

# For things that can't be undone: the name has to be typed out.
confirm_name() {
  local answer
  read -rp "Type $1 to delete it: " answer || answer=
  [ "$answer" = "$1" ] || die "that does not match. Nothing was deleted."
}

# ask VARIABLE "Question" [suggestion]: Enter takes the suggestion. Without one, an answer is needed.
ask() {
  local reply
  read -rp "$2${3:+ [$3]}: " reply || die "no answer."
  reply=${reply:-${3:-}}
  [ -n "$reply" ] || die "an answer is needed."
  printf -v "$1" '%s' "$reply"
}

need() {
  local tool
  for tool in "$@"; do
    command -v "$tool" >/dev/null || die "$tool is not installed. See docs/deploy.md."
  done
}

ask_env() {
  ask env "Which one, staging or prod?"
  [[ $env == staging || $env == prod ]] || die "answer staging or prod."
}

# Sets $app, the Fly app for $env, from the name of the prod app.
ask_app() {
  ask base "Name of your prod Fly app (staging gets -staging added)"
  [[ $base =~ ^[a-z0-9][a-z0-9-]*$ ]] || die "use lower case letters, digits and dashes."
  [[ $base != *-staging ]] || die "give the name without -staging."
  app=$base
  [ "$env" = prod ] || app=$base-staging
}

# --- Neon ---------------------------------------------------------------------------------------

# Checks the sign-in and picks the organization. Sets $neon and $org_args.
neon_ready() {
  need jq
  neon=$(command -v neonctl || command -v neon || true)
  [ -n "$neon" ] || die "the Neon command line tool is not installed. See docs/deploy.md."
  "$neon" me >/dev/null 2>&1 || die "not signed in to Neon. Run: neonctl auth"
  local org orgs
  orgs=$("$neon" orgs list -o json | jq -r 'if type == "array" then . else .organizations end | .[] | "\(.id) \(.name)"')
  org=${orgs%% *}
  if [ "$(grep -c . <<<"$orgs")" -gt 1 ]; then
    echo "Your Neon organizations:"
    sed 's/^/  /' <<<"$orgs"
    ask org "Organization id"
  fi
  org_args=()
  [ -z "$org" ] || org_args=(--org-id "$org")
}

# One "id name" line per project.
neon_projects() {
  "$neon" projects list ${org_args[@]+"${org_args[@]}"} -o json |
    jq -r 'if type == "array" then . else .projects end | .[] | "\(.id) \(.name)"'
}

# Sets $project_id to the project with exactly this name, or to nothing if there is none.
neon_find() {
  local list
  list=$(neon_projects)
  project_id=$(awk -v n="$1" '{ i = $1; sub(/^[^ ]+ /, ""); if ($0 == n) print i }' <<<"$list")
  [[ $project_id != *$'\n'* ]] || die "more than one Neon project is named '$1'. Rename one first."
}

neon_names() { neon_projects | sed 's/^[^ ]* /  /'; }

# Like neon_find, but stops if there is no such project.
neon_require() {
  neon_find "$1"
  [ -n "$project_id" ] || die "no Neon project is named '$1'. You have:"$'\n'"$(neon_names)"
}

# Shows the projects and asks which one. Sets $name. Pass a suggestion, or nothing to make them choose.
ask_project() {
  echo "Your Neon projects:"
  neon_names
  ask name "Neon project name" "${1:-}"
}

# Sets $db_user, $db_password, $db_host and $db_name for $project_id, connecting without pooling.
neon_connection() {
  local url pattern='^postgres(ql)?://([^:]+):([^@]+)@([^/:?]+)(:[0-9]+)?/([^?]+)'
  url=$("$neon" connection-string --project-id "$project_id")
  [[ $url =~ $pattern ]] || die "could not read the project's connection string."
  db_user=${BASH_REMATCH[2]} db_password=${BASH_REMATCH[3]} db_host=${BASH_REMATCH[4]} db_name=${BASH_REMATCH[6]}
  db_host=${db_host/-pooler./.}
}

# Runs a PostgreSQL tool against the database found by neon_connection. The password goes through
# the environment, so it isn't in the list of running programs.
pg() {
  local tool=$1
  shift
  # verify-full checks that the server really is the one named, against the system's certificates.
  PGPASSWORD=$db_password PGSSLMODE=verify-full PGSSLROOTCERT=system "$tool" -h "$db_host" -U "$db_user" -d "$db_name" "$@"
}

# Sets $tables to "empty", "booking" (this app's) or "other".
database_contents() {
  local found
  found=$(pg psql -tAXc "select table_name from information_schema.tables where table_schema not in ('pg_catalog', 'information_schema')")
  if [ -z "$found" ]; then
    tables=empty
  elif grep -qx __EFMigrationsHistory <<<"$found"; then
    tables=booking
  else
    tables=other
  fi
}

# Saves a copy of the database found by neon_connection, readable only by you. Stops if it fails.
backup_database() {
  local folder file
  ask folder "Folder for the backup" "$HOME"
  [ -d "$folder" ] || die "there is no folder $folder."
  folder=$(cd "$folder" && pwd -P)
  [[ $folder/ != "$(pwd -P)"/* ]] || die "choose a folder outside the repository: the file holds customers' details."
  file=$folder/$1-$(date +%Y%m%d-%H%M%S).dump
  (umask 077 && pg pg_dump -Fc -f "$file.part") ||
    { rm -f -- "${file:?}.part"; die "the backup failed. If pg_dump is older than the database, install a newer one."; }
  mv "$file.part" "$file"
  echo "Saved $file"
  echo "It can hold customers' details. Keep it private."
}

# --- Fly ----------------------------------------------------------------------------------------

fly_ready() {
  need fly jq
  fly auth whoami >/dev/null 2>&1 || die "not signed in to Fly. Run: fly auth login"
}

fly_app_exists() {
  local apps
  apps=$(fly apps list --quiet | awk '{print $1}')
  grep -qx -- "$1" <<<"$apps"
}

# --- GitHub -------------------------------------------------------------------------------------

github_ready() {
  need gh git
  gh auth status >/dev/null 2>&1 || die "not signed in to GitHub. Run: gh auth login"
  local found
  found=$(gh api 'repos/{owner}/{repo}' --jq .full_name)
  ask repo "GitHub repository that deploys to Fly" "$found"
  [[ $repo =~ ^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$ ]] || die "give it as owner/name."
}

# Sets $environment (the GitHub environment for $env), $variable (the repository variable that
# switches its deploy job on) and $region_variable (the one that says where it runs).
github_names() {
  if [ "$env" = prod ]; then
    environment=production variable=FLY_APP region_variable=FLY_REGION
  else
    environment=staging variable=FLY_STAGING_APP region_variable=FLY_STAGING_REGION
  fi
}
