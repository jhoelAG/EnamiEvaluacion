#!/bin/bash
# Disponibilidad medida (SLA-02, RNF-02) a partir de la comprobación de estado de App Service sobre /health/live.
# Uso:  bash scripts/disponibilidad.sh [días]   (por defecto los últimos 7 días)
# La métrica HealthCheckStatus vale 100 cuando la aplicación responde y 0 cuando no; su promedio por hora es el % disponible.
# Se informa el total y el de la ventana hábil del SLA (lunes a viernes de 08:30 a 17:30, hora de Chile).
set -euo pipefail
RG=rg-enami-jhoel
DIAS="${1:-7}"
DESDE=$(python3 -c "import datetime as d;print((d.datetime.utcnow()-d.timedelta(days=$DIAS)).strftime('%Y-%m-%dT%H:00:00Z'))")
for app in enami-jhoel enami-jhoel-api; do
  ID=$(az webapp show -g $RG -n $app --query id -o tsv)
  az monitor metrics list --resource "$ID" --metric HealthCheckStatus --interval PT1H --aggregation Average \
     --start-time "$DESDE" -o json > /tmp/disponibilidad-$app.json
  python3 - "$app" "/tmp/disponibilidad-$app.json" <<'PY'
import json, sys, datetime as d
from zoneinfo import ZoneInfo
app, ruta = sys.argv[1], sys.argv[2]
puntos = [p for p in json.load(open(ruta))["value"][0]["timeseries"][0]["data"] if p.get("average") is not None] \
         if json.load(open(ruta))["value"][0]["timeseries"] else []
if not puntos:
    print(f"{app}: sin datos (active Health check con scripts/configurar-azure.sh y espere una hora)."); sys.exit()
chile = ZoneInfo("America/Santiago")
def habil(p):
    t = d.datetime.fromisoformat(p["timeStamp"].replace("Z", "+00:00")).astimezone(chile)
    return t.weekday() < 5 and d.time(8, 30) <= t.time() < d.time(17, 30)
tot = sum(p["average"] for p in puntos) / len(puntos)
hab = [p["average"] for p in puntos if habil(p)]
print(f"{app}: disponibilidad {tot:.2f} % en {len(puntos)} horas medidas; ventana hábil "
      + (f"{sum(hab)/len(hab):.2f} % en {len(hab)} horas" if hab else "sin horas hábiles en el período")
      + f" (meta SLA-02: 99,0 %)")
PY
done
