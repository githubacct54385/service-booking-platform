#!/usr/bin/env bash
# Saves a copy of one environment's database. Asks which one and where to put it.
#
#   scripts/neon-backup.sh
set -euo pipefail
cd "$(dirname "$0")/.."
. scripts/lib.sh

need pg_dump
neon_ready
ask_env
ask_project "booking-$env"
neon_require "$name"
neon_connection
backup_database "$name"
