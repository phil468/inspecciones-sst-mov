using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Insst.Api.Data;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Insst.Api.Tests;

[Collection("api")]
public class SyncSubidaTests : IClassFixture<ApiSinLimiteFactory>
{
    // PNG de 1×1 píxel, válido.
    private const string Png = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNkYPhfDwAChwGA60e6kgAAAABJRU5ErkJggg==";

    private readonly ApiSinLimiteFactory _factory;
    private readonly HttpClient _client;
    private readonly long _empresaId;
    private readonly long _luisId;

    public SyncSubidaTests(ApiSinLimiteFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();

        // Personal propio de estas pruebas, para no cambiar lo que ven las de descarga.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _empresaId = db.Empresas.Select(e => e.Id).First();
        var luis = db.Personal.FirstOrDefault(p => p.Nombres == "Luis");
        if (luis is null)
        {
            luis = new Personal { Nombres = "Luis", ApellidoPaterno = "Ramos", EmpresaId = _empresaId };
            db.Personal.Add(luis);
            db.SaveChanges();
        }
        _luisId = luis.Id;
    }

    private async Task<string> Login(string email)
    {
        var res = await _client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = BaseDePruebaFixture.Password });
        res.EnsureSuccessStatusCode();
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement
            .GetProperty("data").GetProperty("token").GetString()!;
    }

    private async Task<(HttpStatusCode Status, JsonElement Json)> Enviar(HttpMethod metodo, string url, string token, object? cuerpo = null)
    {
        using var req = new HttpRequestMessage(metodo, url);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (cuerpo is not null) req.Content = JsonContent.Create(cuerpo);
        var res = await _client.SendAsync(req);
        return (res.StatusCode, JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement.Clone());
    }

    private Task<(HttpStatusCode Status, JsonElement Json)> Subir(string token, params object[] inspecciones) =>
        Enviar(HttpMethod.Post, "/api/v1/sync/inspecciones", token, new { inspecciones });

    private object Inspeccion(string localId, long? version = null, string? updatedAt = null, object[]? resultados = null) => new
    {
        local_id = localId,
        empresa_id = _empresaId,
        tipo_inspeccion = "Planeada",
        vigencia_desde = "2026-04-01T05:00:00.000Z",
        vigencia_hasta = "2026-04-30T05:00:00.000Z",
        numero_registro = "SUB-" + localId[..8],
        fecha_hora_inspeccion = "2026-04-10T15:30:00.000Z",
        updated_at = updatedAt ?? "2026-04-10T16:00:00.000Z",
        version,
        // Campos que envía la app y el servidor ignora.
        id = 999,
        sync_status = "pending",
        areas = Array.Empty<object>(),
        inspectores = new object[] { new { personal_id = _luisId, fecha_firma = "2026-04-10", firma_digital = "firma-luis" } },
        resultados = resultados ?? [Hallazgo(Guid.NewGuid().ToString())],
    };

    private object Hallazgo(string localId, string? fotoInicial = null, string nivel = "Alto") => new
    {
        local_id = localId,
        descripcion = "Cable expuesto",
        nivel_riesgo = nivel,
        estado = "Pendiente",
        fecha_cierre = "2026-04-20T05:00:00.000Z",
        registro_fotografico_inicial = fotoInicial,
        visores = new object[] { new { personal_id = _luisId } },
        responsablesLevantamiento = new object[] { new { id = _luisId } },
    };

    private static JsonElement Sincronizado(JsonElement json) =>
        Assert.Single(json.GetProperty("data").GetProperty("sincronizados").EnumerateArray());

    private static JsonElement ConError(JsonElement json) =>
        Assert.Single(json.GetProperty("data").GetProperty("errores").EnumerateArray());

    private async Task<JsonElement> Descargar(string token, string localId)
    {
        var (status, json) = await Enviar(HttpMethod.Get, $"/api/v1/sync/inspecciones/show/{localId}", token);
        Assert.Equal(HttpStatusCode.OK, status);
        return json.GetProperty("data");
    }

    [Fact]
    public async Task Crea_una_inspeccion_con_sus_relaciones_y_su_foto()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();

        var (status, json) = await Subir(token, Inspeccion(localId, resultados: [Hallazgo(hallazgo, Png)]));

        Assert.Equal(HttpStatusCode.OK, status);
        var ok = Sincronizado(json);
        Assert.Equal(localId, ok.GetProperty("local_id").GetString());
        Assert.Equal(1, ok.GetProperty("version").GetInt64());
        Assert.Equal(1, json.GetProperty("summary").GetProperty("sincronizados").GetInt32());

        var guardada = await Descargar(token, localId);
        Assert.Equal("2026-04-10T15:30:00.000000Z", guardada.GetProperty("fecha_hora_inspeccion").GetString());
        Assert.Equal("2026-04-10T16:00:00.000000Z", guardada.GetProperty("updated_at").GetString());
        var inspector = Assert.Single(guardada.GetProperty("inspectores").EnumerateArray());
        Assert.Equal("firma-luis", inspector.GetProperty("pivot").GetProperty("firma_digital").GetString());

        var resultado = Assert.Single(guardada.GetProperty("resultados").EnumerateArray());
        Assert.Equal("2026-04-20T00:00:00.000000Z", resultado.GetProperty("fecha_cierre").GetString());
        Assert.Single(resultado.GetProperty("visores").EnumerateArray());
        Assert.Single(resultado.GetProperty("responsables_levantamiento").EnumerateArray());

        var ruta = resultado.GetProperty("registro_fotografico_inicial").GetString()!;
        Assert.Matches($"^inspecciones/fotos_iniciales/inicial_{hallazgo}_[A-Za-z0-9]{{10}}\\.png$", ruta);
        Assert.True(File.Exists(Path.Combine(ApiFactory.CarpetaFotos, ruta)));
    }

    [Fact]
    public async Task Actualiza_con_la_version_correcta_y_detecta_el_conflicto_con_una_vieja()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();
        var v1 = Sincronizado((await Subir(token, Inspeccion(localId, resultados: [Hallazgo(hallazgo)]))).Json)
            .GetProperty("version").GetInt64();

        // Otro dispositivo guarda con la versión al día: la versión sube.
        var (_, segunda) = await Subir(token, Inspeccion(localId, version: v1, resultados: [Hallazgo(hallazgo, nivel: "Medio")]));
        var v2 = Sincronizado(segunda).GetProperty("version").GetInt64();
        Assert.True(v2 > v1);

        // Un dispositivo con la versión anterior recibe un conflicto y no pisa los cambios.
        var (_, tercera) = await Subir(token, Inspeccion(localId, version: v1, resultados: [Hallazgo(hallazgo, nivel: "Bajo")]));
        var conflicto = ConError(tercera);
        Assert.True(conflicto.GetProperty("conflict").GetBoolean());
        Assert.Equal(v2, conflicto.GetProperty("server_version").GetInt64());

        var guardada = await Descargar(token, localId);
        Assert.Equal("Medio", guardada.GetProperty("resultados")[0].GetProperty("nivel_riesgo").GetString());
    }

    [Fact]
    public async Task Sin_version_usa_la_fecha_para_detectar_el_conflicto()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        await Subir(token, Inspeccion(localId, updatedAt: "2026-04-10T16:00:00Z"));

        var (_, json) = await Subir(token, Inspeccion(localId, updatedAt: "2026-04-10T15:00:00Z"));

        Assert.True(ConError(json).GetProperty("conflict").GetBoolean());
    }

    /// <summary>En Laravel, enviar el local_id de un hallazgo ajeno lo movía a la otra inspección.</summary>
    [Fact]
    public async Task Rechaza_un_hallazgo_que_pertenece_a_otra_inspeccion()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var original = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();
        await Subir(token, Inspeccion(original, resultados: [Hallazgo(hallazgo)]));

        var intrusa = Guid.NewGuid().ToString();
        var (_, json) = await Subir(token, Inspeccion(intrusa, resultados: [Hallazgo(hallazgo)]));

        Assert.Contains("otra inspección", ConError(json).GetProperty("message").GetString());
        var guardada = await Descargar(token, original);
        Assert.Equal(hallazgo, guardada.GetProperty("resultados")[0].GetProperty("local_id").GetString());
    }

    /// <summary>Una ruta en texto no puede apuntar a la foto de otro hallazgo.</summary>
    [Fact]
    public async Task Ignora_una_ruta_de_foto_que_no_era_la_del_hallazgo()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();
        await Subir(token, Inspeccion(localId, resultados: [Hallazgo(hallazgo, Png)]));
        var guardada = await Descargar(token, localId);
        var rutaPropia = guardada.GetProperty("resultados")[0].GetProperty("registro_fotografico_inicial").GetString();
        var version = guardada.GetProperty("version").GetInt64();

        // Reenviar la misma ruta la conserva; una ruta ajena se ignora.
        await Subir(token, Inspeccion(localId, version: version, resultados: [Hallazgo(hallazgo, "inspecciones/fotos_iniciales/ajena.jpg")]));
        var despues = await Descargar(token, localId);
        Assert.Equal(rutaPropia, despues.GetProperty("resultados")[0].GetProperty("registro_fotografico_inicial").GetString());

        var nueva = Guid.NewGuid().ToString();
        await Subir(token, Inspeccion(nueva, resultados: [Hallazgo(Guid.NewGuid().ToString(), rutaPropia)]));
        var otra = await Descargar(token, nueva);
        Assert.Equal(JsonValueKind.Null, otra.GetProperty("resultados")[0].GetProperty("registro_fotografico_inicial").ValueKind);
    }

    [Fact]
    public async Task Rechaza_archivos_que_no_son_imagenes()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var falsa = "data:image/png;base64," + Convert.ToBase64String("<?php echo 'no soy una imagen'; ?>"u8.ToArray());

        await Subir(token, Inspeccion(localId, resultados: [Hallazgo(Guid.NewGuid().ToString(), falsa)]));

        var guardada = await Descargar(token, localId);
        Assert.Equal(JsonValueKind.Null, guardada.GetProperty("resultados")[0].GetProperty("registro_fotografico_inicial").ValueKind);
    }

    [Fact]
    public async Task Quita_los_hallazgos_que_el_usuario_elimino()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var localId = Guid.NewGuid().ToString();
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        var v = Sincronizado((await Subir(token, Inspeccion(localId, resultados: [Hallazgo(a), Hallazgo(b)]))).Json)
            .GetProperty("version").GetInt64();

        await Subir(token, Inspeccion(localId, version: v, resultados: [Hallazgo(b)]));

        var guardada = await Descargar(token, localId);
        Assert.Equal(b, Assert.Single(guardada.GetProperty("resultados").EnumerateArray()).GetProperty("local_id").GetString());
    }

    [Fact]
    public async Task Sin_permiso_de_crear_devuelve_error_por_inspeccion()
    {
        var token = await Login(BaseDePruebaFixture.EmailActivo);
        var (status, json) = await Subir(token, Inspeccion(Guid.NewGuid().ToString()));

        Assert.Equal(HttpStatusCode.OK, status);
        var error = ConError(json);
        Assert.True(error.GetProperty("forbidden").GetBoolean());
        Assert.Equal("No tienes permiso para crear inspecciones", error.GetProperty("message").GetString());
    }

    [Fact]
    public async Task Datos_invalidos_responden_422_sin_guardar_nada()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var valida = Guid.NewGuid().ToString();
        var invalida = new
        {
            local_id = "no-es-uuid",
            empresa_id = _empresaId,
            tipo_inspeccion = "Planeada",
            fecha_hora_inspeccion = "2026-04-10T15:30:00Z",
            inspectores = new object[] { new { personal_id = 987654 } },
            resultados = new object[] { new { local_id = Guid.NewGuid().ToString(), descripcion = "x", nivel_riesgo = "Altísimo" } },
        };

        var (status, json) = await Subir(token, Inspeccion(valida), invalida);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        var errores = json.GetProperty("errors");
        foreach (var campo in new[] { "inspecciones.1.local_id", "inspecciones.1.numero_registro", "inspecciones.1.resultados.0.nivel_riesgo" })
            Assert.True(errores.TryGetProperty(campo, out _), campo);

        var (noExiste, _) = await Enviar(HttpMethod.Get, $"/api/v1/sync/inspecciones/show/{valida}", token);
        Assert.Equal(HttpStatusCode.NotFound, noExiste);
    }

    [Fact]
    public async Task Rechaza_personal_inexistente()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        var inspeccion = new
        {
            local_id = Guid.NewGuid().ToString(),
            empresa_id = _empresaId,
            tipo_inspeccion = "Planeada",
            numero_registro = "X",
            fecha_hora_inspeccion = "2026-04-10T15:30:00Z",
            inspectores = new object[] { new { personal_id = 987654 } },
        };

        var (status, json) = await Subir(token, inspeccion);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("inspecciones.0.inspectores.0.personal_id", out _));
    }

    [Fact]
    public async Task Borrar_exige_permiso_y_genera_tombstone_y_una_nueva_subida_la_restaura()
    {
        var admin = await Login(BaseDePruebaFixture.EmailAdmin);
        var personal = await Login(BaseDePruebaFixture.EmailActivo);
        var localId = Guid.NewGuid().ToString();
        var v = Sincronizado((await Subir(admin, Inspeccion(localId))).Json).GetProperty("version").GetInt64();

        var (sinPermiso, _) = await Enviar(HttpMethod.Post, "/api/v1/sync/inspecciones/delete", personal, new { local_id = localId });
        Assert.Equal(HttpStatusCode.Forbidden, sinPermiso);

        var (borrado, _) = await Enviar(HttpMethod.Post, "/api/v1/sync/inspecciones/delete", admin, new { local_id = localId });
        Assert.Equal(HttpStatusCode.OK, borrado);
        var (_, tombstones) = await Enviar(HttpMethod.Get, "/api/v1/sync/inspecciones/deleted", admin);
        Assert.Contains(tombstones.GetProperty("data").EnumerateArray(), t => t.GetProperty("local_id").GetString() == localId);

        // Un dispositivo que no se enteró del borrado vuelve a enviarla: se restaura, como en Laravel.
        var (_, restaurada) = await Subir(admin, Inspeccion(localId, version: v));
        Sincronizado(restaurada);
        await Descargar(admin, localId);
    }

    [Fact]
    public async Task El_catalogo_de_personal_solo_incluye_dni_y_correo_para_quien_los_necesita()
    {
        async Task<JsonElement> Ana(string email)
        {
            var (_, json) = await Enviar(HttpMethod.Get, "/api/v1/sync/catalogos", await Login(email));
            return json.GetProperty("data").GetProperty("personal").EnumerateArray()
                .Single(p => p.GetProperty("nombres").GetString() == "Ana");
        }

        var paraAdmin = await Ana(BaseDePruebaFixture.EmailAdmin);
        var paraPersonal = await Ana(BaseDePruebaFixture.EmailActivo);

        Assert.Equal(BaseDePruebaFixture.DniAna, paraAdmin.GetProperty("dni").GetString());
        Assert.Equal("ana@prueba.test", paraAdmin.GetProperty("correo_empresa").GetString());
        Assert.Equal(JsonValueKind.Null, paraPersonal.GetProperty("dni").ValueKind);
        Assert.Equal(JsonValueKind.Null, paraPersonal.GetProperty("correo_empresa").ValueKind);
        Assert.Equal("Núñez", paraPersonal.GetProperty("apellido_paterno").GetString());
    }

    /// <summary>Corrige un hallazgo de la auditoría: en Laravel se podía pisar el registro de otro usuario.</summary>
    [Fact]
    public async Task No_se_puede_sobrescribir_el_registro_de_otro_usuario()
    {
        long campania, fundo;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            campania = db.Campanias.Select(c => c.Id).First();
            var f = new Fundo { Nombre = "Sede de prueba" };
            db.Fundos.Add(f);
            db.SaveChanges();
            fundo = f.Id;
        }

        var localId = Guid.NewGuid().ToString();
        object Registro(decimal cantidad) => new
        {
            registros = new object[]
            {
                new { local_id = localId, campania_id = campania, fundo_id = fundo, cantidad, fecha_registro = "2026-04-10T10:00:00Z" },
            },
        };

        var (_, propio) = await Enviar(HttpMethod.Post, "/api/v1/sync/registros", await Login(BaseDePruebaFixture.EmailOtro), Registro(10));
        Sincronizado(propio);

        var (_, ajeno) = await Enviar(HttpMethod.Post, "/api/v1/sync/registros", await Login(BaseDePruebaFixture.EmailAdmin), Registro(99));
        Assert.True(ConError(ajeno).GetProperty("forbidden").GetBoolean());

        using var s = _factory.Services.CreateScope();
        var cantidad = s.ServiceProvider.GetRequiredService<AppDbContext>().Registros.Single(r => r.LocalId == localId).Cantidad;
        Assert.Equal(10m, cantidad);
    }

    [Fact]
    public async Task Guarda_el_area_y_los_comentarios_del_hallazgo_y_los_tipos_del_formato_Movitecnica()
    {
        var token = await Login(BaseDePruebaFixture.EmailAdmin);
        long areaId;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var area = new Area { Name = "Comedor", EmpresaId = _empresaId };
            db.Areas.Add(area);
            await db.SaveChangesAsync();
            areaId = area.Id;
        }

        var localId = Guid.NewGuid().ToString();
        var hallazgo = Guid.NewGuid().ToString();
        object Cuerpo(object resultado) => new
        {
            local_id = localId, empresa_id = _empresaId, tipo_inspeccion = "Comité SST",
            numero_registro = "SUB-" + localId[..8], fecha_hora_inspeccion = "2026-04-10T15:30:00.000Z",
            areas = new object[] { new { area_id = areaId } }, inspectores = Array.Empty<object>(),
            resultados = new[] { resultado },
        };

        var (status, json) = await Subir(token, Cuerpo(new
        {
            local_id = hallazgo, descripcion = "Paneles sin documentos SIG", nivel_riesgo = "Bajo", estado = "Pendiente",
            area_id = areaId, comentarios = "Revisar con el comité",
        }));
        Assert.Equal(HttpStatusCode.OK, status);
        var version = Sincronizado(json).GetProperty("version").GetInt64();

        var guardada = await Descargar(token, localId);
        Assert.Equal("Comité SST", guardada.GetProperty("tipo_inspeccion").GetString());
        var r = Assert.Single(guardada.GetProperty("resultados").EnumerateArray());
        Assert.Equal(areaId, r.GetProperty("area_id").GetInt64());
        Assert.Equal("Revisar con el comité", r.GetProperty("comentarios").GetString());

        // Una versión anterior de la app no manda los campos nuevos: no se borran.
        (status, json) = await Subir(token, new
        {
            local_id = localId, empresa_id = _empresaId, tipo_inspeccion = "Gerencia", version,
            numero_registro = "SUB-" + localId[..8], fecha_hora_inspeccion = "2026-04-10T15:30:00.000Z",
            resultados = new[] { new { local_id = hallazgo, descripcion = "Paneles", nivel_riesgo = "Bajo", estado = "Pendiente" } },
        });
        Assert.Equal(HttpStatusCode.OK, status);
        Sincronizado(json);
        guardada = await Descargar(token, localId);
        Assert.Equal("Gerencia", guardada.GetProperty("tipo_inspeccion").GetString());
        r = Assert.Single(guardada.GetProperty("resultados").EnumerateArray());
        Assert.Equal(areaId, r.GetProperty("area_id").GetInt64());
        Assert.Equal("Revisar con el comité", r.GetProperty("comentarios").GetString());

        // Un área que no existe se rechaza.
        localId = Guid.NewGuid().ToString();
        (status, json) = await Subir(token, Cuerpo(new
        {
            local_id = Guid.NewGuid().ToString(), descripcion = "X", nivel_riesgo = "Bajo", estado = "Pendiente", area_id = 999999,
        }));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(json.GetProperty("errors").TryGetProperty("inspecciones.0.resultados.0.area_id", out _));
    }
}
