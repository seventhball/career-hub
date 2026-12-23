using System.Text.Json;
using System.Text.Json.Serialization;
using JobPilot.Api.Endpoints;
using JobPilot.Api.Security;
using JobPilot.Api.Storage;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    o.SerializerOptions.Converters.Add(new DateOnlyJsonConverter());
});
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins("http://localhost:4200").AllowAnyHeader().AllowAnyMethod()));

var pg = builder.Configuration.GetConnectionString("JobPilot");
var sqlite = builder.Configuration.GetConnectionString("Sqlite");

if (!string.IsNullOrWhiteSpace(pg))
{
    builder.Services.AddDbContextFactory<JobPilot.Api.Persistence.JobPilotDbContext>(o => o.UseNpgsql(pg));
    builder.Services.AddSingleton<IProfileStore, JobPilot.Api.Persistence.PostgresProfileStore>();
    builder.Services.AddSingleton<JobPilot.Api.Ingestion.IListingStore, JobPilot.Api.Persistence.PostgresListingStore>();
    builder.Services.AddSingleton<JobPilot.Api.Ingestion.IDeadLetterQueue, JobPilot.Api.Persistence.PostgresDeadLetterQueue>();
    builder.Services.AddSingleton<IJobWorkflowStore, JobPilot.Api.Persistence.EfJobWorkflowStore>();
}
else if (!string.IsNullOrWhiteSpace(sqlite))
{
    builder.Services.AddDbContextFactory<JobPilot.Api.Persistence.JobPilotDbContext>(o => o.UseSqlite(sqlite));
    builder.Services.AddSingleton<IProfileStore, JobPilot.Api.Persistence.PostgresProfileStore>();
    builder.Services.AddSingleton<JobPilot.Api.Ingestion.IListingStore, JobPilot.Api.Persistence.PostgresListingStore>();
    builder.Services.AddSingleton<JobPilot.Api.Ingestion.IDeadLetterQueue, JobPilot.Api.Persistence.PostgresDeadLetterQueue>();
    builder.Services.AddSingleton<IJobWorkflowStore, JobPilot.Api.Persistence.EfJobWorkflowStore>();
}
else   // no connection string: in-memory stores (unit tests, quick local runs)
{
    builder.Services.AddSingleton<IProfileStore, InMemoryProfileStore>();
    builder.Services.AddSingleton<JobPilot.Api.Ingestion.IListingStore, JobPilot.Api.Ingestion.InMemoryListingStore>();
    builder.Services.AddSingleton<JobPilot.Api.Ingestion.IDeadLetterQueue, JobPilot.Api.Ingestion.InMemoryDeadLetterQueue>();
    builder.Services.AddSingleton<IJobWorkflowStore, InMemoryJobWorkflowStore>();
}

builder.Services.AddSingleton<IIngestionScheduler, InMemoryIngestionScheduler>();
builder.Services.AddHttpClient<JobPilot.Api.Connectors.GreenhouseConnector>();
builder.Services.AddHttpClient<JobPilot.Api.Connectors.LeverConnector>();
builder.Services.AddHttpClient<JobPilot.Api.Connectors.AshbyConnector>();
builder.Services.AddTransient<JobPilot.Api.Connectors.IJobConnector>(sp => sp.GetRequiredService<JobPilot.Api.Connectors.GreenhouseConnector>());
builder.Services.AddTransient<JobPilot.Api.Connectors.IJobConnector>(sp => sp.GetRequiredService<JobPilot.Api.Connectors.LeverConnector>());
builder.Services.AddTransient<JobPilot.Api.Connectors.IJobConnector>(sp => sp.GetRequiredService<JobPilot.Api.Connectors.AshbyConnector>());
builder.Services.AddSingleton<JobPilot.Api.Ingestion.IngestionRunner>();
builder.Services.AddSingleton<IFieldEncryptor>(sp =>
{
    // 32-byte base64 key from config (user-secrets / env JOBPILOT__EncryptionKey). Never commit a real key.
    var cfg = sp.GetRequiredService<IConfiguration>()["JobPilot:EncryptionKey"];
    var key = cfg is null ? System.Security.Cryptography.RandomNumberGenerator.GetBytes(32) : Convert.FromBase64String(cfg);
    return new AesGcmFieldEncryptor(key);
});
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseCors();
if (app.Environment.IsDevelopment()) { app.UseSwagger(); app.UseSwaggerUI(); }
if (!string.IsNullOrWhiteSpace(pg) && app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
    using (var scope = app.Services.CreateScope())
        scope.ServiceProvider.GetRequiredService<IDbContextFactory<JobPilot.Api.Persistence.JobPilotDbContext>>().CreateDbContext().Database.Migrate();
else if (!string.IsNullOrWhiteSpace(sqlite))
    using (var scope = app.Services.CreateScope())
        scope.ServiceProvider.GetRequiredService<IDbContextFactory<JobPilot.Api.Persistence.JobPilotDbContext>>().CreateDbContext().Database.EnsureCreated();

app.MapProfileEndpoints();
app.MapWorkflowEndpoints();
app.Run();

public partial class Program { }

sealed class DateOnlyJsonConverter : JsonConverter<DateOnly>
{
    public override DateOnly Read(ref Utf8JsonReader r, Type t, JsonSerializerOptions o) => DateOnly.Parse(r.GetString()!);
    public override void Write(Utf8JsonWriter w, DateOnly v, JsonSerializerOptions o) => w.WriteStringValue(v.ToString("yyyy-MM-dd"));
}
