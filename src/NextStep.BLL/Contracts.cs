namespace NextStep.BLL;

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

public record ProjectState(string Id, string Name, string Status);
public record TaskState(string Id, string ProjectId, string Type);
public record RecommendationCandidate(
    Dictionary<string, object?> ResponseRow, string TaskTitle, string Type, int Priority,
    int? EstimatedMinutes, string? TaskDue, string? DeliverableDue, string? ProjectDue);

public sealed class DataConstraintException(string message, Exception innerException)
    : Exception(message, innerException);

public interface IWorkRepository
{
    void Initialize();
    IWorkUnit Open();
}

public interface IEnvironmentLauncher
{
    List<object> Prepare(List<Dictionary<string, object?>> resources);
}

// Una unidad mantiene la misma conexión durante cada operación de negocio.
// La BLL decide qué operaciones agrupar; la DAL controla la transacción SQLite.
public interface IWorkUnit : IDisposable
{
    void BeginTransaction();
    void Commit();
    object Snapshot();
    Dictionary<string, object?>? Goal(string id);
    Dictionary<string, object?>? Client(string id);
    Dictionary<string, object?>? Project(string id);
    Dictionary<string, object?>? Task(string id);
    Dictionary<string, object?>? Resource(string id);
    ProjectState? GetProjectState(string id);
    TaskState? GetTaskState(string id);
    void InsertGoal(string id, GoalInput input, string now);
    void InsertClient(string id, ClientInput input, string now);
    void InsertProject(string id, ProjectInput input, string now);
    void AddEvent(string id, string projectId, string type, string? note, string occurredAt);
    bool HasPendingTask(string projectId);
    void InsertPlanningTask(string id, string projectId, string title, string now);
    void InsertTask(string id, string projectId, TaskInput input, string now);
    void RemoveAutoPlanning(string projectId);
    void UpdateTask(string taskId, TaskUpdate input, string now);
    void UpdateProjectStatus(string projectId, ProjectStatusInput input, string now);
    void InsertResource(string id, string projectId, ResourceInput input, string now);
    List<Dictionary<string, object?>> Resources(string projectId);
    List<RecommendationCandidate> RecommendationCandidates(string? projectId, int minutes);
    List<Dictionary<string, object?>> Events(string projectId);
}
