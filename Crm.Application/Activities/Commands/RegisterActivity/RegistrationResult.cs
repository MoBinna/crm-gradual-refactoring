namespace Crm.Application;

public sealed record RegistrationResult(RegistrationStatus Status, ActivityResponse? Activity = null);