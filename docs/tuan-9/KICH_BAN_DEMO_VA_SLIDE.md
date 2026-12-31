# KỊCH BẢN DEMO NGHIỆM THU & ĐỀ CƯƠNG SLIDE THUYẾT TRÌNH (TUẦN 9)
## Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi

---

## PHẦN A: ĐỀ CƯƠNG SLIDE THUYẾT TRÌNH (10 SLIDES)

1. **Slide 1 – Trang bìa:** Tên đề tài 09, Môn học Phát triển Ứng dụng Phân tán, Sinh viên Ngô Xuân Minh Hiếu (DTC245200268).
2. **Slide 2 – Bài toán & Mục tiêu:** Vấn đề xếp hàng tại phòng khám, mục tiêu xử lý cấp số bất đồng bộ và cập nhật lượt khám realtime.
3. **Slide 3 – Kiến trúc phân tán tổng quan:** Sơ đồ Client $\to$ Appointment API $\to$ RabbitMQ $\to$ Queue Worker $\to$ Notification Service (SignalR) $\to$ Client.
4. **Slide 4 – Thiết kế CSDL (ERD & Indexes):** 5 bảng (`doctors`, `time_slots`, `patients`, `appointments`, `queue_logs`) và tối ưu Index.
5. **Slide 5 – Thiết kế RabbitMQ Topology:** Topic Exchange `clinic.appointment.exchange`, `queue.process.queue`, `queue.notification.queue`, DLX & `queue.dlq`.
6. **Slide 6 – Cơ chế cấp số thứ tự & Độ tin cậy:** Transaction + `pg_advisory_xact_lock`, Idempotency, Publisher Confirms, Polly Retry.
7. **Slide 7 – Realtime SignalR Hub:** Cơ chế phân nhóm `doctor-queue-{id}` và `appointment-{id}`.
8. **Slide 8 – Giao diện người dùng:** Màn hình Bệnh nhân (`index.html`) và Màn hình Phòng khám Bác sĩ (`doctor.html`).
9. **Slide 9 – Kiểm thử & Đóng gói Docker:** 37/37 xUnit tests Passed, Postman Collection, Docker Compose 6 containers.
10. **Slide 10 – Demo trực tiếp & Q&A.**

---

## PHẦN B: KỊCH BẢN DEMO TRỰC TIẾP (5 BƯỚC)

### Bước 1: Khởi động hệ thống bằng Docker Compose
```bash
docker compose up -d --build
docker compose ps
```
Kiểm tra `GET http://localhost:5001/health` trả về `Healthy` (PostgreSQL Connected, RabbitMQ Connected).

### Bước 2: Mở song song 2 màn hình giao diện
- **Tab 1:** `http://localhost:3000/index.html` (Bệnh nhân)
- **Tab 2:** `http://localhost:3000/doctor.html` (Bác sĩ)
- **Tab 3:** `http://localhost:15672` (RabbitMQ Web Management)

### Bước 3: Đặt lịch khám & Quan sát cấp số bất đồng bộ
- Trên **Tab 1**, chọn Bác sĩ `BS. CKII Nguyễn Văn Hùng`, chọn khung giờ `08:00 - 09:00`, bấm **Xác Nhận Đặt Lịch & Cấp Số Thứ Tự**.
- Quan sát: Phiếu khám hiển thị `Pending` $\to$ sau ~1 giây tự động nhảy sang số `#01` (`Confirmed`), đồng thời **Tab 2** tự động hiện bệnh nhân trong danh sách chờ mà không cần reload.

### Bước 4: Bác sĩ gọi số & Đồng bộ Realtime
- Trên **Tab 2**, bác sĩ bấm **GỌI LƯỢT TIẾP THEO**.
- Quan sát: Số lớn trên **Tab 2** và trạng thái trên **Tab 1** đồng thời chuyển sang `#01` (`Serving`), kèm Toast thông báo mời vào phòng khám và nhật ký SignalR trên màn hình Bác sĩ.

### Bước 5: Chứng minh Dead Letter Queue (DLQ)
- Gọi `POST http://localhost:5001/api/rabbitmq/test-dlq` (hoặc chạy `.\scripts\load-test-week8.ps1`).
- Mở **Tab 3 (RabbitMQ UI)** kiểm tra `queue.dlq` có 1 message Ready, chứng minh Worker không bị crash khi gặp message lỗi.
