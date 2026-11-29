# Análisis propio con Power BI o Excel

El tablero de gestión responde las preguntas frecuentes. Para cualquier otra pregunta hay dos caminos, sin cambiar el sistema y sin tocar los datos.

## 1. Exportar a Excel (lo más simple)

En **Tablero de gestión → Exportar a Excel** se descarga un libro con lo que se ve en pantalla (período, oficina, instrumento e ingeniero elegidos).
Trae una hoja por análisis: *Resumen, Evaluaciones, Por mes y oficina, En curso, Por ingeniero, Montos, Causales de rechazo* y *Demora por nivel*.
Cada hoja tiene filtros y se puede usar con tablas dinámicas. La descarga queda registrada en la auditoría.

## 2. Conectar Power BI o Excel a las vistas de solo lectura

La aplicación mantiene cuatro vistas en el esquema `reportes` de la base `EnamiEvaluacion`:

| Vista | Una fila por | Columnas principales |
|---|---|---|
| `reportes.vw_evaluaciones` | evaluación | ingreso, mes, estado, dictamen, monto, plazo, instrumento, oficina, comuna, tipo de productor, ingeniero, causal, veces observada, VAN del último cálculo |
| `reportes.vw_aprobaciones` | decisión de un aprobador | nivel, aprobador, fecha de asignación y de decisión, decisión, día de la semana, horas corridas |
| `reportes.vw_mercado` | valor diario | fecha, variable (dólar, cobre…), valor y fuente |
| `reportes.vw_resultados` | cálculo guardado | evaluación, fecha, VAN, versión de la plantilla, instrumento |

Las vistas **no incluyen** contraseñas, RUT, correos ni teléfonos.

### Pasos (administrador, una vez)

1. Crear el usuario lector con `scripts/powerbi-lector.sql` (instrucciones dentro del archivo). La clave la escribe el administrador; no se guarda en el repositorio.
2. Permitir la IP de quien analizará en el firewall del servidor SQL (cambie el nombre de la regla y la IP):

   ```bash
   az sql server firewall-rule create -g rg-enami-jhoel -s sql-enami-jhoel -n analista-oficina \
     --start-ip-address <IP> --end-ip-address <IP>
   ```

### Pasos (analista)

- **Power BI Desktop** (gratis, Windows): *Obtener datos → Azure SQL Database* → servidor `sql-enami-jhoel.database.windows.net`, base `EnamiEvaluacion` → *Base de datos* con el usuario `lector_reportes` → elegir las vistas `reportes.*`.
- **Excel** (Microsoft 365, Windows o Mac): *Datos → Obtener datos → Desde base de datos → SQL Server* con los mismos datos.

Ejemplos de preguntas que el tablero no trae y se responden aquí: monto aprobado por comuna, aprobación según el nivel de cumplimiento del productor, tiempo de decisión por día de la semana, VAN promedio de aprobadas frente a rechazadas.

> La base es sin servidor con pausa automática: la primera consulta del día puede tardar hasta un minuto mientras se reanuda.
