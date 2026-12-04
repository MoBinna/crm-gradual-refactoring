namespace Crm.Application;

public interface IRegisterActivityHandler
{
    Task<RegistrationResult> Register(Guid tenantId, RegisterActivityCommand request,
        CancellationToken cancellationToken);
}