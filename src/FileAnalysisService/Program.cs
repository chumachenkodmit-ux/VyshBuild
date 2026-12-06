using System.Reflection;
using System.Text.Json.Serialization;
using FileAnalysisService.Analysis;
using FileAnalysisService.Clients;
using FileAnalysisService.Configuration;
using FileAnalysisService.Data;
using FileAnalysisService.Middleware;
using FileAnalysisService.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

var analysisSection = builder.Configuration.GetSection(AnalysisOptions.SectionName);
var analysisOptions = analysisSection.Get<AnalysisOptions>() ?? new AnalysisOptions();
Directory.CreateDirectory(analysisOptions.DataDirectory);

builder.Services.Configure<AnalysisOptions>(analysisSection);
builder.Services.AddDbContext<ReportsDbContext>(options =>
    options.UseSqlite($"Data Source={analysisOptions.DatabasePath}"));

builder.Services.AddHttpClient<FileStoringClient>(client =>
{
    client.BaseAddress = new Uri(analysisOptions.FileStoringUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(analysisOptions.FileStoringTimeoutSeconds);
});

builder.Services.AddSingleton<IBuildAnalyzer, BuildAnalyzer>();
builder.Services.AddScoped<ReportService>();

builder.Services
    .AddControllers()
    .AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ВышBuild — File Analysis (Build) Service",
        Version = "v1",
        Description = "Внутренний сервис: эвристическая проверка «на сборку», хранение и выдача build report.",
    });
    var xmlPath = Path.Combine(AppContext.BaseDirectory, $"{Assembly.GetExecutingAssembly().GetName().Name}.xml");
    if (File.Exists(xmlPath))
    {
        options.IncludeXmlComments(xmlPath);
    }
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    scope.ServiceProvider.GetRequiredService<ReportsDbContext>().Database.EnsureCreated();
}

app.UseMiddleware<ErrorHandlingMiddleware>();

app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "file-analysis" }))
    .WithTags("Health");

app.Run();
