using EventosIAPeru.Core.Shared;

namespace EventosIAPeru.Tests;

/// <summary>US-16: el chat reconoce cuándo el usuario quiere reservar o consultar sus reservas.</summary>
public class IntencionChatTests
{
    [Theory]
    [InlineData("quiero comprar 3 entradas de concurso de marinera norteña", true, false, 3, null)]
    [InlineData("Quiero RESERVAR dos entradas para el festival", true, false, 2, null)]
    [InlineData("Eventos para 3 por hasta S/ 120", false, false, 3, 120)]
    [InlineData("reservar para 4 personas algo de rock con máximo 200 soles", true, false, 4, 200)]
    [InlineData("¿Cuáles son mis próximas reservas?", false, true, null, null)]
    [InlineData("¿Qué eventos hay este fin de semana?", false, false, null, null)]
    [InlineData("busco algo para el sábado a las 8 pm", false, false, null, null)]
    public void Reconoce_la_intencion(string mensaje, bool reservar, bool misReservas, int? cantidad, int? presupuesto)
    {
        var r = IntencionChat.Analizar(mensaje);

        Assert.Equal(reservar, r.QuiereReservar);
        Assert.Equal(misReservas, r.PideMisReservas);
        Assert.Equal(cantidad, r.Cantidad);
        Assert.Equal(presupuesto, (int?)r.PresupuestoSoles);
    }
}
