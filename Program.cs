using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using TestGemini.Components;
using TestGemini.Configuration;
using TestGemini.Data;
using TestGemini.Middleware;
using TestGemini.Services;

var builder = WebApplication.CreateBuilder(args);

// ── DB config service (reads App_Data/db-config.json) ─────────────────────────
var dbConfigService = new DatabaseConfigService(builder.Environment.ContentRootPath);
builder.Services.AddSingleton<IDatabaseConfigService>(dbConfigService);

// ── Razor components ───────────────────────────────────────────────────────────
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// ── Razor Pages (needed for Login / Register / Logout) ────────────────────────
builder.Services.AddRazorPages();
builder.Services.AddDataProtection();

// ── Gemini (global, kept for backward compat; per-coach key via CoachSettings) ─
builder.Services.Configure<GeminiOptions>(builder.Configuration.GetSection(GeminiOptions.SectionName));
builder.Services.AddSingleton<IDocumentCatalogService, LocalDocumentCatalogService>();
builder.Services.AddScoped<IGeminiGroundedChatService, GeminiGroundedChatService>();
builder.Services.AddScoped<ITrainingProgramService, TrainingProgramService>();

// ── Identity + EF (conditional on DB config) ──────────────────────────────────
if (dbConfigService.IsConfigured)
{
    var connStr = dbConfigService.GetConnectionString()!;

    builder.Services.AddDbContextFactory<ApplicationDbContext>(options =>
        options.UseNpgsql(connStr), ServiceLifetime.Scoped);

    builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequireUppercase = true;
        options.Password.RequiredLength = 8;
        options.Password.RequireNonAlphanumeric = false;
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

    builder.Services.ConfigureApplicationCookie(options =>
    {
        options.LoginPath = "/account/login";
        options.LogoutPath = "/account/logout";
        options.AccessDeniedPath = "/account/access-denied";
        options.ExpireTimeSpan = TimeSpan.FromDays(14);
        options.SlidingExpiration = true;
        options.Cookie.HttpOnly = true;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
    });

    builder.Services.AddScoped<ICoachSettingsService, CoachSettingsService>();
    builder.Services.AddScoped<IUserManagementService, UserManagementService>();
    builder.Services.AddScoped<IPublishedPlanService, PublishedPlanService>();
    builder.Services.AddScoped<ISavedPlanService, SavedPlanService>();
    builder.Services.AddScoped<IExerciseService, ExerciseService>();
    builder.Services.AddScoped<IProgramExerciseSyncService, ProgramExerciseSyncService>();
    builder.Services.AddScoped<IExercisePickerService, ExercisePickerService>();
    builder.Services.AddScoped<IExerciseScoringService, ExerciseScoringService>();
}
else
{
    // No DB yet – register a minimal cookie scheme so [Authorize] attributes
    // don't throw. SetupCheckMiddleware redirects all traffic to /setup anyway.
    builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
        .AddCookie(options => { options.LoginPath = "/setup"; });
    builder.Services.AddAuthorization();
}

var app = builder.Build();

// ── HTTP pipeline ──────────────────────────────────────────────────────────────
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
    app.UseHttpsRedirection();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseMiddleware<SetupCheckMiddleware>();
app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

app.UseAntiforgery();
app.MapStaticAssets();
app.MapRazorPages();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

if (dbConfigService.IsConfigured)
{
    await ApplyMigrationsAsync(app.Services);
    if (app.Environment.IsDevelopment())
    {
        await SeedDefaultAthleteAsync(app.Services);
    }
    await SeedExercisesAsync(app.Services, app.Environment.ContentRootPath);
    await EnsureProgramExerciseLinksAsync(app.Services);
}

app.Run();

static async Task ApplyMigrationsAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
    var logger = scope.ServiceProvider
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger("Startup.DatabaseMigration");

    await using var db = await dbFactory.CreateDbContextAsync();

    try
    {
        await db.Database.MigrateAsync();
        logger.LogInformation("PostgreSQL migrations applied successfully.");
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "PostgreSQL migrations failed during startup.");
        throw;
    }
}

static async Task SeedDefaultAthleteAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
    var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();

    const string athleteEmail = "atletatest@archery.local";
    const string athletePassword = "AtletaTest!1";

    if (!await roleManager.RoleExistsAsync(AppRoles.Athlete))
    {
        var roleResult = await roleManager.CreateAsync(new IdentityRole(AppRoles.Athlete));
        if (!roleResult.Succeeded) return;
    }

    var existing = await userManager.FindByEmailAsync(athleteEmail);
    if (existing is null)
    {
        var athlete = new ApplicationUser
        {
            UserName = athleteEmail,
            Email = athleteEmail,
            DisplayName = "atletaTest",
            IsEnabled = false,
            EmailConfirmed = true
        };

        var createResult = await userManager.CreateAsync(athlete, athletePassword);
        if (!createResult.Succeeded) return;
        await userManager.AddToRoleAsync(athlete, AppRoles.Athlete);
        return;
    }

    if (!await userManager.IsInRoleAsync(existing, AppRoles.Athlete))
    {
        await userManager.AddToRoleAsync(existing, AppRoles.Athlete);
    }

    if (existing.IsEnabled)
    {
        existing.IsEnabled = false;
        await userManager.UpdateAsync(existing);
    }
}

static async Task SeedExercisesAsync(IServiceProvider services, string contentRoot)
{
    using var scope = services.CreateScope();
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<ApplicationDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();

    // --- Categories ---
    var categoryDefs = new[]
    {
        ("FORZA",         "Forza e Potenza",          1),
        ("EQUILIBRIO",    "Equilibrio e Stabilità",   2),
        ("COORDINAZIONE", "Coordinazione e Tecnica",  3),
        ("GIOCHI",        "Giochi e Competizioni",    4),
        ("MENTAL",        "Mental Training",          5),
    };

    // Ensure categories exist (idempotent)
    foreach (var (slug, name, order) in categoryDefs)
    {
        var existing = await db.ExerciseCategories.FirstOrDefaultAsync(c => c.Slug == slug);
        if (existing is null)
        {
            db.ExerciseCategories.Add(new TestGemini.Data.ExerciseCategory
            {
                Slug = slug,
                Name = name,
                SortOrder = order
            });
        }
        else
        {
            existing.Name = name;
            existing.SortOrder = order;
        }
    }
    await db.SaveChangesAsync();

    var categories = await db.ExerciseCategories
        .ToDictionaryAsync(c => c.Slug, c => c);

    // --- Parse exercises file ---
    var filePath = Path.Combine(contentRoot, "App_Data", "source-documents", "esercizi.txt");
    if (!File.Exists(filePath)) return;

    var raw = await File.ReadAllTextAsync(filePath);
    // Collapse line breaks within fields (each line is 80-char wrapped)
    var text = raw.Replace("\r\n", "\n").Replace("\r", "\n");

    // Regex: supports both numbered lines ("01.") and bullet lines ("-")
    var exerciseRegex = new System.Text.RegularExpressions.Regex(
        @"(?:(\d{2})\.\s+|-\s+)(.+?)\[FRECCE:\s*(\d+)\]\s*\[CAT:\s*([A-Z_]+)\]\s*<DESC>(.*?)</DESC>",
        System.Text.RegularExpressions.RegexOptions.Singleline);

    var matches = exerciseRegex.Matches(text);
    var sortCounters = new Dictionary<string, int>();

    static string NormalizeTitleKey(string value)
    {
        var compact = System.Text.RegularExpressions.Regex.Replace(value ?? string.Empty, @"\s+", " ").Trim();
        compact = compact.TrimStart('-', '–', '—').Trim().TrimEnd('.');
        return compact.ToUpperInvariant();
    }

    var existingExercises = await db.Exercises.ToListAsync();
    var existingByKey = new Dictionary<string, TestGemini.Data.Exercise>();
    var duplicates = new List<TestGemini.Data.Exercise>();

    foreach (var ex in existingExercises)
    {
        var key = $"{ex.CategoryId}|{NormalizeTitleKey(ex.Title)}";
        if (existingByKey.ContainsKey(key))
            duplicates.Add(ex);
        else
            existingByKey[key] = ex;
    }

    if (duplicates.Count > 0)
    {
        db.Exercises.RemoveRange(duplicates);
        await db.SaveChangesAsync();
    }

    foreach (System.Text.RegularExpressions.Match m in matches)
    {
        var rawCode    = m.Groups[1].Value.Trim();
        var titleRaw   = m.Groups[2].Value;
        var minArrows  = int.Parse(m.Groups[3].Value);
        var catSlug    = m.Groups[4].Value.Trim();
        var descRaw    = m.Groups[5].Value;

        // Clean up whitespace / line-wrap artifacts
        var title = System.Text.RegularExpressions.Regex.Replace(titleRaw, @"\s+", " ").Trim();
        title = title.TrimStart('-', '–', '—').Trim().TrimEnd('.');
        var desc  = System.Text.RegularExpressions.Regex.Replace(descRaw, @"\s+", " ").Trim();

        if (!categories.TryGetValue(catSlug, out var cat)) continue;

        sortCounters.TryGetValue(catSlug, out var idx);
        idx += 1;
        sortCounters[catSlug] = idx;

        var code = string.IsNullOrWhiteSpace(rawCode) ? idx.ToString("D2") : rawCode;
        var key = $"{cat.Id}|{NormalizeTitleKey(title)}";

        if (existingByKey.TryGetValue(key, out var existing))
        {
            existing.Code = code;
            existing.MinArrows = minArrows;
            existing.ExtendedDescription = desc;
            existing.SortOrder = idx;
        }
        else
        {
            var exercise = new TestGemini.Data.Exercise
            {
                CategoryId          = cat.Id,
                Code                = code,
                Title               = title,
                MinArrows           = minArrows,
                ExtendedDescription = desc,
                SortOrder           = idx
            };

            db.Exercises.Add(exercise);
            existingByKey[key] = exercise;
        }
    }

    await db.SaveChangesAsync();
}

static async Task EnsureProgramExerciseLinksAsync(IServiceProvider services)
{
    using var scope = services.CreateScope();
    var syncService = scope.ServiceProvider.GetRequiredService<IProgramExerciseSyncService>();
    var logger = scope.ServiceProvider
        .GetRequiredService<ILoggerFactory>()
        .CreateLogger("Startup.ProgramExerciseSync");

    var stopwatch = Stopwatch.StartNew();
    var result = await syncService.SyncSavedAndPublishedPlansAsync();
    stopwatch.Stop();

    logger.LogInformation(
        "Program exercise sync completed in {ElapsedMs} ms (scanned: {Scanned}, candidates: {Candidates}, updated plans: {UpdatedPlans}, updated rows: {UpdatedRows}).",
        stopwatch.ElapsedMilliseconds,
        result.PlansScanned,
        result.CandidatePlans,
        result.PlansUpdated,
        result.RowsUpdated);
}

