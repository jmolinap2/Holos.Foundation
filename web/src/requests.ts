/**
 * Shares a pending operation under a caller-provided key.
 * The key must include every security and response-affecting dimension.
 */
export class RequestDeduplicator<T> {
  private readonly pending = new Map<string, Promise<T>>();

  run(key: string, operation: () => Promise<T>): Promise<T> {
    if (!key) throw new Error('A non-empty request key is required');
    const current = this.pending.get(key);
    if (current) return current;
    const result = Promise.resolve().then(operation);
    this.pending.set(key, result);
    void result.then(
      () => this.remove(key, result),
      () => this.remove(key, result),
    );
    return result;
  }

  get size(): number { return this.pending.size; }

  private remove(key: string, request: Promise<T>): void {
    if (this.pending.get(key) === request) this.pending.delete(key);
  }
}
