using Flt.Domain;

namespace Flt.UnitTests.Passwords;

/// <summary>USR-03: hay un solo administrador y nunca se desactiva.</summary>
public class UserDeactivationRuleTests
{
    [Fact]
    public void The_administrator_can_never_be_deactivated()
        => Assert.False(UserDeactivationRule.CanDeactivate(Role.Administrator));

    [Theory]
    [InlineData(Role.Technician)]
    [InlineData(Role.Salesperson)]
    public void The_other_roles_can_be_deactivated(Role role)
        => Assert.True(UserDeactivationRule.CanDeactivate(role));

    [Fact]
    public void Every_role_has_an_answer()
    {
        foreach (var role in Enum.GetValues<Role>())
            _ = UserDeactivationRule.CanDeactivate(role); // un rol nuevo obliga a decidir aquí
    }
}
