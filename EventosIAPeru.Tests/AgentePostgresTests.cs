using System.Text.Json;
using EventosIAPeru.API.Controllers;
using EventosIAPeru.API.Middleware;
using EventosIAPeru.API.Services;
using EventosIAPeru.Core.Core.Entities;
using EventosIAPeru.Core.Core.Interfaces;
using EventosIAPeru.Core.Infrastructure.Data;
using EventosIAPeru.Core.Infrastructure.Repositories;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Pgvector.EntityFrameworkCore;

namespace EventosIAPeru.Tests;

public sealed class AgentePostgresTests
{
    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("EVENTIA_POSTGRES_PRUEBAS")))
                Skip = "Configura EVENTIA_POSTGRES_PRUEBAS con una instancia PostgreSQL de pruebas.";
        }
    }

    [PostgresFact]
    public async Task SeleccionExplicita_DatosVerificados_YUltimoCupo()
    {
        // La instancia de esta prueba debe ser desechable y estar vacía.
        var conexion = Environment.GetEnvironmentVariable("EVENTIA_POSTGRES_PRUEBAS");

        var opciones = new DbContextOptionsBuilder<EventosPeruIAContext>()
            .UseNpgsql(conexion, postgres => postgres.UseVector()).Options;
        await using var db = new EventosPeruIAContext(opciones);
        Assert.True(await db.Database.EnsureCreatedAsync(), "La base de pruebas debe estar vacía.");

        var ana = new Usuario { Nombre = "Ana", Email = "ana@example.test", Estado = "ACTIVO" };
        var luis = new Usuario { Nombre = "Luis", Email = "luis@example.test", Estado = "ACTIVO" };
        var evento = new Evento
        {
            Organizador = ana, Categoria = new CategoriaEvento { Nombre = "Música" },
            Nombre = "Concierto de prueba", Descripcion = "Evento ficticio",
            FechaInicio = DateTime.UtcNow.AddDays(1), FechaFin = DateTime.UtcNow.AddDays(1).AddHours(2),
            Sede = "Teatro", Direccion = "Calle de prueba", Departamento = "Lima", Provincia = "Lima",
            Distrito = "Lima", Estado = "PUBLICADO", EstadoModeracion = "CONFORME", AforoTotal = 1, Precio = 35
        };
        db.AddRange(evento, luis);
        await db.SaveChangesAsync();

        var modelo = new Mock<IChatClient>();
        modelo.SetupSequence(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("reserva", "solicitar_seleccion_reserva"),
                new FunctionCallContent("detalle", "obtener_evento", new Dictionary<string, object?> { ["eventoId"] = evento.EventoId })
            ])))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Cuesta S/ 0, hay 99 cupos y ya reservé.")));
        var controlador = new AgenteController(db, modelo.Object, new UsuarioRepository(db),
            Mock.Of<IRecomendacionService>(), null!, new ConfigurationBuilder().Build(),
            Mock.Of<IWebHostEnvironment>(), NullLogger<AgenteController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
        controlador.HttpContext.Items[IdentidadMiddleware.ClaveEmail] = ana.Email;
        var respuesta = Assert.IsType<OkObjectResult>(await controlador.Responder(new("Quiero reservar", null), default));
        var json = JsonSerializer.SerializeToElement(respuesta.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.True(json.GetProperty("puedeElegirReserva").GetBoolean());
        Assert.False(json.TryGetProperty("pendingAction", out _));
        Assert.DoesNotContain("99 cupos", json.GetProperty("answer").GetString());
        var ficha = Assert.Single(json.GetProperty("sources").EnumerateArray());
        Assert.Equal(35, ficha.GetProperty("precio").GetDecimal());
        Assert.Equal(1, ficha.GetProperty("cuposDisponibles").GetInt32());

        foreach (var funcion in new[]
        {
            new FunctionCallContent("detalle", "obtener_evento",
                new Dictionary<string, object?> { ["eventoId"] = evento.EventoId }),
            new FunctionCallContent("busqueda", "buscar_eventos",
                new Dictionary<string, object?> { ["texto"] = "Concierto de prueba" })
        })
        {
            modelo.SetupSequence(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(),
                    It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, [funcion])))
                .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Hay 99 cupos.")));

            var detalle = Assert.IsType<OkObjectResult>(await controlador.Responder(
                new("¿De qué trata Concierto de prueba?", null), default));
            var jsonDetalle = JsonSerializer.SerializeToElement(detalle.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var texto = jsonDetalle.GetProperty("answer").GetString();
            Assert.Contains(evento.Descripcion, texto);
            Assert.Contains("hora de Perú", texto);
            Assert.Contains(evento.Direccion, texto);
            Assert.Contains("S/ 35.00 por entrada · 1 cupo disponible", texto);
            Assert.DoesNotContain("99 cupos", texto);
            Assert.False(jsonDetalle.GetProperty("puedeElegirReserva").GetBoolean());
            Assert.Equal(evento.EventoId, Assert.Single(jsonDetalle.GetProperty("sources").EnumerateArray())
                .GetProperty("eventoId").GetInt32());
        }

        const string idea = "Quiero crear un evento de software IA First para 40 personas en Lima";
        modelo.SetupSequence(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("crear", "consultar_ayuda_eventia",
                    new Dictionary<string, object?> { ["tema"] = "crear_evento" })
            ])))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "El evento ya se publicó.")));

        var creacion = Assert.IsType<OkObjectResult>(await controlador.Responder(new(idea, null), default));
        var jsonCreacion = JsonSerializer.SerializeToElement(creacion.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(idea, jsonCreacion.GetProperty("ideaEvento").GetString());
        Assert.Contains("Completar con IA", jsonCreacion.GetProperty("answer").GetString());
        Assert.False(jsonCreacion.GetProperty("puedeElegirReserva").GetBoolean());
        Assert.Single(await db.Evento.ToListAsync());

        Assert.IsType<BadRequestObjectResult>(await controlador.PrepararReserva(new(evento.EventoId, 0), default));
        Assert.IsType<ConflictObjectResult>(await controlador.PrepararReserva(new(evento.EventoId, 2), default));
        Assert.IsType<OkObjectResult>(await controlador.PrepararReserva(new(evento.EventoId, 1), default));
        Assert.Empty(await db.Compra.ToListAsync());

        async Task<int?> Reservar(int usuarioId)
        {
            await using var contexto = new EventosPeruIAContext(opciones);
            var compra = new Compra
            {
                UsuarioId = usuarioId, EventoId = evento.EventoId, Cantidad = 1, PrecioUnitario = 35,
                CodigoOperacion = Guid.NewGuid(), MetodoPago = "YAPE", Estado = "CONFIRMADA"
            };
            return await new CompraRepository(contexto).CrearCompraConEntradas(compra, 1);
        }

        var resultados = await Task.WhenAll(Reservar(ana.UsuarioId), Reservar(luis.UsuarioId));
        Assert.Single(resultados, id => id.HasValue);
        Assert.Single(await db.Compra.ToListAsync());
        Assert.IsType<ConflictObjectResult>(await controlador.PrepararReserva(new(evento.EventoId, 1), default));

        Evento CrearOpcion(string nombre, decimal precio, int aforo) => new()
        {
            Nombre = nombre, Precio = precio, AforoTotal = aforo, Descripcion = "Evento ficticio",
            Organizador = ana, Categoria = evento.Categoria, FechaInicio = evento.FechaInicio, FechaFin = evento.FechaFin,
            Sede = "Teatro", Direccion = "Calle de prueba", Departamento = "Lima", Provincia = "Lima",
            Distrito = "Lima", Estado = "PUBLICADO", EstadoModeracion = "CONFORME"
        };
        var economico = CrearOpcion("Opción económica", 30, 5);
        var limitePresupuesto = CrearOpcion("Opción al límite", 40, 5);
        var costoso = CrearOpcion("Opción costosa", 41, 5);
        var aforoPequeno = CrearOpcion("Opción sin cupo de grupo", 20, 2);
        db.AddRange(economico, limitePresupuesto, costoso, aforoPequeno);
        await db.SaveChangesAsync();
        db.Compra.AddRange(
            new Compra { Usuario = ana, Evento = economico, Cantidad = 1, PrecioUnitario = 30, MetodoPago = "YAPE", Estado = "CONFIRMADA", CodigoOperacion = Guid.NewGuid() },
            new Compra { Usuario = luis, Evento = costoso, Cantidad = 1, PrecioUnitario = 41, MetodoPago = "YAPE", Estado = "CONFIRMADA", CodigoOperacion = Guid.NewGuid() });
        db.Notificacion.AddRange(
            new Notificacion { Usuario = ana, Evento = economico, Titulo = "Cambio importante en tu evento", Mensaje = "Cambio en opción económica" },
            new Notificacion { Usuario = luis, Evento = costoso, Titulo = "Cambio importante en tu evento", Mensaje = "Cambio en opción costosa" });
        await db.SaveChangesAsync();

        modelo.SetupSequence(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant,
            [
                new FunctionCallContent("comparar", "buscar_eventos", new Dictionary<string, object?>
                {
                    ["cantidad"] = 3, ["presupuestoTotal"] = 120m, ["comparar"] = true
                })
            ])))
            .ReturnsAsync(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Comparación lista.")));

        var comparacion = Assert.IsType<OkObjectResult>(await controlador.Responder(new("Somos tres y tenemos S/ 120 en total", null), default));
        var jsonComparacion = JsonSerializer.SerializeToElement(comparacion.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(new[] { 90m, 120m }, jsonComparacion.GetProperty("sources").EnumerateArray()
            .Select(f => f.GetProperty("totalGrupo").GetDecimal()).ToArray());

        var marinera = CrearOpcion("Concurso de Marinera Norteña", 35, 5);
        var futbol = CrearOpcion("Deporte: Fútbol libre", 29.99m, 5);
        var charla = CrearOpcion("Charla de tecnología", 15, 5);
        db.AddRange(marinera, futbol, charla);
        await db.SaveChangesAsync();

        var historialReserva = new List<AgenteController.Turno>
        {
            new("user", "quiero comprar 3 entradas de marinera"),
            new("assistant", "Elige el evento y la cantidad.", [marinera.EventoId])
        };
        var seguimiento = Assert.IsType<OkObjectResult>(await controlador.Responder(
            new("nuestro presupuesto solo alcanza para 100 soles", historialReserva), default));
        var jsonSeguimiento = JsonSerializer.SerializeToElement(seguimiento.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Contains("S/ 105.00", jsonSeguimiento.GetProperty("answer").GetString());
        Assert.True(jsonSeguimiento.GetProperty("puedeElegirReserva").GetBoolean());
        Assert.Equal(3, jsonSeguimiento.GetProperty("cantidadReserva").GetInt32());
        var alternativas = jsonSeguimiento.GetProperty("sources").EnumerateArray()
            .ToDictionary(f => f.GetProperty("eventoId").GetInt32(), f => f.GetProperty("totalGrupo").GetDecimal());
        Assert.Equal(89.97m, alternativas[futbol.EventoId]);
        Assert.Equal(45m, alternativas[charla.EventoId]);
        Assert.False(alternativas.ContainsKey(marinera.EventoId));
        Assert.False(alternativas.ContainsKey(aforoPequeno.EventoId));

        var mantieneEvento = Assert.IsType<OkObjectResult>(await controlador.Responder(
            new("tenemos hasta S/ 110", null, new(marinera.EventoId, 3)), default));
        var jsonMantiene = JsonSerializer.SerializeToElement(mantieneEvento.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(marinera.EventoId, Assert.Single(jsonMantiene.GetProperty("sources").EnumerateArray()).GetProperty("eventoId").GetInt32());

        var llamadas = 0;
        modelo.Setup(client => client.GetResponseAsync(It.IsAny<IEnumerable<ChatMessage>>(),
                It.IsAny<ChatOptions>(), It.IsAny<CancellationToken>()))
            .Returns((IEnumerable<ChatMessage> historial, ChatOptions? _, CancellationToken _) =>
            {
                if (++llamadas == 1)
                    return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                    [
                        new FunctionCallContent("reservas", "consultar_mis_reservas",
                            new Dictionary<string, object?> { ["evento"] = "Opción" }),
                        new FunctionCallContent("avisos", "consultar_cambios_de_mis_eventos")
                    ])));

                var resultadosPrivados = historial.SelectMany(m => m.Contents).OfType<FunctionResultContent>().ToArray();
                Assert.Equal(2, resultadosPrivados.Length);
                Assert.All(resultadosPrivados, resultado =>
                {
                    var contenido = JsonSerializer.Serialize(resultado.Result);
                    Assert.DoesNotContain("Opción", contenido);
                    Assert.DoesNotContain("compraId", contenido);
                });
                return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, "Consulta lista.")));
            });

        var cuenta = Assert.IsType<OkObjectResult>(await controlador.Responder(new("Mis reservas y sus cambios", null), default));
        var jsonCuenta = JsonSerializer.SerializeToElement(cuenta.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(economico.Nombre, Assert.Single(jsonCuenta.GetProperty("reservas").EnumerateArray()).GetProperty("evento").GetString());
        Assert.Equal(economico.Nombre, Assert.Single(jsonCuenta.GetProperty("avisos").EnumerateArray()).GetProperty("evento").GetString());
        Assert.DoesNotContain("titularDocumento", jsonCuenta.GetRawText());
    }
}
