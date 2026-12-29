using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Models;

namespace Timetable.Web.Data;

public sealed class TimetableDbContext(DbContextOptions<TimetableDbContext> options)
    : IdentityDbContext<AppUser>(options)
{
    public DbSet<School> Schools => Set<School>();
    public DbSet<SchoolClass> Classes => Set<SchoolClass>();
    public DbSet<TeamMember> TeamMembers => Set<TeamMember>();
    public DbSet<TeamMemberAvailability> TeamMemberAvailabilities => Set<TeamMemberAvailability>();
    public DbSet<Pupil> Pupils => Set<Pupil>();
    public DbSet<Room> Rooms => Set<Room>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<TimetableVersion> TimetableVersions => Set<TimetableVersion>();
    public DbSet<TimetableSession> TimetableSessions => Set<TimetableSession>();
    public DbSet<SessionTeamAssignment> SessionTeamAssignments => Set<SessionTeamAssignment>();
    public DbSet<SessionPupil> SessionPupils => Set<SessionPupil>();
    public DbSet<DailyOverride> DailyOverrides => Set<DailyOverride>();
    public DbSet<AuditLogEntry> AuditLog => Set<AuditLogEntry>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);

        builder.Entity<AppUser>()
            .HasOne<School>()
            .WithMany()
            .HasForeignKey(x => x.SchoolId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.Entity<School>().Property(x => x.Name).HasMaxLength(160).UseCollation("NOCASE");
        builder.Entity<SchoolClass>().Property(x => x.Name).UseCollation("NOCASE");
        builder.Entity<TeamMember>().Property(x => x.Name).UseCollation("NOCASE");
        builder.Entity<Room>().Property(x => x.Name).UseCollation("NOCASE");
        builder.Entity<Subject>().Property(x => x.Name).UseCollation("NOCASE");
        builder.Entity<Pupil>().Property(x => x.FirstName).UseCollation("NOCASE");
        builder.Entity<Pupil>().Property(x => x.LastName).UseCollation("NOCASE");
        builder.Entity<SchoolClass>().HasIndex(x => new { x.SchoolId, x.Name }).IsUnique();
        builder.Entity<TeamMember>().HasIndex(x => new { x.SchoolId, x.Name }).IsUnique();
        builder.Entity<Room>().HasIndex(x => new { x.SchoolId, x.Name }).IsUnique();
        builder.Entity<Subject>().HasIndex(x => new { x.SchoolId, x.Name }).IsUnique();
        builder.Entity<Pupil>().HasIndex(x => new { x.SchoolId, x.FirstName, x.LastName });
        builder.Entity<TimetableVersion>().HasIndex(x => new { x.SchoolId, x.State });
        builder.Entity<AuditLogEntry>().HasIndex(x => new { x.SchoolId, x.OccurredAtUtc });

        builder.Entity<SchoolClass>()
            .HasOne(x => x.ClassTeacher)
            .WithMany()
            .HasForeignKey(x => x.ClassTeacherId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Pupil>()
            .HasOne(x => x.HomeClass)
            .WithMany(x => x.Pupils)
            .HasForeignKey(x => x.HomeClassId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<SessionPupil>().HasKey(x => new { x.SessionId, x.PupilId });
        builder.Entity<SessionTeamAssignment>()
            .HasIndex(x => new { x.SessionId, x.TeamMemberId })
            .IsUnique();
        builder.Entity<SessionTeamAssignment>()
            .HasOne(x => x.SupportedPupil)
            .WithMany()
            .HasForeignKey(x => x.SupportedPupilId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<TimetableSession>()
            .HasIndex(x => new { x.TimetableVersionId, x.Day, x.Start, x.End });
        builder.Entity<TimetableSession>()
            .HasOne(x => x.Room)
            .WithMany()
            .HasForeignKey(x => x.RoomId)
            .OnDelete(DeleteBehavior.Restrict);
        builder.Entity<TimetableSession>()
            .HasOne(x => x.Subject)
            .WithMany()
            .HasForeignKey(x => x.SubjectId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
