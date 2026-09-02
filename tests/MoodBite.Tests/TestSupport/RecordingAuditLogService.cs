using MoodBite.Services;

namespace MoodBite.Tests.TestSupport;

internal sealed class RecordingAuditLogService : IAuditLogService
{
    public List<RecordedAuditEntry> Entries { get; } = new();

    public Task LogAsync(
        string action,
        string targetEntityType,
        string? targetEntityId = null,
        int? clinicId = null,
        string? targetUserId = null,
        string? summary = null,
        object? metadata = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Entries.Add(new RecordedAuditEntry(
            action,
            targetEntityType,
            targetEntityId,
            clinicId,
            targetUserId,
            summary,
            metadata));
        return Task.CompletedTask;
    }
}

internal sealed record RecordedAuditEntry(
    string Action,
    string TargetEntityType,
    string? TargetEntityId,
    int? ClinicId,
    string? TargetUserId,
    string? Summary,
    object? Metadata);
