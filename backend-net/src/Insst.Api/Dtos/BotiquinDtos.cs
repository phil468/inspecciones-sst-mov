using Insst.Api.Models;

namespace Insst.Api.Dtos;

/// <summary>Última inspección mensual de un botiquín (para la lista: «sin inspección este mes», «no conforme»).</summary>
public record BotiquinUltimaInspeccion(long Id, short Anio, byte Mes, bool Conforme, DateTime FechaInspeccion);

public record BotiquinDto(
    long Id, string Codigo, string Tipo, long? FundoId, string? Sede, long? AreaId, string? Area,
    string? Ubicacion, string? Placa, string? Marca, string? TipoVehiculo, string? Observaciones, bool Activo,
    string Descripcion, string UrlQr, BotiquinUltimaInspeccion? UltimaInspeccion,
    DateTime? CreatedAt, DateTime? UpdatedAt);

public record BotiquinInsumoDto(
    long Id, string Tipo, string Nombre, int Minimo, string Unidad, string? Presentacion,
    bool ControlaVencimiento, int Orden, bool Activo, DateTime? CreatedAt, DateTime? UpdatedAt);

public static class BotiquinMapa
{
    /// <summary>Texto corto para la lista: «SEDE CHILCA · Garita» o «ANQ-880 · Camioneta».</summary>
    public static string Descripcion(Botiquin b) => b.Tipo == ValoresBotiquin.Portatil
        ? string.Join(" · ", new[] { b.Placa, b.TipoVehiculo, b.Marca }.Where(t => !string.IsNullOrWhiteSpace(t)))
        : string.Join(" · ", new[] { b.Fundo?.Nombre, b.Area?.Name, b.Ubicacion }.Where(t => !string.IsNullOrWhiteSpace(t)));

    public static BotiquinDto Botiquin(Botiquin b, string urlQr, BotiquinUltimaInspeccion? ultima) => new(
        b.Id, b.Codigo, b.Tipo, b.FundoId, b.Fundo?.Nombre, b.AreaId, b.Area?.Name, b.Ubicacion, b.Placa, b.Marca,
        b.TipoVehiculo, b.Observaciones, b.Activo, Descripcion(b), urlQr, ultima, b.CreatedAt, b.UpdatedAt);

    public static BotiquinInsumoDto Insumo(BotiquinInsumo i) => new(
        i.Id, i.Tipo, i.Nombre, i.Minimo, i.Unidad, i.Presentacion, i.ControlaVencimiento, i.Orden, i.Activo,
        i.CreatedAt, i.UpdatedAt);
}
