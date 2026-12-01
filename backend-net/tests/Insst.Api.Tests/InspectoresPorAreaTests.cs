using Insst.Api.Data;
using Insst.Api.Models;
using Insst.Api.Services;
using Insst.Api.Services.Directorio;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Insst.Api.Tests;

/// <summary>El personal del área SSOMAC del directorio queda como inspector (con su cuenta si tiene correo corporativo).</summary>
[Collection("api")]
public class InspectoresPorAreaTests(ApiConDirectorioFactory factory) : IClassFixture<ApiConDirectorioFactory>
{
    private sealed class Fuente : IFuenteDirectorio
    {
        public bool Configurada => true;
        public Task<IReadOnlyList<FilaDirectorio>> LeerAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<FilaDirectorio>>(
        [
            new("1", "91000001", "Ruiz", "B", "Ana", "Supervisora", "Sede", "SSOMAC", "VIGENTE", "Ana.Ruiz@Movitecnica.com.pe", null, null),
            new("2", "91000002", "Paz", "B", "Beto", "Analista", "Sede", "Ssomác", "VIGENTE", "beto@gmail.com", null, null),
            new("3", "91000003", "Lara", "B", "Ciro", "Operario", "Sede", "Producción", "VIGENTE", null, null, null),
            new("4", "91000004", "Soto", "B", "Dina", "Operaria", "Sede", "Producción", "VIGENTE", null, null, null),
            new("5", "91000005", "Vega", "B", "Eva", "Analista", "Sede", "SSOMAC", "VIGENTE", null, null, null),
            new("6", "91000006", "Rios", "B", "Fito", "Analista", "Sede", "Logística", "VIGENTE", null, null, null),
            // De SSOMAC y sin ficha en la app: se registra.
            new("7", "91000007", "Mora", "C", "Gina", "Inspectora SST", "Sede", "SSOMAC", "VIGENTE", "gina.mora@movitecnica.com.pe", null, null),
            // De SSOMAC con la ficha borrada en la app: no se recrea.
            new("8", "91000008", "Luna", "C", "Hugo", "Analista", "Sede", "SSOMAC", "VIGENTE", null, null, null),
            // De SSOMAC pero ya no vigente: no se registra.
            new("9", "91000009", "Sosa", "C", "Iris", "Analista", "Sede", "SSOMAC", "CESADO", null, null, null),
        ]);
    }

    [Fact]
    public async Task Marca_al_personal_de_SSOMAC_y_solo_quita_las_marcas_automaticas()
    {
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var empresaId = await db.Empresas.Select(e => e.Id).FirstAsync();
            await db.Personal.IgnoreQueryFilters().Where(p => p.Dni!.StartsWith("9100000")).ExecuteDeleteAsync();
            await db.Users.Where(u => u.Email == "ana.ruiz@movitecnica.com.pe" || u.Email == "gina.mora@movitecnica.com.pe").ExecuteDeleteAsync();
            Personal Ficha(string dni, bool inspector, string? origen, string? area = null) => new()
            {
                Dni = dni, Nombres = "N", ApellidoPaterno = "P", Name = "N P " + dni, EmpresaId = empresaId,
                Inspector = inspector, InspectorOrigen = origen, AreaDirectorio = area,
            };
            db.Personal.AddRange(
                Ficha("91000001", false, null),
                Ficha("91000002", false, null),
                Ficha("91000003", true, OrigenInspector.Automatico),
                Ficha("91000004", true, null),
                Ficha("91000005", false, OrigenInspector.Excluido),
                Ficha("91000006", true, null, "SSOMAC")); // marcado a mano, estaba en SSOMAC y se fue a Logística
            var borrada = Ficha("91000008", false, null);
            borrada.DeletedAt = DateTime.UtcNow;
            db.Personal.Add(borrada);
            await db.SaveChangesAsync();
        }

        var directorio = new DirectorioPersonal(new Fuente(), Options.Create(new OpcionesDirectorio()), NullLogger<DirectorioPersonal>.Instance);
        var tarea = new InspectoresPorArea(factory.Services.GetRequiredService<IServiceScopeFactory>(), directorio,
            Options.Create(new OpcionesDirectorio()), NullLogger<InspectoresPorArea>.Instance);

        var r = await tarea.AplicarAsync(CancellationToken.None);
        Assert.Equal(2, r.Marcados);      // Ana y Beto (sin tildes ni mayúsculas)
        Assert.Equal(2, r.Desmarcados);   // Ciro (marca automática) y Fito (a mano, pero salió de SSOMAC)
        Assert.Equal(1, r.FichasCreadas);  // Gina (Hugo tiene la ficha borrada; Iris no está vigente)
        Assert.Equal(2, r.CuentasCreadas); // Ana y Gina tienen correo corporativo
        Assert.Equal(1, r.SinCorreoCorporativo);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var fichas = await db.Personal.Where(p => p.Dni!.StartsWith("9100000")).ToDictionaryAsync(p => p.Dni!);
            Assert.True(fichas["91000001"].Inspector);
            Assert.Equal(OrigenInspector.Automatico, fichas["91000001"].InspectorOrigen);
            Assert.Equal("ana.ruiz@movitecnica.com.pe", fichas["91000001"].CorreoEmpresa);
            Assert.True(fichas["91000002"].Inspector);
            Assert.Null(fichas["91000002"].CorreoEmpresa); // un correo que no es corporativo no se copia
            Assert.False(fichas["91000003"].Inspector);
            Assert.True(fichas["91000004"].Inspector);      // a mano y nunca estuvo en SSOMAC: la conserva
            Assert.False(fichas["91000006"].Inspector);
            Assert.Equal("Logística", fichas["91000006"].AreaDirectorio);
            Assert.False(fichas["91000005"].Inspector);     // excluida por un administrador
            var cuenta = await db.Users.SingleAsync(u => u.Email == "ana.ruiz@movitecnica.com.pe");
            Assert.Equal(fichas["91000001"].Id, cuenta.PersonalId);

            var gina = fichas["91000007"];
            Assert.Equal("Gina Mora C", gina.Name);
            Assert.True(gina.Inspector);
            Assert.Equal(OrigenInspector.Automatico, gina.InspectorOrigen);
            Assert.Equal("SSOMAC", gina.AreaDirectorio);
            Assert.NotNull(gina.EmpresaId);
            Assert.NotNull(gina.CargoId);
            Assert.Equal(gina.Id, (await db.Users.SingleAsync(u => u.Email == "gina.mora@movitecnica.com.pe")).PersonalId);
            Assert.False(fichas.ContainsKey("91000008"));
            Assert.False(await db.Personal.IgnoreQueryFilters().AnyAsync(p => p.Dni == "91000009"));
        }

        // Una segunda pasada no cambia nada.
        var otra = await tarea.AplicarAsync(CancellationToken.None);
        Assert.Equal(0, otra.Marcados + otra.Desmarcados + otra.CuentasCreadas + otra.FichasCreadas);
    }

    [Fact]
    public void Solo_son_corporativos_los_correos_del_dominio()
    {
        var o = new OpcionesDirectorio();
        Assert.True(o.EsCorreoCorporativo(" Juan.Perez@MOVITECNICA.com.pe "));
        Assert.False(o.EsCorreoCorporativo("juan@gmail.com"));
        Assert.False(o.EsCorreoCorporativo("juan@movitecnica.pe"));
        Assert.False(o.EsCorreoCorporativo("juan@otro-movitecnica.com.pe.falso.com"));
        Assert.True(o.EsAreaInspectora("ssomác"));
        Assert.False(o.EsAreaInspectora("SSOMAC Norte"));
    }
}
