using Arena.Contracts;
using Arena.Core;
using Microsoft.AspNetCore.Mvc;

namespace MyControllerApi.Controllers;

[ApiController]
[Route("api/[controller]")] // Route translates automatically to: api/state
public class StateController : ControllerBase
{

    [HttpGet]
    public ActionResult<string> Get(
        [FromServices] ArenaStateStore arenaStateStore
    )
    {
        var latest = arenaStateStore.Get();
        if (latest is null)
        {
            return NoContent();
        }
        var renderedGrid = RenderGrid.Render(latest.Value.Grid);

        return Ok(renderedGrid);

    }



}
