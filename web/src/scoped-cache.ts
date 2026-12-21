export interface CacheScope {
  readonly principal: string;
  readonly tenant: string;
  readonly company: string;
}

export type CacheLookup<T> = { readonly hit: true; readonly value: T } | { readonly hit: false };

interface Entry<T> { value: T; expiresAt: number; bytes: number }
export interface CacheBudget<T> {
  readonly maximumBytes: number;
  readonly sizeOf: (value: T) => number;
}

/** Explicitly scoped, bounded LRU cache. Authorization remains the caller's responsibility. */
export class ScopedCache<T> {
  private readonly entries = new Map<string, Entry<T>>();
  private used = 0;
  private readonly pending = new Map<string, Promise<T>>();
  constructor(private readonly maximumEntries: number, private readonly clock: () => number = Date.now,
    private readonly budget?: CacheBudget<T>) {
    if (!Number.isSafeInteger(maximumEntries) || maximumEntries < 1)
      throw new RangeError('maximumEntries must be a positive integer');
    if (budget && (!Number.isSafeInteger(budget.maximumBytes) || budget.maximumBytes < 1))
      throw new RangeError('maximumBytes must be a positive integer');
  }

  get(scope: CacheScope, key: string): CacheLookup<T> {
    const id = this.id(scope, key);
    const entry = this.entries.get(id);
    if (!entry) return { hit: false };
    if (this.clock() >= entry.expiresAt) {
      this.remove(id);
      return { hit: false };
    }
    this.entries.delete(id);
    this.entries.set(id, entry);
    return { hit: true, value: entry.value };
  }

  set(scope: CacheScope, key: string, value: T, ttlMs: number): void {
    if (!Number.isFinite(ttlMs) || ttlMs <= 0) throw new RangeError('ttlMs must be positive and finite');
    const id = this.id(scope, key);
    const bytes = this.budget ? this.budget.sizeOf(value) : 0;
    if (!Number.isSafeInteger(bytes) || bytes < 0) throw new RangeError('Invalid entry size');
    this.pending.delete(id);
    this.remove(id);
    const limit = this.budget?.maximumBytes ?? Infinity;
    if (bytes > limit) return;
    while (this.entries.size >= this.maximumEntries || this.used > limit - bytes)
      this.remove(this.entries.keys().next().value!);
    this.entries.set(id, { value, expiresAt: this.clock() + ttlMs, bytes });
    this.used += bytes;
  }

  /** One pending read per identity. Invalidation prevents stale writes after logout. */
  getOrLoad(scope: CacheScope, key: string, ttlMs: number, load: () => Promise<T>): Promise<T> {
    if (!Number.isFinite(ttlMs) || ttlMs <= 0) throw new RangeError('Invalid TTL');
    const snapshot = { ...scope };
    const cached = this.get(snapshot, key);
    if (cached.hit) return Promise.resolve(cached.value);
    const id = this.id(snapshot, key);
    const current = this.pending.get(id);
    if (current) return current;
    const request = Promise.resolve().then(load).then(value => {
      if (this.pending.get(id) === request) this.set(snapshot, key, value, ttlMs);
      return value;
    }).finally(() => {
      if (this.pending.get(id) === request) this.pending.delete(id);
    });
    this.pending.set(id, request);
    return request;
  }

  delete(scope: CacheScope, key: string): boolean {
    const id = this.id(scope, key);
    const pending = this.pending.delete(id);
    return this.remove(id) || pending;
  }
  clear(): void { this.pending.clear(); this.entries.clear(); this.used = 0; }
  get bytes(): number { return this.used; }
  get size(): number { return this.entries.size; }

  private remove(id: string): boolean {
    const old = this.entries.get(id);
    if (!old) return false;
    this.used -= old.bytes;
    return this.entries.delete(id);
  }

  private id(scope: CacheScope, key: string): string {
    if (!scope || !scope.principal || !scope.tenant || !scope.company || !key)
      throw new Error('Principal, tenant, company and key are required');
    return JSON.stringify([scope.principal, scope.tenant, scope.company, key]);
  }
}
