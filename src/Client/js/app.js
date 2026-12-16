const API_BASE_URL = "http://localhost:5001/api";
const NOTIFICATION_HUB_URL = "http://localhost:5003/hubs/queue-notification";
const STORAGE_APPT_KEY = "clinic_current_appointment_id";

let allDoctors = [];
let doctorsList = [];
let selectedDoctorId = null;
let previousDoctorId = null;
let selectedSlotId = null;
let currentAppointmentId = null;
let currentTicketDoctorId = null;
let signalrConnection = null;

document.addEventListener("DOMContentLoaded", async () => {
    await fetchDoctors();
    initSignalR();

    const savedApptId = localStorage.getItem(STORAGE_APPT_KEY);
    if (savedApptId) {
        await loadAppointmentById(savedApptId, true);
    }
});

// Hiển thị thông báo Toast góc phải
function showToast(message, type = "info") {
    const container = document.getElementById("toast-container");
    if (!container) return;

    const toast = document.createElement("div");
    toast.className = `toast toast-${type}`;
    toast.textContent = message;
    container.appendChild(toast);

    setTimeout(() => {
        toast.classList.add("toast-hide");
        setTimeout(() => toast.remove(), 300);
    }, 4500);
}

// 1. Tải danh sách Bác sĩ
async function fetchDoctors() {
    try {
        const res = await fetch(`${API_BASE_URL}/doctors`);
        if (!res.ok) throw new Error("Không thể tải danh sách bác sĩ.");
        allDoctors = await res.json();
        doctorsList = [...allDoctors];

        populateSpecialtyFilter(allDoctors);
        renderDoctorOptions(doctorsList);
    } catch (err) {
        console.warn("Lỗi tải danh sách bác sĩ:", err.message);
        showToast("Không kết nối được Appointment API (port 5001).", "error");
    }
}

function populateSpecialtyFilter(doctors) {
    const filter = document.getElementById("specialtyFilter");
    if (!filter) return;

    const specialties = [...new Set(doctors.map(d => d.specialty))];
    filter.innerHTML = '<option value="">-- Tất cả chuyên khoa --</option>';
    specialties.forEach(spec => {
        const opt = document.createElement("option");
        opt.value = spec;
        opt.textContent = spec;
        filter.appendChild(opt);
    });
}

function onSpecialtyFilterChanged() {
    const spec = document.getElementById("specialtyFilter").value;
    doctorsList = spec ? allDoctors.filter(d => d.specialty === spec) : [...allDoctors];
    renderDoctorOptions(doctorsList);
}

function renderDoctorOptions(list) {
    const select = document.getElementById("doctorSelect");
    select.innerHTML = '<option value="">-- Chọn Bác sĩ & Chuyên khoa --</option>';

    list.forEach(doc => {
        const opt = document.createElement("option");
        opt.value = doc.id;
        opt.textContent = `${doc.name} - ${doc.specialty} (${doc.roomNumber})`;
        select.appendChild(opt);
    });

    if (list.length > 0) {
        select.value = list[0].id;
        onDoctorChanged();
    } else {
        document.getElementById("doctor-info-box").style.display = "none";
        document.getElementById("slots-container").innerHTML =
            '<p style="color: #94a3b8; font-size: 0.85rem;">Không có bác sĩ thuộc chuyên khoa này.</p>';
    }
}

// 2. Khi đổi Bác sĩ -> Tải khung giờ khám & chuyển group SignalR
async function onDoctorChanged() {
    const docId = document.getElementById("doctorSelect").value;
    if (!docId) return;

    previousDoctorId = selectedDoctorId;
    selectedDoctorId = parseInt(docId);
    selectedSlotId = null;

    const doctor = doctorsList.find(d => d.id === selectedDoctorId);
    if (doctor) {
        document.getElementById("doctor-info-box").style.display = "block";
        document.getElementById("info-room").textContent = doctor.roomNumber;
        document.getElementById("info-specialty").textContent = doctor.specialty;
    }

    await fetchSlots(selectedDoctorId);

    if (signalrConnection && signalrConnection.state === signalR.HubConnectionState.Connected) {
        if (previousDoctorId && previousDoctorId !== selectedDoctorId) {
            signalrConnection.invoke("LeaveDoctorQueueGroup", previousDoctorId.toString()).catch(() => {});
        }
        signalrConnection.invoke("JoinDoctorQueueGroup", selectedDoctorId.toString()).catch(() => {});
    }

    fetchQueueStatus(selectedDoctorId);
}

async function fetchSlots(doctorId) {
    const container = document.getElementById("slots-container");
    container.innerHTML = '<p style="color: #94a3b8; font-size: 0.85rem;">Đang tải khung giờ...</p>';

    try {
        const res = await fetch(`${API_BASE_URL}/doctors/${doctorId}/slots`);
        if (!res.ok) throw new Error("Không thể tải khung giờ.");
        const slots = await res.json();

        if (slots.length === 0) {
            container.innerHTML = '<p style="color: #ef4444; font-size: 0.85rem;">Bác sĩ này hiện chưa có khung giờ khám hôm nay.</p>';
            return;
        }

        container.innerHTML = "";
        slots.forEach(slot => {
            const pill = document.createElement("div");
            pill.className = `slot-pill ${slot.isAvailable ? '' : 'disabled'}`;
            pill.innerHTML = `
                <div class="slot-time">${slot.startTime} - ${slot.endTime}</div>
                <div class="slot-avail">${slot.isAvailable ? `Còn ${slot.availableSpots} chỗ` : 'Hết chỗ'}</div>
            `;

            if (slot.isAvailable) {
                pill.onclick = () => {
                    document.querySelectorAll(".slot-pill").forEach(p => p.classList.remove("active"));
                    pill.classList.add("active");
                    selectedSlotId = slot.id;
                };
            }
            container.appendChild(pill);
        });
    } catch (err) {
        container.innerHTML = `<p style="color: #ef4444; font-size: 0.85rem;">${err.message}</p>`;
    }
}

// 3. Đặt lịch khám
async function submitAppointment() {
    if (!selectedDoctorId) {
        alert("Vui lòng chọn bác sĩ!");
        return;
    }
    if (!selectedSlotId) {
        alert("Vui lòng chọn khung giờ khám!");
        return;
    }

    const fullName = document.getElementById("fullName").value.trim();
    const phone = document.getElementById("phone").value.trim();
    const identityNumber = document.getElementById("identityNumber").value.trim();
    const gender = document.getElementById("gender").value;
    const symptoms = document.getElementById("symptoms").value.trim();
    const btn = document.getElementById("btn-book");

    if (!fullName || !phone) {
        alert("Vui lòng nhập họ tên và số điện thoại!");
        return;
    }

    const payload = {
        fullName,
        phone,
        identityNumber,
        gender,
        doctorId: selectedDoctorId,
        timeSlotId: selectedSlotId,
        symptoms
    };

    try {
        btn.disabled = true;
        btn.textContent = "⏳ Đang gửi yêu cầu cấp số vào RabbitMQ...";

        const res = await fetch(`${API_BASE_URL}/appointments`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify(payload)
        });

        if (!res.ok) {
            const errData = await res.json();
            throw new Error(errData.message || "Đặt lịch thất bại.");
        }

        const appt = await res.json();
        setCurrentAppointment(appt);
        await fetchSlots(selectedDoctorId);

        showToast("🎉 Đặt lịch thành công! Yêu cầu cấp số đã gửi vào RabbitMQ.", "success");
    } catch (err) {
        alert("Lỗi: " + err.message);
    } finally {
        btn.disabled = false;
        btn.textContent = "🚀 Xác Nhận Đặt Lịch & Cấp Số Thứ Tự";
    }
}

function setCurrentAppointment(appt) {
    if (currentAppointmentId && currentAppointmentId !== appt.appointmentId &&
        signalrConnection && signalrConnection.state === signalR.HubConnectionState.Connected) {
        signalrConnection.invoke("LeaveAppointmentGroup", currentAppointmentId).catch(() => {});
    }

    currentAppointmentId = appt.appointmentId;
    currentTicketDoctorId = appt.doctorId;
    localStorage.setItem(STORAGE_APPT_KEY, currentAppointmentId);
    displayTicket(appt);

    if (signalrConnection && signalrConnection.state === signalR.HubConnectionState.Connected) {
        signalrConnection.invoke("JoinAppointmentGroup", currentAppointmentId).catch(() => {});
    }
}

async function lookupAppointment() {
    const idInput = document.getElementById("lookupApptId").value.trim();
    if (!idInput) {
        alert("Vui lòng nhập mã lịch hẹn (UUID)!");
        return;
    }
    await loadAppointmentById(idInput, false);
}

async function loadAppointmentById(apptId, silent) {
    try {
        const res = await fetch(`${API_BASE_URL}/appointments/${apptId}`);
        if (!res.ok) {
            if (silent) {
                localStorage.removeItem(STORAGE_APPT_KEY);
                return;
            }
            throw new Error("Không tìm thấy lịch hẹn với mã này.");
        }
        const appt = await res.json();
        setCurrentAppointment(appt);
        if (!silent) {
            showToast("🔍 Đã tải thông tin phiếu khám.", "info");
        }
    } catch (err) {
        if (!silent) alert(err.message);
    }
}

function displayTicket(appt) {
    document.getElementById("ticket-card").style.display = "block";
    document.getElementById("ticket-number-display").textContent = appt.queueNumber ? `#${appt.queueNumber.toString().padStart(2, '0')}` : "⏳";
    updateTicketStatusBadge(appt.status);
    document.getElementById("ticket-doctor-name").textContent = appt.doctorName;
    document.getElementById("ticket-room-name").textContent = `${appt.roomNumber} (${appt.specialty})`;
    document.getElementById("ticket-patient").textContent = appt.patientName;
    document.getElementById("ticket-time").textContent = `${appt.slotTime} (${appt.slotDate})`;
    document.getElementById("ticket-appt-id").textContent = appt.appointmentId;

    const cancelBtn = document.getElementById("btn-cancel-appt");
    cancelBtn.style.display = (appt.status === "Pending" || appt.status === "Confirmed") ? "block" : "none";
}

function updateTicketStatusBadge(status) {
    const badge = document.getElementById("ticket-status-badge");
    if (!badge) return;
    badge.textContent = status;
    badge.className = `badge badge-${status.toLowerCase()}`;
}

// 4. Hủy lịch hẹn
async function cancelCurrentAppointment() {
    if (!currentAppointmentId) return;
    if (!confirm("Bạn có chắc chắn muốn hủy lịch khám này? Khung giờ sẽ được giải phóng.")) return;

    try {
        const res = await fetch(`${API_BASE_URL}/appointments/${currentAppointmentId}`, {
            method: "DELETE"
        });

        if (!res.ok) throw new Error("Hủy lịch khám thất bại.");
        showToast("Đã hủy lịch khám thành công.", "info");

        if (signalrConnection && signalrConnection.state === signalR.HubConnectionState.Connected) {
            signalrConnection.invoke("LeaveAppointmentGroup", currentAppointmentId).catch(() => {});
        }

        localStorage.removeItem(STORAGE_APPT_KEY);
        document.getElementById("ticket-card").style.display = "none";
        currentAppointmentId = null;
        currentTicketDoctorId = null;
        onDoctorChanged();
    } catch (err) {
        alert("Lỗi: " + err.message);
    }
}

// 5. Tra cứu hàng đợi hiện tại
async function fetchQueueStatus(doctorId) {
    try {
        const res = await fetch(`${API_BASE_URL}/queues/${doctorId}`);
        if (!res.ok) return;
        const data = await res.json();

        document.getElementById("current-serving-display").textContent = data.currentServingNumber ? `#${data.currentServingNumber.toString().padStart(2, '0')}` : "-";
        document.getElementById("current-serving-patient").textContent = data.currentPatientName ? `Bệnh nhân: ${data.currentPatientName}` : "(Chưa có lượt nào)";
        document.getElementById("waiting-count-display").textContent = data.totalWaiting;

        // Nếu đang theo dõi phiếu khám và đúng bác sĩ, đồng bộ lại trạng thái phiếu nếu cần
        if (currentAppointmentId && currentTicketDoctorId === doctorId) {
            if (data.currentAppointmentId && data.currentAppointmentId === currentAppointmentId) {
                updateTicketStatusBadge("Serving");
                document.getElementById("btn-cancel-appt").style.display = "none";
            }
        }
    } catch (e) {
        console.warn("Lỗi tải queue:", e);
    }
}

function setRealtimeIndicator(connected, text) {
    const pill = document.getElementById("realtime-status-pill");
    if (!pill) return;
    pill.textContent = text;
    pill.style.color = connected ? "#16a34a" : "#f59e0b";
}

// 6. SignalR Realtime Listener
function initSignalR() {
    if (typeof signalR === "undefined") return;

    signalrConnection = new signalR.HubConnectionBuilder()
        .withUrl(NOTIFICATION_HUB_URL)
        .withAutomaticReconnect()
        .build();

    signalrConnection.onreconnecting(() => setRealtimeIndicator(false, "● Reconnecting..."));
    signalrConnection.onreconnected(() => {
        setRealtimeIndicator(true, "● SignalR Live");
        if (selectedDoctorId) {
            signalrConnection.invoke("JoinDoctorQueueGroup", selectedDoctorId.toString()).catch(() => {});
        }
        if (currentAppointmentId) {
            signalrConnection.invoke("JoinAppointmentGroup", currentAppointmentId).catch(() => {});
        }
    });
    signalrConnection.onclose(() => setRealtimeIndicator(false, "● Disconnected"));

    // Nhận cập nhật tiến trình hàng đợi của phòng khám
    signalrConnection.on("ReceiveQueueUpdate", (data) => {
        console.log(">>> [REALTIME QUEUE UPDATE]", data);
        if (selectedDoctorId) {
            fetchQueueStatus(selectedDoctorId);
        }
        try {
            const parsed = typeof data.rawMessage === "string" ? JSON.parse(data.rawMessage) : data;
            if (parsed.data && parsed.data.message) {
                showToast(`📢 ${parsed.data.message}`, "info");
            }
            if (currentAppointmentId && parsed.data && parsed.data.currentAppointmentId === currentAppointmentId) {
                updateTicketStatusBadge("Serving");
                document.getElementById("btn-cancel-appt").style.display = "none";
                showToast("🔔 Đã đến lượt khám của bạn! Vui lòng vào phòng khám.", "success");
            } else if (currentAppointmentId && parsed.eventType === "QueueServingChangedEvent") {
                loadAppointmentById(currentAppointmentId, true);
            }
        } catch (e) {
            console.warn("Parse queue update error:", e);
        }
    });

    // Nhận số thứ tự cấp riêng cho lịch hẹn của mình
    signalrConnection.on("ReceiveAppointmentStatus", (data) => {
        console.log(">>> [REALTIME APPOINTMENT STATUS]", data);
        try {
            const parsed = typeof data.rawMessage === "string" ? JSON.parse(data.rawMessage) : data;
            if (parsed.data && parsed.data.queueNumber) {
                document.getElementById("ticket-number-display").textContent = `#${parsed.data.queueNumber.toString().padStart(2, '0')}`;
                updateTicketStatusBadge(parsed.data.status || "Confirmed");
                showToast(`🎫 Bạn đã được cấp số thứ tự #${parsed.data.queueNumber.toString().padStart(2, '0')}!`, "success");
            }
        } catch (e) {
            console.error("Lỗi parse realtime message:", e);
        }
    });

    signalrConnection.start()
        .then(() => {
            console.log("Connected to Clinic Queue Notification SignalR Hub!");
            setRealtimeIndicator(true, "● SignalR Live");
            if (selectedDoctorId) {
                signalrConnection.invoke("JoinDoctorQueueGroup", selectedDoctorId.toString()).catch(() => {});
            }
            if (currentAppointmentId) {
                signalrConnection.invoke("JoinAppointmentGroup", currentAppointmentId).catch(() => {});
            }
        })
        .catch(err => {
            console.warn("SignalR warning:", err.message);
            setRealtimeIndicator(false, "● Offline Mode");
        });
}
