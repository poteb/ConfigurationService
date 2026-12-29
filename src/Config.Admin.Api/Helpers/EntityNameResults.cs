using Microsoft.AspNetCore.Mvc;
using pote.Config.DataProvider.Interfaces;

namespace pote.Config.Admin.Api.Helpers;

public static class EntityNameResults
{
    /// <summary>The answer for a refused name: 409 when it is taken, else 400, with the message in <c>errors</c>.</summary>
    public static ActionResult NameRefused(this ControllerBase controller, EntityNameException ex)
    {
        var body = new { errors = new[] { ex.Message } };
        return ex.Kind == EntityNameErrorKind.Taken ? controller.Conflict(body) : controller.BadRequest(body);
    }
}
