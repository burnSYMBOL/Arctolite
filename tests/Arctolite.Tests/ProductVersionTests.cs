using Arctolite.Core.Install;

namespace Arctolite.Tests;

/// <summary>Settings › About shows the real product version (3.7, not a stale 1.0).</summary>
public class ProductVersionTests
{
    [Theory]
    [InlineData("3.7.0+8961cb6abc", "3.7.0")]
    [InlineData("3.7.0", "3.7.0")]
    [InlineData("3.8.0-beta+x", "3.8.0-beta")]
    public void Clean_drops_the_commit(string info, string want) => Assert.Equal(want, ProductVersion.Clean(info, null));

    [Fact]
    public void Clean_falls_back_to_the_assembly_version_not_one_point_oh()
    {
        Assert.Equal("3.7.0", ProductVersion.Clean(null, new Version(3, 7, 0, 0)));
        Assert.Equal("3.7.0", ProductVersion.Clean("", new Version(3, 7)));
        Assert.Equal("0.0.0", ProductVersion.Clean(null, null));
    }

    [Theory]
    [InlineData("3.7.0", "3.7")]
    [InlineData("3.7.1", "3.7.1")]
    [InlineData("3.7.0.0", "3.7")]
    [InlineData("3.7.1.0", "3.7.1")]
    [InlineData("3.8.0-beta", "3.8 beta")]
    public void Display_is_short(string v, string want) => Assert.Equal(want, ProductVersion.Display(v));

    [Fact]
    public void Build_date_parses_or_is_null()
    {
        Assert.Equal(new DateTime(2026, 12, 7), ProductVersion.BuildDate("2026-12-07"));
        Assert.Null(ProductVersion.BuildDate(null));
        Assert.Null(ProductVersion.BuildDate("soon"));
    }

    [Fact]
    public void The_repo_version_is_not_one_point_oh()
    {
        // Directory.Build.props stamps every assembly, Core included.
        var v = ProductVersion.Clean(
            typeof(ProductVersion).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
                .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion,
            typeof(ProductVersion).Assembly.GetName().Version);
        Assert.NotEqual("1.0.0", v);
        Assert.NotEqual("0.0.0", v);
    }
}
