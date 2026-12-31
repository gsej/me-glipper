using Api.Controllers;
using Api.Filters;
using Api.Push;
using Microsoft.OpenApi;

namespace Api;

public class Program
{
    public static void Main(params string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        builder.Configuration
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddEnvironmentVariables();

        builder.Services.AddCors(options =>
        {
            options.AddPolicy("AllowAllOrigins",
                policy =>
                {
                    policy.AllowAnyOrigin();
                    policy.AllowAnyMethod();
                    policy.AllowAnyHeader();
                });
        }); 
       
        builder.AddOidcLogin();
        builder.Services.AddControllers();
        builder.Services.AddSingleton<ApiKeyStore>();
        builder.Services.AddScoped<ApiKeyAuthFilter>();
        builder.Services.AddScoped<AdminFilter>();
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen(s =>
        {
            s.SchemaFilter<DoseController.DoseRecordExample>();
            s.CustomSchemaIds(x => x.FullName);
            
            s.AddSecurityDefinition("ApiKey", new OpenApiSecurityScheme
            {
                Type = SecuritySchemeType.ApiKey,
                In = ParameterLocation.Header,
                Name = "X-API-Key",
                Description = "API Key Authentication"
            });

            s.AddSecurityRequirement(doc => new OpenApiSecurityRequirement
            {
                {
                    new OpenApiSecuritySchemeReference("ApiKey", doc),
                    new List<string>()
                }
            });
        });
        
        builder.Services.AddScoped<DataAccess.DoseRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.DoseRepository(connectionString!);
        });

        builder.Services.AddScoped<DataAccess.UserRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.UserRepository(connectionString!);
        });

        builder.Services.AddScoped<DataAccess.MedicationRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.MedicationRepository(connectionString!);
        });

        builder.Services.AddScoped<DataAccess.VialRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.VialRepository(connectionString!);
        });

        builder.Services.AddScoped<DataAccess.VialEventRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.VialEventRepository(connectionString!);
        });

        builder.Services.AddScoped<DataAccess.UserMedicationRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.UserMedicationRepository(connectionString!);
        });

        builder.Services.AddScoped<DataAccess.PushSubscriptionRepository>(sp =>
        {
            var configuration = sp.GetRequiredService<IConfiguration>();
            var connectionString = configuration["SqliteConnectionString"];
            return new DataAccess.PushSubscriptionRepository(connectionString!);
        });

        builder.Services.AddSingleton<VapidSettings>();
        builder.Services.AddHttpClient<IPushDelivery, WebPushDelivery>();
        builder.Services.AddScoped<PushSender>();

        builder.Services.AddScoped<Controllers.Levels.NextDoseService>();
        builder.Services.AddSingleton<ReminderSettings>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddScoped<DoseReminderJob>();
        builder.Services.AddHostedService<DoseReminderService>();

        var app = builder.Build();

        // Bring the database schema up to date before serving any requests.
        DataAccess.DatabaseMigrator.Migrate(app.Configuration["SqliteConnectionString"]!);

        // Validate the API key configuration at startup so a bad config fails the deploy
        // rather than the first request that hits an authenticated endpoint.
        app.Services.GetRequiredService<ApiKeyStore>();
        // Likewise the VAPID (Web Push) settings.
        app.Services.GetRequiredService<VapidSettings>();
        app.Services.GetRequiredService<ReminderSettings>();

        InitialAdmin.Ensure(app);

        app.UseOidcLogin();

        app.UseSwagger();
        app.UseSwaggerUI();

        app.UseHttpsRedirection();

        app.UseCors("AllowAllOrigins");

        app.MapGet("/", http =>
        {
            http.Response.Redirect("/swagger/index.html", false);
            return Task.CompletedTask;
        });

        app.MapControllers();

        app.Run();
    }
}
