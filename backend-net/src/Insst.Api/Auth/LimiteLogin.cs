using Microsoft.Extensions.Caching.Memory;

namespace Insst.Api.Auth;

/// <summary>
/// Límite de intentos de login, igual que en Laravel: 5 por minuto por cuenta e IP,
/// y 30 por minuto por IP. Cuenta todas las peticiones, no solo las fallidas.
/// Vive en memoria: con varios servidores habría que moverlo a una caché compartida.
/// </summary>
public class LimiteLogin(IMemoryCache cache, IConfiguration config)
{
    private static readonly object Candado = new();

    private int PorCuenta => config.GetValue("Auth:LoginLimitPerAccount", 5);
    private int PorIp => config.GetValue("Auth:LoginLimitPerIp", 30);

    public bool Permitir(string? email, string ip)
    {
        var cuenta = $"login:{(email ?? string.Empty).ToLowerInvariant()}|{ip}";
        lock (Candado)
        {
            // Se evalúan ambos contadores para sumar el intento a los dos, como hace Laravel.
            var porCuenta = Sumar(cuenta, PorCuenta);
            var porIp = Sumar($"login-ip:{ip}", PorIp);
            return porCuenta && porIp;
        }
    }

    private bool Sumar(string clave, int maximo)
    {
        var contador = cache.GetOrCreate(clave, e =>
        {
            e.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(1);
            return new Contador();
        })!;
        contador.Valor++;
        return contador.Valor <= maximo;
    }

    private sealed class Contador
    {
        public int Valor;
    }
}
