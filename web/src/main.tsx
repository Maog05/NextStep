import React, { useEffect, useState } from 'react';
import { createRoot } from 'react-dom/client';
import { Theme } from '@astryxdesign/core/theme';
import { Button } from '@astryxdesign/core/Button';
import { Card } from '@astryxdesign/core/Card';
import { Badge } from '@astryxdesign/core/Badge';
import { chocolateTheme } from '@astryxdesign/theme-chocolate/built';
import './style.css';

type Row = Record<string, unknown>;
type Snapshot = { goals: Row[]; clients: Row[]; projects: Row[]; deliverables: Row[]; tasks: Row[]; resources: Row[]; reminders: Row[] };
type Recommendation = { row: Row; score: number; reason: string };
const empty: Snapshot = { goals: [], clients: [], projects: [], deliverables: [], tasks: [], resources: [], reminders: [] };
const str = (value: unknown) => value == null ? '' : String(value);
const labels: Record<string, string> = {
  active: 'Activo', waiting: 'En espera', finished: 'Finalizado', archived: 'Archivado',
  pending: 'Pendiente', blocked: 'Bloqueada', done: 'Hecha', cancelled: 'Cancelada',
  action: 'Acción', exploration: 'Exploración', planning: 'Planificación'
};

function App() {
  const [key, setKey] = useState(localStorage.getItem('nextstep-key') || '');
  const [pairInput, setPairInput] = useState('');
  const [data, setData] = useState<Snapshot>(empty);
  const [recommendations, setRecommendations] = useState<Recommendation[]>([]);
  const [projectId, setProjectId] = useState('');
  const [minutes, setMinutes] = useState(30);
  const [tab, setTab] = useState<'today' | 'projects' | 'settings'>('today');
  const [message, setMessage] = useState('');
  const [newProject, setNewProject] = useState({ name: '', desiredOutcome: '', doneWhen: '', dueOn: '', goalId: '' });
  const [newTask, setNewTask] = useState({ title: '', type: 'action', estimatedMinutes: '30', dueOn: '' });
  const [newResource, setNewResource] = useState({ type: 'folder', target: '', platform: 'any' });

  async function api(path: string, options: RequestInit = {}, token = key) {
    const response = await fetch('/api' + path, {
      ...options,
      headers: { 'Content-Type': 'application/json', 'X-NextStep-Key': token, ...options.headers }
    });
    const body = await response.json().catch(() => ({}));
    if (!response.ok) throw new Error(body.error || `Error ${response.status}`);
    return body;
  }
  async function load(token = key) {
    try {
      const [snapshot, suggestions] = await Promise.all([
        api('/snapshot', {}, token),
        api(`/recommendations?minutes=${minutes}${projectId ? '&projectId=' + encodeURIComponent(projectId) : ''}`, {}, token)
      ]);
      setData(snapshot); setRecommendations(suggestions); setMessage('');
    } catch (error) { setMessage((error as Error).message); }
  }
  useEffect(() => {
    if (key) { load(); return; }
    fetch('/api/pair').then(response => response.ok ? response.json() : null)
      .then(body => { if (body?.key) { localStorage.setItem('nextstep-key', body.key); setKey(body.key); } })
      .catch(() => {});
  }, [key, projectId, minutes]);

  async function mutate(path: string, method: string, body: unknown) {
    try {
      await api(path, { method, body: JSON.stringify(body) });
      await load();
    } catch (error) { setMessage((error as Error).message); }
  }
  const selected = data.projects.find(project => project.id === projectId);
  const activeProjects = data.projects.filter(project => project.status === 'active');
  const selectedTasks = data.tasks.filter(task => task.project_id === projectId);
  const selectedResources = data.resources.filter(resource => resource.project_id === projectId);
  const today = new Date();
  const todayText = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
  const dueReviews = [
    ...data.projects.filter(project => project.status === 'waiting' && str(project.review_on) <= todayText),
    ...data.tasks.filter(task => task.status === 'blocked' && Boolean(task.review_on) && str(task.review_on) <= todayText)
  ];

  if (!key) return <main className="pair"><Card className="panel">
    <div className="eyebrow">NEXTSTEP · DISPOSITIVO NUEVO</div>
    <h1>Conecta con tu computadora</h1>
    <p>Abre NextStep en tu computadora y copia la clave que aparece en Configuración. Debes estar en la misma red.</p>
    <form onSubmit={async event => { event.preventDefault(); try { await api('/snapshot', {}, pairInput.trim()); localStorage.setItem('nextstep-key', pairInput.trim()); setKey(pairInput.trim()); } catch { setMessage('Clave incorrecta.'); } }}>
      <input aria-label="Clave de acceso" value={pairInput} onChange={event => setPairInput(event.target.value)} placeholder="Clave de acceso" />
      <Button type="submit" label="Conectar" variant="primary" />
    </form>{message && <p className="error">{message}</p>}
  </Card></main>;

  return <div className="layout">
    <aside className="sidebar">
      <div className="brand"><span className="brand-icon">↗</span><span>NextStep</span></div>
      <p className="sidebar-caption">TU ESPACIO DE TRABAJO</p>
      <button className={tab === 'today' ? 'nav active' : 'nav'} onClick={() => { setTab('today'); setProjectId(''); }}>◉ &nbsp; Qué hago ahora</button>
      <button className={tab === 'projects' ? 'nav active' : 'nav'} onClick={() => setTab('projects')}>▦ &nbsp; Proyectos</button>
      <button className={tab === 'settings' ? 'nav active' : 'nav'} onClick={() => setTab('settings')}>⚙ &nbsp; Configuración</button>
      <div className="sidebar-bottom">Una próxima acción a la vez.</div>
    </aside>
    <main className="content">
      {message && <div className="alert" role="alert">{message}<button onClick={() => setMessage('')}>×</button></div>}
      {tab === 'today' && <>
        <div className="eyebrow">TU PUNTO DE PARTIDA</div><h1>¿En qué deberías trabajar?</h1>
        <p className="lead">Elige el tiempo que tienes. NextStep buscará una acción concreta entre tus proyectos activos.</p>
        <div className="controls"><div className="segmented">{[15, 30, 60, 120].map(value =>
          <button key={value} className={minutes === value ? 'selected' : ''} onClick={() => setMinutes(value)}>{value} min</button>)}</div>
          <select aria-label="Proyecto" value={projectId} onChange={event => setProjectId(event.target.value)}><option value="">Todos los proyectos</option>
            {activeProjects.map(project => <option key={str(project.id)} value={str(project.id)}>{str(project.name)}</option>)}</select></div>
        {dueReviews.length > 0 && <section className="review-box"><h2>Esperas que toca revisar</h2>
          {dueReviews.map(item => <button key={str(item.id)} onClick={() => { setProjectId(str(item.project_id || item.id)); setTab('projects'); }}>
            {str(item.name || item.title)} · revisión {str(item.review_on)}</button>)}</section>}
        <section className="recommendations">
          {recommendations.length === 0 && <Card className="empty"><h2>Sin acciones para este momento</h2><p>Crea un proyecto o ajusta el tiempo disponible. Si un proyecto no tiene siguiente paso, aparecerá una tarea para definirlo.</p><Button label="Ir a proyectos" variant="primary" onClick={() => setTab('projects')} /></Card>}
          {recommendations.map((item, index) => <Card className="recommendation" key={str(item.row.task_id)} elevation={index === 0 ? 'low' : 'none'}>
            <div className="recommendation-top"><Badge variant={index === 0 ? 'warning' : 'neutral'} label={index === 0 ? 'SUGERENCIA PRINCIPAL' : 'OTRA OPCIÓN'} /><span>{labels[str(item.row.type)]}</span></div>
            <h2>{str(item.row.task_title)}</h2><p className="muted">{str(item.row.project_name)} · {item.reason}</p>
            <div className="actions"><Button label="Marcar hecha" variant="primary" onClick={() => mutate(`/tasks/${item.row.task_id}`, 'PATCH', { status: 'done' })} />
              <Button label="Preparar entorno" onClick={async () => { try { const result = await api(`/projects/${item.row.project_id}/prepare`, { method: 'POST' }); setMessage(result.length ? result.map((r: Row) => str(r.message)).join(' · ') : 'Este proyecto aún no tiene recursos configurados.'); } catch (error) { setMessage((error as Error).message); } }} />
              <Button label="Ver proyecto" variant="ghost" onClick={() => { setProjectId(str(item.row.project_id)); setTab('projects'); }} /></div>
          </Card>)}
        </section>
      </>}
      {tab === 'projects' && <>
        <div className="eyebrow">ORGANIZA TU TRABAJO</div><h1>Proyectos</h1>
        <div className="project-layout"><div className="project-list"><h2>Todos los proyectos</h2>
          {data.projects.map(project => <button key={str(project.id)} className={projectId === project.id ? 'project-item chosen' : 'project-item'} onClick={() => setProjectId(str(project.id))}>
            <strong>{str(project.name)}</strong><span>{labels[str(project.status)]} {project.due_on ? '· ' + str(project.due_on) : ''}</span></button>)}
          {!data.projects.length && <p className="muted">Todavía no hay proyectos.</p>}
          <form className="form-card" onSubmit={async event => { event.preventDefault(); await mutate('/projects', 'POST', { ...newProject, goalId: newProject.goalId || null, dueOn: newProject.dueOn || null }); setNewProject({ name: '', desiredOutcome: '', doneWhen: '', dueOn: '', goalId: '' }); }}>
            <h3>Nuevo proyecto</h3><input required placeholder="Nombre" value={newProject.name} onChange={event => setNewProject({ ...newProject, name: event.target.value })} />
            <input placeholder="¿Qué quieres conseguir?" value={newProject.desiredOutcome} onChange={event => setNewProject({ ...newProject, desiredOutcome: event.target.value })} />
            <input placeholder="¿Cómo sabrás que terminó?" value={newProject.doneWhen} onChange={event => setNewProject({ ...newProject, doneWhen: event.target.value })} />
            <select value={newProject.goalId} onChange={event => setNewProject({ ...newProject, goalId: event.target.value })}><option value="">Sin objetivo general</option>{data.goals.map(goal => <option key={str(goal.id)} value={str(goal.id)}>{str(goal.title)}</option>)}</select>
            <label>Fecha límite opcional<input type="date" value={newProject.dueOn} onChange={event => setNewProject({ ...newProject, dueOn: event.target.value })} /></label><Button type="submit" label="Crear proyecto" variant="primary" />
          </form>
        </div><div className="project-detail">{selected ? <>
          <div className="detail-head"><div><Badge label={labels[str(selected.status)]} variant={selected.status === 'active' ? 'success' : 'neutral'} /><h2>{str(selected.name)}</h2><p>{str(selected.desired_outcome) || 'Define qué quieres conseguir con este proyecto.'}</p></div></div>
          {selected.done_when && <p className="definition"><strong>Terminado cuando:</strong> {str(selected.done_when)}</p>}
          <div className="actions wrap">
            {selected.status !== 'active' && <Button label="Reabrir" onClick={() => mutate(`/projects/${projectId}/status`, 'PATCH', { status: 'active', note: 'Proyecto reabierto' })} />}
            {selected.status === 'active' && <button onClick={() => { const reviewOn = window.prompt('¿Qué día quieres revisar la espera? (AAAA-MM-DD)'); if (reviewOn) mutate(`/projects/${projectId}/status`, 'PATCH', { status: 'waiting', reviewOn }); }}>Poner en espera</button>}
            {selected.status === 'active' && <button onClick={() => { const note = window.prompt('¿Qué quedó finalizado?'); if (note !== null) mutate(`/projects/${projectId}/status`, 'PATCH', { status: 'finished', note }); }}>Finalizar</button>}
            {selected.status !== 'archived' && <button onClick={() => mutate(`/projects/${projectId}/status`, 'PATCH', { status: 'archived' })}>Archivar</button>}
            <Button label="Preparar entorno" onClick={async () => { try { const result = await api(`/projects/${projectId}/prepare`, { method: 'POST' }); setMessage(result.length ? result.map((r: Row) => str(r.message)).join(' · ') : 'Agrega recursos para preparar el entorno.'); } catch (error) { setMessage((error as Error).message); } }} />
          </div>
          <div className="section-title"><h3>Próximas acciones</h3><span>{selectedTasks.filter(task => task.status === 'pending').length} pendientes</span></div>
          {selectedTasks.map(task => <div className="task" key={str(task.id)}><div><strong>{str(task.title)}</strong><p>{labels[str(task.type)]} · {labels[str(task.status)]} · {task.estimated_minutes ? str(task.estimated_minutes) + ' min' : 'Sin estimar'}</p>{Boolean(task.result) && <p>Resultado: {str(task.result)}</p>}</div>
            {task.status === 'pending' && <div className="task-actions"><button onClick={() => { const result = task.type === 'exploration' ? window.prompt('¿Qué descubriste?') : null; if (task.type !== 'exploration' || result?.trim()) mutate(`/tasks/${task.id}`, 'PATCH', { status: 'done', result }); }}>Hecha</button><button onClick={() => { const blockedReason = window.prompt('¿Qué impide continuar?'); if (!blockedReason?.trim()) return; const reviewOn = window.prompt('¿Qué día quieres revisar el bloqueo? (AAAA-MM-DD)'); if (reviewOn) mutate(`/tasks/${task.id}`, 'PATCH', { status: 'blocked', blockedReason, reviewOn }); }}>Bloquear</button></div>}
            {task.status === 'blocked' && <button onClick={() => mutate(`/tasks/${task.id}`, 'PATCH', { status: 'pending' })}>Desbloquear</button>}</div>)}
          {selected.status === 'active' && <form className="inline-form" onSubmit={async event => { event.preventDefault(); await mutate(`/projects/${projectId}/tasks`, 'POST', { ...newTask, estimatedMinutes: Number(newTask.estimatedMinutes), dueOn: newTask.dueOn || null }); setNewTask({ title: '', type: 'action', estimatedMinutes: '30', dueOn: '' }); }}>
            <h3>Añadir acción</h3><input required placeholder="¿Qué harás exactamente?" value={newTask.title} onChange={event => setNewTask({ ...newTask, title: event.target.value })} />
            <div className="form-row"><select value={newTask.type} onChange={event => setNewTask({ ...newTask, type: event.target.value })}><option value="action">Acción</option><option value="exploration">Exploración</option><option value="planning">Planificación</option></select><input type="number" min="5" max="480" aria-label="Minutos estimados" value={newTask.estimatedMinutes} onChange={event => setNewTask({ ...newTask, estimatedMinutes: event.target.value })} /></div>
            <label>Fecha límite opcional<input type="date" value={newTask.dueOn} onChange={event => setNewTask({ ...newTask, dueOn: event.target.value })} /></label><Button type="submit" label="Añadir" variant="primary" /></form>}
          <div className="section-title"><h3>Entorno</h3></div>
          {selectedResources.map(resource => <div className="resource" key={str(resource.id)}><span>{str(resource.type)} · {str(resource.platform)}</span><strong>{str(resource.target)}</strong></div>)}
          <form className="inline-form" onSubmit={async event => { event.preventDefault(); await mutate(`/projects/${projectId}/resources`, 'POST', newResource); setNewResource({ type: 'folder', target: '', platform: 'any' }); }}>
            <h3>Añadir recurso</h3><div className="form-row"><select value={newResource.type} onChange={event => setNewResource({ ...newResource, type: event.target.value })}><option value="folder">Carpeta</option><option value="editor">Editor</option><option value="repository">Repositorio</option><option value="page">Página</option></select>
            <select value={newResource.platform} onChange={event => setNewResource({ ...newResource, platform: event.target.value })}><option value="any">Cualquier sistema</option><option value="windows">Windows</option><option value="linux">Linux</option></select></div>
            <input required placeholder="Ruta absoluta o URL" value={newResource.target} onChange={event => setNewResource({ ...newResource, target: event.target.value })} /><Button type="submit" label="Añadir recurso" /></form>
        </> : <div className="empty"><h2>Elige un proyecto</h2><p>Aquí verás sus acciones y recursos.</p></div>}</div></div>
      </>}
      {tab === 'settings' && <><div className="eyebrow">TU INSTALACIÓN</div><h1>Configuración</h1>
        <div className="settings-grid"><div className="panel"><h2>Objetivos</h2><p>Un objetivo puede agrupar varios proyectos.</p>
          {data.goals.map(goal => <p key={str(goal.id)} className="list-line">{str(goal.title)}</p>)}
          <form onSubmit={async event => { event.preventDefault(); const form = event.currentTarget; const title = (form.elements.namedItem('goal') as HTMLInputElement).value; await mutate('/goals', 'POST', { title }); form.reset(); }}><input name="goal" required placeholder="Nuevo objetivo" /><Button type="submit" label="Crear objetivo" variant="primary" /></form></div>
          <div className="panel"><h2>Acceso desde el teléfono</h2><p>Activa el acceso LAN al iniciar el host. Conecta el teléfono a la misma red y usa esta clave:</p>
            <code className="key">{key}</code><button onClick={() => navigator.clipboard.writeText(key)}>Copiar clave</button><p className="muted">Guárdala como contraseña. No compartas el puerto en internet.</p></div></div>
      </>}
    </main>
  </div>;
}

createRoot(document.getElementById('root')!).render(<Theme theme={chocolateTheme} mode="light"><App /></Theme>);
