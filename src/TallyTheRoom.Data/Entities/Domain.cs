namespace TallyTheRoom.Data.Entities;

public enum WarmthStatus { Cold, Warm, Hot }
public enum EventStatus { Draft, Published, Closed }
public enum RegistrationStatus { Registered, Waitlisted, Cancelled, Attended, NoShow }
public enum RegistrationSource { Public, Manual, Import }
public enum DealStage { New, Contacted, Proposal, Won, Lost }
public enum CampaignStatus { Draft, Sent }
public enum EmailType
{
    Confirmation, Reminder, ThankYou, NoShow, NoShowFollowUp, Invite, WaitlistJoined, WaitlistOffer,
    DealAssigned, TeamInvite, PasswordReset,
}

public abstract class OrgEntity : IOrgScoped
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid OrgId { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public class Contact : OrgEntity
{
    public required string Email { get; set; }
    public string FirstName { get; set; } = "";
    public string LastName { get; set; } = "";
    public string Phone { get; set; } = "";
    public string Company { get; set; } = "";
    public string JobTitle { get; set; } = "";
    public string DietaryNeeds { get; set; } = "";
    public string[] Tags { get; set; } = [];
    public int WarmthScore { get; set; }
    public WarmthStatus WarmthStatus { get; set; }
    public int? BestSendHour { get; set; }
    public bool InterestedInHouse { get; set; }
    public DateTimeOffset? GdprConsentAt { get; set; }
    public DateTimeOffset? UnsubscribedAt { get; set; }
    public required string UnsubscribeToken { get; set; }
    public DateTimeOffset LastActivityAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string FullName => $"{FirstName} {LastName}".Trim() is { Length: > 0 } n ? n : Email;
}

public class Event : OrgEntity
{
    public Guid? TemplateId { get; set; }
    public required string Title { get; set; }
    public required string Slug { get; set; }
    public DateTimeOffset StartAt { get; set; }
    public DateTimeOffset EndAt { get; set; }
    public string Venue { get; set; } = "";
    public int Capacity { get; set; }
    public int PricePence { get; set; }
    public EventStatus Status { get; set; }
    public string HeroJson { get; set; } = "{}";
    public string BlocksJson { get; set; } = "[]";
    public string FormFieldsJson { get; set; } = "{}";
    public bool NoShowRecovery { get; set; }
    public Guid CreatedBy { get; set; }
    public DateTimeOffset? ThankYouSentAt { get; set; }
}

public class EventCost : OrgEntity
{
    public Guid EventId { get; set; }
    public required string Label { get; set; }
    public int AmountPence { get; set; }
}

public class Template : OrgEntity
{
    public required string Name { get; set; }
    public required string SnapshotJson { get; set; }
}

public class Registration : OrgEntity
{
    public Guid EventId { get; set; }
    public Event? Event { get; set; }
    public Guid ContactId { get; set; }
    public Contact? Contact { get; set; }
    public RegistrationStatus Status { get; set; }
    public string AnswersJson { get; set; } = "{}";
    public bool Paid { get; set; }
    /// <summary>Secret used by the cancel, claim, rebook and feedback links.</summary>
    public required string CancelToken { get; set; }
    public RegistrationSource Source { get; set; }
    public DateTimeOffset? OfferExpiresAt { get; set; }
    public DateTimeOffset? ReminderQueuedAt { get; set; }
    public DateTimeOffset? NoShowSentAt { get; set; }
    public DateTimeOffset? NoShowFollowUpSentAt { get; set; }
    public int? FeedbackRating { get; set; }
    public string? FeedbackComment { get; set; }
}

public class EmailTemplate : OrgEntity
{
    public Guid? EventId { get; set; }
    public EmailType Type { get; set; }
    public required string Subject { get; set; }
    /// <summary>Plain text with merge tags; converted to safe HTML when sent.</summary>
    public required string Body { get; set; }
}

public class Campaign : OrgEntity
{
    public required string Name { get; set; }
    public required string SegmentJson { get; set; }
    public Guid TemplateId { get; set; }
    public Guid? EventId { get; set; }
    public bool SmartTiming { get; set; }
    public CampaignStatus Status { get; set; }
}

/// <summary>Both the send log and the outbox the worker drains.</summary>
public class EmailSend : OrgEntity
{
    public Guid? ContactId { get; set; }
    public Guid? CampaignId { get; set; }
    public Guid? EventId { get; set; }
    public EmailType Type { get; set; }
    public required string ToEmail { get; set; }
    public required string Subject { get; set; }
    public required string Html { get; set; }
    public string? Ics { get; set; }
    public string? UnsubscribeUrl { get; set; }
    public DateTimeOffset ScheduledAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? OpenedAt { get; set; }
    public DateTimeOffset? ClickedAt { get; set; }
    public string? ProviderId { get; set; }
    public int Attempts { get; set; }
    public string? Error { get; set; }
}

public class Deal : OrgEntity
{
    public Guid ContactId { get; set; }
    public Contact? Contact { get; set; }
    public Guid? SourceEventId { get; set; }
    public Guid? AssigneeId { get; set; }
    public DealStage Stage { get; set; }
    public int ValuePence { get; set; }
    public DateTimeOffset? ClosedAt { get; set; }
}

public class Activity : OrgEntity
{
    public Guid? ContactId { get; set; }
    public Guid? EventId { get; set; }
    public Guid? UserId { get; set; }
    public required string Type { get; set; }
    public required string Description { get; set; }
}

public class Import : OrgEntity
{
    public Guid UserId { get; set; }
    public required string Filename { get; set; }
    public required string MappingJson { get; set; }
    public int CreatedCount { get; set; }
    public int MergedCount { get; set; }
    public int SkippedCount { get; set; }
}

/// <summary>One-time link for a team invitation (UserId null) or a password reset.</summary>
public class AccessToken : OrgEntity
{
    public Guid? UserId { get; set; }
    public required string Email { get; set; }
    public string Name { get; set; } = "";
    public UserRole Role { get; set; }
    public required string TokenHash { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? UsedAt { get; set; }
}
