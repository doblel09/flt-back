#!/usr/bin/env bash
# Restaura un respaldo de backup.sh en un servidor vacío: la base y los archivos de Garage.
# Uso (desde infra/prod):  ./restore.sh backups/backup-AAAAMMDD-HHMMSS
# Antes: .env.prod con las mismas llaves del servidor anterior (llave de Garage, contraseña de PostgreSQL).
# Si la base no está vacía no hace nada, salvo con RESTORE_FORCE=1 (reemplaza lo que haya).
set -euo pipefail
export MSYS_NO_PATHCONV=1
cd "$(dirname "$0")"

src="${1:-}"
[ -n "$src" ] && [ -d "$src" ] || { echo "Uso: ./restore.sh <carpeta-del-respaldo>   (por ejemplo backups/backup-20260101-030000)" >&2; exit 2; }
ENV_FILE="${ENV_FILE:-.env.prod}"
[ -f "$ENV_FILE" ] || { echo "No existe $ENV_FILE. Copia .env.prod.example y llénalo." >&2; exit 2; }
for f in db.dump files.tar manifest.txt; do [ -s "$src/$f" ] || { echo "Al respaldo le falta $f." >&2; exit 2; }; done

mf() { grep -E "^$1=" "$src/manifest.txt" | cut -d= -f2- | tr -d '\r'; }

# 1. La copia debe estar íntegra antes de tocar nada.
[ "$(sha256sum "$src/db.dump" | cut -d' ' -f1)" = "$(mf db_sha256)" ] || { echo "El respaldo de la base no coincide con su manifiesto (dañado). No se restaura nada." >&2; exit 1; }
[ "$(sha256sum "$src/files.tar" | cut -d' ' -f1)" = "$(mf files_sha256)" ] || { echo "El respaldo de archivos no coincide con su manifiesto (dañado). No se restaura nada." >&2; exit 1; }
echo "Respaldo íntegro ($(mf created_utc))."

compose() {
  local args=(--env-file "$ENV_FILE" -f docker-compose.yml --profile tools)
  [ -n "${COMPOSE_PROJECT_NAME:-}" ] && args=(-p "$COMPOSE_PROJECT_NAME" "${args[@]}")
  docker compose "${args[@]}" "$@"
}
psql_q() { compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At -c "$1"' sh "$1" | tr -d '\r'; }

# 2. Solo la base y Garage; la API se levanta al final, cuando todo está en su lugar.
compose stop api web cloudflared >/dev/null 2>&1 || true
compose up -d --wait postgres garage
compose run --rm garage-init >/dev/null

existing="$(psql_q "select count(*) from information_schema.tables where table_schema in ('public','identity')")"
if [ "$existing" != "0" ] && [ "${RESTORE_FORCE:-}" != "1" ]; then
  echo "La base ya tiene $existing tablas: este no es un servidor vacío. Para reemplazarlas, repite con RESTORE_FORCE=1." >&2
  exit 1
fi

# 3. La base.
echo "Restaurando la base de datos..."
compose exec -T postgres sh -c 'pg_restore -U "$POSTGRES_USER" -d "$POSTGRES_DB" --clean --if-exists --no-owner' <"$src/db.dump"

# 4. Los archivos.
echo "Restaurando los archivos..."
compose run --rm -T s3tools -c 'mkdir -p /tmp/f && tar -C /tmp/f -xf - && rclone copy /tmp/f ":s3:$STORAGE_BUCKET"' <"$src/files.tar" >/dev/null 2>&1 \
  || { echo "No se pudieron restaurar los archivos." >&2; exit 1; }

# 5. Comprobación contra el manifiesto.
fail=0
check() { # check nombre esperado real
  if [ "$2" = "$3" ]; then echo "  OK    $1: $3"; else echo "  FALLA $1: esperado $2, hay $3" >&2; fail=1; fi
}
check "órdenes" "$(mf orders)" "$(psql_q 'select count(*) from public."Orders"')"
check "facturas" "$(mf invoices)" "$(psql_q 'select count(*) from public."Invoices"')"
check "clientes" "$(mf customers)" "$(psql_q 'select count(*) from public."Customers"')"
check "registros de fotos" "$(mf file_records)" "$(psql_q 'select count(*) from public."Files"')"
check "archivos en Garage" "$(mf files_objects)" "$(compose run --rm -T s3tools -c 'rclone lsf -R --files-only ":s3:$STORAGE_BUCKET" | wc -l' 2>/dev/null | tr -d '\r ')"
[ "$fail" = "0" ] || { echo "La restauración quedó incompleta. No levantes la API." >&2; exit 1; }

echo "Restauración completa. Levanta el resto con:  docker compose --env-file $ENV_FILE -f docker-compose.yml up -d --wait"
