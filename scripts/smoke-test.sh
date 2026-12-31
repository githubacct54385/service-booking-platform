#!/usr/bin/env bash
# Starts a built image the way Fly runs it and books a time on it:
#   scripts/smoke-test.sh IMAGE [PREVIOUS-IMAGE]
# With PREVIOUS-IMAGE, that version sets up the database and takes a booking first, so IMAGE has to
# upgrade a database that already holds data. Needs Docker, curl and OpenSSL.
set -euo pipefail

image=${1:?usage: smoke-test.sh IMAGE [PREVIOUS-IMAGE]}
previous=${2:-}
host=smoke.test
run=smoke-$$
work=$(mktemp -d)

cleanup() {
  status=$?
  [ $status -eq 0 ] || docker logs "$run-web" 2>&1 | tail -50 || true
  docker rm -f "$run-web" "$run-db" >/dev/null 2>&1 || true
  docker network rm "$run" >/dev/null 2>&1 || true
  rm -rf "$work"
}
trap cleanup EXIT

fail() { echo "FAIL: $*" >&2; exit 1; }

# A throwaway certificate and database password, made fresh for each run.
openssl req -x509 -newkey rsa:2048 -nodes -days 1 -subj "/CN=smoke" \
  -keyout "$work/key" -out "$work/crt" 2>/dev/null
certificate=$(openssl pkcs12 -export -inkey "$work/key" -in "$work/crt" -passout pass: \
  -certpbe AES-256-CBC -keypbe AES-256-CBC | base64 | tr -d '\n')
password=$(openssl rand -hex 16)

docker network create "$run" >/dev/null
docker run -d --name "$run-db" --network "$run" --network-alias db \
  -e POSTGRES_PASSWORD="$password" postgres:17-alpine >/dev/null
# Over TCP, which the server only opens once first-time setup is done.
for _ in $(seq 60); do
  docker exec "$run-db" pg_isready -h 127.0.0.1 -U postgres >/dev/null 2>&1 && break
  sleep 1
done

count() { docker exec "$run-db" psql -U postgres -tAc "select count(*) from \"$1\""; }

request() { curl -sS --max-time 20 -H "Host: $host" -H "X-Forwarded-Proto: https" -H "Fly-Client-IP: 203.0.113.9" "$@"; }

# Memory and environment as in fly.toml. No ASPNETCORE_ENVIRONMENT, so it runs as Production.
start() {
  docker rm -f "$run-web" >/dev/null 2>&1 || true
  docker run -d --name "$run-web" --network "$run" -p 127.0.0.1::8080 \
    --memory 256m --memory-swap 256m \
    -e DOTNET_gcServer=0 \
    -e Proxy__ClientIpHeader=Fly-Client-IP \
    -e ConnectionStrings__Booking="Host=db;Database=postgres;Username=postgres;GSS Encryption Mode=Disable" \
    -e PGPASSWORD="$password" \
    -e DataProtection__Certificate="$certificate" \
    -e Booking__PublicUrl="https://$host/" \
    -e Booking__SeedSampleData=true \
    -e AllowedHosts="$host" \
    "$1" >/dev/null
  url="http://$(docker port "$run-web" 8080/tcp | head -1)"
  for _ in $(seq 60); do
    [ "$(docker inspect -f '{{.State.Running}}' "$run-web")" = true ] || fail "the app stopped while starting"
    request -f -o "$work/home" "$url/" 2>/dev/null && return
    sleep 1
  done
  fail "the app did not answer within a minute"
}

# Books the first open time, which writes to the database and uses the stored keys.
book() {
  local before slot token id shop=
  # A version with one business per address has its shop under /b/. One from before has it at the root.
  if request -f -o "$work/shop" "$url/b/your-shop" 2>/dev/null; then
    shop=/b/your-shop
  else
    cp "$work/home" "$work/shop"
  fi
  before=$(count Appointments)
  slot=$(grep -o 'name="slot" value="[0-9]*"' "$work/shop" | head -1 | grep -o '[0-9]*' || true)
  [ -n "$slot" ] || fail "no open time on the shop's page"
  request -f -D "$work/headers" -o "$work/form" "$url$shop/Bookings/New/$slot"
  token=$(grep -o 'name="__RequestVerificationToken" type="hidden" value="[^"]*"' "$work/form" | sed 's/.*value="//;s/"$//')
  id=$(grep -o 'name="Input.SubmissionId" value="[^"]*"' "$work/form" | sed 's/.*value="//;s/"$//' || true)
  [ -n "$id" ] || id=$(grep -o '<input[^>]*Input_SubmissionId[^>]*>' "$work/form" | grep -o 'value="[^"]*"' | sed 's/value="//;s/"$//')
  cookies=$(grep -i '^set-cookie:' "$work/headers" | sed 's/^[^:]*: *//;s/;.*//' | paste -sd ';' -)
  request -f -o "$work/sent" -H "Cookie: $cookies" \
    --data-urlencode "__RequestVerificationToken=$token" \
    --data-urlencode "Input.SubmissionId=$id" \
    --data-urlencode "Input.Name=Smoke Test" \
    --data-urlencode "Input.Email=smoke@example.com" \
    "$url$shop/Bookings/New/$slot"
  [ "$(count Appointments)" -eq $((before + 1)) ] || fail "the booking was not saved"
}

if [ -n "$previous" ]; then
  echo "Setting up the database with the previous version"
  start "$previous"
  book
  services=$(count Services) slots=$(count Slots) appointments=$(count Appointments)
fi

echo "Starting the new version"
start "$image"

if [ -n "$previous" ]; then
  [ "$(count Services)" -ge "$services" ] || fail "the upgrade lost services"
  [ "$(count Slots)" -ge "$slots" ] || fail "the upgrade lost times"
  [ "$(count Appointments)" -ge "$appointments" ] || fail "the upgrade lost bookings"
fi

style=$(grep -o 'href="/css/site[^"]*\.css"' "$work/home" | head -1 | sed 's/href="//;s/"$//')
[ -n "$style" ] || fail "the home page has no stylesheet"
request -f -o /dev/null "$url$style"
request -D "$work/headers" -o /dev/null "$url/"
grep -qi '^strict-transport-security:' "$work/headers" || fail "no HSTS header, so the app doesn't see https"
[ "$(request -o /dev/null -w '%{http_code}' "$url/Owner")" = 302 ] || fail "the owner pages did not ask for sign-in"
[ "$(request -o /dev/null -w '%{http_code}' "$url/Admin")" = 302 ] || fail "the admin pages did not ask for sign-in"
request -f -o /dev/null "$url/b/your-shop" || fail "the shop has no page of its own"
book
# Requests have to be served by the restricted role, which row-level security applies to.
[ "$(docker exec "$run-db" psql -U postgres -tAc "select count(*) > 0 from pg_stat_activity where usename='booking_app'")" = t ] ||
  fail "the app is not using its restricted database role"

echo "OK: started in 256 MB, served pages and saved a booking"
