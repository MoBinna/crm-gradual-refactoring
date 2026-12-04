using Crm.Api.Controllers;
using Crm.Application;
using Microsoft.AspNetCore.Mvc;
using Moq;

namespace Crm.Tests;

public sealed class ActivitiesControllerTests
{
    [Theory]
    [InlineData(RegistrationStatus.Created, 201)]
    [InlineData(RegistrationStatus.Replayed, 200)]
    [InlineData(RegistrationStatus.Invalid, 400)]
    [InlineData(RegistrationStatus.ContactNotFound, 404)]
    [InlineData(RegistrationStatus.Conflict, 409)]
    public async Task Maps_application_result_to_http_status(RegistrationStatus status, int expected)
    {
        var tenantId = Guid.NewGuid();
        var command = new RegisterActivityCommand(1, "Call", "key");
        var handler = new Mock<IRegisterActivityHandler>();
        handler.Setup(h => h.Register(tenantId, command, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new RegistrationResult(status, new ActivityResponse(42, DateTime.UtcNow)));
        var response = await new ActivitiesController(handler.Object).Create(tenantId, command, default);
        Assert.Equal(expected, Assert.IsAssignableFrom<ObjectResult>(response.Result).StatusCode);
    }
}