import { spawn, execFileSync, type ChildProcess } from 'node:child_process';
import { createHash } from 'node:crypto';
import fs from 'node:fs';
import net from 'node:net';
import os from 'node:os';
import path from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';

const ROOT = path.resolve(__dirname, '../..');
const WEB = path.join(ROOT, 'web/dist/karu-web/browser');
const CLI = path.join(ROOT, 'src/Karu.Cli/bin/Debug/net10.0/karu.dll');
const RUNTIME = path.join(ROOT, 'src/Karu.Runtime/bin/Debug/net10.0/Karu.Runtime.dll');
// Same lookup as serve.sh (PATH with $HOME/.dotnet first): setup-dotnet installs to /usr/share/dotnet on Ubuntu runners.
const HOME_DOTNET = path.join(os.homedir(), '.dotnet', process.platform === 'win32' ? 'dotnet.exe' : 'dotnet');
const DOTNET = process.env['DOTNET_HOST_PATH'] || (fs.existsSync(HOME_DOTNET) ? HOME_DOTNET : 'dotnet');

/** Hash every compiled renderer resource (plus the runtime entry assembly), not source mtimes or a build label. */
export function artifactHashes(): Record<string, string> {
  const hashes: Record<string, string> = {};
  const visit = (directory: string) => {
    for (const entry of fs.readdirSync(directory, { withFileTypes: true }).sort((a, b) => a.name.localeCompare(b.name))) {
      const file = path.join(directory, entry.name);
      if (entry.isDirectory()) visit(file);
      else hashes[path.relative(ROOT, file)] = createHash('sha256').update(fs.readFileSync(file)).digest('hex');
    }
  };
  visit(WEB);
  hashes['runtime'] = createHash('sha256').update(fs.readFileSync(RUNTIME)).digest('hex');
  return hashes;
}

async function freePort(): Promise<number> {
  const server = net.createServer();
  return new Promise((resolve, reject) => {
    server.once('error', reject);
    server.listen(0, '127.0.0.1', () => {
      const address = server.address();
      if (!address || typeof address === 'string') return server.close(() => reject(new Error('no TCP port allocated')));
      server.close(error => error ? reject(error) : resolve(address.port));
    });
  });
}

/** Bounded shutdown of only our child; SIGKILL is a fallback, never a broad process-name sweep. */
async function stop(child: ChildProcess): Promise<void> {
  if (!child.pid || child.exitCode !== null || child.signalCode !== null) return;
  const exited = new Promise<boolean>(resolve => child.once('close', () => resolve(true)));
  child.kill('SIGTERM');
  if (await Promise.race([exited, delay(4000, false, { ref: false })])) return;
  child.kill('SIGKILL');
  if (!await Promise.race([exited, delay(4000, false, { ref: false })])) throw new Error(`runtime ${child.pid} did not stop`);
}

export interface ThemeRuntime {
  url: string;
  model: string;
  css: string;
  pid: number;
  assertRunning(): void;
  log(): string;
}

/** Per-call complete sample copy/database/process. Never rebuilds, edits the tracked sample, or uses port 5180. */
export async function withThemeRuntime<T>(run: (runtime: ThemeRuntime) => Promise<T>): Promise<T> {
  for (const file of [CLI, RUNTIME, path.join(WEB, 'index.html')]) {
    if (!fs.existsSync(file)) throw new Error(`Missing compiled artifact ${file}; run dotnet build Karu.slnx and npm run build first`);
  }
  const temp = fs.mkdtempSync(path.join(process.env['TMPDIR'] || os.tmpdir(), 'karu-theme-browser-'));
  const model = path.join(temp, 'backoffice');
  let child: ChildProcess | undefined;
  let output = '';
  const capture = (chunk: Buffer) => { output = (output + chunk.toString()).slice(-131072); };
  try {
    fs.cpSync(path.join(ROOT, 'samples/backoffice'), model, {
      recursive: true, preserveTimestamps: true,
      filter: source => path.relative(path.join(ROOT, 'samples/backoffice'), source).split(path.sep)[0] !== 'data',
    });
    execFileSync(DOTNET, [CLI, 'migrate', model], { cwd: ROOT, timeout: 60_000, stdio: 'pipe' });
    const port = await freePort();
    const url = `http://127.0.0.1:${port}`;
    const commit = execFileSync('git', ['rev-parse', 'HEAD'], { cwd: ROOT, encoding: 'utf8', timeout: 5000 }).trim();
    child = spawn(DOTNET, [RUNTIME, '--model', model, '--web-root', WEB, '--urls', url, '--environment', 'Development'], {
      // ASP.NET uses cwd as its content root; never recursively watch the entire checkout for this isolated host.
      cwd: model, env: { ...process.env, KARU_MODEL_COMMIT: commit }, stdio: ['ignore', 'pipe', 'pipe'],
    });
    child.stdout!.on('data', capture);
    child.stderr!.on('data', capture);
    let launchError: Error | undefined;
    child.on('error', error => { launchError = error; });
    const assertRunning = () => {
      if (launchError) throw launchError;
      if (!child?.pid || child.exitCode !== null || child.signalCode !== null) throw new Error(`isolated runtime exited: ${output}`);
      process.kill(child.pid, 0);
    };
    const deadline = Date.now() + 30_000;
    while (true) {
      assertRunning();
      try {
        const response = await fetch(`${url}/api/session`, { signal: AbortSignal.timeout(1000) });
        if (response.ok) break;
      } catch { /* startup is bounded by the outer deadline */ }
      if (Date.now() >= deadline) throw new Error(`isolated runtime readiness timed out: ${output}`);
      await delay(100);
    }
    return await run({ url, model, css: path.join(model, 'themes/backoffice/theme.css'), pid: child.pid!, assertRunning, log: () => output });
  } finally {
    // Remove the model only after the owned process has exited (also for readiness/callback failures).
    if (child) await stop(child);
    fs.rmSync(temp, { recursive: true, force: true });
    console.log(`theme-runtime cleanup: pid=${child?.pid ?? 'not-started'} exited; temporary model removed=${!fs.existsSync(temp)}`);
  }
}
