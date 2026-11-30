# Resumen de pruebas no funcionales (29-11-2026, plan B1)

Ejecutadas sobre el piloto publicado en Azure (https://enami-jhoel-gygah4fhd7dqfsfn.brazilsouth-01.azurewebsites.net)
con el flujo de GitHub «Pruebas de seguridad y carga»:

- Ejecución #2 (antes de las correcciones): https://github.com/jhoelAG/EnamiEvaluacion/actions/runs/46320533161
- Ejecución #3 (después de las correcciones, la vigente): https://github.com/jhoelAG/EnamiEvaluacion/actions/runs/46323864128

Los archivos `informe-owasp-zap.zip` y `resultado-carga-k6.zip` de esta carpeta corresponden a la ejecución #3.

## RNF-04 Rendimiento y RNF-07 Escalabilidad · prueba de carga k6

72 usuarios simultáneos (los de las 11 oficinas) durante 2 minutos, sobre la pantalla de ingreso y el punto de salud.

| Medida | Ejecución #2 | Ejecución #3 (vigente) | Meta (SLA) | Cumple |
|---|---|---|---|---|
| Peticiones atendidas | 7.792 (64,6/s) | 9.622 (79,8/s) | — | — |
| Errores | 0 % | 0 % | menos de 1 % | Sí |
| Tiempo de respuesta, mediana | 0,17 s | 0,14 s | — | — |
| Tiempo de respuesta, percentil 95 | 1,38 s | 0,37 s | menos de 2 s | Sí |
| Tiempo de respuesta, máximo | 2,15 s | 1,29 s | — | — |
| Verificaciones (salud e ingreso responden 200) | 100 % | 100 % | 100 % | Sí |

En la ejecución #2 la aplicación acababa de reiniciarse al pasar a B1; en la #3 ya estaba en régimen.

## RNF-03 Seguridad · OWASP ZAP, escaneo base pasivo

Sin alertas de riesgo alto en ninguna ejecución.

| Riesgo | Alerta | Ejecución #2 | Ejecución #3 | Tratamiento |
|---|---|---|---|---|
| Medio | CSP con directivas abiertas (sin `default-src`) | Sí | **No** | Corregido: política completa con `default-src 'self'` |
| Medio | CSP con `unsafe-inline` en scripts y estilos | Sí | Sí | Riesgo aceptado: Blazor escribe el mapa de módulos y estilos en línea; lo mitigan el resto de la política, la codificación automática de Razor y las demás defensas |
| Bajo | Error 500 al enviar el ingreso sin token antifalsificación | Sí | **No** | Corregido: vuelve a la pantalla de ingreso con un aviso |
| Bajo | Falta HSTS en esa respuesta de error | Sí | **No** | Corregido junto con lo anterior |
| Bajo | Cookie antifalsificación sin la marca Secure | Sí | **No** | Corregido: solo viaja por HTTPS |
| Bajo | Cookies ARRAffinity de Azure sin SameSite o con SameSite=None | Sí | **No** | Corregido: afinidad de sesión de Azure desactivada (una sola instancia) |
| Bajo | Faltan encabezados Cross-Origin-*-Policy | Sí | Sí | Riesgo aceptado: el sitio no comparte recursos con otros orígenes y `frame-ancestors 'none'` impide incrustarlo |
| Informativo | El correo aparecía en la dirección tras un ingreso fallido | Sí | **No** | Corregido: ya no se devuelve en la dirección |
| Informativo | Contenido almacenable en caché, comentarios en JS del framework, etc. | Sí | Sí | Sin acción: propios de Blazor y de los archivos estáticos |

Resultado: de 3 alertas medias y 7 bajas se pasó a 2 medias y 3 bajas, todas de riesgo aceptado y justificado.

## RNF-10 Respaldo y recuperación · simulacro de restauración (`simulacro-restauracion-20261129-1940.txt`)

Restauración a un punto en el tiempo de Azure SQL en una copia: **6 min 10 s** (meta RTO: 4 horas hábiles). Copia en línea y eliminada al terminar.
