using FluentValidation;
using FluentValidation.Results;

namespace Marketplace.Services.Orders.Infrastructure.Validation;

public sealed class ValidationFilter<T> : IEndpointFilter where T : class
{
    private readonly IValidator<T>? _validator;
    public ValidationFilter(IValidator<T>? validator = null) => _validator = validator;

    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext ctx, EndpointFilterDelegate next)
    {
        if (_validator is null) return await next(ctx);

        var arg = ctx.Arguments.FirstOrDefault(a => a is T) as T;
        if (arg is null) return Results.BadRequest("Invalid request payload.");

        ValidationResult res = await _validator.ValidateAsync(arg, ctx.HttpContext.RequestAborted);
        if (!res.IsValid)
        {
            var errors = res.Errors
                .GroupBy(e => e.PropertyName)
                .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).ToArray());

            return Results.ValidationProblem(errors); // -> application/problem+json, 422
        }
        return await next(ctx);
    }
}