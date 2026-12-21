const { spawnSync, spawn } = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');
const out = path.resolve('obj/rust-comparison');
fs.mkdirSync(out, { recursive: true });
const run = args => {
  const r = spawnSync('docker', args, { encoding: 'utf8' });
  if (r.status !== 0) throw Error(r.stderr || r.stdout);
  return r.stdout.trim();
};
const container = 'holos-rust-compare-' + process.pid;
(async () => {
  run(['run', '--rm', '--mount', 'type=bind,source=' + path.resolve('experiments/worker-rust') + ',target=/source,readonly',
    '--mount', 'type=bind,source=' + out + ',target=/output', 'rust:1.83-slim',
    'rustc', '--edition=2021', '-O', '/source/main.rs', '-o', '/output/worker-rust']);
  const incumbent = JSON.parse(run(['inspect', 'holos-worker']))[0];
  // Seleccionar solo metadatos públicos, excluyendo variables y credenciales.
  const metadata = { date: new Date().toISOString(), workerImage: incumbent.Image,
    workerStarted: incumbent.State.StartedAt, platform: run(['info', '--format', '{{.OSType}}/{{.Architecture}}']),
    prototype: 'current experimental coordinator; no real jobs' };
  fs.writeFileSync(path.join(out, 'metadata.json'), JSON.stringify(metadata, null, 2));
  run(['run', '-d', '-i', '--name', container, '--network', 'none',
    '--mount', 'type=bind,source=' + out + ',target=/experiment,readonly',
    'debian:bookworm-slim', '/experiment/worker-rust', '60']);
  const samples = [];
  try {
    for (let i = 0; i < 10; i++) {
      const raw = run(['stats', '--no-stream', '--format', '{{json .}}', 'holos-worker', container]);
      const rows = raw.split('\n').map(line => JSON.parse(line));
      samples.push({ time: new Date().toISOString(), rows });
      console.log(JSON.stringify(samples.at(-1)));
    }
  } finally { run(['rm', '-f', container]); }
  fs.writeFileSync(path.join(out, 'samples.json'), JSON.stringify(samples, null, 2));
})().catch(error => { console.error(error.message); process.exitCode = 1; });
