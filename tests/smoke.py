"""Prueba el flujo principal de la API con una base nueva y temporal."""

import json
import os
from pathlib import Path
import socket
import subprocess
import tempfile
import time
from urllib.error import HTTPError, URLError
from urllib.request import Request, urlopen
from datetime import date, timedelta


ROOT = Path(__file__).resolve().parents[1]
HOST = Path(os.environ.get(
    "NEXTSTEP_HOST_DLL",
    ROOT / "src/NextStep.Host/bin/Debug/net10.0/NextStep.Host.dll",
))


def free_port():
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        return sock.getsockname()[1]


def request(base, path, key=None, method="GET", body=None):
    headers = {}
    if key:
        headers["X-NextStep-Key"] = key
    if body is not None:
        headers["Content-Type"] = "application/json"
    data = None if body is None else json.dumps(body).encode()
    with urlopen(Request(base + path, data=data, headers=headers, method=method), timeout=3) as response:
        return json.load(response)


def main():
    if not HOST.exists():
        raise FileNotFoundError(f"Compila el host antes de ejecutar la prueba: {HOST}")
    temporary_root = ROOT / ".build-check"
    temporary_root.mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="nextstep-smoke-", dir=temporary_root) as folder:
        data_dir = Path(folder) / "data"
        port = free_port()
        base = f"http://127.0.0.1:{port}"
        env = os.environ.copy()
        env.update(NEXTSTEP_DATA_DIR=str(data_dir), NEXTSTEP_PORT=str(port), NEXTSTEP_LAN="0")
        log_path = Path(folder) / "host.log"
        with log_path.open("w+", encoding="utf-8") as log:
            process = subprocess.Popen(["dotnet", str(HOST)], cwd=ROOT, env=env,
                                       stdout=log, stderr=subprocess.STDOUT)
            try:
                for _ in range(60):
                    if process.poll() is not None:
                        raise RuntimeError("El host terminó durante el inicio.")
                    try:
                        if request(base, "/api/health")["status"] == "ok":
                            break
                    except (URLError, TimeoutError):
                        time.sleep(0.2)
                else:
                    raise TimeoutError("El host no respondió.")

                key = (data_dir / "access.key").read_text(encoding="utf-8").strip()
                assert (data_dir / "nextstep.db").exists(), "La base no se creó."
                try:
                    request(base, "/api/snapshot")
                    raise AssertionError("La API permitió una petición sin clave.")
                except HTTPError as error:
                    assert error.code == 401

                project = request(base, "/api/projects", key, "POST", {"name": "Prueba de capas"})
                project_id = project["id"]

                def pending_plans():
                    snapshot = request(base, "/api/snapshot", key)
                    return [task for task in snapshot["tasks"] if task["project_id"] == project_id
                            and task["type"] == "planning" and task["status"] == "pending"]

                assert len(pending_plans()) == 1, "Falta la planificación inicial."
                task = request(base, f"/api/projects/{project_id}/tasks", key, "POST",
                               {"title": "Implementar pantalla", "estimatedMinutes": 30})
                assert len(pending_plans()) == 0, "La acción no reemplazó la planificación."
                review = (date.today() + timedelta(days=2)).isoformat()
                request(base, f"/api/tasks/{task['id']}", key, "PATCH",
                        {"status": "blocked", "blockedReason": "Esperar respuesta", "reviewOn": review})
                assert len(pending_plans()) == 1, "El bloqueo dejó el proyecto sin siguiente paso."
                request(base, f"/api/tasks/{task['id']}", key, "PATCH", {"status": "pending"})
                assert len(pending_plans()) == 0, "Desbloquear no retiró la planificación automática."
                suggestions = request(base, "/api/recommendations?minutes=30", key)
                assert suggestions[0]["row"]["task_id"] == task["id"]

                resource = request(base, f"/api/projects/{project_id}/resources", key, "POST",
                                   {"type": "folder", "target": str(Path(folder) / "inexistente")})
                launch = request(base, f"/api/projects/{project_id}/prepare", key, "POST", {})
                assert launch[0]["id"] == resource["id"] and not launch[0]["success"]

                for status in ("finished", "archived", "active"):
                    result = request(base, f"/api/projects/{project_id}/status", key, "PATCH",
                                     {"status": status})
                    assert result["status"] == status
                events = request(base, f"/api/projects/{project_id}/events", key)
                assert len(events) == 4, "No se conservó el historial del proyecto."
                print("API smoke: OK")
            except Exception:
                log.flush()
                print(log_path.read_text(encoding="utf-8"))
                raise
            finally:
                process.terminate()
                try:
                    process.wait(timeout=5)
                except subprocess.TimeoutExpired:
                    process.kill()
                    process.wait()


if __name__ == "__main__":
    main()
