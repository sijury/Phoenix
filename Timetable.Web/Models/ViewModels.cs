using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Mvc.Rendering;
using Timetable.Web.Services;

namespace Timetable.Web.Models;

public sealed class LoginViewModel
{
    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required, DataType(DataType.Password)]
    public string Password { get; set; } = "";

    public string? ReturnUrl { get; set; }
}

public sealed class SetupAdminViewModel
{
    [Required, StringLength(160)]
    public string FullName { get; set; } = "";

    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required, DataType(DataType.Password), MinLength(12)]
    public string Password { get; set; } = "";

    [Required, DataType(DataType.Password), Compare(nameof(Password))]
    public string ConfirmPassword { get; set; } = "";
}

public sealed class ChangePasswordViewModel
{
    [Required, DataType(DataType.Password)]
    public string CurrentPassword { get; set; } = "";

    [Required, DataType(DataType.Password), MinLength(12)]
    public string NewPassword { get; set; } = "";

    [Required, DataType(DataType.Password), Compare(nameof(NewPassword))]
    public string ConfirmNewPassword { get; set; } = "";
}

public sealed class CreateUserViewModel
{
    [Required, StringLength(160)]
    public string FullName { get; set; } = "";

    [Required, EmailAddress]
    public string Email { get; set; } = "";

    [Required]
    public string Role { get; set; } = AppRoles.Viewer;

    [Required, DataType(DataType.Password), MinLength(12)]
    public string TemporaryPassword { get; set; } = "";
}

public sealed class DashboardViewModel
{
    public required string SchoolName { get; init; }
    public int ClassCount { get; init; }
    public int PupilCount { get; init; }
    public int TeamMemberCount { get; init; }
    public int RoomCount { get; init; }
    public required IReadOnlyList<TimetableVersion> Versions { get; init; }
}

public sealed class ScheduleIndexViewModel
{
    public required TimetableVersion Version { get; init; }
    public required IReadOnlyList<TimetableVersion> Versions { get; init; }
    public required IReadOnlyList<TimetableSession> Sessions { get; init; }
    public required IReadOnlyList<ConflictFinding> Conflicts { get; init; }
}

public sealed class SessionInputViewModel
{
    public int? Id { get; set; }

    [Required]
    public int VersionId { get; set; }

    [Required]
    public DayOfWeek Day { get; set; }

    [Required]
    public TimeOnly Start { get; set; }

    [Required]
    public TimeOnly End { get; set; }

    [Required]
    public int SubjectId { get; set; }

    [StringLength(500)]
    public string Task { get; set; } = "";

    public int? RoomId { get; set; }
    public int? TeacherId { get; set; }
    public List<int> TeachingAssistantIds { get; set; } = [];
    public List<int> PupilIds { get; set; } = [];
    public SupportScope SupportScope { get; set; } = SupportScope.SharedGroup;
    public int? SupportPupilId { get; set; }
    public bool IsPpaReservation { get; set; }
    public IEnumerable<SelectListItem> Subjects { get; set; } = [];
    public IEnumerable<SelectListItem> Rooms { get; set; } = [];
    public IEnumerable<SelectListItem> Teachers { get; set; } = [];
    public IEnumerable<SelectListItem> TeachingAssistants { get; set; } = [];
    public IEnumerable<SelectListItem> Pupils { get; set; } = [];
    public IEnumerable<SelectListItem> SupportPupils { get; set; } = [];
}

public sealed class UserListViewModel
{
    public required IReadOnlyList<UserRowViewModel> Users { get; init; }
}

public sealed record UserRowViewModel(string Id, string Email, string Name, string Role);

public sealed class ImportPreviewViewModel
{
    public int VersionId { get; set; }
    public string? Token { get; set; }
    public bool ConfirmedAuthority { get; set; }
    public required IReadOnlyList<SelectListItem> DraftVersions { get; set; }
    public IReadOnlyList<ImportPreviewRowViewModel> Rows { get; set; } = [];
    public IReadOnlyList<string> Errors { get; set; } = [];
}

public sealed class ImportPreviewRowViewModel
{
    public int RowNumber { get; set; }
    public string Day { get; set; } = "";
    public string Start { get; set; } = "";
    public string End { get; set; } = "";
    public string Lesson { get; set; } = "";
    public string Task { get; set; } = "";
    public string Room { get; set; } = "";
    public string Team { get; set; } = "";
    public string Pupils { get; set; } = "";
    public List<string> Errors { get; set; } = [];
}

public sealed class TodayViewModel
{
    public required DateOnly Date { get; init; }
    public required IReadOnlyList<TodaySessionRow> Sessions { get; init; }
    public required IReadOnlyList<TeamMember> CoverPool { get; init; }
    public required IReadOnlyList<TeamMember> TeamMembers { get; init; }
    public required IReadOnlyList<Pupil> Pupils { get; init; }
    public required IReadOnlyList<DailyOverride> Overrides { get; init; }
    public IReadOnlyList<ConflictFinding> Conflicts { get; init; } = [];
}

public sealed record TodaySessionRow(
    TimetableSession Session,
    string EffectiveTeam,
    string Status,
    string PupilAbsences);

public sealed class DailyOverrideInputViewModel
{
    [Required]
    public DailyOverrideKind Kind { get; set; }

    public int? TeamMemberId { get; set; }
    public int? CoverTeamMemberId { get; set; }
    public int? PupilId { get; set; }
    public int? SessionId { get; set; }

    [StringLength(300)]
    public string? Note { get; set; }
}

public sealed class SchoolSetupViewModel
{
    public required IReadOnlyList<SchoolClass> Classes { get; init; }
    public required IReadOnlyList<TeamMember> TeamMembers { get; init; }
    public required IReadOnlyList<Pupil> Pupils { get; init; }
    public required IReadOnlyList<Room> Rooms { get; init; }
    public required IReadOnlyList<Subject> Subjects { get; init; }
    public required IReadOnlyList<SelectListItem> ClassChoices { get; init; }
    public required IReadOnlyList<SelectListItem> TeacherChoices { get; init; }
}

public sealed class ReferenceCreateViewModel
{
    [Required]
    public string Kind { get; set; } = "";

    [StringLength(160)]
    public string Name { get; set; } = "";

    [StringLength(80)]
    public string FirstName { get; set; } = "";

    [StringLength(80)]
    public string LastName { get; set; } = "";

    public int? HomeClassId { get; set; }
    public int? ClassTeacherId { get; set; }
    public string? Colour { get; set; }
    public TeamMemberType TeamMemberType { get; set; } = TeamMemberType.Teacher;
    public bool IsCoverPool { get; set; }
    public string? RoomType { get; set; }
    [Range(1, 200)]
    public int? Capacity { get; set; }
    public bool AddPartTimeAvailability { get; set; }
    public DayOfWeek AvailabilityDay { get; set; } = DayOfWeek.Monday;
    public TimeOnly AvailabilityStart { get; set; } = new(13, 0);
    public TimeOnly AvailabilityEnd { get; set; } = new(15, 0);
}
