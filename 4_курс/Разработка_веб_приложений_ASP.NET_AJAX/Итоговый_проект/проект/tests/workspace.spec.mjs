import { randomUUID } from 'node:crypto';
import { mkdir } from 'node:fs/promises';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';
import {
  admin, csrfToken, demo, json, login, member, mutate, observeSignalR,
  productBoardId, projectId, responseJson, restartApplication, session,
  subscribe, taskPath, workspaceProject,
} from './workspace-helpers.mjs';

function taskInput(title, properties = {}) {
  return {
    requestId: randomUUID(),
    boardId: productBoardId,
    title,
    description: 'Проверка рабочего процесса',
    status: 'todo',
    priority: 'medium',
    type: 'task',
    ...properties,
  };
}

async function createTask(page, title, properties) {
  const token = await csrfToken(page);
  return responseJson(
    await mutate(page, 'POST', workspaceProject + '/tasks', taskInput(title, properties), token),
    201,
  );
}

function loginForm(page) {
  return page.locator('form').filter({ has: page.locator('[name="Input.Login"]') });
}

test('Классические Razor-формы, навигация, роли и серверный рендеринг', async ({ browser, page }) => {
  const guestPage = await page.goto('/');
  expect(guestPage.status()).toBe(200);
  expect(guestPage.headers()).toMatchObject({
    'x-content-type-options': 'nosniff',
    'x-frame-options': 'DENY',
    'referrer-policy': 'strict-origin-when-cross-origin',
  });
  expect(guestPage.headers()['content-security-policy']).toContain("script-src 'self'; style-src 'self';");
  await expect(page.getByRole('link', { name: /войти/i }).first()).toBeVisible();
  await expect(page.getByRole('link', { name: /регистрац|зарегистрироваться/i }).first()).toBeVisible();
  const response = await page.request.get('/Account/Profile', { maxRedirects: 0 });
  expect(response.status()).toBe(302);
  expect(response.headers().location).toMatch(/\/Account\/Login/i);

  await page.goto('/Account/Login');
  await expect(loginForm(page).locator('input[name="__RequestVerificationToken"]')).toBeAttached();
  await page.locator('[name="Input.Login"]').fill(demo.login);
  await page.locator('[name="Input.Password"]').fill('Неверный пароль 42');
  const loginPost = page.waitForResponse((response) =>
    new URL(response.url()).pathname === '/Account/Login' && response.request().method() === 'POST');
  await loginForm(page).getByRole('button', { name: /войти/i }).click();
  expect((await loginPost).status()).toBe(200);
  await expect(loginForm(page).locator('.validation-summary-errors')).toBeVisible();

  await page.goto('/Account/Register');
  const register = page.locator('form').filter({ has: page.locator('[name="Input.Email"]') });
  const email = `qa-${randomUUID().slice(0, 10)}@example.test`;
  await register.locator('[name="Input.Name"]').fill('Тестовый пользователь');
  await register.locator('[name="Input.Email"]').fill(email);
  await register.locator('[name="Input.Password"]').fill('ТестДоски42!');
  await register.locator('[name="Input.ConfirmPassword"]').fill('ДругойПароль42!');
  const registerPost = page.waitForResponse((response) =>
    new URL(response.url()).pathname === '/Account/Register' && response.request().method() === 'POST');
  await register.getByRole('button', { name: /регистрац|зарегистрироваться|создать/i }).click();
  expect((await registerPost).status()).toBe(200);
  await expect(register.locator('[data-valmsg-for="Input.ConfirmPassword"]')).toContainText(/парол/i);
  await register.locator('[name="Input.Password"]').fill('ТестДоски42!');
  await register.locator('[name="Input.ConfirmPassword"]').fill('ТестДоски42!');
  await register.getByRole('button', { name: /регистрац|зарегистрироваться|создать/i }).click();
  await expect(page).not.toHaveURL(/\/Account\/Register/i);
  await expect.poll(async () => (await session(page)).user?.name).toBe('Тестовый пользователь');
  expect((await page.request.get('/Admin', { maxRedirects: 0 })).status()).toBe(403);
  expect((await page.request.get(workspaceProject, { maxRedirects: 0 })).status()).toBe(403);
  await expect(page.locator('a[href="/Admin"]')).toHaveCount(0);
  const logoutForm = page.locator('form[action="/Account/Logout"]');
  await expect(logoutForm.locator('[name="__RequestVerificationToken"]')).toBeAttached();
  await logoutForm.getByRole('button', { name: /выйти/i }).click();
  await expect.poll(async () => (await session(page)).user).toBeNull();

  const adminContext = await browser.newContext({ baseURL: process.env.KANBAN_BROWSER_URL });
  try {
    const adminPage = await adminContext.newPage();
    await login(adminPage, admin);
    expect((await adminPage.goto('/Admin')).status()).toBe(200);
    await expect(adminPage.locator('a[href="/Admin"]').first()).toBeVisible();
    await expect(adminPage.getByRole('row').filter({ hasText: email })).toContainText('User');
  } finally {
    await adminContext.close();
  }

  await login(page, demo);
  const marker = 'QA-SSR-' + randomUUID().slice(0, 8);
  const title = 'Серверный рендеринг задачи ' + marker;
  const task = await createTask(page, title, { description: 'Сохранить символы <b>в тексте</b> и &.' });
  const detail = await page.request.get('/Tasks/Details/' + task.id);
  expect(detail.status()).toBe(200);
  expect(await detail.text()).toContain(marker);
  expect(await detail.text()).toContain('&lt;b&gt;');
  expect(await detail.text()).not.toContain('<b>');
  const list = await page.request.get('/Boards');
  expect(list.status()).toBe(200);
  expect(await list.text()).toContain(marker);
  expect((await page.request.get('/Tasks/Edit/' + task.id)).status()).toBe(200);

  const memberContext = await browser.newContext({ baseURL: process.env.KANBAN_BROWSER_URL });
  try {
    const memberPage = await memberContext.newPage();
    await login(memberPage, member);
    expect((await memberPage.request.get('/Tasks/Edit/' + task.id, { maxRedirects: 0 })).status()).toBe(403);
    const memberDetails = await memberPage.goto('/Tasks/Details/' + task.id);
    expect(memberDetails.status()).toBe(200);
    await expect(memberPage.getByRole('heading', { name: new RegExp(title) })).toBeVisible();
    await expect(memberPage.locator('a[href="/Tasks/Edit/' + task.id + '"]')).toHaveCount(0);
    await expect(memberPage.locator('a[href="/Tasks/Delete/' + task.id + '"]')).toHaveCount(0);
  } finally {
    await memberContext.close();
  }
});

test('Одновременная смена статуса принимает одну версию, повтор создания возвращает прежнюю задачу', async ({ page }) => {
  await login(page, demo);
  const token = await csrfToken(page);
  const input = taskInput('Конкурентное обновление ' + randomUUID().slice(0, 8));
  const identicalSubmissions = await Promise.all([
    mutate(page, 'POST', workspaceProject + '/tasks', input, token),
    mutate(page, 'POST', workspaceProject + '/tasks', input, token),
  ]);
  const [created, repeated] = await Promise.all(identicalSubmissions.map((response) =>
    responseJson(response, 201)));
  expect(repeated.id).toBe(created.id);
  const changed = await mutate(page, 'POST', workspaceProject + '/tasks', { ...input, title: 'Другой заголовок' }, token);
  expect(changed.status()).toBe(409);

  const competing = ['inProgress', 'review'];
  const submissions = await Promise.all(competing.map((status) =>
    mutate(page, 'PATCH', taskPath(created.id) + '/status', { version: created.version, status }, token)));
  expect(submissions.map((response) => response.status()).sort()).toEqual([200, 409]);
  const acceptedIndex = submissions.findIndex((response) => response.status() === 200);
  const accepted = await submissions[acceptedIndex].json();
  expect(accepted.status).toBe(competing[acceptedIndex]);
  expect(accepted.version).toBe(created.version + 1);
  expect((await submissions[1 - acceptedIndex].json()).message).toBeTruthy();
  const saved = await json(page, taskPath(created.id));
  expect(saved).toMatchObject({ status: accepted.status, version: accepted.version });
  const workspace = await json(page, workspaceProject);
  expect(workspace.tasks.filter((task) => task.title === input.title)).toHaveLength(1);
});

test('Закрытие спринта, сохранение после перезапуска и повтор операции', async ({ page }) => {
  await login(page, demo);
  const token = await csrfToken(page);
  const suffix = randomUUID().slice(0, 8);
  const board = await responseJson(await mutate(page, 'POST', workspaceProject + '/boards', {
    requestId: randomUUID(),
    name: 'Проверка спринта ' + suffix,
  }, token), 201);
  const sprintRoute = workspaceProject + '/sprints';
  const createSprint = async (label) => responseJson(await mutate(page, 'POST', sprintRoute, {
    requestId: randomUUID(),
    boardId: board.id,
    name: `${label} ${suffix}`,
    goal: 'Пройти полный цикл спринта',
    startDate: '2026-02-01',
    endDate: '2026-02-14',
  }, token), 201);
  const firstSprint = await createSprint('Активный спринт');
  const competing = await createSprint('Следующий спринт');
  const active = await responseJson(await mutate(page, 'POST', `${sprintRoute}/${firstSprint.id}/start`, {
    version: firstSprint.version,
  }, token));
  expect(active.status).toBe('active');
  expect((await mutate(page, 'POST', `${sprintRoute}/${competing.id}/start`, {
    version: competing.version,
  }, token)).status()).toBe(409);

  const moveInput = taskInput('В работу ' + suffix, { boardId: board.id, sprintId: active.id, status: 'inProgress' });
  const moved = await responseJson(await mutate(page, 'POST', workspaceProject + '/tasks', moveInput, token), 201);
  const done = await createTask(page, 'Завершено ' + suffix, { boardId: board.id, sprintId: active.id, status: 'done' });
  const closeRoute = `${sprintRoute}/${active.id}/close`;
  const closed = await responseJson(await mutate(page, 'POST', closeRoute, { version: active.version }, token));
  expect(closed.status).toBe('closed');
  expect(closed.version).toBe(active.version + 1);
  expect(await json(page, taskPath(moved.id))).toMatchObject({ sprintId: null, version: moved.version + 1 });
  expect(await json(page, taskPath(done.id))).toMatchObject({ sprintId: active.id, version: done.version });

  await restartApplication();
  await expect.poll(async () => {
    try {
      return (await page.request.get('/', { timeout: 1_000 })).status();
    } catch {
      return 0;
    }
  }, { timeout: 30_000 }).toBe(200);
  expect((await session(page)).user?.username).toBe(demo.login);
  const saved = await json(page, workspaceProject);
  expect(saved.sprints.find((sprint) => sprint.id === active.id)).toMatchObject({ status: 'closed', version: closed.version });
  expect(saved.tasks.find((task) => task.id === moved.id)).toMatchObject({ sprintId: null, version: moved.version + 1 });
  expect(saved.tasks.find((task) => task.id === done.id)).toMatchObject({ sprintId: active.id, version: done.version });
  const resumedToken = await csrfToken(page);
  const replay = await responseJson(await mutate(page, 'POST', workspaceProject + '/tasks', moveInput, resumedToken), 201);
  expect(replay.id).toBe(moved.id);
  expect((await mutate(page, 'POST', closeRoute, { version: active.version }, resumedToken)).status()).toBe(409);
  expect(await json(page, taskPath(moved.id))).toMatchObject({ sprintId: null, version: moved.version + 1 });
  expect((await responseJson(await mutate(page, 'POST', `${sprintRoute}/${competing.id}/start`, {
    version: competing.version,
  }, resumedToken))).status).toBe('active');
});

test('SignalR доставляет два типа событий только подписанному проекту', async ({ browser, page }) => {
  const anonymousHub = await page.request.post('/hubs/board/negotiate?negotiateVersion=1', { maxRedirects: 0 });
  expect(anonymousHub.status()).toBe(401);
  await login(page, demo);
  expect((await page.goto('/Boards')).status()).toBe(200);
  const ownSub = observeSignalR(page);
  const token = await csrfToken(page);
  const other = await responseJson(await mutate(page, 'POST', '/workspace/projects', {
    requestId: randomUUID(),
    name: 'Проверка изоляции ' + randomUUID().slice(0, 8),
    description: 'Второй проект для проверки групп SignalR.',
  }, token), 201);
  expect(await subscribe(page, projectId)).toBe('joined');
  expect(ownSub.sockets).toHaveLength(1);

  const memberContext = await browser.newContext({ baseURL: process.env.KANBAN_BROWSER_URL });
  try {
    const memberPage = await memberContext.newPage();
    await login(memberPage, member);
    expect((await memberPage.goto('/Boards')).status()).toBe(200);
    const memberSub = observeSignalR(memberPage);
    expect(await subscribe(memberPage, other.id)).not.toBe('joined');
    expect(await memberPage.evaluate(() => window.testBoardHub.connection.invoke('Subscribe', 'orbita').then(() => true))).toBe(true);
    expect(memberSub.sockets).toHaveLength(1);

    const task = await createTask(page, 'Событие задачи ' + randomUUID().slice(0, 8));
    await responseJson(await mutate(page, 'PATCH', taskPath(task.id) + '/status', {
      version: task.version,
      status: 'inProgress',
    }, token));
    const taskEvent = (subscription) => subscription.events.some(
      ({target, arguments: args}) => target === 'TaskChanged' && args[0] === projectId && args[1] === task.id,
    );
    await expect.poll(() => taskEvent(memberSub) && taskEvent(ownSub)).toBe(true);
    ownSub.events.length = 0;
    memberSub.events.length = 0;
    await page.evaluate(async (id) => window.testBoardHub.connection.invoke('Subscribe', id), other.id);

    await responseJson(await mutate(page, 'POST', workspaceProject + '/boards', {
      requestId: randomUUID(),
      name: 'Доска видна участникам',
    }, token), 201);
    await responseJson(await mutate(page, 'POST', `/workspace/projects/${other.id}/boards`, {
      requestId: randomUUID(),
      name: 'Доска второго проекта',
    }, token), 201);
    const projectEvent = (subscription, id) => subscription.events.some(
      ({target, arguments: args}) => target === 'ProjectChanged' && args[0] === id,
    );
    await expect.poll(() => projectEvent(ownSub, other.id)).toBe(true);
    await expect.poll(() => projectEvent(memberSub, projectId)).toBe(true);
    expect(projectEvent(ownSub, projectId)).toBe(false);
    expect(projectEvent(memberSub, other.id)).toBe(false);

    const memberRoute = `/workspace/projects/${other.id}/members`;
    const invited = await responseJson(await mutate(page, 'POST', memberRoute, { username: member.login }, token));
    const repeated = await responseJson(await mutate(page, 'POST', memberRoute, { username: member.login }, token));
    expect(repeated.id).toBe(invited.id);
    expect((await json(memberPage, `/workspace/projects/${other.id}`)).role).toBe('member');
  } finally {
    await memberContext.close();
  }
});


async function expectAjax(page, method, path, status, action) {
  const token = await page.locator('meta[name="csrf-token"]').getAttribute('content');
  expect(token).toBeTruthy();
  const awaited = page.waitForResponse((response) =>
    new URL(response.url()).pathname === path && response.request().method() === method);
  await action();
  const response = await awaited;
  expect(response.status(), await response.text()).toBe(status);
  expect((await response.request().allHeaders())['x-csrf-token']).toBe(token);
  return response;
}

test('Две вкладки: AJAX создания, перемещения и редактирования, обновление по WebSocket', async ({ context, page }) => {
  await login(page, demo);
  const viewer = await context.newPage();
  const live = observeSignalR(viewer);
  const boardUrl = '/Board/' + productBoardId;
  await Promise.all([page.goto(boardUrl), viewer.goto(boardUrl)]);
  await expect(page.locator('#column-todo .task-card').first()).toBeVisible();
  await expect(viewer.locator('#column-todo .task-card').first()).toBeVisible();
  await expect(viewer.locator('#connection')).toHaveAttribute('data-state', 'connected');
  await expect.poll(() => live.sockets.length).toBe(1);
  await viewer.evaluate(() => { window.qaBoardDocument = true; });

  const dialog = page.locator('#dialog');
  const title = 'Изменение из первой вкладки ' + randomUUID().slice(0, 8);
  const tasksUrl = workspaceProject + '/tasks';
  await page.locator('#create-task').click();
  await dialog.locator('[name="title"]').fill(title);
  const creation = await expectAjax(page, 'POST', tasksUrl, 201, () =>
    dialog.locator('button[type="submit"]').click());
  const task = await creation.json();
  expect(task.sprintId).toBe('orbita-sprint-07');
  const card = (tab, column) => tab.locator(`#column-${column} .task-card[data-task-id="${task.id}"]`);
  await expect(card(viewer, 'todo')).toContainText(title);
  await expect.poll(() => live.events.some(
    ({target, arguments: args}) => target === 'ProjectChanged' && args[0] === projectId,
  )).toBe(true);

  await expectAjax(page, 'PATCH', taskPath(task.id) + '/status', 200, () =>
    card(page, 'todo').locator('[data-status-select]').selectOption('inProgress'));
  await expect(card(viewer, 'inProgress')).toBeVisible();
  await expect(card(viewer, 'todo')).toHaveCount(0);
  await expect.poll(() => live.events.some(
    ({target, arguments: args}) => target === 'TaskChanged' && args[1] === task.id,
  )).toBe(true);

  const revisedTitle = title + ' после правки';
  const viewerDialog = viewer.locator('#dialog');
  for (const tab of [page, viewer]) {
    await card(tab, 'inProgress').locator('.task-open').click();
    await tab.locator('#dialog').getByRole('button', { name: /редактировать/i }).click();
  }
  await dialog.locator('[name="title"]').fill(revisedTitle);
  await expectAjax(page, 'PUT', taskPath(task.id), 200, () =>
    dialog.locator('button[type="submit"]').click());
  await expect(card(viewer, 'inProgress')).toContainText(revisedTitle);
  await viewerDialog.locator('[name="title"]').fill(title + ' из устаревшей формы');
  await expectAjax(viewer, 'PUT', taskPath(task.id), 409, () =>
    viewerDialog.locator('button[type="submit"]').click());
  await expect(viewerDialog.getByRole('alert')).toContainText(/изменил/i);
  await viewerDialog.getByRole('button', { name: /актуальные данные/i }).click();
  await expect(viewerDialog.locator('[name="title"]')).toHaveValue(revisedTitle);
  await viewer.locator('#dialog-close').click();

  for (const tab of [page, viewer]) await card(tab, 'inProgress').locator('.task-open').click();
  const comment = 'Уточнение: <b>проверить на мобильном</b>';
  const commentForm = dialog.locator('#comment-form');
  await commentForm.locator('[name="body"]').fill(comment);
  const addedComment = await expectAjax(page, 'POST', taskPath(task.id) + '/comments', 201, () =>
    commentForm.locator('button[type="submit"]').click());
  const posted = await addedComment.json();
  const renderedComment = viewerDialog.locator(`[data-comment-id="${posted.id}"]`);
  await expect(renderedComment).toContainText(comment);
  await expect(renderedComment.locator('b')).toHaveCount(0);
  for (const tab of [page, viewer]) await tab.locator('#dialog-close').click();
  expect(await viewer.evaluate(() => window.qaBoardDocument)).toBe(true);

  await restartApplication();
  await expect.poll(() => live.sockets.length, { timeout: 30_000 }).toBeGreaterThan(1);
  await expect(viewer.locator('#connection')).toHaveAttribute('data-state', 'connected', { timeout: 20_000 });
  const token = await csrfToken(page);
  const saved = await json(page, taskPath(task.id));
  const statusRequest = { version: saved.version, status: 'done' };
  expect((await mutate(page, 'PATCH', taskPath(task.id) + '/status', statusRequest)).status()).toBe(400);
  await expect(card(viewer, 'inProgress')).toBeVisible();
  await responseJson(await mutate(page, 'PATCH', taskPath(task.id) + '/status', statusRequest, token));
  await expect(card(viewer, 'done')).toContainText(revisedTitle);
  expect(await viewer.evaluate(() => window.qaBoardDocument)).toBe(true);

  if (await dialog.isVisible()) await page.locator('#dialog-close').click();
  await context.clearCookies({ name: '.AspNetCore.Identity.Application' });
  await page.locator('#create-task').click();
  await dialog.locator('[name="title"]').fill('Сеанс завершился во время работы');
  await expectAjax(page, 'POST', tasksUrl, 401, () =>
    dialog.locator('button[type="submit"]').click());
  const error = dialog.getByRole('alert');
  await expect(error).toContainText(/сеанс завершён/i);
  await expect(error.getByRole('link', { name: 'Войти' })).toBeVisible();
});

test('Скриншоты демонстрационного проекта', async ({ page }) => {
  const output = process.env.KANBAN_SCREENSHOT_DIR;
  test.skip(!output, 'Скриншоты включаются через KANBAN_SCREENSHOTS=1');
  await mkdir(output, { recursive: true });
  await login(page, demo);
  await page.goto('/Board');
  await expect(page.locator('.task-card').first()).toBeVisible();
  await expect(page.locator('#sidebar-project')).toContainText('Орбита');
  await expect(page.locator('#connection')).toHaveAttribute('data-state', 'connected');
  await page.screenshot({ path: join(output, 'board-desktop.png'), fullPage: true });

  await page.locator('[data-view="sprints"]').click();
  await expect(page.getByRole('heading', { name: /спринты/i }).first()).toBeVisible();
  await page.screenshot({ path: join(output, 'sprints-desktop.png'), fullPage: true });

  await page.goto('/swagger');
  await expect(page.locator('.swagger-ui .opblock').first()).toBeVisible();
  await page.screenshot({ path: join(output, 'swagger-desktop.png'), fullPage: true });
});
