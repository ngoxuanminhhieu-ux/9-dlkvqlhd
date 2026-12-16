# BÁO CÁO TRIỂN KHAI TUẦN 7: GIAO DIỆN NGƯỜI DÙNG & TÍCH HỢP TOÀN HỆ THỐNG
## Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi (Clinic Appointment & Queue Management)

**Mục tiêu tuần 7:** Hoàn thiện giao diện Web Client cho hai đối tượng (Bệnh nhân và Bác sĩ/Phòng khám), tích hợp đồng bộ REST API với `AppointmentApi` và cập nhật thời gian thực qua `NotificationService` (SignalR).

---

## 1. Giao diện Bệnh nhân (`src/Client/index.html` & `js/app.js`)

### Các chức năng đã hoàn thiện:
1. **Lọc chuyên khoa & chọn bác sĩ:** Lấy danh sách bác sĩ từ `GET /api/doctors`, tự động tạo danh sách chuyên khoa để lọc nhanh bác sĩ và hiển thị số phòng khám.
2. **Chọn khung giờ khám còn chỗ:** Gọi `GET /api/doctors/{id}/slots`, hiển thị số chỗ còn lại (`availableSpots`), khóa tương tác với khung giờ đã hết chỗ.
3. **Đặt lịch & nhận phiếu số thứ tự điện tử:** Gửi `POST /api/appointments`, nhận mã lịch hẹn (UUID) ở trạng thái `Pending`, tự động lưu `localStorage` để giữ phiếu khám khi tải lại trang.
4. **Tra cứu & Hủy lịch hẹn:** Cho phép nhập mã lịch hẹn (UUID) để tra cứu lại (`GET /api/appointments/{id}`) hoặc hủy lịch đang chờ (`DELETE /api/appointments/{id}`).
5. **Theo dõi hàng đợi & nhận thông báo SignalR Realtime:**
   - Tham gia nhóm `doctor-queue-{doctorId}` và `appointment-{appointmentId}` (tự động rời nhóm cũ qua `LeaveDoctorQueueGroup` / `LeaveAppointmentGroup` khi chuyển bác sĩ).
   - Khi `QueueWorker` cấp số, phiếu khám tự động nhảy từ `⏳` sang số thứ tự `#XX` và trạng thái `Confirmed`.
   - Khi bác sĩ gọi đến số của mình, trạng thái phiếu chuyển sang `Serving` kèm thông báo Toast nổi bật.

---

## 2. Màn hình Phòng khám Bác sĩ (`src/Client/doctor.html` & `js/doctor.js`)

### Các chức năng đã hoàn thiện:
1. **Hiển thị số đang phục vụ cỡ lớn:** Hiển thị rõ số thứ tự đang khám, tên bệnh nhân và phòng khám hiện tại.
2. **Bảng danh sách bệnh nhân đang chờ:** Cập nhật tự động mỗi khi có bệnh nhân mới được cấp số (`QueueNumberAssignedEvent`) hoặc có thay đổi lượt khám (`QueueServingChangedEvent`).
3. **Các nút điều phối hàng đợi:**
   - **Gọi lượt tiếp theo (`POST /api/queues/{doctorId}/next`)**
   - **Hoàn thành khám (`POST /api/queues/{doctorId}/complete`)**
   - **Báo vắng mặt (`POST /api/queues/{doctorId}/noshow`)**
4. **Nhật ký sự kiện Realtime (SignalR Event Log):** Ghi lại dòng thời gian các sự kiện từ RabbitMQ $\to$ SignalR ngay trên giao diện để dễ dàng quan sát và nghiệm thu.

---

## 3. Kịch bản kiểm thử End-to-End (2 Tab song song)

1. Khởi chạy hạ tầng (`docker compose up -d`), `AppointmentApi` (`:5001`), `QueueWorker` và `NotificationService` (`:5003`).
2. Mở song song **Tab 1 (`index.html`)** và **Tab 2 (`doctor.html`)** trên trình duyệt (qua Live Server hoặc HTTP static server).
3. Trên **Tab 1**, chọn bác sĩ, chọn khung giờ còn chỗ, nhập thông tin bệnh nhân và bấm **Xác Nhận Đặt Lịch & Cấp Số Thứ Tự**.
   - Kết quả: `AppointmentApi` lưu `Pending` và đẩy vào RabbitMQ; `QueueWorker` cấp số `#01` và chuyển `Confirmed`; **Tab 1** tự động hiện `#01` và **Tab 2** tự động hiện bệnh nhân mới trong bảng chờ mà không cần F5.
4. Trên **Tab 2**, bác sĩ bấm **GỌI LƯỢT TIẾP THEO**.
   - Kết quả: Số đang khám trên cả **Tab 2** và **Tab 1** đồng loạt nhảy lên `#01`, phiếu khám trên **Tab 1** đổi trạng thái sang `Serving` và hiển thị thông báo mời vào phòng khám.
