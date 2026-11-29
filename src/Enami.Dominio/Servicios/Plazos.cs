using Enami.Dominio.Modelo;
using Enami.Dominio.Persistencia;

namespace Enami.Dominio.Servicios;

/// <summary>Plazos de la aprobación (sección «Plazos» de la configuración), en horas hábiles desde que la evaluación llega al aprobador.</summary>
public class OpcionesPlazos
{
    /// <summary>Si es falso no se envían recordatorios ni escalamientos.</summary>
    public bool Activo { get; set; } = true;
    /// <summary>Horas hábiles sin decisión para recordar al aprobador (por defecto 2 jornadas de 9 horas).</summary>
    public double HorasRecordatorio { get; set; } = 18;
    /// <summary>Horas hábiles sin decisión para escalar al nivel superior (por defecto 3 jornadas).</summary>
    public double HorasEscalamiento { get; set; } = 27;
}

/// <summary>Una aprobación pendiente con su atraso, para mostrarla en la aplicación.</summary>
public record EstadoPlazo(long IdAprobacion, double HorasPendiente, bool Recordatorio, bool Escalada, OpcionesPlazos Plazos)
{
    public bool Vencido => HorasPendiente >= Plazos.HorasRecordatorio;
}

/// <summary>
/// Control de plazos de aprobación (RF-22, HU-14, proceso 3, temporizador «Plazo vencido»). Revisa las aprobaciones pendientes
/// y, cuando llevan más horas hábiles que el plazo, recuerda al aprobador y luego escala al nivel superior (el Jefe de Oficina
/// al Subgerente; el Subgerente a la Jefatura de Fomento). Cada recordatorio y escalamiento se envía una sola vez por aprobación
/// y queda en la auditoría; el correo lo envía BOT-03. Escalar no cambia quién decide: avisa al superior para que gestione el atraso.
/// </summary>
public class ServicioPlazos(IAlmacen db, ServicioAprobaciones aprobaciones, ServicioAuditoria auditoria, OpcionesPlazos? opciones = null)
{
    public const string AccionRecordatorio = "APROBACION_RECORDATORIO";
    public const string AccionEscalamiento = "APROBACION_ESCALADA";
    private readonly OpcionesPlazos _o = opciones ?? new OpcionesPlazos();

    public OpcionesPlazos Plazos => _o;

    /// <summary>Marca del detalle de la auditoría que identifica la aprobación (evita repetir el aviso).</summary>
    public static string Marca(long idAprobacion) => $"[aprobación {idAprobacion}]";

    /// <summary>Atraso de la aprobación pendiente de una evaluación, o null si no tiene una.</summary>
    public EstadoPlazo? Estado(long idSolicitud, DateTime ahora)
    {
        var a = db.Tabla<Aprobacion>().Where(x => x.IdSolicitud == idSolicitud && x.FechaDecision == null)
            .OrderByDescending(x => x.Id).FirstOrDefault();
        if (a is null) return null;
        return new EstadoPlazo(a.Id, Math.Round(ServicioIndicadores.HorasHabiles(a.FechaAsignacion, ahora), 1),
            YaAvisado(a, AccionRecordatorio), YaAvisado(a, AccionEscalamiento), _o);
    }

    /// <summary>
    /// Revisa todas las aprobaciones pendientes y devuelve los avisos que BOT-03 debe enviar. Lo ejecuta la aplicación cada
    /// 30 minutos en horario hábil; se puede ejecutar más veces sin duplicar avisos.
    /// </summary>
    public IReadOnlyList<EventoFlujo> Revisar(DateTime ahora)
    {
        var avisos = new List<EventoFlujo>();
        if (!_o.Activo) return avisos;
        var pendientes = (from a in db.Tabla<Aprobacion>()
                          join s in db.Tabla<SolicitudCredito>() on a.IdSolicitud equals s.Id
                          where a.FechaDecision == null && s.Estado == EstadosSolicitud.EnRevision
                          select new { a, s }).ToList();
        if (pendientes.Count == 0) return avisos;
        var roles = db.Tabla<Rol>().ToDictionary(r => r.Id, r => r.Nombre);
        foreach (var p in pendientes)
        {
            double horas = Math.Round(ServicioIndicadores.HorasHabiles(p.a.FechaAsignacion, ahora), 1);
            if (horas < _o.HorasRecordatorio) continue;
            var aprobador = db.Tabla<Usuario>().First(u => u.Id == p.a.IdUsuario);
            int nivel = ServicioAprobaciones.Nivel(roles.GetValueOrDefault(aprobador.IdRol, ""));
            string marca = Marca(p.a.Id);

            if (!YaAvisado(p.a, AccionRecordatorio))
            {
                auditoria.Registrar(AccionRecordatorio, null, p.s.Id,
                    $"{marca} Recordatorio a {aprobador.NombreCompleto} ({ServicioAprobaciones.NombreNivel(nivel)}): {Horas(horas)} hábiles sin decisión (plazo {Horas(_o.HorasRecordatorio)}).",
                    "BOT-03");
                avisos.Add(aprobaciones.CrearEvento("RECORDATORIO", p.s, nivel, aprobador, null) with
                    { HorasPendiente = horas, PlazoHoras = _o.HorasRecordatorio });
            }

            if (horas >= _o.HorasEscalamiento && !YaAvisado(p.a, AccionEscalamiento))
            {
                var superiores = aprobaciones.Aprobadores(nivel == 2 ? Roles.Subgerente : Roles.Jefatura);
                string destino = superiores.Count == 0
                    ? $"sin destinatario: no hay un usuario activo con rol {(nivel == 2 ? "Subgerente" : "Jefatura de Fomento")}"
                    : string.Join(", ", superiores.Select(u => u.NombreCompleto));
                auditoria.Registrar(AccionEscalamiento, null, p.s.Id,
                    $"{marca} Escalada a {destino}: {aprobador.NombreCompleto} ({ServicioAprobaciones.NombreNivel(nivel)}) lleva {Horas(horas)} hábiles sin decidir (plazo {Horas(_o.HorasEscalamiento)}).",
                    "BOT-03");
                foreach (var sup in superiores)
                    avisos.Add(aprobaciones.CrearEvento("ESCALAMIENTO", p.s, nivel, sup, null) with
                    {
                        Responsable = new PersonaFlujo(aprobador.NombreCompleto, aprobador.Correo),
                        HorasPendiente = horas,
                        PlazoHoras = _o.HorasEscalamiento
                    });
            }
        }
        return avisos;
    }

    private bool YaAvisado(Aprobacion a, string accion)
    {
        string marca = Marca(a.Id);
        return db.Tabla<Auditoria>().Any(x => x.IdSolicitud == a.IdSolicitud && x.Accion == accion && x.Detalle != null && x.Detalle.StartsWith(marca));
    }

    private static string Horas(double h) => h.ToString("0.#", new System.Globalization.CultureInfo("es-CL")) + " h";
}
