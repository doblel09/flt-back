#!/usr/bin/env bash
# PUB-03: el negocio se entera si la web se cae o si el disco pasa del 80 %. Usa un servicio simulado que se detiene.
. "$(dirname "$0")/lib.sh"
echo "PUB-03 El negocio se entera de una caída"

N="flt-pub03-$RUN_ID"
PY=python:3.13-alpine
CONTAINERS+=("$N-web" "$N-hook" "$N-mail")

# Servicio simulado: responde 200 en la raíz y en /v1/health.
WEBPORT=$((30000 + RANDOM % 20000)) # fijo: al reiniciar el contenedor, un puerto aleatorio cambiaría
docker run -d --name "$N-web" -p "127.0.0.1:$WEBPORT:8080" "$PY" python -m http.server 8080 >/dev/null || { bad "no levanta el servicio simulado"; finish PUB-03; }
# Receptor de webhook simulado: imprime cada cuerpo recibido.
docker run -d --name "$N-hook" -e PYTHONIOENCODING=utf-8 -p 127.0.0.1::8080 "$PY" python -u -c '
import http.server
class H(http.server.BaseHTTPRequestHandler):
    def do_POST(self):
        n = int(self.headers.get("Content-Length", 0))
        print("ALERTA " + self.rfile.read(n).decode(), flush=True)
        self.send_response(200); self.end_headers()
    def log_message(self, *a): pass
http.server.HTTPServer(("0.0.0.0", 8080), H).serve_forever()
' >/dev/null
# Buzón simulado para el canal de correo.
docker run -d --name "$N-mail" -p 127.0.0.1::1025 -p 127.0.0.1::8025 axllent/mailpit:v1.35 >/dev/null

hostport() { docker port "$1" "$2/tcp" | head -1 | sed 's/.*://' | tr -d '\r'; }
WEB="http://127.0.0.1:$WEBPORT/"
HOOK="http://127.0.0.1:$(hostport "$N-hook" 8080)/"
SMTP="smtp://127.0.0.1:$(hostport "$N-mail" 1025)"
MAILAPI="http://127.0.0.1:$(hostport "$N-mail" 8025)/api/v1/messages"

wait_for 30 curl -sf "$WEB" || { bad "el servicio simulado no responde"; finish PUB-03; }
wait_for 30 curl -sf "$MAILAPI" || { bad "el buzón simulado no responde"; finish PUB-03; }

alerts() { docker logs "$N-hook" 2>&1 | grep -c '^ALERTA' || true; }
alert_text() { docker logs "$N-hook" 2>&1 | grep '^ALERTA' || true; }
mails() { curl -s "$MAILAPI" | node -e 'let s="";process.stdin.on("data",d=>s+=d).on("end",()=>console.log(JSON.parse(s).total))'; }
monitor() { # monitor <estado> [VAR=valor...]: corre monitor.sh con un estado propio y sin leer ningún .env
  local state="$1"; shift
  env -i PATH="$PATH" HOME="${HOME:-/tmp}" MONITOR_ENV_FILE=/dev/null MONITOR_STATE_FILE="$WORK_DIR/$state.state" \
    MONITOR_URLS="$WEB" MONITOR_RETRIES=1 MONITOR_RETRY_WAIT=1 DISK_ALERT_PERCENT=100 "$@" bash ./monitor.sh
}

# 0. Sin canal configurado, falla en voz alta.
if monitor sin-canal >"$WORK_DIR/sincanal.log" 2>&1; then bad "sin canal debía fallar"; else ok "sin canal de aviso, monitor.sh falla"; fi
check "el mensaje dice qué falta" grep -q 'ALERT_WEBHOOK_URL' "$WORK_DIR/sincanal.log"

# 1. Webhook: todo bien, no avisa.
monitor web ALERT_WEBHOOK_URL="$HOOK" >/dev/null 2>&1 && ok "con todo bien, monitor.sh termina en 0" || bad "monitor.sh falla con todo bien"
equals "con todo bien no llega ningún aviso" 0 "$(alerts)"

# 2. Se detiene la web: llega el aviso, una sola vez.
docker stop "$N-web" >/dev/null
monitor web ALERT_WEBHOOK_URL="$HOOK" >/dev/null 2>&1
equals "al detener la web llega un aviso" 1 "$(alerts)"
check "el aviso dice que la web no responde" bash -c "docker logs '$N-hook' 2>&1 | grep -q 'no responde'"
monitor web ALERT_WEBHOOK_URL="$HOOK" >/dev/null 2>&1
equals "mientras siga caída no se repite el aviso" 1 "$(alerts)"

# 3. Vuelve la web: avisa que se recuperó.
docker start "$N-web" >/dev/null
wait_for 30 curl -sf "$WEB" || bad "la web simulada no volvió"
monitor web ALERT_WEBHOOK_URL="$HOOK" >/dev/null 2>&1
equals "al volver la web llega el aviso de recuperación" 2 "$(alerts)"
check "el aviso dice que volvió" bash -c "docker logs '$N-hook' 2>&1 | grep -q 'volvió a responder'"

# 4. Disco: con un umbral que ya se pasó, avisa; al subir el umbral, avisa la recuperación.
before="$(alerts)"
monitor disco ALERT_WEBHOOK_URL="$HOOK" DISK_ALERT_PERCENT=0 >/dev/null 2>&1
equals "con el disco sobre el umbral llega un aviso" "$((before + 1))" "$(alerts)"
check "el aviso habla del disco" bash -c "docker logs '$N-hook' 2>&1 | grep -q 'disco'"
monitor disco ALERT_WEBHOOK_URL="$HOOK" DISK_ALERT_PERCENT=0 >/dev/null 2>&1
equals "el aviso del disco no se repite" "$((before + 1))" "$(alerts)"
monitor disco ALERT_WEBHOOK_URL="$HOOK" DISK_ALERT_PERCENT=100 >/dev/null 2>&1
equals "al bajar del umbral avisa la recuperación" "$((before + 2))" "$(alerts)"

# 5. Un webhook que no responde no se da por avisado: reintenta en la siguiente corrida.
docker stop "$N-web" >/dev/null
if monitor reintento ALERT_WEBHOOK_URL="http://127.0.0.1:9/" >/dev/null 2>&1; then bad "con el canal caído debía salir con error"; else ok "si el aviso no sale, monitor.sh termina con error"; fi
before="$(alerts)"
monitor reintento ALERT_WEBHOOK_URL="$HOOK" >/dev/null 2>&1
equals "en la siguiente corrida el aviso pendiente sale" "$((before + 1))" "$(alerts)"

# 6. Canal de correo por SMTP.
docker start "$N-web" >/dev/null; wait_for 30 curl -sf "$WEB"
docker stop "$N-web" >/dev/null
MAIL_ENV=(ALERT_SMTP_URL="$SMTP" ALERT_EMAIL_FROM=aviso@publicacion.invalid ALERT_EMAIL_TO=negocio@publicacion.invalid)
monitor correo "${MAIL_ENV[@]}" >/dev/null 2>&1
equals "por correo también llega el aviso" 1 "$(mails)"
check "el correo menciona la caída" bash -c "curl -s '$MAILAPI' | grep -q 'no responde'"

finish PUB-03
