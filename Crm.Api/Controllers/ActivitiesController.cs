using Crm.Application;
using Microsoft.AspNetCore.Mvc;

namespace Crm.Api.Controllers;

[ApiController]
[Route("tenants/{tenantId:guid}/activities")]
public sealed class ActivitiesController(IRegisterActivityHandler handler) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<ActivityResponse>> Create(
        Guid tenantId,
        [FromBody] RegisterActivityCommand command,
        CancellationToken cancellationToken)
    {
        var result = await handler.Register(tenantId, command, cancellationToken);

        return result.Status switch
        {
            RegistrationStatus.Created => Created(
                $"/tenants/{tenantId}/activities/{result.Activity!.Id}", result.Activity),
            RegistrationStatus.Replayed => Ok(result.Activity),
            RegistrationStatus.Invalid => BadRequest(new ProblemDetails
            {
                Status = 400,
                Title = "Invalid activity data"
            }),
            RegistrationStatus.ContactNotFound => NotFound(new ProblemDetails
            {
                Status = 404,
                Title = "Contact not found"
            }),
            RegistrationStatus.Conflict => Conflict(new ProblemDetails
            {
                Status = 409,
                Title = "Request key already used with different data"
            }),
            _ => throw new InvalidOperationException("Unknown registration result.")
        };
    }
}
