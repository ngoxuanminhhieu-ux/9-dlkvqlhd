using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Moq;
using NotificationService.Hubs;
using NotificationService.Services;

namespace NotificationService.Tests;

public class SignalRNotificationDispatcherTests
{
    private readonly Mock<IHubContext<QueueNotificationHub>> _hubContextMock;
    private readonly Mock<IHubClients> _hubClientsMock;
    private readonly Mock<IClientProxy> _doctorGroupProxyMock;
    private readonly Mock<IClientProxy> _appointmentGroupProxyMock;
    private readonly SignalRNotificationDispatcher _dispatcher;

    public SignalRNotificationDispatcherTests()
    {
        _hubContextMock = new Mock<IHubContext<QueueNotificationHub>>();
        _hubClientsMock = new Mock<IHubClients>();
        _doctorGroupProxyMock = new Mock<IClientProxy>();
        _appointmentGroupProxyMock = new Mock<IClientProxy>();

        _hubContextMock.Setup(h => h.Clients).Returns(_hubClientsMock.Object);
        _hubClientsMock.Setup(c => c.Group(It.Is<string>(s => s.StartsWith("doctor-queue-"))))
                       .Returns(_doctorGroupProxyMock.Object);
        _hubClientsMock.Setup(c => c.Group(It.Is<string>(s => s.StartsWith("appointment-"))))
                       .Returns(_appointmentGroupProxyMock.Object);

        var loggerMock = new Mock<ILogger<SignalRNotificationDispatcher>>();
        _dispatcher = new SignalRNotificationDispatcher(_hubContextMock.Object, loggerMock.Object);
    }

    [Fact]
    public async Task DispatchAsync_QueueNumberAssignedEvent_BroadcastsToBothDoctorAndAppointmentGroups()
    {
        // Arrange
        var apptId = Guid.NewGuid().ToString();
        var payload = JsonSerializer.Serialize(new
        {
            eventType = "QueueNumberAssignedEvent",
            data = new
            {
                doctorId = 3,
                appointmentId = apptId,
                queueNumber = 12,
                status = "Confirmed"
            }
        });

        // Act
        var result = await _dispatcher.DispatchAsync("queue.number.assigned", payload);

        // Assert
        Assert.Equal(3, result.DoctorId);
        Assert.Equal(apptId, result.AppointmentId);
        Assert.True(result.SentToDoctorGroup);
        Assert.True(result.SentToAppointmentGroup);

        _hubClientsMock.Verify(c => c.Group("doctor-queue-3"), Times.Once);
        _doctorGroupProxyMock.Verify(p => p.SendCoreAsync(
            "ReceiveQueueUpdate",
            It.Is<object?[]>(args => args.Length == 1),
            It.IsAny<CancellationToken>()), Times.Once);

        _hubClientsMock.Verify(c => c.Group($"appointment-{apptId}"), Times.Once);
        _appointmentGroupProxyMock.Verify(p => p.SendCoreAsync(
            "ReceiveAppointmentStatus",
            It.Is<object?[]>(args => args.Length == 1),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DispatchAsync_QueueServingChangedEvent_BroadcastsToDoctorGroupOnly()
    {
        // Arrange
        var payload = JsonSerializer.Serialize(new
        {
            eventType = "QueueServingChangedEvent",
            data = new
            {
                doctorId = 1,
                currentServingNumber = 4,
                action = "CallNext"
            }
        });

        // Act
        var result = await _dispatcher.DispatchAsync("queue.serving.changed", payload);

        // Assert
        Assert.Equal(1, result.DoctorId);
        Assert.Null(result.AppointmentId);
        Assert.True(result.SentToDoctorGroup);
        Assert.False(result.SentToAppointmentGroup);

        _doctorGroupProxyMock.Verify(p => p.SendCoreAsync(
            "ReceiveQueueUpdate",
            It.IsAny<object?[]>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task DispatchAsync_EmptyPayload_ThrowsInvalidDataException()
    {
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _dispatcher.DispatchAsync("queue.number.assigned", "   "));
    }
}
