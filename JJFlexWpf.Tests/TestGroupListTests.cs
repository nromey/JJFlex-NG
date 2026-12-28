using JJFlex.TestGroups;
using Xunit;

namespace JJFlexWpf.Tests;

/// <summary>
/// No test class of this project can drop out of the side-by-side run unseen:
/// each is in exactly one group of <c>test-groups.txt</c>, the group that is
/// never run among them, and every listed class exists. The rules themselves are
/// tested in Radios.Tests. Reads the assembly and one text file; no window.
/// </summary>
public class TestGroupListTests
{
    [Fact]
    public void Every_test_class_is_in_exactly_one_group()
    {
        NoiseReductionPerChannelTests.AssertWindowless();
        var classes = TestGroupList.TestClassesIn(typeof(TestGroupListTests).Assembly);
        Assert.Contains(typeof(TestGroupListTests).FullName, classes);
        Assert.Empty(TestGroupList.Problems("JJFlexWpf.Tests", TestGroupList.Read("JJFlexWpf.Tests"), classes));
    }
}
