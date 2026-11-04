using Arena.Core;
using Microsoft.AspNetCore.Mvc;

namespace MyControllerApi.Controllers;

[ApiController]
[Route("api/[controller]")] // Route translates automatically to: api/state
public class StateController : ControllerBase
{

    [HttpGet]
    public ActionResult<ArenaStateResponse> Get(
        [FromServices] ArenaStateStore arenaStateStore
    )
    {
        var latest = arenaStateStore.Get();
        if (latest is null)
        {
            return NoContent();
        }

        var response = new ArenaStateResponse(
            latest.Value.Grid,
            latest.Value.Events);
        return Ok(response);

    }



}
