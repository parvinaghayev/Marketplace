using Marketplace.Services.Orders.Data;
using Marketplace.Services.Orders.Data.Contexts;
using Marketplace.Services.Orders.Data.Entities;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Diagnostics;
using System.Text.Json;

namespace Marketplace.Services.Orders.Endpoints;


public static class CreateOrderEndpoint
{
    public record Item(Guid ProductId, int Quantity, decimal UnitPrice);
    public record Request(Guid UserId, List<Item> Items);
    public record Response(Guid OrderId, decimal TotalAmount);

    public static async Task<IResult> Handle(Request req, OrdersDbContext db)
    {
        if (req.Items is null || req.Items.Count == 0)
            return Results.ValidationProblem(new Dictionary<string, string[]>
            { ["Items"] = new[] { "At least one item is required" } });

        var order = new Order
        {
            UserId = req.UserId,
            Items = req.Items.Select(i => new OrderItem
            {
                ProductId = i.ProductId,
                Quantity = i.Quantity,
                UnitPrice = i.UnitPrice
            }).ToList()
        };
        order.TotalAmount = order.Items.Sum(i => i.UnitPrice * i.Quantity);

        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Orders.AddAsync(order);
        var crId = Activity.Current?.GetBaggageItem("correlation.id")
        ?? Guid.NewGuid().ToString("N");
        var evt = new
        {
            EventId = Guid.NewGuid(),
            OrderId = order.Id,
            order.UserId,
            order.TotalAmount,
            OccurredAtUtc = DateTime.UtcNow,
            Items = order.Items.Select(i => new { i.ProductId, i.Quantity, i.UnitPrice }).ToList(),
            TraceId = Guid.NewGuid().ToString(),
            CorrelationId = Activity.Current?.GetBaggageItem("correlation.id")
        ?? Guid.NewGuid().ToString("N")
        };

        await db.Outbox.AddAsync(new OutboxMessage
        {
            AggregateId = order.Id.ToString(),
            EventType = "OrderCreated",
            Payload = JsonSerializer.Serialize(evt),
            Headers = JsonSerializer.Serialize(new { evt.TraceId, evt.CorrelationId }),
            CorrelationId = Activity.Current?.GetBaggageItem("correlation.id")
        ?? Guid.NewGuid().ToString("N")
        });
        var crId2 = Activity.Current?.GetBaggageItem("correlation.id")
        ?? Guid.NewGuid().ToString("N");
        await db.SaveChangesAsync();
        await tx.CommitAsync();

        return Results.Created($"/orders/{order.Id}", new Response(order.Id, order.TotalAmount));
    }
}