using Enami.Dominio.Servicios;

namespace Enami.Pruebas;

/// <summary>Fecha del dólar en la evaluación: el ingeniero elige el día y el cálculo usa el dólar observado de ese día.</summary>
public class FechaDolarTests
{
    [Fact]
    public void El_calculo_usa_el_dolar_de_la_fecha_elegida_y_lo_conserva_al_retomar_la_evaluacion()
    {
        var e = new Entorno();
        var d = e.DatosCompletos(e.IdFaenaElegible);
        d.FechaDolar = new DateTime(2026, 11, 22);          // domingo: se usa el dólar del viernes
        d.FechaValorDolar = new DateTime(2026, 11, 20);
        d.ValorDolar = 999.5;
        d.FuenteDolar = "Banco Central de Chile";
        long id = e.Solicitudes.GuardarBorrador(null, d, e.Sesion(e.IdIngeniero)).IdSolicitud;

        var detalle = e.Solicitudes.Obtener(id, e.Sesion(e.IdIngeniero))!;
        Assert.Equal(999.5m, detalle.UltimoResultado!.Valores["Dolar"]);
        Assert.Equal(999.5, detalle.Datos.ValorDolar);
        Assert.Equal(new DateTime(2026, 11, 22), detalle.Datos.FechaDolar);
        Assert.Equal(new DateTime(2026, 11, 20), detalle.Datos.FechaValorDolar);
        Assert.Equal("Banco Central de Chile", detalle.Datos.FuenteDolar);
        // los códigos reservados no se mezclan con los campos del formulario
        Assert.DoesNotContain(detalle.Datos.DatosProyecto.Keys, k => k.StartsWith('_'));
        Assert.DoesNotContain(detalle.Datos.Textos.Keys, k => k.StartsWith('_'));
    }

    [Fact]
    public void Sin_fecha_elegida_se_usa_el_ultimo_dolar_registrado_y_una_fecha_futura_se_rechaza()
    {
        var e = new Entorno();
        var ultimo = e.Parametros.Ultimos()["Dolar"].Valor;
        long id = e.Solicitudes.GuardarBorrador(null, e.DatosCompletos(e.IdFaenaElegible), e.Sesion(e.IdIngeniero)).IdSolicitud;
        Assert.Equal((decimal)ultimo, decimal.Round(e.Solicitudes.Obtener(id, e.Sesion(e.IdIngeniero))!.UltimoResultado!.Valores["Dolar"], 6));

        var futura = e.DatosCompletos(e.IdFaenaElegible);
        futura.FechaDolar = DateTime.Today.AddDays(3);
        futura.ValorDolar = 950;
        Assert.Throws<ErrorNegocio>(() => e.Solicitudes.GuardarBorrador(null, futura, e.Sesion(e.IdIngeniero)));
    }
}
