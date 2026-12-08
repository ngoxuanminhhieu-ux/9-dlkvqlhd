using System.Text.Json;
using Microsoft.Extensions.Logging;
using Moq;
using QueueWorker.Services;
using Shared.Contracts;
using Shared.Enums;

namespace QueueWorker.Tests;

public class QueueMessageProcessorTests
{
    private readonly Mock<IQueueAssignmentService> _assignmentMock;
    private readonly Mock<IQueueEventPublisher> _publisherMock;
    private readonly Mock<ILogger<QueueMessageProcessor>> _loggerMock;
    private readonly QueueMessageProcessor _processor;

    public QueueMessageProcessorTests()
    {
        _assignmentMock = new Mock<IQueueAssignmentService>();
        _publisherMock = new Mock<IQueueEventPublisher>();
        _loggerMock = new Mock<ILogger<QueueMessageProcessor>>();
        _processor = new QueueMessageProcessor(_assignmentMock.Object, _loggerMock.Object);
    }

    [Fact]
    public async Task ProcessMessageAsync_ValidEvent_AssignsQueueNumberAndPublishesEvent()
    {
        // Arrange
        var apptId = Guid.NewGuid();
        var ev = new AppointmentRequestedEvent
        {
            CorrelationId = apptId,
            Data = new AppointmentRequestedData
            {
                AppointmentId = apptId,
                PatientId = 10,
                PatientName = "Nguyễn Văn An",
                Phone = "0901234567",
                DoctorId = 2,
                DoctorName = "BS. Trần Thị Bình",
                RoomNumber = "P.202",
                TimeSlotId = 5
            }
        };

        var json = JsonSerializer.Serialize(ev);
        _assignmentMock
            .Setup(s => s.AssignQueueNumberAsync(It.IsAny<AppointmentRequestedData>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(QueueAssignmentResult.Assigned(7));

        // Act
        var result = await _processor.ProcessMessageAsync(json, _publisherMock.Object);

        // Assert
        Assert.True(result.Success);
        Assert.False(result.AlreadyAssigned);
        Assert.Equal(7, result.QueueNumber);

        _publisherMock.Verify(p => p.PublishQueueNumberAssigned(It.Is<QueueNumberAssignedEvent>(e =>
            e.CorrelationId == apptId &&
            e.Data.AppointmentId == apptId &&
            e.Data.DoctorId == 2 &&
            e.Data.QueueNumber == 7 &&
            e.Data.Status == AppointmentStatus.Confirmed
        )), Times.Once);
    }

    [Fact]
    public async Task ProcessMessageAsync_DuplicateDelivery_IsIdempotentAndDoesNotRepublish()
    {
        // Arrange
        var apptId = Guid.NewGuid();
        var ev = new AppointmentRequestedEvent
        {
            CorrelationId = apptId,
            Data = new AppointmentRequestedData
            {
                AppointmentId = apptId,
                PatientId = 10,
                PatientName = "Nguyễn Văn An",
                DoctorId = 2
            }
        };

        var json = JsonSerializer.Serialize(ev);
        _assignmentMock
            .Setup(s => s.AssignQueueNumberAsync(It.IsAny<AppointmentRequestedData>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(QueueAssignmentResult.Idempotent(7));

        // Act
        var result = await _processor.ProcessMessageAsync(json, _publisherMock.Object);

        // Assert
        Assert.True(result.Success);
        Assert.True(result.AlreadyAssigned);
        Assert.Equal(7, result.QueueNumber);
        _publisherMock.Verify(p => p.PublishQueueNumberAssigned(It.IsAny<QueueNumberAssignedEvent>()), Times.Never);
    }

    [Fact]
    public async Task ProcessMessageAsync_CancelledAppointment_SkipsAssignmentAndDoesNotPublish()
    {
        // Arrange
        var apptId = Guid.NewGuid();
        var ev = new AppointmentRequestedEvent
        {
            CorrelationId = apptId,
            Data = new AppointmentRequestedData
            {
                AppointmentId = apptId,
                DoctorId = 1,
                PatientName = "Lê Văn Cường"
            }
        };

        var json = JsonSerializer.Serialize(ev);
        _assignmentMock
            .Setup(s => s.AssignQueueNumberAsync(It.IsAny<AppointmentRequestedData>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(QueueAssignmentResult.Skip("Lịch hẹn đã bị hủy"));

        // Act
        var result = await _processor.ProcessMessageAsync(json, _publisherMock.Object);

        // Assert
        Assert.True(result.Skipped);
        _publisherMock.Verify(p => p.PublishQueueNumberAssigned(It.IsAny<QueueNumberAssignedEvent>()), Times.Never);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{invalid-json")]
    public async Task ProcessMessageAsync_MalformedOrEmptyJson_ThrowsInvalidDataExceptionForDlq(string rawPayload)
    {
        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _processor.ProcessMessageAsync(rawPayload, _publisherMock.Object));
    }

    [Fact]
    public async Task ProcessMessageAsync_MissingRequiredFields_ThrowsInvalidDataExceptionForDlq()
    {
        // Arrange: AppointmentId = Guid.Empty & DoctorId = 0
        var json = JsonSerializer.Serialize(new AppointmentRequestedEvent());

        // Act & Assert
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            _processor.ProcessMessageAsync(json, _publisherMock.Object));
    }
}
