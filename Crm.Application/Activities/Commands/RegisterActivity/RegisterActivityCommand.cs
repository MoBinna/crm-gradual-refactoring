namespace Crm.Application;

public sealed record RegisterActivityCommand(long ContactId, string Title, string RequestKey);