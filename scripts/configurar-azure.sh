#!/bin/bash
# Deja la configuración de Azure que el informe declara (SLA-02 y RNF-02), sin crear recursos nuevos.
# Uso (desde la carpeta del proyecto, con «az login» hecho):  bash scripts/configurar-azure.sh
#  1. Muestra el plan de App Service y el nivel de la base (para revisar costos y el informe).
#  2. Activa en la web y en la API: Always On (evita el arranque en frío), solo HTTPS, TLS 1.2 mínimo y la
#     comprobación de estado (Health check) sobre /health/live, que alimenta la métrica de disponibilidad.
#  3. Copia a la API la leyenda del dictamen de la web (el PDF que BOT-03 envía al productor lleva el mismo pie).
#  4. Exige TLS 1.2 mínimo en el servidor de Azure SQL.
# Always On y Health check requieren el plan B1 o superior; con el plan gratuito F1 el script lo avisa y sigue.
set -uo pipefail
RG=rg-enami-jhoel
APPS="enami-jhoel enami-jhoel-api"

echo "== 1/4 Plan y base de datos =="
PLAN_ID=$(az webapp show -g $RG -n enami-jhoel --query appServicePlanId -o tsv)
az appservice plan show --ids "$PLAN_ID" --query "{plan:name, nivel:sku.tier, tamano:sku.name, region:location}" -o table
SERVIDOR=$(az sql server list -g $RG --query "[0].name" -o tsv)
az sql db list -g $RG -s "$SERVIDOR" --query "[?name!='master'].{base:name, nivel:sku.tier, sku:sku.name, maxGB:maxSizeBytes}" -o table

echo "== 2/4 Web y API =="
for app in $APPS; do
  az webapp config set -g $RG -n $app --always-on true --min-tls-version 1.2 --http20-enabled true \
     --generic-configurations '{"healthCheckPath": "/health/live"}' -o none \
    && echo "$app: Always On, TLS 1.2 y Health check en /health/live" \
    || echo "$app: no se pudo activar Always On o Health check (¿plan F1?). Cambie el plan a B1 y vuelva a ejecutar."
  az webapp update -g $RG -n $app --https-only true -o none && echo "$app: solo HTTPS"
done

echo "== 3/4 Leyenda del dictamen en la API =="
LEYENDA=$(az webapp config appsettings list -g $RG -n enami-jhoel --query "[?name=='Dictamen__Leyenda'].value" -o tsv)
if [ -n "$LEYENDA" ]; then
  az webapp config appsettings set -g $RG -n enami-jhoel-api --settings "Dictamen__Leyenda=$LEYENDA" -o none && echo "Leyenda copiada: $LEYENDA"
else
  echo "La web no tiene Dictamen__Leyenda; no se copia nada."
fi

echo "== Credenciales del Banco Central en la web =="
# «Fecha del dólar» de la evaluación consulta el dólar observado al Banco Central desde la web: si la web no tiene las
# credenciales, se copian desde la API (donde las dejó crear-bot01.sh). No se muestran en pantalla.
for clave in Mercado__UsuarioBancoCentral Mercado__ClaveBancoCentral; do
  EN_WEB=$(az webapp config appsettings list -g $RG -n enami-jhoel --query "[?name=='$clave'].value" -o tsv)
  if [ -z "$EN_WEB" ]; then
    VALOR=$(az webapp config appsettings list -g $RG -n enami-jhoel-api --query "[?name=='$clave'].value" -o tsv)
    if [ -n "$VALOR" ]; then
      az webapp config appsettings set -g $RG -n enami-jhoel --settings "$clave=$VALOR" -o none && echo "$clave copiada a la web"
    else
      echo "$clave no está en la API: ejecute primero «bash logicapps/crear-bot01.sh credenciales»."
    fi
  else
    echo "$clave: la web ya la tiene"
  fi
done

echo "== Clave de la API de los robots =="
CLAVE=$(az webapp config appsettings list -g $RG -n enami-jhoel-api --query "[?name=='ClaveApiRobots'].value" -o tsv)
if [ -z "$CLAVE" ] || [ "$CLAVE" = "cambiar-esta-clave" ] || [ ${#CLAVE} -lt 24 ]; then
  echo "ATENCIÓN: la clave de la API es la de ejemplo o es corta. Pídale a Claude el comando para cambiarla."
else
  echo "Clave de la API: propia y de ${#CLAVE} caracteres (no se muestra)."
fi

echo "== 4/4 Azure SQL =="
az sql server update -g $RG -n "$SERVIDOR" --minimal-tls-version 1.2 -o none && echo "$SERVIDOR: TLS 1.2 mínimo"
echo "Listo."
