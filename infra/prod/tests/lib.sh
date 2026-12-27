#!/usr/bin/env bash
# Utilidades de las pruebas de publicación (PUB-01, PUB-02, PUB-03). Se cargan con `. tests/lib.sh`.
# Reglas: cada prueba usa su propio nombre de proyecto de Docker Compose y puertos aleatorios, así que no toca el
# entorno de trabajo (puertos 3000, 5080 ni 5432). Al terminar baja solo lo que levantó, con `down -v` sobre su propio proyecto.
set -u
export MSYS_NO_PATHCONV=1 # Git Bash en Windows: no convertir rutas dentro de los comandos de Docker

TESTS_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
PROD_DIR="$(cd "$TESTS_DIR/.." && pwd)"
cd "$PROD_DIR" || exit 1 # desde aquí, todas las rutas son relativas

FAILED=0
RUN_ID="$$"
WORK_DIR=".test-tmp-$RUN_ID" # ignorado por git
mkdir -p "$WORK_DIR"
PROJECTS=()
CONTAINERS=()

ok() { echo "  OK    $*"; }
bad() { echo "  FALLA $*"; FAILED=1; }
check() { # check "descripción" comando...
  local what="$1"; shift
  if "$@" >/dev/null 2>&1; then ok "$what"; else bad "$what"; fi
}
check_not() { # el comando debe fallar
  local what="$1"; shift
  if "$@" >/dev/null 2>&1; then bad "$what"; else ok "$what"; fi
}
equals() { # equals "descripción" esperado real
  if [ "$2" = "$3" ]; then ok "$1"; else bad "$1 (esperado «$2», real «$3»)"; fi
}

rand_hex() { od -An -tx1 -N"$1" /dev/urandom | tr -d ' \n'; }

cleanup() {
  local p c
  for c in "${CONTAINERS[@]:-}"; do [ -n "$c" ] && docker rm -f "$c" >/dev/null 2>&1; done
  for p in "${PROJECTS[@]:-}"; do
    [ -n "$p" ] && docker compose -p "$p" --env-file "$WORK_DIR/$p.env" -f docker-compose.yml --profile tools down -v --remove-orphans >/dev/null 2>&1
  done
  rm -rf "$WORK_DIR"
}
trap cleanup EXIT

finish() {
  if [ "$FAILED" -eq 0 ]; then echo "$1: todo en verde."; else echo "$1: HAY FALLAS."; fi
  exit "$FAILED"
}

# Imágenes de la API y la web para las pruebas: las de TEST_API_IMAGE / TEST_WEB_IMAGE, o las locales (se construyen si faltan).
ensure_images() {
  API_IMAGE="${TEST_API_IMAGE:-flt-api:local}"
  WEB_IMAGE="${TEST_WEB_IMAGE:-flt-front-e2e-web:latest}"
  if ! docker image inspect "$API_IMAGE" >/dev/null 2>&1; then
    echo "Construyendo $API_IMAGE (una vez)..."
    docker build -q -t "$API_IMAGE" ../.. >/dev/null || { echo "No se pudo construir la API."; exit 1; }
  fi
  if ! docker image inspect "$WEB_IMAGE" >/dev/null 2>&1; then
    local front="../../../flt-front"
    [ -d "$front" ] || { echo "No existe la imagen $WEB_IMAGE ni la carpeta flt-front para construirla."; exit 1; }
    echo "Construyendo la web (una vez)..."
    docker build -q -t "$WEB_IMAGE" "$front" >/dev/null || { echo "No se pudo construir la web."; exit 1; }
  fi
}

# new_env <proyecto> <subred>: escribe el .env de prueba con secretos al azar (solo para esta corrida).
new_env() {
  local project="$1" subnet="$2" f="$WORK_DIR/$1.env"
  cat >"$f" <<EOF
PUBLIC_DOMAIN=publicacion.invalid
TUNNEL_TOKEN=token-de-prueba
EDGE_SUBNET=$subnet
API_IMAGE=$API_IMAGE
WEB_IMAGE=$WEB_IMAGE
POSTGRES_PASSWORD=pg$(rand_hex 12)
GARAGE_RPC_SECRET=$(rand_hex 32)
GARAGE_ADMIN_TOKEN=adm$(rand_hex 12)
STORAGE_ACCESS_KEY=GK$(rand_hex 12)
STORAGE_SECRET_KEY=$(rand_hex 32)
INITIAL_ADMIN_EMAIL=admin@publicacion.invalid
INITIAL_TECHNICIAN_EMAIL=tecnico@publicacion.invalid
INITIAL_SALESPERSON_EMAIL=ventas@publicacion.invalid
INITIAL_DEFAULT_PASSWORD=Pub-$(rand_hex 8)-Aa1!
JWT_SIGNING_KEY=pub$(rand_hex 32)
TRAVEL_PROVIDER=StraightLine
EMAIL_SMTP_HOST=smtp.publicacion.invalid
EMAIL_FROM=no-responder@publicacion.invalid
EOF
  PROJECTS+=("$project")
  ENV_FILE="$f"
  PROJECT="$project"
}

compose() { docker compose -p "$PROJECT" --env-file "$ENV_FILE" -f docker-compose.yml --profile tools "$@"; }

# probe <red> <url>: pide la URL desde un contenedor dentro de esa red; imprime el código HTTP (000 si no responde).
probe() {
  docker run --rm --network "${PROJECT}_$1" curlimages/curl:8.11.1 -s -o /dev/null -m 8 -w '%{http_code}' "$2" 2>/dev/null || true
}

wait_for() { # wait_for <segundos> comando...
  local n="$1"; shift
  local i=0
  until "$@" >/dev/null 2>&1; do
    i=$((i + 1)); [ "$i" -ge "$n" ] && return 1
    sleep 1
  done
}

wait_http() { # wait_http <red> <url> <código> <segundos>
  local i=0
  while [ "$(probe "$1" "$2")" != "$3" ]; do
    i=$((i + 1)); [ "$i" -ge "$4" ] && return 1
    sleep 1
  done
}
