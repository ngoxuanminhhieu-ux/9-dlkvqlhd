using Npgsql;
using Shared.Contracts;
using Shared.Enums;

namespace QueueWorker.Services;

public class PostgresQueueAssignmentService : IQueueAssignmentService
{
    private readonly IConfiguration _configuration;
    private readonly ILogger<PostgresQueueAssignmentService> _logger;

    public PostgresQueueAssignmentService(
        IConfiguration configuration,
        ILogger<PostgresQueueAssignmentService> logger)
    {
        _configuration = configuration;
        _logger = logger;
    }

    public async Task<QueueAssignmentResult> AssignQueueNumberAsync(
        AppointmentRequestedData data,
        CancellationToken cancellationToken = default)
    {
        var connectionString = _configuration.GetConnectionString("DefaultConnection")
            ?? "Host=localhost;Port=5432;Database=clinic_queue_db;Username=postgres;Password=postgres";

        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(cancellationToken);

        await using var tx = await conn.BeginTransactionAsync(cancellationToken);

        try
        {
            // Khóa mức giao dịch theo doctorId để tránh race condition khi nhiều worker chạy song song
            await using (var lockCmd = new NpgsqlCommand("SELECT pg_advisory_xact_lock(@doctorId);", conn, tx))
            {
                lockCmd.Parameters.AddWithValue("doctorId", (long)data.DoctorId);
                await lockCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Kiểm tra trạng thái hiện tại của lịch hẹn để đảm bảo Idempotency
            int? existingQueueNumber = null;
            string? currentStatus = null;

            const string checkSql = @"
                SELECT queue_number, status
                FROM appointments
                WHERE id = @id
                FOR UPDATE;";

            await using (var checkCmd = new NpgsqlCommand(checkSql, conn, tx))
            {
                checkCmd.Parameters.AddWithValue("id", data.AppointmentId);
                await using var reader = await checkCmd.ExecuteReaderAsync(cancellationToken);
                if (!await reader.ReadAsync(cancellationToken))
                {
                    throw new InvalidOperationException($"Không tìm thấy lịch hẹn với ID = {data.AppointmentId} trong CSDL.");
                }

                existingQueueNumber = reader.IsDBNull(0) ? null : reader.GetInt32(0);
                currentStatus = reader.IsDBNull(1) ? null : reader.GetString(1);
            }

            if (string.Equals(currentStatus, AppointmentStatus.Cancelled.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                await tx.CommitAsync(cancellationToken);
                _logger.LogWarning("[QUEUE WORKER] Lịch hẹn {ApptId} đã ở trạng thái Cancelled, bỏ qua cấp số.", data.AppointmentId);
                return QueueAssignmentResult.Skip("Lịch hẹn đã bị hủy trước khi cấp số.");
            }

            if (existingQueueNumber.HasValue)
            {
                await tx.CommitAsync(cancellationToken);
                _logger.LogInformation("[QUEUE WORKER] Lịch hẹn {ApptId} đã có số thứ tự #{Num:D2}, bỏ qua xử lý trùng lặp.",
                    data.AppointmentId, existingQueueNumber.Value);
                return QueueAssignmentResult.Idempotent(existingQueueNumber.Value);
            }

            // Lấy số thứ tự lớn nhất hiện tại của bác sĩ trong ngày hôm nay
            const string queryMaxSql = @"
                SELECT COALESCE(MAX(queue_number), 0) + 1
                FROM appointments
                WHERE doctor_id = @doctorId
                  AND DATE(created_at) = CURRENT_DATE
                  AND queue_number IS NOT NULL;";

            int nextQueueNumber = 1;
            await using (var maxCmd = new NpgsqlCommand(queryMaxSql, conn, tx))
            {
                maxCmd.Parameters.AddWithValue("doctorId", data.DoctorId);
                var result = await maxCmd.ExecuteScalarAsync(cancellationToken);
                if (result != null && int.TryParse(result.ToString(), out var num))
                {
                    nextQueueNumber = num;
                }
            }

            // Cập nhật appointment sang Confirmed với queue_number vừa sinh
            const string updateSql = @"
                UPDATE appointments
                SET queue_number = @queueNumber,
                    status = 'Confirmed',
                    updated_at = CURRENT_TIMESTAMP
                WHERE id = @id;";

            await using (var updateCmd = new NpgsqlCommand(updateSql, conn, tx))
            {
                updateCmd.Parameters.AddWithValue("queueNumber", nextQueueNumber);
                updateCmd.Parameters.AddWithValue("id", data.AppointmentId);
                await updateCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            // Ghi nhật ký kiểm toán vào queue_logs
            const string logSql = @"
                INSERT INTO queue_logs (doctor_id, appointment_id, queue_number, from_status, to_status, action, changed_by, notes)
                VALUES (@doctorId, @appointmentId, @queueNumber, @fromStatus, 'Confirmed', 'QueueAssigned', 'QueueWorker', 'Cấp số thứ tự tự động qua RabbitMQ');";

            await using (var logCmd = new NpgsqlCommand(logSql, conn, tx))
            {
                logCmd.Parameters.AddWithValue("doctorId", data.DoctorId);
                logCmd.Parameters.AddWithValue("appointmentId", data.AppointmentId);
                logCmd.Parameters.AddWithValue("queueNumber", nextQueueNumber);
                logCmd.Parameters.AddWithValue("fromStatus", currentStatus ?? "Pending");
                await logCmd.ExecuteNonQueryAsync(cancellationToken);
            }

            await tx.CommitAsync(cancellationToken);
            return QueueAssignmentResult.Assigned(nextQueueNumber);
        }
        catch
        {
            await tx.RollbackAsync(cancellationToken);
            throw;
        }
    }
}
