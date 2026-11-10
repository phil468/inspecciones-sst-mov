using System.Text.Json;
using Insst.Api.Auth;
using Insst.Api.Data;
using Insst.Api.Serialization;
using Insst.Api.Services.Notificaciones;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// En producción la cadena llega por variable de entorno (ConnectionStrings__Default), nunca en el repo.
var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Falta la cadena de conexión 'Default'.");

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()));

builder.Services.AddMemoryCache();
builder.Services.AddScoped<TokenService>();
builder.Services.AddSingleton<LimiteLogin>();
builder.Services.AddSingleton<Insst.Api.Services.FotoStorage>();
builder.Services.AddScoped<Insst.Api.Services.PlantillaExcel>();
// Avisos: el notificador encola los correos en notification_logs y ColaCorreos los envía.
builder.Services.Configure<OpcionesCorreo>(builder.Configuration.GetSection(OpcionesCorreo.Seccion));
builder.Services.Configure<OpcionesNotificaciones>(builder.Configuration.GetSection(OpcionesNotificaciones.Seccion));
builder.Services.AddScoped<IEnvioCorreo, EnvioCorreoSmtp>();
builder.Services.AddScoped<IEnvioPush, PushSinConfigurar>();
builder.Services.AddScoped<Insst.Api.Services.INotificador, Insst.Api.Services.Notificador>();
builder.Services.AddSingleton<ColaCorreos>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<ColaCorreos>());
// Login con Microsoft: el state y la clave de sesión de un solo uso viven en la caché distribuida.
// En memoria basta con una instancia; con varias, cambiar por AddDistributedSqlServerCache.
builder.Services.Configure<Insst.Api.Services.Entra.OpcionesMicrosoft>(
    builder.Configuration.GetSection(Insst.Api.Services.Entra.OpcionesMicrosoft.Seccion));
builder.Services.AddDistributedMemoryCache();
builder.Services.AddHttpClient<Insst.Api.Services.Entra.IClienteMicrosoft, Insst.Api.Services.Entra.ClienteMicrosoft>(
    c => c.Timeout = TimeSpan.FromSeconds(15));

// Fotos: 300 por minuto por usuario, como el limitador "fotos" de Laravel. Una lista de
// inspecciones pide muchas fotos a la vez, por eso es aparte del límite general.
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy(Insst.Api.Controllers.FotosController.LimiteFotos, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 300,
                Window = TimeSpan.FromMinutes(1),
            }));
    // Generar el Excel con fotos es costoso: 30 por minuto por usuario.
    o.AddPolicy(Insst.Api.Controllers.InspeccionesController.LimitePlantilla, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
            }));
    // Login con Microsoft: 20 por minuto por IP en sus tres rutas.
    o.AddPolicy(Insst.Api.Controllers.MicrosoftController.LimiteMicrosoft, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("Microsoft:LimitePorMinuto", 20),
                Window = TimeSpan.FromMinutes(1),
            }));
    // Cada envío manual encola correos para varias personas: 10 por minuto por usuario.
    o.AddPolicy(Insst.Api.Controllers.NotificacionesController.LimiteNotificaciones, http =>
        System.Threading.RateLimiting.RateLimitPartition.GetFixedWindowLimiter(
            http.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                ?? http.Connection.RemoteIpAddress?.ToString() ?? "desconocida",
            _ => new System.Threading.RateLimiting.FixedWindowRateLimiterOptions
            {
                PermitLimit = builder.Configuration.GetValue("Notificaciones:LimitePorMinuto", 10),
                Window = TimeSpan.FromMinutes(1),
            }));
});

builder.Services
    .AddAuthentication(TokenAuthenticationHandler.Esquema)
    .AddScheme<AuthenticationSchemeOptions, TokenAuthenticationHandler>(TokenAuthenticationHandler.Esquema, null);
builder.Services.AddAuthorization();

// Mismos orígenes que config/cors.php del backend Laravel.
var origenes = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
builder.Services.AddCors(o => o.AddDefaultPolicy(p =>
    p.WithOrigins(origenes).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

// Controladores MVC que devuelven JSON en snake_case, igual que la API de Laravel,
// para que la app Ionic funcione sin cambios.
builder.Services.AddControllers()
    .AddJsonOptions(o =>
    {
        o.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.SnakeCaseLower;
        o.JsonSerializerOptions.Converters.Add(new FechaHoraUtcConverter());
        o.JsonSerializerOptions.Converters.Add(new FechaConverter());
    })
    .ConfigureApiBehaviorOptions(o =>
    {
        // Errores de validación con el formato de Laravel: 422 { message, errors }.
        o.InvalidModelStateResponseFactory = context =>
        {
            var errores = context.ModelState
                .Where(e => e.Value?.Errors.Count > 0)
                .ToDictionary(
                    e => JsonNamingPolicy.SnakeCaseLower.ConvertName(e.Key.Replace("$.", string.Empty)),
                    e => e.Value!.Errors.Select(x => string.IsNullOrEmpty(x.ErrorMessage) ? "Valor no válido." : x.ErrorMessage).ToArray());
            var mensaje = errores.Values.FirstOrDefault()?.FirstOrDefault() ?? "Datos no válidos.";
            return new UnprocessableEntityObjectResult(new { message = mensaje, errors = errores });
        };
    });
builder.Services.AddOpenApi();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.MapControllers();

app.Run();

/// <summary>Visible para las pruebas de integración.</summary>
public partial class Program;
