using System.Reflection;
using ApiGateway.Clients;
using ApiGateway.Configuration;
using ApiGateway.Middleware;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

var gatewayOptions = builder.Configuration.GetSection(GatewayOptions.SectionName).Get<GatewayOptions>()
                     ?? new GatewayOptions();

builder.Services.AddHttpClient<FileStoringClient>(client =>
{
    client.BaseAddress = ToBaseUri(gatewayOptions.FileStoringUrl);
    client.Timeout = TimeSpan.FromSeconds(gatewayOptions.FileStoringTimeoutSeconds);
});
builder.Services.AddHttpClient<FileAnalysisClient>(client =>
{
    client.BaseAddress = ToBaseUri(gatewayOptions.FileAnalysisUrl);
    client.Timeout = TimeSpan.FromSeconds(gatewayOptions.FileAnalysisTimeoutSeconds);
});

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ВышBuild API Gateway",
        Version = "v1",
        Description =
            "Единая точка входа ВышBuild — проверки сдач домашних работ «на сборку». " +
            "Gateway синхронно вызывает File Storing Service и File Analysis Service. " +
            "Если зелёное — можно спать.",
    });
    var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

var app = builder.Build();

app.UseMiddleware<ErrorHandlingMiddleware>();

app.UseSwagger();
app.UseSwaggerUI(options => options.DocumentTitle = "ВышBuild API");

app.MapControllers();
app.MapGet("/", () => Results.Redirect("/swagger")).ExcludeFromDescription();

app.Run();

static Uri ToBaseUri(string url) => new(url.TrimEnd('/') + "/");
