using MiniShop.Application;

namespace MiniShop.Application.Tests;

public class ValidationTests
{
    [Theory]
    [InlineData(0, 2, false)]
    [InlineData(20, -1, false)]
    [InlineData(20, 0, true)]
    public void ProductMustHavePositivePriceAndNonNegativeStock(int price, int stock, bool valid)
    {
        var result = new ProductValidator().Validate(new ProductInput("Kupa", price, stock, Guid.NewGuid()));
        Assert.Equal(valid, result.IsValid);
    }
}