const { readFileSync } = require('node:fs');
const file = process.argv[2];
if (!file) throw new Error('Usage: node summarize.cjs FILE');
const lines = readFileSync(file, 'utf8').trim().split('\n').map(JSON.parse);
const samples = lines.filter(x => x.type === 'sample');
const result = { metadata: lines[0], count: samples.length, first: samples[0]?.time,
  last: samples.at(-1)?.time, failures: 0 };
const columns = { cpuPercent: [], rssMiB: [], postgresConnectionsAllClients: [], cgroupMemoryMiB: [] };
const pending = [];
let queueFailures = 0;
for (const s of samples) {
  if (s.pendingJobs?.status === 0 && /^\d+$/.test(s.pendingJobs.stdout))
    pending.push(Number(s.pendingJobs.stdout));
  else queueFailures++;
  if (s.stats.status || s.memory.status || s.postgresConnections.status) { result.failures++; continue; }
  const stats = JSON.parse(s.stats.stdout);
  const rss = s.memory.stdout.match(/^VmRSS:\s+(\d+)\s+kB/m);
  const cg = s.memory.stdout.match(/memory.current=(\d+)/);
  const cpu = Number.parseFloat(stats.CPUPerc);
  const pg = Number(s.postgresConnections.stdout);
  if (!rss || !cg || !Number.isFinite(cpu) || !Number.isFinite(pg)) { result.failures++; continue; }
  columns.cpuPercent.push(cpu);
  columns.rssMiB.push(Number(rss[1]) / 1024);
  columns.cgroupMemoryMiB.push(Number(cg[1]) / 1048576);
  columns.postgresConnectionsAllClients.push(pg);
}
for (const [name, values] of Object.entries(columns))
  result[name] = values.length ? { average: values.reduce((a, b) => a + b, 0) / values.length,
    peakSampled: Math.max(...values) } : null;
result.pendingJobs = pending.length ? { average: pending.reduce((a, b) => a + b, 0) / pending.length,
  peakSampled: Math.max(...pending) } : null;
result.queueFailures = queueFailures;
console.log(JSON.stringify(result, null, 2));
