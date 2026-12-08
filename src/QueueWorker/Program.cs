using QueueWorker;
using QueueWorker.Services;

var builder = Host.CreateApplicationBuilder(args);

builder.Services.AddSingleton<IQueueAssignmentService, PostgresQueueAssignmentService>();
builder.Services.AddSingleton<QueueMessageProcessor>();
builder.Services.AddHostedService<Worker>();

var host = builder.Build();
host.Run();
