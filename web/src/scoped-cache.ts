export interface CacheScope {
  readonly principal: string;
  readonly tenant: string;
  readonly company: string;
}

export type CacheLookup<T> = { readonly hit: true; readonly value: T } | { readonly hit: false };

interface Entry<T> { value: T; expiresAt: number }

/** Explicitly scoped, bounded LRU cache. Authorization remains the caller's responsibility. */
export class ScopedCache<T> {
  private readonly entries = new Map<string, Entry<T>>();
  constructor(private readonly maximumEntries: number, private readonly clock: () => number = Date.now) {
    if (!Number.isSafeInteger(maximumEntries) || maximumEntries < 1)
      throw new RangeError('maximumEntries must be a positive integer');
  }

  get(scope: CacheScope, key: string): CacheLookup<T> {
    const id = this.id(scope, key);
    const entry = this.entries.get(id);
    if (!entry) return { hit: false };
    if (this.clock() >= entry.expiresAt) {
      this.entries.delete(id);
      return { hit: false };
    }
    this.entries.delete(id);
    this.entries.set(id, entry);
    return { hit: true, value: entry.value };
  }

  set(scope: CacheScope, key: string, value: T, ttlMs: number): void {
    if (!Number.isFinite(ttlMs) || ttlMs <= 0) throw new RangeError('ttlMs must be positive and finite');
    const id = this.id(scope, key);
    this.entries.delete(id);
    this.entries.set(id, { value, expiresAt: this.clock() + ttlMs });
    if (this.entries.size > this.maximumEntries) this.entries.delete(this.entries.keys().next().value!);
  }

  delete(scope: CacheScope, key: string): boolean { return this.entries.delete(this.id(scope, key)); }
  clear(): void { this.entries.clear(); }
  get size(): number { return this.entries.size; }

  private id(scope: CacheScope, key: string): string {
    if (!scope || !scope.principal || !scope.tenant || !scope.company || !key)
      throw new Error('Principal, tenant, company and key are required');
    return JSON.stringify([scope.principal, scope.tenant, scope.company, key]);
  }
}
