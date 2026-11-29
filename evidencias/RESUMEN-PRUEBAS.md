# Resumen de pruebas no funcionales (29-11-2026, plan B1)

Ejecutadas sobre el piloto publicado en Azure (https://enami-jhoel-gygah4fhd7dqfsfn.brazilsouth-01.azurewebsites.net).
Flujo de GitHub «Pruebas de seguridad y carga», ejecución #2 (commit 9c5ab1d): https://github.com/jhoelAG/EnamiEvaluacion/actions/runs/46320533161

## RNF-04 Rendimiento y RNF-07 Escalabilidad · prueba de carga k6 (`resultado-carga-k6.zip`)

| Medida | Resultado | Meta (SLA) | Cumple |
|---|---|---|---|
| Usuarios simultáneos | 72 (11 oficinas) durante 2 minutos | — | — |
| Peticiones atendidas | 7.792 (64,6 por segundo) | — | — |
| Errores | 0 % (0 de 7.792) | menos de 1 % | Sí |
| Tiempo de respuesta, mediana | 0,17 s | — | — |
| Tiempo de respuesta, percentil 95 | 1,38 s | menos de 2 s | Sí |
| Tiempo de respuesta, máximo | 2,15 s | — | — |
| Verificaciones (salud e ingreso responden 200) | 100 % (7.792 de 7.792) | 100 % | Sí |

## RNF-03 Seguridad · OWASP ZAP, escaneo base pasivo (`informe-owasp-zap.zip`)

25 direcciones revisadas. **Sin alertas de riesgo alto.**

| Riesgo | Alerta | Tratamiento |
|---|---|---|
| Medio | CSP con directivas abiertas (sin `default-src`) | Corregido: política completa con `default-src 'self'` |
| Medio | CSP con `unsafe-inline` en scripts y estilos | Riesgo aceptado: Blazor escribe el mapa de módulos y estilos en línea; se mitiga con el resto de la política, las vistas codificadas de Razor y las demás defensas |
| Bajo | Error 500 al enviar el ingreso sin token antifalsificación | Corregido: ahora vuelve a la pantalla de ingreso con un aviso |
| Bajo | Falta HSTS en esa respuesta 500 | Corregido junto con lo anterior (la respuesta ya no es un error) |
| Bajo | Cookie antifalsificación sin la marca Secure | Corregido: solo viaja por HTTPS |
| Bajo | Cookies ARRAffinity de Azure sin SameSite / con SameSite=None | Corregido: afinidad de sesión de Azure desactivada (una sola instancia) |
| Bajo | Faltan encabezados Cross-Origin-*-Policy | Riesgo aceptado: el sitio no se incrusta ni comparte recursos con otros orígenes; `frame-ancestors 'none'` ya lo impide |
| Informativo | El correo aparecía en la dirección tras un ingreso fallido | Corregido: ya no se devuelve en la dirección |
| Informativo | Contenido almacenable en caché, comentarios en JS del framework, etc. | Sin acción: propios de Blazor y de los archivos estáticos |

## RNF-10 Respaldo y recuperación · simulacro de restauración (`simulacro-restauracion-20261129-1940.txt`)

Restauración a un punto en el tiempo de Azure SQL en una copia: **6 min 10 s** (meta RTO: 4 horas hábiles). Copia en línea y eliminada al terminar.
