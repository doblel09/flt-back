using Flt.Domain;

namespace Flt.UnitTests.Domain;

/// <summary>USR-02: qué rol entra a qué área.</summary>
public class AreaAccessTests
{
    [Theory]
    [InlineData(Role.Administrator, Area.Intercom, true)]
    [InlineData(Role.Administrator, Area.Electronics, true)]
    [InlineData(Role.Technician, Area.Intercom, true)]
    [InlineData(Role.Technician, Area.Electronics, false)]
    [InlineData(Role.Salesperson, Area.Intercom, false)]
    [InlineData(Role.Salesperson, Area.Electronics, true)]
    public void Each_role_reaches_only_its_areas(Role role, Area area, bool expected)
        => Assert.Equal(expected, AreaAccess.CanAccess(role, area));

    [Theory]
    [InlineData(Area.Intercom)]
    [InlineData(Area.Electronics)]
    public void An_unknown_role_reaches_nothing(Area area)
        => Assert.False(AreaAccess.CanAccess((Role)99, area));

    [Fact]
    public void An_unknown_area_is_reached_by_no_one()
    {
        foreach (var role in Enum.GetValues<Role>())
            Assert.False(AreaAccess.CanAccess(role, (Area)99));
    }
}
