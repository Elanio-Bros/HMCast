using System.Collections.Generic;
using System.Linq;
using ErsatzTV.Core.Comparison;
using NUnit.Framework;
using Shouldly;

namespace ErsatzTV.Core.Tests.Comparison;

[TestFixture]
public class NaturalStringComparerTests
{
    [Test]
    public void NaturalSort_Should_Place_X2_Before_X10()
    {
        var list = new List<string> { "x10.mp4", "x2.mp4", "x1.mp4", "x20.mp4" };
        var sorted = list.OrderBy(x => x, NaturalStringComparer.OrdinalIgnoreCase).ToList();

        sorted.ShouldBe(new List<string> { "x1.mp4", "x2.mp4", "x10.mp4", "x20.mp4" });
    }

    [Test]
    public void NaturalSort_Should_Be_Case_Insensitive()
    {
        NaturalStringComparer.OrdinalIgnoreCase.Compare("A/X2.mp4", "a/x2.mp4").ShouldBe(0);
        NaturalStringComparer.OrdinalIgnoreCase.Compare("a/x2.mp4", "A/X10.mp4").ShouldBeLessThan(0);
    }

    [Test]
    public void NaturalSort_Should_Order_Paths_Correctly()
    {
        var paths = new List<string>
        {
            "B/z.mp4",
            "A/x10.mp4",
            "A/sub/y.mp4",
            "A/x2.mp4"
        };

        var sorted = paths.OrderBy(p => p, NaturalStringComparer.OrdinalIgnoreCase).ToList();

        sorted.ShouldBe(new List<string>
        {
            "A/sub/y.mp4",
            "A/x2.mp4",
            "A/x10.mp4",
            "B/z.mp4"
        });
    }
}
