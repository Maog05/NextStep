using Microsoft.Data.Sqlite;
using System.Globalization;

namespace NextStep.Host;

public sealed class DataStore
{
    private readonly string connectionString;
    private static readonly string[] ProjectStatuses = ["active", "waiting", "finished", "archived"];
    private static readonly string[] TaskStatuses = ["pending", "blocked", "done", "cancelled"];
    private static readonly string[] TaskTypes = ["action", "exploration", "planning"];
    private static readonly string[] ResourceTypes = ["folder", "editor", "repository", "page"];

    public string DataDirectory { get; }

    public DataStore(string dataDirectory)
    {
        DataDirectory = dataDirectory;
        Directory.CreateDirectory(dataDirectory);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, "nextstep.db"),
            ForeignKeys = true,
            Pooling = true
        }.ToString();
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    public void Initialize()
    {
        using var db = Open();
        using var version = db.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        var current = Convert.ToInt32(version.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (current > 1) throw new InvalidOperationException("La base de datos fue creada por una versión más reciente.");
        if (current == 1) return;
        using var command = db.CreateCommand();
        command.CommandText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "schema.sql"));
        command.ExecuteNonQuery();
    }

    private static string UtcNow() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    private static string Id() => Guid.NewGuid().ToString("D");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new ArgumentException(message);
    }
    private static void RequireDate(string? value)
    {
        Require(value is null || DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out _), "Usa una fecha con formato AAAA-MM-DD.");
    }
    private static object? DbValue(object? value) => value ?? DBNull.Value;

    private static int Execute(SqliteConnection db, string sql, params (string Name, object? Value)[] args)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, DbValue(value));
        return command.ExecuteNonQuery();
    }

    private static List<Dictionary<string, object?>> Query(SqliteConnection db, string sql,
        params (string Name, object? Value)[] args)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, DbValue(value));
        using var reader = command.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>();
            for (var i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static string? Text(Dictionary<string, object?> row, string key) => row[key]?.ToString();
    private static Dictionary<string, object?>? One(SqliteConnection db, string sql,
        params (string Name, object? Value)[] args) => Query(db, sql, args).FirstOrDefault();

    public object Snapshot()
    {
        using var db = Open();
        return new
        {
            goals = Query(db, "SELECT * FROM goals ORDER BY created_at DESC"),
            clients = Query(db, "SELECT * FROM clients ORDER BY name"),
            projects = Query(db, "SELECT * FROM projects ORDER BY created_at DESC"),
            deliverables = Query(db, "SELECT * FROM deliverables ORDER BY created_at"),
            tasks = Query(db, "SELECT * FROM tasks ORDER BY created_at"),
            resources = Query(db, "SELECT * FROM project_resources ORDER BY open_order, created_at"),
            reminders = Query(db, "SELECT * FROM reminders ORDER BY remind_at")
        };
    }

    public Dictionary<string, object?> CreateGoal(GoalInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Title), "El objetivo necesita un título.");
        RequireDate(input.TargetOn);
        using var db = Open();
        var id = Id(); var now = UtcNow();
        Execute(db, "INSERT INTO goals (id,title,description,status,target_on,created_at,updated_at) VALUES ($id,$title,$description,'active',$target,$now,$now)",
            ("$id", id), ("$title", input.Title.Trim()), ("$description", input.Description), ("$target", input.TargetOn), ("$now", now));
        return One(db, "SELECT * FROM goals WHERE id=$id", ("$id", id))!;
    }

    public Dictionary<string, object?> CreateClient(ClientInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Name), "El cliente necesita un nombre.");
        using var db = Open();
        var id = Id(); var now = UtcNow();
        Execute(db, "INSERT INTO clients (id,name,notes,created_at,updated_at) VALUES ($id,$name,$notes,$now,$now)",
            ("$id", id), ("$name", input.Name.Trim()), ("$notes", input.Notes), ("$now", now));
        return One(db, "SELECT * FROM clients WHERE id=$id", ("$id", id))!;
    }

    public Dictionary<string, object?> CreateProject(ProjectInput input)
    {
        Require(!string.IsNullOrWhiteSpace(input.Name), "El proyecto necesita un nombre.");
        RequireDate(input.DueOn);
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var id = Id(); var now = UtcNow();
        Execute(db, "INSERT INTO projects (id,goal_id,client_id,name,desired_outcome,done_when,status,due_on,created_at,updated_at) VALUES ($id,$goal,$client,$name,$outcome,$done,'active',$due,$now,$now)",
            ("$id", id), ("$goal", input.GoalId), ("$client", input.ClientId),
            ("$name", input.Name.Trim()), ("$outcome", input.DesiredOutcome),
            ("$done", input.DoneWhen), ("$due", input.DueOn), ("$now", now));
        Event(db, id, "created", null);
        EnsurePlanning(db, id, input.Name.Trim());
        transaction.Commit();
        return One(db, "SELECT * FROM projects WHERE id=$id", ("$id", id))!;
    }

    private static void Event(SqliteConnection db, string projectId, string type, string? note) =>
        Execute(db, "INSERT INTO project_events (id,project_id,type,note,occurred_at) VALUES ($id,$project,$type,$note,$now)",
            ("$id", Id()), ("$project", projectId), ("$type", type), ("$note", note), ("$now", UtcNow()));

    private static void EnsurePlanning(SqliteConnection db, string projectId, string name)
    {
        var open = One(db, "SELECT id FROM tasks WHERE project_id=$project AND status='pending' LIMIT 1", ("$project", projectId));
        if (open is not null) return;
        var now = UtcNow();
        Execute(db, "INSERT INTO tasks (id,project_id,title,type,status,estimated_minutes,priority,is_auto_generated,created_at,updated_at) VALUES ($id,$project,$title,'planning','pending',15,2,1,$now,$now)",
            ("$id", Id()), ("$project", projectId),
            ("$title", "Definir el siguiente paso de " + name), ("$now", now));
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
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var project = One(db, "SELECT * FROM projects WHERE id=$id", ("$id", projectId));
        Require(project is not null && project["status"]?.ToString() == "active", "El proyecto debe estar activo.");
        var id = Id(); var now = UtcNow();
        Execute(db, "INSERT INTO tasks (id,project_id,deliverable_id,title,details,type,status,estimated_minutes,priority,due_on,created_at,updated_at) VALUES ($id,$project,$deliverable,$title,$details,$type,'pending',$minutes,$priority,$due,$now,$now)",
            ("$id", id), ("$project", projectId), ("$deliverable", input.DeliverableId),
            ("$title", input.Title.Trim()), ("$details", input.Details), ("$type", input.Type),
            ("$minutes", input.EstimatedMinutes), ("$priority", input.Priority),
            ("$due", input.DueOn), ("$now", now));
        if (input.Type != "planning") Execute(db,
            "DELETE FROM tasks WHERE project_id=$project AND type='planning' AND status='pending' AND is_auto_generated=1",
            ("$project", projectId));
        transaction.Commit();
        return One(db, "SELECT * FROM tasks WHERE id=$id", ("$id", id))!;
    }

    public Dictionary<string, object?> UpdateTask(string taskId, TaskUpdate input)
    {
        Require(TaskStatuses.Contains(input.Status), "Estado de tarea inválido.");
        RequireDate(input.ReviewOn);
        if (input.Status == "blocked") Require(!string.IsNullOrWhiteSpace(input.BlockedReason),
            "Indica por qué está bloqueada.");
        if (input.Status == "blocked") Require(input.ReviewOn is not null,
            "Indica cuándo revisar el bloqueo.");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var task = One(db, "SELECT * FROM tasks WHERE id=$id", ("$id", taskId));
        Require(task is not null, "Tarea desconocida.");
        if (input.Status == "done" && task!["type"]?.ToString() == "exploration")
            Require(!string.IsNullOrWhiteSpace(input.Result), "Registra qué descubriste en la exploración.");
        var projectId = Text(task!, "project_id")!;
        Execute(db, "UPDATE tasks SET status=$status,blocked_reason=$reason,review_on=$review,result=$result,completed_at=$completed,updated_at=$now WHERE id=$id",
            ("$status", input.Status), ("$reason", input.Status == "blocked" ? input.BlockedReason : null),
            ("$review", input.Status == "blocked" ? input.ReviewOn : null),
            ("$result", input.Result), ("$completed", input.Status == "done" ? UtcNow() : null),
            ("$now", UtcNow()), ("$id", taskId));
        if (input.Status == "pending" && task!["type"]?.ToString() != "planning")
            Execute(db, "DELETE FROM tasks WHERE project_id=$project AND type='planning' AND status='pending' AND is_auto_generated=1",
                ("$project", projectId));
        var project = One(db, "SELECT * FROM projects WHERE id=$id", ("$id", projectId))!;
        if (Text(project, "status") == "active") EnsurePlanning(db, projectId, Text(project, "name")!);
        transaction.Commit();
        return One(db, "SELECT * FROM tasks WHERE id=$id", ("$id", taskId))!;
    }

    public Dictionary<string, object?> SetProjectStatus(string projectId, ProjectStatusInput input)
    {
        Require(ProjectStatuses.Contains(input.Status), "Estado de proyecto inválido.");
        RequireDate(input.ReviewOn);
        if (input.Status == "waiting") Require(input.ReviewOn is not null, "Indica cuándo revisar la espera.");
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var project = One(db, "SELECT * FROM projects WHERE id=$id", ("$id", projectId));
        Require(project is not null, "Proyecto desconocido.");
        var previous = project!["status"]?.ToString();
        if (previous == input.Status) return project;
        var eventType = input.Status switch
        {
            "active" when previous is "finished" or "archived" => "reopened",
            "active" => "resumed",
            "finished" => "finished",
            "archived" => "archived",
            _ => "waiting"
        };
        Execute(db, "UPDATE projects SET status=$status,review_on=$review,finished_at=CASE WHEN $status='finished' THEN $now ELSE finished_at END,archived_at=CASE WHEN $status='archived' THEN $now ELSE archived_at END,updated_at=$now WHERE id=$id",
            ("$status", input.Status), ("$review", input.Status == "waiting" ? input.ReviewOn : null),
            ("$now", UtcNow()), ("$id", projectId));
        Event(db, projectId, eventType, input.Note);
        if (input.Status == "active") EnsurePlanning(db, projectId, Text(project, "name")!);
        transaction.Commit();
        return One(db, "SELECT * FROM projects WHERE id=$id", ("$id", projectId))!;
    }

    public Dictionary<string, object?> AddResource(string projectId, ResourceInput input)
    {
        Require(ResourceTypes.Contains(input.Type), "Tipo de recurso inválido.");
        Require(!string.IsNullOrWhiteSpace(input.Target), "El recurso necesita una ruta o URL.");
        Require(input.Platform is "any" or "windows" or "linux", "Plataforma inválida.");
        using var db = Open();
        Require(One(db, "SELECT id FROM projects WHERE id=$id", ("$id", projectId)) is not null,
            "Proyecto desconocido.");
        var id = Id(); var now = UtcNow();
        Execute(db, "INSERT INTO project_resources (id,project_id,type,platform,target,open_order,enabled,created_at,updated_at) VALUES ($id,$project,$type,$platform,$target,$order,1,$now,$now)",
            ("$id", id), ("$project", projectId), ("$type", input.Type),
            ("$platform", input.Platform), ("$target", input.Target.Trim()),
            ("$order", input.OpenOrder), ("$now", now));
        return One(db, "SELECT * FROM project_resources WHERE id=$id", ("$id", id))!;
    }

    public List<Dictionary<string, object?>> Resources(string projectId)
    {
        using var db = Open();
        return Query(db, "SELECT * FROM project_resources WHERE project_id=$id AND enabled=1 ORDER BY open_order,created_at", ("$id", projectId));
    }

    public List<object> Recommendations(string? projectId, int minutes)
    {
        Require(minutes is >= 5 and <= 480, "El tiempo disponible debe estar entre 5 y 480 minutos.");
        using var db = Open();
        var rows = Query(db, """
            SELECT t.id AS task_id,t.title AS task_title,t.type,t.priority,t.estimated_minutes,
                   t.due_on AS task_due,d.due_on AS deliverable_due,p.due_on AS project_due,
                   p.id AS project_id,p.name AS project_name
            FROM tasks t JOIN projects p ON p.id=t.project_id
            LEFT JOIN deliverables d ON d.id=t.deliverable_id
            WHERE t.status='pending' AND p.status='active'
              AND (t.estimated_minutes IS NULL OR t.estimated_minutes <= $minutes)
              AND ($project IS NULL OR p.id=$project)
            """, ("$minutes", minutes), ("$project", projectId));
        return rows.Select(row =>
        {
            var dueText = Text(row, "task_due") ?? Text(row, "deliverable_due") ?? Text(row, "project_due");
            var days = dueText is null ? int.MaxValue : DateOnly.Parse(dueText, CultureInfo.InvariantCulture).DayNumber - DateOnly.FromDateTime(DateTime.Today).DayNumber;
            var priority = Convert.ToInt32(row["priority"], CultureInfo.InvariantCulture);
            var score = (days < 0 ? 60 : days <= 2 ? 45 : days <= 7 ? 25 : 0) + (4 - priority) * 10;
            if (Text(row, "type") == "planning") score -= 8;
            var reason = Text(row, "type") == "planning" ? "Falta definir el siguiente paso" :
                Text(row, "type") == "exploration" ? "Tiempo reservado para explorar" :
                days < 0 ? "Fecha límite vencida" : days <= 2 ? "Fecha límite cercana" :
                row["estimated_minutes"] is null ? "Falta estimar el tiempo" :
                $"Cabe en {row["estimated_minutes"]} minutos";
            return new { row, score, reason };
        }).OrderByDescending(item => item.score).ThenBy(item => Text(item.row, "task_title"))
          .Take(10).Cast<object>().ToList();
    }

    public List<Dictionary<string, object?>> Events(string projectId)
    {
        using var db = Open();
        return Query(db, "SELECT * FROM project_events WHERE project_id=$id ORDER BY occurred_at DESC", ("$id", projectId));
    }
}

public record GoalInput(string Title, string? Description, string? TargetOn);
public record ClientInput(string Name, string? Notes);
public record ProjectInput(string Name, string? GoalId, string? ClientId, string? DesiredOutcome,
    string? DoneWhen, string? DueOn);
public record TaskInput(string Title, string Type = "action", string? Details = null,
    string? DeliverableId = null, int? EstimatedMinutes = null, int Priority = 2, string? DueOn = null);
public record TaskUpdate(string Status, string? BlockedReason = null, string? ReviewOn = null,
    string? Result = null);
public record ProjectStatusInput(string Status, string? ReviewOn = null, string? Note = null);
public record ResourceInput(string Type, string Target, string Platform = "any", int OpenOrder = 0);
