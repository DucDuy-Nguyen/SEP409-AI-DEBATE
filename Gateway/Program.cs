using System;
using System.Linq;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var builder = WebApplication.CreateBuilder(args);

// Match SystemService's 200 MB argument recording limit (+1 MB multipart overhead)
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 201L * 1024 * 1024;
});

var configuredOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? "http://localhost:5173")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .ToHashSet(StringComparer.OrdinalIgnoreCase);

var allowVercelSubdomains = !string.Equals(
    builder.Configuration["Cors:AllowVercelSubdomains"], "false", StringComparison.OrdinalIgnoreCase);

// Configure CORS for local React frontend and Vercel deployments (including SignalR WebSockets)
builder.Services.AddCors(options =>
{
    options.AddPolicy("ReactFrontend", policy =>
    {
        policy.SetIsOriginAllowed(origin =>
              {
                  if (configuredOrigins.Contains(origin)) return true;
                  if (allowVercelSubdomains && Uri.TryCreate(origin, UriKind.Absolute, out var uri))
                  {
                      return uri.Scheme == Uri.UriSchemeHttps &&
                             (uri.Host.Equals("vercel.app", StringComparison.OrdinalIgnoreCase) ||
                              uri.Host.EndsWith(".vercel.app", StringComparison.OrdinalIgnoreCase));
                  }
                  return false;
              })
              .WithMethods("GET", "POST", "PUT", "PATCH", "DELETE", "OPTIONS")
              .AllowAnyHeader()
              .AllowCredentials();
    });
});

// Configure YARP Reverse Proxy
builder.Services.AddReverseProxy()
    .LoadFromConfig(builder.Configuration.GetSection("ReverseProxy"));

var app = builder.Build();

app.UseCors("ReactFrontend");

app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "adpp-gateway" }));
app.MapReverseProxy();

app.Run();
