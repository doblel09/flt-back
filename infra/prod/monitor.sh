#!/usr/bin/env bash
# Vigila la web y el disco y avisa al negocio. Avisa solo cuando el estado cambia (caído, recuperado), no cada vez.
# Uso (desde infra/prod), cada 5 minutos con cron, ver README.md:  ./monitor.sh
# Variables (de .env.prod o del entorno): MONITOR_URLS (o PUBLIC_DOMAIN), DISK_ALERT_PERCENT (80), DISK_PATH (/),
#   canal: ALERT_WEBHOOK_URL, o correo por SMTP con ALERT_SMTP_URL, ALERT_EMAIL_FROM y ALERT_EMAIL_TO (y ALERT_SMTP_USER / ALERT_SMTP_PASSWORD).
# Salida: 0 todo bien o avisos enviados; 1 si un aviso no pudo enviarse (se reintenta en la siguiente corrida); 2 si falta configuración.
set -uo pipefail
cd "$(dirname "$0")"

ENV_FILE="${MONITOR_ENV_FILE:-.env.prod}"
envval() { [ -f "$ENV_FILE" ] && { grep -E "^$1=" "$ENV_FILE" | tail -1 | cut -d= -f2- | tr -d '\r'; } || true; }
cfg() { local v="${!1:-}"; [ -n "$v" ] || v="$(envval "$1")"; printf '%s' "$v"; } # el entorno manda sobre el archivo

WEBHOOK="$(cfg ALERT_WEBHOOK_URL)"
SMTP_URL="$(cfg ALERT_SMTP_URL)"
MAIL_FROM="$(cfg ALERT_EMAIL_FROM)"
MAIL_TO="$(cfg ALERT_EMAIL_TO)"
SMTP_USER="$(cfg ALERT_SMTP_USER)"
SMTP_PASSWORD="$(cfg ALERT_SMTP_PASSWORD)"
DOMAIN="$(cfg PUBLIC_DOMAIN)"
URLS="$(cfg MONITOR_URLS)"
[ -n "$URLS" ] || { [ -n "$DOMAIN" ] && URLS="https://$DOMAIN/ https://api.$DOMAIN/v1/health"; }
PERCENT="$(cfg DISK_ALERT_PERCENT)"; PERCENT="${PERCENT:-80}"
DISK_PATH="$(cfg DISK_PATH)"; DISK_PATH="${DISK_PATH:-/}"
RETRIES="${MONITOR_RETRIES:-3}"
RETRY_WAIT="${MONITOR_RETRY_WAIT:-5}"
STATE_FILE="${MONITOR_STATE_FILE:-${TMPDIR:-/var/tmp}/flt-monitor.state}"

if [ -z "$WEBHOOK" ] && { [ -z "$SMTP_URL" ] || [ -z "$MAIL_FROM" ] || [ -z "$MAIL_TO" ]; }; then
  echo "No hay canal de aviso. Define ALERT_WEBHOOK_URL, o ALERT_SMTP_URL con ALERT_EMAIL_FROM y ALERT_EMAIL_TO." >&2
  exit 2
fi
[ -n "$URLS" ] || { echo "No hay nada que vigilar. Define MONITOR_URLS o PUBLIC_DOMAIN." >&2; exit 2; }
case "$PERCENT" in ''|*[!0-9]*) echo "DISK_ALERT_PERCENT debe ser un número." >&2; exit 2;; esac

touch "$STATE_FILE"
get_state() { grep -F "$1=" "$STATE_FILE" | tail -1 | cut -d= -f2- || true; }
set_state() { { grep -vF "$1=" "$STATE_FILE" || true; echo "$1=$2"; } >"$STATE_FILE.tmp" && mv "$STATE_FILE.tmp" "$STATE_FILE"; }

send_alert() { # send_alert "texto": 0 si salió
  local text="$1"
  if [ -n "$WEBHOOK" ]; then
    local json="{\"text\":\"${text//\"/\\\"}\"}"
    printf '%s' "$json" | curl -fsS -m 15 -X POST -H 'Content-Type: application/json; charset=utf-8' --data-binary @- "$WEBHOOK" >/dev/null 2>&1 || return 1
  else
    local auth=()
    [ -n "$SMTP_USER" ] && auth=(--user "$SMTP_USER:$SMTP_PASSWORD")
    printf 'From: %s\r\nTo: %s\r\nSubject: =?UTF-8?B?%s?=\r\nContent-Type: text/plain; charset=UTF-8\r\n\r\n%s\r\n' \
      "$MAIL_FROM" "$MAIL_TO" "$(printf '%s' "Aviso de FLT" | base64 | tr -d '\n')" "$text" |
      curl -fsS -m 20 --url "$SMTP_URL" --mail-from "$MAIL_FROM" --mail-rcpt "$MAIL_TO" "${auth[@]}" -T - >/dev/null 2>&1 || return 1
  fi
}

exit_code=0
# transition <clave> <nuevo estado: ok|down> <texto si cae> <texto si se recupera>
transition() {
  local key="$1" now="$2" previous
  previous="$(get_state "$key")"
  [ "$previous" = "$now" ] && return 0
  if [ -z "$previous" ] && [ "$now" = "ok" ]; then set_state "$key" ok; return 0; fi # primera vez y todo bien
  local text="$3"; [ "$now" = "ok" ] && text="$4"
  if send_alert "$text"; then set_state "$key" "$now"; echo "Aviso enviado: $text"; else
    echo "No se pudo enviar el aviso (se reintenta en la siguiente corrida): $text" >&2; exit_code=1
  fi
}

# 1. Las direcciones públicas.
for url in $URLS; do
  up=down
  for ((i = 1; i <= RETRIES; i++)); do
    if curl -fsS -m 10 -o /dev/null "$url" 2>/dev/null; then up=ok; break; fi
    [ "$i" -lt "$RETRIES" ] && sleep "$RETRY_WAIT"
  done
  transition "url|$url" "$up" "FLT: la web no responde ($url). Revisa el servidor." "FLT: la web volvió a responder ($url)."
done

# 2. El disco.
used="$(df -P "$DISK_PATH" 2>/dev/null | awk 'NR==2 {for (i = 1; i <= NF; i++) if ($i ~ /^[0-9]+%$/) {gsub("%", "", $i); print $i; exit}}')"
case "$used" in ''|*[!0-9]*) echo "No se pudo leer el uso del disco en $DISK_PATH." >&2; exit_code=1;; *)
  disk=ok; [ "$used" -gt "$PERCENT" ] && disk=down
  transition "disk" "$disk" "FLT: el disco está al $used % (límite $PERCENT %) en el servidor. Libera espacio." "FLT: el disco volvió a $used % (límite $PERCENT %)."
esac

exit "$exit_code"
