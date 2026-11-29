#!/bin/bash
# Simulacro de restauración de la base (RNF-10, SLA-05): restaura una copia de la base a un punto en el tiempo, verifica que
# quede en línea, mide cuánto demoró y elimina la copia. No toca la base de producción del piloto.
# Uso:  bash scripts/simulacro-restauracion.sh [minutos atrás]   (por defecto, el estado de hace 60 minutos)
# Costo: la copia existe solo unos minutos en el mismo nivel de la base (centavos de dólar del crédito de Azure for Students).
# El resultado queda en evidencias/simulacro-restauracion-AAAAMMDD-HHMM.txt para el informe.
set -euo pipefail
RG=rg-enami-jhoel
MIN="${1:-60}"
SERVIDOR=$(az sql server list -g $RG --query "[0].name" -o tsv)
BASE=$(az sql db list -g $RG -s "$SERVIDOR" --query "[?name!='master'] | [0].name" -o tsv)
COPIA="$BASE-simulacro"
PUNTO=$(python3 -c "import datetime as d;print((d.datetime.utcnow()-d.timedelta(minutes=$MIN)).strftime('%Y-%m-%dT%H:%M:%SZ'))")
mkdir -p evidencias
SALIDA="evidencias/simulacro-restauracion-$(date +%Y%m%d-%H%M).txt"
{
  echo "Simulacro de restauración (RNF-10 / SLA-05)"
  echo "Servidor: $SERVIDOR  Base: $BASE  Copia: $COPIA"
  echo "Punto restaurado (UTC): $PUNTO"
  echo "Más antiguo disponible: $(az sql db show -g $RG -s "$SERVIDOR" -n "$BASE" --query earliestRestoreDate -o tsv)"
  INICIO=$(date +%s); echo "Inicio: $(date '+%d-%m-%Y %H:%M:%S')"
  az sql db restore -g $RG -s "$SERVIDOR" -n "$BASE" --dest-name "$COPIA" --time "$PUNTO" -o none
  FIN=$(date +%s); echo "Fin:    $(date '+%d-%m-%Y %H:%M:%S')"
  echo "Estado de la copia: $(az sql db show -g $RG -s "$SERVIDOR" -n "$COPIA" --query status -o tsv)"
  echo "Duración de la restauración: $(( (FIN-INICIO)/60 )) min $(( (FIN-INICIO)%60 )) s  (meta RTO: 4 horas hábiles)"
  echo "Pérdida de datos máxima: los cambios posteriores al punto restaurado (meta RPO: 24 horas)"
} | tee "$SALIDA"
az sql db delete -g $RG -s "$SERVIDOR" -n "$COPIA" --yes -o none && echo "Copia eliminada." | tee -a "$SALIDA"
echo "Evidencia guardada en $SALIDA"
