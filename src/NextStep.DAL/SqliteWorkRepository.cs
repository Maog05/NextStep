using Microsoft.Data.Sqlite;
using NextStep.BLL;
using System.Globalization;

namespace NextStep.DAL;

public sealed class SqliteWorkRepository : IWorkRepository
{
    private readonly string connectionString;

    public SqliteWorkRepository(string dataDirectory)
    {
        SQLitePCL.Batteries.Init();
        Directory.CreateDirectory(dataDirectory);
        connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(dataDirectory, "nextstep.db"),
            ForeignKeys = true,
            Pooling = true
        }.ToString();
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }

    public void Initialize()
    {
        using var db = OpenConnection();
        using var version = db.CreateCommand();
        version.CommandText = "PRAGMA user_version";
        var current = Convert.ToInt32(version.ExecuteScalar(), CultureInfo.InvariantCulture);
        if (current > 1) throw new InvalidOperationException("La base de datos fue creada por una versión más reciente.");
        if (current == 1) return;
        using var command = db.CreateCommand();
        command.CommandText = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "database", "schema.sql"));
        command.ExecuteNonQuery();
    }

    public IWorkUnit Open() => new SqliteWorkUnit(OpenConnection());
}

internal sealed class SqliteWorkUnit(SqliteConnection db) : IWorkUnit
{
    private SqliteTransaction? transaction;
    private static object DbValue(object? value) => value ?? DBNull.Value;

    public void BeginTransaction() => transaction = db.BeginTransaction();
    public void Commit()
    {
        transaction?.Commit();
        transaction?.Dispose();
        transaction = null;
    }
    public void Dispose()
    {
        transaction?.Dispose();
        db.Dispose();
    }

    private int Execute(string sql, params (string Name, object? Value)[] args)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        foreach (var (name, value) in args) command.Parameters.AddWithValue(name, DbValue(value));
        try { return command.ExecuteNonQuery(); }
        catch (SqliteException error) when (error.SqliteErrorCode == 19)
        { throw new DataConstraintException("Referencia o dato inválido.", error); }
    }

    private List<Dictionary<string, object?>> Query(string sql,
        params (string Name, object? Value)[] args)
    {
        using var command = db.CreateCommand();
        command.Transaction = transaction;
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

    private Dictionary<string, object?>? One(string sql, params (string Name, object? Value)[] args) =>
        Query(sql, args).FirstOrDefault();

    public object Snapshot() => new
    {
        goals = Query("SELECT * FROM goals ORDER BY created_at DESC"),
        clients = Query("SELECT * FROM clients ORDER BY name"),
        projects = Query("SELECT * FROM projects ORDER BY created_at DESC"),
        deliverables = Query("SELECT * FROM deliverables ORDER BY created_at"),
        tasks = Query("SELECT * FROM tasks ORDER BY created_at"),
        resources = Query("SELECT * FROM project_resources ORDER BY open_order, created_at"),
        reminders = Query("SELECT * FROM reminders ORDER BY remind_at")
    };

    public Dictionary<string, object?>? Goal(string id) => One("SELECT * FROM goals WHERE id=$id", ("$id", id));
    public Dictionary<string, object?>? Client(string id) => One("SELECT * FROM clients WHERE id=$id", ("$id", id));
    public Dictionary<string, object?>? Project(string id) => One("SELECT * FROM projects WHERE id=$id", ("$id", id));
    public Dictionary<string, object?>? Task(string id) => One("SELECT * FROM tasks WHERE id=$id", ("$id", id));
    public Dictionary<string, object?>? Resource(string id) => One("SELECT * FROM project_resources WHERE id=$id", ("$id", id));
    public ProjectState? GetProjectState(string id)
    {
        var row = One("SELECT id,name,status FROM projects WHERE id=$id", ("$id", id));
        return row is null ? null : new ProjectState((string)row["id"]!, (string)row["name"]!, (string)row["status"]!);
    }
    public TaskState? GetTaskState(string id)
    {
        var row = One("SELECT id,project_id,type FROM tasks WHERE id=$id", ("$id", id));
        return row is null ? null : new TaskState((string)row["id"]!, (string)row["project_id"]!, (string)row["type"]!);
    }

    public void InsertGoal(string id, GoalInput input, string now) => Execute(
        "INSERT INTO goals (id,title,description,status,target_on,created_at,updated_at) VALUES ($id,$title,$description,'active',$target,$now,$now)",
        ("$id", id), ("$title", input.Title), ("$description", input.Description),
        ("$target", input.TargetOn), ("$now", now));

    public void InsertClient(string id, ClientInput input, string now) => Execute(
        "INSERT INTO clients (id,name,notes,created_at,updated_at) VALUES ($id,$name,$notes,$now,$now)",
        ("$id", id), ("$name", input.Name), ("$notes", input.Notes), ("$now", now));

    public void InsertProject(string id, ProjectInput input, string now) => Execute(
        "INSERT INTO projects (id,goal_id,client_id,name,desired_outcome,done_when,status,due_on,created_at,updated_at) VALUES ($id,$goal,$client,$name,$outcome,$done,'active',$due,$now,$now)",
        ("$id", id), ("$goal", input.GoalId), ("$client", input.ClientId),
        ("$name", input.Name), ("$outcome", input.DesiredOutcome),
        ("$done", input.DoneWhen), ("$due", input.DueOn), ("$now", now));

    public void AddEvent(string id, string projectId, string type, string? note, string occurredAt) => Execute(
        "INSERT INTO project_events (id,project_id,type,note,occurred_at) VALUES ($id,$project,$type,$note,$now)",
        ("$id", id), ("$project", projectId), ("$type", type), ("$note", note), ("$now", occurredAt));

    public bool HasPendingTask(string projectId) => One(
        "SELECT id FROM tasks WHERE project_id=$project AND status='pending' LIMIT 1", ("$project", projectId)) is not null;

    public void InsertPlanningTask(string id, string projectId, string title, string now) => Execute(
        "INSERT INTO tasks (id,project_id,title,type,status,estimated_minutes,priority,is_auto_generated,created_at,updated_at) VALUES ($id,$project,$title,'planning','pending',15,2,1,$now,$now)",
        ("$id", id), ("$project", projectId), ("$title", title), ("$now", now));

    public void InsertTask(string id, string projectId, TaskInput input, string now) => Execute(
        "INSERT INTO tasks (id,project_id,deliverable_id,title,details,type,status,estimated_minutes,priority,due_on,created_at,updated_at) VALUES ($id,$project,$deliverable,$title,$details,$type,'pending',$minutes,$priority,$due,$now,$now)",
        ("$id", id), ("$project", projectId), ("$deliverable", input.DeliverableId),
        ("$title", input.Title), ("$details", input.Details), ("$type", input.Type),
        ("$minutes", input.EstimatedMinutes), ("$priority", input.Priority),
        ("$due", input.DueOn), ("$now", now));

    public void RemoveAutoPlanning(string projectId) => Execute(
        "DELETE FROM tasks WHERE project_id=$project AND type='planning' AND status='pending' AND is_auto_generated=1",
        ("$project", projectId));

    public void UpdateTask(string taskId, TaskUpdate input, string now) => Execute(
        "UPDATE tasks SET status=$status,blocked_reason=$reason,review_on=$review,result=$result,completed_at=$completed,updated_at=$now WHERE id=$id",
        ("$status", input.Status), ("$reason", input.Status == "blocked" ? input.BlockedReason : null),
        ("$review", input.Status == "blocked" ? input.ReviewOn : null),
        ("$result", input.Result), ("$completed", input.Status == "done" ? now : null),
        ("$now", now), ("$id", taskId));

    public void UpdateProjectStatus(string projectId, ProjectStatusInput input, string now) => Execute(
        "UPDATE projects SET status=$status,review_on=$review,finished_at=CASE WHEN $status='finished' THEN $now ELSE finished_at END,archived_at=CASE WHEN $status='archived' THEN $now ELSE archived_at END,updated_at=$now WHERE id=$id",
        ("$status", input.Status), ("$review", input.Status == "waiting" ? input.ReviewOn : null),
        ("$now", now), ("$id", projectId));

    public void InsertResource(string id, string projectId, ResourceInput input, string now) => Execute(
        "INSERT INTO project_resources (id,project_id,type,platform,target,open_order,enabled,created_at,updated_at) VALUES ($id,$project,$type,$platform,$target,$order,1,$now,$now)",
        ("$id", id), ("$project", projectId), ("$type", input.Type),
        ("$platform", input.Platform), ("$target", input.Target),
        ("$order", input.OpenOrder), ("$now", now));

    public List<Dictionary<string, object?>> Resources(string projectId) => Query(
        "SELECT * FROM project_resources WHERE project_id=$id AND enabled=1 ORDER BY open_order,created_at", ("$id", projectId));

    public List<RecommendationCandidate> RecommendationCandidates(string? projectId, int minutes) => Query("""
        SELECT t.id AS task_id,t.title AS task_title,t.type,t.priority,t.estimated_minutes,
               t.due_on AS task_due,d.due_on AS deliverable_due,p.due_on AS project_due,
               p.id AS project_id,p.name AS project_name
        FROM tasks t JOIN projects p ON p.id=t.project_id
        LEFT JOIN deliverables d ON d.id=t.deliverable_id
        WHERE t.status='pending' AND p.status='active'
          AND (t.estimated_minutes IS NULL OR t.estimated_minutes <= $minutes)
          AND ($project IS NULL OR p.id=$project)
        """, ("$minutes", minutes), ("$project", projectId)).Select(row =>
            new RecommendationCandidate(
                row,
                (string)row["task_title"]!,
                (string)row["type"]!,
                Convert.ToInt32(row["priority"], CultureInfo.InvariantCulture),
                row["estimated_minutes"] is null ? null : Convert.ToInt32(row["estimated_minutes"], CultureInfo.InvariantCulture),
                row["task_due"]?.ToString(), row["deliverable_due"]?.ToString(), row["project_due"]?.ToString()
            )).ToList();

    public List<Dictionary<string, object?>> Events(string projectId) => Query(
        "SELECT * FROM project_events WHERE project_id=$id ORDER BY occurred_at DESC", ("$id", projectId));
}
