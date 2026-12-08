using System.Text;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace NotificationService.Services;

public class RabbitMqNotificationConsumer : BackgroundService
{
    private readonly ILogger<RabbitMqNotificationConsumer> _logger;
    private readonly IConfiguration _configuration;
    private readonly SignalRNotificationDispatcher _dispatcher;
    private IConnection? _connection;
    private IModel? _channel;

    private const string ExchangeName = "clinic.appointment.exchange";
    private const string QueueName = "queue.notification.queue";

    public bool IsConnected => _connection != null && _connection.IsOpen && _channel != null && _channel.IsOpen;

    public RabbitMqNotificationConsumer(
        ILogger<RabbitMqNotificationConsumer> logger,
        IConfiguration configuration,
        SignalRNotificationDispatcher dispatcher)
    {
        _logger = logger;
        _configuration = configuration;
        _dispatcher = dispatcher;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Notification Consumer (Clinic Queue) đang khởi động...");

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
                var routingKey = ea.RoutingKey;

                try
                {
                    _logger.LogInformation(">>> [NOTIFICATION SERVICE] Nhận sự kiện RabbitMQ với RoutingKey '{Key}'", routingKey);

                    await _dispatcher.DispatchAsync(routingKey, message, stoppingToken);

                    _channel.BasicAck(deliveryTag: ea.DeliveryTag, multiple: false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Lỗi khi phân phối thông báo realtime từ message.");
                    _channel.BasicNack(deliveryTag: ea.DeliveryTag, multiple: false, requeue: false);
                }
            };

            _channel.BasicConsume(queue: QueueName, autoAck: false, consumer: consumer);
            _logger.LogInformation("Notification Consumer đang lắng nghe hàng đợi '{QueueName}'...", QueueName);
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await Task.Delay(1000, stoppingToken);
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
        _channel.BasicQos(prefetchSize: 0, prefetchCount: 10, global: false);

        _channel.ExchangeDeclare(ExchangeName, ExchangeType.Topic, durable: true, autoDelete: false);
        _channel.QueueDeclare(QueueName, durable: true, exclusive: false, autoDelete: false);

        _channel.QueueBind(QueueName, ExchangeName, "queue.*");
        _channel.QueueBind(QueueName, ExchangeName, "appointment.*");

        _logger.LogInformation("Đã khởi tạo xong RabbitMQ Topology cho Notification Service.");
    }

    public override void Dispose()
    {
        _channel?.Close();
        _connection?.Close();
        base.Dispose();
    }
}
