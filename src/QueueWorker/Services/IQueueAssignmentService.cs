using Shared.Contracts;

namespace QueueWorker.Services;

public class QueueAssignmentResult
{
    public bool Success { get; init; }
    public bool AlreadyAssigned { get; init; }
    public bool Skipped { get; init; }
    public int? QueueNumber { get; init; }
    public string? Reason { get; init; }

    public static QueueAssignmentResult Assigned(int queueNumber) => new()
    {
        Success = true,
        QueueNumber = queueNumber
    };

    public static QueueAssignmentResult Idempotent(int queueNumber) => new()
    {
        Success = true,
        AlreadyAssigned = true,
        QueueNumber = queueNumber,
        Reason = "Lịch hẹn đã được cấp số thứ tự trước đó (Idempotent)."
    };

    public static QueueAssignmentResult Skip(string reason) => new()
    {
        Success = true,
        Skipped = true,
        Reason = reason
    };
}

public interface IQueueAssignmentService
{
    Task<QueueAssignmentResult> AssignQueueNumberAsync(
        AppointmentRequestedData data,
        CancellationToken cancellationToken = default);
}
