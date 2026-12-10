-- NextStep: esquema inicial para SQLite.
-- La aplicación genera los UUID (TEXT) y guarda los instantes en UTC (ISO 8601).
-- PRAGMA foreign_keys debe activarse en CADA conexión abierta por la aplicación.
PRAGMA foreign_keys = ON;

BEGIN TRANSACTION;

CREATE TABLE IF NOT EXISTS goals (
    id TEXT PRIMARY KEY,
    title TEXT NOT NULL CHECK (length(trim(title)) > 0),
    description TEXT,
    status TEXT NOT NULL DEFAULT 'active'
        CHECK (status IN ('active', 'achieved', 'archived')),
    target_on TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS clients (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
    notes TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS projects (
    id TEXT PRIMARY KEY,
    goal_id TEXT REFERENCES goals(id) ON DELETE SET NULL,
    client_id TEXT REFERENCES clients(id) ON DELETE SET NULL,
    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
    desired_outcome TEXT,
    done_when TEXT,
    status TEXT NOT NULL DEFAULT 'active'
        CHECK (status IN ('active', 'waiting', 'finished', 'archived')),
    due_on TEXT,
    review_on TEXT,
    finished_at TEXT,
    archived_at TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS deliverables (
    id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,
    title TEXT NOT NULL CHECK (length(trim(title)) > 0),
    acceptance_criteria TEXT,
    status TEXT NOT NULL DEFAULT 'pending'
        CHECK (status IN ('pending', 'done', 'cancelled')),
    due_on TEXT,
    completed_at TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS tasks (
    id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,
    deliverable_id TEXT REFERENCES deliverables(id) ON DELETE SET NULL,
    title TEXT NOT NULL CHECK (length(trim(title)) > 0),
    details TEXT,
    type TEXT NOT NULL DEFAULT 'action'
        CHECK (type IN ('action', 'exploration', 'planning')),
    status TEXT NOT NULL DEFAULT 'pending'
        CHECK (status IN ('pending', 'blocked', 'done', 'cancelled')),
    estimated_minutes INTEGER CHECK (estimated_minutes IS NULL OR estimated_minutes > 0),
    priority INTEGER NOT NULL DEFAULT 2 CHECK (priority BETWEEN 1 AND 3),
    due_on TEXT,
    blocked_reason TEXT,
    review_on TEXT,
    result TEXT,
    is_auto_generated INTEGER NOT NULL DEFAULT 0 CHECK (is_auto_generated IN (0, 1)),
    completed_at TEXT,
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS project_resources (
    id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,
    type TEXT NOT NULL CHECK (type IN ('folder', 'editor', 'repository', 'page')),
    platform TEXT NOT NULL DEFAULT 'any'
        CHECK (platform IN ('any', 'windows', 'linux')),
    target TEXT NOT NULL CHECK (length(trim(target)) > 0),
    program TEXT,
    open_order INTEGER NOT NULL DEFAULT 0,
    enabled INTEGER NOT NULL DEFAULT 1 CHECK (enabled IN (0, 1)),
    created_at TEXT NOT NULL,
    updated_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS project_events (
    id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,
    type TEXT NOT NULL CHECK (type IN
        ('created', 'waiting', 'resumed', 'finished', 'archived', 'reopened')),
    note TEXT,
    occurred_at TEXT NOT NULL
);

CREATE TABLE IF NOT EXISTS work_sessions (
    id TEXT PRIMARY KEY,
    project_id TEXT NOT NULL REFERENCES projects(id) ON DELETE RESTRICT,
    task_id TEXT REFERENCES tasks(id) ON DELETE SET NULL,
    started_at TEXT NOT NULL,
    ended_at TEXT,
    note TEXT,
    next_step_note TEXT,
    CHECK (ended_at IS NULL OR ended_at >= started_at)
);

CREATE TABLE IF NOT EXISTS reminders (
    id TEXT PRIMARY KEY,
    project_id TEXT REFERENCES projects(id) ON DELETE RESTRICT,
    task_id TEXT REFERENCES tasks(id) ON DELETE RESTRICT,
    remind_at TEXT NOT NULL,
    status TEXT NOT NULL DEFAULT 'pending'
        CHECK (status IN ('pending', 'sent', 'dismissed')),
    created_at TEXT NOT NULL,
    CHECK ((project_id IS NOT NULL) <> (task_id IS NOT NULL))
);

CREATE TABLE IF NOT EXISTS paired_devices (
    id TEXT PRIMARY KEY,
    name TEXT NOT NULL CHECK (length(trim(name)) > 0),
    credential_hash TEXT NOT NULL,
    created_at TEXT NOT NULL,
    last_seen_at TEXT,
    revoked_at TEXT
);

CREATE TABLE IF NOT EXISTS app_settings (
    key TEXT PRIMARY KEY,
    value_json TEXT NOT NULL CHECK (json_valid(value_json))
);

CREATE INDEX IF NOT EXISTS ix_projects_status_due ON projects(status, due_on);
CREATE INDEX IF NOT EXISTS ix_projects_goal ON projects(goal_id);
CREATE INDEX IF NOT EXISTS ix_projects_client ON projects(client_id);
CREATE INDEX IF NOT EXISTS ix_deliverables_project ON deliverables(project_id, status);
CREATE INDEX IF NOT EXISTS ix_tasks_project_status ON tasks(project_id, status);
CREATE INDEX IF NOT EXISTS ix_tasks_due ON tasks(status, due_on);
CREATE INDEX IF NOT EXISTS ix_resources_project_order ON project_resources(project_id, open_order);
CREATE INDEX IF NOT EXISTS ix_events_project_time ON project_events(project_id, occurred_at);
CREATE INDEX IF NOT EXISTS ix_sessions_project_time ON work_sessions(project_id, started_at);
CREATE INDEX IF NOT EXISTS ix_reminders_pending ON reminders(status, remind_at);
CREATE UNIQUE INDEX IF NOT EXISTS ux_tasks_auto_planning
    ON tasks(project_id) WHERE type = 'planning' AND status = 'pending' AND is_auto_generated = 1;

-- Un entregable asociado a una tarea siempre pertenece al mismo proyecto.
CREATE TRIGGER IF NOT EXISTS tasks_deliverable_project_insert
BEFORE INSERT ON tasks
WHEN NEW.deliverable_id IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM deliverables
    WHERE id = NEW.deliverable_id AND project_id = NEW.project_id
)
BEGIN
    SELECT RAISE(ABORT, 'El entregable pertenece a otro proyecto');
END;

CREATE TRIGGER IF NOT EXISTS tasks_deliverable_project_update
BEFORE UPDATE OF project_id, deliverable_id ON tasks
WHEN NEW.deliverable_id IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM deliverables
    WHERE id = NEW.deliverable_id AND project_id = NEW.project_id
)
BEGIN
    SELECT RAISE(ABORT, 'El entregable pertenece a otro proyecto');
END;

-- La identidad de un entregable o tarea no cambia de proyecto; se crea otro registro.
CREATE TRIGGER IF NOT EXISTS deliverables_project_immutable
BEFORE UPDATE OF project_id ON deliverables
WHEN NEW.project_id <> OLD.project_id
BEGIN
    SELECT RAISE(ABORT, 'No se puede mover un entregable de proyecto');
END;

CREATE TRIGGER IF NOT EXISTS tasks_project_immutable
BEFORE UPDATE OF project_id ON tasks
WHEN NEW.project_id <> OLD.project_id
BEGIN
    SELECT RAISE(ABORT, 'No se puede mover una tarea de proyecto');
END;

-- Si una sesión apunta a una tarea, ambos deben pertenecer al mismo proyecto.
CREATE TRIGGER IF NOT EXISTS sessions_task_project_insert
BEFORE INSERT ON work_sessions
WHEN NEW.task_id IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM tasks WHERE id = NEW.task_id AND project_id = NEW.project_id
)
BEGIN
    SELECT RAISE(ABORT, 'La tarea pertenece a otro proyecto');
END;

CREATE TRIGGER IF NOT EXISTS sessions_task_project_update
BEFORE UPDATE OF project_id, task_id ON work_sessions
WHEN NEW.task_id IS NOT NULL AND NOT EXISTS (
    SELECT 1 FROM tasks WHERE id = NEW.task_id AND project_id = NEW.project_id
)
BEGIN
    SELECT RAISE(ABORT, 'La tarea pertenece a otro proyecto');
END;

PRAGMA user_version = 1;
COMMIT;

