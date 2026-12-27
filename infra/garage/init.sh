#!/bin/sh
# Prepara Garage para la API: un nodo, una llave y un bucket. Se puede correr más de una vez.
# Entorno: GARAGE_ADMIN_URL, GARAGE_ADMIN_TOKEN, STORAGE_ACCESS_KEY (GK + 24 hex), STORAGE_SECRET_KEY (64 hex), STORAGE_BUCKET.
set -eu

api="$GARAGE_ADMIN_URL/v2"
auth="Authorization: Bearer $GARAGE_ADMIN_TOKEN"
json="Content-Type: application/json"

post() { curl -sS -X POST -H "$auth" -H "$json" "$api/$1" -d "$2"; }

echo "Esperando a Garage..."
i=0
until curl -sf -H "$auth" "$api/GetClusterStatus" >/dev/null 2>&1; do
  i=$((i + 1)); [ "$i" -gt 60 ] && { echo "Garage no responde."; exit 1; }
  sleep 1
done

# Un solo nodo: si todavía no tiene función, se le asigna una y se aplica el diseño.
if curl -sS -H "$auth" "$api/GetClusterStatus" | grep -q '"layoutVersion": 0'; then
  node=$(curl -sS -H "$auth" "$api/GetClusterStatus" | grep -m1 '"id"' | sed 's/.*"id": "\([^"]*\)".*/\1/')
  post UpdateClusterLayout "{\"roles\":[{\"id\":\"$node\",\"zone\":\"dc1\",\"capacity\":1073741824,\"tags\":[]}]}" >/dev/null
  post ApplyClusterLayout '{"version":1}' >/dev/null
fi

# La llave y el bucket: si ya existen, Garage contesta 409 y se sigue.
post ImportKey "{\"accessKeyId\":\"$STORAGE_ACCESS_KEY\",\"secretAccessKey\":\"$STORAGE_SECRET_KEY\",\"name\":\"flt-api\"}" >/dev/null || true
post CreateBucket "{\"globalAlias\":\"$STORAGE_BUCKET\"}" >/dev/null || true
bucket=$(curl -sS -H "$auth" "$api/GetBucketInfo?globalAlias=$STORAGE_BUCKET" | grep -m1 '"id"' | sed 's/.*"id": "\([^"]*\)".*/\1/')
post AllowBucketKey "{\"bucketId\":\"$bucket\",\"accessKeyId\":\"$STORAGE_ACCESS_KEY\",\"permissions\":{\"read\":true,\"write\":true,\"owner\":true}}" >/dev/null
echo "Garage listo: bucket $STORAGE_BUCKET."
