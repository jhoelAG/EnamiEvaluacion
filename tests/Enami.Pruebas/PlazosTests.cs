using Enami.Dominio.Modelo;
using Enami.Dominio.Servicios;

namespace Enami.Pruebas;

/// <summary>
/// Plazos de aprobación (RF-22, HU-14): recordatorio al aprobador y escalamiento al nivel superior cuando vence el plazo,
/// y envío del dictamen en PDF al productor (RF-24, HU-15).
/// </summary>
public class PlazosTests
{
    // lunes 23-11-2026 a las 09:00: la evaluación llega al Jefe de Oficina
    private static readonly DateTime Asignada = new(2026, 11, 23, 9, 0, 0);

    private static (ServicioAprobaciones A, ServicioPlazos P) Servicios(Entorno e, OpcionesPlazos? o = null)
    {
        var a = new ServicioAprobaciones(e.Db, e.Solicitudes, e.Auditoria);
        return (a, new ServicioPlazos(e.Db, a, e.Auditoria, o));
    }

    private static long EnviadaAlJefe(Entorno e, ServicioAprobaciones a)
    {
        long id = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible), e.Sesion(e.IdIngeniero)).IdSolicitud;
        a.Enviar(id, e.Sesion(e.IdIngeniero));
        foreach (var x in e.Db.Tabla<Aprobacion>().Where(x => x.IdSolicitud == id)) x.FechaAsignacion = Asignada;
        e.Db.Guardar();
        return id;
    }

    [Fact]
    public void Con_el_plazo_vencido_recuerda_al_Jefe_una_sola_vez_y_luego_escala_al_Subgerente()
    {
        var e = new Entorno();
        var (a, p) = Servicios(e);
        long id = EnviadaAlJefe(e, a);

        // martes 17:30: 17,5 horas hábiles, aún dentro del plazo de 18
        Assert.Empty(p.Revisar(new DateTime(2026, 11, 24, 17, 30, 0)));

        // miércoles 09:30: 18,5 horas hábiles, se recuerda al Jefe de Oficina
        var recordatorio = Assert.Single(p.Revisar(new DateTime(2026, 11, 25, 9, 30, 0)));
        Assert.Equal("RECORDATORIO", recordatorio.Tipo);
        Assert.Equal("jefe.copiapo@enami.cl", recordatorio.Aprobador!.Correo);
        Assert.Equal(18.5, recordatorio.HorasPendiente);
        // repetir la revisión no repite el aviso
        Assert.Empty(p.Revisar(new DateTime(2026, 11, 25, 10, 0, 0)));

        // jueves 17:30: 35,5 horas hábiles, se escala al Subgerente, que recibe el nombre de quien no ha decidido
        var escalada = Assert.Single(p.Revisar(new DateTime(2026, 11, 26, 17, 30, 0)));
        Assert.Equal("ESCALAMIENTO", escalada.Tipo);
        Assert.Equal("subgerente@enami.cl", escalada.Aprobador!.Correo);
        Assert.Equal("jefe.copiapo@enami.cl", escalada.Responsable!.Correo);
        Assert.Empty(p.Revisar(new DateTime(2026, 11, 27, 9, 0, 0)));

        // escalar no cambia quién decide; los dos avisos quedan en la auditoría a nombre de BOT-03
        Assert.Contains(id, a.PendientesDe(e.IdJefeCopiapo));
        Assert.Equal(2, e.Db.Tabla<Auditoria>().Count(x => x.IdSolicitud == id && x.Robot == "BOT-03" &&
            (x.Accion == ServicioPlazos.AccionRecordatorio || x.Accion == ServicioPlazos.AccionEscalamiento)));
        var estado = p.Estado(id, new DateTime(2026, 11, 26, 17, 30, 0))!;
        Assert.True(estado.Vencido && estado.Recordatorio && estado.Escalada);
    }

    [Fact]
    public void El_atraso_del_Subgerente_se_escala_a_la_Jefatura_de_Fomento()
    {
        var e = new Entorno();
        var (a, p) = Servicios(e);
        long id = EnviadaAlJefe(e, a);
        a.DecidirPorCorreo(id, "jefe.copiapo@enami.cl", "Aprobar", null);
        foreach (var x in e.Db.Tabla<Aprobacion>().Where(x => x.IdSolicitud == id && x.FechaDecision == null)) x.FechaAsignacion = Asignada;
        e.Db.Guardar();

        var avisos = p.Revisar(new DateTime(2026, 11, 27, 17, 30, 0));
        Assert.Equal(["RECORDATORIO", "ESCALAMIENTO"], avisos.Select(x => x.Tipo));
        Assert.Equal("subgerente@enami.cl", avisos[0].Aprobador!.Correo);
        Assert.Equal("jefatura@enami.cl", avisos[1].Aprobador!.Correo);
    }

    [Fact]
    public void Una_evaluacion_decidida_o_con_los_plazos_desactivados_no_genera_avisos()
    {
        var e = new Entorno();
        var (a, p) = Servicios(e);
        long id = EnviadaAlJefe(e, a);
        Assert.Empty(Servicios(e, new OpcionesPlazos { Activo = false }).P.Revisar(new DateTime(2026, 11, 30, 9, 0, 0)));

        a.DecidirPorCorreo(id, "jefe.copiapo@enami.cl", "Observar", "Falta el presupuesto.");
        Assert.Empty(p.Revisar(new DateTime(2026, 11, 30, 9, 0, 0)));
        Assert.Null(p.Estado(id, new DateTime(2026, 11, 30, 9, 0, 0)));
    }

    [Fact]
    public void El_dictamen_se_envia_al_productor_en_PDF_y_queda_en_la_auditoria_a_nombre_de_BOT_04()
    {
        var e = new Entorno();
        var (a, _) = Servicios(e);
        var d = new ServicioDictamen(e.Db, e.Solicitudes, a, e.Plantillas, e.Auditoria);
        var productor = e.Db.Tabla<Productor>().Single(x => x.Rut == "12345678-5");
        productor.Correo = "juan.perez@ejemplo.cl";
        e.Db.Guardar();
        long id = EnviadaAlJefe(e, a);

        // en revisión todavía no hay dictamen que enviar
        Assert.Null(d.GenerarParaEnvio(id));

        a.DecidirPorCorreo(id, "jefe.copiapo@enami.cl", "Aprobar", null);
        var r = a.DecidirPorCorreo(id, "subgerente@enami.cl", "Aprobar", null);
        var dictamen = Assert.Single(r.Eventos);
        Assert.Equal("DICTAMEN", dictamen.Tipo);
        Assert.Equal("juan.perez@ejemplo.cl", dictamen.CorreoProductor);

        var pdf = d.GenerarParaEnvio(id)!.Value;
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(pdf.Contenido, 0, 4));
        Assert.Contains("BOT-04", DictamenTests.Contenido(pdf.Contenido));
        Assert.Contains(e.Db.Tabla<Auditoria>(), x => x.Accion == "DICTAMEN_PDF" && x.Robot == "BOT-04" && x.IdUsuario == null && x.IdSolicitud == id);
    }
}
