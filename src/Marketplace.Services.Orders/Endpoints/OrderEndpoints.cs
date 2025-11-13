using Marketplace.Services.Orders.Data.Contexts;
using Marketplace.Services.Orders.Infrastructure.Validation;

namespace Marketplace.Services.Orders.Endpoints;

public static class OrderEndpoints
{
    public static IEndpointRouteBuilder MapOrderEndpoints(this IEndpointRouteBuilder app)
    {
        var orders = app.MapGroup("/orders").WithTags("Orders");

        orders.MapPost("/", async (CreateOrderEndpoint.Request req, OrdersDbContext db) =>
            await CreateOrderEndpoint.Handle(req, db)
        )
        .AddEndpointFilter(new ValidationFilter<CreateOrderEndpoint.Request>())
        .WithOpenApi()
        .Produces<CreateOrderEndpoint.Response>(StatusCodes.Status201Created)
        .ProducesValidationProblem(StatusCodes.Status422UnprocessableEntity)
        .ProducesProblem(StatusCodes.Status400BadRequest)
        .WithName("CreateOrder");

        return app;
    }
}