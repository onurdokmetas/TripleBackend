#!/usr/bin/env bash
# Installs a package on this server. Lives at /usr/local/sbin/triplecard-deploy, owned by root.
#
# GitHub Actions reaches it through an SSH key that can run this one command and nothing else.
# The package is a tar.gz on stdin:
#   app/          output of "dotnet publish"
#   migrate.sql   output of "dotnet ef migrations script --idempotent"
#
# Order: back up, stop, migrate, copy, start, health check. If anything fails after the stop, the
# previous files go back and the service starts again. The schema is NOT rolled back: the dump taken
# before the migration is kept, and restoring it is a decision for a person.
#
# Connected players do not hold a deployment back; matches in memory are lost on every restart.
set -Eeuo pipefail

# A dropped connection must not leave the service half installed.
trap '' HUP PIPE

case "${1:-}" in
  test) port=5001; user=triplecard-test ;;
  prod) port=5000; user=triplecard ;;
  *) echo "usage: triplecard-deploy test|prod < package.tar.gz" >&2; exit 2 ;;
esac

name=$1
service=triplecard-$name
app=/var/www/triplecard-$name
env_file=/etc/triplecard/$name.env
backups=/root/backups/cd-$name
max_bytes=$((100 * 1024 * 1024))
keep=5

say() { echo "$*" 2>/dev/null || true; logger -t triplecard-deploy "[$name] $*" || true; }
die() { say "FAILED: $*"; exit 1; }

cd /
exec 9>"/run/triplecard-deploy-$name.lock"
flock -w 120 9 || die "another deployment is running"

work=$(mktemp -d /var/tmp/triplecard-deploy.XXXXXX)
log=$work/log
restore=0
installed_from=

finish() {
  local code=$?
  set +e
  if [ "$restore" = 1 ]; then
    say "Putting the previous version back"
    systemctl stop "$service"
    rsync -a --delete "$installed_from/" "$app/"
    systemctl start "$service"
    if healthy; then say "Previous version is running"; else say "PREVIOUS VERSION IS NOT HEALTHY"; fi
  fi
  rm -rf "$work"
  exit "$code"
}
trap finish EXIT

healthy() {
  for _ in $(seq 1 30); do
    curl -fs -m 2 -o /dev/null "http://127.0.0.1:$port/health" && return 0
    sleep 1
  done
  return 1
}

# --- Receive and unpack. The service is untouched until the package looks right.
head -c $((max_bytes + 1)) > "$work/package.tar.gz"
size=$(stat -c %s "$work/package.tar.gz")
[ "$size" -gt 0 ] || die "empty package"
[ "$size" -le "$max_bytes" ] || die "package is too large"

# Unpacked as the service user, never as root; only the "new" folder is theirs.
chmod 711 "$work"
install -d -o "$user" -g "$user" "$work/new"
runuser -u "$user" -- tar -xz -C "$work/new" --no-same-owner < "$work/package.tar.gz" > "$log" 2>&1 \
  || die "cannot unpack"
[ -z "$(find "$work/new" ! -type f ! -type d -print -quit)" ] || die "package holds links or special files"
[ -s "$work/new/app/TripleBackend.dll" ] || die "app/TripleBackend.dll is missing"
[ -s "$work/new/migrate.sql" ] || die "migrate.sql is missing"
say "Installing $(head -c 40 "$work/new/app/REVISION" 2>/dev/null | tr -cd 'a-zA-Z0-9' || true)"

# --- Database settings come from the service's own env file.
conn=$(sed -n 's/^ConnectionStrings__Postgres=//p' "$env_file" | tail -1 | tr -d "\"'\r")
field() { tr ';' '\n' <<< "$conn" | sed -n "s/^ *$1 *= *//Ip" | head -1; }
PGHOST=$(field Host); PGPORT=$(field Port); PGDATABASE=$(field Database)
PGUSER=$(field Username); PGPASSWORD=$(field Password)
export PGHOST PGPORT PGDATABASE PGUSER PGPASSWORD PGCLIENTENCODING=UTF8
[ -n "$PGDATABASE" ] || die "no database in $env_file"

# --- Stop first: writing over the DLLs of a running process crashes it.
stamp=$(date +%Y%m%d-%H%M%S)
mkdir -p -m 700 "$backups"
installed_from=$backups/app-$stamp
systemctl stop "$service"
cp -a "$app" "$installed_from"
restore=1
(umask 077; pg_dump -Fc -f "$backups/db-$stamp.dump") || die "database backup"
say "Backup: $installed_from, $backups/db-$stamp.dump"

# --- Schema, as the service's own database role and Linux user.
if ! runuser -u "$user" -- psql -X -q -v ON_ERROR_STOP=1 -f "$work/new/migrate.sql" > "$log" 2>&1; then
  grep -m 5 ERROR "$log" | while read -r line; do say "$line"; done || true
  die "migration"
fi
say "Schema: $(psql -XAtc 'select max("MigrationId") from "__EFMigrationsHistory"')"

# --- Files. The per-environment settings are not in the repository, so they stay as they are.
rsync -a --delete --chown="$user:$user" --chmod=D750,F640 \
  --exclude=/.aspnet --exclude=/appsettings.Staging.json --exclude=/appsettings.Production.json \
  "$work/new/app/" "$app/"

systemctl start "$service"
healthy || die "no answer from /health"
restore=0

for kind in app db; do
  ls -1dt "$backups/$kind"-* | tail -n +$((keep + 1)) | xargs -r rm -rf --
done
say "Done: $service is healthy"
