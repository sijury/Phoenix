using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Timetable.Web.Data;
using Timetable.Web.Models;
using Timetable.Web.Services;

var builder = WebApplication.CreateBuilder(args);

var localDataDirectory = Path.Combine(builder.Environment.ContentRootPath, "App_Data");
Directory.CreateDirectory(localDataDirectory);
var localDatabase = Path.Combine(localDataDirectory, "timetable.db");

builder.Services.AddDbContext<TimetableDbContext>(options =>
    options.UseSqlite($"Data Source={localDatabase}"));
builder.Services
    .AddIdentity<AppUser, IdentityRole>(options =>
    {
        options.Password.RequiredLength = 12;
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddEntityFrameworkStores<TimetableDbContext>()
    .AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.LoginPath = "/Account/Login";
    options.AccessDeniedPath = "/Account/Denied";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("CanSchedule", policy =>
        policy.RequireRole(AppRoles.Administrator, AppRoles.Scheduler));
    options.AddPolicy("CanExport", policy =>
        policy.RequireRole(AppRoles.Administrator, AppRoles.Scheduler, AppRoles.Viewer));
    options.AddPolicy("AdministratorOnly", policy =>
        policy.RequireRole(AppRoles.Administrator));
    options.FallbackPolicy = options.DefaultPolicy;
});
builder.Services.AddControllersWithViews();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<ConflictDetectionService>();
builder.Services.AddScoped<TimetableWorkflowService>();
builder.Services.AddScoped<ExcelTimetableService>();
builder.Services.AddScoped<DataSeeder>();
builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Home}/{action=Index}/{id?}");

await using (var scope = app.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<TimetableDbContext>();
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<DataSeeder>().SeedAsync();
}

app.Run();
