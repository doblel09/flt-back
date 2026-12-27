# Producción de FLT (requerimiento 018)

Abre la web al público desde el servidor propio con Cloudflare Tunnel, con respaldos que se pueden restaurar y avisos si algo se cae.

Este trabajo está probado en local con contenedores. **No se ha publicado nada**: faltan datos que no se inventan (dominio, cuenta y token de Cloudflare, destino de los avisos, servidor de copias). Ver «Lo que falta» al final.

**La publicación real se hace al final, cuando el dueño lo decida, con la aplicación completa probada en local.** Hasta entonces no se crean cuentas, no se sube ninguna imagen a GHCR ni se levanta ningún túnel.

## Qué hay aquí

| Archivo | Para qué |
| --- | --- |
| `docker-compose.yml` | API, web, PostgreSQL, Garage y `cloudflared`. Ningún servicio publica puertos en el servidor |
| `cloudflared/config.yml` | Rutas públicas del túnel (ejemplo con `${PUBLIC_DOMAIN}`): web, API y archivos. Nada más |
| `.env.prod.example` | Variables de producción, sin secretos. Se copia a `.env.prod` en el servidor |
| `backup.sh` | Respaldo de la base y de los archivos, con retención y manifiesto con sumas |
| `restore.sh` | Restaura un respaldo en un servidor vacío y lo comprueba contra el manifiesto |
| `monitor.sh` | Avisa si la web no responde o el disco pasa del límite (80 % por omisión) |
| `tests/` | Pruebas PUB-01, PUB-02 y PUB-03 con contenedores propios |

## Cómo se protege lo privado (PUB-01)

- Ninguna pieza abre puertos en el servidor. El túnel es una conexión **saliente** de `cloudflared` hacia Cloudflare.
- Dos redes: `edge` (con salida a internet: web, API y túnel) y `data` (interna, sin salida: PostgreSQL, Garage, la API y el túnel). PostgreSQL y Garage viven solo en `data`.
- El túnel solo enruta tres nombres: `<dominio>` (web), `api.<dominio>` (API) y `archivos.<dominio>` (los enlaces temporales de las fotos en Garage). La administración de Garage (3903) y PostgreSQL (5432) no están en ninguna ruta, y lo demás responde 404.
- La API acepta `CF-Connecting-IP` solo de la red `edge` (`RateLimits__TrustedProxies__0`, tomada de `EDGE_SUBNET`).

## Puesta en marcha (cuando existan el dominio y la cuenta de Cloudflare)

1. Antes de publicar, corren **todos** los E2E del frontend (`docs/correr-en-local.md`, sección 8) y las pruebas de esta carpeta. Si algo falla, no se publica.
2. En el servidor, con Docker: copia esta carpeta (o el repositorio del backend), luego `cp .env.prod.example .env.prod` y llena cada valor:
   - `PUBLIC_DOMAIN` sin `https://`; `API_IMAGE` y `WEB_IMAGE` con las imágenes publicadas en GHCR (la web se compila con `NEXT_PUBLIC_API_URL=https://api.<dominio>`).
   - Secretos al azar y válidos (reglas en `docs/correr-en-local.md`, sección 2). Correo con un proveedor real.
3. En Cloudflare, crea el túnel y copia su token a `TUNNEL_TOKEN`. Registra las tres rutas de `cloudflared/config.yml` en el panel del túnel.
4. Levanta todo: `docker compose --env-file .env.prod -f docker-compose.yml up -d --wait`.
5. Programa respaldo y vigilancia (cron del servidor, desde esta carpeta):

   ```cron
   0 3 * * *    cd /ruta/infra/prod && bash backup.sh  >> backup.log 2>&1
   */5 * * * *  cd /ruta/infra/prod && bash monitor.sh >> monitor.log 2>&1
   ```

6. Revisa una vez a mano: abre la web, `https://api.<dominio>/v1/health`, y comprueba que desde internet `<dominio>:5432` no responde.

## Respaldo y restauración (PUB-02)

- `bash backup.sh` crea `backups/backup-AAAAMMDD-HHMMSS/` con `db.dump` (PostgreSQL, todos los schemas), `files.tar` (los objetos de Garage) y `manifest.txt` (sumas SHA-256 y conteos de órdenes, facturas, clientes y fotos).
- `BACKUP_KEEP_DAYS` (14 por omisión) borra las copias más viejas.
- La copia fuera del servidor se activa con `BACKUP_REMOTE_DEST` (rsync). Sin él, el script avisa que la copia solo está en el mismo servidor: **una copia que vive en el servidor que se pierde no sirve**.
- Restaurar en un servidor vacío: instala Docker, copia esta carpeta, usa el mismo `.env.prod` (las mismas llaves de Garage y la misma contraseña de PostgreSQL) y ejecuta `bash restore.sh backups/backup-...`. Comprueba la integridad de la copia, restaura base y archivos y compara contra el manifiesto. Después se levanta el resto con `docker compose ... up -d --wait`.
- `restore.sh` no toca una base que ya tenga tablas; para reemplazarla, `RESTORE_FORCE=1`.
- Prueba un respaldo real en otra máquina de vez en cuando: un respaldo sin restaurar es solo una esperanza.

## Avisos (PUB-03)

`monitor.sh` revisa las direcciones de `MONITOR_URLS` (por omisión la web y `/v1/health` del `PUBLIC_DOMAIN`) y el disco de `DISK_PATH`. Avisa **solo cuando cambia el estado** (cayó, se recuperó), no cada 5 minutos. Si un aviso no sale, no lo da por enviado y lo reintenta en la siguiente corrida (termina con código 1).

Hace falta un canal; sin ninguno, falla en voz alta (código 2):

- `ALERT_WEBHOOK_URL`: recibe `{"text": "..."}`.
- Correo por SMTP: `ALERT_SMTP_URL` (por ejemplo `smtp://servidor:587`), `ALERT_EMAIL_FROM`, `ALERT_EMAIL_TO` y, si el servidor lo pide, `ALERT_SMTP_USER` y `ALERT_SMTP_PASSWORD`.

El monitor debe correr **fuera** de lo que vigila (otra máquina, o al menos otro proceso del servidor): si se cae el servidor entero, no avisa.

## Pruebas

Necesitan Docker encendido. Usan nombres de proyecto y puertos propios (no tocan los puertos 3000, 5080 ni 5432 del compose de trabajo ni sus datos) y al terminar bajan solo lo que levantaron.

```bash
# desde flt-back
bash infra/prod/tests/run-all.sh        # las tres
bash infra/prod/tests/pub01.sh          # o una sola: pub01, pub02, pub03
```

Desde la carpeta local: `node scripts/test-req.mjs 018 --infra`. Usan la imagen `flt-api:local` y la de la web del E2E (`flt-front-e2e-web:latest`); si faltan, las construyen. Se pueden cambiar con `TEST_API_IMAGE` y `TEST_WEB_IMAGE`.

| Prueba | Qué comprueba |
| --- | --- |
| `pub01.sh` | Ningún servicio publica puertos; PostgreSQL y Garage solo en la red interna; el túnel no enruta 5432 ni 3903; con el compose de producción arriba, la API y la web responden por la red del túnel y PostgreSQL no se ve desde fuera |
| `pub02.sh` | Con datos ficticios (órdenes, facturas y fotos): respalda, rechaza una copia dañada, apaga todo, restaura en un servidor vacío y comprueba que lo restaurado es igual y que la API arranca sobre ello |
| `pub03.sh` | Con una web simulada que se detiene: llega el aviso una sola vez, otro al recuperarse, igual para el disco; sin canal falla; si el aviso no sale se reintenta; por webhook y por correo |

`cloudflared` no se levanta en las pruebas (necesita una cuenta de Cloudflare): lo que sale de verdad por el túnel solo se confirma con la revisión manual del paso 6.

## Lo que falta

- **Dominio** en Cloudflare, y con él `PUBLIC_DOMAIN`, la cuenta y el `TUNNEL_TOKEN`.
- **Destino de los avisos** (`ALERT_*`): quién los recibe y por qué canal.
- **Copia fuera del servidor** (`BACKUP_REMOTE_DEST`): dónde se guarda.
- **Imagen de la web en GHCR**: el CI de `flt-front` hoy no la publica (solo prueba y compila); hace falta un trabajo de publicación con `NEXT_PUBLIC_API_URL` del dominio real.
- **Servidor**: sistema, usuario y cron donde correrá esto.
