import { test } from 'node:test';
import assert from 'node:assert/strict';
import { RequestDeduplicator, ScopedCache } from '../dist/index.js';

test('concurrent calls share one operation and the key is released on success', async () => {
  const d = new RequestDeduplicator();
  let calls = 0;
  let finish;
  const load = () => { calls++; return new Promise(r => { finish = r; }); };
  const a = d.run('tenant-a/catalog', load);
  const b = d.run('tenant-a/catalog', load);
  assert.equal(a, b);
  await Promise.resolve();
  assert.equal(calls, 1);
  finish(42);
  assert.deepEqual(await Promise.all([a, b]), [42, 42]);
  assert.equal(d.size, 0);
  assert.equal(await d.run('tenant-a/catalog', async () => 7), 7);
});

test('failures and synchronous exceptions release the request key', async () => {
  const d = new RequestDeduplicator();
  const failure = d.run('a', () => { throw Error('failure'); });
  await assert.rejects(failure, /failure/);
  assert.equal(d.size, 0);
  assert.equal(await d.run('a', async () => 'retried'), 'retried');
  assert.throws(() => d.run('', async () => 1));
});

test('cache isolates identities and expires at the exact boundary', () => {
  let now = 100;
  const cache = new ScopedCache(3, () => now);
  const a = { principal: 'u1', tenant: 't1', company: 'c1' };
  cache.set(a, 'catalog', undefined, 5);
  assert.deepEqual(cache.get(a, 'catalog'), { hit: true, value: undefined });
  for (const field of ['principal', 'tenant', 'company']) {
    assert.equal(cache.get({ ...a, [field]: 'other' }, 'catalog').hit, false);
  }
  now = 105;
  assert.equal(cache.get(a, 'catalog').hit, false);
  assert.equal(cache.size, 0);
  assert.throws(() => cache.set(a, 'x', 1, 0));
  assert.throws(() => cache.get({ ...a, tenant: '' }, 'x'));
});

test('cache is bounded, updates recency, supports invalidation and avoids key collisions', () => {
  const cache = new ScopedCache(2, () => 0);
  const a = { principal: 'u', tenant: 'a:b', company: 'c' };
  const b = { principal: 'u', tenant: 'a', company: 'b:c' };
  cache.set(a, 'k', 'a', 10);
  cache.set(b, 'k', 'b', 10);
  assert.equal(cache.get(a, 'k').value, 'a');
  cache.set(a, 'other', 'c', 10);
  assert.equal(cache.get(b, 'k').hit, false);
  assert.equal(cache.delete(a, 'k'), true);
  cache.clear();
  assert.equal(cache.size, 0);
});
