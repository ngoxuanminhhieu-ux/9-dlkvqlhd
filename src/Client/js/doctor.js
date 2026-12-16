const API_BASE_URL = "http://localhost:5001/api";
const NOTIFICATION_HUB_URL = "http://localhost:5003/hubs/queue-notification";

let doctorsList = [];
let selectedDoctorId = null;
let previousDoctorId = null;
let signalrConnection = null;

document.addEventListener("DOMContentLoaded", () => {
    fetchDoctors();
    initSignalR();
});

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
    }, 4000);
}

function appendEventLog(text) {
    const logContainer = document.getElementById("realtime-event-log");
    if (!logContainer) return;

    if (logContainer.children.length === 1 && logContainer.children[0].textContent.includes("Đang chờ sự kiện")) {
        logContainer.innerHTML = "";
    }

    const item = document.createElement("div");
    item.className = "event-log-item";
    const time = new Date().toLocaleTimeString("vi-VN");
    item.innerHTML = `<b>[${time}]</b> ${text}`;
    logContainer.prepend(item);

    while (logContainer.children.length > 20) {
        logContainer.removeChild(logContainer.lastChild);
    }
}

function clearEventLog() {
    const logContainer = document.getElementById("realtime-event-log");
    if (logContainer) {
        logContainer.innerHTML = '<div class="event-log-item" style="color: #94a3b8;">Đã xóa nhật ký sự kiện.</div>';
    }
}

// 1. Tải danh sách bác sĩ
async function fetchDoctors() {
    try {
        const res = await fetch(`${API_BASE_URL}/doctors`);
        if (!res.ok) throw new Error("Không thể tải danh sách bác sĩ.");
        doctorsList = await res.json();

        const select = document.getElementById("doctorSelect");
        select.innerHTML = '<option value="">-- Chọn Bác sĩ / Phòng khám --</option>';

        doctorsList.forEach(doc => {
            const opt = document.createElement("option");
            opt.value = doc.id;
            opt.textContent = `${doc.name} - ${doc.specialty} (${doc.roomNumber})`;
            select.appendChild(opt);
        });

        if (doctorsList.length > 0) {
            select.value = doctorsList[0].id;
            onDoctorChanged();
        }
    } catch (err) {
        console.warn("Lỗi tải bác sĩ:", err.message);
        showToast("Không kết nối được Appointment API (port 5001).", "error");
    }
}

function onDoctorChanged() {
    const docId = document.getElementById("doctorSelect").value;
    if (!docId) return;

    previousDoctorId = selectedDoctorId;
    selectedDoctorId = parseInt(docId);
    const doctor = doctorsList.find(d => d.id === selectedDoctorId);
    if (doctor) {
        document.getElementById("serving-room-name").textContent = `${doctor.roomNumber} - ${doctor.specialty}`;
    }

    loadQueueStatus();

    if (signalrConnection && signalrConnection.state === signalR.HubConnectionState.Connected) {
        if (previousDoctorId && previousDoctorId !== selectedDoctorId) {
            signalrConnection.invoke("LeaveDoctorQueueGroup", previousDoctorId.toString()).catch(() => {});
        }
        signalrConnection.invoke("JoinDoctorQueueGroup", selectedDoctorId.toString()).catch(() => {});
    }
}

// 2. Tải trạng thái hàng đợi
async function loadQueueStatus() {
    if (!selectedDoctorId) return;

    try {
        const res = await fetch(`${API_BASE_URL}/queues/${selectedDoctorId}`);
        if (!res.ok) throw new Error("Không thể tải trạng thái hàng đợi.");
        const data = await res.json();

        renderQueue(data);
    } catch (err) {
        console.warn("Lỗi tải queue:", err.message);
    }
}

function renderQueue(data) {
    document.getElementById("serving-number-big").textContent = data.currentServingNumber ? `#${data.currentServingNumber.toString().padStart(2, '0')}` : "-";
    document.getElementById("serving-patient-name").textContent = data.currentPatientName ? `Bệnh nhân: ${data.currentPatientName}` : "Chưa có lượt nào";
    document.getElementById("badge-waiting-count").textContent = `${data.totalWaiting} đang chờ`;

    const tbody = document.getElementById("waiting-table-body");
    tbody.innerHTML = "";

    if (data.waitingList.length === 0) {
        tbody.innerHTML = `<tr><td colspan="4" style="text-align: center; color: #94a3b8; padding: 2rem;">Hiện không còn bệnh nhân nào trong hàng đợi.</td></tr>`;
        return;
    }

    data.waitingList.forEach(item => {
        const tr = document.createElement("tr");
        tr.innerHTML = `
            <td><b style="font-size: 1.1rem; color: #0284c7;">#${item.queueNumber.toString().padStart(2, '0')}</b></td>
            <td><b>${item.patientName}</b></td>
            <td>${item.slotTime}</td>
            <td><span class="badge badge-confirmed">Chờ khám</span></td>
        `;
        tbody.appendChild(tr);
    });
}

// 3. Thao tác bác sĩ
async function callNext() {
    if (!selectedDoctorId) return;

    try {
        const res = await fetch(`${API_BASE_URL}/queues/${selectedDoctorId}/next`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ action: "CallNext", changedBy: "Doctor" })
        });

        const resData = await res.json();
        if (!res.ok) throw new Error(resData.message || "Thao tác thất bại.");

        showToast(resData.message || "Đã gọi lượt tiếp theo.", "success");
        await loadQueueStatus();
    } catch (err) {
        showToast("Lỗi: " + err.message, "error");
    }
}

async function completeServing() {
    if (!selectedDoctorId) return;

    try {
        const res = await fetch(`${API_BASE_URL}/queues/${selectedDoctorId}/complete`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ action: "Complete", changedBy: "Doctor" })
        });

        const resData = await res.json();
        if (!res.ok) throw new Error(resData.message || "Thao tác thất bại.");

        showToast(resData.message || "Đã hoàn thành ca khám.", "success");
        await loadQueueStatus();
    } catch (err) {
        showToast("Thông báo: " + err.message, "error");
    }
}

async function markNoShow() {
    if (!selectedDoctorId) return;

    try {
        const res = await fetch(`${API_BASE_URL}/queues/${selectedDoctorId}/noshow`, {
            method: "POST",
            headers: { "Content-Type": "application/json" },
            body: JSON.stringify({ action: "NoShow", changedBy: "Doctor" })
        });

        const resData = await res.json();
        if (!res.ok) throw new Error(resData.message || "Thao tác thất bại.");

        showToast(resData.message || "Đã đánh dấu vắng mặt.", "info");
        await loadQueueStatus();
    } catch (err) {
        showToast("Thông báo: " + err.message, "error");
    }
}

function setConnectionStatus(connected, label) {
    const dot = document.getElementById("realtime-dot");
    const text = document.getElementById("realtime-text");
    if (dot) dot.style.background = connected ? "#16a34a" : "#94a3b8";
    if (text) {
        text.style.color = connected ? "#16a34a" : "#94a3b8";
        text.textContent = label;
    }
}

// 4. SignalR Realtime Listener
function initSignalR() {
    if (typeof signalR === "undefined") return;

    signalrConnection = new signalR.HubConnectionBuilder()
        .withUrl(NOTIFICATION_HUB_URL)
        .withAutomaticReconnect()
        .build();

    signalrConnection.onreconnecting(() => setConnectionStatus(false, "Reconnecting..."));
    signalrConnection.onreconnected(() => {
        setConnectionStatus(true, "Realtime Connected");
        if (selectedDoctorId) {
            signalrConnection.invoke("JoinDoctorQueueGroup", selectedDoctorId.toString()).catch(() => {});
        }
    });
    signalrConnection.onclose(() => setConnectionStatus(false, "Disconnected"));

    signalrConnection.on("ReceiveQueueUpdate", (data) => {
        console.log(">>> [DOCTOR SCREEN REALTIME EVENT]", data);
        loadQueueStatus();

        try {
            const parsed = typeof data.rawMessage === "string" ? JSON.parse(data.rawMessage) : data;
            const msg = parsed?.data?.message || `Sự kiện ${data.routingKey}`;
            appendEventLog(`<b>${data.routingKey}</b>: ${msg}`);
        } catch {
            appendEventLog(`Nhận cập nhật hàng đợi (${data.routingKey || "SignalR"})`);
        }
    });

    signalrConnection.start()
        .then(() => {
            console.log("Doctor screen connected to SignalR Hub!");
            setConnectionStatus(true, "Realtime Connected");
            appendEventLog("Kết nối thành công tới SignalR Notification Hub.");
            if (selectedDoctorId) {
                signalrConnection.invoke("JoinDoctorQueueGroup", selectedDoctorId.toString()).catch(() => {});
            }
        })
        .catch(err => {
            console.warn("SignalR Warning:", err.message);
            setConnectionStatus(false, "Polling Mode");
        });
}
