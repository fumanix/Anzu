using Redbrim.Core.Navigation;
using Xunit;

namespace Redbrim.Core.Tests;

public sealed class DirectoryNavigationStackTests
{
    [Theory]
    [InlineData("/", true)]
    [InlineData("~", true)]
    [InlineData("~/Desktop", true)]
    [InlineData(@"~\Documents\", true)]
    [InlineData(@"C:\", true)]
    [InlineData(@"D:\dev\works\", true)]
    [InlineData(@"D:/dev/works", true)]
    [InlineData(@"\\nas\share\docs", true)]
    [InlineData("chrome", false)]
    [InlineData("=24*365", false)]
    [InlineData("f ht", false)]
    [InlineData("", false)]
    public void RecognizesDirectoryPathQueriesAccurately(string query, bool expected)
    {
        Assert.Equal(expected, DirectoryNavigationStack.IsDirectoryPathQuery(query));
    }

    [Fact]
    public void ResolvesTildeAndSlashToCanonicalWindowsPaths()
    {
        var nav = new DirectoryNavigationStack(userProfileDir: @"C:\Users\Alice", defaultRootDir: @"C:\");
        Assert.Equal(@"C:\", nav.ResolveQueryPath("/"));
        Assert.Equal(@"C:\Users\Alice\", nav.ResolveQueryPath("~"));
        Assert.Equal(@"C:\Users\Alice\Desktop\", nav.ResolveQueryPath("~/Desktop/"));
        Assert.Equal(@"D:\dev\works\", nav.ResolveQueryPath("D:/dev/works/"));
    }

    [Fact]
    public void DrillDownPushAndBackspacePopRestoresSelectedChildKey()
    {
        var nav = new DirectoryNavigationStack(userProfileDir: @"C:\Users\Alice");

        nav.PushDrillDown(@"D:\", @"D:\dev");
        nav.PushDrillDown(@"D:\dev\", @"D:\dev\samples");
        Assert.Equal(2, nav.Depth);

        // Typing a filter segment (not ending with '\') does NOT trigger boundary pop
        var midFilter = nav.TryPopOnBackspace(@"D:\dev\samples\Red");
        Assert.False(midFilter.Handled);
        Assert.Equal(2, nav.Depth);

        // Backspace at boundary D:\dev\samples\ pops back to D:\dev\ and restores D:\dev\samples
        var pop1 = nav.TryPopOnBackspace(@"D:\dev\samples\");
        Assert.True(pop1.Handled);
        Assert.Equal(@"D:\dev\", pop1.TargetDirectory);
        Assert.Equal(@"D:\dev\samples", pop1.RestoreChildKey);
        Assert.Equal(1, nav.Depth);

        // Next Backspace at D:\dev\ pops back to D:\ and restores D:\dev
        var pop2 = nav.TryPopOnBackspace(@"D:\dev\");
        Assert.True(pop2.Handled);
        Assert.Equal(@"D:\", pop2.TargetDirectory);
        Assert.Equal(@"D:\dev", pop2.RestoreChildKey);
        Assert.Equal(0, nav.Depth);

        // At drive root D:\, Backspace does not pop past root
        var atRoot = nav.TryPopOnBackspace(@"D:\");
        Assert.False(atRoot.Handled);
    }

    [Fact]
    public void HandlesUncPathsAndManualPathFallbackGracefully()
    {
        Assert.Null(DirectoryNavigationStack.GetParentDirectory(@"C:\"));
        Assert.Null(DirectoryNavigationStack.GetParentDirectory(@"\\nas\share\"));
        Assert.Equal(@"\\nas\share\", DirectoryNavigationStack.GetParentDirectory(@"\\nas\share\docs\"));

        var nav = new DirectoryNavigationStack(userProfileDir: @"C:\Users\Alice");
        // Without prior PushDrillDown, Backspace still climbs cleanly and infers child path hint
        var popped = nav.TryPopOnBackspace(@"E:\Projects\Redbrim\");
        Assert.True(popped.Handled);
        Assert.Equal(@"E:\Projects\", popped.TargetDirectory);
        Assert.Equal(@"E:\Projects\Redbrim", popped.RestoreChildKey);
    }

    [Fact]
    public void BareTildeAndSlashDoNotPopOnBackspaceWhileExpandedTildeDoes()
    {
        var nav = new DirectoryNavigationStack(userProfileDir: @"C:\Users\Alice", defaultRootDir: @"C:\");

        // Bare single-char '~', '/', '\' still recognize as directory queries for listing,
        // but MUST NOT trigger Backspace directory pop so Backspace deletes the character normally.
        Assert.True(DirectoryNavigationStack.IsDirectoryPathQuery("~"));
        Assert.False(nav.IsAtDirectoryBoundary("~"));
        Assert.False(nav.CanPopOnBackspace("~"));
        Assert.False(nav.TryPopOnBackspace("~").Handled);

        Assert.False(nav.IsAtDirectoryBoundary("/"));
        Assert.False(nav.CanPopOnBackspace("/"));
        Assert.False(nav.TryPopOnBackspace("/").Handled);

        Assert.False(nav.IsAtDirectoryBoundary(@"\"));
        Assert.False(nav.CanPopOnBackspace(@"\"));
        Assert.False(nav.TryPopOnBackspace(@"\").Handled);

        // Drive root / UNC root cannot pop further up, so CanPopOnBackspace returns false.
        Assert.False(nav.CanPopOnBackspace(@"C:\"));
        Assert.False(nav.CanPopOnBackspace(@"\\nas\share\"));

        // Explicit separator paths ('~/' or '~/Desktop/') DO pop cleanly.
        Assert.True(nav.IsAtDirectoryBoundary("~/"));
        Assert.True(nav.CanPopOnBackspace("~/"));
        var tildeSlashPop = nav.TryPopOnBackspace("~/");
        Assert.True(tildeSlashPop.Handled);
        Assert.Equal(@"C:\Users\", tildeSlashPop.TargetDirectory);

        var desktopPop = nav.TryPopOnBackspace("~/Desktop/");
        Assert.True(desktopPop.Handled);
        Assert.Equal(@"C:\Users\Alice\", desktopPop.TargetDirectory);
        Assert.Equal(@"C:\Users\Alice\Desktop", desktopPop.RestoreChildKey);
    }
}
