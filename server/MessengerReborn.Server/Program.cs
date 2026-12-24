var builder = WebApplication.CreateBuilder(args);

builder.Services.AddProblemDetails();
builder.Services.AddHealthChecks();

var app = builder.Build();

app.UseExceptionHandler();
app.MapHealthChecks("/health");
app.MapGet("/", () => Results.Ok(new
{
    name = "MSN Messenger Reborn 2005",
    status = "starting",
    message = "API foundation is online. Authentication and messaging are not enabled yet."
}));

app.Run();

public partial class Program { }
