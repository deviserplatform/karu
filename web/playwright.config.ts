import { defineConfig } from '@playwright/test';
import fs from 'node:fs';
import path from 'node:path';

// WSL without sudo: Chromium's missing system libs (libnss3, libnspr4, libasound2) are
// unpacked with `apt-get download` + `dpkg-deb -x` into .pw-libs/root (git-ignored).
const libs = path.resolve(__dirname, '.pw-libs/root/usr/lib/x86_64-linux-gnu');
if (fs.existsSync(libs)) {
  process.env['LD_LIBRARY_PATH'] = [libs, process.env['LD_LIBRARY_PATH']].filter(Boolean).join(':');
}

const port = 5180; // serve.sh: the real runtime serving web/dist/karu-web/browser

export default defineConfig({
  testDir: './e2e',
  workers: 1,
  retries: process.env['CI'] ? 1 : 0,
  forbidOnly: !!process.env['CI'],
  fullyParallel: false,
  reporter: [['list'], ['html', { open: 'never' }]],
  use: { baseURL: `http://localhost:${port}`, trace: 'retain-on-failure' },
  projects: [
    { name: 'desktop', use: { browserName: 'chromium', viewport: { width: 1280, height: 800 } } },
    { name: 'phone', use: { browserName: 'chromium', viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true, deviceScaleFactor: 2 } },
  ],
  webServer: {
    command: 'bash e2e/serve.sh',
    url: `http://localhost:${port}`,
    reuseExistingServer: false,
    timeout: 180_000,
  },
});
