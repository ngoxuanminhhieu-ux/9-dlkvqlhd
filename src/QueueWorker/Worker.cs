using System.Text;
using System.Text.Json;
using QueueWorker.Services;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using Shared.Contracts;

namespace QueueWorker;

public class Worker : BackgroundService, IQueueEventPublisher
{
    private readonly ILogger<Worker> _logger;
    private readonly IConfiguration _configuration;
    private readonly QueueMessageProcessor _processor;
    private IConnection? _connection;
    private IModel? _channel;

    private const string ExchangeName = "clinic.appointment.exchange";
    private const string QueueName = "queue.process.queue";
    private const string RoutingKey = "appointment.requested";

    private const string DlxExchange = "clinic.appointment.dlx";
    private const string DlqQueue = "queue.dlq";
    private const string DlqRoutingKey = "queue.failed";

    public Worker(
        ILogger<Worker> logger,
        IConfiguration configuration,
        QueueMessageProcessor processor)
    {
        _logger = logger;
        _configuration = configuration;
        _processor = processor;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Queue Worker (Dịch vụ cấp số thứ tự khám) đang khởi động...");

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                InitRabbitMQ();
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Chưa kết nối được RabbitMQ: {Message}. Đang thử lại sau 5 giây...", ex.Message);
                await Task.Delay(5000, stoppingToken);
            }
        }

        if (_channel != null)
        {
            var consumer = new EventingBasicConsumer(_channel);
            consumer.Received += async (model, ea) =>
            {
                var body = ea.Body.ToArray();
                var message = Encoding.UTF8.GetString(body);

                try
                {
                    _logger.LogInformation(">>> [QUEUE WORKER] Tiếp nhận yêu cầu cấp số mới! DeliveryTag: {Tag}", ea.DeliveryTag);

                    await _processor.ProcessMessageAsync(message, this, stoppingToken);

                    // Gửi xác nhận xử lý thành công (Manual Ack)
                    _channel.BasicAck(deliveryTag: ea.DeliveryTag, multiple: false);
                    _logger.LogInformation("<<< [QUEUE WORKER] Đã gửi BasicAck hoàn tất xử lý message!");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Lỗi xảy ra khi xử lý cấp số thứ tự. Chuyển vào Dead Letter Queue (DLQ)...");
                    _channel.BasicNack(deliveryTag: ea.DeliveryTag, multiple: false, requeue: false);
                }
            };

            _channel.BasicConsume(queue: QueueName, autoAck: false, consumer: consumer);
            _logger.LogInformation("Queue Worker đã bắt đầu lắng nghe hàng đợi '{QueueName}' (PrefetchCount = 1)...", QueueName);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(1000, stoppingToken);
        }
    }

    public void PublishQueueNumberAssigned(QueueNumberAssignedEvent ev)
    {
        try
        {
            if (_channel == null || !_channel.IsOpen)
            {
                _logger.LogWarning("Channel RabbitMQ chưa sẵn sàng để publish QueueNumberAssignedEvent.");
                return;
            }

            var json = JsonSerializer.Serialize(ev, new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            });
            var body = Encoding.UTF8.GetBytes(json);

            var props = _channel.CreateBasicProperties();
            props.Persistent = true;
            props.DeliveryMode = 2;
            props.ContentType = "application/json";
            props.Type = nameof(QueueNumberAssignedEvent);
            props.CorrelationId = ev.CorrelationId.ToString();
            props.MessageId = ev.EventId.ToString();
            props.Timestamp = new AmqpTimestamp(DateTimeOffset.UtcNow.ToUnixTimeSeconds());

            _channel.BasicPublish(
                exchange: ExchangeName,
                routingKey: "queue.number.assigned",
                basicProperties: props,
                body: body);

            _logger.LogInformation(">>> [QUEUE WORKER] Đã publish 'QueueNumberAssignedEvent' cho Bệnh nhân {Patient} (Số #{Num:D2})",
                ev.Data.PatientName, ev.Data.QueueNumber);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Lỗi khi publish sự kiện QueueNumberAssignedEvent.");
        }
    }

    private void InitRabbitMQ()
    {
        var hostname = _configuration["RabbitMQ:Host"] ?? "localhost";
        var port = int.TryParse(_configuration["RabbitMQ:Port"], out var p) ? p : 5672;
        var username = _configuration["RabbitMQ:Username"] ?? "guest";
        var password = _configuration["RabbitMQ:Password"] ?? "guest";

        var factory = new ConnectionFactory
        {
            HostName = hostname,
            Port = port,
            UserName = username,
            Password = password,
            AutomaticRecoveryEnabled = true,
            NetworkRecoveryInterval = TimeSpan.FromSeconds(5),
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5)
        };

        _connection = factory.CreateConnection();
        _channel = _connection.CreateModel();

        // Xử lý tuần tự 1 message mỗi lần để đảm bảo thứ tự & backpressure
        _channel.BasicQos(prefetchSize: 0, prefetchCount: 1, global: false);

        // 1. Khai báo DLX & DLQ
        _channel.ExchangeDeclare(DlxExchange, ExchangeType.Direct, durable: true, autoDelete: false);
        _channel.QueueDeclare(DlqQueue, durable: true, exclusive: false, autoDelete: false);
        _channel.QueueBind(DlqQueue, DlxExchange, DlqRoutingKey);

        // 2. Khai báo Main Topic Exchange
        _channel.ExchangeDeclare(ExchangeName, ExchangeType.Topic, durable: true, autoDelete: false);

        // 3. Khai báo Process Queue gắn DLX
        var queueArgs = new Dictionary<string, object>
        {
            { "x-dead-letter-exchange", DlxExchange },
            { "x-dead-letter-routing-key", DlqRoutingKey }
        };

        _channel.QueueDeclare(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArgs);

        _channel.QueueBind(QueueName, ExchangeName, RoutingKey);
        _logger.LogInformation("Đã khởi tạo xong Topology RabbitMQ cho Queue Worker.");
    }

    public override void Dispose()
    {
        _channel?.Close();
        _connection?.Close();
        base.Dispose();
    }
}
