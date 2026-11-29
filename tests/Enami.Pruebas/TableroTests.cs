using System.IO.Compression;
using Enami.Dominio.Importacion;
using Enami.Dominio.Modelo;
using Enami.Dominio.Servicios;

namespace Enami.Pruebas;

/// <summary>Tablero interactivo: evaluaciones en curso por etapa, reproceso, resultados por ingeniero y filtros.</summary>
public class TableroTests
{
    [Fact]
    public void Muestra_las_evaluaciones_en_curso_por_etapa_y_la_tasa_de_reproceso()
    {
        var e = new Entorno();
        var a = new ServicioAprobaciones(e.Db, e.Solicitudes, e.Auditoria);
        int idSubgerente = e.Db.Tabla<Usuario>().Single(u => u.Correo == "subgerente@enami.cl").Id;

        // 1) observada una vez, corregida y aprobada: cuenta como reproceso
        long conReproceso = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible, 50_000), e.Sesion(e.IdIngeniero)).IdSolicitud;
        a.Enviar(conReproceso, e.Sesion(e.IdIngeniero));
        a.Decidir(conReproceso, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Observar, "Falta el respaldo de las leyes.");
        a.Enviar(conReproceso, e.Sesion(e.IdIngeniero));
        a.Decidir(conReproceso, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Aprobar, null);
        a.Decidir(conReproceso, e.Sesion(idSubgerente), ServicioAprobaciones.Aprobar, null);
        // 2) aprobada sin observaciones
        long directa = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible, 30_000), e.Sesion(e.IdIngeniero)).IdSolicitud;
        a.Enviar(directa, e.Sesion(e.IdIngeniero));
        a.Decidir(directa, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Aprobar, null);
        a.Decidir(directa, e.Sesion(idSubgerente), ServicioAprobaciones.Aprobar, null);
        // 3) en curso: un borrador, una observada y una esperando al jefe
        e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible, 10_000), e.Sesion(e.IdIngeniero));
        long observada = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible, 20_000), e.Sesion(e.IdIngeniero)).IdSolicitud;
        a.Enviar(observada, e.Sesion(e.IdIngeniero));
        a.Decidir(observada, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Observar, "Revisar el presupuesto.");
        long enJefe = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible, 40_000), e.Sesion(e.IdIngeniero)).IdSolicitud;
        a.Enviar(enJefe, e.Sesion(e.IdIngeniero));

        var g = new ServicioGestion(e.Db).Calcular(DateTime.Today, DateTime.Today);

        Assert.Equal(1, g.ResueltasConObservacion);
        Assert.Equal(50, g.TasaReproceso);
        Assert.NotNull(g.HorasPromedioTramitacion);
        Assert.Equal(5, g.Detalle.Count);
        Assert.Equal(1, g.Detalle.Single(f => f.Id == conReproceso).VecesObservada);

        Assert.Equal([ServicioGestion.EtapaBorrador, ServicioGestion.EtapaObservada, "Revisión del Jefe de Oficina"],
            g.EnCurso.Select(f => f.Etapa).ToArray());
        Assert.All(g.EnCurso, f => Assert.Equal(1, f.Cantidad));
        Assert.Equal(40_000m, g.EnCurso.Single(f => f.Orden == 3).Monto);
        Assert.Equal(enJefe, g.EnCurso.Single(f => f.Orden == 3).IdMasAntigua);

        var ing = Assert.Single(g.PorIngeniero);
        Assert.Equal((5, 2, 0, 1), (ing.Ingresadas, ing.Aprobadas, ing.Rechazadas, ing.ConObservacion));
        Assert.Equal(100, ing.TasaAprobacion);
        Assert.Equal(50, ing.TasaReproceso);
    }

    [Fact]
    public void Los_filtros_de_instrumento_e_ingeniero_dejan_fuera_las_demas_evaluaciones()
    {
        var e = new Entorno();
        e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible), e.Sesion(e.IdIngeniero));
        var gestion = new ServicioGestion(e.Db);

        Assert.Single(gestion.Calcular(DateTime.Today, DateTime.Today, idInstrumento: 1).Detalle);
        Assert.Empty(gestion.Calcular(DateTime.Today, DateTime.Today, idInstrumento: 99).Detalle);
        Assert.Single(gestion.Calcular(DateTime.Today, DateTime.Today, idIngeniero: e.IdIngeniero).EnCurso);
        Assert.Empty(gestion.Calcular(DateTime.Today, DateTime.Today, idIngeniero: e.IdAdmin).EnCurso);
        Assert.Contains(gestion.Ingenieros(), i => i.Id == e.IdIngeniero);
        Assert.DoesNotContain(gestion.Ingenieros(), i => i.Id == e.IdAdmin);
    }

    [Fact]
    public void El_tablero_se_exporta_a_un_libro_con_una_hoja_por_analisis_y_queda_en_la_auditoria()
    {
        var e = new Entorno();
        e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible, 30_000), e.Sesion(e.IdIngeniero));
        var gestion = new ServicioGestion(e.Db);
        var servicio = new ServicioExportacionTablero(gestion, new ServicioIndicadores(e.Db), e.Db, e.Auditoria);

        var archivo = servicio.Exportar(e.Sesion(e.IdJefatura), new FiltroTablero(DateTime.Today, DateTime.Today, e.IdCopiapo));

        using (var zip = new ZipArchive(new MemoryStream(archivo)))
        {
            Assert.Equal(8, zip.Entries.Count(x => x.FullName.StartsWith("xl/worksheets/sheet")));
            var libro = new StreamReader(zip.GetEntry("xl/workbook.xml")!.Open()).ReadToEnd();
            Assert.Contains("name=\"Evaluaciones\"", libro);
            Assert.Contains("name=\"En curso\"", libro);
        }
        var ruta = Path.Combine(Path.GetTempPath(), $"tablero-{Guid.NewGuid()}.xlsx");
        try
        {
            File.WriteAllBytes(ruta, archivo);
            var resumen = LectorXlsx.LeerFilas(ruta).Select(f => f.Valores).ToList();
            Assert.Equal("Oficina Minera Copiapó", resumen.Single(f => f["Indicador"] == "Oficina")["Valor"]);
            Assert.Equal("1", resumen.Single(f => f["Indicador"] == "Evaluaciones ingresadas")["Valor"]);
        }
        finally { File.Delete(ruta); }
        Assert.Contains(e.Db.Tabla<Auditoria>(), x => x.Accion == "EXPORTACION" && x.IdUsuario == e.IdJefatura && x.Detalle!.StartsWith("Tablero de gestión"));
    }
}
