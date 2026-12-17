using Holos.Foundation.Domain.Seeding;
using Microsoft.EntityFrameworkCore;

namespace Holos.Foundation.EntityFrameworkCore.Seeding;

/// <summary>
/// Runs each step in a dedicated context and transaction, independently of caller units of work.
/// The factory must select the correct database for the scope. AcquireScopeLock must acquire a
/// database transaction-owned lock shared by all processes using that scope, before reading history.
/// </summary>
public abstract class RelationalVersionedSeedStore<TScope, TContext>(IDbContextFactory<TContext> factory)
    : Data.EFCore.Seeding.RelationalVersionedSeedStore<TScope, TContext>(factory),
      IVersionedSeedStore<TScope, TContext> where TContext : DbContext
{
}
