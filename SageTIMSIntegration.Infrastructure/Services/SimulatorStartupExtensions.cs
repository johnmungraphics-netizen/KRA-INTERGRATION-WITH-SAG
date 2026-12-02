using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SageTIMSIntegration.Core.Interfaces;
using SageTIMSIntegration.Core.Models.Device;
using SageTIMSIntegration.Infrastructure.Services.Simulators;
using System;

namespace SageTIMSIntegration.Infrastructure.Services
{
    /// <summary>
    /// Extension methods for setting up the Tremol device simulator in an IServiceCollection
    /// </summary>
    public static class SimulatorStartupExtensions
    {
        /// <summary>
        /// Adds the Tremol device simulator to the service collection
        /// </summary>
        public static IServiceCollection AddTremolSimulator(this IServiceCollection services, IConfiguration configuration)
        {
            // Get simulation configuration from appsettings.json or environment variables
            var useSimulator = configuration.GetValue<bool>("UseSimulator", true);

            if (useSimulator)
            {
                // Read simulator settings
                var simulateErrors = configuration.GetValue<bool>("Simulator:SimulateErrors", false);
                var simulatedDelayMs = configuration.GetValue<int>("Simulator:SimulatedDelayMs", 500);
                var errorProbability = configuration.GetValue<double>("Simulator:ErrorProbability", 0.05);

                

                // Register TremolSimulator
                services.AddSingleton<TremolSimulator>(provider => {
                    var logger = provider.GetRequiredService<ILogger<TremolSimulator>>();
                    return new TremolSimulator(
                        logger,
                        simulateErrors,
                        errorProbability);
                });

                // Log that we're using the simulator
                var loggerFactory = services.BuildServiceProvider().GetRequiredService<ILoggerFactory>();
                var logger = loggerFactory.CreateLogger("SimulatorSetup");
                logger.LogWarning("*** TREMOL DEVICE SIMULATOR ENABLED ***");
            }

            return services;
        }
    }
}