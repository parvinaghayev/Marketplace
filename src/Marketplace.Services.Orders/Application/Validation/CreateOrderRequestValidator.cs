using FluentValidation;
using Marketplace.Services.Orders.Endpoints;

namespace Marketplace.Services.Orders.Application.Validation;

public class CreateOrderRequestValidator : AbstractValidator<CreateOrderEndpoint.Request>
{
    public CreateOrderRequestValidator()
    {
        RuleFor(x => x.UserId).NotEmpty();
        RuleFor(x => x.Items).NotEmpty().WithMessage("At least one item is required");
        RuleForEach(x => x.Items).SetValidator(new CreateOrderItemValidator());
    }
}
public class CreateOrderItemValidator : AbstractValidator<CreateOrderEndpoint.Item>
{
    public CreateOrderItemValidator()
    {
        RuleFor(i => i.ProductId).NotEmpty();
        RuleFor(i => i.Quantity).GreaterThan(0);
        RuleFor(i => i.UnitPrice).GreaterThan(0);
    }
}