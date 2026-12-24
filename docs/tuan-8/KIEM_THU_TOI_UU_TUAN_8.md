# BÁO CÁO TRIỂN KHAI TUẦN 8: XỬ LÝ NGOẠI LỆ, GIÁM SÁT, TỐI ƯU & KIỂM THỬ TẢI
## Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi (Clinic Appointment & Queue Management)

**Mục tiêu tuần 8:** Nâng cao tính kiên cố (Resilience) của hệ thống phân tán, tối ưu truy vấn CSDL qua hệ thống Index, bổ sung Health Checks & kịch bản kiểm thử Dead Letter Queue (DLQ), mở rộng bộ Unit Tests và xây dựng script kiểm thử chịu tải.

---

## 1. Tối ưu hóa Cơ sở dữ liệu (PostgreSQL Indexes)

Đã bổ sung và tối ưu bộ chỉ mục tại [init.sql](file:///d:/PTUDPT-DA/database/init.sql) cho các truy vấn tần suất cao:
- `idx_appointments_doctor_status ON appointments(doctor_id, status)`: Tăng tốc truy vấn hàng đợi phòng khám (`GET /api/queues/{doctorId}`).
- `idx_appointments_queue_number ON appointments(doctor_id, queue_number)`: Tăng tốc sắp xếp thứ tự bệnh nhân đang chờ.
- `idx_appointments_doctor_created_queue ON appointments(doctor_id, created_at, queue_number)`: Tối ưu trực tiếp câu lệnh `SELECT COALESCE(MAX(queue_number), 0) + 1` của `QueueWorker`.
- `idx_time_slots_doctor_date ON time_slots(doctor_id, slot_date)`: Tăng tốc tra cứu khung giờ còn chỗ (`GET /api/doctors/{id}/slots`).
- `idx_queue_logs_doctor_id ON queue_logs(doctor_id)` và `idx_queue_logs_appointment_id ON queue_logs(appointment_id)`: Tối ưu truy vấn lịch sử kiểm toán timeline (`GET /api/appointments/{id}`).

---

## 2. Giám sát Hệ thống & Kiểm thử Dead Letter Queue (DLQ)

### 2.1. Endpoint Giám sát Tổng thể (`GET /health`)
- Bổ sung `GET /health` tại `AppointmentApi` kiểm tra đồng thời kết nối PostgreSQL (`CanConnectAsync()`) và RabbitMQ (`IRabbitMqPersistentConnection.IsConnected`), trả về trạng thái `Healthy` hoặc `Degraded`.
- Kết hợp cùng `GET /api/notifications/health` của `NotificationService` và `GET /api/rabbitmq/health`.

### 2.2. Kịch bản kiểm thử Poison Message $\to$ Dead Letter Queue
- Bổ sung endpoint **`POST /api/rabbitmq/test-dlq`** tại `RabbitMqDiagnosticsController`:
  1. Gửi chủ động một Poison Message thiếu `AppointmentId` và `DoctorId` vào routing key `appointment.requested`.
  2. `QueueWorker` nhận message, `QueueMessageProcessor` phát hiện dữ liệu không hợp lệ và ném `InvalidDataException`.
  3. `Worker` bắt ngoại lệ, không bị crash, thực hiện `BasicNack(requeue: false)`.
  4. RabbitMQ tự động điều hướng message sang Dead Letter Exchange `clinic.appointment.dlx` $\to$ lưu an toàn trong `queue.dlq`.

### 2.3. Khả năng chịu lỗi & tự phục hồi (Fault Tolerance)
- **Appointment API:** Sử dụng `RabbitMqPersistentConnection` với Polly Retry Exponential Backoff và `Publisher Confirms`.
- **Queue Worker & Notification Service:** Cấu hình `AutomaticRecoveryEnabled = true` (`NetworkRecoveryInterval = 5s`) kèm vòng lặp retry khởi tạo kết nối nếu broker khởi động chậm hoặc mất kết nối tạm thời.

---

## 3. Kết quả Kiểm thử Tự động (37/37 Unit Tests Passed)

| Test Suite | Số lượng | Kết quả | Nội dung mở rộng Tuần 8 |
|---|---|---|---|
| **`AppointmentApi.Tests`** | 23 tests | **100% Passed** | Bổ sung test đặt lịch chạm trần công suất slot (`MaxCapacity`), từ chối hủy lịch đã `Completed`, kiểm thử endpoint `test-dlq` (200 & 503). |
| **`QueueWorker.Tests`** | 7 tests | **100% Passed** | Kiểm thử idempotency, skip lịch hủy, và ném `InvalidDataException` chuyển DLQ. |
| **`NotificationService.Tests`** | 7 tests | **100% Passed** | Kiểm thử SignalR Hub Join/Leave Groups và Dispatcher. |
| **TỔNG CỘNG** | **37 tests** | **37 Passed / 0 Failed** | Lệnh chạy: `dotnet test ClinicAppointmentSystem.sln` |

---

## 4. Script Kiểm thử Chịu tải Đồng thời (`scripts/load-test-week8.ps1`)

Chạy script PowerShell khi hệ thống đang hoạt động để kiểm chứng đồng thời Health Check, đặt lịch song song (`Start-Job`) và luồng DLQ:
```powershell
.\scripts\load-test-week8.ps1 -ConcurrentRequests 5
```
