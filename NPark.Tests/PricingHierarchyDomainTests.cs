using System.Text.Json;
using NPark.Application.Feature.PricingSchemaManagement.Command.Update;
using NPark.Domain.Entities;
using NPark.Domain.Enums;
using NPark.Domain.Resource;
using Xunit;

namespace NPark.Tests;

public sealed class PricingHierarchyDomainTests
{
    [Theory]
    [InlineData(PricingSchemeType.Entrance)]
    [InlineData(PricingSchemeType.Subscription)]
    [InlineData(PricingSchemeType.Exit)]
    public void CategoryAssignmentPreservesFinancialInvariants(PricingSchemeType type)
    {
        var category = PricingSchemeCategory.Create("  Civilian  ", type);
        Assert.Equal("Civilian", category.Name);
        Assert.NotEqual(Guid.Empty, category.Id);
        category.Rename("  مدني  ");
        Assert.Equal("مدني", category.Name);
        Assert.Equal(type, category.Type);
        Assert.False(typeof(PricingSchemeCategory).GetProperty("Type")!.SetMethod!.IsPublic);
        Assert.DoesNotContain(typeof(PricingSchemeCategory).GetProperties(),
            field => field.Name is "Salary" or "DurationType" or "Price" or "ParentId");

        var scheme = type switch
        {
            PricingSchemeType.Entrance => PricingScheme.CreateEntrance("Car", 20),
            PricingSchemeType.Subscription => PricingScheme.CreateSubscription("Plan", DurationType.Years, null, null, 20, null, null),
            _ => PricingScheme.CreateExit("Hour", 20, 1)
        };
        scheme.AssignCategory(category);
        Assert.Equal(category.Id, scheme.CategoryId);
        var other = type == PricingSchemeType.Exit ? PricingSchemeType.Entrance : PricingSchemeType.Exit;
        Assert.Throws<InvalidOperationException>(() => scheme.AssignCategory(PricingSchemeCategory.Create("Wrong", other)));
        Assert.Throws<ArgumentNullException>(() => scheme.AssignCategory(null!));
        Assert.Same(category, scheme.Category);
        Assert.Equal(20, scheme.Salary);
        Assert.Equal(type == PricingSchemeType.Exit, scheme.CanPriceExit());
        Assert.Equal(type == PricingSchemeType.Subscription, scheme.IsSubscriptionPlan());
        if (scheme.IsSubscriptionPlan())
            Assert.Equal(new DateTime(2025, 2, 28), scheme.CalculateSubscriptionEndDate(new DateTime(2024, 2, 29)));
        scheme.RemoveCategory();
        Assert.Null(scheme.Category);
        Assert.Null(scheme.CategoryId);
        Assert.Equal(type, scheme.Type);
    }

    [Fact]
    public void CategoryValidationRejectsInvalidInputBeforeMutation()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PricingSchemeCategory.Create("Name", (PricingSchemeType)4));
        var category = PricingSchemeCategory.Create(new string('X', 100), PricingSchemeType.Subscription);
        foreach (var invalid in new[] { null, "", "  ", new string('X', 101) })
        {
            Assert.ThrowsAny<ArgumentException>(() => PricingSchemeCategory.Create(invalid!, category.Type));
            Assert.ThrowsAny<ArgumentException>(() => category.Rename(invalid!));
            Assert.Equal(100, category.Name.Length);
        }
        const string key = "PricingCategory.TypeMismatch";
        var arabic = ErrorMessage.ResourceManager.GetString(key, new System.Globalization.CultureInfo("ar"));
        Assert.Contains("التسعير", arabic);
    }

    [Fact]
    public void JsonPresenceFlagIsServerOwned()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        UpdatePricingSchemaCommand Read(string json) => JsonSerializer.Deserialize<UpdatePricingSchemaCommand>(json, options)!;
        Assert.False(Read("{}").CategoryIdSpecified);
        Assert.False(Read("""{"categoryIdSpecified":true}""").CategoryIdSpecified);
        var remove = Read("""{"CATEGORYID":null,"categoryIdSpecified":false}""");
        Assert.True(remove.CategoryIdSpecified);
        Assert.Null(remove.CategoryId);
        var id = Guid.NewGuid();
        var move = Read(JsonSerializer.Serialize(new { categoryId = id }));
        Assert.Equal(id, move.CategoryId);
        Assert.True(move.CategoryIdSpecified);
        Assert.DoesNotContain("categoryIdSpecified", JsonSerializer.Serialize(move, options));
    }
}
