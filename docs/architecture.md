# Arquitectura por capas

```mermaid
flowchart LR
    UI["React y app WPF"] --> HOST["NextStep.Host<br/>HTTP, autenticación y entorno"]
    HOST --> BLL["NextStep.BLL<br/>reglas y recomendaciones"]
    HOST --> DAL["NextStep.DAL<br/>implementación SQLite"]
    HOST --> INT["NextStep.Integrations<br/>abrir recursos"]
    DAL -. implementa contrato .-> BLL
    INT -. implementa contrato .-> BLL
    DAL --> DB[(SQLite)]
```

## Responsabilidades

| Proyecto | Responsabilidad | No contiene |
| --- | --- | --- |
| `web` | Pantallas React y llamadas HTTP | SQL o acceso directo al escritorio |
| `NextStep.Desktop.Windows` | Bandeja, inicio automático y apertura de la interfaz | Reglas de tareas o SQL |
| `NextStep.Host` | Rutas HTTP, clave de acceso, archivos web y composición de dependencias | Consultas SQL, puntuación o código de lanzamiento |
| `NextStep.BLL` | Validaciones, transiciones de estado, tarea automática de planificación y recomendaciones | SQLite, HTTP o APIs de Windows |
| `NextStep.DAL` | Conexiones, transacciones, SQL, creación de base y lectura del esquema | Reglas sobre qué trabajo recomendar |
| `NextStep.Integrations` | Abrir carpetas, URL y editores con las APIs del sistema | HTTP, recomendaciones o SQL |

## Dirección de dependencias

`NextStep.BLL` define `IWorkRepository`, `IWorkUnit` e `IEnvironmentLauncher`. La DAL implementa los contratos de persistencia y `NextStep.Integrations` implementa la apertura del entorno. El host registra ambas implementaciones para `WorkService` mediante inyección de dependencias. Así se puede probar la BLL con sustitutos o cambiar una integración sin reescribir las reglas.

Cada operación de negocio abre una unidad de trabajo. Las que modifican varias tablas usan una transacción: crear un proyecto también registra el evento y la tarea de planificación; cambiar el estado de una tarea puede crear o retirar esa tarea automática. La DAL ejecuta el SQL, mientras la BLL decide el orden y las condiciones.

## Datos y API

El esquema sigue en `database/schema.sql`; la DAL lo aplica al iniciar una base vacía. La API conserva las mismas rutas y el formato de respuesta existente. La base y la clave se guardan fuera del repositorio por defecto.

Al agregar una función, define primero la regla en `NextStep.BLL`, añade las operaciones de persistencia necesarias al contrato y su implementación en `NextStep.DAL`, y finalmente expón el caso de uso en `NextStep.Host` y la interfaz.
