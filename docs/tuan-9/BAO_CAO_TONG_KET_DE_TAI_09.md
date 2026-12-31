# BÁO CÁO TỔNG KẾT DỰ ÁN MÔN HỌC PHÁT TRIỂN ỨNG DỤNG PHÂN TÁN
## Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi (Clinic Appointment & Queue Management System)

- **Sinh viên thực hiện:** Ngô Xuân Minh Hiếu
- **Mã sinh viên:** DTC245200268
- **Repository GitHub:** `https://github.com/ngoxuanminhhieu-ux/9-dlkvqlhd`

---

## 1. Tổng quan bài toán & Kiến trúc hệ thống

Hệ thống giải quyết bài toán đăng ký khám bệnh và điều phối hàng đợi tại phòng khám/bệnh viện theo kiến trúc **Microservices / Event-Driven Architecture**:

```
Patient Client --------> Appointment API --------> PostgreSQL Database
(:3000)                  (:5001)                   (:5432)
                             |
                             v (Publish: appointment.requested)
                        RabbitMQ Topic Exchange ('clinic.appointment.exchange')
                             |
                             v (Consume: queue.process.queue)
                        Queue Worker ------------> PostgreSQL Database
                        (Background)               (Advisory Lock + STT)
                             |
                             v (Publish: queue.number.assigned / queue.serving.changed)
                    Notification Service --------> SignalR WebSocket --------> Client
                        (:5003)                    (Groups)                    (Patient & Doctor)
```

---

## 2. Các kỹ thuật Ứng dụng Phân tán đã thể hiện

1. **Giao tiếp đồng bộ (Synchronous REST API):**
   - `AppointmentApi` cung cấp các endpoint chuẩn REST: `GET /api/doctors`, `GET /api/doctors/{id}/slots`, `POST /api/appointments`, `DELETE /api/appointments/{id}`, `GET /api/appointments/{id}`, `GET /api/queues/{doctorId}` và các API điều phối lượt khám.
2. **Giao tiếp bất đồng bộ (Asynchronous Messaging với RabbitMQ):**
   - Tách rời khâu tiếp nhận đặt lịch (`AppointmentApi`) và khâu sinh số thứ tự (`QueueWorker`) thông qua Topic Exchange `clinic.appointment.exchange`.
   - Cấu hình **Message Durability** (`durable: true`, `delivery_mode: 2`), **Publisher Confirms** và **Polly Retry Exponential Backoff**.
3. **Chống tranh chấp & Tính lũy đẳng (Concurrency & Idempotency):**
   - `QueueWorker` sử dụng khóa tư vấn mức giao dịch PostgreSQL (`pg_advisory_xact_lock(doctorId)`) để đảm bảo số thứ tự tăng dần duy nhất theo từng bác sĩ trong ngày.
   - Kiểm tra trạng thái hiện tại (`FOR UPDATE`) để bỏ qua message trùng lặp (idempotent) hoặc lịch hẹn đã hủy (`Cancelled`).
4. **Xử lý lỗi & Dead Letter Queue (DLQ):**
   - Thiết lập `clinic.appointment.dlx` và `queue.dlq`. Khi nhận Poison Message hoặc lỗi cấu trúc, Worker gọi `BasicNack(requeue: false)` để chuyển hướng an toàn sang `queue.dlq`.
5. **Truyền thông thời gian thực (Realtime SignalR):**
   - `NotificationService` phân nhóm kết nối theo `doctor-queue-{doctorId}` và `appointment-{appointmentId}`, đẩy sự kiện tức thời tới trình duyệt bệnh nhân và màn hình bác sĩ.
6. **Containerization (Docker & Docker Compose):**
   - Đóng gói đầy đủ 6 container (`postgres`, `rabbitmq`, `appointment-api`, `queue-worker`, `notification-service`, `client-web`) trong `docker-compose.yml` với `healthcheck` và `depends_on`.

---

## 3. Tổng hợp kết quả kiểm thử

- **Unit Tests (`dotnet test ClinicAppointmentSystem.sln`):** **37/37 tests Passed (0 Failed)**:
  - `AppointmentApi.Tests`: 23/23 Passed
  - `QueueWorker.Tests`: 7/7 Passed
  - `NotificationService.Tests`: 7/7 Passed
- **API Testing:** Collection Postman `postman/ClinicQueue_API_Collection.json` kiểm thử toàn bộ 16 kịch bản API & RabbitMQ Diagnostics.
- **Load & Resilience Script:** `scripts/load-test-week8.ps1` kiểm thử đặt lịch đồng thời và Poison Message $\to$ DLQ.

---

## 4. Hướng dẫn triển khai nhanh bằng Docker Compose

```bash
docker compose up -d --build
```
- **Giao diện Bệnh nhân:** `http://localhost:3000/index.html`
- **Giao diện Bác sĩ:** `http://localhost:3000/doctor.html`
- **Swagger Appointment API:** `http://localhost:5001`
- **Swagger Notification Service:** `http://localhost:5003/swagger`
- **RabbitMQ Management UI:** `http://localhost:15672` (`guest` / `guest`)
