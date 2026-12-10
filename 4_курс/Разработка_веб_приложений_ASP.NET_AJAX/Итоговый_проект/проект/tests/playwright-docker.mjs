import { spawn } from 'node:child_process';
import { createConnection, createServer } from 'node:net';

// Chromium treats the browser container's loopback as a secure context, as it
// does when a developer opens the Compose port on their own machine.
const proxy = createServer((browser) => {
  const app = createConnection({ host: process.env.KANBAN_APP_SERVICE, port: 8080 });
  app.on('error', () => browser.destroy());
  browser.on('error', () => app.destroy());
  browser.pipe(app).pipe(browser);
});
proxy.listen(8080, '127.0.0.1');

const playwright = spawn(process.execPath, [
  '/e2e/node_modules/playwright/cli.js', 'run-server', '--host', '0.0.0.0', '--port', '3000',
], { stdio: 'inherit' });

playwright.on('exit', (code) => process.exit(code ?? 1));
process.on('SIGTERM', () => playwright.kill('SIGTERM'));
