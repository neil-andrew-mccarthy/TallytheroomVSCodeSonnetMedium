using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Worker;

var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddScoped<ITenantContext, TenantContext>();
builder.Services.AddAppData();
builder.Services.AddCore();
builder.Services.AddEmailSender(builder.Configuration);
builder.Services.AddHostedService<JobRunner>();
builder.Services.AddHostedService<EmailRunner>();
builder.Build().Run();
