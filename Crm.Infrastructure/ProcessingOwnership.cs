namespace Crm.Infrastructure;

public enum ProcessingOwner { Legacy, Worker }

// Captured at registration: changing configuration does not transfer existing work.
public sealed record ProcessingOwnership(ProcessingOwner Owner);
