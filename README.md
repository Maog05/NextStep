# NextStep

NextStep convierte objetivos y proyectos en próximas acciones concretas. Cuando tienes un hueco, muestra qué cabe en ese tiempo y por qué lo recomienda. También permite continuar un proyecto específico, registrar exploraciones, finalizarlo, archivarlo y reabrirlo.

## Monorepo

| Ruta | Responsabilidad |
| --- | --- |
| `src/NextStep.Host` | Servidor ASP.NET Core, API, autenticación y apertura del entorno |
| `src/NextStep.BLL` | Validaciones, casos de uso y recomendaciones |
| `src/NextStep.DAL` | Acceso a SQLite y transacciones |
| `src/NextStep.Integrations` | Apertura de recursos del sistema operativo |
| `src/NextStep.Desktop.Windows` | App WPF de bandeja, inicio automático y acceso LAN |
| `web` | Interfaz React adaptable a escritorio y teléfono |
| `database/schema.sql` | Esquema inicial de SQLite |

La separación de responsabilidades y las dependencias están descritas en [docs/architecture.md](docs/architecture.md).

El host funciona en Windows y Linux. En Windows, la app de bandeja inicia el host y abre la interfaz en el navegador. En Linux se puede ejecutar el host y abrir la interfaz en Firefox. La integración con la bandeja y el arranque automático de Linux quedan para una versión posterior.

## Requisitos

- SDK de .NET 10
- Node.js 20 o posterior y npm
- Windows para la app de bandeja; Windows o Linux para el host

## Primer inicio

Desde la raíz del repositorio:

```powershell
cd web
npm install
npm run build
cd ..
dotnet build NextStep.slnx
dotnet run --project src/NextStep.Host
```

Abre `http://127.0.0.1:45827`. La primera ejecución crea automáticamente la base y una clave de acceso. En Windows, ambos quedan en `%LOCALAPPDATA%\NextStep`; en Linux, normalmente en `~/.local/share/NextStep`. Nunca se crean dentro del repositorio salvo que se configure `NEXTSTEP_DATA_DIR` para desarrollo.

Para iniciar la app de bandeja en Windows después de compilar el host:

```powershell
dotnet run --project src/NextStep.Desktop.Windows
```

En su ventana puedes activar **Iniciar en segundo plano al entrar en Windows** y **Permitir acceso desde el teléfono**. Cerrar la ventana la oculta; **Salir** desde la bandeja detiene el host iniciado por la app.

## Acceso desde el teléfono

Activa el acceso LAN en la app de Windows, o inicia el host con `NEXTSTEP_LAN=1`. Usa la dirección local que muestra la app y la clave visible en **Configuración** de la interfaz abierta en la computadora. El teléfono y la computadora deben estar en la misma red; la computadora debe permanecer encendida. No redirijas el puerto a internet. El MVP usa HTTP en la red local, por lo que se recomienda una red de confianza.

Variables opcionales: `NEXTSTEP_DATA_DIR` cambia la carpeta de datos, `NEXTSTEP_PORT` cambia el puerto, `NEXTSTEP_EDITOR` configura el ejecutable del editor (por defecto `code`) y `NEXTSTEP_WEB_DIR` apunta a la compilación de la interfaz.

## Reglas actuales

- Un proyecto activo sin tarea pendiente recibe una tarea automática para definir el siguiente paso.
- Las tareas pueden ser acciones, exploraciones con tiempo reservado o planificación.
- Una tarea bloqueada requiere motivo y fecha de revisión. Una exploración terminada requiere registrar el hallazgo.
- Las recomendaciones toman tareas pendientes de proyectos activos y consideran tiempo disponible, prioridad y fecha límite opcional.
- Los estados de proyecto son activo, en espera, finalizado y archivado. Finalizar, archivar y reabrir conservan el historial.
- Preparar el entorno abre únicamente carpetas, editor, repositorios y páginas configurados para ese proyecto. No hay un endpoint que ejecute comandos arbitrarios.

## API inicial

El navegador envía la clave en `X-NextStep-Key`. `GET /api/pair` entrega la clave solo a conexiones locales; desde otro dispositivo se introduce manualmente. La API incluye:

| Método y ruta | Acción |
| --- | --- |
| `GET /api/snapshot` | Leer objetivos, clientes, proyectos, tareas y recursos |
| `GET /api/recommendations?minutes=30&projectId=...` | Recomendar trabajo global o de un proyecto |
| `POST /api/goals`, `POST /api/clients`, `POST /api/projects` | Crear entidades |
| `PATCH /api/projects/{id}/status` | Esperar, finalizar, archivar o reabrir |
| `POST /api/projects/{id}/tasks`, `PATCH /api/tasks/{id}` | Crear o actualizar tareas |
| `POST /api/projects/{id}/resources` | Configurar recursos |
| `POST /api/projects/{id}/prepare` | Abrir el entorno configurado |
| `GET /api/projects/{id}/events` | Consultar historial del proyecto |

## Datos privados

`.gitignore` excluye `*.db`, archivos auxiliares de SQLite, claves, `data/` y carpetas de compilación. `database/schema.sql` contiene solo la estructura, sin datos personales. Antes de publicar cambios, verifica con `git status --short` que no aparezcan archivos de datos.

## Pendiente para próximas iteraciones

La estructura de base ya contempla entregables, sesiones y recordatorios. Sus flujos completos, notificaciones del sistema, emparejamiento individual de dispositivos, edición exhaustiva y un contenedor WebView2 en Windows todavía no forman parte de esta primera versión.
