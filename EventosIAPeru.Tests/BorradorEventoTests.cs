using EventosIAPeru.API.Controllers;
using EventosIAPeru.API.Middleware;
using EventosIAPeru.Core.Core.DTOs;
using EventosIAPeru.Core.Core.Entities;
using EventosIAPeru.Core.Core.Interfaces;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace EventosIAPeru.Tests;

public class BorradorEventoTests
{
    private const string Email = "organizador@ejemplo.com";
    private const string Descripcion = "Taller en Casa Cultural, Av. Lima 123, para 30 personas. https://ejemplo.com/taller.png";

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SoloAplicaDatosDelModeloQuePuedeUsarElFormulario(bool propuestaValida)
    {
        var modelo = new Mock<IChatClient>();
        var respuesta = propuestaValida
            ? """
              {"nombre":"Taller cultural","descripcion":"Taller práctico en Casa Cultural.\n\nLa propuesta explora técnicas del área mediante ejemplos.\n\nEstá dirigida a personas interesadas en empezar.","categoriaId":7,
               "fechaInicio":"2090-04-17T10:00","fechaFin":"2090-04-17T12:00","sede":"Casa Cultural",
               "direccion":"Av. Lima 123","aforoTotal":30,"precio":0,"imagenUrl":"https://ejemplo.com/taller.png"}
              """
            : """
              {"nombre":"Taller cultural","descripcion":"Taller práctico.","categoriaId":999,
               "fechaInicio":"2090-04-17T10:00","fechaFin":"2090-04-17T09:00","sede":"Lugar inventado",
               "direccion":"Calle falsa 15","aforoTotal":-1,"precio":-20,"imagenUrl":"https://ejemplo.com/otra.png"}
              """;
        modelo.Setup(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, respuesta)));

        var resultado = await Controlador(modelo.Object, organizador: true)
            .Proponer(new(Descripcion), CancellationToken.None);
        var datos = Assert.IsType<BorradorEventoController.Borrador>(Assert.IsType<OkObjectResult>(resultado).Value);

        if (propuestaValida)
            Assert.Equal("Taller práctico en Casa Cultural. La propuesta explora técnicas del área mediante ejemplos. Está dirigida a personas interesadas en empezar.",
                datos.Descripcion);
        Assert.Equal("2090-04-17T10:00", datos.FechaInicio);
        Assert.Equal(propuestaValida ? "2090-04-17T12:00" : null, datos.FechaFin);
        Assert.Equal(propuestaValida ? 7 : (int?)null, datos.CategoriaId);
        Assert.Equal(propuestaValida ? "Casa Cultural" : null, datos.Sede);
        Assert.Equal(propuestaValida ? "Av. Lima 123" : null, datos.Direccion);
        Assert.Equal(propuestaValida ? 30 : (int?)null, datos.AforoTotal);
        Assert.Equal(propuestaValida ? 0m : (decimal?)null, datos.Precio);
        Assert.Equal(propuestaValida ? "https://ejemplo.com/taller.png" : null, datos.ImagenUrl);
    }

    [Fact]
    public async Task SoloUnOrganizadorPuedeConsultarAlModelo()
    {
        var modelo = new Mock<IChatClient>(MockBehavior.Strict);
        var resultado = await Controlador(modelo.Object, organizador: false)
            .Proponer(new(Descripcion), CancellationToken.None);

        Assert.Equal(403, Assert.IsType<ObjectResult>(resultado).StatusCode);
        modelo.VerifyNoOtherCalls();
    }

    private static BorradorEventoController Controlador(IChatClient modelo, bool organizador)
    {
        var usuarios = new Mock<IUsuarioRepository>();
        usuarios.Setup(u => u.GetUsuarioByEmail(Email)).ReturnsAsync(new Usuario { UsuarioId = 9, Estado = "ACTIVO" });
        usuarios.Setup(u => u.TieneRol(9, "ORGANIZADOR")).ReturnsAsync(organizador);
        var categorias = new Mock<ICategoriaService>();
        categorias.Setup(c => c.GetCategorias()).ReturnsAsync([new CategoriaDTO { CategoriaId = 7, Nombre = "Cultura" }]);
        var http = new DefaultHttpContext();
        http.Items[IdentidadMiddleware.ClaveEmail] = Email;
        return new(modelo, categorias.Object, usuarios.Object, Mock.Of<IWebHostEnvironment>(),
            NullLogger<BorradorEventoController>.Instance)
        { ControllerContext = new ControllerContext { HttpContext = http } };
    }
}
