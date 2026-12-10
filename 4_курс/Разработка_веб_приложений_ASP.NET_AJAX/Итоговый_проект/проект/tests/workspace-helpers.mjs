import { execFile } from 'node:child_process';
import { promisify } from 'node:util';
import { expect } from '@playwright/test';

export const projectId = 'orbita';
export const productBoardId = 'orbita-product';
export const demo = { login: 'demo', password: 'KanbanDemo42!' };
export const member = { login: 'member', password: 'KanbanMember42!' };
export const admin = { login: 'admin', password: 'KanbanAdmin42!' };

export const workspaceProject = `/workspace/projects/${projectId}`;
export const taskPath = (id) => `${workspaceProject}/tasks/${id}`;

const execFileAsync = promisify(execFile);

export async function login(page, {login: username, password}) {
  await page.goto('/Account/Login');
  await page.locator('[name="Input.Login"]').fill(username);
  await page.locator('[name="Input.Password"]').fill(password);
  await page.locator('form').filter({ has: page.locator('[name="Input.Login"]') }).getByRole('button', { name: /войти/i }).click();
  await expect(page).not.toHaveURL(/\/Account\/Login/i);
  await expect.poll(async () => (await session(page)).user?.username).toBe(username);
}

export async function session(page) {
  const response = await page.request.get('/workspace/session');
  expect([200, 401]).toContain(response.status());
  const value = await response.json();
  if (response.status() === 401) expect(value.user).toBeNull();
  return value;
}

export async function responseJson(response, status = 200) {
  expect(response.status(), await response.text()).toBe(status);
  return response.json();
}

export async function json(page, url, status = 200) {
  return responseJson(await page.request.get(url), status);
}

export async function csrfToken(page) {
  return (await session(page)).csrfToken;
}

export async function mutate(page, method, url, data, token) {
  const headers = token ? { 'X-CSRF-TOKEN': token, Accept: 'application/json' } : { Accept: 'application/json' };
  return page.request.fetch(url, { method, data, headers, maxRedirects: 0 });
}

export function observeSignalR(page) {
  const sockets = [];
  const events = [];
  page.on('websocket', (socket) => {
    if (!new URL(socket.url()).pathname.endsWith('/hubs/board')) return;
    sockets.push(socket);
    socket.on('framereceived', ({payload}) => {
      for (const part of payload.toString().split('\u001e').filter(Boolean)) {
        const message = JSON.parse(part);
        if (message.type === 1) events.push(message);
      }
    });
  });
  return {sockets, events};
}

export async function subscribe(page, id) {
  return page.evaluate(async (id) => {
    if (!window.signalR) {
      await new Promise((resolve, reject) => {
        const script = document.createElement('script');
        script.src = '/vendor/signalr.min.js';
        script.onload = resolve;
        script.onerror = reject;
        document.head.append(script);
      });
    }
    const connection = new window.signalR.HubConnectionBuilder()
      .withUrl('/hubs/board', { transport: window.signalR.HttpTransportType.WebSockets })
      .build();
    const events = [];
    connection.on('ProjectChanged', (...args) => events.push(['ProjectChanged', ...args]));
    connection.on('TaskChanged', (...args) => events.push(['TaskChanged', ...args]));
    await connection.start();
    window.testBoardHub = { events, connection };
    try {
      await connection.invoke('Subscribe', id);
      return 'joined';
    } catch (error) {
      return error.message;
    }
  }, id);
}

export async function restartApplication() {
  const args = JSON.parse(process.env.KANBAN_RESTART_ARGS ?? 'null');
  expect(args, 'Запускайте проверки через tests/run-browser.sh').not.toBeNull();
  await execFileAsync('docker', args, { timeout: 30_000 });
}
