import { defineConfig } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';

// WSL without sudo: Chromium's missing system libs (libnss3, libnspr4, libasound2) were
// unpacked with `apt-get download` + `dpkg-deb -x` into .pw-libs/root (see FINDINGS.md).
const libs = path.resolve(__dirname, '.pw-libs/root/usr/lib/x86_64-linux-gnu');
if (fs.existsSync(libs)) {
  process.env['LD_LIBRARY_PATH'] = [libs, process.env['LD_LIBRARY_PATH']].filter(Boolean).join(':');
}

const port = 4300;

export default defineConfig({
  testDir: './e2e',
  // One stub server with in-memory data: run serially and reset before each test.
  workers: 1,
  fullyParallel: false,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: { baseURL: `http://localhost:${port}`, trace: 'retain-on-failure' },
  projects: [
    { name: 'desktop', use: { browserName: 'chromium', viewport: { width: 1280, height: 800 } } },
    { name: 'phone', use: { browserName: 'chromium', viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 } },
  ],
  webServer: {
    command: `node stub/server.mjs`,
    env: { PORT: String(port) },
    url: `http://localhost:${port}/api/metadata`,
    reuseExistingServer: false,
    timeout: 60_000,
  },
});
