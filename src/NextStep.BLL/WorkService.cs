using System.Globalization;

namespace NextStep.BLL;

public sealed class WorkService(IWorkRepository repository, IEnvironmentLauncher launcher)
{
    private static readonly string[] ProjectStatuses = ["active", "waiting", "finished", "archived"];
    private static readonly string[] TaskStatuses = ["pending", "blocked", "done", "cancelled"];
    private static readonly string[] TaskTypes = ["action", "exploration", "planning"];
    private static readonly string[] ResourceTypes = ["folder", "editor", "repository", "page"];

    private static string UtcNow() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    private static string Id() => Guid.NewGuid().ToString("D");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }
    private static void RequireDate(string? value) => Require(
        value is null || DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _), "Usa una fecha con formato AAAA-MM-DD.");

    public object Snapshot()
    {
        using var work = repository.Open();
        return work.Snapshot();
    }

    public Dictionary<string, object?> CreateGoal(GoalInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Title), "El objetivo necesita un título.");
        RequireDate(input.TargetOn);
        using var work = repository.Open();
        var id = Id();
        work.InsertGoal(id, input with { Title = input.Title.Trim() }, UtcNow());
        return work.Goal(id)!;
    }

    public Dictionary<string, object?> CreateClient(ClientInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Name), "El cliente necesita un nombre.");
        using var work = repository.Open();
        var id = Id();
        work.InsertClient(id, input with { Name = input.Name.Trim() }, UtcNow());
        return work.Client(id)!;
    }

    private static void EnsurePlanning(IWorkUnit work, string projectId, string projectName)
    {
        if (!work.HasPendingTask(projectId))
            work.InsertPlanningTask(Id(), projectId, "Definir el siguiente paso de " + projectName, UtcNow());
    }

    public Dictionary<string, object?> CreateProject(ProjectInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Name), "El proyecto necesita un nombre.");
        RequireDate(input.DueOn);
        using var work = repository.Open();
        work.BeginTransaction();
        var id = Id(); var now = UtcNow();
        work.InsertProject(id, input with { Name = input.Name.Trim() }, now);
        work.AddEvent(Id(), id, "created", null, now);
        EnsurePlanning(work, id, input.Name.Trim());
        work.Commit();
        return work.Project(id)!;
    }

    public Dictionary<string, object?> CreateTask(string projectId, TaskInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Title), "La tarea necesita una acción concreta.");
        Require(TaskTypes.Contains(input.Type), "Tipo de tarea inválido.");
        Require(input.EstimatedMinutes is null or > 0, "La duración debe ser positiva.");
        Require(input.Type != "exploration" || input.EstimatedMinutes is > 0,
            "Una exploración necesita tiempo reservado.");
        Require(input.Priority is >= 1 and <= 3, "La prioridad debe estar entre 1 y 3.");
        RequireDate(input.DueOn);
        using var work = repository.Open();
        work.BeginTransaction();
        var project = work.GetProjectState(projectId);
        Require(project?.Status == "active", "El proyecto debe estar activo.");
        var id = Id();
        work.InsertTask(id, projectId, input with { Title = input.Title.Trim() }, UtcNow());
        if (input.Type != "planning") work.RemoveAutoPlanning(projectId);
        work.Commit();
        return work.Task(id)!;
    }

    public Dictionary<string, object?> UpdateTask(string taskId, TaskUpdate input)
    {
        Require(TaskStatuses.Contains(input.Status), "Estado de tarea inválido.");
        RequireDate(input.ReviewOn);
        if (input.Status == "blocked")
        {
            Require(!string.IsNullOrWhiteSpace(input.BlockedReason), "Indica por qué está bloqueada.");
            Require(input.ReviewOn is not null, "Indica cuándo revisar el bloqueo.");
        }
        using var work = repository.Open();
        work.BeginTransaction();
        var task = work.GetTaskState(taskId);
        Require(task is not null, "Tarea desconocida.");
        if (input.Status == "done" && task!.Type == "exploration")
            Require(!string.IsNullOrWhiteSpace(input.Result), "Registra qué descubriste en la exploración.");
        var projectId = task!.ProjectId;
        work.UpdateTask(taskId, input, UtcNow());
        if (input.Status == "pending" && task.Type != "planning")
            work.RemoveAutoPlanning(projectId);
        var project = work.GetProjectState(projectId)!;
        if (project.Status == "active") EnsurePlanning(work, projectId, project.Name);
        work.Commit();
        return work.Task(taskId)!;
    }

    public Dictionary<string, object?> SetProjectStatus(string projectId, ProjectStatusInput input)
    {
        Require(ProjectStatuses.Contains(input.Status), "Estado de proyecto inválido.");
        RequireDate(input.ReviewOn);
        if (input.Status == "waiting") Require(input.ReviewOn is not null, "Indica cuándo revisar la espera.");
        using var work = repository.Open();
        work.BeginTransaction();
        var project = work.GetProjectState(projectId);
        Require(project is not null, "Proyecto desconocido.");
        var previous = project!.Status;
        if (previous == input.Status) return work.Project(projectId)!;
        var eventType = input.Status switch
        {
            "active" when previous is "finished" or "archived" => "reopened",
            "active" => "resumed",
            "finished" => "finished",
            "archived" => "archived",
            _ => "waiting"
        };
        var now = UtcNow();
        work.UpdateProjectStatus(projectId, input, now);
        work.AddEvent(Id(), projectId, eventType, input.Note, now);
        if (input.Status == "active") EnsurePlanning(work, projectId, project.Name);
        work.Commit();
        return work.Project(projectId)!;
    }

    public Dictionary<string, object?> AddResource(string projectId, ResourceInput input)
    {
        Require(ResourceTypes.Contains(input.Type), "Tipo de recurso inválido.");
        Require(!string.IsNullOrWhiteSpace(input.Target), "El recurso necesita una ruta o URL.");
        Require(input.Platform is "any" or "windows" or "linux", "Plataforma inválida.");
        using var work = repository.Open();
        Require(work.GetProjectState(projectId) is not null, "Proyecto desconocido.");
        var id = Id();
        work.InsertResource(id, projectId, input with { Target = input.Target.Trim() }, UtcNow());
        return work.Resource(id)!;
    }

    public List<Dictionary<string, object?>> Resources(string projectId)
    {
        using var work = repository.Open();
        return work.Resources(projectId);
    }

    public List<object> PrepareEnvironment(string projectId) => launcher.Prepare(Resources(projectId));

    public List<object> Recommendations(string? projectId, int minutes)
    {
        Require(minutes is >= 5 and <= 480, "El tiempo disponible debe estar entre 5 y 480 minutos.");
        using var work = repository.Open();
        var rows = work.RecommendationCandidates(projectId, minutes);
        return rows.Select(candidate =>
        {
            var dueText = candidate.TaskDue ?? candidate.DeliverableDue ?? candidate.ProjectDue;
            var days = dueText is null ? int.MaxValue : DateOnly.Parse(dueText, CultureInfo.InvariantCulture).DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
            var score = (days < 0 ? 60 : days <= 2 ? 45 : days <= 7 ? 25 : 0) + (4 - candidate.Priority) * 10;
            if (candidate.Type == "planning") score -= 8;
            var reason = candidate.Type == "planning" ? "Falta definir el siguiente paso" :
                candidate.Type == "exploration" ? "Tiempo reservado para explorar" :
                days < 0 ? "Fecha límite vencida" : days <= 2 ? "Fecha límite cercana" :
                candidate.EstimatedMinutes is null ? "Falta estimar el tiempo" :
                $"Cabe en {candidate.EstimatedMinutes} minutos";
            return new { row = candidate.ResponseRow, score, reason, title = candidate.TaskTitle };
        }).OrderByDescending(item => item.score).ThenBy(item => item.title)
          .Take(10).Select(item => (object)new { item.row, item.score, item.reason }).ToList();
    }

    public List<Dictionary<string, object?>> Events(string projectId)
    {
        using var work = repository.Open();
        return work.Events(projectId);
    }
}
