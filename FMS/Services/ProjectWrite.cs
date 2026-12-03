using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace FMS.Services;

internal static class ProjectWrite
{
    // Serialize decisions about steps, contracts and payments on the same project.
    // The lock also covers the history and notification written for each transition.
    public static async Task<IDbContextTransaction> BeginAsync(DB db, int projectId, CancellationToken token = default)
    {
        var transaction = await db.Database.BeginTransactionAsync(token);
        try
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT JobRequestId FROM JobRequests WITH (UPDLOCK, HOLDLOCK) WHERE JobRequestId = {projectId}", token);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public static async Task<IDbContextTransaction> ForStepAsync(DB db, int stepId)
    {
        var id = await db.ProjectMilestones.Where(s => s.ProjectMilestoneId == stepId)
            .Select(s => s.JobRequestId).SingleOrDefaultAsync();
        return await BeginAsync(db, id);
    }

    public static async Task<IDbContextTransaction> ForContractAsync(DB db, int contractId, CancellationToken token)
    {
        var id = await db.ProjectContracts.Where(c => c.ProjectContractId == contractId)
            .Select(c => c.JobRequestId).SingleOrDefaultAsync(token);
        return await BeginAsync(db, id, token);
    }
}
