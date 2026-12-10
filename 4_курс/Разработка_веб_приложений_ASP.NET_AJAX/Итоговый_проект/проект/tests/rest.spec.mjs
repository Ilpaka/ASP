import { execFile } from 'node:child_process';
import { randomUUID } from 'node:crypto';
import { promisify } from 'node:util';
import { expect, test as base } from '@playwright/test';
import { demo, login, productBoardId, responseJson } from './workspace-helpers.mjs';

const test = base.extend({
  request: async ({ context }, use) => {
    await use(context.request);
  },
});

const loginData = username => ({
  email: `${username}@kanban.local`,
  password: `Kanban${username[0].toUpperCase()}${username.slice(1)}42!`,
});

async function authenticate(request, username) {
  const { accessToken, tokenType, expiresIn } = await responseJson(
    await request.post('/api/auth/login', { data: loginData(username) }),
  );
  expect(tokenType).toBe('Bearer');
  const claims = JSON.parse(Buffer.from(accessToken.split('.')[1], 'base64url'));
  expect(claims.sub).toBeTruthy();
  expect(claims.email).toBe(loginData(username).email);
  expect(claims.role).toBe(username === 'admin' ? 'Admin' : 'User');
  expect(claims.exp - claims.nbf).toBe(expiresIn);
  expect(expiresIn).toBeGreaterThan(0);
  expect(expiresIn).toBeLessThanOrEqual(3600);
  return { headers: { Authorization: `Bearer ${accessToken}` }, id: claims.sub, accessToken };
}

const input = {
  title: 'Проверка задачи через REST',
  description: 'Проверка нового контракта',
  status: 'todo',
  priority: 'medium',
  type: 'task',
};

test('REST принимает JWT, проверяет подпись и отделяет API от cookie', async ({ request, page }) => {
  const wrongPassword = await request.post('/api/auth/login', { data: { ...loginData('member'), password: 'wrong-password' } });
  expect(wrongPassword.status()).toBe(401);
  const credentials = await authenticate(request, 'demo');
  const [header, payload, signature] = credentials.accessToken.split('.');
  const decoded = JSON.parse(Buffer.from(payload, 'base64url'));
  const forged = Buffer.from(JSON.stringify({ ...decoded, role: 'Admin' })).toString('base64url');

  for (const version of ['v1', 'v2']) {
    const list = `/api/${version}/issues`;
    const detail = `${list}/orbita-task-01`;
    for (const [url, method] of [[list, 'GET'], [list, 'POST'], [detail, 'GET'], [detail, 'PUT'], [detail, 'DELETE']]) {
      const anonymous = await request.fetch(url, { method, maxRedirects: 0 });
      expect(anonymous.status()).toBe(401);
      expect(anonymous.headers()['www-authenticate']).toMatch(/^Bearer/);
    }

    const tampered = await request.get(list, { headers: { Authorization: `Bearer ${header}.${forged}.${signature}` } });
    expect(tampered.status()).toBe(401);
  }

  await login(page, demo);
  expect((await page.request.get('/api/v1/issues', { maxRedirects: 0 })).status()).toBe(401);
});

test('REST CRUD обеих версий, права владельца, If-Match и повтор создания', async ({ request }) => {
  const owner = await authenticate(request, 'demo');
  const member = await authenticate(request, 'member');
  const admin = await authenticate(request, 'admin');

  const seedV1 = await responseJson(await request.get('/api/v1/issues/orbita-task-01', owner));
  const seedV2 = await responseJson(await request.get('/api/v2/issues/orbita-task-01', owner));
  expect(seedV1).not.toHaveProperty('assignee');
  expect(seedV2.assignee).toMatchObject({ name: 'Мила Орлова' });
  expect(seedV2.sprintId).toBe('orbita-sprint-07');
  expect((await request.get('/api/v1/issues/orbita-task-01', member)).status()).toBe(403);
  expect((await request.get('/api/v2/issues/orbita-task-01', admin)).status()).toBe(200);

  let lastNumber;
  for (const version of ['v1', 'v2']) {
    const collection = `/api/${version}/issues`;
    const otherVersion = version === 'v1' ? 'v2' : 'v1';
    const invalid = await request.post(collection, { ...owner, data: { title: ' ' } });
    expect(invalid.status()).toBe(400);
    expect(invalid.headers()['content-type']).toContain('application/problem+json');
    expect((await request.post(collection, { ...owner, data: { ...input, boardId: 'pulse-delivery' } })).status()).toBe(403);

    const data = { ...input, boardId: productBoardId, ownerId: member.id };
    const headers = { ...owner.headers, 'Idempotency-Key': randomUUID() };
    const create = () => request.post(collection, { headers, data });
    const [first, retry] = await Promise.all([create(), create()]);
    const issue = await responseJson(first, 201);
    expect(await responseJson(retry, 201)).toEqual(issue);
    expect(issue.ownerId).toBe(owner.id);
    expect(issue.version).toBe(1);
    expect(issue.key).toMatch(/^ORB-\d+$/);
    const number = Number(issue.key.split('-')[1]);
    if (lastNumber !== undefined) expect(number).toBe(lastNumber + 1);
    lastNumber = number;

    const detail = `${collection}/${issue.id}`;
    const otherDetail = `/api/${otherVersion}/issues/${issue.id}`;
    expect(first.headers().location).toBe(detail);
    expect(first.headers().etag).toBe('"1"');
    const get = await request.get(detail, owner);
    expect(await responseJson(get)).toEqual(issue);
    expect(get.headers().etag).toBe('"1"');
    expect((await request.post(collection, { headers, data: { ...data, title: 'Другое тело запроса' } })).status()).toBe(409);

    const ownerList = await responseJson(await request.get(collection, owner));
    const memberList = await responseJson(await request.get(collection, member));
    const adminList = await responseJson(await request.get(collection, admin));
    expect(ownerList.filter(item => item.id === issue.id)).toHaveLength(1);
    expect(ownerList.every(item => item.ownerId === owner.id)).toBe(true);
    expect(memberList.some(item => item.id === issue.id)).toBe(false);
    expect(adminList.some(item => item.id === issue.id)).toBe(true);

    const put = (url, actor, etag, body = input) => request.put(url, {
      headers: { ...actor.headers, 'If-Match': etag }, data: body,
    });
    const remove = (url, actor, etag) => request.delete(url, {
      headers: { ...actor.headers, 'If-Match': etag },
    });
    expect((await put(detail, member, '"1"')).status()).toBe(403);
    expect((await remove(detail, member, '"1"')).status()).toBe(403);
    expect((await request.put(detail, { ...owner, data: input })).status()).toBe(400);
    expect((await remove(detail, owner, '*')).status()).toBe(400);
    expect((await put(detail, owner, '"1"', { ...input, status: 'review' })).status()).toBe(204);
    expect((await put(otherDetail, owner, '"1"', { ...input, status: 'done' })).status()).toBe(412);
    expect((await remove(otherDetail, owner, '"1"')).status()).toBe(412);
    const updated = await responseJson(await request.get(otherDetail, owner));
    expect(updated).toMatchObject({ status: 'review', version: 2 });

    expect((await remove(detail, version === 'v1' ? owner : admin, '"2"')).status()).toBe(204);
    expect((await request.get(detail, owner)).status()).toBe(404);
    expect((await remove(detail, admin, '"2"')).status()).toBe(404);
    expect(await responseJson(await create(), 201)).toEqual(issue);
    expect((await request.get(detail, owner)).status()).toBe(404);
  }

  const closed = '/api/v2/issues/orbita-task-12';
  expect((await request.delete(closed, { headers: { ...owner.headers, 'If-Match': '"1"' } })).status()).toBe(409);
});

test('Swagger загружается под CSP и отправляет JWT через Authorize', async ({ page, request }) => {
  const token = (await authenticate(request, 'demo')).accessToken;
  const response = await page.goto('/swagger');
  expect(response.headers()['content-security-policy']).toContain("script-src 'self'; style-src 'self'");
  const doc = await responseJson(await request.get('/swagger/kanban/swagger.json'));
  expect(doc.components.securitySchemes.Bearer).toMatchObject({ scheme: 'bearer', bearerFormat: 'JWT' });
  expect(doc.paths['/api/auth/login'].post.security).toBeUndefined();
  for (const version of ['v1', 'v2']) {
    for (const [path, methods] of [['', ['get', 'post']], ['/{id}', ['get', 'put', 'delete']]]) {
      const operations = doc.paths[`/api/${version}/issues${path}`];
      for (const method of methods) {
        expect(operations[method].summary).toBeTruthy();
        expect(operations[method].security).toEqual([{ Bearer: [] }]);
      }
    }
  }

  await page.getByRole('button', { name: 'Authorize', exact: true }).click();
  const dialog = page.locator('.dialog-ux');
  await dialog.locator('input').fill(token);
  await dialog.getByRole('button', { name: 'Apply credentials', exact: true }).click();
  await dialog.getByRole('button', { name: 'Close', exact: true }).click();
  const operation = page.locator('.opblock-get').filter({ has: page.getByText('/api/v1/issues', { exact: true }) });
  await operation.locator('.opblock-summary-control').click();
  await operation.getByRole('button', { name: 'Try it out' }).click();
  const result = page.waitForResponse(item => item.url().endsWith('/api/v1/issues') && item.request().method() === 'GET');
  await operation.getByRole('button', { name: 'Execute' }).click();
  expect((await result).status()).toBe(200);
});

test('REST сохраняет JWT после миграции ключа и пересоздания контейнера', async ({ request }) => {
  const args = JSON.parse(process.env.KANBAN_COMPOSE_ARGS ?? 'null');
  test.skip(!args, 'Для пересоздания нужен изолированный Compose из tests/run-browser.sh');
  const service = process.env.KANBAN_APP_SERVICE;
  const exec = promisify(execFile);
  const compose = (...command) => exec('docker', [...args, ...command], { timeout: 30_000 });
  const shell = script => compose('exec', '-T', service, 'sh', '-ec', script);
  const checkKey = () => shell(String.raw`
    settings=/data/appsettings.json
    test "$(stat -c %a "$settings")" = 600
    grep -Eq '"Key":"base64url:[A-Za-z0-9_-]{43}"' "$settings"
  `);
  const owner = await authenticate(request, 'demo');
  const initialPort = (await compose('port', service, '8080')).stdout.trim();
  const recreate = async () => {
    const old = (await compose('ps', '-q', service)).stdout.trim();
    await compose('up', '--detach', '--force-recreate', '--no-deps', '--no-build', service);
    const current = (await compose('ps', '-q', service)).stdout.trim();
    expect(current).toBeTruthy();
    expect(current).not.toBe(old);
    expect((await compose('port', service, '8080')).stdout.trim()).toBe(initialPort);
    await expect.poll(async () => {
      try {
        return (await request.get('/api/v1/issues', owner)).status();
      } catch {
        return 0;
      }
    }).toBe(200);
    await checkKey();
  };
  await checkKey();
  await shell(String.raw`
    umask 077
    key=$(sed -n 's/^.*"Key":"base64url:\([A-Za-z0-9_-]*\)".*$/\1/p' /data/appsettings.json)
    printf '%s=' "$key" | tr -- '_-' '/+' | base64 -d > /data/jwt.key
    test "$(wc -c < /data/jwt.key)" -eq 32
    rm /data/appsettings.json
  `);
  await recreate();
  await shell('rm /data/jwt.key');
  await recreate();
});
