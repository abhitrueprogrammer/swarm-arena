using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;


public class AppDbContext : IdentityDbContext<AppUser>
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>()
            .HasIndex(u => u.PlayerId)
            .IsUnique();
        builder.Entity<MatchRecord>(e =>
    {
        e.ToTable("matches");
        e.Property(m => m.Status).HasConversion<string>();
        e.HasIndex(m => new { m.ServerRunId, m.ArenaMatchId }).IsUnique();
        e.HasIndex(m => new { m.Status, m.StartedAt });
        e.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(m => m.WinnerPlayerId)
            .HasPrincipalKey(u => u.PlayerId)
            .OnDelete(DeleteBehavior.Restrict);
    });
        builder.Entity<MatchParticipant>(e =>
    {
        e.ToTable("match_participants");
        e.HasKey(p => new { p.MatchId, p.PlayerId });
        e.HasIndex(p => p.PlayerId);
        e.HasOne<MatchRecord>()
            .WithMany()
            .HasForeignKey(p => p.MatchId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(p => p.PlayerId)
            .HasPrincipalKey(u => u.PlayerId)
            .OnDelete(DeleteBehavior.Restrict);
    });
        builder.Entity<KillEventRecord>(e =>
    {
        e.ToTable("kill_events");
        e.HasIndex(k => new { k.MatchId, k.Tick });
        e.HasIndex(k => k.KillerPlayerId);
        e.HasIndex(k => k.VictimPlayerId);
        e.HasOne<MatchRecord>()
            .WithMany()
            .HasForeignKey(k => k.MatchId)
            .OnDelete(DeleteBehavior.Cascade);
        e.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(k => k.KillerPlayerId)
            .HasPrincipalKey(u => u.PlayerId)
            .OnDelete(DeleteBehavior.Restrict);
        e.HasOne<AppUser>()
            .WithMany()
            .HasForeignKey(k => k.VictimPlayerId)
            .HasPrincipalKey(u => u.PlayerId)
            .OnDelete(DeleteBehavior.Restrict);
    });     
    }

}