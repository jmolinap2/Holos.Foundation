import { test } from 'node:test';
import assert from 'node:assert/strict';
import { RequestDeduplicator, ScopedCache } from '../dist/index.js';

test('byte budget evicts by recency and releases expired and oversized entries', () => {
  let now = 0;
  const cache = new ScopedCache(10, () => now, { maximumBytes: 5, sizeOf: v => v.byteLength });
  const scope = { principal: 'a', tenant: 'b', company: 'c' };
  for (const k of ['a', 'b', 'c']) cache.set(scope, k, new Uint8Array(2), 10);
  assert.equal(cache.get(scope, 'a').hit, false);
  assert.equal(cache.bytes, 4);
  cache.set(scope, 'b', new Uint8Array(6), 10);
  assert.equal(cache.bytes, 2);
  now = 10;
  assert.equal(cache.get(scope, 'c').hit, false);
  assert.equal(cache.bytes, 0);
});

test('an old read cannot repopulate after invalidation or displace a new read', async () => {
  const cache = new ScopedCache(2);
  const scope = { principal: 'a', tenant: 'b', company: 'c' };
  let finish;
  const old = cache.getOrLoad(scope, 'k', 1000, () => new Promise(r => { finish = r; }));
  assert.equal(old, cache.getOrLoad(scope, 'k', 1000, () => assert.fail()));
  await Promise.resolve();
  cache.clear();
  await assert.rejects(cache.getOrLoad(scope, 'k', 1000, async () => { throw Error('failed'); }));
  await cache.getOrLoad(scope, 'k', 1000, async () => 'new');
  finish('old');
  await old;
  assert.equal(cache.get(scope, 'k').value, 'new');
});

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
