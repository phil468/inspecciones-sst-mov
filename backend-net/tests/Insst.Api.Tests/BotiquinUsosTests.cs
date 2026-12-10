using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

public class ApiBotiquinPublicoFactory : ApiSinLimiteFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Botiquines:LimiteDni", "1000");
        builder.UseSetting("Botiquines:LimiteRegistro", "1000");
    }
}

/// <summary>Formulario público de uso (sin sesión) y su validación. Usa Paula, trabajadora sin usuario.</summary>
[Collection("api")]
public class BotiquinUsosTests : IClassFixture<ApiBotiquinPublicoFactory>
{
    private const string EmailVera = "vera.usos@prueba.test";
    private const string DniPaula = "80808080";
    private const string DniCesado = "80808081";
    private readonly HttpClient _client;
    private readonly ApiBotiquinPublicoFactory _factory;

    public BotiquinUsosTests(ApiBotiquinPublicoFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        if (db.Users.Any(u => u.Email == EmailVera)) return;
        var permisos = db.Permissions.Where(p => p.Name.StartsWith("botiquines.")).ToList();
        db.AddRange(
            new User
            {
                Name = "Vera", Email = EmailVera, Password = BaseDePruebaFixture.HashLaravel,
                UserRoles = [new UserRole { Role = new Role { Name = "Botiquines Vera", RolePermissions = permisos.Select(p => new RolePermission { Permission = p }).ToList() } }],
            },
            new Personal { Dni = DniPaula, Nombres = "Paula Rosa", ApellidoPaterno = "Quispe", ApellidoMaterno = "Torres" },
            new Personal { Dni = DniCesado, Nombres = "Cesar", ApellidoPaterno = "Cesado", Cesado = 1 },
            new Botiquin { Codigo = "T-USO-1", Tipo = "portatil", Placa = "USO-1" },
            new Botiquin { Codigo = "T-USO-2", Tipo = "portatil", Placa = "USO-2" },
            new Botiquin { Codigo = "T-USO-3", Tipo = "portatil", Placa = "USO-3" },
            new Botiquin { Codigo = "T-USO-OFF", Tipo = "portatil", Placa = "USO-9", Activo = false });
        db.SaveChanges();
    }

    private async Task<(HttpStatusCode Status, JsonElement Json, string Texto)> Enviar(HttpMethod metodo, string url, object? cuerpo = null, string? token = null)
    {
        using var req = new HttpRequestMessage(metodo, "/api/v1/" + url);
        if (token is not null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        var res = await _client.SendAsync(req);
        var texto = await res.Content.ReadAsStringAsync();
        return (res.StatusCode, texto.StartsWith('{') ? JsonDocument.Parse(texto).RootElement.Clone() : default, texto);
    }

    private async Task<string> Login(string email) =>
        (await Enviar(HttpMethod.Post, "auth/login", new { email, password = BaseDePruebaFixture.Password }))
            .Json.GetProperty("data").GetProperty("token").GetString()!;

    private async Task<long> PrimerInsumo(string codigo) =>
        (await Enviar(HttpMethod.Get, $"publico/botiquines/{codigo}")).Json
            .GetProperty("data").GetProperty("insumos")[0].GetProperty("id").GetInt64();

    [Fact]
    public async Task Sin_sesion_registra_el_uso_y_la_inspectora_lo_valida()
    {
        var (s, json, _) = await Enviar(HttpMethod.Get, "publico/botiquines/t-uso-1");
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal("T-USO-1", json.GetProperty("data").GetProperty("codigo").GetString());
        var insumo = json.GetProperty("data").GetProperty("insumos")[0].GetProperty("id").GetInt64();

        // Solo el primer nombre y la inicial: ni apellidos ni correo.
        var (_, _, persona) = await Enviar(HttpMethod.Post, "publico/botiquines/T-USO-1/persona", new { dni = DniPaula });
        Assert.Contains("Paula Q.", persona);
        Assert.DoesNotContain("Quispe", persona);

        var uso = new { dni = DniPaula, descripcion = "Corte leve en la mano", items = new[] { new { insumo_id = insumo, cantidad = 2 } } };
        Assert.Equal(HttpStatusCode.Created, (await Enviar(HttpMethod.Post, "publico/botiquines/T-USO-1/usos", uso)).Status);
        // El mismo envío repetido no se duplica.
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Post, "publico/botiquines/T-USO-1/usos", uso)).Status);

        var vera = await Login(EmailVera);
        var lista = (await Enviar(HttpMethod.Get, "botiquin-usos?estado=pendiente", token: vera)).Json;
        var fila = Assert.Single(lista.GetProperty("data").EnumerateArray(), u => u.GetProperty("codigo").GetString() == "T-USO-1");
        Assert.Equal("Paula Rosa Quispe Torres", fila.GetProperty("persona").GetString());
        Assert.Equal(2, fila.GetProperty("items")[0].GetProperty("cantidad").GetInt32());
        var id = fila.GetProperty("id").GetInt64();

        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Post, $"botiquin-usos/{id}/validar", new { }, vera)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await Enviar(HttpMethod.Post, $"botiquin-usos/{id}/validar", new { }, vera)).Status);
        var detalle = (await Enviar(HttpMethod.Get, $"botiquin-usos/{id}", token: vera)).Json.GetProperty("data");
        Assert.Equal("validado", detalle.GetProperty("estado").GetString());
        Assert.Equal("Vera", detalle.GetProperty("validado_por").GetString());
    }

    [Fact]
    public async Task Rechaza_lo_que_no_es_valido()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, "publico/botiquines/T-USO-OFF")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Get, "publico/botiquines/NO-EXISTE")).Status);
        var insumo = await PrimerInsumo("T-USO-2");
        const string url = "publico/botiquines/T-USO-2/usos";
        var item = new[] { new { insumo_id = insumo, cantidad = 1 } };
        Assert.Equal(HttpStatusCode.NotFound, (await Enviar(HttpMethod.Post, url, new { dni = DniCesado, descripcion = "Prueba de uso", items = item })).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, url, new { dni = DniPaula, descripcion = "", items = item })).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, url, new { dni = DniPaula, descripcion = "Prueba de uso", items = Array.Empty<object>() })).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, url,
            new { dni = DniPaula, descripcion = "Prueba de uso", items = new[] { new { insumo_id = 999999, cantidad = 1 } } })).Status);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, url,
            new { dni = DniPaula, descripcion = "Prueba de uso", items = new[] { new { insumo_id = insumo, cantidad = -1 } } })).Status);

        // Sin sesión o sin permiso no se ven ni se validan los usos.
        Assert.Equal(HttpStatusCode.Unauthorized, (await Enviar(HttpMethod.Get, "botiquin-usos")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await Enviar(HttpMethod.Get, "botiquin-usos", token: await Login(BaseDePruebaFixture.EmailActivo))).Status);
    }

    [Fact]
    public async Task El_rechazo_pide_un_motivo()
    {
        var insumo = await PrimerInsumo("T-USO-3");
        await Enviar(HttpMethod.Post, "publico/botiquines/T-USO-3/usos",
            new { dni = DniPaula, descripcion = "Registro equivocado", items = new[] { new { insumo_id = insumo, cantidad = 1 } } });
        var vera = await Login(EmailVera);
        var lista = (await Enviar(HttpMethod.Get, "botiquin-usos?estado=pendiente", token: vera)).Json;
        var id = lista.GetProperty("data").EnumerateArray().Single(u => u.GetProperty("codigo").GetString() == "T-USO-3").GetProperty("id").GetInt64();
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Enviar(HttpMethod.Post, $"botiquin-usos/{id}/rechazar", new { motivo = " " }, vera)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Enviar(HttpMethod.Post, $"botiquin-usos/{id}/rechazar", new { motivo = "No ocurrió" }, vera)).Status);
    }

    [Fact]
    public async Task Probar_muchos_DNI_se_bloquea()
    {
        using var estricta = _factory.WithWebHostBuilder(b => b.UseSetting("Botiquines:LimiteDni", "8"));
        using var cliente = estricta.CreateClient();
        HttpStatusCode ultimo = HttpStatusCode.OK;
        // Hasta 20 por si justo cambia el minuto a mitad de la prueba.
        for (var i = 0; i < 20 && ultimo != HttpStatusCode.TooManyRequests; i++)
            ultimo = (await cliente.PostAsJsonAsync("/api/v1/publico/botiquines/T-USO-1/persona", new { dni = $"999999{i:00}" })).StatusCode;
        Assert.Equal(HttpStatusCode.TooManyRequests, ultimo);
    }
}
