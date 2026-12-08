using System.Text.Json;
using Shared.Contracts;
using Shared.Enums;

namespace QueueWorker.Services;

public interface IQueueEventPublisher
{
    void PublishQueueNumberAssigned(QueueNumberAssignedEvent ev);
}

public class QueueMessageProcessor
{
    private readonly IQueueAssignmentService _assignmentService;
    private readonly ILogger<QueueMessageProcessor> _logger;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public QueueMessageProcessor(
        IQueueAssignmentService assignmentService,
        ILogger<QueueMessageProcessor> logger)
    {
        _assignmentService = assignmentService;
        _logger = logger;
    }

    public async Task<QueueAssignmentResult> ProcessMessageAsync(
        string rawMessage,
        IQueueEventPublisher eventPublisher,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            throw new InvalidDataException("Message payload rỗng, không thể xử lý.");
        }

        AppointmentRequestedEvent? requestedEvent;
        try
        {
            requestedEvent = JsonSerializer.Deserialize<AppointmentRequestedEvent>(rawMessage, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("Payload JSON không đúng định dạng AppointmentRequestedEvent.", ex);
        }

        if (requestedEvent?.Data == null ||
            requestedEvent.Data.AppointmentId == Guid.Empty ||
            requestedEvent.Data.DoctorId <= 0)
        {
            throw new InvalidDataException("Thiếu thông tin bắt buộc (AppointmentId hoặc DoctorId) trong AppointmentRequestedEvent.");
        }

        var data = requestedEvent.Data;
        _logger.LogInformation(
            "[QUEUE WORKER] Đang xử lý cấp số cho Bệnh nhân '{Patient}' khám tại {Room} ({Doctor})...",
            data.PatientName, data.RoomNumber, data.DoctorName);

        var result = await _assignmentService.AssignQueueNumberAsync(data, cancellationToken);

        if (result.Skipped)
        {
            _logger.LogWarning("[QUEUE WORKER] Bỏ qua lịch hẹn {ApptId}: {Reason}", data.AppointmentId, result.Reason);
            return result;
        }

        if (result.AlreadyAssigned)
        {
            _logger.LogInformation("[QUEUE WORKER] Phát hiện message trùng lặp cho lịch hẹn {ApptId} (Số #{Num:D2}). Không cấp lại.",
                data.AppointmentId, result.QueueNumber);
            return result;
        }

        var assignedNumber = result.QueueNumber!.Value;
        _logger.LogInformation(
            ">>> [CẤP SỐ THÀNH CÔNG] Lịch hẹn {ApptId} được cấp SỐ THỨ TỰ #{Num:D2} (Phòng: {Room})",
            data.AppointmentId, assignedNumber, data.RoomNumber);

        eventPublisher.PublishQueueNumberAssigned(new QueueNumberAssignedEvent
        {
            CorrelationId = data.AppointmentId,
            Data = new QueueNumberAssignedData
            {
                AppointmentId = data.AppointmentId,
                PatientId = data.PatientId,
                PatientName = data.PatientName,
                DoctorId = data.DoctorId,
                DoctorName = data.DoctorName,
                RoomNumber = data.RoomNumber,
                QueueNumber = assignedNumber,
                Status = AppointmentStatus.Confirmed,
                Message = $"Bạn đã được cấp số thứ tự #{assignedNumber:D2} khám tại {data.RoomNumber} ({data.DoctorName})",
                AssignedAt = DateTime.UtcNow
            }
        });

        return result;
    }
}
