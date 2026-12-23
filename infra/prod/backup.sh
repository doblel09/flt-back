#!/usr/bin/env bash
# Respaldo de FLT: la base de datos (pg_dump) y los archivos de Garage, en una carpeta con fecha.
# Uso (desde infra/prod):  ./backup.sh        Se programa a diario con cron, ver README.md.
# Entorno opcional: ENV_FILE (por omisión .env.prod), COMPOSE_PROJECT_NAME, BACKUP_DIR, BACKUP_KEEP_DAYS, BACKUP_REMOTE_DEST.
set -euo pipefail
export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")"

ENV_FILE="${ENV_FILE:-.env.prod}"
[ -f "$ENV_FILE" ] || { echo "No existe $ENV_FILE. Copia .env.prod.example y llénalo." >&2; exit 2; }
envval() { grep -E "^$1=" "$ENV_FILE" | tail -1 | cut -d= -f2- | tr -d '\r' || true; }

BACKUP_DIR="${BACKUP_DIR:-$(envval BACKUP_DIR)}"; BACKUP_DIR="${BACKUP_DIR:-./backups}"
KEEP_DAYS="${BACKUP_KEEP_DAYS:-$(envval BACKUP_KEEP_DAYS)}"; KEEP_DAYS="${KEEP_DAYS:-14}"
REMOTE="${BACKUP_REMOTE_DEST:-$(envval BACKUP_REMOTE_DEST)}"
case "$KEEP_DAYS" in ''|*[!0-9]*) echo "BACKUP_KEEP_DAYS debe ser un número de días." >&2; exit 2;; esac

compose() {
  local args=(--env-file "$ENV_FILE" -f docker-compose.yml --profile tools)
  [ -n "${COMPOSE_PROJECT_NAME:-}" ] && args=(-p "$COMPOSE_PROJECT_NAME" "${args[@]}")
  docker compose "${args[@]}" "$@"
}
psql_q() { compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At -c "$1"' sh "$1" | tr -d '\r'; }

stamp="$(date -u +%Y%m%d-%H%M%S)"
dir="$BACKUP_DIR/backup-$stamp"
mkdir -p "$dir.parcial"
trap 'rm -rf "$dir.parcial"' EXIT

echo "Respaldo $stamp: base de datos..."
compose exec -T postgres sh -c 'pg_dump -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Fc' >"$dir.parcial/db.dump"
[ -s "$dir.parcial/db.dump" ] || { echo "El respaldo de la base salió vacío." >&2; exit 1; }

echo "Respaldo $stamp: archivos..."
compose run --rm -T s3tools -c 'mkdir -p /tmp/f && rclone copy ":s3:$STORAGE_BUCKET" /tmp/f && tar -C /tmp/f -cf - .' >"$dir.parcial/files.tar" 2>/dev/null \
  || { echo "No se pudieron copiar los archivos de Garage." >&2; exit 1; }
tar -tf "$dir.parcial/files.tar" >/dev/null || { echo "El archivo de fotos quedó dañado." >&2; exit 1; }

files_count="$(tar -tf "$dir.parcial/files.tar" | grep -vc '/$' || true)"
{
  echo "created_utc=$stamp"
  echo "db_sha256=$(sha256sum "$dir.parcial/db.dump" | cut -d' ' -f1)"
  echo "files_sha256=$(sha256sum "$dir.parcial/files.tar" | cut -d' ' -f1)"
  echo "files_objects=$files_count"
  echo "orders=$(psql_q 'select count(*) from public."Orders"')"
  echo "invoices=$(psql_q 'select count(*) from public."Invoices"')"
  echo "customers=$(psql_q 'select count(*) from public."Customers"')"
  echo "file_records=$(psql_q 'select count(*) from public."Files"')"
} >"$dir.parcial/manifest.txt"

mv "$dir.parcial" "$dir"
trap - EXIT
echo "Respaldo listo: $dir"

# Retención: se borran las copias más viejas que BACKUP_KEEP_DAYS.
find "$BACKUP_DIR" -maxdepth 1 -type d -name 'backup-*' -mtime "+$KEEP_DAYS" -exec rm -rf {} + 2>/dev/null || true

# Copia fuera del servidor (opcional).
if [ -n "$REMOTE" ]; then
  command -v rsync >/dev/null || { echo "BACKUP_REMOTE_DEST está definido pero falta rsync." >&2; exit 1; }
  rsync -a "$dir" "$REMOTE/" || { echo "No se pudo copiar el respaldo a $REMOTE." >&2; exit 1; }
  echo "Copia externa enviada a $REMOTE."
else
  echo "Aviso: no hay BACKUP_REMOTE_DEST; la copia solo está en este servidor." >&2
fi
