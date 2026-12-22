// Compare already collected captures. This does not start or stop services.
const { spawnSync } = require('node:child_process');
const path = require('node:path');
const [baseline, candidate] = process.argv.slice(2);
if (!baseline || !candidate) throw new Error('Usage: node compare.cjs BASELINE.jsonl CANDIDATE.jsonl');
function read(file) {
  const result = spawnSync(process.execPath, [path.join(__dirname, 'summarize.cjs'), file], { encoding: 'utf8' });
  if (result.status !== 0) throw new Error(result.stderr || 'Cannot summarize ' + file);
  const parsed = JSON.parse(result.stdout);
  if (!parsed.count || parsed.failures || parsed.queueFailures)
    throw new Error('Incomplete measurements in ' + file);
  return parsed;
}
const before = read(baseline);
const after = read(candidate);
const labels = ['cpuPercent', 'rssMiB', 'cgroupMemoryMiB', 'postgresConnectionsAllClients', 'pendingJobs'];
const metrics = {};
for (const label of labels) {
  const a = before[label]?.average;
  const b = after[label]?.average;
  metrics[label] = { baseline: a, candidate: b,
    percentChange: Number.isFinite(a) && a !== 0 && Number.isFinite(b) ? (b - a) * 100 / a : null,
    baselinePeakSampled: before[label]?.peakSampled, candidatePeakSampled: after[label]?.peakSampled };
}
console.log(JSON.stringify({
  warning: 'Requires equivalent warm-up, load, data, duration and complete processes. PostgreSQL connections include other clients.',
  baseline: { metadata: before.metadata, count: before.count, first: before.first, last: before.last },
  candidate: { metadata: after.metadata, count: after.count, first: after.first, last: after.last },
  metrics
}, null, 2));
