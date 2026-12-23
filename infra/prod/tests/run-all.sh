#!/usr/bin/env bash
# Corre las tres pruebas de publicación, una tras otra. Necesita Docker encendido. Uso (desde flt-back):  bash infra/prod/tests/run-all.sh
here="$(cd "$(dirname "$0")" && pwd)"
rc=0
for t in pub01 pub02 pub03; do
  bash "$here/$t.sh" || rc=1
done
[ "$rc" -eq 0 ] && echo "PUB-01, PUB-02 y PUB-03: todo en verde." || echo "Hay pruebas de publicación con fallas."
exit "$rc"
