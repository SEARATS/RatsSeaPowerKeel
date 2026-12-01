using System;
using Xunit;

namespace SeaPowerKeel.Tests;

public class DependencyTests
{
    private static Dependency Dep(Version min = null, Version max = null) => new() { Guid = "lib", Min = min, Max = max };

    [Fact]
    public void Without_bounds_every_version_is_accepted()
    {
        Assert.True(Dep().Accepts(new Version(0, 0, 1)));
        Assert.Equal("", Dep().Range);
    }

    [Theory]
    [InlineData("1.2.0", true)]
    [InlineData("1.2.1", true)]
    [InlineData("1.1.9", false)]
    public void A_minimum_alone_is_inclusive(string version, bool accepted)
    {
        Assert.Equal(accepted, Dep(new Version(1, 2, 0)).Accepts(new Version(version)));
    }

    [Theory]
    [InlineData("2.0.0", true)]
    [InlineData("1.9.9", true)]
    [InlineData("2.0.1", false)]
    public void The_maximum_is_inclusive(string version, bool accepted)
    {
        Assert.Equal(accepted, Dep(max: new Version(2, 0, 0)).Accepts(new Version(version)));
    }

    [Fact]
    public void Both_bounds_make_a_closed_range()
    {
        Dependency dep = Dep(new Version(1, 0), new Version(2, 0));

        Assert.True(dep.Accepts(new Version(1, 0)));
        Assert.True(dep.Accepts(new Version(2, 0)));
        Assert.False(dep.Accepts(new Version(0, 9)));
        Assert.False(dep.Accepts(new Version(2, 1)));
    }

    [Fact]
    public void The_range_text_names_its_bounds()
    {
        Assert.Equal(" 1.0 or newer", Dep(new Version(1, 0)).Range);
        Assert.Equal(" up to 2.0", Dep(max: new Version(2, 0)).Range);
        Assert.Equal(" 1.0 to 2.0", Dep(new Version(1, 0), new Version(2, 0)).Range);
    }
}
