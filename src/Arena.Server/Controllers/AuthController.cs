using Arena.Contracts;
using Arena.Core;
using Microsoft.AspNetCore.Mvc;

namespace MyControllerApi.Controllers;

[ApiController]
[Route("api/[controller]")] // Route translates automatically to: api/state
public class AuthController : ControllerBase
{

    [HttpGet]
    public ActionResult<string> Get(
            LoginRequest lr
    )
    {
        var userName = lr.UserName;
        var password = lr.password;
        
        return Ok();

    }



}