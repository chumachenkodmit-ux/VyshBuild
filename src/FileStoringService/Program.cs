using System.Reflection;
using FileStoringService.Configuration;
using FileStoringService.Contracts;
using FileStoringService.Data;
using FileStoringService.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

var storageSection = builder.Configuration.GetSection(StorageOptions.SectionName);
var storageOptions = storageSection.Get<StorageOptions>() ?? new StorageOptions();
Directory.CreateDirectory(storageOptions.DataDirectory);
Directory.CreateDirectory(storageOptions.FilesDirectory);

builder.Services.Configure<StorageOptions>(storageSection);
builder.Services.AddDbContext<StorageDbContext>(options =>
    options.UseSqlite($"Data Source={storageOptions.DatabasePath}"));
builder.Services.AddScoped<IFileStorage, LocalFileStorage>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "ВышBuild — File Storing Service",
        Version = "v1",
        Description = "Внутренний сервис: только хранение и выдача файлов сдач. Клиенты ходят через API Gateway.",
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
    scope.ServiceProvider.GetRequiredService<StorageDbContext>().Database.EnsureCreated();
}

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    var error = context.Features.Get<IExceptionHandlerFeature>()?.Error;
    context.RequestServices.GetRequiredService<ILogger<Program>>()
        .LogError(error, "Необработанная ошибка при обработке {Path}", context.Request.Path);

    context.Response.StatusCode = StatusCodes.Status500InternalServerError;
    await context.Response.WriteAsJsonAsync(new ErrorResponse(
        "internal_error",
        "Внутренняя ошибка сервиса хранения файлов.",
        "file-storing"));
}));

app.UseSwagger();
app.UseSwaggerUI();

app.MapControllers();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "file-storing" }))
    .WithTags("Health");

app.Run();
