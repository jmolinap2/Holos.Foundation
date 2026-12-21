import { performance } from 'node:perf_hooks';
import { RequestDeduplicator } from '../dist/index.js';

const rounds = 30;
const results = { direct: [], shared: [] };
for (let i = 0; i < rounds + 5; i++) {
  for (const mode of (i % 2 ? ['shared', 'direct'] : ['direct', 'shared'])) {
    let operations = 0;
    const dedup = new RequestDeduplicator();
    const operation = async () => { operations++; await new Promise(r => setTimeout(r, 5)); return 42; };
    const start = performance.now();
    const values = await Promise.all(Array.from({ length: 50 }, () =>
      mode === 'shared' ? dedup.run('same', operation) : operation()));
    const ms = performance.now() - start;
    if (values.some(x => x !== 42)) throw Error('Incorrect result');
    if (i >= 5) results[mode].push({ ms, operations });
  }
}
for (const [mode, samples] of Object.entries(results)) {
  const times = samples.map(x => x.ms).sort((a, b) => a - b);
  console.log(mode, JSON.stringify({
    n: times.length, meanMs: times.reduce((a, b) => a + b, 0) / times.length,
    medianMs: (times[14] + times[15]) / 2, p95Ms: times[28],
    operations: samples[0].operations,
  }));
}
