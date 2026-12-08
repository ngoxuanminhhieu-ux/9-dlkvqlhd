# BÁO CÁO TRIỂN KHAI TUẦN 6: NOTIFICATION SERVICE VÀ REALTIME SIGNALR
## Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi (Clinic Appointment & Queue Management)

**Mục tiêu tuần 6:** Xây dựng dịch vụ `NotificationService` độc lập sử dụng ASP.NET Core SignalR để nhận các sự kiện từ RabbitMQ và phát thông báo tiến độ hàng đợi theo thời gian thực tới đúng nhóm Client liên quan (Màn hình Bác sĩ & Bệnh nhân).

---

## 1. Luồng phân phối thông báo Realtime

```
[ RabbitMQ: clinic.appointment.exchange ]
        |
        | (Bindings: 'queue.*', 'appointment.*')
        v
[ Queue: queue.notification.queue ]
        |
        v
[ RabbitMqNotificationConsumer (BackgroundService) ]
        | (BasicQos: prefetchCount = 10, AutomaticRecoveryEnabled = true)
        v
[ SignalRNotificationDispatcher ]
        |
        +---> Có doctorId?      ---> Group "doctor-queue-{doctorId}"
        |                            Event: "ReceiveQueueUpdate"
        |                            (Màn hình Bác sĩ & Bệnh nhân đang xem phòng khám)
        |
        +---> Có appointmentId? ---> Group "appointment-{appointmentId}"
                                     Event: "ReceiveAppointmentStatus"
                                     (Phiếu khám điện tử của đúng Bệnh nhân)
```

---

## 2. Thiết kế SignalR Hub & API Chẩn đoán

### 2.1. `QueueNotificationHub` (`/hubs/queue-notification`)
Quản lý kết nối WebSocket/SignalR theo các nhóm (Groups) để tránh gửi nhầm thông báo sang phòng khám khác:
- `JoinDoctorQueueGroup(string doctorId)`: Tham gia nhóm `doctor-queue-{doctorId}`.
- `LeaveDoctorQueueGroup(string doctorId)`: Rời nhóm khi người dùng chuyển sang xem bác sĩ khác.
- `JoinAppointmentGroup(string appointmentId)`: Tham gia nhóm `appointment-{appointmentId}` để nhận số thứ tự riêng.
- `LeaveAppointmentGroup(string appointmentId)`: Rời nhóm theo dõi lịch hẹn.

### 2.2. Diagnostics & Test Endpoints (`NotificationsController`)
- **`GET /api/notifications/health`**: Kiểm tra trạng thái sống của `NotificationService` và kết nối RabbitMQ Consumer (`Healthy` / `Degraded`).
- **`POST /api/notifications/test-broadcast`**: Cho phép gửi thử nghiệm thông báo SignalR tới một `doctorId` hoặc `appointmentId` cụ thể từ Swagger/Postman để kiểm chứng giao diện Realtime.

---

## 3. Kết quả kiểm thử Unit Tests (`tests/NotificationService.Tests`)

- `QueueNotificationHubTests`:
  - `JoinDoctorQueueGroup_AddsConnectionToDoctorGroupAndNotifiesCaller`: **PASSED**
  - `LeaveDoctorQueueGroup_RemovesConnectionFromDoctorGroup`: **PASSED**
  - `JoinAppointmentGroup_AddsConnectionToAppointmentGroup`: **PASSED**
  - `LeaveAppointmentGroup_RemovesConnectionFromAppointmentGroup`: **PASSED**
- `SignalRNotificationDispatcherTests`:
  - `DispatchAsync_QueueNumberAssignedEvent_BroadcastsToBothDoctorAndAppointmentGroups`: **PASSED**
  - `DispatchAsync_QueueServingChangedEvent_BroadcastsToDoctorGroupOnly`: **PASSED**
  - `DispatchAsync_EmptyPayload_ThrowsInvalidDataException`: **PASSED**
