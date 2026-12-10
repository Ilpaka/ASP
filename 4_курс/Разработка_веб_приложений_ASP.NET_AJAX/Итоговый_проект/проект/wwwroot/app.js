"use strict";

const $ = (id) => document.getElementById(id);
const statuses = { todo: "К выполнению", inProgress: "В работе", review: "На проверке", done: "Готово" };
const priorities = { low: "Низкий", medium: "Средний", high: "Высокий", urgent: "Срочный" };
const types = { task: "Задача", story: "История", bug: "Ошибка" };
const sprintStates = { planned: "Запланирован", active: "Активен", closed: "Завершён" };
const paths = {
  menu: '<path d="M4 6h16M4 12h16M4 18h16"/>',
  project: '<path d="M12 3 3 8l9 5 9-5-9-5ZM3 12l9 5 9-5M3 16l9 5 9-5"/>',
  chevronDown: '<path d="m6 9 6 6 6-6"/>',
  chevronRight: '<path d="m9 6 6 6-6 6"/>',
  swap: '<path d="m9 8 3-3 3 3m-6 8 3 3 3-3"/>',
  plus: '<path d="M12 5v14M5 12h14"/>',
  board: '<rect x="3" y="4" width="18" height="16" rx="2"/><path d="M9 4v16m6-16v16"/>',
  backlog: '<path d="M8 6h12M8 12h12M8 18h12M4 6h.01M4 12h.01M4 18h.01"/>',
  sprint: '<path d="m13 2-9 12h7l-1 8 9-12h-7l1-8Z"/>',
  search: '<circle cx="10.5" cy="10.5" r="6.5"/><path d="m16 16 4 4"/>',
  user: '<circle cx="12" cy="8" r="3.1"/><path d="M5 20v-1a5 5 0 0 1 5-5h4a5 5 0 0 1 5 5v1"/>',
  priority: '<path d="M5 20V4m0 1h12l-2.8 3.5L17 12H5"/>',
  close: '<path d="m6 6 12 12M18 6 6 18"/>',
  logout: '<path d="M9 4H5v16h4m-1-8h13m-4-4 4 4-4 4"/>',
  dots: '<circle cx="5" cy="12" r="1"/><circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/>',
  task: '<rect x="4" y="4" width="16" height="16" rx="2"/><path d="m8 12 2.5 2.5 5.5-5.5"/>',
  bug: '<path d="M8 7h8v9a4 4 0 0 1-8 0V7Zm0 3L4 7m12 3 4-3M8 14H4m12 0h4M8 18l-3 3m11-3 3 3M10 7V4m4 3V4"/>',
  story: '<path d="M6 4h12v16l-6-4-6 4V4Z"/>',
  low: '<path d="m6 9 6 6 6-6"/>',
  medium: '<path d="M5 9h14M5 15h14"/>',
  high: '<path d="m6 15 6-6 6 6"/>',
  urgent: '<path d="m6 12 6-6 6 6m-12 6 6-6 6 6"/>',
  clock: '<circle cx="12" cy="12" r="9"/><path d="M12 7v5l3 2"/>',
  members: '<circle cx="9" cy="8" r="3"/><path d="M2 19v-1a4 4 0 0 1 4-4h6a4 4 0 0 1 4 4v1M16 5a3 3 0 0 1 0 6m3 3a4 4 0 0 1 3 4v1"/>'
};

function icon(name) {
  return `<svg viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.75" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${paths[name] ?? ""}</svg>`;
}

function esc(value) {
  return String(value ?? "").replace(/[&<>"']/g, (char) => ({
    "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;"
  })[char]);
}

const state = {
  user: null,
  projects: [],
  project: null,
  projectId: null,
  boardId: null,
  view: "board",
  pending: new Set(),
  filters: { query: "", assignee: "", priority: "" },
  focus: null,
  drag: null,
  generation: 0,
  snapshot: 0,
  taskRevision: 0,
  taskReads: new Map(),
  subscribed: null,
  subscribeQueue: Promise.resolve(),
  stopped: false
};

class RequestError extends Error {
  constructor(status, message) {
    super(message);
    this.status = status;
  }
}

const errors = {
  400: "Проверьте введённые данные.",
  401: "Сеанс завершён. Войдите снова.",
  403: "У вас нет прав на это действие.",
  404: "Эта запись недоступна.",
  409: "Данные уже изменились. Обновите их и повторите действие."
};

async function request(path, { method = "GET", data, signal } = {}) {
  const headers = { Accept: "application/json" };
  if (method !== "GET") {
    headers["X-CSRF-TOKEN"] = document.querySelector('meta[name="csrf-token"]')?.content ?? "";
  }
  if (data !== undefined) headers["Content-Type"] = "application/json";
  let response;
  try {
    response = await fetch(`/workspace${path}`, {
      method, headers, signal, cache: "no-store",
      body: data === undefined ? undefined : JSON.stringify(data)
    });
  } catch (error) {
    if (error.name === "AbortError") throw error;
    throw new RequestError(0, "Связь с сервером прервалась. Повторите попытку.");
  }
  if (!response.ok) {
    const body = await response.json().catch(() => null);
    throw new RequestError(response.status, body?.message || errors[response.status] || "Не удалось выполнить запрос.");
  }
  if (response.status === 204 || !response.headers.get("content-type")?.includes("json")) return null;
  return response.json();
}

const projectPath = (id = state.projectId) => `/projects/${encodeURIComponent(id)}`;
const taskPath = (id, projectId = state.projectId) => `${projectPath(projectId)}/tasks/${encodeURIComponent(id)}`;
const board = () => state.project?.boards.find((item) => item.id === state.boardId);
const member = (id) => state.project?.members.find((item) => item.id === id);
const sprintForTask = (id) => state.project?.sprints.find((item) => item.id === id);
const taskById = (id) => state.project?.tasks.find((task) => task.id === id);
const canManage = () => ["owner", "admin"].includes(state.project?.role);
const canCreateTask = () => Boolean(board() && ["owner", "admin", "member"].includes(state.project?.role));
const canChangeTask = (task) => task?.canEdit && sprintForTask(task.sprintId)?.status !== "closed";

function getBoardSprints() {
  return state.project?.sprints.filter((item) => item.boardId === state.boardId) ?? [];
}

function activeSprint() {
  return getBoardSprints().find((sprint) => sprint.status === "active");
}

function userName(person) {
  return person?.name || person?.username || "Без исполнителя";
}

function avatar(person) {
  const name = userName(person);
  if (!person) return `<span class="avatar" role="img" aria-label="${esc(name)}" title="${esc(name)}">${icon("user")}</span>`;
  const initials = name.trim().split(/\s+/).slice(0, 2).map((part) => Array.from(part)[0]).join("").toUpperCase();
  const color = Array.from(person.id ?? name).reduce((sum, char) => sum + char.codePointAt(0), 0) % 4;
  return `<span class="avatar avatar-${color}" role="img" aria-label="${esc(name)}" title="${esc(name)}">${esc(initials)}</span>`;
}

function button(label, { action, classes = "button-neutral", symbol, extra = "" } = {}) {
  return `<button type="button" class="button ${classes}"${action ? ` data-action="${action}"` : ""} ${extra}>${symbol ? icon(symbol) : ""}${esc(label)}</button>`;
}

function badge(value, label) {
  return `<span class="badge" data-status="${esc(value)}">${esc(label)}</span>`;
}

function options(items, selected) {
  return items.map(([value, label]) => `<option value="${esc(value)}"${value === selected ? " selected" : ""}>${esc(label)}</option>`).join("");
}

function fullDate(value) {
  if (!value) return "";
  return new Intl.DateTimeFormat("ru-RU", { day: "numeric", month: "short", timeZone: "UTC" }).format(new Date(value));
}

function dateRange(sprint) {
  return [fullDate(sprint.startDate), fullDate(sprint.endDate)].filter(Boolean).join(" – ");
}

function empty(symbol, title, copy = "", action = "") {
  return `<div class="empty-state"><span class="empty-icon" data-icon="${symbol}">${icon(symbol)}</span><h2>${esc(title)}</h2>${copy ? `<p>${esc(copy)}</p>` : ""}${action}</div>`;
}

function toast(message, error = false, login = false) {
  const box = $("toast");
  window.clearTimeout(toast.timer);
  box.dataset.error = String(error);
  box.textContent = message;
  if (login) {
    const link = document.createElement("a");
    link.href = loginUrl();
    link.textContent = "Войти";
    box.append(link);
  }
  box.hidden = false;
  if (!login) toast.timer = window.setTimeout(() => { box.hidden = true; }, error ? 8000 : 3600);
}

function loginUrl() {
  return `/Account/Login?returnUrl=${encodeURIComponent(location.pathname + location.search)}`;
}

function showError(error) {
  toast(error.message, true, error.status === 401);
}

function renderAccount() {
  $("account").hidden = !state.user;
  $("account-avatar").innerHTML = avatar(state.user);
  $("account-name").textContent = userName(state.user);
  $("account-username").textContent = state.user?.username ?? "";
}

function renderNavigation() {
  const project = state.project;
  $("sidebar-project").textContent = project?.name || "Проекты";
  $("project-nav").hidden = !project;
  $("sidebar-footer").hidden = !project;
  $("project-key").textContent = project?.key ?? "";
  $("new-board").hidden = !canManage();
  $("create-task").hidden = !canCreateTask();
  document.querySelectorAll("[data-view]").forEach((item) => {
    if (item.dataset.view === state.view) item.setAttribute("aria-current", "page");
    else item.removeAttribute("aria-current");
  });
  const html = project?.boards.map((item) => button(item.name, {
    action: "board", classes: "button-quiet", symbol: "board",
    extra: `data-id="${esc(item.id)}" aria-pressed="${item.id === state.boardId}"`
  })).join("") ?? "";
  if ($("board-nav").renderedMarkup !== html) {
    const focused = document.activeElement?.dataset;
    const activeId = focused?.action === "board" ? focused.id : null;
    $("board-nav").innerHTML = html;
    $("board-nav").renderedMarkup = html;
    if (activeId) $("board-nav").querySelector(`[data-id="${CSS.escape(activeId)}"]`)?.focus();
  }
}

function renderHeader() {
  const project = state.project;
  const currentBoard = board();
  $("workspace-header").hidden = !project;
  $("toolbar").hidden = !currentBoard || state.view === "sprints";
  if (!project) return;

  const name = state.view === "backlog" ? "Бэклог" : state.view === "sprints" ? "Спринты" : currentBoard?.name || "Доска";
  const sprint = activeSprint();
  const description = currentBoard && state.view === "board"
    ? sprint ? [sprint.name, dateRange(sprint)].filter(Boolean).join(" · ") : "Все задачи доски"
    : project.description;
  $("crumbs").innerHTML = `<button type="button" data-action="projects">Проекты</button>${icon("chevronRight")}<span>${esc(project.name)}</span>${currentBoard ? `${icon("chevronRight")}<span>${esc(state.view === "board" ? "Доска" : currentBoard.name)}</span>` : ""}`;

  let actions = "";
  if (canManage()) {
    actions += button("Участники", { action: "members", symbol: "members" });
    if (currentBoard && state.view === "sprints") actions += button("Создать спринт", { action: "new-sprint", symbol: "plus", classes: "button-primary" });
    if (currentBoard && state.view === "board" && sprint) {
      actions += button("Завершить спринт", { action: "sprint-close", extra: `data-id="${esc(sprint.id)}"` });
    }
  }
  $("page-heading").innerHTML = `<div><h1>${esc(name)}</h1>${description ? `<p>${esc(description)}</p>` : ""}</div>
    <div class="page-heading-actions">${actions}<div class="sprint-progress" id="sprint-progress" hidden></div></div>`;
  renderProgress();
  renderFilters();
}

function renderProgress() {
  const progress = $("sprint-progress");
  if (!progress) return;
  const sprint = activeSprint();
  progress.hidden = !sprint || state.view !== "board";
  if (progress.hidden) return;
  const tasks = state.project.tasks.filter((task) => task.sprintId === sprint.id);
  const completed = tasks.filter((task) => task.status === "done").length;
  progress.innerHTML = `<span>Выполнено ${completed} из ${tasks.length}</span><progress aria-label="Прогресс спринта" value="${completed}" max="${Math.max(tasks.length, 1)}"></progress>`;
}

function renderFilters() {
  const assignee = $("task-assignee");
  const priority = $("task-priority");
  $("task-search").value = state.filters.query;
  assignee.innerHTML = options([
    ["", "Все исполнители"], ["unassigned", "Без исполнителя"],
    ...state.project.members.map((person) => [person.id, userName(person)])
  ], state.filters.assignee);
  priority.innerHTML = options([["", "Все приоритеты"], ...Object.entries(priorities)], state.filters.priority);
  $("reset-filters").hidden = !hasFilter();
}

function hasFilter() {
  return Object.values(state.filters).some(Boolean);
}

function boardTasks() {
  return state.project.tasks.filter((task) => task.boardId === state.boardId);
}

function passesFilter(task) {
  const { query, assignee, priority } = state.filters;
  const match = `${task.key} ${task.title} ${task.description ?? ""}`.toLocaleLowerCase("ru");
  return match.includes(query.trim().toLocaleLowerCase("ru"))
    && (!assignee || (assignee === "unassigned" ? !task.assigneeId : task.assigneeId === assignee))
    && (!priority || task.priority === priority);
}

function visibleOnBoard(task) {
  const sprint = activeSprint();
  return task.boardId === state.boardId && (!sprint || task.sprintId === sprint.id) && passesFilter(task);
}

function taskKey(task) {
  const type = Object.hasOwn(types, task.type) ? task.type : "task";
  return `<span class="task-key"><span class="task-tag type-${type}" title="${types[type]}" aria-label="${types[type]}">${icon(type)}</span>${esc(task.key)}</span>`;
}

function taskPriority(task) {
  const name = Object.hasOwn(priorities, task.priority) ? task.priority : "medium";
  return `<span class="priority priority-${name}">${icon(name)}${priorities[name]}</span>`;
}

function moveMenu(task) {
  if (!canChangeTask(task)) return '<span data-no-menu aria-hidden="true"></span>';
  return `<label class="task-menu"><span class="icon-button" aria-hidden="true">${icon("dots")}</span>
    <select data-status-select aria-label="Статус ${esc(task.key)}"${state.pending.has(task.id) ? " disabled" : ""}>${options(Object.entries(statuses), task.status)}</select></label>`;
}

function taskCard(task) {
  return `<article class="task-card" data-task-id="${esc(task.id)}" draggable="${canChangeTask(task) && !state.pending.has(task.id)}" aria-busy="${state.pending.has(task.id)}">
    <div class="task-card-head">${taskKey(task)}${moveMenu(task)}</div>
    <button class="task-open" data-action="task" type="button" data-id="${esc(task.id)}"><span class="task-title">${esc(task.title)}</span></button>
    <div class="task-card-foot">${taskPriority(task)}${avatar(member(task.assigneeId))}</div>
  </article>`;
}

function taskRow(task) {
  return `<article class="task-row" data-task-id="${esc(task.id)}" aria-busy="${state.pending.has(task.id)}">
    <button class="task-open" data-action="task" type="button" data-id="${esc(task.id)}">${taskKey(task)}<span class="task-title">${esc(task.title)}</span></button>
    ${badge(task.status, statuses[task.status])}${taskPriority(task)}${avatar(member(task.assigneeId))}${moveMenu(task)}
  </article>`;
}

function renderBoard() {
  return `<div class="kanban">${Object.entries(statuses).map(([status, title]) => `<section class="column" id="column-${status}" data-status="${status}" aria-labelledby="heading-${status}">
    <header class="column-heading"><h2 id="heading-${status}"><span class="status-dot"></span>${title}</h2><span class="column-count">0</span></header>
    <div class="column-tasks"></div>
    ${canCreateTask() ? button("Добавить задачу", { action: "new-task", classes: "button-quiet add-task", symbol: "plus", extra: `data-status="${status}"` }) : ""}
  </section>`).join("")}</div>`;
}

function refreshColumns(only = Object.keys(statuses)) {
  const visible = boardTasks().filter(visibleOnBoard);
  for (const status of only) {
    const column = $(`column-${status}`);
    if (!column) continue;
    const tasks = visible.filter((item) => item.status === status);
    column.querySelector(".column-count").textContent = tasks.length;
    column.querySelector(".column-tasks").innerHTML = tasks.map(taskCard).join("") ||
      `<p class="column-empty">${hasFilter() ? "Нет совпадений" : "Нет задач"}</p>`;
  }
  renderProgress();
}

function backlogGroup(sprint, tasks) {
  const filtered = tasks.filter(passesFilter);
  const caption = sprint ? badge(sprint.status, sprintStates[sprint.status]) : "";
  const add = canCreateTask() && (!sprint || sprint.status !== "closed") ? button("Добавить задачу", {
    action: "new-task", symbol: "plus", classes: "button-quiet", extra: `data-sprint="${esc(sprint?.id ?? "")}"`
  }) : "";
  return `<section class="backlog-group" data-group="${esc(sprint?.id ?? "")}">
    <header class="list-heading"><h2>${esc(sprint?.name || "Бэклог")} ${caption} <span class="column-count">${filtered.length}</span></h2>${add}</header>
    <div class="backlog-tasks">${filtered.map(taskRow).join("") ||
      `<p class="list-empty">${hasFilter() ? "Нет совпадений" : "Нет задач"}</p>`}</div>
  </section>`;
}

function renderBacklog() {
  const tasks = boardTasks();
  const ordered = ["active", "planned", "closed"].flatMap((status) => getBoardSprints().filter((sprint) => sprint.status === status));
  return ordered.map((sprint) => backlogGroup(sprint, tasks.filter((task) => task.sprintId === sprint.id))).join("")
    + backlogGroup(null, tasks.filter((task) => !task.sprintId));
}

function renderSprints() {
  const sprints = ["active", "planned", "closed"].flatMap((status) => getBoardSprints().filter((sprint) => sprint.status === status));
  if (!sprints.length) return empty("sprint", "Спринтов пока нет", "Здесь появятся запланированные и завершённые спринты.");
  return sprints.map((sprint) => {
    const tasks = boardTasks().filter((task) => task.sprintId === sprint.id);
    const description = [dateRange(sprint), `Задач: ${tasks.length}`].filter(Boolean).join(" · ");
    const action = !canManage() || sprint.status === "closed" ? "" : button(
      sprint.status === "active" ? "Завершить" : "Запустить", {
        action: sprint.status === "active" ? "sprint-close" : "sprint-start",
        extra: `data-id="${esc(sprint.id)}"${sprint.status === "planned" && activeSprint() ? ' disabled title="Завершите активный спринт"' : ""}`
      }
    );
    return `<section class="sprint-item"><header class="list-heading">
      <div><h2>${esc(sprint.name)} ${badge(sprint.status, sprintStates[sprint.status])}</h2><p>${esc(description)}</p></div>${action}
      </header>${sprint.goal ? `<p class="sprint-info">${esc(sprint.goal)}</p>` : ""}</section>`;
  }).join("");
}

function renderContent() {
  const content = $("main-content");
  if (!state.project) {
    content.innerHTML = state.projectId
      ? '<div class="empty-state" aria-live="polite">Загрузка проекта…</div>'
      : empty("project", "Нет доступных проектов", "Создайте первый проект, чтобы собрать задачи команды.", button("Создать проект", { action: "new-project", classes: "button-primary", symbol: "plus" }));
    return;
  }
  if (!board()) {
    content.innerHTML = empty("board", "В проекте ещё нет досок", "", canManage() ? button("Создать доску", {
      action: "new-board", classes: "button-primary", symbol: "plus"
    }) : "");
    return;
  }
  if (state.view === "board") {
    content.innerHTML = renderBoard();
    refreshColumns();
  } else {
    content.innerHTML = state.view === "backlog" ? renderBacklog() : renderSprints();
  }
}

function renderWorkspace() {
  renderNavigation();
  renderHeader();
  renderContent();
}

function renderFilterResults() {
  $("reset-filters").hidden = !hasFilter();
  if (!board()) return;
  if (state.view === "board") refreshColumns();
  else if (state.view === "backlog") $("main-content").innerHTML = renderBacklog();
}

function writeLocation() {
  const path = board() ? `/Board/${encodeURIComponent(state.boardId)}` : "/Board";
  const url = state.view === "board" ? path : `${path}?view=${state.view}`;
  if (location.pathname + location.search !== url) history.replaceState(null, "", url);
}

function chooseBoard(id, view = state.view) {
  if (id && !state.project?.boards.some((item) => item.id === id)) return;
  if (state.boardId !== id) state.filters = { query: "", assignee: "", priority: "" };
  state.boardId = id;
  state.view = view;
  writeLocation();
  toggleSidebar(false);
  renderWorkspace();
}

function applyProject(project, requestedBoard = state.boardId) {
  state.project = project;
  state.boardId = project.boards.find((item) => item.id === requestedBoard)?.id ?? project.boards[0]?.id ?? null;
  writeLocation();
  renderWorkspace();
}

async function selectProject(id, preferredBoard = null, snapshot = null, keepView = false) {
  const generation = ++state.generation;
  state.selectedController?.abort();
  state.selectedController = new AbortController();
  state.projectId = id;
  state.project = null;
  state.boardId = null;
  if (!keepView) state.view = "board";
  state.filters = { query: "", assignee: "", priority: "" };
  state.taskReads = new Map();
  renderWorkspace();
  try {
    const project = snapshot ?? await request(projectPath(id), { signal: state.selectedController.signal });
    if (generation !== state.generation) return;
    applyProject(project, preferredBoard);
    await subscribe();
  } catch (error) {
    if (generation !== state.generation || error.name === "AbortError") return;
    renderFailure(error, () => selectProject(id, preferredBoard, null, keepView));
  }
}

function renderFailure(error, retry) {
  const title = error.status === 401 ? errors[401] : "Не удалось загрузить рабочую область";
  const action = error.status === 401
    ? `<a class="button button-primary" href="${esc(loginUrl())}">Войти</a>`
    : '<button type="button" class="button button-primary" id="retry-workspace">Повторить</button>';
  $("main-content").innerHTML = empty("board", title, error.message === title ? "" : error.message, action);
  $("retry-workspace")?.addEventListener("click", retry, { once: true });
}

function updateOneTask(id, updated) {
  if (!state.project) return;
  const previous = taskById(id);
  if (updated && previous && updated.version < previous.version) return;
  if (!updated && !previous) return;
  ++state.taskRevision;
  if (previous) state.project.tasks = state.project.tasks.map((task) => task.id === id ? updated : task).filter(Boolean);
  else state.project.tasks.push(updated);
  if (!board()) return;

  const node = $("main-content").querySelector(`[data-task-id="${CSS.escape(id)}"]`);
  const selectFocused = document.activeElement?.matches("[data-status-select]") &&
    document.activeElement.closest("[data-task-id]") === node;
  const restoreFocus = document.activeElement?.closest?.("[data-task-id]") === node;
  if (state.view === "board") {
    const before = previous && visibleOnBoard(previous) ? previous.status : null;
    const after = updated && visibleOnBoard(updated) ? updated.status : null;
    if (node && before === after && after) node.outerHTML = taskCard(updated);
    else refreshColumns([...new Set([before, after].filter(Boolean))]);
    renderProgress();
  } else if (state.view === "backlog") {
    const sameGroup = previous && updated && previous.sprintId === updated.sprintId;
    if (node && sameGroup && passesFilter(updated)) node.outerHTML = taskRow(updated);
    else if (node || (updated && updated.boardId === state.boardId && passesFilter(updated))) {
      const tasks = boardTasks();
      for (const groupId of new Set([previous?.sprintId ?? "", updated?.sprintId ?? ""])) {
        const group = $("main-content").querySelector(`[data-group="${CSS.escape(groupId)}"]`);
        if (group) group.outerHTML = backlogGroup(sprintForTask(groupId), tasks.filter((task) => (task.sprintId ?? "") === groupId));
      }
    }
  } else if (!previous || !updated || previous.sprintId !== updated.sprintId) {
    $("main-content").innerHTML = renderSprints();
  }
  if (restoreFocus) {
    const selector = selectFocused ? "[data-status-select]" : ".task-open";
    $("main-content").querySelector(`[data-task-id="${CSS.escape(id)}"] ${selector}`)?.focus();
  }
}

async function readTask(id, generation = state.generation) {
  if (generation !== state.generation || !state.project) return;
  const serial = (state.taskReads.get(id) ?? 0) + 1;
  state.taskReads.set(id, serial);
  const oldProject = state.projectId;
  const current = () => generation === state.generation && serial === state.taskReads.get(id);
  try {
    const updated = await request(taskPath(id, oldProject));
    if (current()) updateOneTask(id, updated);
  } catch (error) {
    if (!current()) return;
    if (error.status === 404) updateOneTask(id, null);
    else throw error;
  }
}

async function refreshProject() {
  if (!state.projectId || !state.project) return;
  const generation = state.generation;
  const revision = state.taskRevision;
  const snapshot = ++state.snapshot;
  const project = await request(projectPath());
  if (generation !== state.generation || snapshot !== state.snapshot) return;
  if (revision !== state.taskRevision) {
    queueRefresh();
    return;
  }
  applyProject(project);
}

function queueRefresh() {
  window.clearTimeout(queueRefresh.timer);
  queueRefresh.timer = window.setTimeout(() => refreshProject().catch(showError), 80);
}

function setConnection(status) {
  const labels = {
    connected: "В реальном времени", connecting: "Подключение",
    reconnecting: "Переподключение", offline: "Нет связи"
  };
  $("connection").dataset.state = status;
  $("connection").title = labels[status];
  $("connection").setAttribute("aria-label", labels[status]);
  $("connection-text").textContent = labels[status];
}

let connection;

function subscribe() {
  if (!connection || connection.state !== signalR.HubConnectionState.Connected || !state.project) return Promise.resolve();
  state.subscribeQueue = state.subscribeQueue.catch(() => {}).then(async () => {
    if (connection.state !== signalR.HubConnectionState.Connected || !state.project) return;
    const projectId = state.projectId;
    if (state.subscribed === projectId) return;
    const connectionId = connection.connectionId;
    try {
      await connection.invoke("Subscribe", projectId);
      if (connectionId !== connection.connectionId) return;
      state.subscribed = projectId;
      if (projectId === state.projectId) {
        setConnection("connected");
        queueRefresh();
      }
    } catch (error) {
      if (connection.state === signalR.HubConnectionState.Connected && projectId === state.projectId) {
        setConnection("offline");
        console.warn("Не удалось подписаться на проект", error);
      }
    }
  });
  return state.subscribeQueue;
}

function scheduleLiveConnection() {
  window.clearTimeout(scheduleLiveConnection.timer);
  if (state.stopped) return;
  scheduleLiveConnection.timer = window.setTimeout(startLiveConnection, 4000);
}

async function startLiveConnection() {
  if (state.stopped || !connection || connection.state !== signalR.HubConnectionState.Disconnected) return;
  setConnection("connecting");
  try {
    await connection.start();
    if (state.project) await subscribe();
    else setConnection("connected");
  } catch {
    setConnection("offline");
    scheduleLiveConnection();
  }
}

function connect() {
  if (!window.signalR) {
    setConnection("offline");
    return;
  }
  connection = new signalR.HubConnectionBuilder()
    .withUrl("/hubs/board")
    .withAutomaticReconnect()
    .configureLogging(signalR.LogLevel.Warning)
    .build();

  connection.on("ProjectChanged", (projectId) => {
    if (projectId === state.projectId) queueRefresh();
  });
  connection.on("TaskChanged", (projectId, taskId) => {
    if (projectId !== state.projectId) return;
    readTask(taskId).catch(showError);
    const comments = $("dialog-comments");
    if (comments?.dataset.taskId === taskId) readComments(comments);
  });
  connection.onreconnecting(() => {
    state.subscribed = null;
    setConnection("reconnecting");
  });
  connection.onreconnected(() => {
    if (state.project) subscribe();
    else setConnection("connected");
  });
  connection.onclose(() => {
    state.subscribed = null;
    setConnection("offline");
    scheduleLiveConnection();
  });
  startLiveConnection();
}

async function bootstrap() {
  state.stopped = false;
  try {
    const session = await request("/session");
    if (!session?.user) throw new RequestError(401, errors[401]);
    state.user = session.user;
    const csrf = document.querySelector('meta[name="csrf-token"]');
    if (csrf && session.csrfToken) csrf.content = session.csrfToken;
    renderAccount();
    state.projects = await request("/projects");
    if (!connection) connect();
    const requestedBoard = $("main").dataset.board || null;
    const requestedView = new URLSearchParams(location.search).get("view");
    if (["board", "backlog", "sprints"].includes(requestedView)) state.view = requestedView;
    if (requestedBoard) {
      for (const row of state.projects) {
        const project = await request(projectPath(row.id));
        if (project.boards.some((item) => item.id === requestedBoard)) {
          await selectProject(row.id, requestedBoard, project, true);
          return;
        }
      }
      throw new RequestError(404, "Выбранная доска недоступна.");
    }
    if (state.projects.length) await selectProject(state.projects[0].id, null, null, true);
    else renderWorkspace();
  } catch (error) {
    setConnection("offline");
    renderFailure(error, bootstrap);
  }
}

function openDialog(title, body, meta = "") {
  const dialog = $("dialog");
  if (!dialog.open) state.focus = document.activeElement;
  $("dialog-title").textContent = title;
  $("dialog-meta").textContent = meta;
  $("dialog-meta").hidden = !meta;
  $("dialog-body").innerHTML = body;
  if (!dialog.open) dialog.showModal();
  else $("dialog-body").querySelector("input, select, button, a")?.focus();
}

function closeDialog() {
  if ($("dialog").open) $("dialog").close();
}

function formMarkup(fields, submitLabel) {
  return `<form class="dialog-form" id="workspace-form">${fields}
    <div class="form-message" role="alert" hidden></div>
    <div class="form-actions">${button("Отмена", { action: "dismiss", classes: "button-quiet" })}
      <button class="button button-primary" type="submit">${esc(submitLabel)}</button></div>
    </form>`;
}

function formError(form, error, reload) {
  const alert = form.querySelector(".form-message");
  alert.textContent = error.message;
  alert.hidden = false;
  if (error.status === 401) {
    const link = document.createElement("a");
    link.href = loginUrl();
    link.textContent = "Войти";
    alert.append(link);
  }
  if (error.status === 409 && reload) {
    const control = document.createElement("button");
    control.type = "button";
    control.className = "button button-quiet";
    control.textContent = reload.label;
    control.addEventListener("click", reload.run);
    alert.append(control);
  }
}

function bindSubmit(handle, reload) {
  const form = $("workspace-form");
  form.addEventListener("submit", async (event) => {
    event.preventDefault();
    const submit = form.querySelector('[type="submit"]');
    if (submit.disabled) return;
    const values = Object.fromEntries(new FormData(form));
    form.querySelector(".form-message").hidden = true;
    const elements = [...form.elements].filter((element) => !element.disabled);
    elements.forEach((element) => { element.disabled = true; });
    $("dialog").dataset.saving = "true";
    $("dialog-close").disabled = true;
    try {
      await handle(values);
    } catch (error) {
      formError(form, error, reload);
    } finally {
     delete $("dialog").dataset.saving;
     $("dialog-close").disabled = false;
      elements.forEach((element) => { element.disabled = false; });
    }
  });
}

function createRequest() {
  let payload;
  let requestId;
  return (data) => {
    const serialized = JSON.stringify(data);
    if (payload !== serialized) {
      payload = serialized;
      requestId = crypto.randomUUID();
    }
    return { requestId, ...data };
  };
}

function input(name, label, value = "", { type = "text", required = false, min = 0, max = 120 } = {}) {
  return `<label>${esc(label)}<input name="${name}" type="${type}" value="${esc(value)}"${required ? " required" : ""}${type === "text" ? ` minlength="${min}" maxlength="${max}"` : ""}></label>`;
}

function textarea(name, label, value = "", max = 3000) {
  return `<label>${esc(label)}<textarea name="${name}" maxlength="${max}">${esc(value)}</textarea></label>`;
}

function select(name, label, items, selected) {
  return `<label>${esc(label)}<select name="${name}">${options(items, selected)}</select></label>`;
}

function openProjects() {
  const list = state.projects.map((project) => `<button class="project-option" type="button" data-action="select-project" data-id="${esc(project.id)}" aria-pressed="${project.id === state.projectId}"><span class="project-mark">${icon("project")}</span><span><strong>${esc(project.name)}</strong><small>${esc(project.description || project.key)}</small></span></button>`).join("");

  openDialog("Проекты", `${list ? `<div class="project-options">${list}</div>` : '<p class="list-empty">Нет доступных проектов.</p>'}
    ${button("Создать проект", { action: "new-project", classes: "button-primary", symbol: "plus" })}`);
}

function newProject() {
  const payload = createRequest();
  openDialog("Создать проект", formMarkup(
    input("name", "Название", "", { required: true, min: 2, max: 80 }) + textarea("description", "Описание", "", 500),
    "Создать проект"
  ));
  bindSubmit(async ({ name, description }) => {
    const created = await request("/projects", { method: "POST", data: payload({ name, description }) });
    if (!state.projects.some((project) => project.id === created.id)) state.projects.push(created);
    closeDialog();
    await selectProject(created.id);
    toast("Проект создан.");
  });
}

function newBoard() {
  if (!canManage()) return;
  const payload = createRequest();
  const id = state.projectId;
  openDialog("Создать доску", formMarkup(input("name", "Название", "", { required: true, min: 2, max: 80 }), "Создать доску"), state.project.name);
  bindSubmit(async ({ name }) => {
    const created = await request(`${projectPath(id)}/boards`, { method: "POST", data: payload({ name }) });
    closeDialog();
    await selectProject(id, created.id);
    toast("Доска создана.");
  });
}

function openMembers() {
  if (!canManage()) return;
  const id = state.projectId;
  const list = state.project.members.map((person) => `<li>${avatar(person)}<span><strong>${esc(userName(person))}</strong><small>${esc(person.username)}</small></span></li>`).join("");
  openDialog("Участники проекта", `<ul class="member-list">${list}</ul>` + formMarkup(
    input("username", "Логин участника", "", { required: true, max: 100 }),
    "Добавить участника"
  ), state.project.name);
  bindSubmit(async ({ username }) => {
    await request(`${projectPath(id)}/members`, { method: "POST", data: { username: username.trim() } });
    closeDialog();
    await refreshAfterMutation();
    toast("Участник добавлен.");
  });
}

function newSprint() {
  if (!canManage() || !board()) return;
  const payload = createRequest();
  const id = state.projectId;
  const boardId = state.boardId;
  openDialog("Создать спринт", formMarkup(
    input("name", "Название", "", { required: true, min: 2, max: 80 }) + textarea("goal", "Цель", "", 500)
    + `<div class="fields">${input("startDate", "Дата начала", "", { type: "date" })}${input("endDate", "Дата окончания", "", { type: "date" })}</div>`,
    "Создать спринт"
  ), board().name);
  bindSubmit(async ({ name, goal, startDate, endDate }) => {
    await request(`${projectPath(id)}/sprints`, { method: "POST", data: payload({
      boardId, name, goal, startDate: startDate || null, endDate: endDate || null
    }) });
    closeDialog();
    await refreshAfterMutation();
    toast("Спринт создан.");
  });
}

function confirmSprint(sprint, action) {
  if (!sprint || !canManage()) return;
  const closing = action === "close";
  const label = closing ? "Завершить спринт" : "Запустить спринт";
  const id = state.projectId;
  const text = closing
    ? "Незавершённые задачи вернутся в бэклог. Готовые задачи останутся в истории спринта."
    : "На доске появятся задачи из этого спринта.";
  openDialog(label, formMarkup(`<p>${esc(text)}</p>`, label), sprint.name);
  bindSubmit(async () => {
    await request(`${projectPath(id)}/sprints/${encodeURIComponent(sprint.id)}/${action}`, {
      method: "POST", data: { version: sprint.version }
    });
    closeDialog();
    await refreshAfterMutation();
    toast(closing ? "Спринт завершён." : "Спринт запущен.");
  }, {
    label: "Обновить данные",
    run: () => { closeDialog(); refreshProject().catch(showError); }
  });
}

async function refreshAfterMutation() {
  try {
    await refreshProject();
  } catch (error) {
    toast(`Изменение сохранено. ${error.message}`, true, error.status === 401);
  }
}

function openTaskDetails(task) {
  if (!task) return;
  const person = member(task.assigneeId);
  const sprint = sprintForTask(task.sprintId);
  const fields = [
    ["Статус", statuses[task.status]], ["Приоритет", priorities[task.priority]], ["Тип", types[task.type]],
    ["Исполнитель", userName(person)], ["Спринт", sprint?.name || "Бэклог"],
    ["Автор", userName(member(task.creatorId))]
  ];
  const canEdit = canChangeTask(task);
  const encoded = encodeURIComponent(task.id);
  openDialog(task.title, `<div class="task-details">
    <div><h3>Описание</h3><p>${esc(task.description || "Описание пока не добавлено.")}</p></div>
    <dl class="details-grid">${fields.map(([label, value]) => `<div><dt>${esc(label)}</dt><dd>${esc(value)}</dd></div>`).join("")}</dl>
    <div class="dialog-actions">
      ${canEdit ? button("Редактировать", { action: "edit-task", classes: "button-primary", extra: `data-id="${esc(task.id)}"` }) : ""}
      <a class="button button-neutral" href="/Tasks/Details/${encoded}">Открыть страницу задачи</a>
      ${canEdit ? `<a class="button button-quiet button-danger" href="/Tasks/Delete/${encoded}">Удалить</a>` : ""}
    </div>
    <section class="task-comments" id="dialog-comments" data-task-id="${esc(task.id)}" data-project-id="${esc(state.projectId)}">
      <h3>Комментарии</h3>
      <div class="comment-list" aria-live="polite"><p>Загрузка комментариев…</p></div>
      ${sprint?.status !== "closed" ? `<form class="dialog-form comment-form" id="comment-form">
        ${textarea("body", "Новый комментарий", "", 1200)}
        <div class="form-message" role="alert" hidden></div>
        <div class="form-actions"><button class="button button-neutral" type="submit">Отправить</button></div>
      </form>` : ""}
    </section>
    </div>`, task.key);
  const section = $("dialog-comments");
  readComments(section);
  bindCommentForm(section);
}

async function readComments(section) {
  const serial = (section.readSerial ?? 0) + 1;
  section.readSerial = serial;
  const list = section.querySelector(".comment-list");
  const path = `${taskPath(section.dataset.taskId, section.dataset.projectId)}/comments`;
  const current = () => section.isConnected && $("dialog").open && serial === section.readSerial;
  try {
    const comments = await request(path);
    if (!current()) return;
    list.innerHTML = comments.map((comment) => {
      const date = new Date(comment.createdAt);
      const formatted = new Intl.DateTimeFormat("ru-RU", { dateStyle: "medium", timeStyle: "short" }).format(date);
      return `<article class="task-comment" data-comment-id="${esc(comment.id)}">
        ${avatar({ id: comment.authorId, name: comment.authorName })}
        <div><header><strong>${esc(comment.authorName)}</strong><time datetime="${esc(comment.createdAt)}">${esc(formatted)}</time></header>
        <p>${esc(comment.body)}</p></div>
      </article>`;
    }).join("") || "<p>Комментариев пока нет.</p>";
  } catch (error) {
    if (!current()) return;
    list.innerHTML = `<p class="form-message" role="alert">${esc(error.message)}${error.status === 401 ? ` <a href="${esc(loginUrl())}">Войти</a>` : ""}</p>`;
    if (error.status !== 401) {
      const retry = document.createElement("button");
      retry.type = "button";
      retry.className = "button button-quiet";
      retry.textContent = "Повторить";
      retry.addEventListener("click", () => readComments(section));
      list.append(retry);
    }
  }
}

function bindCommentForm(section) {
  const form = section.querySelector("form");
  if (!form) return;
  const field = form.elements.body;
  field.required = true;
  const payload = createRequest();
  const submit = form.querySelector('[type="submit"]');
  form.addEventListener("submit", async (event) => {
    event.preventDefault();
    if (submit.disabled) return;
    const body = field.value.trim();
    const alert = form.querySelector(".form-message");
    alert.hidden = true;
    if (!body) {
      formError(form, new RequestError(400, "Введите текст комментария."));
      return;
    }
    const path = `${taskPath(section.dataset.taskId, section.dataset.projectId)}/comments`;
    field.disabled = true;
    submit.disabled = true;
    try {
      await request(path, { method: "POST", data: payload({ body }) });
      field.value = "";
      readComments(section);
      if (!$("dialog").open) toast("Комментарий добавлен.");
    } catch (error) {
      if ($("dialog").open && section.isConnected) formError(form, error);
      else showError(error);
    } finally {
      field.disabled = false;
      submit.disabled = false;
    }
  });
}

function showTaskForm(task, defaultStatus = "todo", preferredSprint) {
  if (!board() || (task ? !canChangeTask(task) : !canCreateTask())) return;
  const generation = state.generation;
  const id = state.projectId;
  const boardId = state.boardId;
  const payload = createRequest();
  const preferred = preferredSprint ?? (state.view === "board" ? activeSprint()?.id : "");
  const selectedSprint = task ? task.sprintId : preferred;
  const sprints = [["", "Бэклог"], ...getBoardSprints().filter((sprint) => sprint.status !== "closed").map((sprint) => [sprint.id, sprint.name])];
  const assignees = [["", "Без исполнителя"], ...state.project.members.map((person) => [person.id, userName(person)])];
  const fields = input("title", "Название", task?.title, { required: true, min: 2, max: 120 })
    + textarea("description", "Описание", task?.description)
    + `<div class="fields">${select("type", "Тип", Object.entries(types), task?.type || "task")}
      ${select("priority", "Приоритет", Object.entries(priorities), task?.priority || "medium")}
      ${select("status", "Статус", Object.entries(statuses), task?.status || defaultStatus)}
      ${select("assigneeId", "Исполнитель", assignees, task?.assigneeId || "")}</div>`
    + select("sprintId", "Спринт", sprints, selectedSprint || "");
  openDialog(task ? "Редактировать задачу" : "Создать задачу", formMarkup(fields, task ? "Сохранить" : "Создать задачу"), task?.key || board().name);
  bindSubmit(async (values) => {
    const data = { ...values, sprintId: values.sprintId || null, assigneeId: values.assigneeId || null };
    const updated = task
      ? await request(taskPath(task.id, id), { method: "PUT", data: { version: task.version, ...data } })
      : await request(`${projectPath(id)}/tasks`, { method: "POST", data: payload({ boardId, ...data }) });
    closeDialog();
    if (generation === state.generation) updateOneTask(updated.id, updated);
    toast(task ? "Задача обновлена." : `Задача ${updated.key} создана.`);
  }, task ? {
    label: "Открыть актуальные данные",
    run: async () => {
      try {
        await readTask(task.id, generation);
        if (!taskById(task.id)) closeDialog();
        else if (canChangeTask(taskById(task.id))) showTaskForm(taskById(task.id));
        else openTaskDetails(taskById(task.id));
      } catch (error) { showError(error); }
    }
  } : null);
}

function toggleSidebar(open) {
  $("sidebar").classList.toggle("is-open", open);
  $("mobile-nav").setAttribute("aria-expanded", String(open));
}

function syncPending(id) {
  const item = $("main-content").querySelector(`[data-task-id="${CSS.escape(id)}"]`);
  if (!item) return;
  const pending = state.pending.has(id);
  item.setAttribute("aria-busy", String(pending));
  if (item.classList.contains("task-card")) item.draggable = canChangeTask(taskById(id)) && !pending;
  const select = item.querySelector("[data-status-select]");
  if (select) {
    select.disabled = pending;
    if (!pending) select.value = taskById(id)?.status ?? select.value;
  }
}

async function changeStatus(id, status, version) {
  const task = taskById(id);
  if (!canChangeTask(task) || !Object.hasOwn(statuses, status) || task.status === status || state.pending.has(id)) return;
  const generation = state.generation;
  const path = taskPath(id);
  const ownsFocus = document.activeElement?.closest?.("[data-task-id]")?.dataset.taskId === id;
  state.pending.add(id);
  syncPending(id);
  try {
    const updated = await request(`${path}/status`, { method: "PATCH", data: { version: version ?? task.version, status } });
    if (generation === state.generation) updateOneTask(id, updated);
    toast(`${task.key} · ${statuses[status]}`);
  } catch (error) {
    showError(error);
    if ([403, 404, 409].includes(error.status)) readTask(id, generation).catch(showError);
  } finally {
    state.pending.delete(id);
    syncPending(id);
    if (ownsFocus && document.activeElement === document.body) {
      $("main-content").querySelector(`[data-task-id="${CSS.escape(id)}"] [data-status-select]`)?.focus();
    }
  }
}

function clearDrag() {
  document.querySelectorAll(".is-drop-target, .is-dragging").forEach((item) => {
    item.classList.remove("is-drop-target", "is-dragging");
  });
  state.drag = null;
}

function bindDrag() {
  const content = $("main-content");
  content.addEventListener("dragstart", (event) => {
    const card = event.target.closest(".task-card");
    const task = card ? taskById(card.dataset.taskId) : null;
    if (!card || !canChangeTask(task) || state.pending.has(task.id) || !event.dataTransfer) return;
    state.drag = { id: task.id, version: task.version, generation: state.generation };
    event.dataTransfer.effectAllowed = "move";
    event.dataTransfer.setData("text/plain", task.key);
    card.classList.add("is-dragging");
  });
  content.addEventListener("dragover", (event) => {
    const column = event.target.closest(".column");
    if (!column || !state.drag || state.drag.generation !== state.generation) return;
    event.preventDefault();
    event.dataTransfer.dropEffect = "move";
    content.querySelectorAll(".is-drop-target").forEach((item) => {
      if (item !== column) item.classList.remove("is-drop-target");
    });
    column.classList.add("is-drop-target");
  });
  content.addEventListener("dragleave", (event) => {
    const column = event.target.closest(".column");
    if (column && !column.contains(event.relatedTarget)) column.classList.remove("is-drop-target");
  });
  content.addEventListener("drop", (event) => {
    const column = event.target.closest(".column");
    const drag = state.drag;
    if (!column || !drag || drag.generation !== state.generation) return;
    event.preventDefault();
    clearDrag();
    changeStatus(drag.id, column.dataset.status, drag.version);
  });
  document.addEventListener("dragend", clearDrag);
}

async function logout() {
  const control = $("logout");
  control.disabled = true;
  try {
    await request("/logout", { method: "POST" });
    state.stopped = true;
    window.clearTimeout(scheduleLiveConnection.timer);
    connection?.stop().catch(() => {});
    location.assign("/");
  } catch (error) {
    showError(error);
  } finally {
    control.disabled = false;
  }
}

function wireEvents() {
  document.querySelectorAll("[data-icon]").forEach((node) => { node.innerHTML = icon(node.dataset.icon); });
  $("mobile-nav").addEventListener("click", () => toggleSidebar(!$("sidebar").classList.contains("is-open")));
  $("projects-button").addEventListener("click", openProjects);
  $("project-switch").addEventListener("click", openProjects);
  $("create-task").addEventListener("click", () => showTaskForm(null));
  $("new-board").addEventListener("click", newBoard);
  $("dialog-close").addEventListener("click", closeDialog);
  $("dialog").addEventListener("cancel", (event) => {
    if ($("dialog").dataset.saving) event.preventDefault();
  });
  $("dialog").addEventListener("close", () => {
    if (state.focus?.isConnected) state.focus.focus();
    state.focus = null;
  });
  $("logout").addEventListener("click", logout);
  $("task-search").addEventListener("input", (event) => {
    state.filters.query = event.target.value;
    renderFilterResults();
  });
  $("task-assignee").addEventListener("change", (event) => {
    state.filters.assignee = event.target.value;
    renderFilterResults();
  });
  $("task-priority").addEventListener("change", (event) => {
    state.filters.priority = event.target.value;
    renderFilterResults();
  });
  $("reset-filters").addEventListener("click", () => {
    state.filters = { query: "", assignee: "", priority: "" };
    renderFilters();
    renderFilterResults();
    $("task-search").focus();
  });
  $("main-content").addEventListener("change", (event) => {
    const select = event.target.closest("[data-status-select]");
    if (select) changeStatus(select.closest("[data-task-id]").dataset.taskId, select.value);
  });

  document.addEventListener("click", (event) => {
    if (!$("account").contains(event.target)) $("account").open = false;
    const nav = event.target.closest("[data-view]");
    if (nav) chooseBoard(state.boardId, nav.dataset.view);
    else if (!event.target.closest("#sidebar, #mobile-nav")) toggleSidebar(false);

    const control = event.target.closest("[data-action]");
    if (!control) return;
    const { action, id, status, sprint } = control.dataset;
    const actions = {
      projects: openProjects,
      dismiss: closeDialog,
      "new-project": newProject,
      "new-board": newBoard,
      "new-sprint": newSprint,
      "new-task": () => showTaskForm(null, status, sprint),
      "edit-task": () => showTaskForm(taskById(id)),
      task: () => openTaskDetails(taskById(id)),
      board: () => chooseBoard(id, "board"),
      "sprint-start": () => confirmSprint(sprintForTask(id), "start"),
      "sprint-close": () => confirmSprint(sprintForTask(id), "close"),
      members: openMembers,
      "select-project": () => {
        closeDialog();
        if (state.projectId !== id || !state.project) selectProject(id);
        toggleSidebar(false);
      }
    };
    actions[action]?.();
  });

  document.addEventListener("keydown", (event) => {
    if (event.key !== "Escape" || $("dialog").open) return;
    if ($("account").open) {
      $("account").open = false;
      $("account-avatar").focus();
    }
    if ($("sidebar").classList.contains("is-open")) {
      toggleSidebar(false);
      $("mobile-nav").focus();
    }
  });
  bindDrag();
}

wireEvents();
bootstrap();
