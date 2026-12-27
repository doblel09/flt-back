#!/usr/bin/env bash
# 028.9 (END-13): falla si alguna dependencia NuGet (directa o transitiva) tiene una vulnerabilidad de gravedad alta o crítica.
# `dotnet list package --vulnerable` sale con 0 aunque encuentre vulnerabilidades, así que se lee su texto.
# Uso: audit-nuget.sh            (corre dotnet list sobre Flt.slnx)
#      audit-nuget.sh salida.txt (revisa una salida ya guardada; sirve para probar este script)
set -euo pipefail

output="${1:-}"
if [ -z "$output" ]; then
  output="$(mktemp)"
  dotnet list Flt.slnx package --vulnerable --include-transitive 2>&1 | tee "$output"
fi

# Sin el texto de resultado de ningún proyecto, o con el aviso de que no se pudo consultar la base de vulnerabilidades (NU1900),
# no se sabe nada: eso también falla, para no dar por buena una auditoría que no se hizo.
if ! grep -qE 'has no vulnerable packages|has the following vulnerable packages' "$output"; then
  echo "::error::La auditoría no devolvió el resultado de ningún proyecto."
  exit 1
fi
if grep -qE 'NU1900' "$output"; then
  echo "::error::No se pudo consultar la base de vulnerabilidades de NuGet (NU1900)."
  exit 1
fi

# Las filas de paquetes empiezan con «>» y traen la gravedad en su propia columna.
if grep -E '^[[:space:]]*>[[:space:]].*[[:space:]](High|Critical)[[:space:]]' "$output"; then
  echo "::error::Hay dependencias con vulnerabilidades de gravedad alta o crítica (arriba)."
  exit 1
fi

echo "Sin vulnerabilidades altas ni críticas."
