using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace CineCalendar.Data;

/// <summary>Accounts, listings and the API request log, all in one SQLite file. Every <see cref="DateTime"/> is UTC.</summary>
public class AppDbContext(DbContextOptions<AppDbContext> options) : IdentityUserContext<AppUser, Guid>(options)
{
    public DbSet<Cinema> Cinemas => Set<Cinema>();
    public DbSet<Film> Films => Set<Film>();
    public DbSet<Showing> Showings => Set<Showing>();
    public DbSet<ApiRequest> ApiRequests => Set<ApiRequest>();
    public DbSet<SyncState> SyncStates => Set<SyncState>();
    public DbSet<AppSettings> Settings => Set<AppSettings>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder) =>
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcConverter>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        // These keys come from the API, not the database.
        builder.Entity<Cinema>().Property(c => c.Id).ValueGeneratedNever();
        builder.Entity<Film>().Property(f => f.Id).ValueGeneratedNever();
        builder.Entity<SyncState>().Property(s => s.Id).ValueGeneratedNever();
        builder.Entity<AppSettings>().Property(s => s.Id).ValueGeneratedNever();
        builder.Entity<Showing>(showing =>
        {
            showing.Property(s => s.Id).ValueGeneratedNever();
            showing.HasIndex(s => new { s.CinemaId, s.LocalDate });
            showing.HasOne<Cinema>().WithMany().HasForeignKey(s => s.CinemaId);
        });
        builder.Entity<ApiRequest>().HasIndex(r => r.SentAt);
    }

    /// <summary>SQLite returns dates with no kind. Everything stored is UTC, so say so.</summary>
    private sealed class UtcConverter() : ValueConverter<DateTime, DateTime>(
        value => value, value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
