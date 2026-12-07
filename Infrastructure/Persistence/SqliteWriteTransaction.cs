using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace StudentManagement.Infrastructure.Persistence;

public static class SqliteWriteTransaction
{
    public static async Task<T> ExecuteAsync<T>(
        ApplicationDbContext db,
        Func<CancellationToken, Task<T>> write,
        CancellationToken cancellationToken = default)
    {
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            var connection = (SqliteConnection)db.Database.GetDbConnection();
            await using var transaction = connection.BeginTransaction(deferred: false);
            await using var enlisted = await db.Database.UseTransactionAsync(transaction, cancellationToken);
            var result = await write(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            var sqlite = exception as SqliteException ?? exception.InnerException as SqliteException;
            if (sqlite?.SqliteErrorCode is 5 or 6)
            {
                throw new SqliteWriteConflictException(exception);
            }

            throw;
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}

public sealed class SqliteWriteConflictException(Exception innerException)
    : Exception("Dữ liệu đang được cập nhật. Vui lòng thử lại.", innerException);
