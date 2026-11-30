using Enami.Dominio.Modelo;
using Enami.Dominio.Servicios;

namespace Enami.Pruebas;

/// <summary>
/// Evaluaciones no viables: el ingeniero no las cierra. Se guardan en borrador, pasan a revisión como cualquier otra, el Jefe de
/// Oficina propone el rechazo (u observa para que se corrijan los datos) y el Subgerente decide el cierre final. Nadie puede aprobarlas.
/// </summary>
public class NoViableTests
{
    private static ServicioAprobaciones Servicio(Entorno e) => new(e.Db, e.Solicitudes, e.Auditoria);
    private static int Subgerente(Entorno e) => e.Db.Tabla<Usuario>().Single(u => u.Correo == "subgerente@enami.cl").Id;

    /// <summary>Datos con un costo de extracción que deja el VAN negativo.</summary>
    private static DatosSolicitud DatosNoViables(Entorno e)
    {
        var d = e.DatosCompletos(e.IdFaenaElegible);
        d.DatosProyecto["CostoMinaTon"] = 400;
        return d;
    }

    private static long NoViable(Entorno e) => e.Solicitudes.GuardarBorrador(null, DatosNoViables(e), e.Sesion(e.IdIngeniero)).IdSolicitud;

    [Fact]
    public void Un_proyecto_no_viable_queda_en_borrador_y_se_envia_a_revision_como_cualquier_otro()
    {
        var e = new Entorno();
        var a = Servicio(e);
        long id = NoViable(e);

        Assert.False(e.Solicitudes.Viable(id));
        Assert.Equal(EstadosSolicitud.Borrador, e.Db.Tabla<SolicitudCredito>().Single(s => s.Id == id).Estado);
        Assert.Empty(a.Historial(id));

        var r = a.Enviar(id, e.Sesion(e.IdIngeniero));
        Assert.Equal(EstadosSolicitud.EnRevision, r.Estado);
        Assert.Contains("no es viable", r.Mensaje);
        Assert.Contains("NO VIABLE", Assert.Single(r.Eventos).Comentario);
        Assert.Contains(id, a.PendientesDe(e.IdJefeCopiapo));
    }

    [Fact]
    public void El_jefe_propone_el_rechazo_y_el_subgerente_lo_cierra()
    {
        var e = new Entorno();
        var a = Servicio(e);
        long id = NoViable(e);
        var causal = e.Db.Tabla<CausalRechazo>().OrderBy(c => c.Id).First();
        a.Enviar(id, e.Sesion(e.IdIngeniero));

        // nadie puede aprobar un proyecto no viable
        Assert.Throws<ErrorNegocio>(() => a.Decidir(id, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Aprobar, "Conforme."));
        a.Decidir(id, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Rechazar, "Costos de extracción muy altos.", causal.Id);
        var s = e.Db.Tabla<SolicitudCredito>().Single(x => x.Id == id);
        Assert.Equal(EstadosSolicitud.EnRevision, s.Estado);   // el Jefe no lo cierra: lo propone
        Assert.Throws<ErrorNegocio>(() => a.Decidir(id, e.Sesion(Subgerente(e)), ServicioAprobaciones.Aprobar, "Conforme."));

        var r = a.Decidir(id, e.Sesion(Subgerente(e)), ServicioAprobaciones.Rechazar, "Se confirma: no es viable.", causal.Id);
        s = e.Db.Tabla<SolicitudCredito>().Single(x => x.Id == id);
        Assert.Equal(EstadosSolicitud.Rechazada, s.Estado);
        Assert.Equal(causal.Id, s.IdCausal);
        Assert.NotNull(s.FechaDictamen);
        Assert.Equal("DICTAMEN", Assert.Single(r.Eventos).Tipo);
        Assert.Equal(["Jefe de Oficina", "Subgerente"], a.Historial(id).Select(h => h.NivelNombre).ToArray());
        Assert.Contains(e.Db.Tabla<Auditoria>(), x => x.Accion == "DECISION_RECHAZADA" && x.IdSolicitud == id && x.Detalle!.Contains("propone el rechazo"));

        var pdf = new ServicioDictamen(e.Db, e.Solicitudes, a, e.Plantillas, e.Auditoria).Generar(id, e.Sesion(e.IdIngeniero))!.Value.Contenido;
        var texto = DictamenTests.Contenido(pdf);
        Assert.Contains(Enami.Dominio.Exportacion.DocumentoPdf.Cadena("Evaluación rechazada · proyecto no viable"), texto);
        Assert.DoesNotContain("Cerrada como no viable", texto);
    }

    [Fact]
    public void Si_el_jefe_lo_observa_el_ingeniero_corrige_los_datos_y_lo_reenvia()
    {
        var e = new Entorno();
        var a = Servicio(e);
        long id = NoViable(e);
        a.Enviar(id, e.Sesion(e.IdIngeniero));
        var r = a.Decidir(id, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Observar, "El costo de extracción parece mal digitado.");
        var aviso = Assert.Single(r.Eventos);
        Assert.Equal("OBSERVADA", aviso.Tipo);   // el correo al ingeniero lleva la observación del Jefe
        Assert.Contains("mal digitado", aviso.Comentario);

        // el ingeniero corrige el dato en la misma evaluación, que vuelve a ser viable, y la reenvía
        e.Solicitudes.GuardarBorrador(id, e.DatosCompletos(e.IdFaenaElegible), e.Sesion(e.IdIngeniero));
        Assert.True(e.Solicitudes.Viable(id));
        a.Enviar(id, e.Sesion(e.IdIngeniero));
        Assert.Equal(EstadosSolicitud.EnRevision, e.Db.Tabla<SolicitudCredito>().Single(x => x.Id == id).Estado);
        Assert.Contains(id, a.PendientesDe(e.IdJefeCopiapo));
    }

    [Fact]
    public void Una_evaluacion_no_viable_que_ya_estaba_en_revision_no_se_puede_aprobar_ni_desde_el_correo()
    {
        var e = new Entorno();
        var a = Servicio(e);
        long id = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible), e.Sesion(e.IdIngeniero)).IdSolicitud;
        a.Enviar(id, e.Sesion(e.IdIngeniero));
        // caso de las evaluaciones enviadas antes de esta regla: el cálculo guardado resulta no viable
        var resultado = e.Db.Tabla<ResultadoCalculo>().Single(r => r.IdSolicitud == id);
        int idCosto = e.Db.Tabla<VariablePlantilla>().Single(v => v.IdPlantilla == resultado.IdPlantilla && v.Codigo == "CostoMinaTon").Id;
        e.Db.Tabla<ValorEntrada>().Single(v => v.IdResultado == resultado.Id && v.IdVariable == idCosto).Valor = 400;
        e.Db.Guardar();
        Assert.False(e.Solicitudes.Viable(id));

        Assert.Contains("no es viable", Assert.Throws<ErrorNegocio>(() => a.DecidirPorCorreo(id, "jefe.copiapo@enami.cl", "Aprobar", null)).Message);
        Assert.Throws<ErrorNegocio>(() => a.Decidir(id, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Aprobar, "Conforme."));
        // sí se puede observar (para que el ingeniero corrija) o rechazar con su causal
        a.Decidir(id, e.Sesion(e.IdJefeCopiapo), ServicioAprobaciones.Observar, "Revise el costo de extracción.");
        Assert.Equal(EstadosSolicitud.Observada, e.Db.Tabla<SolicitudCredito>().Single(s => s.Id == id).Estado);
    }
}
