using BuildingBlock.Api.Bootstrap;
using BuildingBlock.Api.Logging;
using BuildingBlock.Api.OpenAi;
using Microsoft.OpenApi.Models;
using NPark.Api.Hubs;
using NPark.Api.Middlewares;
using NPark.Api.RealTime;
using NPark.Api.Services;
using NPark.Application.Abstraction;
using NPark.Application.Bootstrap;
using NPark.Infrastructure.Bootstrap;
using NPark.Infrastructure.Options;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddApplicationBootstrap();
builder.Services.InfrastructureInjection(builder.Configuration);
builder.Services.AddScoped<ILprSignalRNotifier, LprSignalRNotifier>();
builder.Services.AddSingleton<IMqttCaptureSignalRNotifier, MqttCaptureSignalRNotifier>();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSingleton<NotificationAudience>();
builder.Services.AddHostedService<DashboardBroadcast>();
builder.Services.AddSignalR();

builder.Services.AddSwaggerGen(c =>
{
    // Add Bearer Authentication to Swagger
    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        In = ParameterLocation.Header,
        Description = "Please enter the Bearer token",
        Name = "Authorization",
        Type = SecuritySchemeType.ApiKey,
        BearerFormat = "JWT",
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference
                {
                    Type = ReferenceType.SecurityScheme,
                    Id = "Bearer"
                }
            },
            new string[] {}
        }
    });

    c.OperationFilter<ResultPatternOperationFilter>();
    c.OperationFilter<NPark.Api.Attribute.PricingSelectionOperationFilter>();
    c.OperationFilter<NPark.Api.Attribute.DashboardOperationFilter>();
});
// ---------Serilog-------- /
builder.AddSerilogBootstrap("NPARK.Api");
//---------Localization-------- /
builder.Services.AddSharedLocalization(opts =>
{
    opts.SupportedCultures = new[] { "ar", "en" };
    opts.DefaultCulture = "en";
    opts.AllowQueryStringLang = true;
});
builder.Services.AddMemoryCache();
var corsSettings = builder.Configuration
    .GetSection("Cors")
    .Get<CorsSettings>() ?? new CorsSettings();
builder.Services.AddCors(options =>
{
    options.AddPolicy("NParkCors", policy =>
    {
        policy.AllowAnyHeader()
              .AllowAnyMethod();

        if (corsSettings.AllowAnyOrigin)
        {
            policy.AllowAnyOrigin();
        }
        else
        {
            if (corsSettings.AllowedOrigins.Length > 0)
            {
                policy.WithOrigins(corsSettings.AllowedOrigins)
                      .AllowCredentials();
            }
            else
            {
                // fallback آمن نسبياً: مفيش origins → معناه block للـ cross-origin
                policy.WithOrigins(Array.Empty<string>());
            }
        }
    });
});

builder.Services.AddScoped<IRealtimeNotifier, RealtimeNotifier>();
var app = builder.Build();

app.UseSerilogPipeline();

app.UseCors("NParkCors");
app.UseMiddleware<SystemReadinessMiddleware>();

// HTTPS
app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseAuthentication();
app.UseAuthorization();

app.UseSharedLocalization();

// Swagger (اختياري حسب الـ Env)
app.UseSwagger();
app.UseSwaggerUI();

// Custom Middleware
app.MapLoggingDiagnostics();

// SignalR Hubs
app.MapHub<NotificationsHub>("/hubs/notifications", options => options.CloseOnAuthenticationExpiration = true);
app.MapHub<LprHub>("/hubs/lpr", options => options.CloseOnAuthenticationExpiration = true);

// Controllers
app.MapControllers();

app.Run();
