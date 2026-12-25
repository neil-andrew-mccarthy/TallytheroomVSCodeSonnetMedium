using System.Net.Mail;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TallyTheRoom.Core;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Api.Auth;

public record RegisterRequest(string? OrganisationName, string? Slug, string? Name, string? Email, string? Password);
public record LoginRequest(string? Email, string? Password);
public record ForgotRequest(string? Email);
public record ResetRequest(string? Password);
public record MeResponse(Guid Id, string Name, string Email, string Role, OrgSummary Organisation);
public record OrgSummary(Guid Id, string Name, string Slug, string BrandColour);

public static partial class AuthEndpoints
{
    public const int MinPasswordLength = 10;

    [GeneratedRegex("^[a-z0-9]+(-[a-z0-9]+)*$")]
    private static partial Regex SlugPattern();

    // Verified against when the email is unknown, so response time does not reveal which emails exist.
    private static readonly string DummyHash =
        new PasswordHasher<User>().HashPassword(null!, Guid.NewGuid().ToString());

    public static void MapAuthEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/auth");
        auth.MapPost("/register", Register).RequireRateLimiting("auth");
        auth.MapPost("/login", Login).RequireRateLimiting("auth");
        auth.MapPost("/logout", async (HttpContext http) =>
        {
            await http.SignOutAsync();
            return Results.NoContent();
        });
        auth.MapGet("/me", Me).RequireAuthorization();
        auth.MapPost("/forgot", Forgot).RequireRateLimiting("auth");
        auth.MapGet("/token/{token}", ReadToken).RequireRateLimiting("auth");
        auth.MapPost("/token/{token}", UseToken).RequireRateLimiting("auth");
    }

    private static async Task<IResult> Register(
        RegisterRequest request, AppDbContext db, IPasswordHasher<User> hasher, HttpContext http)
    {
        var orgName = request.OrganisationName?.Trim() ?? "";
        var slug = request.Slug?.Trim().ToLowerInvariant() ?? "";
        var name = request.Name?.Trim() ?? "";
        var email = NormaliseEmail(request.Email);
        var password = request.Password ?? "";

        var errors = new Dictionary<string, string[]>();
        if (orgName.Length is < 2 or > 120) errors["organisationName"] = ["Enter your organisation name (2 to 120 characters)."];
        if (slug.Length is < 3 or > 50 || !SlugPattern().IsMatch(slug))
            errors["slug"] = ["Use 3 to 50 lower-case letters, numbers and single hyphens."];
        if (name.Length is < 1 or > 120) errors["name"] = ["Enter your name."];
        if (email.Length > 254 || !MailAddress.TryCreate(email, out var parsed) || parsed.Address != email)
            errors["email"] = ["Enter a valid email address."];
        if (password.Length is < MinPasswordLength or > 128)
            errors["password"] = [$"Use at least {MinPasswordLength} characters."];
        if (errors.Count > 0) return Results.ValidationProblem(errors);

        var org = new Organisation { Name = orgName, Slug = slug, SenderName = orgName };
        var user = new User { Email = email, Name = name, Role = UserRole.Admin, OrgId = org.Id, Organisation = org };
        user.PasswordHash = hasher.HashPassword(user, password);

        // Signing up while signed in creates a separate organisation, so drop the old identity first.
        http.User = new ClaimsPrincipal(new ClaimsIdentity());
        db.Users.Add(user);
        try
        {
            await db.SaveChangesAsync();
        }
        catch (DbUpdateException e) when (e.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } pg)
        {
            var field = pg.ConstraintName?.Contains("slug") == true ? "slug" : "email";
            var message = field == "slug" ? "That web address is taken." : "An account with that email already exists.";
            return Results.ValidationProblem(
                new Dictionary<string, string[]> { [field] = [message] }, statusCode: StatusCodes.Status409Conflict);
        }

        await SignIn(http, user);
        return Results.Created("/api/auth/me", ToMe(user, org));
    }

    private static async Task<IResult> Login(
        LoginRequest request, AppDbContext db, IPasswordHasher<User> hasher, HttpContext http)
    {
        var email = NormaliseEmail(request.Email);
        // No tenant exists before login, so these two filters are lifted deliberately.
        var user = await db.Users.IgnoreQueryFilters().Include(u => u.Organisation)
            .SingleOrDefaultAsync(u => u.Email == email);

        var result = hasher.VerifyHashedPassword(user!, user?.PasswordHash ?? DummyHash, request.Password ?? "");
        if (user is null || result == PasswordVerificationResult.Failed)
            return Results.Problem("Email or password is incorrect.", statusCode: StatusCodes.Status401Unauthorized);

        await SignIn(http, user);
        return Results.Ok(ToMe(user, user.Organisation!));
    }

    private static async Task<IResult> Me(ClaimsPrincipal principal, AppDbContext db)
    {
        var id = Guid.Parse(principal.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var user = await db.Users.Include(u => u.Organisation).SingleOrDefaultAsync(u => u.Id == id);
        return user is null ? Results.Unauthorized() : Results.Ok(ToMe(user, user.Organisation!));
    }

    private static async Task<IResult> Forgot(
        ForgotRequest request, AppDbContext db, Emails emails, ITenantContext tenant)
    {
        var email = NormaliseEmail(request.Email);
        var user = await db.Users.IgnoreQueryFilters().SingleOrDefaultAsync(u => u.Email == email);
        // The same answer either way, so this cannot be used to find accounts.
        if (user is null) return Results.NoContent();
        tenant.Use(user.OrgId);
        var token = Tokens.New();
        db.AccessTokens.Add(new AccessToken
        {
            OrgId = user.OrgId, UserId = user.Id, Email = email, TokenHash = Tokens.Hash(token),
            ExpiresAt = DateTimeOffset.UtcNow.AddHours(1),
        });
        emails.QueueSystem(EmailType.PasswordReset, email, "Reset your TallyTheRoom password",
            $"Hi {user.Name},\n\nChoose a new password within an hour: {emails.PublicUrl}/reset/{token}\n\nIf you did not ask for this, ignore this email.");
        await db.SaveChangesAsync();
        return Results.NoContent();
    }

    private static async Task<AccessToken> FindTokenAsync(string token, AppDbContext db, ITenantContext tenant)
    {
        var hash = Tokens.Hash(token);
        var found = await db.AccessTokens.IgnoreQueryFilters().SingleOrDefaultAsync(t => t.TokenHash == hash);
        if (found is null || found.UsedAt is not null || found.ExpiresAt < DateTimeOffset.UtcNow)
            throw new AppError("This link has expired or has already been used.", 404);
        tenant.Use(found.OrgId);
        return found;
    }

    private static async Task<IResult> ReadToken(string token, AppDbContext db, ITenantContext tenant)
    {
        var found = await FindTokenAsync(token, db, tenant);
        var org = await db.Organisations.SingleAsync();
        return Results.Ok(new { found.Email, Organisation = org.Name, Invite = found.UserId is null });
    }

    private static async Task<IResult> UseToken(
        string token, ResetRequest request, AppDbContext db, ITenantContext tenant,
        IPasswordHasher<User> hasher, HttpContext http)
    {
        var password = request.Password ?? "";
        if (password.Length is < MinPasswordLength or > 128)
            throw new AppError($"Use at least {MinPasswordLength} characters.", errorField: "password");
        var found = await FindTokenAsync(token, db, tenant);

        User user;
        if (found.UserId is { } id) user = await db.Users.SingleAsync(u => u.Id == id);
        else
        {
            if (await db.Users.IgnoreQueryFilters().AnyAsync(u => u.Email == found.Email))
                throw new AppError("An account with that email already exists.", 409);
            user = new User { OrgId = found.OrgId, Email = found.Email, Name = found.Name, Role = found.Role };
            db.Users.Add(user);
        }
        user.PasswordHash = hasher.HashPassword(user, password);
        found.UsedAt = DateTimeOffset.UtcNow;
        http.User = new ClaimsPrincipal(new ClaimsIdentity());
        await db.SaveChangesAsync();
        await SignIn(http, user);
        return Results.NoContent();
    }

    /// <summary>Changes when the password does, so a reset ends other sessions.</summary>
    public static string PasswordStamp(User user) => Tokens.Hash(user.PasswordHash)[..16];

    private static string NormaliseEmail(string? email) => email?.Trim().ToLowerInvariant() ?? "";

    private static MeResponse ToMe(User u, Organisation o) =>
        new(u.Id, u.Name, u.Email, u.Role.ToString().ToLowerInvariant(), new(o.Id, o.Name, o.Slug, o.BrandColour));

    private static Task SignIn(HttpContext http, User user)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Role, user.Role.ToString().ToLowerInvariant()),
            new Claim(HttpTenantContext.OrgClaim, user.OrgId.ToString()),
            new Claim("stamp", PasswordStamp(user)),
        ], CookieAuthenticationDefaults.AuthenticationScheme);
        return http.SignInAsync(new ClaimsPrincipal(identity), new AuthenticationProperties { IsPersistent = true });
    }
}
