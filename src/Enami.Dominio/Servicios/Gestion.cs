using Enami.Dominio.Modelo;
using Enami.Dominio.Persistencia;

namespace Enami.Dominio.Servicios;

/// <summary>Pregunta 1: evaluaciones de un mes en una oficina.</summary>
public record FilaMesOficina(DateTime Mes, string Oficina, int Ingresadas, int Aprobadas, int Rechazadas)
{
    /// <summary>Aprobadas sobre las resueltas (aprobadas + rechazadas) del mes; nulo si no hubo dictámenes.</summary>
    public double? TasaAprobacion => Aprobadas + Rechazadas == 0 ? null : Math.Round(100.0 * Aprobadas / (Aprobadas + Rechazadas), 1);
}

/// <summary>Pregunta 2: demora promedio de un nivel de aprobación, en horas hábiles desde que se le asigna hasta que decide.</summary>
public record FilaNivel(string Nivel, int Decisiones, double HorasPromedio);

/// <summary>Pregunta 3: monto aprobado de un grupo (instrumento o tipo de productor) y su participación en el total.</summary>
public record FilaMonto(string Grupo, int Evaluaciones, decimal Monto, double Porcentaje);

/// <summary>Pregunta 4: una causal de rechazo y cuántas veces se usó.</summary>
public record FilaCausal(string Codigo, string Descripcion, string Tipo, int Veces, double Porcentaje);

/// <summary>Una evaluación del período con los datos que permiten filtrarla, ordenarla y exportarla (detalle del tablero).</summary>
public record FilaEvaluacionTablero(
    long Id, string Nro, string Oficina, byte IdInstrumento, string Instrumento, int IdIngeniero, string Ingeniero,
    string TipoProductor, string Estado, decimal Monto, DateTime Ingreso, DateTime? Dictamen, double? HorasTramitacion, int VecesObservada);

/// <summary>
/// Una etapa de las evaluaciones en curso (pipeline): cuántas hay hoy, su monto y hace cuántas horas hábiles esperan
/// en promedio y la que más espera.
/// </summary>
public record FilaEtapa(int Orden, string Etapa, int Cantidad, decimal Monto, double HorasPromedio, double HorasMaxima, long? IdMasAntigua, string? NroMasAntigua);

/// <summary>Resultados de un ingeniero de fomento en el período.</summary>
public record FilaIngeniero(int IdIngeniero, string Nombre, int Ingresadas, int Aprobadas, int Rechazadas, double? HorasPromedio, int ConObservacion)
{
    public int Resueltas => Aprobadas + Rechazadas;
    public double? TasaAprobacion => Resueltas == 0 ? null : Math.Round(100.0 * Aprobadas / Resueltas, 1);
    public double? TasaReproceso => Resueltas == 0 ? null : Math.Round(100.0 * ConObservacion / Resueltas, 1);
}

public record ResultadoGestion(
    IReadOnlyList<FilaMesOficina> PorMesYOficina,
    IReadOnlyList<FilaNivel> PorNivel,
    IReadOnlyList<FilaMonto> MontoPorInstrumento,
    IReadOnlyList<FilaMonto> MontoPorTipoProductor,
    IReadOnlyList<FilaCausal> Causales)
{
    /// <summary>Evaluaciones ingresadas o resueltas en el período (con los filtros aplicados).</summary>
    public IReadOnlyList<FilaEvaluacionTablero> Detalle { get; init; } = [];
    /// <summary>Evaluaciones en curso hoy, por etapa (no depende de las fechas del período, sí de los demás filtros).</summary>
    public IReadOnlyList<FilaEtapa> EnCurso { get; init; } = [];
    public IReadOnlyList<FilaIngeniero> PorIngeniero { get; init; } = [];
    /// <summary>Resueltas en el período que fueron observadas al menos una vez y tuvieron que corregirse.</summary>
    public int ResueltasConObservacion { get; init; }
    /// <summary>% de las resueltas del período que pasaron por una observación (tasa de reproceso); nulo sin resueltas.</summary>
    public double? TasaReproceso { get; init; }
    /// <summary>Promedio de horas hábiles entre el ingreso y el dictamen de las resueltas del período; nulo sin resueltas.</summary>
    public double? HorasPromedioTramitacion { get; init; }
}

/// <summary>
/// Datos de gestión del tablero: responden las preguntas de negocio 1 a 4 de la sección 4.3 del informe
/// (la pregunta 5 la responden los indicadores TEP e IAM, en <see cref="ServicioIndicadores"/>).
/// Las evaluaciones se cuentan por la fecha de ingreso (ingresadas) o por la fecha del dictamen (aprobadas y rechazadas).
/// </summary>
public class ServicioGestion(IAlmacen db)
{
    /// <summary>Etapas del pipeline, en el orden del proceso.</summary>
    public const string EtapaBorrador = "Borrador del ingeniero", EtapaObservada = "Observada, en corrección";

    /// <summary>Ingenieros de fomento (para el filtro del tablero), opcionalmente solo los de una oficina.</summary>
    public IReadOnlyList<(int Id, string Nombre)> Ingenieros(int? idOficina = null)
    {
        var rol = db.Tabla<Rol>().Where(r => r.Nombre == Roles.Ingeniero).Select(r => r.Id).ToList();
        return db.Tabla<Usuario>().ToList().Where(u => rol.Contains(u.IdRol) && (idOficina is null || u.IdOficina == idOficina))
            .OrderBy(u => u.NombreCompleto).Select(u => (u.Id, u.NombreCompleto)).ToList();
    }

    public ResultadoGestion Calcular(DateTime desde, DateTime hasta, int? idOficina = null,
        byte? idInstrumento = null, int? idIngeniero = null, DateTime? ahora = null)
    {
        var momento = ahora ?? DateTime.Now;
        desde = desde.Date;
        var finExclusivo = hasta.Date.AddDays(1);
        bool EnPeriodo(DateTime? f) => f is DateTime x && x >= desde && x < finExclusivo;

        var faenas = db.Tabla<Faena>().ToList().Where(f => idOficina is null || f.IdOficina == idOficina).ToDictionary(f => f.Id);
        var oficinas = db.Tabla<Oficina>().ToDictionary(o => o.Id, o => o.Nombre);
        var productores = db.Tabla<Productor>().ToDictionary(p => p.Id, p => p.TipoProductor);
        var evaluaciones = db.Tabla<SolicitudCredito>().ToList()
            .Where(s => faenas.ContainsKey(s.IdFaena)
                        && (idInstrumento is null || s.IdInstrumento == idInstrumento)
                        && (idIngeniero is null || s.IdIngeniero == idIngeniero)).ToList();
        string Oficina(SolicitudCredito s) => faenas[s.IdFaena].IdOficina is int o ? oficinas.GetValueOrDefault(o, "Sin oficina") : "Sin oficina";
        static DateTime Mes(DateTime f) => new(f.Year, f.Month, 1);

        var resueltas = evaluaciones.Where(s => EnPeriodo(s.FechaDictamen) && s.Estado is EstadosSolicitud.Aprobada or EstadosSolicitud.Rechazada).ToList();
        var aprobadas = resueltas.Where(s => s.Estado == EstadosSolicitud.Aprobada).ToList();
        var rechazadas = resueltas.Where(s => s.Estado == EstadosSolicitud.Rechazada).ToList();

        // 1. Por mes y oficina
        var claves = evaluaciones.Where(s => EnPeriodo(s.FechaIngreso)).Select(s => (Mes(s.FechaIngreso), Oficina(s)))
            .Concat(resueltas.Select(s => (Mes(s.FechaDictamen!.Value), Oficina(s)))).Distinct();
        var porMes = claves.Select(k => new FilaMesOficina(k.Item1, k.Item2,
                evaluaciones.Count(s => EnPeriodo(s.FechaIngreso) && Mes(s.FechaIngreso) == k.Item1 && Oficina(s) == k.Item2),
                aprobadas.Count(s => Mes(s.FechaDictamen!.Value) == k.Item1 && Oficina(s) == k.Item2),
                rechazadas.Count(s => Mes(s.FechaDictamen!.Value) == k.Item1 && Oficina(s) == k.Item2)))
            .OrderBy(f => f.Mes).ThenBy(f => f.Oficina).ToList();

        // 2. Demora por nivel de aprobación (decisiones tomadas en el período)
        var ids = evaluaciones.Select(s => s.Id).ToHashSet();
        var roles = db.Tabla<Rol>().ToDictionary(r => r.Id, r => r.Nombre);
        var usuarios = db.Tabla<Usuario>().ToList();
        var rolDe = usuarios.ToDictionary(u => u.Id, u => roles.GetValueOrDefault(u.IdRol, ""));
        var nombreDe = usuarios.ToDictionary(u => u.Id, u => u.NombreCompleto);
        var aprobaciones = db.Tabla<Aprobacion>().ToList().Where(a => ids.Contains(a.IdSolicitud)).ToList();
        var porNivel = aprobaciones.Where(a => a.FechaDecision != null)
            .Where(a => EnPeriodo(a.FechaDecision))
            .GroupBy(a => Roles.Nombre(rolDe.GetValueOrDefault(a.IdUsuario, "")))
            .Select(g => new FilaNivel(g.Key, g.Count(),
                Math.Round(g.Average(a => ServicioIndicadores.HorasHabiles(a.FechaAsignacion, a.FechaDecision!.Value)), 1)))
            .OrderByDescending(f => f.HorasPromedio).ToList();

        // 3. Monto aprobado por instrumento y por tipo de productor
        var instrumentos = db.Tabla<InstrumentoFomento>().ToDictionary(i => i.Id, i => i.Nombre);
        decimal total = aprobadas.Sum(s => s.MontoSolicitado);
        List<FilaMonto> Montos(Func<SolicitudCredito, string> grupo) => aprobadas.GroupBy(grupo)
            .Select(g => new FilaMonto(g.Key, g.Count(), g.Sum(s => s.MontoSolicitado),
                total == 0 ? 0 : Math.Round((double)(100 * g.Sum(s => s.MontoSolicitado) / total), 1)))
            .OrderByDescending(f => f.Monto).ToList();
        var porInstrumento = Montos(s => instrumentos.GetValueOrDefault(s.IdInstrumento, $"Instrumento {s.IdInstrumento}"));
        var porTipo = Montos(s => productores.GetValueOrDefault(faenas[s.IdFaena].IdProductor) == TiposProductor.Empresa ? "Empresa" : "Persona natural");

        // 4. Causales de rechazo
        var causales = db.Tabla<CausalRechazo>().ToDictionary(c => c.Id);
        var porCausal = rechazadas.GroupBy(s => s.IdCausal)
            .Select(g =>
            {
                var c = g.Key is short id ? causales.GetValueOrDefault(id) : null;
                return new FilaCausal(c?.Codigo ?? "—", c?.Descripcion ?? "Sin causal registrada", c?.Tipo ?? "", g.Count(),
                    Math.Round(100.0 * g.Count() / rechazadas.Count, 1));
            })
            .OrderByDescending(f => f.Veces).ThenBy(f => f.Codigo).ToList();

        // 5. Detalle, reproceso, ingenieros y evaluaciones en curso
        var observadas = aprobaciones.Where(a => a.Decision == EstadosSolicitud.Observada)
            .GroupBy(a => a.IdSolicitud).ToDictionary(g => g.Key, g => g.Count());
        string TipoProductor(SolicitudCredito s) =>
            productores.GetValueOrDefault(faenas[s.IdFaena].IdProductor) == TiposProductor.Empresa ? "Empresa" : "Persona natural";
        double? Horas(SolicitudCredito s) => s.FechaDictamen is DateTime d && s.Estado is EstadosSolicitud.Aprobada or EstadosSolicitud.Rechazada
            ? Math.Round(ServicioIndicadores.HorasHabiles(s.FechaIngreso, d), 1) : null;

        var resueltasIds = resueltas.Select(s => s.Id).ToHashSet();
        var detalle = evaluaciones.Where(s => EnPeriodo(s.FechaIngreso) || resueltasIds.Contains(s.Id))
            .Select(s => new FilaEvaluacionTablero(s.Id, s.NroSolicitud, Oficina(s), s.IdInstrumento,
                instrumentos.GetValueOrDefault(s.IdInstrumento, $"Instrumento {s.IdInstrumento}"), s.IdIngeniero,
                nombreDe.GetValueOrDefault(s.IdIngeniero, "—"), TipoProductor(s), s.Estado, s.MontoSolicitado, s.FechaIngreso,
                s.FechaDictamen, Horas(s), observadas.GetValueOrDefault(s.Id)))
            .OrderByDescending(f => f.Ingreso).ToList();

        int conObservacion = resueltas.Count(s => observadas.ContainsKey(s.Id));
        var horasResueltas = resueltas.Select(Horas).OfType<double>().ToList();

        var porIngeniero = detalle.GroupBy(f => (f.IdIngeniero, f.Ingeniero))
            .Select(g =>
            {
                var res = g.Where(f => resueltasIds.Contains(f.Id)).ToList();
                return new FilaIngeniero(g.Key.IdIngeniero, g.Key.Ingeniero,
                    g.Count(f => EnPeriodo(f.Ingreso)),
                    res.Count(f => f.Estado == EstadosSolicitud.Aprobada), res.Count(f => f.Estado == EstadosSolicitud.Rechazada),
                    res.Count == 0 ? null : Math.Round(res.Average(f => f.HorasTramitacion ?? 0), 1),
                    res.Count(f => f.VecesObservada > 0));
            })
            .OrderByDescending(f => f.Ingresadas).ThenBy(f => f.Nombre).ToList();

        // en curso: dónde está hoy cada evaluación que no tiene dictamen y desde cuándo espera ahí
        var pendientes = aprobaciones.Where(a => a.FechaDecision is null).GroupBy(a => a.IdSolicitud)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(a => a.FechaAsignacion).First());
        var ultimaObservacion = aprobaciones.Where(a => a.Decision == EstadosSolicitud.Observada && a.FechaDecision != null)
            .GroupBy(a => a.IdSolicitud).ToDictionary(g => g.Key, g => g.Max(a => a.FechaDecision!.Value));
        var enCurso = evaluaciones.Where(s => s.Estado is EstadosSolicitud.Borrador or EstadosSolicitud.Observada or EstadosSolicitud.EnRevision)
            .Select(s =>
            {
                (int orden, string etapa, DateTime desdeCuando) = s.Estado switch
                {
                    EstadosSolicitud.Borrador => (1, EtapaBorrador, s.FechaIngreso),
                    EstadosSolicitud.Observada => (2, EtapaObservada, ultimaObservacion.GetValueOrDefault(s.Id, s.FechaIngreso)),
                    _ => pendientes.TryGetValue(s.Id, out var p)
                        ? NivelRevision(rolDe.GetValueOrDefault(p.IdUsuario, ""), p.FechaAsignacion)
                        : (3, "En revisión", s.FechaIngreso)
                };
                return (s, orden, etapa, horas: Math.Round(ServicioIndicadores.HorasHabiles(desdeCuando, momento), 1));
            })
            .GroupBy(x => (x.orden, x.etapa))
            .Select(g =>
            {
                var mas = g.OrderByDescending(x => x.horas).First();
                return new FilaEtapa(g.Key.orden, g.Key.etapa, g.Count(), g.Sum(x => x.s.MontoSolicitado),
                    Math.Round(g.Average(x => x.horas), 1), mas.horas, mas.s.Id, mas.s.NroSolicitud);
            })
            .OrderBy(f => f.Orden).ToList();

        return new ResultadoGestion(porMes, porNivel, porInstrumento, porTipo, porCausal)
        {
            Detalle = detalle,
            EnCurso = enCurso,
            PorIngeniero = porIngeniero,
            ResueltasConObservacion = conObservacion,
            TasaReproceso = resueltas.Count == 0 ? null : Math.Round(100.0 * conObservacion / resueltas.Count, 1),
            HorasPromedioTramitacion = horasResueltas.Count == 0 ? null : Math.Round(horasResueltas.Average(), 1),
        };
    }

    private static (int, string, DateTime) NivelRevision(string rol, DateTime desde) => rol switch
    {
        Roles.JefeOficina => (3, "Revisión del Jefe de Oficina", desde),
        Roles.Subgerente => (4, "Revisión del Subgerente", desde),
        Roles.Jefatura => (5, "Revisión de la Jefatura", desde),
        _ => (3, "En revisión", desde)
    };
}
