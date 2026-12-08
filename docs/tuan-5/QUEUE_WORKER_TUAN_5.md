# BÁO CÁO TRIỂN KHAI TUẦN 5: XÂY DỰNG QUEUE WORKER VÀ CƠ CHẾ CẤP SỐ TỰ ĐỘNG
## Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi (Clinic Appointment & Queue Management)

**Mục tiêu tuần 5:** Xây dựng dịch vụ nền `QueueWorker` hoạt động độc lập, lắng nghe hàng đợi `queue.process.queue` từ RabbitMQ, sinh số thứ tự khám tự động không trùng lặp, cập nhật trạng thái lịch hẹn, ghi log kiểm toán và xử lý lỗi an toàn qua Dead Letter Queue (DLQ).

---

## 1. Kiến trúc xử lý bên trong Queue Worker

```
[ RabbitMQ: queue.process.queue ]
        |
        | (BasicQos: prefetchCount = 1, Manual Ack)
        v
[ Worker (BackgroundService) ]
        |
        v
[ QueueMessageProcessor ] ---> (Payload lỗi / thiếu ID) ---> [ BasicNack(requeue: false) ] ---> [ clinic.appointment.dlx -> queue.dlq ]
        |
        v (Payload hợp lệ)
[ PostgresQueueAssignmentService ]
        |-- 1. BeginTransactionAsync
        |-- 2. SELECT pg_advisory_xact_lock(doctorId)  <-- Tránh tranh chấp số giữa các worker
        |-- 3. SELECT queue_number, status FOR UPDATE <-- Kiểm tra Idempotency
        |       |-- Nếu Cancelled -> Skip
        |       |-- Nếu đã có queue_number -> Idempotent (không cấp lại)
        |-- 4. SELECT COALESCE(MAX(queue_number), 0) + 1 theo bác sĩ trong ngày
        |-- 5. UPDATE appointments SET queue_number, status = 'Confirmed'
        |-- 6. INSERT INTO queue_logs ('Pending' -> 'Confirmed')
        |-- 7. CommitAsync
        v
[ Publish QueueNumberAssignedEvent ] ---> [ RabbitMQ: clinic.appointment.exchange (routingKey: 'queue.number.assigned') ]
        |
        v
[ BasicAck ]
```

---

## 2. Các cơ chế đảm bảo độ tin cậy đã triển khai

### 2.1. Chống tranh chấp số thứ tự (Concurrency Control)
- Sử dụng **PostgreSQL Transaction-level Advisory Lock** (`pg_advisory_xact_lock(@doctorId)`): Ngay cả khi chạy nhiều instance `QueueWorker` song song, các yêu cầu cấp số cho cùng một bác sĩ sẽ được tuần tự hóa an toàn ở mức CSDL, đảm bảo số thứ tự tăng dần (`1, 2, 3...`) và không bao giờ trùng lặp.

### 2.2. Tính lũy đẳng (Idempotency)
- Trước khi cấp số, `PostgresQueueAssignmentService` kiểm tra `queue_number` và `status` hiện tại của bản ghi `appointments`:
  - Nếu đã có `queue_number` (do message bị gửi lại khi mạng chập chờn) $\to$ Trả về `AlreadyAssigned`, không cấp lại số mới, không ghi trùng `queue_logs` và không bắn trùng sự kiện.
  - Nếu lịch hẹn đã bị bệnh nhân hủy (`Cancelled`) $\to$ Bỏ qua (`Skipped`), vẫn `BasicAck` để giải phóng hàng đợi.

### 2.3. Điều tiết lưu lượng và Xử lý lỗi (Backpressure & DLQ)
- Thiết lập `BasicQos(prefetchSize: 0, prefetchCount: 1, global: false)` để Worker chỉ nhận 1 message tại một thời điểm và chỉ nhận tiếp sau khi đã `BasicAck`.
- Khi gặp payload JSON sai định dạng hoặc thiếu `AppointmentId` / `DoctorId`, `QueueMessageProcessor` ném `InvalidDataException`, `Worker` thực hiện `BasicNack(requeue: false)` để đẩy message lỗi sang `clinic.appointment.dlx` $\to$ `queue.dlq`.

---

## 3. Kết quả kiểm thử Unit Tests (`tests/QueueWorker.Tests`)

- `ProcessMessageAsync_ValidEvent_AssignsQueueNumberAndPublishesEvent`: **PASSED**
- `ProcessMessageAsync_DuplicateDelivery_IsIdempotentAndDoesNotRepublish`: **PASSED**
- `ProcessMessageAsync_CancelledAppointment_SkipsAssignmentAndDoesNotPublish`: **PASSED**
- `ProcessMessageAsync_MalformedOrEmptyJson_ThrowsInvalidDataExceptionForDlq` (3 cases): **PASSED**
- `ProcessMessageAsync_MissingRequiredFields_ThrowsInvalidDataExceptionForDlq`: **PASSED**
