using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Insst.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Insst.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    // Catálogos
    public DbSet<Empresa> Empresas => Set<Empresa>();
    public DbSet<Area> Areas => Set<Area>();
    public DbSet<Fundo> Fundos => Set<Fundo>();
    public DbSet<Campania> Campanias => Set<Campania>();
    public DbSet<NivelJerarquico> NivelesJerarquicos => Set<NivelJerarquico>();
    public DbSet<TipoDePuesto> TiposDePuesto => Set<TipoDePuesto>();
    public DbSet<Cargo> Cargos => Set<Cargo>();
    public DbSet<TipoDeTrabajador> TiposDeTrabajador => Set<TipoDeTrabajador>();
    public DbSet<TipoDePersonal> TiposDePersonal => Set<TipoDePersonal>();
    public DbSet<Planilla> Planillas => Set<Planilla>();
    public DbSet<Personal> Personal => Set<Personal>();

    // Seguridad
    public DbSet<User> Users => Set<User>();
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<Permission> Permissions => Set<Permission>();
    public DbSet<UserRole> UserRoles => Set<UserRole>();
    public DbSet<RolePermission> RolePermissions => Set<RolePermission>();
    public DbSet<PersonalAccessToken> PersonalAccessTokens => Set<PersonalAccessToken>();
    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();
    public DbSet<PushNotificationToken> PushNotificationTokens => Set<PushNotificationToken>();

    // Inspecciones
    public DbSet<Inspeccion> Inspecciones => Set<Inspeccion>();
    public DbSet<InspeccionArea> InspeccionAreas => Set<InspeccionArea>();
    public DbSet<InspeccionInspector> InspeccionInspectores => Set<InspeccionInspector>();
    public DbSet<InspeccionResponsableArea> InspeccionResponsablesArea => Set<InspeccionResponsableArea>();
    public DbSet<ResponsableRegistro> ResponsablesRegistro => Set<ResponsableRegistro>();
    public DbSet<FirmaGuardada> FirmasGuardadas => Set<FirmaGuardada>();
    public DbSet<AuditoriaInspeccion> AuditoriaInspecciones => Set<AuditoriaInspeccion>();
    public DbSet<DestinatarioSistema> DestinatariosSistema => Set<DestinatarioSistema>();
    public DbSet<ResultadoInspeccion> ResultadosInspeccion => Set<ResultadoInspeccion>();
    public DbSet<ResultadoResponsable> ResultadoResponsables => Set<ResultadoResponsable>();
    public DbSet<ResultadoResponsableLevantamiento> ResultadoResponsablesLevantamiento => Set<ResultadoResponsableLevantamiento>();
    public DbSet<ResultadoVisor> ResultadoVisores => Set<ResultadoVisor>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();
    public DbSet<Registro> Registros => Set<Registro>();

    // Botiquines (SIG-FR-055)
    public DbSet<BotiquinInsumo> BotiquinInsumos => Set<BotiquinInsumo>();
    public DbSet<Botiquin> Botiquines => Set<Botiquin>();
    public DbSet<BotiquinInspeccion> BotiquinInspecciones => Set<BotiquinInspeccion>();
    public DbSet<BotiquinInspeccionItem> BotiquinInspeccionItems => Set<BotiquinInspeccionItem>();
    public DbSet<BotiquinHabilitacion> BotiquinHabilitaciones => Set<BotiquinHabilitacion>();
    public DbSet<BotiquinUso> BotiquinUsos => Set<BotiquinUso>();
    public DbSet<BotiquinUsoItem> BotiquinUsoItems => Set<BotiquinUsoItem>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        // Como en Laravel, un hijo cuyo padre está borrado lógicamente queda fuera de las
        // consultas que lo cargan con Include. Es intencional, así que se silencia el aviso.
        optionsBuilder.ConfigureWarnings(w =>
            w.Ignore(CoreEventId.PossibleIncorrectRequiredNavigationWithQueryFilterInteractionWarning));
    }

    protected override void OnModelCreating(ModelBuilder b)
    {
        // Comparaciones sin distinguir mayúsculas ni acentos, como utf8mb4_unicode_ci de MariaDB.
        // Sin esto, la base hereda la intercalación del servidor, que puede distinguir
        // mayúsculas (aquí Modern_Spanish_CS_AS): el login fallaría con "Juan@..." frente a
        // "juan@..." y una búsqueda de "nunez" no encontraría "Núñez".
        b.UseCollation("Modern_Spanish_CI_AI");

        // ---- Claves compuestas
        b.Entity<UserRole>().HasKey(x => new { x.UserId, x.RoleId });
        b.Entity<RolePermission>().HasKey(x => new { x.RoleId, x.PermissionId });

        // ---- Autorreferencias y relaciones con varias claves hacia la misma tabla
        b.Entity<Cargo>().HasOne(x => x.CargoSuperior).WithMany().HasForeignKey(x => x.ReportaA);
        b.Entity<Personal>().HasOne(x => x.Jefe).WithMany().HasForeignKey(x => x.ReportaA);
        b.Entity<ResultadoInspeccion>(e =>
        {
            e.HasOne(x => x.Responsable).WithMany().HasForeignKey(x => x.ResponsableId);
            e.HasOne(x => x.FotoInicialAprobador).WithMany().HasForeignKey(x => x.FotoInicialAprobadorId);
            e.HasOne(x => x.FotoFinalAprobador).WithMany().HasForeignKey(x => x.FotoFinalAprobadorId);
            e.HasOne(x => x.Area).WithMany().HasForeignKey(x => x.AreaId);
        });
        b.Entity<Inspeccion>().HasOne(x => x.ResponsableRegistro).WithOne(x => x.Inspeccion)
            .HasForeignKey<ResponsableRegistro>(x => x.InspeccionId);

        // ---- Índices únicos del esquema original. En columnas que admiten NULL,
        // EF crea un índice filtrado (IS NOT NULL), equivalente al UNIQUE de MariaDB.
        b.Entity<Permission>().HasIndex(x => x.Name).IsUnique();
        b.Entity<Role>().HasIndex(x => x.Name).IsUnique();
        b.Entity<User>().HasIndex(x => x.Email).IsUnique();
        b.Entity<User>().HasIndex(x => x.MicrosoftId).IsUnique();
        b.Entity<Personal>().HasIndex(x => x.Dni).IsUnique();
        b.Entity<PersonalAccessToken>().HasIndex(x => x.Token).IsUnique();
        b.Entity<PushNotificationToken>().HasIndex(x => new { x.UserId, x.Token, x.Platform }).IsUnique();
        b.Entity<Registro>().HasIndex(x => x.LocalId).IsUnique();
        b.Entity<ResultadoResponsableLevantamiento>().HasIndex(x => new { x.ResultadoId, x.PersonalId }).IsUnique();
        b.Entity<ResultadoVisor>().HasIndex(x => new { x.ResultadoId, x.PersonalId }).IsUnique();

        // ---- Índices de búsqueda del esquema original
        b.Entity<Empresa>().HasIndex(x => x.Activo);
        b.Entity<Empresa>().HasIndex(x => x.Ruc);
        b.Entity<Area>().HasIndex(x => new { x.EmpresaId, x.Activo });
        b.Entity<Area>().HasIndex(x => new { x.IdareaNisira, x.EmpresaId });
        b.Entity<NivelJerarquico>().HasIndex(x => x.Name);
        b.Entity<TipoDePuesto>().HasIndex(x => x.Name);
        b.Entity<TipoDePuesto>().HasIndex(x => x.NivelJerarquicoId);
        b.Entity<Cargo>().HasIndex(x => x.Name);
        b.Entity<Cargo>().HasIndex(x => x.TipoDePuestoId);
        b.Entity<Personal>().HasIndex(x => x.Name);
        b.Entity<PersonalAccessToken>().HasIndex(x => new { x.TokenableType, x.TokenableId });
        b.Entity<PushNotificationToken>().HasIndex(x => new { x.UserId, x.Active });
        b.Entity<Inspeccion>().HasIndex(x => new { x.UserId, x.Synced });
        b.Entity<Inspeccion>().HasIndex(x => new { x.EmpresaId, x.AreaId });
        b.Entity<Inspeccion>().HasIndex(x => x.CreatedAt);
        b.Entity<Inspeccion>().HasIndex(x => x.FundoId);
        b.Entity<Inspeccion>().HasIndex(x => x.ServerUpdatedAt);
        b.Entity<NotificationLog>().HasIndex(x => x.InspeccionId);
        b.Entity<NotificationLog>().HasIndex(x => x.PersonalId);
        // La copia desde MariaDB no trae esta columna: el valor por defecto lo pone la base.
        b.Entity<NotificationLog>().Property(x => x.Intentos).HasDefaultValue(0);
        // Índice de la cola de correos: busca pendientes cuyo próximo intento ya venció.
        b.Entity<NotificationLog>().HasIndex(x => new { x.Canal, x.Estado, x.ProximoIntentoAt });
        b.Entity<Registro>().HasIndex(x => new { x.UserId, x.FechaRegistro });
        b.Entity<Registro>().HasIndex(x => x.Synced);
        // Una firma guardada por persona. La auditoría no tiene clave foránea: el historial queda
        // aunque la inspección se borre de la base.
        b.Entity<FirmaGuardada>().HasIndex(x => x.PersonalId).IsUnique();
        b.Entity<AuditoriaInspeccion>().HasIndex(x => new { x.InspeccionId, x.CreatedAt });
        b.Entity<AuditoriaInspeccion>().HasIndex(x => x.CreatedAt);
        b.Entity<DestinatarioSistema>().HasIndex(x => x.Email).IsUnique();

        // ---- Botiquines: código único y una inspección por botiquín y mes (sin contar las borradas).
        b.Entity<Botiquin>().HasIndex(x => x.Codigo).IsUnique().HasFilter("[deleted_at] IS NULL");
        b.Entity<Botiquin>().HasIndex(x => new { x.Tipo, x.Activo });
        b.Entity<BotiquinInsumo>().HasIndex(x => new { x.Tipo, x.Orden });
        b.Entity<BotiquinInspeccion>().HasIndex(x => new { x.BotiquinId, x.Anio, x.Mes }).IsUnique()
            .HasFilter("[deleted_at] IS NULL");
        b.Entity<BotiquinInspeccion>().HasIndex(x => new { x.Anio, x.Mes });
        b.Entity<BotiquinHabilitacion>().HasIndex(x => new { x.PersonalId, x.Hasta });
        b.Entity<BotiquinUso>().HasIndex(x => new { x.Estado, x.CreatedAt });
        b.Entity<BotiquinUso>().HasIndex(x => new { x.BotiquinId, x.CreatedAt });
        b.Entity<BotiquinUso>().HasIndex(x => new { x.PersonalId, x.CreatedAt });

        // ---- Columnas que en MariaDB eran ENUM: se validan con CHECK
        b.Entity<Inspeccion>().ToTable(t => t.HasCheckConstraint(
            "CK_inspecciones_tipo_inspeccion", EnLista("tipo_inspeccion", Valores.TiposInspeccion)));
        b.Entity<ResultadoInspeccion>().ToTable(t =>
        {
            t.HasCheckConstraint("CK_resultados_nivel_riesgo", EnLista("nivel_riesgo", Valores.NivelesRiesgo));
            t.HasCheckConstraint("CK_resultados_estado", EnLista("estado", Valores.EstadosResultado));
            t.HasCheckConstraint("CK_resultados_foto_inicial_estado",
                $"foto_inicial_estado IS NULL OR {EnLista("foto_inicial_estado", Valores.EstadosFoto)}");
            t.HasCheckConstraint("CK_resultados_foto_final_estado",
                $"foto_final_estado IS NULL OR {EnLista("foto_final_estado", Valores.EstadosFoto)}");
        });
        b.Entity<BotiquinInsumo>().ToTable(t => t.HasCheckConstraint(
            "CK_botiquin_insumos_tipo", EnLista("tipo", ValoresBotiquin.Tipos)));
        b.Entity<Botiquin>().ToTable(t => t.HasCheckConstraint(
            "CK_botiquines_tipo", EnLista("tipo", ValoresBotiquin.Tipos)));
        b.Entity<BotiquinInspeccion>().ToTable(t => t.HasCheckConstraint(
            "CK_botiquin_inspecciones_mes", "mes BETWEEN 1 AND 12"));
        b.Entity<BotiquinUso>().ToTable(t => t.HasCheckConstraint(
            "CK_botiquin_usos_estado", EnLista("estado", ValoresBotiquin.EstadosUso)));
        b.Entity<NotificationLog>().ToTable(t =>
            t.HasCheckConstraint("CK_notification_logs_detalles", "detalles IS NULL OR ISJSON(detalles) = 1"));

        // ---- Convenciones generales
        foreach (var entity in b.Model.GetEntityTypes())
        {
            // Mismos nombres de columna que en MariaDB (snake_case).
            foreach (var property in entity.GetProperties())
                property.SetColumnName(ToSnakeCase(property.Name));

            // local_id: UUID generado en el dispositivo, único en cada tabla.
            if (typeof(EntidadOffline).IsAssignableFrom(entity.ClrType))
            {
                b.Entity(entity.ClrType).Property(nameof(EntidadOffline.LocalId))
                    .HasMaxLength(36).IsFixedLength().IsUnicode(false);
                b.Entity(entity.ClrType).HasIndex(nameof(EntidadOffline.LocalId)).IsUnique();
            }

            // Borrado lógico: las consultas ignoran las filas con deleted_at.
            if (typeof(ISoftDelete).IsAssignableFrom(entity.ClrType))
                b.Entity(entity.ClrType).HasQueryFilter(FiltroNoBorrado(entity.ClrType));

            // SQL Server no admite varias rutas de borrado en cascada ni autorreferencias con
            // SET NULL, que MariaDB sí aceptaba. Por defecto no se borra nada en cascada; abajo se
            // activa solo dentro de cada agregado (inspección, hallazgo, usuario, rol).
            foreach (var fk in entity.GetForeignKeys())
                fk.DeleteBehavior = DeleteBehavior.NoAction;
        }

        b.Entity<InspeccionArea>().HasOne(x => x.Inspeccion).WithMany(x => x.Areas).OnDelete(DeleteBehavior.Cascade);
        b.Entity<InspeccionInspector>().HasOne(x => x.Inspeccion).WithMany(x => x.Inspectores).OnDelete(DeleteBehavior.Cascade);
        b.Entity<InspeccionResponsableArea>().HasOne(x => x.Inspeccion).WithMany(x => x.ResponsablesArea).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ResultadoInspeccion>().HasOne(x => x.Inspeccion).WithMany(x => x.Resultados).OnDelete(DeleteBehavior.Cascade);
        b.Entity<Inspeccion>().HasOne(x => x.ResponsableRegistro).WithOne(x => x.Inspeccion).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ResultadoResponsable>().HasOne(x => x.Resultado).WithMany(x => x.Responsables).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ResultadoResponsableLevantamiento>().HasOne(x => x.Resultado).WithMany(x => x.ResponsablesLevantamiento).OnDelete(DeleteBehavior.Cascade);
        b.Entity<ResultadoVisor>().HasOne(x => x.Resultado).WithMany(x => x.Visores).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserRole>().HasOne(x => x.User).WithMany(x => x.UserRoles).OnDelete(DeleteBehavior.Cascade);
        b.Entity<UserRole>().HasOne(x => x.Role).WithMany().OnDelete(DeleteBehavior.Cascade);
        b.Entity<RolePermission>().HasOne(x => x.Role).WithMany(x => x.RolePermissions).OnDelete(DeleteBehavior.Cascade);
        b.Entity<RolePermission>().HasOne(x => x.Permission).WithMany().OnDelete(DeleteBehavior.Cascade);
        b.Entity<PushNotificationToken>().HasOne(x => x.User).WithMany().OnDelete(DeleteBehavior.Cascade);
        b.Entity<BotiquinInspeccionItem>().HasOne(x => x.Inspeccion).WithMany(x => x.Items).OnDelete(DeleteBehavior.Cascade);
        b.Entity<BotiquinUsoItem>().HasOne(x => x.Uso).WithMany(x => x.Items).OnDelete(DeleteBehavior.Cascade);
    }

    public override int SaveChanges(bool acceptAllChangesOnSuccess)
    {
        SellarFechas();
        return base.SaveChanges(acceptAllChangesOnSuccess);
    }

    public override Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess, CancellationToken cancellationToken = default)
    {
        SellarFechas();
        return base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }

    /// <summary>Rellena created_at y updated_at en UTC, como hacía Eloquent.</summary>
    private void SellarFechas()
    {
        var ahora = DateTime.UtcNow;
        foreach (var entry in ChangeTracker.Entries<IAuditable>())
        {
            if (entry.State == EntityState.Added)
            {
                entry.Entity.CreatedAt ??= ahora;
                entry.Entity.UpdatedAt ??= ahora;
            }
            else if (entry.State == EntityState.Modified)
            {
                entry.Entity.UpdatedAt = ahora;
            }
        }
    }

    private static string EnLista(string columna, IEnumerable<string> valores) =>
        $"{columna} IN ({string.Join(", ", valores.Select(v => $"N'{v.Replace("'", "''")}'"))})";

    private static LambdaExpression FiltroNoBorrado(Type tipo)
    {
        var p = Expression.Parameter(tipo, "e");
        var deletedAt = Expression.Property(p, nameof(ISoftDelete.DeletedAt));
        return Expression.Lambda(Expression.Equal(deletedAt, Expression.Constant(null, typeof(DateTime?))), p);
    }

    internal static string ToSnakeCase(string nombre) =>
        Regex.Replace(nombre, "(?<=[a-z0-9])([A-Z])", "_$1").ToLowerInvariant();
}
