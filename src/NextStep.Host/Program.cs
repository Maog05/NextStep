using Microsoft.Extensions.FileProviders;
using NextStep.BLL;
using NextStep.DAL;
using NextStep.Integrations;
using System.Net;
using System.Security.Cryptography;

var dataDirectory = Environment.GetEnvironmentVariable("NEXTSTEP_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDirectory))
{
    var baseDirectory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    if (string.IsNullOrWhiteSpace(baseDirectory))
        baseDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share");
    dataDirectory = Path.Combine(baseDirectory, "NextStep");
}

IWorkRepository repository = new SqliteWorkRepository(dataDirectory);
repository.Initialize();
var keyPath = Path.Combine(dataDirectory, "access.key");
if (!File.Exists(keyPath)) File.WriteAllText(keyPath, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
var accessKey = File.ReadAllText(keyPath).Trim();

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton(repository);
builder.Services.AddSingleton<IEnvironmentLauncher, SystemEnvironmentLauncher>();
builder.Services.AddSingleton<WorkService>();
var port = int.TryParse(Environment.GetEnvironmentVariable("NEXTSTEP_PORT"), out var configuredPort)
    ? configuredPort : 45827;
var lanEnabled = Environment.GetEnvironmentVariable("NEXTSTEP_LAN") == "1";
builder.WebHost.UseUrls($"http://{(lanEnabled ? "0.0.0.0" : "127.0.0.1")}:{port}");
var app = builder.Build();
var work = app.Services.GetRequiredService<WorkService>();

app.Use(async (context, next) =>
{
    if (!context.Request.Path.StartsWithSegments("/api") ||
        context.Request.Path == "/api/health" || context.Request.Path == "/api/pair")
    {
        await next(); return;
    }
    var supplied = context.Request.Headers["X-NextStep-Key"].ToString();
    var actual = System.Text.Encoding.UTF8.GetBytes(accessKey);
    var candidate = System.Text.Encoding.UTF8.GetBytes(supplied);
    if (actual.Length != candidate.Length || !CryptographicOperations.FixedTimeEquals(actual, candidate))
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = "Dispositivo sin emparejar." });
        return;
    }
    await next();
});

app.MapGet("/api/health", () => new { status = "ok" });
app.MapGet("/api/pair", (HttpContext context) =>
{
    if (context.Connection.RemoteIpAddress is not { } address || !IPAddress.IsLoopback(address))
        return Results.Forbid();
    return Results.Ok(new { key = accessKey });
});
app.MapGet("/api/snapshot", () => work.Snapshot());
app.MapGet("/api/recommendations", (string? projectId, int? minutes) =>
    Safe(() => Results.Ok(work.Recommendations(projectId, minutes ?? 60))));
app.MapPost("/api/goals", (GoalInput input) => Safe(() => Results.Created("/api/goals", work.CreateGoal(input))));
app.MapPost("/api/clients", (ClientInput input) => Safe(() => Results.Created("/api/clients", work.CreateClient(input))));
app.MapPost("/api/projects", (ProjectInput input) => Safe(() => Results.Created("/api/projects", work.CreateProject(input))));
app.MapPatch("/api/projects/{id}/status", (string id, ProjectStatusInput input) =>
    Safe(() => Results.Ok(work.SetProjectStatus(id, input))));
app.MapGet("/api/projects/{id}/events", (string id) => work.Events(id));
app.MapPost("/api/projects/{id}/tasks", (string id, TaskInput input) =>
    Safe(() => Results.Created($"/api/tasks", work.CreateTask(id, input))));
app.MapPatch("/api/tasks/{id}", (string id, TaskUpdate input) =>
    Safe(() => Results.Ok(work.UpdateTask(id, input))));
app.MapPost("/api/projects/{id}/resources", (string id, ResourceInput input) =>
    Safe(() => Results.Created("/api/resources", work.AddResource(id, input))));
app.MapPost("/api/projects/{id}/prepare", (string id) => Safe(() =>
{
    var results = work.PrepareEnvironment(id);
    return Results.Ok(results);
}));

var webDirectory = Environment.GetEnvironmentVariable("NEXTSTEP_WEB_DIR")
    ?? Path.Combine(AppContext.BaseDirectory, "wwwroot");
if (!Directory.Exists(webDirectory))
{
    foreach (var start in new[] { AppContext.BaseDirectory, builder.Environment.ContentRootPath })
    {
        for (var directory = new DirectoryInfo(start); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "web", "dist");
            if (Directory.Exists(candidate)) { webDirectory = candidate; break; }
        }
        if (Directory.Exists(webDirectory)) break;
    }
}
if (Directory.Exists(webDirectory))
{
    var files = new PhysicalFileProvider(webDirectory);
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
    app.MapFallback(async context =>
    {
        context.Response.ContentType = "text/html; charset=utf-8";
        await context.Response.SendFileAsync(Path.Combine(webDirectory, "index.html"));
    });
}
else app.MapGet("/", () => Results.Content("Compila web/ con npm run build para mostrar la interfaz.", "text/plain"));

Console.WriteLine($"NextStep: http://127.0.0.1:{port}");
Console.WriteLine($"Datos personales: {dataDirectory}");
if (lanEnabled) Console.WriteLine("Acceso LAN habilitado. Usa la clave de emparejamiento mostrada en la interfaz local.");
app.Run();

static IResult Safe(Func<IResult> action)
{
    try { return action(); }
    catch (ArgumentException error) { return Results.BadRequest(new { error = error.Message }); }
    catch (DataConstraintException error) { return Results.BadRequest(new { error = error.Message }); }
}
