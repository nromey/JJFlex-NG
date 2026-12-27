using JJFlex.TestGroups;
using Xunit;

namespace Radios.Tests
{
    /// <summary>
    /// No test class can drop out of the side-by-side run unseen: each is in
    /// exactly one group of <c>test-groups.txt</c>, and every listed class exists.
    /// </summary>
    public class TestGroupListTests
    {
        private const string List = "# a note\ngroup speech | beside | 10 | what is said\ngroup keys | beside | 5 | the keys\n"
                                    + "A.SpeechTests : speech\nA.KeyTests : keys\n";

        [Fact]
        public void Every_test_class_is_in_exactly_one_group()
        {
            var classes = TestGroupList.TestClassesIn(typeof(TestGroupListTests).Assembly);
            Assert.Contains(typeof(TestGroupListTests).FullName, classes);
            Assert.Empty(TestGroupList.Problems(TestGroupList.Read("Radios.Tests"), classes));
        }

        [Fact]
        public void A_list_that_matches_has_no_problems() =>
            Assert.Empty(TestGroupList.Problems(List, ["A.SpeechTests", "A.KeyTests"]));

        [Fact]
        public void A_class_in_no_group_is_named() =>
            Assert.Equal(["A.NewTests is in no group. Give it a line in test-groups.txt."],
                TestGroupList.Problems(List, ["A.SpeechTests", "A.KeyTests", "A.NewTests"]));

        [Fact]
        public void A_class_in_two_groups_is_named() =>
            Assert.Equal(["A.KeyTests is listed twice, in keys and in speech."],
                TestGroupList.Problems(List + "A.KeyTests : speech\n", ["A.SpeechTests", "A.KeyTests"]));

        [Fact]
        public void A_listed_class_that_is_gone_is_named() =>
            Assert.Equal(["A.KeyTests is listed, but there is no such test class."],
                TestGroupList.Problems(List, ["A.SpeechTests"]));

        [Fact]
        public void A_class_in_a_group_the_file_does_not_have_is_named() =>
            Assert.Equal(["A.NewTests is in \"tuning\", which is not a group in this file."],
                TestGroupList.Problems(List + "A.NewTests : tuning\n", ["A.SpeechTests", "A.KeyTests", "A.NewTests"]));
    }
}
