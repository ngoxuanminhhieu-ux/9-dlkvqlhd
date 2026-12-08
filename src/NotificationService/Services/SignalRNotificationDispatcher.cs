using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using NotificationService.Hubs;

namespace NotificationService.Services;

public class DispatchResult
{
    public int? DoctorId { get; init; }
    public string? AppointmentId { get; init; }
    public bool SentToDoctorGroup { get; init; }
    public bool SentToAppointmentGroup { get; init; }
}

public class SignalRNotificationDispatcher
{
    private readonly IHubContext<QueueNotificationHub> _hubContext;
    private readonly ILogger<SignalRNotificationDispatcher> _logger;

    public SignalRNotificationDispatcher(
        IHubContext<QueueNotificationHub> hubContext,
        ILogger<SignalRNotificationDispatcher> logger)
    {
        _hubContext = hubContext;
        _logger = logger;
    }

    public async Task<DispatchResult> DispatchAsync(
        string routingKey,
        string rawMessage,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            throw new InvalidDataException("Notification message payload không được rỗng.");
        }

        using var doc = JsonDocument.Parse(rawMessage);
        var root = doc.RootElement;

        int? doctorId = null;
        string? appointmentId = null;

        if (root.TryGetProperty("data", out var dataElement) && dataElement.ValueKind == JsonValueKind.Object)
        {
            if (dataElement.TryGetProperty("doctorId", out var docIdProp))
            {
                if (docIdProp.ValueKind == JsonValueKind.Number && docIdProp.TryGetInt32(out var parsedId))
                {
                    doctorId = parsedId;
                }
                else if (docIdProp.ValueKind == JsonValueKind.String && int.TryParse(docIdProp.GetString(), out var strId))
                {
                    doctorId = strId;
                }
            }

            if (dataElement.TryGetProperty("appointmentId", out var apptIdProp) &&
                apptIdProp.ValueKind == JsonValueKind.String)
            {
                appointmentId = apptIdProp.GetString();
            }
        }

        bool sentToDoctor = false;
        bool sentToAppointment = false;

        // 1. Nếu có doctorId: Gửi cập nhật realtime cho màn hình phòng khám và tất cả bệnh nhân đang chờ bác sĩ đó
        if (doctorId.HasValue)
        {
            var groupName = $"doctor-queue-{doctorId.Value}";
            await _hubContext.Clients.Group(groupName).SendAsync("ReceiveQueueUpdate", new
            {
                routingKey,
                rawMessage,
                timestamp = DateTime.UtcNow
            }, cancellationToken);

            sentToDoctor = true;
            _logger.LogInformation("<<< Đã đẩy thông báo Realtime cho Nhóm Bác sĩ '{GroupName}'", groupName);
        }

        // 2. Nếu có appointmentId: Gửi cập nhật realtime cho đúng bệnh nhân đang theo dõi lịch hẹn đó
        if (!string.IsNullOrWhiteSpace(appointmentId))
        {
            var apptGroup = $"appointment-{appointmentId}";
            await _hubContext.Clients.Group(apptGroup).SendAsync("ReceiveAppointmentStatus", new
            {
                routingKey,
                rawMessage,
                timestamp = DateTime.UtcNow
            }, cancellationToken);

            sentToAppointment = true;
            _logger.LogInformation("<<< Đã đẩy thông báo Realtime cho Bệnh nhân '{Group}'", apptGroup);
        }

        return new DispatchResult
        {
            DoctorId = doctorId,
            AppointmentId = appointmentId,
            SentToDoctorGroup = sentToDoctor,
            SentToAppointmentGroup = sentToAppointment
        };
    }
}
