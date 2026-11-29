using Enami.Dominio.Exportacion;
using Enami.Dominio.Modelo;
using Enami.Dominio.Persistencia;

namespace Enami.Dominio.Servicios;

/// <summary>
/// Exportación del historial de evaluaciones a Excel (RF-29, HU-17). Exporta lo mismo que la bandeja muestra al usuario
/// (mismo alcance por rol, filtro de estado y búsqueda), más el plazo, la fecha del dictamen y la causal de rechazo.
/// Cada exportación queda en la auditoría.
/// </summary>
public class ServicioExportacion(IAlmacen db, ServicioSolicitudes solicitudes, ServicioAuditoria auditoria)
{
    public static readonly string[] Columnas =
    [
        "N.º", "Fecha de ingreso", "Estado", "Productor", "RUT", "Faena", "Código de faena", "Oficina", "Instrumento",
        "Monto solicitado (US$)", "Plazo (meses)", "VAN último cálculo", "Fecha del dictamen", "Causal de rechazo", "Ingeniero"
    ];
    private static readonly double[] Anchos = [15, 17, 12, 30, 13, 24, 10, 26, 34, 14, 9, 16, 17, 40, 24];

    public byte[] Evaluaciones(UsuarioSesion usuario, string? estado, string? texto)
    {
        var lista = solicitudes.Listar(usuario, estado, texto);
        var ids = lista.Select(s => s.Id).ToList();
        var dictamen = db.Tabla<SolicitudCredito>().Where(s => ids.Contains(s.Id)).ToList().ToDictionary(s => s.Id);
        var causales = db.Tabla<CausalRechazo>().ToDictionary(c => c.Id, c => $"{c.Codigo} · {c.Descripcion}");

        var filas = lista.Select(s =>
        {
            var d = dictamen[s.Id];
            return (IReadOnlyList<object?>)new object?[]
            {
                s.NroSolicitud, s.FechaIngreso, NombreEstado(s.Estado), s.Productor, s.RutProductor, s.Faena, s.CodigoFaena,
                s.Oficina, s.Instrumento, s.Monto, s.Plazo, s.UltimoVan, d.FechaDictamen,
                d.IdCausal is short c ? causales.GetValueOrDefault(c) : null, s.Ingeniero
            };
        });
        var archivo = EscritorXlsx.Escribir("Evaluaciones", Columnas, filas, Anchos);
        auditoria.Registrar("EXPORTACION", usuario.Id, null,
            $"Historial de evaluaciones a Excel: {lista.Count} filas (estado: {estado ?? "todos"}; búsqueda: {(string.IsNullOrWhiteSpace(texto) ? "—" : texto)})");
        return archivo;
    }

    public static string NombreEstado(string estado) => estado switch
    {
        EstadosSolicitud.Borrador => "Borrador",
        EstadosSolicitud.EnRevision => "En revisión",
        EstadosSolicitud.Observada => "Observada",
        EstadosSolicitud.Aprobada => "Aprobada",
        EstadosSolicitud.Rechazada => "Rechazada",
        _ => estado
    };
}

/// <summary>Filtros del tablero de gestión: período, oficina, instrumento e ingeniero.</summary>
public record FiltroTablero(DateTime Desde, DateTime Hasta, int? IdOficina = null, byte? IdInstrumento = null, int? IdIngeniero = null);

/// <summary>
/// Exporta el tablero de gestión a un libro Excel con una hoja por análisis (resumen, evaluaciones, por mes, en curso,
/// por ingeniero, montos, causales y demora por nivel), con los mismos filtros que se ven en pantalla.
/// Así, una pregunta que el tablero no responde se puede trabajar en Excel con los datos ya filtrados. Queda en la auditoría.
/// </summary>
public class ServicioExportacionTablero(ServicioGestion gestion, ServicioIndicadores indicadores, IAlmacen db, ServicioAuditoria auditoria)
{
    public byte[] Exportar(UsuarioSesion usuario, FiltroTablero f, DateTime? ahora = null)
    {
        var g = gestion.Calcular(f.Desde, f.Hasta, f.IdOficina, f.IdInstrumento, f.IdIngeniero, ahora);
        var k = indicadores.Calcular(f.Desde, f.Hasta, f.IdOficina, ahora);
        string oficina = f.IdOficina is int o ? db.Tabla<Oficina>().FirstOrDefault(x => x.Id == o)?.Nombre ?? $"Oficina {o}" : "Todas";
        string instrumento = f.IdInstrumento is byte i ? db.Tabla<InstrumentoFomento>().FirstOrDefault(x => x.Id == i)?.Nombre ?? $"Instrumento {i}" : "Todos";
        string ingeniero = f.IdIngeniero is int u ? db.Tabla<Usuario>().FirstOrDefault(x => x.Id == u)?.NombreCompleto ?? $"Usuario {u}" : "Todos";

        int aprobadas = g.PorMesYOficina.Sum(x => x.Aprobadas), rechazadas = g.PorMesYOficina.Sum(x => x.Rechazadas);
        static object? Pct(double? v) => v is double x ? Math.Round(x, 1) : null;
        var resumen = new List<IReadOnlyList<object?>>
        {
            new object?[] { "Período", $"{f.Desde:dd-MM-yyyy} al {f.Hasta:dd-MM-yyyy}", "" },
            new object?[] { "Oficina", oficina, "" },
            new object?[] { "Instrumento", instrumento, "" },
            new object?[] { "Ingeniero", ingeniero, "" },
            new object?[] { "Evaluaciones ingresadas", g.PorMesYOficina.Sum(x => x.Ingresadas), "registradas en el período" },
            new object?[] { "Aprobadas", aprobadas, "con dictamen en el período" },
            new object?[] { "Rechazadas", rechazadas, "con dictamen en el período" },
            new object?[] { "Tasa de aprobación (%)", Pct(aprobadas + rechazadas == 0 ? null : 100.0 * aprobadas / (aprobadas + rechazadas)), "aprobadas / resueltas" },
            new object?[] { "Monto aprobado (US$)", g.MontoPorInstrumento.Sum(x => x.Monto), "suma de los créditos aprobados" },
            new object?[] { "Tiempo promedio de tramitación (h hábiles)", g.HorasPromedioTramitacion, "del ingreso al dictamen (08:30 a 17:30, lunes a viernes)" },
            new object?[] { "Tasa de reproceso (%)", Pct(g.TasaReproceso), "resueltas que fueron observadas al menos una vez" },
            new object?[] { "Evaluaciones en curso hoy", g.EnCurso.Sum(x => x.Cantidad), "borradores, observadas y en revisión" },
            new object?[] { "KPI TEP: datos de mercado desactualizados (%)", Pct(k.Tep), "meta 0 % (filtra solo por período y oficina)" },
            new object?[] { "KPI ITR: registro completo (%)", Pct(k.Itr), "meta 100 % (filtra solo por período y oficina)" },
            new object?[] { "KPI IAM: mercado actualizado solo (%)", Pct(k.Iam), "meta 95 % (filtra solo por período y oficina)" },
        };

        var hojas = new List<HojaXlsx>
        {
            new("Resumen", ["Indicador", "Valor", "Nota"], resumen, [44, 22, 56]),
            new("Evaluaciones",
                ["N.º", "Oficina", "Instrumento", "Ingeniero", "Tipo de productor", "Estado", "Monto (US$)", "Ingreso", "Dictamen", "Horas hábiles de tramitación", "Veces observada"],
                g.Detalle.Select(x => (IReadOnlyList<object?>)new object?[]
                {
                    x.Nro, x.Oficina, x.Instrumento, x.Ingeniero, x.TipoProductor, ServicioExportacion.NombreEstado(x.Estado), x.Monto,
                    x.Ingreso, x.Dictamen, x.HorasTramitacion, x.VecesObservada
                }), [15, 26, 34, 24, 16, 12, 14, 17, 17, 14, 10]),
            new("Por mes y oficina", ["Mes", "Oficina", "Ingresadas", "Aprobadas", "Rechazadas", "Tasa de aprobación (%)"],
                g.PorMesYOficina.Select(x => (IReadOnlyList<object?>)new object?[] { x.Mes.ToString("yyyy-MM"), x.Oficina, x.Ingresadas, x.Aprobadas, x.Rechazadas, Pct(x.TasaAprobacion) }),
                [10, 26, 11, 11, 11, 14]),
            new("En curso", ["Etapa", "Evaluaciones", "Monto (US$)", "Espera promedio (h hábiles)", "Espera máxima (h hábiles)", "La que más espera"],
                g.EnCurso.Select(x => (IReadOnlyList<object?>)new object?[] { x.Etapa, x.Cantidad, x.Monto, x.HorasPromedio, x.HorasMaxima, x.NroMasAntigua }),
                [30, 12, 14, 16, 16, 16]),
            new("Por ingeniero", ["Ingeniero", "Ingresadas", "Aprobadas", "Rechazadas", "Tasa de aprobación (%)", "Tramitación promedio (h hábiles)", "Con observación", "Tasa de reproceso (%)"],
                g.PorIngeniero.Select(x => (IReadOnlyList<object?>)new object?[] { x.Nombre, x.Ingresadas, x.Aprobadas, x.Rechazadas, Pct(x.TasaAprobacion), x.HorasPromedio, x.ConObservacion, Pct(x.TasaReproceso) }),
                [26, 11, 11, 11, 14, 16, 12, 14]),
            new("Montos", ["Agrupación", "Grupo", "Evaluaciones", "Monto aprobado (US$)", "Participación (%)"],
                g.MontoPorInstrumento.Select(x => (IReadOnlyList<object?>)new object?[] { "Instrumento", x.Grupo, x.Evaluaciones, x.Monto, x.Porcentaje })
                    .Concat(g.MontoPorTipoProductor.Select(x => (IReadOnlyList<object?>)new object?[] { "Tipo de productor", x.Grupo, x.Evaluaciones, x.Monto, x.Porcentaje })),
                [18, 34, 12, 16, 14]),
            new("Causales de rechazo", ["Código", "Causal", "Tipo", "Veces", "Participación (%)"],
                g.Causales.Select(x => (IReadOnlyList<object?>)new object?[] { x.Codigo, x.Descripcion, x.Tipo, x.Veces, x.Porcentaje }),
                [10, 50, 12, 8, 14]),
            new("Demora por nivel", ["Nivel", "Decisiones", "Horas hábiles promedio"],
                g.PorNivel.Select(x => (IReadOnlyList<object?>)new object?[] { x.Nivel, x.Decisiones, x.HorasPromedio }),
                [26, 12, 16]),
        };
        var archivo = EscritorXlsx.EscribirLibro(hojas);
        auditoria.Registrar("EXPORTACION", usuario.Id, null,
            $"Tablero de gestión a Excel: {f.Desde:dd-MM-yyyy} al {f.Hasta:dd-MM-yyyy}; oficina {oficina}; instrumento {instrumento}; ingeniero {ingeniero}; {g.Detalle.Count} evaluaciones");
        return archivo;
    }
}
