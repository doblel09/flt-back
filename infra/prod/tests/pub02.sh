#!/usr/bin/env bash
# PUB-02: una copia de la base y de los archivos se restaura en un servidor vacío con las órdenes, facturas y fotos completas.
. "$(dirname "$0")/lib.sh"
ensure_images
echo "PUB-02 El respaldo se puede restaurar"

PG() { compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -At "$@"' sh "$@" | tr -d '\r'; }
BUCKET=flt-files

# --- Servidor de origen: la API migra la base y se siembran datos ficticios.
new_env flt-pub02-origen 172.29.102.0/24
ORIGEN_ENV="$ENV_FILE"
compose up -d --wait postgres garage garage-init api >"$WORK_DIR/up.log" 2>&1 || { bad "no levanta el origen: $(tail -5 "$WORK_DIR/up.log")"; finish PUB-02; }
wait_http edge http://api:8080/v1/health 200 120 || { bad "la API del origen no responde"; finish PUB-02; }

SEED=$(cat <<'SQL'
insert into public."Customers" ("Id","Email","Name","NormalizedEmail","Phone")
values ('a0000000-0000-0000-0000-000000000001','cliente@publicacion.invalid','Cliente Ficticio','CLIENTE@PUBLICACION.INVALID','8090000000');
insert into public."Orders" ("Id","Address","Channel","City","CreatedAtUtc","CustomerId","Latitude","Longitude","Number","PaymentMethod","Status","TermsAcceptedAtUtc","TermsVersion","TrackingCode","Type")
select ('b0000000-0000-0000-0000-00000000000' || n)::uuid, 'Calle Ficticia ' || n, 'Web', 'Santo Domingo Este', now(),
       'a0000000-0000-0000-0000-000000000001', 18.48, -69.86, 9000 + n, 'Cash', 'Pending', now(), '1', 'TRACK-PUB02-' || n, 'Repair'
from generate_series(1,3) n;
insert into public."Invoices" ("Id","BusinessAddress","BusinessEmail","BusinessName","BusinessPhone","CreatedAtUtc","CustomerEmail","CustomerName","CustomerPhone","Discount","EvaluationDiscount","IncludeWarranty","OrderId","PaidAmount","Status","Subtotal","Total","TravelFee","Type")
select ('c0000000-0000-0000-0000-00000000000' || n)::uuid, 'Dirección ficticia', 'negocio@publicacion.invalid', 'Negocio ficticio', '8091111111', now(),
       'cliente@publicacion.invalid', 'Cliente Ficticio', '8090000000', 0, 0, false, ('b0000000-0000-0000-0000-00000000000' || n)::uuid, 0, 'Draft', 1000 * n, 1000 * n, 0, 'Repair'
from generate_series(1,2) n;
insert into public."Files" ("Id","ContentType","CreatedAtUtc","FileName","Key","OwnerId","OwnerKind","Purpose","Size")
select ('d0000000-0000-0000-0000-00000000000' || n)::uuid, 'image/jpeg', now(), 'foto' || n || '.jpg', 'orders/pub02/foto' || n || '.jpg',
       ('b0000000-0000-0000-0000-00000000000' || n)::uuid, 'Order', 'RepairPhoto', 30
from generate_series(1,3) n;
SQL
)
if printf '%s\n' "$SEED" | compose exec -T postgres sh -c 'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -v ON_ERROR_STOP=1 -q' >"$WORK_DIR/seed.log" 2>&1; then ok "datos ficticios sembrados (3 órdenes, 2 facturas, 3 fotos)"; else bad "no se pudo sembrar: $(cat "$WORK_DIR/seed.log")"; finish PUB-02; fi

for n in 1 2 3; do
  compose run --rm -T s3tools -c "echo 'contenido ficticio de la foto $n' | rclone rcat \":s3:\$STORAGE_BUCKET/orders/pub02/foto$n.jpg\"" >/dev/null 2>&1 || { bad "no se pudo subir la foto $n"; finish PUB-02; }
done
ok "fotos subidas a Garage"

# --- Respaldo (con el script de producción).
BACKUPS="$WORK_DIR/respaldos"
if ENV_FILE="$ENV_FILE" COMPOSE_PROJECT_NAME="$PROJECT" BACKUP_DIR="$BACKUPS" bash ./backup.sh >"$WORK_DIR/backup.log" 2>&1; then ok "backup.sh termina bien"; else bad "backup.sh falla: $(tail -5 "$WORK_DIR/backup.log")"; finish PUB-02; fi
COPY="$(ls -d "$BACKUPS"/backup-* 2>/dev/null | tail -1)"
check "la copia trae la base, los archivos y el manifiesto" test -s "$COPY/db.dump" -a -s "$COPY/files.tar" -a -s "$COPY/manifest.txt"
check "el manifiesto tiene las sumas" grep -q '^db_sha256=' "$COPY/manifest.txt"

# Retención: una copia vieja se borra, la nueva se queda.
mkdir -p "$BACKUPS/backup-19990101-000000"
touch -d '2000-01-01' "$BACKUPS/backup-19990101-000000" 2>/dev/null || true
ENV_FILE="$ENV_FILE" COMPOSE_PROJECT_NAME="$PROJECT" BACKUP_DIR="$BACKUPS" BACKUP_KEEP_DAYS=14 bash ./backup.sh >"$WORK_DIR/backup2.log" 2>&1
check_not "la copia más vieja que BACKUP_KEEP_DAYS se borra" test -d "$BACKUPS/backup-19990101-000000"
check "las copias recientes se conservan" test -s "$COPY/manifest.txt"

# Una copia dañada no se restaura.
cp -r "$COPY" "$WORK_DIR/danada"
printf 'x' >>"$WORK_DIR/danada/files.tar"

# --- Se apaga el origen por completo (con sus volúmenes) y se restaura en un servidor vacío.
compose down -v --remove-orphans >/dev/null 2>&1
new_env flt-pub02-vacio 172.29.103.0/24
# Mismas llaves que el origen: es el mismo negocio en otro servidor.
cp "$ORIGEN_ENV" "$ENV_FILE"

if ENV_FILE="$ENV_FILE" COMPOSE_PROJECT_NAME="$PROJECT" bash ./restore.sh "$WORK_DIR/danada" >"$WORK_DIR/restore-bad.log" 2>&1; then bad "restore.sh aceptó una copia dañada"; else ok "restore.sh rechaza una copia dañada"; fi
compose down -v --remove-orphans >/dev/null 2>&1

if ENV_FILE="$ENV_FILE" COMPOSE_PROJECT_NAME="$PROJECT" bash ./restore.sh "$COPY" >"$WORK_DIR/restore.log" 2>&1; then ok "restore.sh termina bien en un servidor vacío"; else bad "restore.sh falla: $(tail -8 "$WORK_DIR/restore.log")"; finish PUB-02; fi

equals "órdenes completas" 3 "$(PG -c 'select count(*) from public."Orders"')"
equals "facturas completas" 2 "$(PG -c 'select count(*) from public."Invoices"')"
equals "clientes completos" 1 "$(PG -c 'select count(*) from public."Customers"')"
equals "registros de fotos completos" 3 "$(PG -c 'select count(*) from public."Files"')"
equals "el total de la factura 2 es igual" 2000.00 "$(PG -c "select \"Total\" from public.\"Invoices\" where \"Id\"='c0000000-0000-0000-0000-000000000002'")"
equals "el código de seguimiento es igual" TRACK-PUB02-2 "$(PG -c "select \"TrackingCode\" from public.\"Orders\" where \"Number\"=9002")"
equals "las tablas de Identity también volvieron" 1 "$(PG -c "select count(*) > 0 from information_schema.tables where table_schema='identity'" | sed 's/t/1/;s/f/0/')"
equals "las fotos están en Garage" 3 "$(compose run --rm -T s3tools -c "rclone lsf -R --files-only \":s3:\$STORAGE_BUCKET\" | wc -l" 2>/dev/null | tr -d '\r ')"
equals "la foto 2 tiene el mismo contenido" "contenido ficticio de la foto 2" "$(compose run --rm -T s3tools -c "rclone cat \":s3:\$STORAGE_BUCKET/orders/pub02/foto2.jpg\"" 2>/dev/null | tr -d '\r')"

# La API arranca sobre lo restaurado sin perder nada.
compose up -d --wait api >"$WORK_DIR/up2.log" 2>&1
if wait_http edge http://api:8080/v1/health 200 120; then ok "la API arranca sobre la base restaurada"; else bad "la API no arranca tras restaurar"; fi
equals "la API no alteró las órdenes" 3 "$(PG -c 'select count(*) from public."Orders"')"

finish PUB-02
