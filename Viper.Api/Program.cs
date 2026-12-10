using Dapper;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Viper.Api;
using Viper.Contracts;

var builder = WebApplication.CreateBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("Viper")
    ?? throw new InvalidOperationException("Задайте ConnectionStrings:Viper для подключения к PostgreSQL.");

DefaultTypeMap.MatchNamesWithUnderscores = true;
builder.Services.AddSingleton(_ => NpgsqlDataSource.Create(connectionString));
builder.Services.AddScoped<IPasswordHasher<string>, PasswordHasher<string>>();
builder.Services.AddScoped<OrderService>();
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
{
    options.Cookie.Name = "Viper.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.Events.OnRedirectToLogin = context => WriteAuthError(context.Response, 401, "Войдите в аккаунт.");
    options.Events.OnRedirectToAccessDenied = context => WriteAuthError(context.Response, 403, "Недостаточно прав.");
});
builder.Services.AddAuthorizationBuilder().AddPolicy("Admin", policy => policy.RequireRole("admin"));
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();
app.UseExceptionHandler(errorApp => errorApp.Run(context =>
    Results.Problem("Произошла ошибка сервера.", statusCode: 500).ExecuteAsync(context)));
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (RequestError error) when (!context.Response.HasStarted)
    {
        await Results.Problem(error.Message, statusCode: error.StatusCode).ExecuteAsync(context);
    }
    catch (PostgresException error) when (error.SqlState is PostgresErrorCodes.UniqueViolation
                                              or PostgresErrorCodes.ForeignKeyViolation && !context.Response.HasStarted)
    {
        await Results.Problem("Запись уже существует или связана с другой записью.", statusCode: 409)
            .ExecuteAsync(context);
    }
});
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseStaticFiles();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Ok(new { name = "Viper API" }));
var api = app.MapGroup("/api");
api.MapAccounts();
api.MapCatalog();
api.MapShopping();
api.MapAdministration();

await AccountEndpoints.EnsureAdminAsync(app.Services, app.Configuration);
await app.RunAsync();

static Task WriteAuthError(HttpResponse response, int status, string message) =>
    Results.Problem(message, statusCode: status).ExecuteAsync(response.HttpContext);
