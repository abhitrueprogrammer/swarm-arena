using Arena.Core;
using Microsoft.AspNetCore.Mvc;

namespace MyControllerApi.Controllers;

[ApiController]
[Route("api/[controller]")] // Route translates automatically to: api/state
public class StateController : ControllerBase
{

    [HttpGet]
    public ActionResult<IEnumerable<string>> Get(
        [FromServices] ArenaStateStore arenaStateStore
    )
    {
        return Ok(arenaStateStore.Get());
    }

    

}
