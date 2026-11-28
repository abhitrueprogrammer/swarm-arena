using System.Threading.Channels;
using Arena.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace Arena.Server.Controllers;

[ApiController]
[Route("api/debug")]
public sealed class DebugController(
    ChannelWriter<Command> commandWriter,
    IWebHostEnvironment environment) : ControllerBase
{
    [HttpPost("commands")]
    public IActionResult Enqueue(DebugCommandRequest request)
    {
        if (!environment.IsDevelopment())
        {;
            return NotFound();
        }

        Command command;

        switch (request.Type.Trim().ToLowerInvariant())
        {
            case "join" when request.PlayerId is not null:
                command = new JoinCommand(request.PlayerId.Value);
                break;

            case "disconnect" when request.PlayerId is not null &&
                                    request.EntityId is not null:
                command = new DisconnectCommand(request.PlayerId.Value, request.EntityId.Value);
                break;

            case "move" when request.PlayerId is not null &&
                            request.EntityId is not null &&
                            request.Direction is not null:
                command = new MoveCommand(
                    request.PlayerId.Value,
                    request.EntityId.Value,
                    request.Direction.Value);
                break;

            case "attack" when request.PlayerId is not null &&
                              request.EntityId is not null &&
                              request.Direction is not null:
                command = new AttackCommand(
                    request.PlayerId.Value,
                    request.EntityId.Value,
                    request.Direction.Value);
                break;

            default:
                return BadRequest(new
                {
                    error = "Invalid command.",
                    validCommands = new[] { "Join", "Disconnect", "Move", "Attack" }
                });
        }

        if (!commandWriter.TryWrite(command))
        {
            return StatusCode(
                StatusCodes.Status503ServiceUnavailable,
                new { error = "The command queue is unavailable." });
        }

        return Accepted(new
        {
            queued = true,
            command = request.Type
        });
    }
}