// Read-only sampling of existing containers. Run once per candidate after warm-up.
const { spawnSync } = require('node:child_process');
const { writeFileSync, appendFileSync } = require('node:fs');
const [worker, postgres, output, minutes = '30', interval = '10'] = process.argv.slice(2);
if (!worker || !postgres || !output || !/^\d+$/.test(minutes) || !/^\d+$/.test(interval)
    || Number(minutes) < 1 || Number(interval) < 1)
  throw new Error('Usage: node sample.cjs WORKER POSTGRES OUTPUT MINUTES INTERVAL_SECONDS');
const run = (program, args) => {
  const result = spawnSync(program, args, { encoding: 'utf8', windowsHide: true });
  return { status: result.status, stdout: result.stdout?.trim(), stderr: result.stderr?.trim() };
};
const git = run('git', ['rev-parse', 'HEAD']);
const holosCommit = run('git', ['-C', '../HolosCoreOps', 'rev-parse', 'HEAD']);
const holosCommitTime = run('git', ['-C', '../HolosCoreOps', 'show', '-s', '--format=%cI', 'HEAD']);
const holosStatus = run('git', ['-C', '../HolosCoreOps', 'status', '--porcelain']);
const container = run('docker', ['inspect', '--format', '{{.Image}} {{.State.StartedAt}}', worker]);
writeFileSync(output, JSON.stringify({ type: 'metadata', time: new Date().toISOString(),
  worker, postgres, minutes: Number(minutes), intervalSeconds: Number(interval),
  git, holosCommit, holosCommitTime, holosStatus, container }) + '\n');
const end = Date.now() + Number(minutes) * 60000;
function sample() {
  const stats = run('docker', ['stats', '--no-stream', '--format', '{{json .}}', worker]);
  const memory = run('docker', ['exec', worker, 'sh', '-c',
    'for f in /sys/fs/cgroup/memory.current /sys/fs/cgroup/memory.peak /sys/fs/cgroup/memory/memory.max_usage_in_bytes; do if test -r "$f"; then echo "$f=$(cat "$f")"; fi; done; sed -n "/^VmRSS:/p;/^VmHWM:/p" /proc/1/status']);
  const connections = run('docker', ['exec', postgres, 'sh', '-c',
    'psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc "select count(*) from pg_stat_activity"']);
  const queue = run('docker', ['exec', postgres, 'sh', '-c',
    `psql -U "$POSTGRES_USER" -d "$POSTGRES_DB" -Atc 'SELECT count(*) FROM "AbpBackgroundJobs" WHERE NOT "IsAbandoned"'`]);
  appendFileSync(output, JSON.stringify({ type: 'sample', time: new Date().toISOString(),
    stats, memory, postgresConnections: connections, pendingJobs: queue }) + '\n');
  if (Date.now() < end) setTimeout(sample, Number(interval) * 1000);
}
sample();
