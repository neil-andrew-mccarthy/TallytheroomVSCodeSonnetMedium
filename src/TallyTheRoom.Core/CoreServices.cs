using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace TallyTheRoom.Core;

public static class CoreServices
{
    public static IServiceCollection AddCore(this IServiceCollection services)
    {
        services.AddScoped<Actor>();
        services.AddScoped<ActivityLog>();
        services.AddScoped<Scoring>();
        services.AddScoped<Emails>();
        services.AddScoped<Registrations>();
        services.AddScoped<Importer>();
        services.AddScoped<Reports>();
        services.AddScoped<Jobs>();
        return services;
    }

    /// <summary>Resend when an API key is configured; otherwise plain SMTP (Mailpit).</summary>
    public static IServiceCollection AddEmailSender(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<Dispatcher>();
        if (string.IsNullOrEmpty(config["Email:ResendApiKey"])) services.AddScoped<IEmailSender, SmtpEmailSender>();
        else services.AddHttpClient<IEmailSender, ResendEmailSender>();
        return services;
    }
}
