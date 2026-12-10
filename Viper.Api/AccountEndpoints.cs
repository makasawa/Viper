using System.Security.Claims;
using Dapper;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Npgsql;
using Viper.Contracts;

namespace Viper.Api;

internal static class AccountEndpoints
{
    private sealed record StoredAccount(int Id, string Login, string PasswordHash, string Role);

    public static void MapAccounts(this RouteGroupBuilder api)
    {
        var auth = api.MapGroup("/auth").WithTags("Аккаунт");
        auth.MapPost("/register", RegisterAsync);
        auth.MapPost("/login", LoginAsync);
        auth.MapPost("/logout", async (HttpContext context) =>
        {
            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).RequireAuthorization();
        auth.MapGet("/me", (ClaimsPrincipal user) => new Account(RequestError.UserId(user),
            user.Identity!.Name!, user.FindFirstValue(ClaimTypes.Role)!)).RequireAuthorization();
    }

    private static async Task<Account> RegisterAsync(Credentials request, NpgsqlDataSource db,
        IPasswordHasher<string> hasher, HttpContext context)
    {
        var login = ValidLogin(request.Login);
        if (request.Password != request.RepeatPassword)
            throw new RequestError("Пароли должны совпадать.");
        ValidatePassword(request.Password);

        var account = await CreateAsync(db, login, hasher.HashPassword(login, request.Password), "user");
        return await SignInAsync(context, account);
    }

    private static async Task<Account> LoginAsync(Credentials request, NpgsqlDataSource db,
        IPasswordHasher<string> hasher, HttpContext context)
    {
        var login = ValidLogin(request.Login);
        if (string.IsNullOrEmpty(request.Password) || request.Password.Length > 128)
            throw new RequestError("Неверный логин или пароль.", 401);

        await using var connection = await db.OpenConnectionAsync();
        var user = await connection.QuerySingleOrDefaultAsync<StoredAccount>(
            """
            SELECT u.id, u.login, u.password_hash AS PasswordHash, r.code AS role
            FROM users u JOIN roles r ON r.id = u.role_id
            WHERE lower(u.login) = lower(@login)
            """, new { login });

        if (user is null || hasher.VerifyHashedPassword(user.Login, user.PasswordHash, request.Password)
            == PasswordVerificationResult.Failed)
            throw new RequestError("Неверный логин или пароль.", 401);

        return await SignInAsync(context, new Account(user.Id, user.Login, user.Role));
    }

    private static async Task<Account> CreateAsync(NpgsqlDataSource db, string login, string hash, string role)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        int id;
        try
        {
            id = await connection.ExecuteScalarAsync<int>(
                """
                INSERT INTO users(login, password_hash, role_id)
                VALUES (@login, @hash, (SELECT id FROM roles WHERE code = @role)) RETURNING id
                """, new { login, hash, role }, transaction);
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw RequestError.Conflict("Этот логин уже занят.");
        }

        await connection.ExecuteAsync("INSERT INTO carts(user_id) VALUES (@id)", new { id }, transaction);
        await transaction.CommitAsync();
        return new Account(id, login, role);
    }

    private static async Task<Account> SignInAsync(HttpContext context, Account account)
    {
        var identity = new ClaimsIdentity(
        [
            new(ClaimTypes.NameIdentifier, account.Id.ToString()),
            new(ClaimTypes.Name, account.Login),
            new(ClaimTypes.Role, account.Role)
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity));
        return account;
    }

    public static async Task EnsureAdminAsync(IServiceProvider services, IConfiguration config)
    {
        var login = config["Admin:Login"];
        var password = config["Admin:Password"];
        if (string.IsNullOrEmpty(login) && string.IsNullOrEmpty(password))
            return;

        login = ValidLogin(login);
        ValidatePassword(password);
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<NpgsqlDataSource>();
        var hasher = scope.ServiceProvider.GetRequiredService<IPasswordHasher<string>>();
        await using var connection = await db.OpenConnectionAsync();
        var role = await connection.ExecuteScalarAsync<string?>(
            "SELECT r.code FROM users u JOIN roles r ON r.id = u.role_id WHERE lower(u.login) = lower(@login)",
            new { login });
        if (role == "admin")
            return;
        if (role is not null)
            throw new InvalidOperationException("Логин администратора уже занят обычным пользователем.");

        await CreateAsync(db, login, hasher.HashPassword(login, password!), "admin");
    }

    private static string ValidLogin(string? login) => RequestError.Text(login, "Логин", 40, 3);

    private static void ValidatePassword(string? password)
    {
        if (password is null || password.Length is < 8 or > 128 || string.IsNullOrWhiteSpace(password))
            throw new RequestError("Пароль должен содержать от 8 до 128 символов.");
    }
}
