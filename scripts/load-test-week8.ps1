# ==============================================================================
# KỊCH BẢN KIỂM THỬ TẢI, HEALTH CHECK & DEAD LETTER QUEUE (TUẦN 8)
# Đề tài 09: Hệ thống Đặt lịch khám và Quản lý hàng đợi
# ==============================================================================

param(
    [string]$ApiBaseUrl = "http://localhost:5001",
    [string]$NotifyBaseUrl = "http://localhost:5003",
    [int]$DoctorId = 1,
    [int]$ConcurrentRequests = 5
)

Write-Host "=== 1. KIỂM TRA HEALTH CHECK CÁC SERVICE ===" -ForegroundColor Cyan
try {
    $apiHealth = Invoke-RestMethod -Uri "$ApiBaseUrl/health" -Method GET
    Write-Host "[AppointmentApi] Status: $($apiHealth.status) | DB: $($apiHealth.database) | RabbitMQ: $($apiHealth.rabbitMq)" -ForegroundColor Green
} catch {
    Write-Host "[AppointmentApi] Không kết nối được tại $ApiBaseUrl" -ForegroundColor Red
}

try {
    $notifyHealth = Invoke-RestMethod -Uri "$NotifyBaseUrl/api/notifications/health" -Method GET
    Write-Host "[NotificationService] Status: $($notifyHealth.status) | RabbitMQ: $($notifyHealth.rabbitMqConnected)" -ForegroundColor Green
} catch {
    Write-Host "[NotificationService] Không kết nối được tại $NotifyBaseUrl" -ForegroundColor Yellow
}

Write-Host "`n=== 2. KIỂM THỬ ĐẶT LỊCH ĐỒNG THỜI (CONCURRENT BOOKINGS) ===" -ForegroundColor Cyan
$slots = Invoke-RestMethod -Uri "$ApiBaseUrl/api/doctors/$DoctorId/slots" -Method GET
$availableSlot = $slots | Where-Object { $_.isAvailable -eq $true } | Select-Object -First 1

if (-not $availableSlot) {
    Write-Host "Không còn khung giờ trống cho DoctorId=$DoctorId." -ForegroundColor Yellow
} else {
    Write-Host "Chọn Slot ID=$($availableSlot.id) ($($availableSlot.startTime)-$($availableSlot.endTime)), còn $($availableSlot.availableSpots) chỗ."
    $jobs = @()
    for ($i = 1; $i -le $ConcurrentRequests; $i++) {
        $jobs += Start-Job -ScriptBlock {
            param($url, $docId, $slotId, $idx)
            $body = @{
                fullName = "LoadTest Patient $idx"
                phone = "090999000$idx"
                doctorId = $docId
                timeSlotId = $slotId
                symptoms = "Kiểm thử chịu tải Tuần 8 (#$idx)"
            } | ConvertTo-Json
            try {
                $resp = Invoke-RestMethod -Uri "$url/api/appointments" -Method POST -ContentType "application/json" -Body $body
                return "OK - ApptId: $($resp.appointmentId) | Status: $($resp.status)"
            } catch {
                return "REJECTED - $($_.Exception.Message)"
            }
        } -ArgumentList $ApiBaseUrl, $DoctorId, $availableSlot.id, $i
    }

    $results = $jobs | Wait-Job | Receive-Job
    $jobs | Remove-Job
    $results | ForEach-Object { Write-Host "  -> $_" }
}

Write-Host "`n=== 3. KIỂM THỬ DEAD LETTER QUEUE (POISON MESSAGE) ===" -ForegroundColor Cyan
try {
    $dlqResp = Invoke-RestMethod -Uri "$ApiBaseUrl/api/rabbitmq/test-dlq" -Method POST
    Write-Host "DLQ Test: $($dlqResp.message)" -ForegroundColor Green
    Write-Host "Hãy kiểm tra queue '$($dlqResp.expectedDlq)' trên http://localhost:15672" -ForegroundColor Gray
} catch {
    Write-Host "Lỗi khi gửi Poison Message: $($_.Exception.Message)" -ForegroundColor Red
}
