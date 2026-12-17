using Microsoft.EntityFrameworkCore;
using Silo.ProductRecommend.Application.Interfaces;

namespace Silo.ProductRecommend.Persistence.Repositories;

/// <summary>
/// Unit of work on the shared scoped <see cref="ApplicationDbContext"/>. Re-entrant: joins an open transaction.
/// When it owns the transaction and the work fails it rolls back AND clears the change tracker, so entities that
/// were saved inside the rolled-back transaction cannot be re-inserted by a later SaveChanges.
/// </summary>
public sealed class EfTransactionRunner(ApplicationDbContext db) : ITransactionRunner
{
    public async Task<T> ExecuteAsync<T>(Func<Task<T>> work)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return await work();
        }

        await using var transaction = await db.Database.BeginTransactionAsync();
        try
        {
            var result = await work();
            await transaction.CommitAsync();
            return result;
        }
        catch
        {
            await transaction.RollbackAsync();
            db.ChangeTracker.Clear();
            throw;
        }
    }
}
