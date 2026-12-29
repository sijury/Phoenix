using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;

namespace Timetable.Web.Services;

public sealed class DataSeeder(TimetableDbContext db, RoleManager<IdentityRole> roles)
{
    public async Task SeedAsync(CancellationToken cancellationToken = default)
    {
        foreach (var roleName in AppRoles.All)
        {
            if (!await roles.RoleExistsAsync(roleName))
            {
                var result = await roles.CreateAsync(new IdentityRole(roleName));
                if (!result.Succeeded)
                    throw new InvalidOperationException(string.Join("; ", result.Errors.Select(x => x.Description)));
            }
        }

        if (await db.Schools.AnyAsync(cancellationToken))
            return;

        var school = new School { Name = "Example Learning School" };
        db.Schools.Add(school);
        await db.SaveChangesAsync(cancellationToken);

        var team = new[]
        {
            new TeamMember { SchoolId = school.Id, Name = "Alex Teacher", Initials = "AT", Type = TeamMemberType.Teacher },
            new TeamMember { SchoolId = school.Id, Name = "Jamie Teacher", Initials = "JT", Type = TeamMemberType.Teacher },
            new TeamMember { SchoolId = school.Id, Name = "Robin Teacher", Initials = "RT", Type = TeamMemberType.Teacher },
            new TeamMember { SchoolId = school.Id, Name = "Jordan Teacher", Initials = "JD", Type = TeamMemberType.Teacher },
            new TeamMember { SchoolId = school.Id, Name = "Taylor Teacher", Initials = "TT", Type = TeamMemberType.Teacher },
            new TeamMember { SchoolId = school.Id, Name = "Morgan TA", Initials = "MT", Type = TeamMemberType.TeachingAssistant },
            new TeamMember { SchoolId = school.Id, Name = "Lee TA", Initials = "LT", Type = TeamMemberType.TeachingAssistant },
            new TeamMember { SchoolId = school.Id, Name = "Casey TA", Initials = "CT", Type = TeamMemberType.TeachingAssistant },
            new TeamMember { SchoolId = school.Id, Name = "Team Cover A", Initials = "TCA", Type = TeamMemberType.Teacher, IsCoverPool = true },
            new TeamMember { SchoolId = school.Id, Name = "Team Cover B", Initials = "TCB", Type = TeamMemberType.TeachingAssistant, IsCoverPool = true }
        };
        db.TeamMembers.AddRange(team);
        await db.SaveChangesAsync(cancellationToken);

        var cherry = new SchoolClass { SchoolId = school.Id, Name = "Cherry", Colour = "#F4CCCC", ClassTeacherId = team[0].Id };
        var willow = new SchoolClass { SchoolId = school.Id, Name = "Willow", Colour = "#D9EAD3", ClassTeacherId = team[1].Id };
        db.Classes.AddRange(cherry, willow);
        await db.SaveChangesAsync(cancellationToken);

        var pupils = new[]
        {
            new Pupil { SchoolId = school.Id, FirstName = "Learner", LastName = "A", HomeClassId = cherry.Id },
            new Pupil { SchoolId = school.Id, FirstName = "Learner", LastName = "B", HomeClassId = cherry.Id },
            new Pupil { SchoolId = school.Id, FirstName = "Learner", LastName = "C", HomeClassId = cherry.Id },
            new Pupil { SchoolId = school.Id, FirstName = "Learner", LastName = "D", HomeClassId = willow.Id },
            new Pupil { SchoolId = school.Id, FirstName = "Learner", LastName = "E", HomeClassId = willow.Id },
            new Pupil { SchoolId = school.Id, FirstName = "Learner", LastName = "F", HomeClassId = willow.Id }
        };
        db.Pupils.AddRange(pupils);

        var rooms = new[]
        {
            new Room { SchoolId = school.Id, Name = "Cherry Room", Type = "Home classroom", Capacity = 8 },
            new Room { SchoolId = school.Id, Name = "Willow Room", Type = "Home classroom", Capacity = 8 },
            new Room { SchoolId = school.Id, Name = "Science Room", Type = "Specialist", Capacity = 12 },
            new Room { SchoolId = school.Id, Name = "Kitchen", Type = "Specialist", Capacity = 8 },
            new Room { SchoolId = school.Id, Name = "Art Room", Type = "Specialist", Capacity = 10 },
            new Room { SchoolId = school.Id, Name = "Hall", Type = "Shared", Capacity = 24 }
        };
        var subjectNames = new[]
        {
            "Registration", "Movement Break", "Science", "English", "Maths",
            "Cooking", "Art & Design", "Life Skills", "Reading", "Lunch", "Home Time", "PPA"
        };
        var subjects = subjectNames.Select((name, index) => new Subject
        {
            SchoolId = school.Id,
            Name = name,
            Colour = new[] { "#CFE2F3", "#FCE5CD", "#A4C2F4", "#D9EAD3", "#FFF2CC", "#FCE5CD",
                "#D9D2E9", "#EAD1DC", "#D0E0E3", "#FFF2CC", "#D9D9D9", "#D9D2E9" }[index]
        }).ToArray();
        db.Rooms.AddRange(rooms);
        db.Subjects.AddRange(subjects);
        await db.SaveChangesAsync(cancellationToken);

        db.TeamMemberAvailabilities.Add(new TeamMemberAvailability
        {
            TeamMemberId = team[4].Id,
            Day = DayOfWeek.Wednesday,
            Start = new TimeOnly(13, 0),
            End = new TimeOnly(15, 0),
            Kind = AvailabilityKind.PartTimeUnavailable,
            Note = "Part-time schedule"
        });

        var version = new TimetableVersion
        {
            SchoolId = school.Id,
            Name = "Example draft",
            State = VersionState.Draft,
            CreatedBy = "Fictional seed data"
        };
        db.TimetableVersions.Add(version);
        var subjectByName = subjects.ToDictionary(x => x.Name);

        AddGroupSession(version, DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(9, 45),
            subjectByName["Registration"], "Morning check-in and daily plan", rooms[0], team[0], team[5], pupils.Take(3));
        AddGroupSession(version, DayOfWeek.Monday, new TimeOnly(9, 0), new TimeOnly(9, 45),
            subjectByName["Registration"], "Morning check-in and daily plan", rooms[1], team[1], team[6], pupils.Skip(3));
        AddGroupSession(version, DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(10, 45),
            subjectByName["Science"], "Observe and record results", rooms[2], team[2], team[5], pupils.Take(2));
        AddGroupSession(version, DayOfWeek.Monday, new TimeOnly(10, 0), new TimeOnly(10, 45),
            subjectByName["Science"], "Use equipment and follow lab instructions", rooms[1], team[1], team[6], pupils.Skip(3).Take(2));
        AddGroupSession(version, DayOfWeek.Monday, new TimeOnly(11, 0), new TimeOnly(11, 45),
            subjectByName["English"], "Read and answer comprehension questions", rooms[0], team[2], team[7], pupils.Take(3));
        AddGroupSession(version, DayOfWeek.Monday, new TimeOnly(11, 0), new TimeOnly(11, 45),
            subjectByName["Maths"], "Practise number strategies", rooms[1], team[1], null, pupils.Skip(3));
        AddGroupSession(version, DayOfWeek.Tuesday, new TimeOnly(10, 0), new TimeOnly(10, 45),
            subjectByName["Cooking"], "Prepare ingredients with support", rooms[3], team[4], team[5], pupils.Take(3));
        AddGroupSession(version, DayOfWeek.Tuesday, new TimeOnly(10, 0), new TimeOnly(10, 45),
            subjectByName["Art & Design"], "Plan and create a visual project", rooms[4], team[3], team[6], pupils.Skip(3));
        AddGroupSession(version, DayOfWeek.Wednesday, new TimeOnly(10, 0), new TimeOnly(10, 45),
            subjectByName["PPA"], "Protected planning and preparation time", null, team[3], null, [], isPpa: true);
        AddGroupSession(version, DayOfWeek.Wednesday, new TimeOnly(13, 15), new TimeOnly(14, 0),
            subjectByName["Life Skills"], "Plan a simple meal and shopping list", rooms[0], team[4], team[5], pupils.Take(2));
        AddGroupSession(version, DayOfWeek.Thursday, new TimeOnly(10, 0), new TimeOnly(10, 45),
            subjectByName["Reading"], "Read and discuss a short text", rooms[1], team[1], team[6], pupils.Skip(3));
        AddGroupSession(version, DayOfWeek.Friday, new TimeOnly(14, 30), new TimeOnly(15, 0),
            subjectByName["Home Time"], "Return to home class and dismissal", rooms[0], team[0], null, pupils.Take(3));

        await db.SaveChangesAsync(cancellationToken);
    }

    private static void AddGroupSession(
        TimetableVersion version,
        DayOfWeek day,
        TimeOnly start,
        TimeOnly end,
        Subject subject,
        string task,
        Room? room,
        TeamMember? teacher,
        TeamMember? assistant,
        IEnumerable<Pupil> participants,
        bool isPpa = false)
    {
        var session = new TimetableSession
        {
            Day = day,
            Start = start,
            End = end,
            Subject = subject,
            Task = task,
            Room = room,
            IsPpaReservation = isPpa
        };
        if (teacher is not null)
            session.TeamAssignments.Add(new SessionTeamAssignment
            {
                TeamMember = teacher,
                Role = TeamAssignmentRole.Teacher
            });
        if (assistant is not null)
            session.TeamAssignments.Add(new SessionTeamAssignment
            {
                TeamMember = assistant,
                Role = TeamAssignmentRole.TeachingAssistant,
                SupportScope = SupportScope.SharedGroup
            });
        foreach (var pupil in participants)
            session.Participants.Add(new SessionPupil { Pupil = pupil });
        version.Sessions.Add(session);
    }
}
