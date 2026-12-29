using Microsoft.AspNetCore.Identity;

namespace Timetable.Web.Models;

public static class AppRoles
{
    public const string Administrator = "Administrator";
    public const string Scheduler = "Scheduler";
    public const string Viewer = "Viewer";
    public static readonly string[] All = [Administrator, Scheduler, Viewer];
}

public enum VersionState
{
    Draft,
    Published,
    Archived
}

public enum TeamMemberType
{
    Teacher,
    TeachingAssistant
}

public enum TeamAssignmentRole
{
    Teacher,
    TeachingAssistant,
    Cover
}

public enum SupportScope
{
    ClassWide,
    SharedGroup,
    PupilSpecificOneToOne,
    PupilSpecificTwoToOne
}

public enum AvailabilityKind
{
    PartTimeUnavailable,
    OtherUnavailable
}

public enum DailyOverrideKind
{
    TeamMemberAbsent,
    PupilAbsent,
    CoverAssignment
}

public sealed class AppUser : IdentityUser
{
    public string DisplayName { get; set; } = "";
    public int? SchoolId { get; set; }
}

public sealed class School
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string TimeZoneId { get; set; } = "Europe/London";
    public ICollection<SchoolClass> Classes { get; set; } = [];
    public ICollection<TeamMember> TeamMembers { get; set; } = [];
    public ICollection<Pupil> Pupils { get; set; } = [];
    public ICollection<Room> Rooms { get; set; } = [];
    public ICollection<Subject> Subjects { get; set; } = [];
    public ICollection<TimetableVersion> TimetableVersions { get; set; } = [];
}

public sealed class SchoolClass
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public required string Name { get; set; }
    public string? Colour { get; set; }
    public bool IsActive { get; set; } = true;
    public int? ClassTeacherId { get; set; }
    public TeamMember? ClassTeacher { get; set; }
    public ICollection<Pupil> Pupils { get; set; } = [];
}

public sealed class TeamMember
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public required string Name { get; set; }
    public string? Initials { get; set; }
    public TeamMemberType Type { get; set; }
    public bool IsCoverPool { get; set; }
    public bool IsActive { get; set; } = true;
    public ICollection<TeamMemberAvailability> Availability { get; set; } = [];
}

public sealed class TeamMemberAvailability
{
    public int Id { get; set; }
    public int TeamMemberId { get; set; }
    public TeamMember TeamMember { get; set; } = null!;
    public DayOfWeek Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public AvailabilityKind Kind { get; set; }
    public string? Note { get; set; }
}

public sealed class Pupil
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public required string FirstName { get; set; }
    public required string LastName { get; set; }
    public string DisplayName => $"{FirstName} {LastName}";
    public int HomeClassId { get; set; }
    public SchoolClass HomeClass { get; set; } = null!;
    public bool IsActive { get; set; } = true;
}

public sealed class Room
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public required string Name { get; set; }
    public string? Type { get; set; }
    public int? Capacity { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class Subject
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public required string Name { get; set; }
    public string? Colour { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class TimetableVersion
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public required string Name { get; set; }
    public VersionState State { get; set; } = VersionState.Draft;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public string? CreatedBy { get; set; }
    public DateTime? PublishedAtUtc { get; set; }
    public string? PublishedBy { get; set; }
    public ICollection<TimetableSession> Sessions { get; set; } = [];
}

public sealed class TimetableSession
{
    public int Id { get; set; }
    public int TimetableVersionId { get; set; }
    public TimetableVersion TimetableVersion { get; set; } = null!;
    public DayOfWeek Day { get; set; }
    public TimeOnly Start { get; set; }
    public TimeOnly End { get; set; }
    public int SubjectId { get; set; }
    public Subject Subject { get; set; } = null!;
    public string Task { get; set; } = "";
    public int? RoomId { get; set; }
    public Room? Room { get; set; }
    public bool IsPpaReservation { get; set; }
    public ICollection<SessionTeamAssignment> TeamAssignments { get; set; } = [];
    public ICollection<SessionPupil> Participants { get; set; } = [];
}

public sealed class SessionTeamAssignment
{
    public int Id { get; set; }
    public int SessionId { get; set; }
    public TimetableSession Session { get; set; } = null!;
    public int TeamMemberId { get; set; }
    public TeamMember TeamMember { get; set; } = null!;
    public TeamAssignmentRole Role { get; set; }
    public SupportScope? SupportScope { get; set; }
    public int? SupportedPupilId { get; set; }
    public Pupil? SupportedPupil { get; set; }
}

public sealed class SessionPupil
{
    public int SessionId { get; set; }
    public TimetableSession Session { get; set; } = null!;
    public int PupilId { get; set; }
    public Pupil Pupil { get; set; } = null!;
}

public sealed class DailyOverride
{
    public int Id { get; set; }
    public int SchoolId { get; set; }
    public DateOnly Date { get; set; }
    public DailyOverrideKind Kind { get; set; }
    public int? TeamMemberId { get; set; }
    public int? CoverTeamMemberId { get; set; }
    public int? PupilId { get; set; }
    public int? SessionId { get; set; }
    public string? Note { get; set; }
    public string? CreatedBy { get; set; }
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
}

public sealed class AuditLogEntry
{
    public long Id { get; set; }
    public int SchoolId { get; set; }
    public DateTime OccurredAtUtc { get; set; } = DateTime.UtcNow;
    public string? Actor { get; set; }
    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public string? EntityId { get; set; }
    public string? DetailsJson { get; set; }
}
