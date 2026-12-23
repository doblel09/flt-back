#!/usr/bin/env bash
# PUB-01: la web, la API y los archivos salen por el túnel; PostgreSQL y la administración de Garage no.
. "$(dirname "$0")/lib.sh"
ensure_images
echo "PUB-01 La web se abre por el túnel"

new_env flt-pub01 172.29.101.0/24

# 1. La configuración: ningún servicio publica puertos en el servidor.
compose config --format json >"$WORK_DIR/config.json" 2>"$WORK_DIR/config.err" || { cat "$WORK_DIR/config.err"; bad "docker compose config falla"; finish PUB-01; }
node -e '
  const c = JSON.parse(require("fs").readFileSync(process.argv[1], "utf8"));
  const out = [];
  for (const [name, s] of Object.entries(c.services)) {
    if ((s.ports ?? []).length) out.push(`${name} publica puertos`);
  }
  const nets = (n) => Object.keys(c.services[n].networks ?? {});
  for (const n of ["postgres", "garage"]) if (nets(n).join() !== "data") out.push(`${n} debe estar solo en la red data (${nets(n)})`);
  if (!c.networks.data.internal) out.push("la red data debe ser interna (sin salida)");
  if (c.networks.edge.internal) out.push("la red edge debe tener salida");
  if (!c.services.cloudflared) out.push("falta cloudflared");
  console.log(out.join("\n"));
  process.exit(out.length ? 1 : 0);
' "$WORK_DIR/config.json" >"$WORK_DIR/rules.out" 2>&1
if [ $? -eq 0 ]; then ok "ningún servicio publica puertos; PostgreSQL y Garage solo están en la red interna"; else bad "reglas del compose: $(cat "$WORK_DIR/rules.out")"; fi

# 2. Las rutas del túnel: solo la web, la API y los archivos.
check "el túnel enruta la web" grep -q 'http://web:3000' cloudflared/config.yml
check "el túnel enruta la API" grep -q 'http://api:8080' cloudflared/config.yml
check "el túnel enruta los archivos" grep -q 'http://garage:3900' cloudflared/config.yml
check_not "el túnel no enruta PostgreSQL" bash -c "grep -v '^ *#' cloudflared/config.yml | grep -q 5432"
check_not "el túnel no enruta la administración de Garage" bash -c "grep -v '^ *#' cloudflared/config.yml | grep -q 3903"
check "lo demás responde 404" grep -q 'http_status:404' cloudflared/config.yml

# 3. Con todo arriba (menos el túnel, que necesita una cuenta de Cloudflare): lo que el túnel alcanza responde.
if compose up -d --wait postgres garage garage-init api web >"$WORK_DIR/up.log" 2>&1; then ok "el compose de producción levanta"; else bad "el compose no levanta: $(tail -5 "$WORK_DIR/up.log")"; finish PUB-01; fi

wait_http edge http://api:8080/v1/health 200 120
equals "la API responde por la red del túnel" 200 "$(probe edge http://api:8080/v1/health)"
equals "la web responde por la red del túnel" 200 "$(probe edge http://web:3000/)"
code="$(probe data http://garage:3900/)"
if [ "$code" != "000" ]; then ok "los archivos (Garage) responden en la red interna (HTTP $code)"; else bad "Garage no responde"; fi

# 4. Desde fuera, PostgreSQL y la administración de Garage no se ven.
equals "PostgreSQL no tiene puertos publicados en el servidor" "" "$(docker inspect -f '{{json .HostConfig.PortBindings}}' "$(compose ps -q postgres)" | sed 's/^{}$//;s/^null$//')"
equals "Garage no tiene puertos publicados en el servidor" "" "$(docker inspect -f '{{json .HostConfig.PortBindings}}' "$(compose ps -q garage)" | sed 's/^{}$//;s/^null$//')"
equals "la web no ve a PostgreSQL desde la red del túnel" 0 "$(docker run --rm --network "${PROJECT}_edge" postgres:17-alpine sh -c 'pg_isready -h postgres -t 3 >/dev/null 2>&1 && echo 1 || echo 0' | tr -d '\r')"
equals "la web no ve la administración de Garage" 000 "$(probe edge http://garage:3903/health)"
equals "la web no ve el almacenamiento de archivos directamente (solo el túnel lo alcanza)" 000 "$(probe edge http://garage:3900/)"

finish PUB-01
