using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SolidarityGrid.Infrastructure.Data;
using SolidarityGrid.Application.Interfaces;
using SolidarityGrid.Application.Services;
using SolidarityGrid.Infrastructure.Repositories;
using SolidarityGrid.Infrastructure.Services;
using System;

namespace SolidarityGrid.Infrastructure
{
    public static class DependencyInjection
    {
        public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration)
        {
            var connectionString = configuration.GetConnectionString("DefaultConnection")
                                   ?? throw new InvalidOperationException("DefaultConnection not configured.");

            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(connectionString, npgsql =>
                    npgsql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
                       .EnableSensitiveDataLogging(false) // production: false
                       .EnableDetailedErrors(false)
            );

            // Repos / Services
            services.AddScoped<ITransactionRepository, TransactionRepository>();
            services.AddScoped<IPaymentService, PaymentService>();

            // Payment processor (reusable)
            services.AddScoped<IPaymentProcessor, PaymentProcessor>();

            // Node registry and heartbeat
            services.AddSingleton<NodeRegistry>();
            services.AddHttpClient("heartbeat").ConfigureHttpClient(client =>
            {
                // per-request timeout is handled in the service; keep default client behavior
            });
            services.AddHostedService<HeartbeatBackgroundService>();

            // Recovery background service (creates scopes internally)
            services.AddHostedService<RecoveryBackgroundService>();

            return services;
        }
    }
}