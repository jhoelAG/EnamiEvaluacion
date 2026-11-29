using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Enami.Dominio.Modelo;
using Enami.Dominio.Persistencia;
using Enami.Dominio.Servicios;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Enami.Datos;

/// <summary>Sección «Flujos» de la configuración (variables de entorno Flujos__… en Azure).</summary>
public class OpcionesFlujos
{
    /// <summary>
    /// URL del desencadenador «Cuando se recibe una solicitud HTTP» de la Logic App de aprobación (BOT-03).
    /// Vacía = sin flujo: la aprobación se hace solo dentro de la aplicación.
    /// </summary>
    public string? UrlAprobacion { get; set; }
    /// <summary>Dirección pública de la aplicación web, para el enlace del correo (https://enami-web-….azurewebsites.net).</summary>
    public string? UrlWeb { get; set; }
    /// <summary>Dirección pública de la API, donde el flujo registra la decisión (https://enami-api-….azurewebsites.net).</summary>
    public string? UrlApi { get; set; }
    /// <summary>
    /// Clave secreta con que se firman los correos de aprobación (variable Flujos__ClaveFirma, la misma en la web y en la API).
    /// La API solo registra una decisión por correo con el código firmado de esa aprobación.
    /// </summary>
    public string? ClaveFirma { get; set; }

    /// <summary>
    /// Si es verdadero (por defecto), el aviso DICTAMEN lleva el PDF del dictamen para que BOT-03 lo envíe al correo del productor
    /// (RF-24). En el piloto el flujo redirige todos los correos a la casilla de pruebas (parámetro correoPruebas de la Logic App).
    /// </summary>
    public bool EnviarDictamenProductor { get; set; } = true;

    /// <summary>
    /// Falso (por defecto): el correo solo avisa y la decisión se toma en la aplicación, con sesión iniciada. Así se evita que
    /// un escáner de enlaces del correo (por ejemplo, Safe Links de Microsoft Defender), un reenvío o un clic accidental apruebe
    /// un crédito. La API rechaza las decisiones por correo mientras esté en falso (variable Flujos__DecisionPorCorreo).
    /// </summary>
    public bool DecisionPorCorreo { get; set; }

    /// <summary>Con el flujo configurado, la clave de firma es obligatoria fuera de desarrollo.</summary>
    public bool FaltaClaveFirma => !string.IsNullOrWhiteSpace(UrlAprobacion) && string.IsNullOrWhiteSpace(ClaveFirma);
}

/// <summary>Envía los avisos de aprobación a la Logic App con un POST JSON. El flujo responde 202 y continúa por su cuenta.</summary>
public class NotificadorFlujosHttp(HttpClient http, IOptions<OpcionesFlujos> opciones, IAlmacen db, ServicioDictamen dictamenes,
                                   ILogger<NotificadorFlujosHttp> log) : INotificadorFlujos
{
    public async Task<string?> EnviarAsync(EventoFlujo evento, CancellationToken ct = default)
    {
        var o = opciones.Value;
        if (string.IsNullOrWhiteSpace(o.UrlAprobacion))
            return "El flujo de aprobación (BOT-03) no está configurado: el aprobador verá la evaluación en su bandeja de la aplicación.";
        var e = evento with
        {
            UrlEvaluacion = string.IsNullOrWhiteSpace(o.UrlWeb) ? null : $"{o.UrlWeb.TrimEnd('/')}/evaluaciones/{evento.IdEvaluacion}",
            UrlDecision = string.IsNullOrWhiteSpace(o.UrlApi) ? null : $"{o.UrlApi.TrimEnd('/')}/api/evaluaciones/{evento.IdEvaluacion}/decision",
        };
        try
        {
            using var espera = CancellationTokenSource.CreateLinkedTokenSource(ct);
            espera.CancelAfter(TimeSpan.FromSeconds(20));
            // Se envía el JSON completo con su largo (Content-Length): el desencadenador HTTP de Logic Apps
            // recibe vacío un cuerpo enviado en trozos (Transfer-Encoding: chunked), como el de PostAsJsonAsync.
            // RF-24 (BOT-04): el dictamen en PDF viaja con el aviso para que el flujo lo adjunte al correo del productor
            if (e.Tipo == "DICTAMEN" && o.EnviarDictamenProductor && e.CorreoProductor is not null)
            {
                try
                {
                    if (dictamenes.GenerarParaEnvio(e.IdEvaluacion) is { } pdf)
                        e = e with { Adjunto = new AdjuntoFlujo(pdf.Archivo, Convert.ToBase64String(pdf.Contenido)) };
                }
                catch (Exception ex) when (ex is ErrorNegocio or InvalidOperationException)
                {
                    log.LogWarning("Dictamen de la evaluación {Id}: no se pudo generar el PDF para el productor: {Mensaje}", e.IdEvaluacion, ex.Message);
                }
            }
            var cuerpo = JsonSerializer.SerializeToNode(e, JsonSerializerOptions.Web)!.AsObject();
            if (e.Tipo == "APROBACION_PENDIENTE" && e.Aprobador is not null && !string.IsNullOrWhiteSpace(o.ClaveFirma))
            {
                // código firmado de la aprobación pendiente: el flujo lo devuelve junto con la decisión
                var pendiente = db.Tabla<Aprobacion>().Where(a => a.IdSolicitud == e.IdEvaluacion && a.FechaDecision == null)
                    .OrderByDescending(a => a.Id).FirstOrDefault();
                if (pendiente is not null)
                    cuerpo["tokenDecision"] = FirmaDecision.Generar(o.ClaveFirma, pendiente.Id, e.IdEvaluacion, e.Aprobador.Correo);
            }
            using var contenido = new StringContent(cuerpo.ToJsonString(), Encoding.UTF8, "application/json");
            using var r = await http.PostAsync(o.UrlAprobacion, contenido, espera.Token);
            if (r.IsSuccessStatusCode) return null;
            log.LogWarning("Flujo de aprobación: respondió {Codigo} al aviso {Tipo} de la evaluación {Id}.", (int)r.StatusCode, e.Tipo, e.IdEvaluacion);
            return $"El flujo de aprobación respondió {(int)r.StatusCode}; el aprobador igual la ve en su bandeja de la aplicación.";
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            log.LogWarning("Flujo de aprobación: no se pudo enviar el aviso {Tipo} de la evaluación {Id}: {Mensaje}", e.Tipo, e.IdEvaluacion, ex.Message);
            return "No se pudo avisar al flujo de aprobación; el aprobador igual la ve en su bandeja de la aplicación.";
        }
    }
}
