using System;
using System.Net;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using SageTIMSIntegration.Core.Models.ErrorHandling;
using SageTIMSIntegration.Infrastructure.Services.TremolDevice;
using SageTIMSIntegration.Infrastructure.Services.ServicesManager;

namespace SageTIMSIntegration.API.Middleware
{
    public class ErrorHandler
    {
        private readonly RequestDelegate _next;
        private readonly ILogger<ErrorHandler> _logger;
        private readonly JsonSerializerOptions _jsonOptions;

        public ErrorHandler(
            RequestDelegate next,
            ILogger<ErrorHandler> logger)
        {
            _next = next;
            _logger = logger;
            _jsonOptions = new JsonSerializerOptions
            {
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                WriteIndented = true
            };
        }

        public async Task InvokeAsync(HttpContext context)
        {
            try
            {
                await _next(context);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Unhandled exception");
                await HandleExceptionAsync(context, ex);
            }
        }

        private async Task HandleExceptionAsync(HttpContext context, Exception exception)
        {
            context.Response.ContentType = "application/json";

            var response = new ErrorResponse
            {
                TraceId = context.TraceIdentifier
            };

            switch (exception)
            {
                case ValidationException validationEx:
                    context.Response.StatusCode = (int)HttpStatusCode.BadRequest;
                    response.Error = new ErrorDetails
                    {
                        Code = "VALIDATION_ERROR",
                        Message = validationEx.Message,
                        Details = validationEx.Errors
                    };
                    break;

                case DeviceConnectionException deviceEx:
                    context.Response.StatusCode = (int)HttpStatusCode.ServiceUnavailable;
                    response.Error = new ErrorDetails
                    {
                        Code = "DEVICE_CONNECTION_ERROR",
                        Message = "Unable to connect to fiscal device",
                        Details = deviceEx.Message
                    };
                    break;

                case DeviceProcessingException processEx:
                    context.Response.StatusCode = (int)HttpStatusCode.BadGateway;
                    response.Error = new ErrorDetails
                    {
                        Code = "DEVICE_PROCESSING_ERROR",
                        Message = "Error processing request on fiscal device",
                        Details = processEx.Message
                    };
                    break;

                case DatabaseException dbEx:
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                    response.Error = new ErrorDetails
                    {
                        Code = "DATABASE_ERROR",
                        Message = "Database operation failed",
                        Details = dbEx.Message
                    };
                    break;

                default:
                    context.Response.StatusCode = (int)HttpStatusCode.InternalServerError;
                    response.Error = new ErrorDetails
                    {
                        Code = "INTERNAL_SERVER_ERROR",
                        Message = "An unexpected error occurred",
                        Details = exception.Message
                    };
                    break;
            }

            // Add request details for non-production environments
            if (!context.RequestServices.GetService<IHostEnvironment>().IsProduction())
            {
                response.Debug = new DebugInfo
                {
                    Exception = exception.GetType().Name,
                    StackTrace = exception.StackTrace,
                    InnerException = exception.InnerException?.Message
                };
            }

            await context.Response.WriteAsync(
                JsonSerializer.Serialize(response, _jsonOptions));
        }
    }

    public class ErrorResponse
    {
        public string TraceId { get; set; }
        public ErrorDetails Error { get; set; }
        public DebugInfo Debug { get; set; }
    }

    public class ErrorDetails
    {
        public string Code { get; set; }
        public string Message { get; set; }
        public object Details { get; set; }
    }

    public class DebugInfo
    {
        public string Exception { get; set; }
        public string StackTrace { get; set; }
        public string InnerException { get; set; }
    }

    // Extension method to add the middleware
    public static class ErrorHandlerExtensions
    {
        public static IApplicationBuilder UseErrorHandler(
            this IApplicationBuilder builder)
        {
            return builder.UseMiddleware<ErrorHandler>();
        }
    }
}