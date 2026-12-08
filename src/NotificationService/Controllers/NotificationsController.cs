using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using NotificationService.Services;

namespace NotificationService.Controllers;

public class TestBroadcastRequest
{
    public int? DoctorId { get; set; }
    public string? AppointmentId { get; set; }
    public int? QueueNumber { get; set; }
    public string? Message { get; set; }
}

[ApiController]
[Route("api/[controller]")]
[Produces("application/json")]
public class NotificationsController : ControllerBase
{
    private readonly RabbitMqNotificationConsumer _consumer;
    private readonly SignalRNotificationDispatcher _dispatcher;

    public NotificationsController(
        RabbitMqNotificationConsumer consumer,
        SignalRNotificationDispatcher dispatcher)
    {
        _consumer = consumer;
        _dispatcher = dispatcher;
    }

    /// <summary>
    /// Kiểm tra trạng thái Notification Service và kết nối RabbitMQ Consumer.
    /// </summary>
    [HttpGet("health")]
    public IActionResult GetHealth()
    {
        return Ok(new
        {
            service = "NotificationService",
            signalRHub = "/hubs/queue-notification",
            rabbitMqConnected = _consumer.IsConnected,
            status = _consumer.IsConnected ? "Healthy" : "Degraded",
            timestamp = DateTime.UtcNow
        });
    }

    /// <summary>
    /// Gửi thông báo SignalR thử nghiệm tới nhóm phòng khám hoặc lịch hẹn để kiểm chứng kết nối realtime.
    /// </summary>
    [HttpPost("test-broadcast")]
    public async Task<IActionResult> TestBroadcast([FromBody] TestBroadcastRequest request)
    {
        var payload = JsonSerializer.Serialize(new
        {
            eventType = "TestBroadcast",
            timestamp = DateTime.UtcNow,
            data = new
            {
                doctorId = request.DoctorId,
                appointmentId = request.AppointmentId,
                queueNumber = request.QueueNumber,
                status = "Confirmed",
                message = request.Message ?? "Thông báo kiểm thử realtime SignalR"
            }
        });

        var result = await _dispatcher.DispatchAsync("queue.test.broadcast", payload);

        return Ok(new
        {
            success = true,
            sentToDoctorGroup = result.SentToDoctorGroup,
            sentToAppointmentGroup = result.SentToAppointmentGroup,
            doctorId = result.DoctorId,
            appointmentId = result.AppointmentId
        });
    }
}
