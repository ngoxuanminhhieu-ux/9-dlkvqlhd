using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Moq;
using NotificationService.Hubs;

namespace NotificationService.Tests;

public class QueueNotificationHubTests
{
    private readonly Mock<IGroupManager> _groupsMock;
    private readonly Mock<IHubCallerClients> _clientsMock;
    private readonly Mock<ISingleClientProxy> _callerProxyMock;
    private readonly Mock<HubCallerContext> _contextMock;
    private readonly QueueNotificationHub _hub;

    public QueueNotificationHubTests()
    {
        _groupsMock = new Mock<IGroupManager>();
        _clientsMock = new Mock<IHubCallerClients>();
        _callerProxyMock = new Mock<ISingleClientProxy>();
        _contextMock = new Mock<HubCallerContext>();

        _contextMock.Setup(c => c.ConnectionId).Returns("conn-123");
        _clientsMock.Setup(c => c.Caller).Returns(_callerProxyMock.Object);

        var loggerMock = new Mock<ILogger<QueueNotificationHub>>();
        _hub = new QueueNotificationHub(loggerMock.Object)
        {
            Groups = _groupsMock.Object,
            Clients = _clientsMock.Object,
            Context = _contextMock.Object
        };
    }

    [Fact]
    public async Task JoinDoctorQueueGroup_AddsConnectionToDoctorGroupAndNotifiesCaller()
    {
        // Act
        await _hub.JoinDoctorQueueGroup("5");

        // Assert
        _groupsMock.Verify(g => g.AddToGroupAsync("conn-123", "doctor-queue-5", default), Times.Once);
        _callerProxyMock.Verify(c => c.SendCoreAsync(
            "JoinedGroup",
            It.Is<object?[]>(args => args.Length == 1 && (string)args[0]! == "doctor-queue-5"),
            default), Times.Once);
    }

    [Fact]
    public async Task LeaveDoctorQueueGroup_RemovesConnectionFromDoctorGroup()
    {
        // Act
        await _hub.LeaveDoctorQueueGroup("5");

        // Assert
        _groupsMock.Verify(g => g.RemoveFromGroupAsync("conn-123", "doctor-queue-5", default), Times.Once);
        _callerProxyMock.Verify(c => c.SendCoreAsync(
            "LeftGroup",
            It.Is<object?[]>(args => args.Length == 1 && (string)args[0]! == "doctor-queue-5"),
            default), Times.Once);
    }

    [Fact]
    public async Task JoinAppointmentGroup_AddsConnectionToAppointmentGroup()
    {
        var apptId = Guid.NewGuid().ToString();

        // Act
        await _hub.JoinAppointmentGroup(apptId);

        // Assert
        _groupsMock.Verify(g => g.AddToGroupAsync("conn-123", $"appointment-{apptId}", default), Times.Once);
    }

    [Fact]
    public async Task LeaveAppointmentGroup_RemovesConnectionFromAppointmentGroup()
    {
        var apptId = Guid.NewGuid().ToString();

        // Act
        await _hub.LeaveAppointmentGroup(apptId);

        // Assert
        _groupsMock.Verify(g => g.RemoveFromGroupAsync("conn-123", $"appointment-{apptId}", default), Times.Once);
    }
}
