using Enami.Dominio.Servicios;

namespace Enami.Web.Servicios;

/// <summary>
/// RF-22 (HU-14): cada 30 minutos, de lunes a viernes entre 08:30 y 17:30, revisa las aprobaciones pendientes con el plazo
/// vencido y envía a BOT-03 los recordatorios y escalamientos. Cada aviso se envía una sola vez (queda en la auditoría).
/// </summary>
public class RevisionPlazosAprobacion(IServiceScopeFactory scopes, ILogger<RevisionPlazosAprobacion> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        using var reloj = new PeriodicTimer(TimeSpan.FromMinutes(30));
        while (await reloj.WaitForNextTickAsync(ct))
        {
            var ahora = DateTime.Now;
            if (!ServicioIndicadores.EsHabil(ahora) || ahora.TimeOfDay < new TimeSpan(8, 30, 0) || ahora.TimeOfDay > new TimeSpan(17, 30, 0))
                continue;
            try
            {
                using var scope = scopes.CreateScope();
                var plazos = scope.ServiceProvider.GetRequiredService<ServicioPlazos>();
                var notificador = scope.ServiceProvider.GetRequiredService<INotificadorFlujos>();
                foreach (var aviso in plazos.Revisar(ahora))
                {
                    var problema = await notificador.EnviarAsync(aviso, ct);
                    if (problema is null)
                        log.LogInformation("Plazos: {Tipo} de {Nro} enviado a {Correo}.", aviso.Tipo, aviso.NroEvaluacion, aviso.Aprobador?.Correo);
                    else
                        log.LogWarning("Plazos: {Tipo} de {Nro}: {Problema}", aviso.Tipo, aviso.NroEvaluacion, problema);
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { return; }
            catch (Exception ex)
            {
                log.LogWarning("Plazos: no se pudo revisar las aprobaciones pendientes: {Mensaje}", ex.Message);
            }
        }
    }
}
