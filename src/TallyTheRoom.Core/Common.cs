using System.Security.Cryptography;
using System.Text;
using TallyTheRoom.Data;
using TallyTheRoom.Data.Entities;

namespace TallyTheRoom.Core;

/// <summary>A rule was broken; the API turns this into a problem response.</summary>
public class AppError(string message, int status = 400, string? errorField = null) : Exception(message)
{
    public int Status => status;
    public string? Field => errorField;
    public static AppError NotFound() => new("Not found.", 404);
}

public static class Tokens
{
    public static string New() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(24)).Replace('+', '-').Replace('/', '_');

    public static string Hash(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}

public static class UkTime
{
    public static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/London");

    public static DateTime ToLocal(DateTimeOffset utc) => TimeZoneInfo.ConvertTime(utc, Zone).DateTime;

    public static DateTimeOffset FromLocal(DateTime local)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        // The hour skipped when clocks go forward does not exist; move past it.
        if (Zone.IsInvalidTime(local)) local = local.AddHours(1);
        return new DateTimeOffset(local, Zone.GetUtcOffset(local)).ToUniversalTime();
    }

    public static string Date(DateTimeOffset utc) => ToLocal(utc).ToString("dd/MM/yyyy");
    public static string Time(DateTimeOffset utc) => ToLocal(utc).ToString("HH:mm");
}

/// <summary>Who is acting, for the staff activity log. Empty for the public and the worker.</summary>
public class Actor
{
    public Guid? UserId { get; set; }
}

public class ActivityLog(AppDbContext db, Actor actor)
{
    /// <summary>Adds to the current unit of work; the caller saves.</summary>
    public void Add(string type, string description, Guid? contactId = null, Guid? eventId = null) =>
        db.Activities.Add(new Activity
        {
            Type = type, Description = description, ContactId = contactId, EventId = eventId, UserId = actor.UserId,
        });
}
